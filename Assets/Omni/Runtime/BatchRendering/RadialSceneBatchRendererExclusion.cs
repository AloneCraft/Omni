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
            RequestRendererReevaluation();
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
