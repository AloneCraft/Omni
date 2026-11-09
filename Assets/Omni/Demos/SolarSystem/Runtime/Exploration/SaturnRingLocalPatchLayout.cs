using System;
using UnityEngine;

namespace Omni.SolarSystem.Candidate
{
    /// <summary>
    /// 旧32m配置候補の決定論的なレイアウト。現行の距離別描画はSaturnRingParticleFieldを使用する。
    /// 位置入力は Logical で Saturn 中心との差を計算した後の環面座標（メートル）を想定します。
    /// </summary>
    public static class SaturnRingLocalPatchLayout
    {
        public const int Seed = 20261029;
        public const int ItemsPerTile = 2;
        public const double TileWidthMeters = 16.0;
        public const double PatchRadiusMeters = 32.0;
        public const double NearVisibilityRadiusMeters = 32.0;
        public const double EdgeFadeMeters = 8.0;
        public const double MinimumCameraSurfaceClearanceMeters = 5.0;
        public const float MinimumRockRadiusMeters = 0.35f;
        public const float MaximumRockRadiusMeters = 3.0f;

        // SaturnRingTable のC環内縁、A環外縁、F環。半径検査にはメートルの物理差を使います。
        public const double InnerRingRadiusMeters = 74658000.0;
        public const double OuterRingRadiusMeters = 136780000.0;
        public const double RingHalfThicknessMeters = 2.0;

        /// <summary>
        /// カメラ位置を含む安定した16mタイルの岩配置を返します。
        /// ringX/ringZ は土星中心からの Logical 差を環面基底へ射影した double メートル値です。
        /// </summary>
        public static Rock[] BuildTile(long tileX, long tileZ, double cameraRingX, double cameraRingZ, double cameraRingY)
        {
            if (!IsFinite(cameraRingX) || !IsFinite(cameraRingY) || !IsFinite(cameraRingZ))
                throw new ArgumentOutOfRangeException(nameof(cameraRingX), "環面座標は有限値である必要があります。");
            double cameraRadius = Math.Sqrt(cameraRingX * cameraRingX + cameraRingZ * cameraRingZ);
            if (cameraRadius < InnerRingRadiusMeters - PatchRadiusMeters || cameraRadius > OuterRingRadiusMeters + PatchRadiusMeters ||
                Math.Abs(cameraRingY) > RingHalfThicknessMeters + PatchRadiusMeters)
                return Array.Empty<Rock>();

            double tileOriginX = tileX * TileWidthMeters;
            double tileOriginZ = tileZ * TileWidthMeters;
            var random = new StableRandom(Hash(tileX, tileZ));
            var rocks = new Rock[ItemsPerTile];
            int accepted = 0;
            // 候補スロットを先に固定する。カメラ依存の棄却で後続IDや位置を変えない。
            for (int slot = 0; slot < ItemsPerTile; slot++)
            {
                double localX = random.Range(-TileWidthMeters * 0.5, TileWidthMeters * 0.5);
                double localZ = random.Range(-TileWidthMeters * 0.5, TileWidthMeters * 0.5);
                double physicalX = tileOriginX + localX;
                double physicalZ = tileOriginZ + localZ;
                double radialDistance = Math.Sqrt(physicalX * physicalX + physicalZ * physicalZ);

                float radius = random.Range(MinimumRockRadiusMeters, MaximumRockRadiusMeters);
                float height = random.Range((float)-RingHalfThicknessMeters, (float)RingHalfThicknessMeters);
                float rotation = random.Range(0f, Mathf.PI * 2f);
                float tilt = random.Range(-0.22f, 0.22f);
                Color tint = random.Next01() < 0.62f
                    ? new Color(0.58f, 0.73f, 0.82f, 1f)
                    : new Color(0.30f, 0.27f, 0.24f, 1f);

                if (radialDistance < InnerRingRadiusMeters || radialDistance > OuterRingRadiusMeters) continue;

                // カメラからタイル原点までの差だけをdoubleで求めてからfloat化し、巨大なSaturn座標をfloatへ変換しません。
                double offsetX = tileOriginX - cameraRingX;
                double offsetZ = tileOriginZ - cameraRingZ;
                if (Math.Abs(offsetX) > PatchRadiusMeters + TileWidthMeters || Math.Abs(offsetZ) > PatchRadiusMeters + TileWidthMeters)
                    continue;
                double relativeX = offsetX + localX;
                double relativeY = height - cameraRingY;
                double relativeZ = offsetZ + localZ;
                double centerDistance = Math.Sqrt(relativeX * relativeX + relativeY * relativeY + relativeZ * relativeZ);
                if (centerDistance < radius + MinimumCameraSurfaceClearanceMeters) continue;
                if (centerDistance > NearVisibilityRadiusMeters) continue;

                float fade = EdgeFade(cameraRingX, cameraRingY, cameraRingZ, physicalX, height, physicalZ);
                rocks[accepted++] = new Rock(
                    new Vector3((float)relativeX, (float)relativeY, (float)relativeZ),
                    radius, rotation, tilt, tint, fade, Hash(tileX, tileZ) ^ ((uint)(slot + 1) * 0x9E3779B9u));
            }

            if (accepted == rocks.Length) return rocks;
            Array.Resize(ref rocks, accepted);
            return rocks;
        }

