using System;
using UnityEngine;

namespace Omni.SolarSystem.Exploration
{
    /// <summary>SolarSystemの近中遠が共有する静止氷粒。座標は土星の環面での物理メートル。</summary>
    internal static class SaturnRingParticleField
    {
        internal const int PeriodTiles = 16, GrainsPerTile = 2;
        internal const double TileMeters = 16, PeriodMeters = TileMeters * PeriodTiles;
        internal const double DetailRadius = 512, DetailFadeStart = 384;
        internal const double InnerRadius = 74658000, OuterRadius = 136780000;
        internal static double MeanOpticalDepth => ComputeMean();

        internal readonly struct Grain
        {
            internal readonly double X, Y, Z;
            internal readonly float Radius;
            internal readonly ulong Id;
            internal readonly uint Seed;
            internal Grain(double x, double y, double z, float radius, ulong id, uint seed)
            { X = x; Y = y; Z = z; Radius = radius; Id = id; Seed = seed; }
        }

        internal static long Tile(double meters) => checked((long)Math.Floor(meters / TileMeters));
        private static int Wrap(long value) => (int)((value % PeriodTiles + PeriodTiles) % PeriodTiles);
        private static uint Next(ref uint state)
        { unchecked { state ^= state << 13; state ^= state >> 17; state ^= state << 5; return state; } }
        private static float Unit(ref uint state) => (Next(ref state) >> 8) * (1f / 16777216f);

        /// <summary>cameraを引数に持たない。周期は遠景atlasと一致し、絶対tileとslotはIDへ保持する。</summary>
        internal static Grain GrainAt(long tileX, long tileZ, int slot)
        {
            if (slot < 0 || slot >= GrainsPerTile) { throw new ArgumentOutOfRangeException(nameof(slot)); }
            if(tileX<-(1L<<24)||tileX>=(1L<<24)||tileZ<-(1L<<24)||tileZ>=(1L<<24)){throw new ArgumentOutOfRangeException(nameof(tileX),"Saturn field tile outside its physical domain");}
            uint state = (uint)(1 + Wrap(tileX) * 193 + Wrap(tileZ) * 977 + slot * 7919);
            Next(ref state); Next(ref state);
            double x = tileX * TileMeters + Unit(ref state) * TileMeters;
            double z = tileZ * TileMeters + Unit(ref state) * TileMeters;
            float radius = 0.35f + Unit(ref state) * 2.65f;
            double y = (Unit(ref state) * 2 - 1) * 2;
            uint seed = Next(ref state);
            ulong id;
            // 環の有限領域では25bit/軸とslotを衝突なく保存できる。周期seedと粒IDを混同しない。
            id=((ulong)(tileX&0x1FFFFFFL)<<26)|((ulong)(tileZ&0x1FFFFFFL)<<1)|(uint)slot;
            return new Grain(x, y, z, radius, id, seed);
        }

        /// <summary>画面上の粒直径pxとcameraからの物理距離m。x=VG、y=2D粒、z=遠景。</summary>
        internal static Vector3 Weights(double pixels, double distance)
        {
            double resolved = Smooth((pixels - 0.3) / 1.2);
            double near = Smooth((pixels - 24) / 16);
            return new Vector3((float)(resolved * near), (float)(resolved * (1 - near)), (float)(1 - resolved));
        }
        internal static double Smooth(double value) { double t = Math.Clamp(value, 0, 1); return t * t * (3 - 2 * t); }
        internal static double WindowStart(double projection) => Math.Max(384, projection * .5 + 16);
        internal static double WindowEnd(double projection) => WindowStart(projection) + 128;
        internal static double MaximumResolvedDistance(double projection) => 6 * projection / .3 + 16;

        /// <summary>NASAの画像の不透明度と独立に、全表現へ同じ半径方向の粒密度を与える。</summary>
        internal static double BandDensity(double radius)
        {
            if (radius < InnerRadius || radius > OuterRadius) { return 0; }
            double density = radius < 92000000 ? 0.3 : radius < 117580000 ? 1 : radius < 122170000 ? 0.025 : 0.65;
            return density * (0.8 + 0.2 * Math.Sin(radius / 15000));
        }
        private static double ComputeMean()
        {
            double sum = 0;
            for (int x = 0; x < PeriodTiles; x++)
            for (int z = 0; z < PeriodTiles; z++)
            for (int k = 0; k < GrainsPerTile; k++) { var g = GrainAt(x, z, k); sum += Math.PI * g.Radius * g.Radius*SaturnRingAppearance.AreaFactor(g.Seed); }
            return sum / (PeriodMeters * PeriodMeters);
        }

        /// <summary>同じ粒の投影断面積を周期境界をまたいで加算する。mipの平均は保存量になる。</summary>
        internal static float[] BuildOpticalDepthAtlas(int resolution)
            => BuildOpticalDepthAtlas(resolution,out _);
        internal static float[] BuildOpticalDepthAtlas(int resolution,out float[] radiusWeighted)
        {
            if (resolution < 16 || resolution > 2048) { throw new ArgumentOutOfRangeException(nameof(resolution)); }
            var result = new float[resolution * resolution];
            radiusWeighted=new float[result.Length];
            double scale = resolution / PeriodMeters;
            for (int x = 0; x < PeriodTiles; x++)
            for (int z = 0; z < PeriodTiles; z++)
            for (int k = 0; k < GrainsPerTile; k++)
            {
                var grain = GrainAt(x, z, k); double cx = grain.X * scale, cz = grain.Z * scale, r = grain.Radius * scale*Math.Sqrt(SaturnRingAppearance.AreaFactor(grain.Seed));
                for (int py = (int)Math.Floor(cz - r - 1); py <= Math.Ceiling(cz + r + 1); py++)
                for (int px = (int)Math.Floor(cx - r - 1); px <= Math.Ceiling(cx + r + 1); px++)
                {
                    double coverage = 0;
                    for (int sy = 0; sy < 4; sy++) for (int sx = 0; sx < 4; sx++)
                    { double dx = px + (sx + .5) / 4 - cx, dz = py + (sy + .5) / 4 - cz; if (dx * dx + dz * dz <= r * r) { coverage += 1.0 / 16; } }
                    int ix = (px % resolution + resolution) % resolution, iz = (py % resolution + resolution) % resolution;
                    result[iz * resolution + ix] += (float)coverage;
                    radiusWeighted[iz * resolution + ix] += (float)(coverage*grain.Radius*Math.Sqrt(SaturnRingAppearance.AreaFactor(grain.Seed)));
                }
            }
            return result;
        }
    }
}
