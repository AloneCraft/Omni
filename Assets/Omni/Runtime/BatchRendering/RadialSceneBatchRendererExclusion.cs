using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 外部のMaterialPropertyBlockを維持するScene RendererをScene BRGの自動所有から除外します。
    /// OasisSceneとTerminalSceneのRoomScreens_Prefabでは、Animatorがmaterial._SwitchAnimationを
    /// 書くScreensへ付与し、通常のOmni Radial MeshRenderer経路へ残すために使用します。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class RadialSceneBatchRendererExclusion : MonoBehaviour
    {
        [System.NonSerialized]
        private bool m_DiagnosticLogged;

        /// <summary>有効なマーカーが同じGameObjectのRendererを除外するかを返します。</summary>
        /// <param name="renderer">Scene BRGの自動収集候補。nullは除外対象外です。</param>
        internal static bool IsExcluded(MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            // 通常の地形にはマーカーがありません。存在確認専用APIで、
            // Editor Playのmissing-component診断オブジェクトを要求しません。
            if (!renderer.TryGetComponent(out RadialSceneBatchRendererExclusion marker) ||
                !marker.isActiveAndEnabled)
            {
                return false;
            }

            marker.LogExclusionOnce(renderer);
            return true;
        }

        /// <summary>
        /// 明示登録されていないRendererが、少なくとも1つ描画可能なMaterialを持つかを返します。
        /// MeshCollider用に残された無効Rendererのnull slotをBRG候補へ入れません。
        /// </summary>
        internal static bool HasAutomaticDrawMaterial(MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            Material[] materials = renderer.sharedMaterials;
            for (int index = 0; materials != null && index < materials.Length; index++)
            {
                if (materials[index] != null)
                {
                    return true;
                }
            }

            return false;
        }

        private void OnEnable()
        {
            RequestRendererReevaluation();
        }

        private void OnDisable()
        {
            RequestRendererReevaluation();
        }

        private void OnValidate()
        {
#if UNITY_EDITOR
            // Unity forbids adding the hidden BRG driver while an OnValidate callback is
            // restoring serialized objects. Defer the rebuild to the next editor update;
            // deduplication also prevents a scene load from queuing one callback per marker.
            UnityEditor.EditorApplication.delayCall -= RequestRendererReevaluation;
            UnityEditor.EditorApplication.delayCall += RequestRendererReevaluation;
#else
            RequestRendererReevaluation();
#endif
        }

        private void LogExclusionOnce(MeshRenderer renderer)
        {
            if (m_DiagnosticLogged)
            {
                return;
            }

            m_DiagnosticLogged = true;
            Debug.Log(
                $"[Omni][Scene BRG] {renderer.name} is excluded by " +
                $"{nameof(RadialSceneBatchRendererExclusion)} and remains on the native Radial renderer path.",
                renderer);
        }

        private static void RequestRendererReevaluation()
        {
            RadialSceneBatchRendererService.RequestRebuild();
            RadialGlobalRenderSystem.MarkDirty();
        }
    }
}
