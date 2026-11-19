using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using L = Omni.Logical;

namespace Omni.Verification
{
    /// <summary>Examples の Comparison Sample に保存する比較対象、初期視点と案内です。</summary>
    [DisallowMultipleComponent]
    public sealed class OmniComparisonSample : MonoBehaviour
    {
        [SerializeField] private Transform m_StandardRoot;
        [SerializeField] private Transform m_LogarithmicRoot;
        [SerializeField] private L.Transform m_InitialViewpoint;
        [SerializeField] private float m_FieldOfView = 45f;
        [InspectorName("標準 Near (m)")]
        [SerializeField] private L.ScalarField m_Near = L.ScalarField.FromString("0.3");
        [InspectorName("標準 Far (m)")]
        [SerializeField] private L.ScalarField m_Far = L.ScalarField.FromString("200000");
        [InspectorName("対数の論理 Near/Far を個別に設定")]
        [SerializeField] private bool m_SeparateRadialRange;
        [InspectorName("対数 論理 Near (m)")]
        [SerializeField] private L.ScalarField m_RadialNear = L.ScalarField.FromString("0.03");
        [InspectorName("対数 論理 Far (m)")]
        [SerializeField] private L.ScalarField m_RadialFar = (L.ScalarField)RadialCamera.DefaultFarClip;
        [SerializeField] private RenderPipelineAsset m_RenderPipeline;
        [SerializeField] private bool m_RenderShadows;
        [SerializeField] private OmniVirtualShadowsFeature m_VirtualShadows;
        [SerializeField] private Light m_VirtualShadowLight;
        [SerializeField] private bool m_UsePostProcessing;
        [SerializeField] private bool m_UseReferencePostProcessing;
        [SerializeField] private bool m_RequireDepthTexture;
        [InspectorName("標準と対数の画像一致を検証")]
        [SerializeField] private bool m_RequireGpuImageParity;
        [SerializeField] private bool m_RequireCpuImageParity;
        [InspectorName("標準カメラはクリップで対象が見えない")]
        [SerializeField] private bool m_ExpectStandardClipped;
        [SerializeField] private Renderer[] m_ReferenceOnly = Array.Empty<Renderer>();
        [SerializeField] private Material m_ReferenceMaterial;
        [SerializeField] private bool m_ReferenceProjectDecalColor;
        [SerializeField] private ReflectionProbe[] m_ReferenceProbes = Array.Empty<ReflectionProbe>();
        [SerializeField] private BakedLightingPair[] m_BakedLighting = Array.Empty<BakedLightingPair>();
        [SerializeField] private string m_TitleEnglish;
        [SerializeField] private string m_TitleJapanese;
        [SerializeField] private string m_GuideEnglish;
        [SerializeField] private string m_GuideJapanese;
        [SerializeField] private string m_DetailEnglish;
        [SerializeField] private string m_DetailJapanese;

        public Transform StandardRoot => m_StandardRoot;
        public Transform LogarithmicRoot => m_LogarithmicRoot;
        internal L.Transform InitialViewpoint => m_InitialViewpoint;
        internal float FieldOfView => m_FieldOfView;
        internal L.ScalarField StandardNear => m_Near;
        internal L.ScalarField StandardFar => m_Far;
        internal L.ScalarField RadialNear => m_SeparateRadialRange ? m_RadialNear : m_Near;
        internal L.ScalarField RadialFar => m_SeparateRadialRange ? m_RadialFar : m_Far;
        internal RenderPipelineAsset RenderPipeline => m_RenderPipeline;
        internal bool RenderShadows => m_RenderShadows;
        internal OmniVirtualShadowsFeature VirtualShadows => m_VirtualShadows;
        internal Light VirtualShadowLight => m_VirtualShadowLight;

        /// <summary>軸のシーンと一時比較シーンで、両 GPU 列に同じ影方式の Renderer を使います。</summary>
        public void ConfigureShadowRenderer(RenderPipelineAsset pipeline, OmniVirtualShadowsFeature virtualShadows, Light light)
        {
            m_RenderPipeline = pipeline;
            m_VirtualShadows = virtualShadows;
            m_VirtualShadowLight = light;
        }
        internal bool UsePostProcessing => m_UsePostProcessing;
        internal bool UseReferencePostProcessing => m_UseReferencePostProcessing;
        internal bool RequireDepthTexture => m_RequireDepthTexture;
        internal bool RequireGpuImageParity => m_RequireGpuImageParity;
        internal bool RequireCpuImageParity => m_RequireCpuImageParity;
        internal bool ExpectStandardClipped => m_ExpectStandardClipped;
        internal IReadOnlyList<Renderer> ReferenceOnly => m_ReferenceOnly;
        internal Material ReferenceMaterial => m_ReferenceMaterial;
        internal bool ReferenceProjectDecalColor => m_ReferenceProjectDecalColor;
        internal ReflectionProbe[] ReferenceProbes => m_ReferenceProbes;
        internal IReadOnlyList<BakedLightingPair> BakedLighting => m_BakedLighting;
        internal string Title => OmniVerificationUiText.Tr(m_TitleEnglish, m_TitleJapanese);
        internal string Guide => OmniVerificationUiText.Tr(m_GuideEnglish, m_GuideJapanese);
        internal string Detail => OmniVerificationUiText.Tr(m_DetailEnglish, m_DetailJapanese);

