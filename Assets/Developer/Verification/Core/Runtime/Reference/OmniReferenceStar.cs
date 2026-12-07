using System;
using static Omni.Verification.Reference.OmniReferenceGraphPattern;

namespace Omni.Verification.Reference
{
    /// <summary>恒星の表面を、比較時刻0で評価します。</summary>
    internal sealed class OmniReferenceStar
    {
        internal D3 BaseColor;
        internal double Brightness, Granules, Contrast, LimbCoefficient, Activity;
        internal double NetworkCells, Differential, RotationPeriod, ColorVariation;
        internal int Seed;

        internal D3 Shade(D3 position, D3 normal, D3 view, double footprint)
        {
            // 時刻0では位相 j=0 の重みが0、j=1 は tau=0.5、epoch=0 です。
            double spin = Differential * position.Y * position.Y * 20 / Math.Max(RotationPeriod, 1) * 2 * Math.PI;
            double cos = Math.Cos(spin), sin = Math.Sin(spin);
            var q = new D3(cos * position.X + sin * position.Z, position.Y, -sin * position.X + cos * position.Z);
            D3 domain = q + (Hash3(0, 1, Seed) - new D3(0.5, 0.5, 0.5)) * 0.02;
            double granules = Convection(domain, Granules, footprint, Seed);
            double network = Convection(domain + new D3(3.1, 3.1, 3.1), NetworkCells, footprint, Seed + 1);
            double mottle = Fractal(domain * 3 + new D3(Seed, Seed, Seed), 5, footprint * 3, 2, 0.55);
            double pattern = 0.62 * granules + 0.1 * network + 0.28 * (0.5 + 0.5 * mottle);
            double activeBand = Gaussian((Math.Abs(q.Y) - 0.42) / 0.16);
            double spotNoise = Noise(domain * 9 + new D3(0, 0, Seed)) * 0.75 +
                Noise(domain * 23 + new D3(Seed, Seed, Seed)) * 0.25;
            double spots = Smooth(0.55 - 0.25 * Activity, 0.75 - 0.25 * Activity, spotNoise) * activeBand * Activity;
            double faculae = Smooth(0.25, 0.55, spotNoise) * activeBand * Activity * (1 - spots);

            double mu = Math.Clamp(D3.Dot(normal, view), 0, 1), limbDistance = 1 - mu;
            double limb = Math.Clamp(1 - LimbCoefficient * limbDistance - 0.25 * LimbCoefficient * limbDistance * limbDistance, 0, 1);
            double intensity = Lerp(1, 0.45 + 1.1 * pattern, Contrast) * (1 - 0.75 * spots);
            intensity += faculae * (0.35 * Math.Pow(limbDistance, 1.5) + 0.55 * ColorVariation);
            double heat = Math.Clamp((intensity - 0.55) / 0.9, 0, 1);
            D3 cool = D3.Mul(BaseColor, new D3(1, 0.55, 0.3));
            D3 hot = Mix(BaseColor, new D3(1, 0.86, 0.45), 0.7);
            D3 tint = Mix(BaseColor, Mix(cool, hot, heat), ColorVariation);
            D3 limbTint = Mix(new D3(1, 1, 1), new D3(1.15, 0.72, 0.5), Math.Pow(limbDistance, 3) * 0.6);
            D3 flareColor = Mix(BaseColor, new D3(1, 0.95, 0.82), 0.7) * (Flares(position) * Activity);
            return (D3.Mul(tint, limbTint) * intensity + flareColor) * (limb * Brightness);
        }

        private double Flares(D3 position)
        {
            double result = 0;
            for (int eventIndex = 0; eventIndex < 6; eventIndex++)
            {
                double period = 18 + 14 * Hash3(eventIndex, 21, Seed).X;
                double age = Hash3(eventIndex, 22, Seed).X * period;
                D3 random = Hash3(eventIndex, 0, Seed + 31);
                double latitude = (random.X > 0.5 ? 1 : -1) * (0.2 + 0.35 * random.Y);
                double longitude = random.Z * 2 * Math.PI;
                var center = new D3(Math.Cos(latitude) * Math.Cos(longitude), Math.Sin(latitude),
                    Math.Cos(latitude) * Math.Sin(longitude));
                if (D3.Dot(position, center) < 0.9) continue;
                D3 axis1 = D3.Cross(center, Math.Abs(center.Y) < 0.95 ? new D3(0, 1, 0) : new D3(1, 0, 0)).Normalized();
                D3 axis2 = D3.Cross(center, axis1);
                D3 delta = position - center;
                double size = 0.09 + 0.07 * random.Y;
                double sx = D3.Dot(delta, axis1) / size, sy = D3.Dot(delta, axis2) / size;
                double angle = random.X * 2 * Math.PI;
                double x = Math.Cos(angle) * sx - Math.Sin(angle) * sy;
                double y = Math.Sin(angle) * sx + Math.Cos(angle) * sy;
                double growth = Lerp(0.35, 1, Smooth(0, 2.5, age));
                double envelope = Smooth(0, 0.6, age) * Math.Exp(-age / 5);
                double loops = 0;
                for (int loop = 0; loop < 4; loop++)
                {
                    double radius = (0.35 + 0.22 * loop) * growth;
                    double ellipticalDistance = Math.Abs(Math.Sqrt(x * x + 4 * y * y) - radius);
                    loops += Gaussian(ellipticalDistance / 0.035) * (y >= 0 ? 1 : 0.25) *
                        (0.7 + 0.3 * Math.Sin(loop * 2.3 + random.Z * 9));
                }
                double kernel = Math.Exp(-(x * x + y * y) / 0.03);
                result += (loops * 0.6 + kernel * 1.5) * envelope;
            }
            return result;
        }

        private static double Convection(D3 point, double cells, double footprint, int seed)
        {
            double frequency = cells / (2 * Math.PI);
            double weight = Math.Clamp(1.5 - 2 * frequency * footprint * 0.7, 0, 1);
            if (weight <= 0) return 0.5;
            D3 offset = (Hash3(0, 5, seed) - new D3(0.5, 0.5, 0.5)) * 7;
            (double first, double second) = CellularDistance(point * frequency + offset);
            double value = Smooth(0, 0.7, second - first) * (1 - 0.45 * first * first);
            return Lerp(0.5, value, weight);
        }

        private static (double First, double Second) CellularDistance(D3 point)
        {
            int x = (int)Math.Floor(point.X), y = (int)Math.Floor(point.Y), z = (int)Math.Floor(point.Z);
            var fraction = new D3(point.X - x, point.Y - y, point.Z - z);
            double first = 8, second = 8;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                D3 h = Hash3(x + dx, y + dy, z + dz);
                var offset = new D3(
                    dx + 0.1 + h.X * 0.8 + 0.18 * Math.Sin(h.Z * 6.2831),
                    dy + 0.1 + h.Y * 0.8 + 0.18 * Math.Sin(h.X * 6.2831),
                    dz + 0.1 + h.Z * 0.8 + 0.18 * Math.Sin(h.Y * 6.2831));
                D3 delta = offset - fraction;
                double distance = D3.Dot(delta, delta);
                if (distance < first)
                {
                    second = first;
                    first = distance;
                }
                else if (distance < second) second = distance;
            }
            return (Math.Sqrt(first), Math.Sqrt(second));
        }
    }
}