        /// <summary>近接可視球の中心24mまでは不透明度1、外側8mで0へ落とします。</summary>
        public static float EdgeFade(double cameraRingX, double cameraRingY, double cameraRingZ, double rockX, double rockY, double rockZ)
        {
            double dx = rockX - cameraRingX, dy = rockY - cameraRingY, dz = rockZ - cameraRingZ;
            double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double t = Math.Max(0.0, Math.Min(1.0, (NearVisibilityRadiusMeters - distance) / EdgeFadeMeters));
            return (float)(t * t * (3.0 - 2.0 * t));
        }

        /// <summary>doubleの環面メートル座標を安定したtile番号へ量子化します。</summary>
        public static long TileIndex(double ringCoordinateMeters)
        {
            if (!IsFinite(ringCoordinateMeters)) throw new ArgumentOutOfRangeException(nameof(ringCoordinateMeters));
            return checked((long)Math.Floor(ringCoordinateMeters / TileWidthMeters));
        }

        private static uint Hash(long x, long z)
        {
            unchecked
            {
                ulong h = (ulong)Seed ^ ((ulong)x * 0x9E3779B185EBCA87UL) ^ ((ulong)z * 0xC2B2AE3D27D4EB4FUL);
                h ^= h >> 33; h *= 0xFF51AFD7ED558CCDUL; h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53UL; h ^= h >> 33;
                return (uint)(h ^ (h >> 32));
            }
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        /// <summary>環面のtile内に置く、カメラ相対の岩記述子です。</summary>
        public readonly struct Rock
        {
            public readonly Vector3 CameraRelativePositionMeters;
            public readonly float RadiusMeters, RotationRadians, TiltRadians, EdgeOpacity;
            public readonly Color Tint;
            public readonly uint StableId;
            public Rock(Vector3 position, float radius, float rotation, float tilt, Color tint, float edgeOpacity, uint stableId)
            {
                CameraRelativePositionMeters = position; RadiusMeters = radius; RotationRadians = rotation;
                TiltRadians = tilt; Tint = tint; EdgeOpacity = edgeOpacity; StableId = stableId;
            }
        }

        private struct StableRandom
        {
            private uint m_State;
            public StableRandom(uint seed) { m_State = seed == 0 ? 0x6D2B79F5u : seed; }
            public uint Next()
            {
                uint x = m_State; x ^= x << 13; x ^= x >> 17; x ^= x << 5; m_State = x; return x;
            }
            public float Next01() => (Next() >> 8) * (1f / 16777216f);
            public double Range(double min, double max) => min + (max - min) * Next01();
            public float Range(float min, float max) => min + (max - min) * Next01();
        }
    }
}
