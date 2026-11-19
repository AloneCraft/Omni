using System;
using static Omni.Verification.Reference.OmniReferenceGraphPattern;

namespace Omni.Verification.Reference
{
    /// <summary>シュヴァルツシルト時空の光線を double で積分し、降着円盤と背景の色を評価します。</summary>
    internal sealed class OmniReferenceBlackHole
    {
        private const double CriticalImpact = 2.5980762;
        internal double Boundary, InnerRadius, OuterRadius, CoreRadius;
        internal double Temperature, Brightness, Seed, InnerPeriod, Time;
        internal double RingRadius, RingWidth, RingTurbulence, StarBrightness, DiskGain, OpticalDepth;
        internal bool PhotonRing;
        internal int Steps;

        internal D3 Integrate(OmniReferenceScene.Instance instance, D3 origin, D3 ray, D3 nextX, D3 nextY,
            int pixelX, int pixelY, D3 background)
        {
            D3 direction = ray.Normalized();
            double center = D3.Dot(origin, direction);
            double halfChordSquared = center * center - D3.Dot(origin, origin) + 0.25;
            if (halfChordSquared < 0) return background;
            double halfChord = Math.Sqrt(halfChordSquared);
            double enter = Math.Max(-center - halfChord, 0);
            if (-center + halfChord < enter) return background;
            double scale = Boundary * 2;
            double pixelAngle = Math.Max(1e-6,
                Math.Max((nextX.Normalized() - direction).Length, (nextY.Normalized() - direction).Length));
            double footprint = pixelAngle * origin.Length * scale;

            D3 position = (origin + direction * enter) * scale;
            D3 velocity = direction;
            bool entering = D3.Dot(position, velocity) < 0;
            position += velocity * (Hash3(pixelX, pixelY, 977).X * StepLength(position.Length));
            D3 cross = D3.Cross(position, velocity);
            double h2 = D3.Dot(cross, cross);
            double impact = Math.Sqrt(h2) / Boundary;
            D3 emission = D3.Zero;
            double transmittance = 1;
            bool captured = false;
            for (int i = 0; i < Steps; i++)
            {
                double r2 = D3.Dot(position, position);
                double radius = Math.Sqrt(r2);
                double step = StepLength(radius);
                double radiusInPlane = EquatorialRadius(position);
                double halfThickness = 0.06 * radiusInPlane + 0.05;
                if (!PhotonRing && Math.Abs(position.Y) < halfThickness * 4 &&
                    radiusInPlane > InnerRadius * 0.85 && radiusInPlane < OuterRadius * 1.1)
                    step = Math.Min(step, Math.Max(halfThickness * 0.45, 0.025));

                double taper = 1 - Smooth(CoreRadius, Boundary, radius);
                velocity -= position * (1.5 * h2 * step * taper / (r2 * r2 * radius));
                D3 next = position + velocity * step;
                if (!PhotonRing && transmittance > 0.01)
                    IntegrateDisk((position + next) * 0.5, -velocity.Normalized(), step, footprint, ref transmittance, ref emission);
                if (PhotonRing)
                    emission += RingEmission(next, -velocity.Normalized(), footprint) * (transmittance * step * 0.9);

                position = next;
                if (transmittance < 0.003) break;
                double newRadiusSquared = D3.Dot(position, position);
                if (newRadiusSquared < 1)
                {
                    captured = true;
                    break;
                }
                if (newRadiusSquared > Boundary * Boundary * 1.0001 && D3.Dot(position, velocity) > 0) break;
            }
            captured |= entering && h2 < CriticalImpact * CriticalImpact;
            D3 finalDirection = velocity.Normalized();
            double bend = Math.Atan2(D3.Cross(finalDirection, direction).Length, D3.Dot(finalDirection, direction));
            double coverage = captured ? 1 : Smooth(0.4, 1.5, bend / pixelAngle) * (1 - Smooth(0.92, 1, impact));
            double alpha = Math.Max(coverage, 1 - transmittance);

            // 比較シーンの背景は空です。球の外はカメラの背景色、球の中は曲がった星空を合成します。
            D3 sky = !captured && coverage > 0 && StarBrightness > 0
                ? Stars(ToRootDirection(instance, finalDirection), pixelAngle) * (StarBrightness * transmittance * coverage)
                : D3.Zero;
            return emission * (Brightness * (PhotonRing ? 1 : DiskGain)) + sky + background * (1 - alpha);
        }

