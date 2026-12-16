using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>元Materialと生成BRG sidecarの対応です。</summary>
    [Serializable]
    public sealed class RadialBrgMaterialManifestEntry
    {
        internal const string StandardRenderingDirectDrawReason =
            "Standard rendering has no usable Radial shader for this material.";

        [SerializeField] private Material m_SourceMaterial;
        [SerializeField] private Material m_SidecarMaterial;
        [SerializeField] private string m_DependencyHash;
        [SerializeField] private bool m_DirectDraw;
        [SerializeField] private string m_DirectDrawReason;

        /// <summary>BRGコンパイル不可のため通常のRadial描画へ残します。</summary>
        public bool DirectDraw => m_DirectDraw;
        /// <summary>通常描画へ残すコンパイラ診断です。</summary>
        public string DirectDrawReason => m_DirectDrawReason;

        /// <summary>Authoring正本のMaterialです。</summary>
        public Material SourceMaterial => m_SourceMaterial;

        /// <summary>DOTS Instancingを有効化した生成Materialです。</summary>
        public Material SidecarMaterial => m_SidecarMaterial;

        /// <summary>元Shader/Material依存関係のHashです。</summary>
        public string DependencyHash => m_DependencyHash;

#if UNITY_EDITOR
        /// <summary>Editor生成器だけがentryを初期化します。</summary>
        public void Initialize(Material source, Material sidecar, string dependencyHash, bool directDraw = false, string directDrawReason = "")
        {
            m_DirectDraw = directDraw;
            m_DirectDrawReason = directDrawReason ?? string.Empty;
            m_SourceMaterial = source;
            m_SidecarMaterial = sidecar;
            m_DependencyHash = dependencyHash ?? string.Empty;
        }
#endif
    }

    /// <summary>BRG material sidecarと依存Hashの生成Manifestです。</summary>
    public sealed partial class RadialBrgMaterialManifest : ScriptableObject
    {
        /// <summary>旧Resources資産の移行に使う名前です。PlayerへはScene manifestで渡します。</summary>
        public const string ResourceName = "RadialBrgMaterialManifest";

        internal StandardBrgOverridePlan StandardOverrides { get; set; }

        [SerializeField] private List<RadialBrgMaterialManifestEntry> m_Entries = new();

        private Dictionary<Material, RadialBrgMaterialManifestEntry> m_Lookup;
        private Dictionary<RuntimeMaterialKey, RadialBrgMaterialManifestEntry>
            m_RuntimeCloneLookup;
        private HashSet<Shader> m_SourceShaders;

        /// <summary>Manifest内の全entryです。</summary>
        public IReadOnlyList<RadialBrgMaterialManifestEntry> Entries => m_Entries;

        /// <summary>元Materialに対応する有効sidecarを返します。</summary>
        public bool TryResolve(Material source, out Material sidecar, out string dependencyHash)
        {
            sidecar = null;
            dependencyHash = string.Empty;
            if (source == null)
            {
                return false;
            }

            EnsureLookup();
            if (!m_Lookup.TryGetValue(source, out RadialBrgMaterialManifestEntry entry))
            {
                if (!TryResolveRuntimeCloneEntry(source, out entry))
                    return false;
            }

            if (entry.DirectDraw || entry.SidecarMaterial == null)
            {
                return false;
            }

            sidecar = entry.SidecarMaterial;
            dependencyHash = entry.DependencyHash;
            return true;
        }

        /// <summary>
        /// runtime cloneまたはManifestに直接登録されたMaterialから、Authoring正本を返します。
        /// domain reload直後にRenderer側の元Material辞書が消えていても、
        /// 「Shader＋(Omni Runtime)を除いた名前」の一意なManifest契約を使えます。
        /// </summary>
        public bool TryResolveAuthoringMaterial(Material source, out Material authoring)
        {
            authoring = null;
            if (source == null)
            {
                return false;
            }

            EnsureLookup();
            if (!m_Lookup.TryGetValue(source, out RadialBrgMaterialManifestEntry entry) &&
                !TryResolveRuntimeCloneEntry(source, out entry))
            {
                return false;
            }

            authoring = entry?.SourceMaterial;
            return authoring != null;
        }

        /// <summary>生成時に検証済みのSource Shaderかを返します。</summary>
        public bool ContainsSourceShader(Shader shader)
        {
            if (shader == null) return false;
            EnsureLookup();
            return m_SourceShaders.Contains(shader);
        }

        private bool TryResolveRuntimeCloneEntry(
            Material source,
            out RadialBrgMaterialManifestEntry entry)
        {
            entry = null;
            const string runtimeSuffix = " (Omni Runtime)";
            if (source == null ||
                !source.name.EndsWith(runtimeSuffix, StringComparison.Ordinal))
            {
                return false;
            }

            string authoringName = source.name.Substring(
                0, source.name.Length - runtimeSuffix.Length);
            return m_RuntimeCloneLookup.TryGetValue(
                new RuntimeMaterialKey(source.shader, authoringName),
                out entry);
        }

#if UNITY_EDITOR
        /// <summary>Editor生成器がentry一覧を原子的に置き換えます。</summary>
        public void ReplaceEntries(List<RadialBrgMaterialManifestEntry> entries)
        {
            m_Entries = entries ?? new List<RadialBrgMaterialManifestEntry>();
            m_Lookup = null;
            m_RuntimeCloneLookup = null;
            m_SourceShaders = null;
        }
#endif

        private void EnsureLookup()
        {
            if (m_Lookup != null)
            {
                return;
            }

            m_Lookup = new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            m_RuntimeCloneLookup =
                new Dictionary<RuntimeMaterialKey, RadialBrgMaterialManifestEntry>();
            m_SourceShaders = new HashSet<Shader>();
            var ambiguousRuntimeKeys = new HashSet<RuntimeMaterialKey>();
            foreach (RadialBrgMaterialManifestEntry entry in m_Entries)
            {
                if (entry?.SourceMaterial != null)
                {
                    m_Lookup[entry.SourceMaterial] = entry;
                    if (entry.SourceMaterial.shader != null)
                        m_SourceShaders.Add(entry.SourceMaterial.shader);
                    var runtimeKey = new RuntimeMaterialKey(
                        entry.SourceMaterial.shader, entry.SourceMaterial.name);
                    if (ambiguousRuntimeKeys.Contains(runtimeKey))
                        continue;
                    if (m_RuntimeCloneLookup.TryGetValue(
                            runtimeKey, out RadialBrgMaterialManifestEntry existing) &&
                        existing.SourceMaterial != entry.SourceMaterial)
                    {
                        m_RuntimeCloneLookup.Remove(runtimeKey);
                        ambiguousRuntimeKeys.Add(runtimeKey);
                    }
                    else
                    {
                        m_RuntimeCloneLookup[runtimeKey] = entry;
                    }
                }
            }
        }

        /// <summary>
        /// RadialGlobalRenderSystemが生成する共有runtime cloneを正本へ一意に戻すキーです。
        /// 同名・同Shaderの正本が複数ある場合はlookupから除外して安全側で失敗します。
        /// </summary>
        private readonly struct RuntimeMaterialKey : IEquatable<RuntimeMaterialKey>
        {
            private readonly Shader m_Shader;
            private readonly string m_AuthoringName;

            public RuntimeMaterialKey(Shader shader, string authoringName)
            {
                m_Shader = shader;
                m_AuthoringName = authoringName ?? string.Empty;
            }

            public bool Equals(RuntimeMaterialKey other) =>
                m_Shader == other.m_Shader &&
                string.Equals(
                    m_AuthoringName, other.m_AuthoringName, StringComparison.Ordinal);

            public override bool Equals(object obj) =>
                obj is RuntimeMaterialKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((m_Shader != null ? m_Shader.GetHashCode() : 0) * 397) ^
                           StringComparer.Ordinal.GetHashCode(m_AuthoringName);
                }
            }
        }
    }
}
