using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Omni.Verification.Editor.AxisTests
{
    internal static class ComparisonImageMetrics
    {
        internal const string ReportFileName = "image-comparison.txt";
        private const int ForegroundThreshold = 30;
        internal static bool IsForeground(Color32 color, Color32 background) =>
            Math.Abs(color.r - background.r) + Math.Abs(color.g - background.g) +
            Math.Abs(color.b - background.b) > ForegroundThreshold;
        private const double InteriorMarginPx = 1.0;
        private const double LargeDeltaE = 5.0;
        private static readonly double[] s_Linear = BuildSrgbTable();

        /// <summary>輪郭を除いた共通領域の色差を、画像レポートと自動採点で共有します。</summary>
        [Serializable]
        internal sealed class InteriorColor
        {
            public int Pixels, LargeDeltaEPixels;
            public double MeanDeltaE;
            internal double LargeDeltaEPercent => Pixels > 0 ? 100.0 * LargeDeltaEPixels / Pixels : double.NaN;
        }

        internal static (InteriorColor StandardLogarithmic, InteriorColor StandardCpu, InteriorColor LogarithmicCpu)
            WriteReport(string directory, int width, int height, Color32 background,
            Color32[] standard, Color32[] logarithmic, Color32[] reference)
        {
            var left = new Column(standard, width, height, background);
            var middle = new Column(logarithmic, width, height, background);
            var right = new Column(reference, width, height, background);
            using var writer = new StreamWriter(Path.Combine(directory, ReportFileName));
            writer.WriteLine(FormattableString.Invariant(
                $"width={width}\nheight={height}\nbackground-rgb={background.r},{background.g},{background.b}"));
            writer.WriteLine(FormattableString.Invariant(
                $"foreground-rgb-sum-threshold={ForegroundThreshold}\ninterior-margin-px={InteriorMarginPx}\nlarge-delta-e-minimum={LargeDeltaE}"));
            writer.WriteLine("color-difference=CIEDE2000 (sRGB, D65)");
            return (WritePair(writer, "standard-logarithmic", left, middle),
                WritePair(writer, "standard-cpu", left, right),
                WritePair(writer, "logarithmic-cpu", middle, right));
        }

        private static InteriorColor WritePair(TextWriter writer, string name, Column first, Column second)
        {
            int differentForeground = 0;
            int compared = 0;
            int large = 0;
            int differentRgb = 0;
            double sum = 0;
            double marginSquared = InteriorMarginPx * InteriorMarginPx;
            for (int i = 0; i < first.Pixels.Length; i++)
            {
                Color32 a = first.Pixels[i];
                Color32 b = second.Pixels[i];
                int delta = Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));
                if (delta > 3) differentRgb++;
                if (first.Foreground[i] != second.Foreground[i]) differentForeground++;
                if (!first.Foreground[i] || !second.Foreground[i] ||
                    first.DistanceSquared[i] <= marginSquared || second.DistanceSquared[i] <= marginSquared)
                    continue;

                compared++;
                if (delta == 0) continue;
                double difference = DeltaE(ToLab(a), ToLab(b));
                sum += difference;
                if (difference >= LargeDeltaE) large++;
            }

            double? p95 = null, maximum = null;
            if (first.Contour.Count > 0 && second.Contour.Count > 0)
            {
                var forward = ContourDistances(first, second);
                var backward = ContourDistances(second, first);
                p95 = Math.Max(forward.P95, backward.P95);
                maximum = Math.Max(forward.Max, backward.Max);
            }

            writer.WriteLine();
            writer.WriteLine($"[{name}]");
            writer.WriteLine(FormattableString.Invariant(
                $"rgb-different-over-3-pixels={differentRgb}\nforeground-different-pixels={differentForeground}\ncontour-first-pixels={first.Contour.Count}\ncontour-second-pixels={second.Contour.Count}"));
            writer.WriteLine($"contour-p95-px={Format(p95)}");
            writer.WriteLine($"contour-max-px={Format(maximum)}");
            writer.WriteLine(FormattableString.Invariant($"interior-compared-pixels={compared}"));
            var color = new InteriorColor { Pixels = compared, LargeDeltaEPixels = large, MeanDeltaE = compared > 0 ? sum / compared : 0 };
            writer.WriteLine($"interior-delta-e-mean={Format(compared > 0 ? color.MeanDeltaE : (double?)null)}");
            writer.WriteLine($"interior-large-delta-e-pixels={Format(compared > 0 ? large : (double?)null)}");
            writer.WriteLine($"interior-large-delta-e-percent={Format(compared > 0 ? color.LargeDeltaEPercent : (double?)null)}");
            return color;
        }

        private static string Format(double? number) =>
            number?.ToString("0.######", CultureInfo.InvariantCulture) ?? "unavailable";

        private static (double P95, double Max) ContourDistances(Column source, Column target)
        {
            var distances = new double[source.Contour.Count];
            for (int i = 0; i < distances.Length; i++)
                distances[i] = target.DistanceSquared[source.Contour[i]];
            Array.Sort(distances);
            int rank = (int)Math.Ceiling(distances.Length * 0.95) - 1;
            return (Math.Sqrt(distances[rank]), Math.Sqrt(distances[distances.Length - 1]));
        }

        private sealed class Column
        {
            internal readonly Color32[] Pixels;
            internal readonly bool[] Foreground;
            internal readonly List<int> Contour = new();
            internal readonly double[] DistanceSquared;

            internal Column(Color32[] pixels, int width, int height, Color32 background)
            {
                Pixels = pixels;
                Foreground = new bool[pixels.Length];
                DistanceSquared = new double[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                {
                    Color32 color = pixels[i];
                    Foreground[i] = IsForeground(color, background);
                    DistanceSquared[i] = double.PositiveInfinity;
                }

                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    if (!Foreground[i]) continue;
                    bool bordersBackground = (x > 0 && !Foreground[i - 1]) ||
                        (x + 1 < width && !Foreground[i + 1]) ||
                        (y > 0 && !Foreground[i - width]) ||
                        (y + 1 < height && !Foreground[i + width]);
                    if (!bordersBackground) continue;
                    Contour.Add(i);
                    DistanceSquared[i] = 0;
                }

                if (Contour.Count == 0) return;
                int length = Math.Max(width, height);
                var input = new double[length];
                var sites = new int[length];
                var starts = new double[length];
                for (int y = 0; y < height; y++) TransformLine(y * width, 1, width);
                for (int x = 0; x < width; x++) TransformLine(x, width, height);

                // 2つの軸に沿って放物線の下包絡を求め、輪郭までのユークリッド距離の二乗を得る。
                // Felzenszwalb and Huttenlocher, Distance Transforms of Sampled Functions.
                void TransformLine(int origin, int stride, int count)
                {
                    int top = -1;
                    for (int q = 0; q < count; q++)
                    {
                        input[q] = DistanceSquared[origin + q * stride];
                        if (double.IsPositiveInfinity(input[q])) continue;
                        double start = double.NegativeInfinity;
                        while (top >= 0)
                        {
                            int previous = sites[top];
                            start = (input[q] - input[previous]) / (2 * (q - previous)) + (q + previous) / 2.0;
                            if (start > starts[top]) break;
                            top--;
                        }
                        if (top < 0) start = double.NegativeInfinity;
                        sites[++top] = q;
                        starts[top] = start;
                    }

                    if (top < 0) return;
                    int site = 0;
                    for (int q = 0; q < count; q++)
                    {
                        while (site < top && starts[site + 1] < q) site++;
                        int nearest = sites[site];
                        DistanceSquared[origin + q * stride] = Square(q - nearest) + input[nearest];
                    }
                }
            }
        }

        private static double[] BuildSrgbTable()
        {
            var table = new double[256];
            for (int i = 0; i < table.Length; i++)
            {
                double channel = i / 255.0;
                table[i] = channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
            }
            return table;
        }

        private static (double L, double A, double B) ToLab(Color32 pixel)
        {
            double r = s_Linear[pixel.r], g = s_Linear[pixel.g], b = s_Linear[pixel.b];
            double x = LabCurve((0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047);
            double y = LabCurve(0.2126729 * r + 0.7151522 * g + 0.0721750 * b);
            double z = LabCurve((0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883);
            return (116 * y - 16, 500 * (x - y), 200 * (y - z));
        }

        private static double LabCurve(double x)
        {
            const double delta = 6.0 / 29.0;
            return x > delta * delta * delta ? Math.Pow(x, 1.0 / 3.0) : x / (3 * delta * delta) + 4.0 / 29.0;
        }

        // Sharma, Wu and Dalal, The CIEDE2000 Color-Difference Formula: Implementation Notes.
        private static double DeltaE((double L, double A, double B) first, (double L, double A, double B) second)
        {
            double chroma = (Chroma(first.A, first.B) + Chroma(second.A, second.B)) / 2;
            double g = 0.5 * (1 - ChromaCorrection(chroma));
            double a1 = (1 + g) * first.A, a2 = (1 + g) * second.A;
            double c1 = Chroma(a1, first.B), c2 = Chroma(a2, second.B);
            double h1 = Hue(a1, first.B), h2 = Hue(a2, second.B);
            double hueDiff = h2 - h1;
            double hueMean = (h1 + h2) / 2;
            if (c1 == 0 || c2 == 0)
            {
                hueDiff = 0;
                hueMean = h1 + h2;
            }
            else if (Math.Abs(hueDiff) > 180)
            {
                hueDiff += hueDiff > 0 ? -360 : 360;
                hueMean += hueMean < 180 ? 180 : -180;
            }

            double meanDistanceFrom50 = (first.L + second.L) / 2 - 50;
            double meanChroma = (c1 + c2) / 2;
            double t = 1 - 0.17 * Cos(hueMean - 30) + 0.24 * Cos(2 * hueMean) +
                0.32 * Cos(3 * hueMean + 6) - 0.20 * Cos(4 * hueMean - 63);
            double rotation = -2 * ChromaCorrection(meanChroma) *
                Sin(60 * Math.Exp(-Square((hueMean - 275) / 25)));
            double lightness = (second.L - first.L) /
                (1 + 0.015 * Square(meanDistanceFrom50) / Math.Sqrt(20 + Square(meanDistanceFrom50)));
            double saturation = (c2 - c1) / (1 + 0.045 * meanChroma);
            double hue = 2 * Math.Sqrt(c1 * c2) * Sin(hueDiff / 2) / (1 + 0.015 * meanChroma * t);
            return Math.Sqrt(Math.Max(0, Square(lightness) + Square(saturation) + Square(hue) + rotation * saturation * hue));
        }

        private static double Square(double value) => value * value;
        private static double Chroma(double a, double b) => Math.Sqrt(Square(a) + Square(b));
        private static double ChromaCorrection(double chroma)
        {
            double power = Math.Pow(chroma, 7);
            return Math.Sqrt(power / (power + 6103515625.0)); // 25^7
        }
        private static double Hue(double a, double b)
        {
            double degrees = Math.Atan2(b, a) * (180 / Math.PI);
            return degrees < 0 ? degrees + 360 : degrees;
        }
        private static double Sin(double degrees) => Math.Sin(degrees * (Math.PI / 180));
        private static double Cos(double degrees) => Math.Cos(degrees * (Math.PI / 180));
    }
}