        private void IntegrateDisk(D3 point, D3 towardObserver, double step, double pixelFootprint,
            ref double transmittance, ref D3 emission)
        {
            double rho = EquatorialRadius(point);
            double thickness = 0.06 * rho + 0.05;
            double vertical = Gaussian(point.Y / thickness);
            if (vertical <= 1e-3 || rho <= InnerRadius * 0.9 || rho >= OuterRadius * 1.05) return;

            double edge = Smooth(OuterRadius, OuterRadius * 0.82, rho) * Smooth(InnerRadius * 0.95, InnerRadius * 1.1, rho);
            double profile = Math.Pow(rho / InnerRadius, -0.75) *
                Math.Pow(Math.Clamp(1 - Math.Sqrt(InnerRadius / rho), 0, 1), 0.25) / 0.488;
            double g = Redshift(point, rho, towardObserver);
            double footprint = Math.Max(pixelFootprint * 0.9, thickness * 0.5);
            double turbulence = Turbulence(point, rho, InnerRadius, footprint, Seed, 3);
            double clump = Math.Clamp(turbulence - 0.15, 0, 1);
            double patchNoise = Turbulence(point * 0.45 + new D3(31, 0, -17), rho, InnerRadius, footprint * 0.45, Seed + 7, 2);
            double patch = Lerp(0.15, 1, Smooth(0.7, 1.3, patchNoise));
            double density = vertical * edge * clump * patch;
            D3 chroma = BlackbodyChroma(Temperature * profile * g * 0.5);
            D3 tint = Mix(new D3(1, 0.3, 0.12), new D3(0.3, 0.5, 1), Math.Clamp((g - 1) * 1.6 + 0.5, 0, 1));
            chroma = Mix(chroma, tint, 0.8 * Math.Clamp(Math.Abs(g - 1) * 3, 0, 1));
            D3 source = chroma * (Math.Pow(Math.Clamp(profile, 0, 1), 3) * (g * g * g) * turbulence * patch);
            double opacity = 1 - Math.Exp(-density * OpticalDepth * step / (thickness * 1.7725));
            emission += source * (transmittance * opacity);
            transmittance *= 1 - opacity;
        }

        private D3 RingEmission(D3 point, D3 towardObserver, double footprint)
        {
            double rho = EquatorialRadius(point), radius = point.Length;
            double shell = Gaussian((rho - RingRadius) / Math.Max(RingWidth, 1e-3)) * Gaussian(point.Y / (0.45 * rho + 0.3));
            if (shell <= 1e-3 || radius <= 1.05) return D3.Zero;
            double g = Redshift(point, radius, towardObserver);
            double turbulence = Turbulence(point, radius, RingRadius, footprint * 0.9, Seed, 2);
            return BlackbodyChroma(Temperature * g) * (g * g * g * shell * turbulence * (0.6 + RingTurbulence * 0.4));
        }

        private double Turbulence(D3 point, double radius, double innerRadius, double footprint, double seed, int octaves)
        {
            double period = InnerPeriod * 3;
            double omega = 2 * Math.PI / InnerPeriod * Math.Pow(Math.Max(radius / innerRadius, 1), -1.5);
            double result = 0;
            for (int phase = 0; phase < 2; phase++)
            {
                double phaseTime = Time / period + 0.5 * phase;
                double epoch = Math.Floor(phaseTime), tau = phaseTime - epoch;
                double weight = 1 - Math.Abs(2 * tau - 1);
                if (weight <= 0) continue;
                double angle = omega * tau * period;
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                var rotated = new D3(cos * point.X + sin * point.Z, point.Y, -sin * point.X + cos * point.Z);
                D3 domain = rotated * 0.9 + (Hash3((int)epoch, phase, (int)seed) - new D3(0.5, 0.5, 0.5)) * 5;
                double noise = Fractal(domain, octaves, footprint, 2.1, 0.55);
                double rings = 0.5 + 0.5 * Math.Sin(radius * 3.1 + noise * 7);
                double ringNoise = Fractal(domain * 0.37 + new D3(17, 17, 17), 2, footprint * 0.37, 2, 0.5);
                double ringStrength = Math.Clamp(0.5 + 0.9 * ringNoise, 0, 1);
                result += (0.55 + 0.7 * (0.5 + 0.5 * noise) * (1 - 0.6 * ringStrength + 0.6 * ringStrength * rings)) * weight;
            }
            return result;
        }