        /// <summary>同じ焼き込み結果を読む、サンプル内の標準・対数の受け面です。</summary>
        [Serializable]
        public struct BakedLightingPair
        {
            [SerializeField] private Renderer m_Standard;
            [SerializeField] private Renderer m_Logarithmic;

            public BakedLightingPair(Renderer standard, Renderer logarithmic)
            {
                m_Standard = standard;
                m_Logarithmic = logarithmic;
            }

            internal Renderer Standard => m_Standard;
            internal Renderer Logarithmic => m_Logarithmic;
        }

#if UNITY_EDITOR
        [Serializable]
        public sealed class SharedScene
        {
            [InspectorName("シーン")]
            [SerializeField] private UnityEditor.SceneAsset m_Asset;
            [HideInInspector]
            [SerializeField] private string m_LastName;

            public SharedScene(UnityEditor.SceneAsset asset)
            {
                m_Asset = asset;
                RememberName();
            }

            public UnityEditor.SceneAsset Asset => m_Asset;
            public string AssetName => string.IsNullOrEmpty(m_LastName) ? "未設定のシーン" : m_LastName;

            internal void RememberName()
            {
                if (m_Asset != null) m_LastName = m_Asset.name + ".unity";
            }
        }

        [InspectorName("共通シーン")]
        [SerializeField] private SharedScene[] m_SharedScenes = Array.Empty<SharedScene>();

        public IReadOnlyList<SharedScene> SharedScenes => m_SharedScenes;

        private void OnValidate()
        {
            foreach (SharedScene dependency in m_SharedScenes)
                dependency?.RememberName();
        }

        /// <summary>生成器から、サンプル内のルートと共通シーン、初期表示の文章を設定します。</summary>
        public void Configure(Transform standard, Transform logarithmic, L.Transform viewpoint,
            SharedScene[] sharedScenes, string titleEnglish, string titleJapanese,
            string guideEnglish, string guideJapanese, string detailEnglish, string detailJapanese)
        {
            m_StandardRoot = standard;
            m_LogarithmicRoot = logarithmic;
            m_InitialViewpoint = viewpoint;
            m_SharedScenes = sharedScenes;
            m_TitleEnglish = titleEnglish;
            m_TitleJapanese = titleJapanese;
            m_GuideEnglish = guideEnglish;
            m_GuideJapanese = guideJapanese;
            ConfigureDetail(detailEnglish, detailJapanese);
        }

        /// <summary>共通の画角、標準のクリップ距離（m）と描画資産を保存します。</summary>
        public void ConfigureRendering(float fieldOfView, L.ScalarField near, L.ScalarField far,
            RenderPipelineAsset pipeline, bool renderShadows = false)
        {
            m_FieldOfView = fieldOfView;
            m_Near = near;
            m_Far = far;
            m_RenderPipeline = pipeline;
            m_RenderShadows = renderShadows;
        }

        /// <summary>標準列から独立した論理クリップ距離（m）を対数列と CPU 見本に設定します。</summary>
        internal void ConfigureRadialRange(L.ScalarField near, L.ScalarField far)
        {
            m_SeparateRadialRange = true;
            m_RadialNear = near;
            m_RadialFar = far;
        }

        /// <summary>CPU の形状見本にだけ含めるメッシュを登録します。</summary>
        public void ConfigureReferenceGeometry(Renderer[] renderers) => m_ReferenceOnly = renderers;

        /// <summary>CPU の見本で形状を読み取るための材質を設定します。</summary>
        public void ConfigureReferenceMaterial(Material material) => m_ReferenceMaterial = material;

        /// <summary>比較画面の脚注を、既存のシーン構成を保ったまま更新します。</summary>
        public void ConfigureDetail(string english, string japanese)
        {
            m_DetailEnglish = english;
            m_DetailJapanese = japanese;
        }
        public void ConfigureReferenceDecalColor() => m_ReferenceProjectDecalColor = true;

        internal void ConfigureReferenceProbes(ReflectionProbe[] probes) => m_ReferenceProbes = probes;

        internal void RequireMatchingGpuImages() => m_RequireGpuImageParity = true;
        internal void RequireMatchingCpuImage() => m_RequireCpuImageParity = true;
        internal void ConfigureStandardClipExpectation(bool clipped) => m_ExpectStandardClipped = clipped;
        internal void SetInitialViewpoint(L.Transform viewpoint) => m_InitialViewpoint = viewpoint;

        /// <summary>テスト軸が必要とする環境シーンを比較の依存一覧へ追加します。</summary>
        public void ExtendSharedScenes(SharedScene[] additional)
        {
            var combined = new SharedScene[m_SharedScenes.Length + additional.Length];
            m_SharedScenes.CopyTo(combined, 0);
            additional.CopyTo(combined, m_SharedScenes.Length);
            m_SharedScenes = combined;
        }

        /// <summary>ライトマップの見本で、共通の照明データを読む受け面を登録します。</summary>
        public void ConfigureBakedLighting(BakedLightingPair[] pairs) => m_BakedLighting = pairs;

        /// <summary>元のシェーダーサンプルに必要な表示効果を設定します。</summary>
        public void ConfigureCameraEffects(bool usePostProcessing, bool requireDepthTexture, bool useReferencePostProcessing = false)
        {
            m_UsePostProcessing = usePostProcessing;
            m_RequireDepthTexture = requireDepthTexture;
            m_UseReferencePostProcessing = useReferencePostProcessing;
        }
#endif
    }
}
