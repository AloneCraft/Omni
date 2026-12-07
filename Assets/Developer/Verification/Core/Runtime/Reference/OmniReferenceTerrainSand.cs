using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Verification.Reference
{
    /// <summary>砂塵比較の固定フレームを、CPU の物理座標と床深度で描きます。</summary>
    [DisallowMultipleComponent]
    public sealed class OmniReferenceTerrainSand : MonoBehaviour
    {
        [SerializeField] private TextAsset m_Snapshot;
        [SerializeField] private Texture2D m_Noise;
        [SerializeField] private Texture2D m_TerrainColor;
        [SerializeField] private float m_Alpha;
        [SerializeField] private Vector4 m_Tint;
        private TextAsset m_Parsed;
        private Snapshot m_Data;

        [Serializable]
        private sealed class Snapshot
        {
            public Sample[] samples;
        }

        [Serializable]
        private sealed class Sample
        {
            public float[] position, velocity;
            public float age, lifetime;
            public int id;
            public uint systemSeed;
        }

        internal readonly struct Fragment
        {
            internal readonly double Depth, Alpha, SoftDistance;
            internal readonly D3 Color;

            internal Fragment(double depth, double alpha, double softDistance, D3 color)
            {
                Depth = depth;
                Alpha = alpha;
                SoftDistance = softDistance;
                Color = color;
            }
        }

        internal readonly struct Particle
        {
            internal readonly D3 Center, Direction;
            internal readonly double Opacity;
            internal readonly D3 Color;
            internal readonly double Offset, SoftDistance;

            internal Particle(D3 center, D3 direction, double opacity, D3 color, double offset, double softDistance)
            {
                Center = center;
                Direction = direction;
                Opacity = opacity;
                Color = color;
                Offset = offset;
                SoftDistance = softDistance;
            }
        }

        /// <summary>同じ固定フレームから取得した位置・速度・寿命を参照します。</summary>
        public void Configure(TextAsset snapshot, Texture2D noise, Texture2D terrainColor, float alpha, Vector4 tint)
        {
            m_Snapshot = snapshot;
            m_Noise = noise;
            m_TerrainColor = terrainColor;
            m_Alpha = alpha;
            m_Tint = tint;
        }

        internal void Capture(OmniReferenceScene scene, Transform root)
        {
            if (m_Snapshot == null) return;
            if (m_Parsed != m_Snapshot)
            {
                m_Data = JsonUtility.FromJson<Snapshot>(m_Snapshot.text);
                m_Parsed = m_Snapshot;
            }
            if (m_Data?.samples == null) return;
            scene.TerrainSandNoise = OmniReferenceScene.TextureOf(m_Noise);
            var terrainColor = OmniReferenceScene.TextureOf(m_TerrainColor);
            if (scene.TerrainSandNoise == null || terrainColor == null)
                throw new InvalidOperationException("砂塵の CPU 見本用のテクスチャを読み取れません。");
            foreach (Sample sample in m_Data.samples)
            {
                Vector3 position = root.InverseTransformPoint(new Vector3(sample.position[0], sample.position[1], sample.position[2]));
                Vector3 velocity = root.InverseTransformVector(new Vector3(sample.velocity[0], sample.velocity[1], sample.velocity[2]));
                var center = new D3(position.x, position.y, position.z);
                var direction = new D3(velocity.x, velocity.y, velocity.z).Normalized();
                if (direction.Length == 0 || sample.lifetime <= 0) continue;
                double cameraDistance = scene.Camera.Rotation.Conjugate.Rotate(center - scene.Camera.Position).Z;
                uint seed = (uint)sample.id ^ sample.systemSeed;
                // 砂塵 Graph の定数 Random Operator の seed と範囲。systemSeed は同じ粒子フレームから取得します。
                double fadeStart = 1 + 1.5 * VfxFixedRandom(seed ^ 220u);
                double fade = Math.Clamp((cameraDistance - fadeStart) / (48 - fadeStart), 0, 1);
                double normalizedAge = sample.age / sample.lifetime;
                double ageFade = normalizedAge < 0.10
                    ? Hermite(normalizedAge / 0.10, 0, 0.997, 2.824, 0)
                    : Hermite(Math.Clamp((normalizedAge - 0.68) / 0.32, 0, 1), 0.998, 0, 0, -1.403);
                double[] color = terrainColor.Sample((sample.position[0] + 108.3) / 216.6,
                    (sample.position[2] + 265.79) / 216.7, 0);
                var tint = new D3(color[0] * m_Tint.x, color[1] * m_Tint.y, color[2] * m_Tint.z);
                double random = VfxFixedRandom(seed ^ 263u);
                double softDistance = 1 + 0.5 * VfxFixedRandom(seed ^ 153u);
                double alpha = m_Alpha * fade * ageFade * (0.76 + 0.24 * VfxFixedRandom(seed ^ 352u));
                scene.TerrainSand.Add(new Particle(center, direction, alpha, tint, 0.1 * (2 + 3 * random),
                    softDistance));
            }
            scene.Notes.Add("砂塵の投影・床深度は CPU 計算。同じ粒子乱数とテクスチャを使用。LOD・色のサンプリングは近似");
        }

        internal static List<Fragment>[] Rasterize(OmniReferenceScene scene, D3 scale, int width, int height)
        {
            var pixels = new List<Fragment>[width * height];
            var camera = scene.Camera;
            DQuat inverse = camera.Rotation.Conjugate;
            foreach (Particle particle in scene.TerrainSand)
            {
                if (particle.Opacity <= 0) continue;
                D3 center = inverse.Rotate(particle.Center - camera.Position);
                D3 axisY = inverse.Rotate(particle.Direction);
                D3 cross = D3.Cross(axisY, center);
                D3 axisX = cross.Length > 1e-8 ? cross.Normalized() : inverse.Rotate(new D3(1, 0, 0));
                D3 normal = D3.Cross(axisX, axisY);
                // VFX の Quad は size 4、scale (1, 2)。半幅2 m、半高4 mです。
                D3 horizontal = axisX * 2, vertical = axisY * 4;
                D3 a = center - horizontal - vertical, b = center + horizontal - vertical;
                D3 c = center + horizontal + vertical, d = center - horizontal + vertical;
                double nearest = Math.Min(Math.Min(a.Z, b.Z), Math.Min(c.Z, d.Z));
                if (Math.Max(Math.Max(a.Z, b.Z), Math.Max(c.Z, d.Z)) < camera.Near) continue;
                int left = 0, right = width, bottom = 0, top = height;
                if (nearest >= camera.Near)
                {
                    a = Project(a); b = Project(b); c = Project(c); d = Project(d);
                    D3 min = D3.Min(D3.Min(a, b), D3.Min(c, d));
                    D3 max = D3.Max(D3.Max(a, b), D3.Max(c, d));
                    left = (int)Math.Clamp(Math.Floor(min.X), 0, width);
                    right = (int)Math.Clamp(Math.Ceiling(max.X), 0, width);
                    bottom = (int)Math.Clamp(Math.Floor(min.Y), 0, height);
                    top = (int)Math.Clamp(Math.Ceiling(max.Y), 0, height);
                }
                double plane = D3.Dot(normal, center);
                var noise = scene.TerrainSandNoise;
                double lod = Math.Max(0, Math.Log(Math.Max(noise.Width * 2.7 / Math.Max(1, right - left),
                    noise.Height * 0.8 / Math.Max(1, top - bottom)), 2));
                for (int y = bottom; y < top; y++)
                for (int x = left; x < right; x++)
                {
                    var ray = new D3(((x + 0.5) * 2 / width - 1) / scale.X,
                        ((y + 0.5) * 2 / height - 1) / scale.Y, 1);
                    double facing = D3.Dot(normal, ray);
                    if (Math.Abs(facing) < 1e-12) continue;
                    double depth = plane / facing;
                    if (depth < camera.Near) continue;
                    D3 local = ray * depth - center;
                    double u = D3.Dot(local, axisX) * 0.25 + 0.5, v = D3.Dot(local, axisY) * 0.125 + 0.5;
                    if (u < 0 || u > 1 || v < 0 || v > 1) continue;
                    double alpha = SampleTransparency(noise, lod, u, v, particle.Offset) * particle.Opacity;
                    if (alpha <= 0) continue;
                    int pixel = y * width + x;
                    (pixels[pixel] ??= new List<Fragment>()).Add(new Fragment(depth, alpha, particle.SoftDistance, particle.Color));
                }
            }
            foreach (List<Fragment> fragments in pixels)
                fragments?.Sort((a, b) => b.Depth.CompareTo(a.Depth));
            return pixels;

            D3 Project(D3 p) => new((1 + p.X * scale.X / p.Z) * width * 0.5,
                (1 + p.Y * scale.Y / p.Z) * height * 0.5, p.Z);
        }

        internal static bool Composite(List<Fragment> fragments, double opaqueDepth, ref D3 color)
        {
            if (fragments == null) return false;
            bool hit = false;
            foreach (Fragment fragment in fragments)
            {
                if (fragment.Depth > opaqueDepth) continue;
                double alpha = fragment.Alpha * Smooth(-1.45, 1, opaqueDepth - fragment.Depth - fragment.SoftDistance);
                if (alpha <= 0) continue;
                color = color * (1 - alpha) + fragment.Color * alpha;
                hit = true;
            }
            return hit;
        }

        private static double SampleTransparency(OmniReferenceScene.TextureData noise, double lod,
            double u, double v, double offset)
        {
            double scrollU = u + offset, scrollV = v - offset;
            double[] texel = noise.Sample(u * 2.7 + offset, v * 0.8 - offset, lod);
            double shift = texel[0] * 0.78 - 0.31;
            double sphere = Sphere(u + shift - 0.63, v + shift - 0.62, 0, 0.02, 0.5);
            double envelope = Smooth(0, 1, Sphere(u - 0.5, v - 0.5, 0.5, 0.37, 0.67));
            double fine = ValueNoise((scrollU + 0.18) * 550, (scrollV + 0.18) * 550) / 8 +
                ValueNoise((scrollU + 0.18) * 275, (scrollV + 0.18) * 275) / 4 +
                ValueNoise((scrollU + 0.18) * 137.5, (scrollV + 0.18) * 137.5) / 2;
            double broad = Smooth(0.49, 0.77, GradientNoise((scrollU + 0.30) * 2.83, (scrollV + 0.30) * 2.83));
            double holes = Voronoi((scrollU * 0.21 + offset * 0.2) * 4.02,
                (scrollV * 1.08 - offset * 0.2) * 4.02);
            return (Smooth(0.03, 0.67, (0.19 * broad + sphere * texel[1]) * envelope) +
                envelope * fine * 0.13) * Math.Min(1, 1.37 * holes);
        }

        private static double Sphere(double x, double y, double z, double radius, double hardness) =>
            1 - Math.Clamp((Math.Sqrt(x * x + y * y + z * z) - radius) / (1 - hardness), 0, 1);

        private static double Voronoi(double x, double y)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            double best = 8;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                uint hx = HashBits(ix + dx, iy + dy);
                uint hy = (uint)(iy + dy) ^ 1103515245u ^ (hx << 3);
                double px = ix + dx + 0.5 + 0.5 * Math.Sin(Unit(hy) * 1.17) - x;
                double py = iy + dy + 0.5 + 0.5 * Math.Cos(Unit(hx) * 1.17) - y;
                best = Math.Min(best, px * px + py * py);
            }
            return Math.Sqrt(best);
        }

        private static double ValueNoise(double x, double y)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            double u = Smooth(0, 1, x - ix), v = Smooth(0, 1, y - iy);
            return Lerp(Lerp(Hash(ix, iy), Hash(ix + 1, iy), u),
                Lerp(Hash(ix, iy + 1), Hash(ix + 1, iy + 1), u), v);
        }

        private static double GradientNoise(double x, double y)
        {
            // Shader Graph の Gradient Noise は、格子方向と距離の内積を5次曲線で補間します。
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            double u = x - ix, v = y - iy;
            double a = Lerp(GradientDot(ix, iy, u, v), GradientDot(ix, iy + 1, u, v - 1), Quintic(v));
            double b = Lerp(GradientDot(ix + 1, iy, u - 1, v), GradientDot(ix + 1, iy + 1, u - 1, v - 1), Quintic(v));
            return 0.5 + Lerp(a, b, Quintic(u));
        }

        private static double GradientDot(int x, int y, double u, double v)
        {
            double hash = Hash(x, y);
            double a = hash - Math.Floor(hash + 0.5), b = Math.Abs(hash) - 0.5;
            return (a * u + b * v) / Math.Sqrt(a * a + b * b);
        }

        private static double Quintic(double t) => t * t * t * (t * (6 * t - 15) + 10);

        private static double Hash(int x, int y) => Unit(HashBits(x, y));
        private static double Unit(uint value) => (value >> 8) / 16777215.0;

        private static double VfxFixedRandom(uint seed)
        {
            unchecked
            {
                // VFXCommon.hlsl の FixedRand（RAND_24BITS=0）。
                seed = ((seed >> 16) ^ seed) * 0x45d9f3bu;
                seed = ((seed >> 16) ^ seed) * 0x45d9f3bu;
                return (((seed >> 16) ^ seed) >> 9) / 8388608.0;
            }
        }

        private static uint HashBits(int x, int y)
        {
            unchecked
            {
                uint b = (uint)y ^ 1103515245u;
                uint a = ((uint)x + b) * b;
                return (a ^ (a >> 5)) * 0x27d4eb2du;
            }
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        private static double Hermite(double t, double a, double b, double inSlope, double outSlope) =>
            Lerp(a, b, t * t * (3 - 2 * t)) + t * (1 - t) * (inSlope * (1 - t) - outSlope * t);

        private static double Smooth(double from, double to, double value)
        {
            double t = Math.Clamp((value - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}