        private static double Redshift(D3 point, double radius, D3 towardObserver)
        {
            double beta = Math.Min(Math.Sqrt(0.5 / Math.Max(radius - 1, 0.05)), 0.95);
            var tangent = new D3(-point.Z, 0, point.X).Normalized();
            double doppler = Math.Sqrt(1 - beta * beta) / (1 - beta * D3.Dot(tangent, towardObserver));
            return doppler * Math.Sqrt(Math.Clamp(1 - 1 / radius, 0, 1));
        }

        private static D3 ToRootDirection(OmniReferenceScene.Instance instance, D3 direction)
        {
            for (int i = instance.Levels.Length - 1; i >= 0; i--)
            {
                DLevel level = instance.Levels[i];
                direction = level.Rotation.Rotate(D3.Mul(level.Scale, direction));
            }
            return direction.Normalized();
        }

        private static D3 Stars(D3 direction, double pixelAngle) =>
            StarLayer(direction, pixelAngle, 40, 0.35, 0) * 1.4 +
            StarLayer(direction, pixelAngle, 120, 0.16, 1) * 0.6 +
            StarLayer(direction, pixelAngle, 360, 0.035, 2) * 0.35;

        private static D3 StarLayer(D3 direction, double pixelAngle, double density, double probability, int layer)
        {
            D3 point = direction * density;
            int x = (int)Math.Floor(point.X), y = (int)Math.Floor(point.Y), z = (int)Math.Floor(point.Z);
            D3 random = Hash3(x + layer * 131, y + 7, z + 3);
            if (random.X > probability) return D3.Zero;
            D3 jitter = Hash3(x + 19, y + layer * 37, z + 101);
            D3 star = (new D3(x + 0.3, y + 0.3, z + 0.3) + jitter * 0.4).Normalized();
            double core = Gaussian((direction - star).Length / Math.Max(pixelAngle * 0.75, 1e-6));
            double magnitude = Math.Pow(random.Y, 10) * 4 + 0.04;
            D3 color = Blackbody(Lerp(3200, 11000, random.Z * random.Z));
            return color * (core * magnitude / Math.Max(D3.Dot(color, new D3(0.2126, 0.7152, 0.0722)), 1e-3));
        }

        private static D3 BlackbodyChroma(double kelvin)
        {
            D3 c = Blackbody(kelvin);
            return c * (1 / Math.Max(c.X, Math.Max(c.Y, Math.Max(c.Z, 1e-4))));
        }

        private static D3 Blackbody(double kelvin)
        {
            double t = Math.Clamp(kelvin, 1000, 40000) * 0.01;
            double r = t <= 66 ? 1 : Math.Clamp(1.29293618 * Math.Pow(t - 60, -0.1332047592), 0, 1);
            double g = Math.Clamp(t <= 66
                ? 0.39008157 * Math.Log(t) - 0.63184144
                : 1.12989086 * Math.Pow(t - 60, -0.0755148492), 0, 1);
            double b = t >= 66 ? 1 : t <= 19 ? 0 : Math.Clamp(0.54320679 * Math.Log(t - 10) - 1.19625409, 0, 1);
            double Linear(double value) => value * value * (value * 0.3 + 0.7);
            return new D3(Linear(r), Linear(g), Linear(b));
        }

        private static double StepLength(double radius) => Math.Clamp(0.08 * radius * radius / (radius + 2), 0.02, 2);
        private static double EquatorialRadius(D3 point) => Math.Sqrt(point.X * point.X + point.Z * point.Z);
    }
}
