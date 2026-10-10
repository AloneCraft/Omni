using System.Collections.Generic;
using UnityEngine;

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
        [SerializeField] private List<RadialBrgMaterialManifestEntry> m_Entries = new();

        /// <summary>このSceneがPlayerへ持ち込むMaterial対応です。</summary>
        internal IReadOnlyList<RadialBrgMaterialManifestEntry> Entries => m_Entries;

#if UNITY_EDITOR
        /// <summary>Build対象Sceneの一時コピーへ検証済みentryを設定します。</summary>
        internal void InitializeForBuild(List<RadialBrgMaterialManifestEntry> entries)
        {
            m_Entries = entries ?? new List<RadialBrgMaterialManifestEntry>();
        }
#endif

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
