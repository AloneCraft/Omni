using System;
using static Omni.Verification.Reference.OmniReferenceGraphPattern;

namespace Omni.Verification.Reference
{
    /// <summary>比較時刻を固定した惑星状星雲の放射を、物体座標で積分します。</summary>
    internal sealed class OmniReferenceNebula
    {
        internal D3 OuterColor, InnerColor;
        internal double Brightness, Density, Radius, Width, Thickness, Knots, Seed;
        internal int Steps;

        internal D3 Integrate(D3 origin, D3 ray, D3 nextX, D3 nextY, int x, int y)
        {
            D3 direction = ray.Normalized();
            double b = D3.Dot(origin, direction);
            double discriminant = b * b - D3.Dot(origin, origin) + 0.25;
            if (discriminant <= 0) return D3.Zero;
            double halfChord = Math.Sqrt(discriminant);
            double enter = Math.Max(0, -b - halfChord), exit = -b + halfChord;
            if (exit <= enter) return D3.Zero;

            double pixelAngle = Math.Max(1e-6,
                Math.Max((nextX.Normalized() - direction).Length, (nextY.Normalized() - direction).Length));
            double jitter = Fraction(52.9829189 * Fraction(x * 0.06711056 + y * 0.00583715));
            double step = (exit - enter) / Steps;
            D3 emission = D3.Zero;
            for (int i = 0; i < Steps; i++)
            {
                double s = enter + (i + jitter) * step;
                D3 q = (origin + direction * s) * 2;
                double radius = Math.Sqrt(q.X * q.X + q.Z * q.Z);
                double shell = Gaussian((radius - Radius) / Math.Max(Width, 1e-3)) * Gaussian(q.Y / (Thickness + 0.2 * radius));
                double pattern = Fractal(q * 5 + new D3(0, 0, Seed), 5, pixelAngle * Math.Max(s, 1e-4) * 10, 2.1, 0.55);
                double density = shell * (0.9 + 0.35 * pattern);
                if (Knots != 0)
                {
                    double noise = Noise(new D3(Math.Atan2(q.Z, q.X) * 18, radius * 4, q.Y * 3 + Seed));
                    density += Math.Pow(Math.Clamp(0.5 + noise * 0.5, 0, 1), 6) * Knots *
                        Smooth(0.3, 0.9, radius) * Smooth(1, 0.8, radius);
                }
                double mix = Smooth(Radius - 0.15, Radius + 0.2, radius);
                var shellColor = InnerColor * (1 - mix) + OuterColor * mix;
                double inner = Gaussian(radius / Math.Max(Radius * 0.8, 0.05)) * Gaussian(q.Y / 0.4);
                double star = Math.Exp(-D3.Dot(q, q) / 0.0004) * 4;
                emission += shellColor * density + InnerColor * (inner * 0.35) + new D3(0.8, 0.9, 1) * star;
            }
            return emission * (Density * Brightness * step * 2);
        }
    }

    /// <summary>手続き生成 Graph の比較で共有する、シード固定の模様の計算です。</summary>
    internal static class OmniReferenceGraphPattern
    {
        internal static double Fractal(D3 point, int octaves, double footprint, double lacunarity, double gain)
        {
            double sum = 0, norm = 0, amplitude = 0.5, frequency = 1;
            for (int octave = 0; octave < octaves; octave++)
            {
                double weight = Math.Clamp(1.5 - 2 * frequency * footprint, 0, 1);
                if (weight <= 0) break;
                double offset = octave * 17.13;
                sum += amplitude * weight * Noise(point * frequency + new D3(offset, offset, offset));
                norm += amplitude;
                amplitude *= gain;
                frequency *= lacunarity;
            }
            return norm > 0 ? sum / norm : 0;
        }

        internal static double Noise(D3 point)
        {
            int x = (int)Math.Floor(point.X), y = (int)Math.Floor(point.Y), z = (int)Math.Floor(point.Z);
            var f = new D3(point.X - x, point.Y - y, point.Z - z);
            double ux = Quintic(f.X), uy = Quintic(f.Y), uz = Quintic(f.Z);
            double Plane(int dz)
            {
                double bottom = Lerp(Corner(0, 0, dz), Corner(1, 0, dz), ux);
                double top = Lerp(Corner(0, 1, dz), Corner(1, 1, dz), ux);
                return Lerp(bottom, top, uy);
            }
            double Corner(int dx, int dy, int dz)
                => D3.Dot(Hash3(x + dx, y + dy, z + dz) * 2 - new D3(1, 1, 1), f - new D3(dx, dy, dz));
            return Lerp(Plane(0), Plane(1), uz) * 1.6;
        }

        internal static D3 Hash3(int x, int y, int z)
        {
            // GPU と同じ32ビットの PCG で格子を作り、実数演算は CPU の double で行います。
            unchecked
            {
                uint a = (uint)x * 1664525u + 1013904223u;
                uint b = (uint)y * 1664525u + 1013904223u;
                uint c = (uint)z * 1664525u + 1013904223u;
                a += b * c;
                b += c * a;
                c += a * b;
                a ^= a >> 16;
                b ^= b >> 16;
                c ^= c >> 16;
                a += b * c;
                b += c * a;
                c += a * b;
                const double ToUnit = 1.0 / 4294967296.0;
                return new D3(a * ToUnit, b * ToUnit, c * ToUnit);
            }
        }

        internal static double Fraction(double value) => value - Math.Floor(value);
        internal static double Gaussian(double value) => Math.Exp(-value * value);
        internal static double Lerp(double a, double b, double t) => a + (b - a) * t;
        internal static D3 Mix(D3 a, D3 b, double t) => a + (b - a) * t;
        private static double Quintic(double t) => t * t * t * (t * (t * 6 - 15) + 10);

        internal static double Smooth(double low, double high, double value)
        {
            double t = Math.Clamp((value - low) / (high - low), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
