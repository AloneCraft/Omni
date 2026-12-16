using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Omni.BatchRendering
{
    /// <summary>
    /// Player Build時のSceneコピーへEditorが付加する、Scene単位のBRG Material対応表です。
    /// GardenSceneでは元Sceneを変更せず、同Sceneで参照するsidecarだけをPlayerへ含めます。
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    [ExecuteAlways]
    public sealed class RadialBrgSceneManifest : MonoBehaviour
    {
        [Serializable]
        internal struct StaticBatchRange
        {
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public int FirstSubmesh;
            public int SubmeshCount;
        }

        [SerializeField] private List<RadialBrgMaterialManifestEntry> m_Entries = new();
        [SerializeField] private bool m_PreparedForBuild;
        [SerializeField] private bool m_StandardBrg;
        [SerializeField] private List<StandardBrgOverridePlan> m_StandardPlans = new();
        internal bool StandardBrg => m_StandardBrg;
        internal IReadOnlyList<StandardBrgOverridePlan> StandardPlans => m_StandardPlans;
        // PlayerではMeshRendererの静的バッチ範囲長を公開APIから取得できません。
        [SerializeField] private List<StaticBatchRange> m_StaticBatchRanges = new();
        private Dictionary<MeshRenderer, StaticBatchRange> m_StaticBatchRangeIndex;

        /// <summary>このSceneがPlayerへ持ち込むMaterial対応です。</summary>
        internal IReadOnlyList<RadialBrgMaterialManifestEntry> Entries => m_Entries;
        internal bool PreparedForBuild => m_PreparedForBuild;

#if UNITY_EDITOR
        /// <summary>Build対象Sceneの一時コピーへ検証済みentryを設定します。</summary>
        internal void InitializeForBuild(List<RadialBrgMaterialManifestEntry> entries,
            List<StaticBatchRange> staticBatchRanges = null, List<StandardBrgOverridePlan> standardPlans = null)
        {
            m_StandardBrg = standardPlans != null;
            m_StandardPlans = standardPlans ?? new List<StandardBrgOverridePlan>();
            m_Entries = entries ?? new List<RadialBrgMaterialManifestEntry>();
            m_StaticBatchRanges = staticBatchRanges ?? new List<StaticBatchRange>();
            m_StaticBatchRangeIndex = null;
            m_PreparedForBuild = true;
        }

        internal static int ReadNativeStaticBatchSubmeshCount(MeshRenderer renderer)
        {
            using var serialized = new SerializedObject(renderer);
            return serialized.FindProperty("m_StaticBatchInfo.subMeshCount")?.intValue ?? 0;
        }
#endif

        internal bool TryGetStaticBatchSubmeshCount(MeshRenderer renderer, Mesh mesh,
            int firstSubmesh, out int submeshCount)
        {
            if (m_StaticBatchRangeIndex == null)
            {
                m_StaticBatchRangeIndex = new Dictionary<MeshRenderer, StaticBatchRange>(m_StaticBatchRanges.Count);
                foreach (StaticBatchRange range in m_StaticBatchRanges)
                    if (range.Renderer != null)
                        m_StaticBatchRangeIndex[range.Renderer] = range;
            }

            if (m_StaticBatchRangeIndex.TryGetValue(renderer, out StaticBatchRange saved) &&
                saved.Mesh == mesh && saved.FirstSubmesh == firstSubmesh)
            {
                submeshCount = saved.SubmeshCount;
                return true;
            }

            submeshCount = 0;
            return false;
        }

        private void OnEnable()
        {
            RadialSceneBatchRendererService.RegisterSceneManifest(this);
        }

        private void OnDisable()
        {
            RadialSceneBatchRendererService.UnregisterSceneManifest(this);
        }
    }
}
