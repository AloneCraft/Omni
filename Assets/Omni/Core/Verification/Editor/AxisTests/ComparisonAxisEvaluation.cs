using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>軸テストの青い対象の投影形状と、指定された場合の GPU 間の色を判定します。</summary>
    [Serializable]
    internal sealed class ComparisonAxisEvaluation
    {
        // 画素中心のずれで生じる輪郭の差を1画素まで許容します。
        private const int SilhouetteTolerance = 1;
        private const int ChannelTolerance = 3;
        private const double ColorMismatchTolerance = 0.005;

        public bool Passed;
        public string Detail;
        public int StandardForeground, LogarithmicForeground, CpuForeground;
        public ProjectedShape StandardShape, LogarithmicShape, CpuShape;
        public ShapeDifference StandardCpu, LogarithmicCpu;
        public ColorDifference StandardLogarithmicColor, LogarithmicCpuColor;
        public int StandardDecalPixels, LogarithmicDecalPixels, CpuDecalPixels, DecalMaskDifferences;
        public double CpuDecalCenterX;
        public int StandardShadowPixels, LogarithmicShadowPixels, ShadowMaskDifferences;
        public double StandardShadowCenterX, LogarithmicShadowCenterX;

        [Serializable]
        internal sealed class ProjectedShape
        {
            public int Pixels;
            public int Width, Height;
            public double CenterX, CenterY;
        }

        [Serializable]
        internal sealed class ShapeDifference
        {
            public bool HasBothShapes;
            public int DifferentPixels, UnionPixels, UnmatchedPixelsBeyondOnePixel;
            public int WidthDeltaPixels, HeightDeltaPixels;
            public double CenterDeltaXPixels, CenterDeltaYPixels;

            internal bool WithinTolerance =>
                HasBothShapes && UnmatchedPixelsBeyondOnePixel == 0 &&
                WidthDeltaPixels <= 2 * SilhouetteTolerance && HeightDeltaPixels <= 2 * SilhouetteTolerance &&
                CenterDeltaXPixels <= SilhouetteTolerance && CenterDeltaYPixels <= SilhouetteTolerance;
        }

        [Serializable]
        internal sealed class ColorDifference
        {
            public int ForegroundPixels, DifferentPixels, MaxChannelDelta;
            public int InteriorPixels, DifferentInteriorPixels;
            public double InteriorMismatchRate;
        }

        /// <summary>CPU の投影形状と GPU の表示を比べ、ケースごとの標準列の期待を適用します。</summary>
        internal static ComparisonAxisEvaluation Evaluate(ComparisonCapture capture, bool standardExpectedVisible, bool requireGpuColorParity)
        {
            int width = capture.Width;
            int height = capture.Height;
            bool[] standard = TargetMask(capture.Standard);
            bool[] logarithmic = TargetMask(capture.Logarithmic);
            bool[] cpu = TargetMask(capture.Reference);
            var result = new ComparisonAxisEvaluation
            {
                StandardShape = MeasureShape(standard, width, height),
                LogarithmicShape = MeasureShape(logarithmic, width, height),
                CpuShape = MeasureShape(cpu, width, height),
                StandardLogarithmicColor = MeasureColor(capture.Standard, capture.Logarithmic, standard, logarithmic, capture.Background),
                LogarithmicCpuColor = MeasureColor(capture.Logarithmic, capture.Reference, logarithmic, cpu, capture.Background),
            };
            result.StandardForeground = result.StandardShape.Pixels;
            result.LogarithmicForeground = result.LogarithmicShape.Pixels;
            result.CpuForeground = result.CpuShape.Pixels;
            result.StandardCpu = CompareShape(standard, cpu, result.StandardShape, result.CpuShape, width, height);
            result.LogarithmicCpu = CompareShape(logarithmic, cpu, result.LogarithmicShape, result.CpuShape, width, height);

            var failures = new List<string>();
            if (capture.CpuHits == 0 || result.CpuForeground == 0) failures.Add("CPU の見本に青い対象がありません");
            if (!result.LogarithmicCpu.WithinTolerance) failures.Add("対数の輪郭・位置・寸法が CPU と許容差内で一致しません");
            if (standardExpectedVisible && !result.StandardCpu.WithinTolerance)
                failures.Add("標準の輪郭・位置・寸法が CPU と許容差内で一致しません");
            if (!standardExpectedVisible && result.StandardForeground != 0)
                failures.Add("標準のクリップで対象が見えなくなる条件に青い対象が残っています");
            if (requireGpuColorParity && (result.StandardLogarithmicColor.InteriorPixels == 0 ||
                result.StandardLogarithmicColor.InteriorMismatchRate > ColorMismatchTolerance))
                failures.Add("標準と対数の前景の色が許容差内で一致しません");
            result.Passed = failures.Count == 0;
            result.Detail = result.Passed ? "対象の投影形状と、指定した表示条件が一致しました" : string.Join("。", failures);
            return result;
        }

        /// <summary>投影された橙の市松とその位置を3列で確認します。</summary>
        internal void MeasureDecal(ComparisonCapture capture)
        {
            double cpuX = 0;
            bool IsAmber(Color32 color) => color.r > 85 && color.r > color.g + 14 && color.g > color.b + 18;
            for (int i = 0; i < capture.Standard.Length; i++)
            {
                bool standard = IsAmber(capture.Standard[i]);
                bool logarithmic = IsAmber(capture.Logarithmic[i]);
                bool cpu = IsAmber(capture.Reference[i]);
                if (standard) StandardDecalPixels++;
                if (logarithmic) LogarithmicDecalPixels++;
                if (cpu)
                {
                    CpuDecalPixels++;
                    cpuX += i % capture.Width;
                }
                if (standard != logarithmic || logarithmic != cpu) DecalMaskDifferences++;
            }
            if (CpuDecalPixels != 0) CpuDecalCenterX = cpuX / CpuDecalPixels;
            if (Math.Min(StandardDecalPixels, Math.Min(LogarithmicDecalPixels, CpuDecalPixels)) < 4 ||
                DecalMaskDifferences > Math.Max(2, CpuDecalPixels * 0.04))
                Fail("3列の市松の投影範囲が許容差内で一致しません");
        }

        /// <summary>同じ視点の影ありと影なしを引き算し、両 GPU が描いた影の位置を比較します。</summary>
        internal void MeasureShadows(ComparisonCapture capture, ComparisonCapture withoutShadows)
        {
            double standardX = 0, logarithmicX = 0;
            bool Darkened(Color32 lit, Color32 shaded) =>
                lit.r - shaded.r > 12 && lit.g - shaded.g > 12 && lit.b - shaded.b > 12;
            for (int i = 0; i < capture.Standard.Length; i++)
            {
                bool standard = Darkened(withoutShadows.Standard[i], capture.Standard[i]);
                bool logarithmic = Darkened(withoutShadows.Logarithmic[i], capture.Logarithmic[i]);
                if (standard)
                {
                    StandardShadowPixels++;
                    standardX += i % capture.Width;
                }
                if (logarithmic)
                {
                    LogarithmicShadowPixels++;
                    logarithmicX += i % capture.Width;
                }
                if (standard != logarithmic) ShadowMaskDifferences++;
            }
            if (StandardShadowPixels != 0) StandardShadowCenterX = standardX / StandardShadowPixels;
            if (LogarithmicShadowPixels != 0) LogarithmicShadowCenterX = logarithmicX / LogarithmicShadowPixels;
            if (Math.Min(StandardShadowPixels, LogarithmicShadowPixels) < 4 ||
                ShadowMaskDifferences > Math.Max(2, Math.Max(StandardShadowPixels, LogarithmicShadowPixels) * 0.2))
                Fail("標準と対数の影の範囲が許容差内で一致しません");
        }

        private void Fail(string reason)
        {
            Detail = Passed ? reason : Detail + "。" + reason;
            Passed = false;
        }

        private static bool[] TargetMask(Color32[] pixels)
        {
            var mask = new bool[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 color = pixels[i];
                mask[i] = color.b >= 48 && color.b > color.r + 20 && color.b > color.g + 20;
            }
            return mask;
        }

        private static ProjectedShape MeasureShape(bool[] mask, int width, int height)
        {
            int minX = width, minY = height, maxX = -1, maxY = -1, count = 0;
            for (int i = 0; i < mask.Length; i++)
            {
                if (!mask[i]) continue;
                int x = i % width;
                int y = i / width;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
                count++;
            }
            if (count == 0) return new ProjectedShape();
            return new ProjectedShape
            {
                Pixels = count,
                Width = maxX - minX + 1,
                Height = maxY - minY + 1,
                CenterX = (minX + maxX + 1) / 2.0,
                CenterY = (minY + maxY + 1) / 2.0,
            };
        }

        private static ShapeDifference CompareShape(bool[] actual, bool[] expected, ProjectedShape actualShape,
            ProjectedShape expectedShape, int width, int height)
        {
            var difference = new ShapeDifference
            {
                HasBothShapes = actualShape.Pixels > 0 && expectedShape.Pixels > 0,
                WidthDeltaPixels = Math.Abs(actualShape.Width - expectedShape.Width),
                HeightDeltaPixels = Math.Abs(actualShape.Height - expectedShape.Height),
                CenterDeltaXPixels = Math.Abs(actualShape.CenterX - expectedShape.CenterX),
                CenterDeltaYPixels = Math.Abs(actualShape.CenterY - expectedShape.CenterY),
            };
            for (int i = 0; i < expected.Length; i++)
            {
                if (actual[i] || expected[i]) difference.UnionPixels++;
                if (actual[i] == expected[i]) continue;
                difference.DifferentPixels++;
                bool[] missing = actual[i] ? expected : actual;
                if (!HasTargetNeighbor(missing, i, width, height)) difference.UnmatchedPixelsBeyondOnePixel++;
            }
            return difference;
        }

        private static ColorDifference MeasureColor(Color32[] a, Color32[] b, bool[] maskA, bool[] maskB, Color32 background)
        {
            var result = new ColorDifference();
            for (int i = 0; i < a.Length; i++)
            {
                Color32 first = a[i], second = b[i];
                if (!IsForeground(first, background) && !IsForeground(second, background)) continue;
                result.ForegroundPixels++;
                int delta = Math.Max(Math.Abs(first.r - second.r), Math.Max(Math.Abs(first.g - second.g), Math.Abs(first.b - second.b)));
                result.MaxChannelDelta = Math.Max(result.MaxChannelDelta, delta);
                if (delta > ChannelTolerance) result.DifferentPixels++;
                // 輪郭で一方だけが対象を描いた画素を投影形状で評価し、陰影の比較から外します。
                if (maskA[i] != maskB[i]) continue;
                result.InteriorPixels++;
                if (delta > ChannelTolerance) result.DifferentInteriorPixels++;
            }
            result.InteriorMismatchRate = result.DifferentInteriorPixels / (double)Math.Max(1, result.InteriorPixels);
            return result;
        }

        private static bool HasTargetNeighbor(bool[] mask, int index, int width, int height)
        {
            int x = index % width;
            int y = index / width;
            for (int dy = Math.Max(0, y - SilhouetteTolerance); dy <= Math.Min(height - 1, y + SilhouetteTolerance); dy++)
            for (int dx = Math.Max(0, x - SilhouetteTolerance); dx <= Math.Min(width - 1, x + SilhouetteTolerance); dx++)
                if (mask[dy * width + dx]) return true;
            return false;
        }

        private static bool IsForeground(Color32 color, Color32 background) =>
            Math.Abs(color.r - background.r) + Math.Abs(color.g - background.g) + Math.Abs(color.b - background.b) > 30;
    }
}
