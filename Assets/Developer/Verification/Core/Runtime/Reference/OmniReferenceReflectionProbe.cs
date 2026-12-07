using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Omni.Verification.Reference
{
    /// <summary>CPU の見本用に、固定 Reflection Probe の範囲と線形 Cubemap を保存します。</summary>
    internal sealed class OmniReferenceReflectionProbe
    {
        // Core RP の ImageBasedLighting.hlsl と同じ、事前に畳み込まれた mip の最大番号。
        private const int LastSpecularMip = 6;
        private const int FaceCount = 6;

        private sealed class CubePixels
        {
            internal readonly int Size, MipCount;
            internal readonly Color[][] Faces;

            private CubePixels(int size, int mipCount)
            {
                Size = size;
                MipCount = Math.Min(mipCount, LastSpecularMip + 1);
                Faces = new Color[MipCount * FaceCount][];
            }

            internal CubePixels(Cubemap source) : this(source.width, source.mipmapCount)
            {
                for (int mip = 0; mip < MipCount; mip++)
                for (int face = 0; face < FaceCount; face++)
                    Faces[mip * FaceCount + face] = source.GetPixels((CubemapFace)face, mip);
            }

            internal static CubePixels ReadDefault(Texture source)
            {
                if (source is Cubemap cube && cube.isReadable && !cube.isDataSRGB) return new CubePixels(cube);
                if (!SystemInfo.supportsAsyncGPUReadback ||
                    !SystemInfo.IsFormatSupported(source.graphicsFormat, GraphicsFormatUsage.ReadPixels)) return null;

                var pixels = new CubePixels(source.width, source.mipmapCount);
                for (int mip = 0; mip < pixels.MipCount; mip++)
                {
                    var request = AsyncGPUReadback.Request(source, mip, GraphicsFormat.R32G32B32A32_SFloat);
                    request.WaitForCompletion();
                    int size = Math.Max(1, pixels.Size >> mip);
                    if (request.hasError || request.layerCount != FaceCount || request.width != size || request.height != size)
                        return null;
                    for (int face = 0; face < FaceCount; face++)
                        pixels.Faces[mip * FaceCount + face] = request.GetData<Color>(face).ToArray();
                }
                return pixels;
            }
        }

        // メインスレッドでだけ更新します。CPU ワーカーは取得済みの配列だけを読みます。
        private static readonly Dictionary<EntityId, (uint Version, Hash128 ImportHash, CubePixels Pixels)> s_Cubemaps = new();
        private static (EntityId Id, uint Version, Hash128 ImportHash, CubePixels Pixels) s_DefaultCubemap;

        private readonly CubePixels m_Pixels;
        private readonly D3 m_ProbePosition, m_Min, m_Max;
        private readonly double m_BlendDistance;
        private readonly bool m_BoxProjection;
        private readonly Vector4 m_HdrDecode;

        internal int Importance { get; }
        internal double VolumeSquared => D3.Dot(m_Max - m_Min, m_Max - m_Min);

        private OmniReferenceReflectionProbe(ReflectionProbe source, D3 worldOrigin, CubePixels pixels)
        {
            Bounds bounds = source.bounds;
            D3 center = ToD3(bounds.center) - worldOrigin;
            D3 extents = ToD3(bounds.extents);
            m_Min = center - extents;
            m_Max = center + extents;
            m_ProbePosition = ToD3(source.transform.position) - worldOrigin;
            m_Pixels = pixels;
            m_BlendDistance = source.blendDistance;
            m_BoxProjection = source.boxProjection;
            m_HdrDecode = source.textureHDRDecodeValues;
            Importance = source.importance;
        }

        private OmniReferenceReflectionProbe(CubePixels pixels, Vector4 hdrDecode)
        {
            m_Pixels = pixels;
            m_HdrDecode = hdrDecode;
        }

        /// <summary>固定の Baked/Custom Probe をメインスレッドで取得します。範囲の座標は <paramref name="worldOrigin"/> からの差です。</summary>
        internal static OmniReferenceReflectionProbe Capture(ReflectionProbe source, D3 worldOrigin)
        {
            if (!source.isActiveAndEnabled || source.mode == ReflectionProbeMode.Realtime ||
                Quaternion.Angle(source.transform.rotation, Quaternion.identity) > 0.01f ||
                source.texture is not Cubemap cubemap || !cubemap.isReadable || cubemap.isDataSRGB)
                return null;

            EntityId key = cubemap.GetEntityId();
            uint version = cubemap.updateCount;
            Hash128 importHash = ImportHash(cubemap);
            if (!s_Cubemaps.TryGetValue(key, out var cached) || cached.Version != version || cached.ImportHash != importHash)
            {
                cached = (version, importHash, new CubePixels(cubemap));
                s_Cubemaps[key] = cached;
            }
            return new OmniReferenceReflectionProbe(source, worldOrigin, cached.Pixels);
        }

        /// <summary>URP がローカル Probe の残りの重みに使う環境 Cubemap を取得します。</summary>
        internal static OmniReferenceReflectionProbe CaptureDefault(Texture source)
        {
            if (source == null || source.dimension != TextureDimension.Cube || source.mipmapCount <= 0) return null;
            EntityId id = source.GetEntityId();
            uint version = source.updateCount;
            Hash128 importHash = ImportHash(source);
            if (s_DefaultCubemap.Pixels == null || s_DefaultCubemap.Id != id || s_DefaultCubemap.Version != version ||
                s_DefaultCubemap.ImportHash != importHash)
            {
                CubePixels pixels = CubePixels.ReadDefault(source);
                if (pixels == null) return null;
                s_DefaultCubemap = (id, version, importHash, pixels);
            }
            return new OmniReferenceReflectionProbe(s_DefaultCubemap.Pixels, ReflectionProbe.defaultTextureHDRDecodeValues);
        }

        private static Hash128 ImportHash(Texture texture)
        {
#if UNITY_EDITOR
            // ベイクした EXR の再取り込みでは EntityId と updateCount が変わらない場合があります。
            string path = UnityEditor.AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(path)) return UnityEditor.AssetDatabase.GetAssetDependencyHash(path);
#endif
            return default;
        }

        /// <summary>URP の CalculateProbeWeight と同じく、範囲の内側から最寄りの面までの距離で混ぜます。</summary>
        internal double Weight(D3 worldRelativePosition)
        {
            D3 near = D3.Min(worldRelativePosition - m_Min, m_Max - worldRelativePosition);
            double distance = Math.Min(near.X, Math.Min(near.Y, near.Z));
            if (distance < 0) return 0;
            return m_BlendDistance > 0 ? Math.Min(1, distance / m_BlendDistance) : 1;
        }

        /// <summary>表面の位置と反射方向から、線形 HDR の鏡面反射色を求めます。</summary>
        internal D3 Sample(D3 worldRelativePosition, D3 worldDirection, double perceptualRoughness)
        {
            D3 direction = m_BoxProjection ? BoxProjectedDirection(worldRelativePosition, worldDirection) : worldDirection;
            return SampleDirection(direction, perceptualRoughness);
        }

        internal D3 SampleDirection(D3 direction, double perceptualRoughness)
        {
            if (D3.Dot(direction, direction) == 0) return D3.Zero;
            var (face, u, v) = FaceCoordinates(direction);
            double roughness = Math.Clamp(perceptualRoughness, 0, 1);
            double mip = Math.Min(roughness * (1.7 - 0.7 * roughness) * LastSpecularMip, m_Pixels.MipCount - 1);
            int lower = (int)mip;
            Color encoded = SampleMip(face, u, v, lower);
            if (mip > lower)
                encoded = Color.LerpUnclamped(encoded, SampleMip(face, u, v, lower + 1), (float)(mip - lower));

            // EntityLighting.hlsl の DecodeHDREnvironment。Unity が渡す復号データで強度も適用します。
            double alpha = Math.Max(0, 1 + m_HdrDecode.w * (encoded.a - 1));
            double multiplier = m_HdrDecode.x * Math.Pow(alpha, m_HdrDecode.y);
            return new D3(encoded.r, encoded.g, encoded.b) * multiplier;
        }

        private D3 BoxProjectedDirection(D3 position, D3 direction)
        {
            double ExitDistance(double p, double d, double min, double max) =>
                d == 0 ? double.PositiveInfinity : ((d > 0 ? max : min) - p) / d;

            double distance = Math.Min(ExitDistance(position.X, direction.X, m_Min.X, m_Max.X),
                Math.Min(ExitDistance(position.Y, direction.Y, m_Min.Y, m_Max.Y),
                    ExitDistance(position.Z, direction.Z, m_Min.Z, m_Max.Z)));
            return double.IsFinite(distance) ? position - m_ProbePosition + direction * distance : direction;
        }

        private Color SampleMip(CubemapFace face, double u, double v, int mip)
        {
            int size = Math.Max(1, m_Pixels.Size >> mip);
            double x = u * size - 0.5, y = v * size - 0.5;
            int left = (int)Math.Floor(x), bottom = (int)Math.Floor(y);
            float tx = (float)(x - left), ty = (float)(y - bottom);
            Color a = Texel(face, left, bottom, mip, size);
            Color b = Texel(face, left + 1, bottom, mip, size);
            Color c = Texel(face, left, bottom + 1, mip, size);
            Color d = Texel(face, left + 1, bottom + 1, mip, size);
            return Color.LerpUnclamped(Color.LerpUnclamped(a, b, tx), Color.LerpUnclamped(c, d, tx), ty);
        }

        private Color Texel(CubemapFace face, int x, int y, int mip, int size)
        {
            if ((uint)x >= (uint)size || (uint)y >= (uint)size)
            {
                // 面の端を越えたタップは、隣接面の対応するテクセルを読みます。
                double u = (2.0 * x + 1) / size - 1, v = 1 - (2.0 * y + 1) / size;
                D3 direction = face switch
                {
                    CubemapFace.PositiveX => new D3(1, v, -u),
                    CubemapFace.NegativeX => new D3(-1, v, u),
                    CubemapFace.PositiveY => new D3(u, 1, -v),
                    CubemapFace.NegativeY => new D3(u, -1, v),
                    CubemapFace.PositiveZ => new D3(u, v, 1),
                    _ => new D3(-u, v, -1),
                };
                (face, u, v) = FaceCoordinates(direction);
                x = Math.Clamp((int)(u * size), 0, size - 1);
                y = Math.Clamp((int)(v * size), 0, size - 1);
            }
            return m_Pixels.Faces[mip * FaceCount + (int)face][y * size + x];
        }

        private static (CubemapFace Face, double U, double V) FaceCoordinates(D3 direction)
        {
            // Unity が Cubemap のサンプリングに使う面の座標系へ戻します。
            double x = direction.X, y = direction.Y, z = direction.Z;
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            if (ax >= ay && ax >= az)
                return x > 0 ? (CubemapFace.PositiveX, (1 - z / ax) * 0.5, (1 - y / ax) * 0.5)
                    : (CubemapFace.NegativeX, (1 + z / ax) * 0.5, (1 - y / ax) * 0.5);
            if (ay >= az)
                return y > 0 ? (CubemapFace.PositiveY, (1 + x / ay) * 0.5, (1 + z / ay) * 0.5)
                    : (CubemapFace.NegativeY, (1 + x / ay) * 0.5, (1 - z / ay) * 0.5);
            return z > 0 ? (CubemapFace.PositiveZ, (1 + x / az) * 0.5, (1 - y / az) * 0.5)
                : (CubemapFace.NegativeZ, (1 - x / az) * 0.5, (1 - y / az) * 0.5);
        }

        private static D3 ToD3(Vector3 value) => new D3(value.x, value.y, value.z);
    }
}
