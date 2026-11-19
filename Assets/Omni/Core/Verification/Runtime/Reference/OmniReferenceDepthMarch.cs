using System;

namespace Omni.Verification.Reference
{
    /// <summary>固定時刻の全画面 Graph の球とトーラスを光線で評価します。</summary>
    internal sealed class OmniReferenceDepthMarch
    {
        private static readonly D3 s_Light = new D3(0.4, 0.8, -0.45).Normalized();
        private static readonly D3 s_SphereColor = new D3(1, 0.55, 0.2);
        private static readonly D3 s_TorusColor = new D3(0.2, 0.8, 0.85);
        internal D3 RootPosition, RootScale, SphereCenter, TorusCenter;
        internal DQuat RootRotation;
        internal double SphereRadius, TorusRadius, MaxDistance;
        internal int Steps;

        internal bool TryTrace(D3 origin, D3 ray, double near, double meshDepth, out D3 color, out double depth)
        {
            color = default;
            depth = double.PositiveInfinity;
            D3 worldOrigin = RootPosition + RootRotation.Rotate(D3.Mul(RootScale, origin));
            D3 worldRay = RootRotation.Rotate(D3.Mul(RootScale, ray));
            double length = worldRay.Length;
            D3 direction = worldRay.Normalized();
            double limit = Math.Min(MaxDistance, meshDepth * length);
            double t = 0;
            for (int step = 0; step < Steps && t <= limit; step++)
            {
                D3 p = worldOrigin + direction * t;
                (double sphere, double torus) = Distances(p);
                double distance = Math.Min(sphere, torus);
                if (distance < 0.001 * Math.Max(t, 1))
                {
                    depth = Math.Max(t / length, 1e-4);
                    if (depth < near) return false;
                    const double delta = 0.001;
                    D3 normal = new D3(
                        Distance(p + new D3(delta, 0, 0)) - distance,
                        Distance(p + new D3(0, delta, 0)) - distance,
                        Distance(p + new D3(0, 0, delta)) - distance).Normalized();
                    double diffuse = Math.Clamp(D3.Dot(normal, s_Light), 0, 1);
                    double rim = Math.Pow(1 - Math.Clamp(D3.Dot(normal, -direction), 0, 1), 3) * 0.35;
                    D3 albedo = sphere <= torus ? s_SphereColor : s_TorusColor;
                    color = albedo * (0.12 + 0.88 * diffuse) + new D3(rim, rim, rim);
                    return true;
                }
                t += distance;
            }
            return false;
        }

        private double Distance(D3 point)
        {
            (double sphere, double torus) = Distances(point);
            return Math.Min(sphere, torus);
        }

        private (double Sphere, double Torus) Distances(D3 point)
        {
            D3 q = point - TorusCenter;
            double fromRing = Math.Sqrt(q.X * q.X + q.Z * q.Z) - TorusRadius;
            return ((point - SphereCenter).Length - SphereRadius,
                Math.Sqrt(fromRing * fromRing + q.Y * q.Y) - TorusRadius * 0.22);
        }
    }
}
