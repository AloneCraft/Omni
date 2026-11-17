using System;
using System.Collections.Generic;
using UnityEngine;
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
        [SerializeField] private L.ScalarField m_Near = L.ScalarField.FromString("0.3");
        [SerializeField] private L.ScalarField m_Far = L.ScalarField.FromString("200000");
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
        internal L.ScalarField Near => m_Near;
        internal L.ScalarField Far => m_Far;
        internal string Title => OmniVerificationUiText.Tr(m_TitleEnglish, m_TitleJapanese);
        internal string Guide => OmniVerificationUiText.Tr(m_GuideEnglish, m_GuideJapanese);
        internal string Detail => OmniVerificationUiText.Tr(m_DetailEnglish, m_DetailJapanese);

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
            m_DetailEnglish = detailEnglish;
            m_DetailJapanese = detailJapanese;
        }
#endif
    }
}
