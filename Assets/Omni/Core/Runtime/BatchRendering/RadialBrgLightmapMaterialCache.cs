using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>
    /// URPのDOTS lightmap契約に合わせたBRG専用Material variantとTexture2DArrayを、
    /// Scene backendの寿命中だけ所有します。
    /// </summary>
    internal sealed class RadialBrgLightmapMaterialCache : IDisposable
    {
        private static readonly int UnityLightmapsId = Shader.PropertyToID("unity_Lightmaps");
        private static readonly int UnityLightmapsIndId = Shader.PropertyToID("unity_LightmapsInd");
        private static readonly int UnityShadowMasksId = Shader.PropertyToID("unity_ShadowMasks");
        private readonly Dictionary<CacheKey, Material> materials = new();
        private readonly Dictionary<int, TextureSet> textures = new();
        private readonly List<CacheKey> unused = new();
        private readonly Func<Texture2D, int, string, Texture2DArray> copyTexture;
        private bool disposed;
#if UNITY_EDITOR
        /// <summary>Lightmap用の複製へ値を写した後に呼びます。キーワードの組み合わせの準備に使います。</summary>
        internal Action<Material> ValuesCopied;
#endif

        public RadialBrgLightmapMaterialCache() : this(CopySingleTexture)
        {
        }

        /// <summary>変換処理を差し替えられる入口です。変換途中の失敗を検証するテストが使います。</summary>
        internal RadialBrgLightmapMaterialCache(
            Func<Texture2D, int, string, Texture2DArray> copyTexture)
        {
            this.copyTexture = copyTexture ?? throw new ArgumentNullException(nameof(copyTexture));
        }

        /// <summary>現在所有するlightmap textureとMaterial variantの診断値です。</summary>
        internal string Diagnostics
        {
            get
            {
                var result = new StringBuilder();
                LightmapData[] active = LightmapSettings.lightmaps;
                foreach (KeyValuePair<int, TextureSet> pair in textures)
                {
                    if (result.Length > 0) result.Append('|');
                    int index = pair.Key;
                    LightmapData source = active != null && index >= 0 && index < active.Length
                        ? active[index]
                        : null;
                    result.Append("index=").Append(index)
                        .Append("/sourceColor=").Append(DescribeTexture(source?.lightmapColor))
                        .Append("/arrayColor=").Append(DescribeTexture(pair.Value.Color))
                        .Append("/sourceDirection=").Append(DescribeTexture(source?.lightmapDir))
                        .Append("/arrayDirection=").Append(DescribeTexture(pair.Value.Direction));
                }

                int materialCount = 0;
                foreach (Material material in materials.Values)
                {
                    if (materialCount++ >= 8) break;
                    if (result.Length > 0) result.Append('|');
                    bool hasVerificationProperty = material != null &&
                        material.HasProperty("_OmniLightingVerificationMode");
                    result.Append("material=").Append(material?.name ?? "<null>")
                        .Append("/lightmap=")
                        .Append(material?.IsKeywordEnabled("LIGHTMAP_ON") ?? false)
                        .Append("/directional=")
                        .Append(material?.IsKeywordEnabled("DIRLIGHTMAP_COMBINED") ?? false)
                        .Append("/verificationProperty=").Append(hasVerificationProperty)
                        .Append("/verificationValue=")
                        .Append(hasVerificationProperty
                            ? material.GetInt("_OmniLightingVerificationMode")
                            : -1);
                }

                return result.Length == 0 ? "None" : result.ToString();
            }
        }

        public bool TryResolve(
            Material sidecar,
            int lightmapIndex,
            out Material material,
            out string reason)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(RadialBrgLightmapMaterialCache));

            material = null;
            reason = string.Empty;
            if (sidecar == null || sidecar.shader == null || !sidecar.shader.isSupported)
            {
                reason = "BRG sidecar Material is missing or unsupported.";
                return false;
            }

            LightmapData[] lightmaps = LightmapSettings.lightmaps;
            if (lightmapIndex < 0 || lightmaps == null || lightmapIndex >= lightmaps.Length)
            {
                reason = $"Lightmap index {lightmapIndex} is outside the active lightmap array.";
                return false;
            }

            var key = new CacheKey(sidecar, lightmapIndex);
            if (materials.TryGetValue(key, out material))
                return material != null;

            if (!textures.TryGetValue(lightmapIndex, out TextureSet set))
            {
                LightmapData data = lightmaps[lightmapIndex];
                if (data == null || data.lightmapColor == null)
                {
                    reason = $"Lightmap {lightmapIndex} has no color texture.";
                    return false;
                }

                // 3枚を別々の変数で受け、途中で失敗したときに作済みの分を確実に破棄する。
                Texture2DArray colorArray = null;
                Texture2DArray directionArray = null;
                Texture2DArray shadowMaskArray = null;
                try
                {
                    colorArray = copyTexture(data.lightmapColor, lightmapIndex, "Color");
                    directionArray = copyTexture(data.lightmapDir, lightmapIndex, "Direction");
                    shadowMaskArray = copyTexture(data.shadowMask, lightmapIndex, "ShadowMask");
                    set = new TextureSet(colorArray, directionArray, shadowMaskArray);
                }
                catch (Exception exception)
                {
                    DestroyOwned(colorArray);
                    DestroyOwned(directionArray);
                    DestroyOwned(shadowMaskArray);
                    reason = $"Lightmap {lightmapIndex} could not be converted for BRG: " +
                        exception.Message;
                    return false;
                }

                textures.Add(lightmapIndex, set);
            }

            material = new Material(sidecar)
            {
                name = sidecar.name + $" (BRG Lightmap {lightmapIndex})",
                enableInstancing = true,
                hideFlags = HideFlags.DontSave
            };
            ApplyLightmap(material, set);
            materials.Add(key, material);
            return true;
        }

        /// <summary>値が変わったBRG用Materialから作ったLightmap用の複製へ、値を写し直します。</summary>
        internal void SyncSidecar(Material sidecar)
        {
            foreach (KeyValuePair<CacheKey, Material> pair in materials)
            {
                if (pair.Value == null || pair.Key.Sidecar != sidecar ||
                    !textures.TryGetValue(pair.Key.LightmapIndex, out TextureSet set))
                    continue;
                pair.Value.CopyMatchingPropertiesFromMaterial(sidecar);
                ApplyLightmap(pair.Value, set);
#if UNITY_EDITOR
                ValuesCopied?.Invoke(pair.Value);
#endif
            }
        }

        /// <summary>残っている複製の、元になったBRG用Materialを加えます。</summary>
        internal void AppendSidecars(ISet<Material> destination)
        {
            foreach (CacheKey key in materials.Keys)
                destination.Add(key.Sidecar);
        }

        private static void ApplyLightmap(Material material, in TextureSet set)
        {
            material.EnableKeyword("LIGHTMAP_ON");
            material.SetTexture(UnityLightmapsId, set.Color);
            if (set.Direction != null)
            {
                material.EnableKeyword("DIRLIGHTMAP_COMBINED");
                material.SetTexture(UnityLightmapsIndId, set.Direction);
            }
            else
            {
                material.DisableKeyword("DIRLIGHTMAP_COMBINED");
                material.SetTexture(UnityLightmapsIndId, null);
            }

            material.SetTexture(UnityShadowMasksId, set.ShadowMask);
        }

        public void Prune(ISet<Material> referenced)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(RadialBrgLightmapMaterialCache));
            if (referenced == null)
                throw new ArgumentNullException(nameof(referenced));

            unused.Clear();
            foreach (KeyValuePair<CacheKey, Material> pair in materials)
            {
                if (!referenced.Contains(pair.Value))
                    unused.Add(pair.Key);
            }

            foreach (CacheKey key in unused)
            {
                DestroyOwned(materials[key]);
                materials.Remove(key);
            }
            unused.Clear();
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            foreach (Material material in materials.Values)
                DestroyOwned(material);
            materials.Clear();
            foreach (TextureSet set in textures.Values)
                set.Dispose();
            textures.Clear();
        }

        private static Texture2DArray CopySingleTexture(
            Texture2D source,
            int lightmapIndex,
            string component)
        {
            if (source == null)
                return null;

            bool linear = !GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
            var result = new Texture2DArray(
                source.width,
                source.height,
                1,
                source.format,
                source.mipmapCount > 1,
                linear)
            {
                name = $"Omni BRG Lightmap {lightmapIndex} {component}",
                filterMode = source.filterMode,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = source.anisoLevel,
                hideFlags = HideFlags.DontSave
            };
            try
            {
                Graphics.CopyTexture(source, 0, result, 0);
            }
            catch
            {
                // 呼び出し側へ渡る前に失敗したので、ここで作った配列を破棄する。
                DestroyOwned(result);
                throw;
            }

            return result;
        }

        private static void DestroyOwned(UnityEngine.Object value)
        {
            if (value == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(value);
            else
                UnityEngine.Object.DestroyImmediate(value);
        }

        private static string DescribeTexture(Texture texture)
        {
            if (texture == null) return "<null>";
            return texture.name + ':' + texture.dimension + ':' + texture.width + 'x' + texture.height +
                ":mips=" + texture.mipmapCount + ":graphicsFormat=" + texture.graphicsFormat;
        }

        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            private readonly Material sidecar;
            private readonly int lightmapIndex;

            public Material Sidecar => sidecar;
            public int LightmapIndex => lightmapIndex;

            public CacheKey(Material sidecar, int lightmapIndex)
            {
                this.sidecar = sidecar;
                this.lightmapIndex = lightmapIndex;
            }

            public bool Equals(CacheKey other) =>
                sidecar == other.sidecar && lightmapIndex == other.lightmapIndex;

            public override bool Equals(object obj) =>
                obj is CacheKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(sidecar, lightmapIndex);
        }

        private readonly struct TextureSet
        {
            public TextureSet(
                Texture2DArray color,
                Texture2DArray direction,
                Texture2DArray shadowMask)
            {
                Color = color;
                Direction = direction;
                ShadowMask = shadowMask;
            }

            public Texture2DArray Color { get; }
            public Texture2DArray Direction { get; }
            public Texture2DArray ShadowMask { get; }

            public void Dispose()
            {
                DestroyOwned(Color);
                DestroyOwned(Direction);
                DestroyOwned(ShadowMask);
            }
        }
    }
}