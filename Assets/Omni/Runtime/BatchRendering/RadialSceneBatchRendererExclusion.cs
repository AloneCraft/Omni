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
        private static System.Func<Material, bool> s_ExternalMaterialOwnership;

        [System.NonSerialized]
        private bool m_DiagnosticLogged;

        /// <summary>
        /// 検証などが所有するMaterialを製品用Scene BRGから除外する判定を登録します。
        /// Editor側の所有権判定をRuntime assemblyへ逆向き参照せず渡す境界です。
        /// </summary>
        public static void RegisterExternalMaterialOwnership(
            System.Func<Material, bool> ownership)
        {
            s_ExternalMaterialOwnership = ownership;
        }

        /// <summary>有効なマーカー、恒等の印（<see cref="Omni.RadialIdentityWarp"/>）、または外部所有Materialを持つRendererを除外します。</summary>
        /// <param name="renderer">Scene BRGの自動収集候補。nullは除外対象外です。</param>
        internal static bool IsExcluded(MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            // 恒等の印はRendererごとのMaterialPropertyBlockで描くため、Scene BRGには載せません。
            if (Omni.RadialIdentityWarp.IsApplied(renderer))
            {
                return true;
            }

            if (s_ExternalMaterialOwnership != null)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int index = 0; materials != null && index < materials.Length; index++)
                {
                    Material material = materials[index];
                    if (material != null && s_ExternalMaterialOwnership(material))
                    {
                        return true;
                    }
                }
            }

            // 通常の地形にはマーカーがありません。存在確認専用APIで、
            // Editor Playのmissing-component診断オブジェクトを要求しません。
            if (!renderer.TryGetComponent(out RadialSceneBatchRendererExclusion marker) ||
                !marker.isActiveAndEnabled)
            {
                // マーカーが無くても、外部のMaterialPropertyBlock（Animatorがmaterial.*を書く等）を
                // 持つRendererはBRGで表現できないので、そのRendererだけ通常のMeshRenderer経路へ残します。
                // 以前はScene全体のBRGを中止していたため、マーカーを付け忘れた（素材を上書きして
                // 失った）だけでSceneのBRGが動きませんでした。
                if (HasExternalPropertyBlock(renderer))
                {
                    LogExternalPropertyBlockExclusionOnce(renderer);
                    return true;
                }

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
            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            ulong ownerEntityId = EntityId.ToULong(renderer.gameObject.GetEntityId());
            Debug.Log(
                $"[Omni][Scene BRG] {renderer.name} is excluded by " +
                $"{nameof(RadialSceneBatchRendererExclusion)} and remains on the native Radial renderer path. " +
                $"rendererEntityId={entityId}, ownerEntityId={ownerEntityId}, " +
                $"backendGeneration={RadialSceneBatchRendererService.BackendGeneration}.",
                renderer);
        }

        private static readonly System.Collections.Generic.HashSet<ulong> s_ExternalPropertyBlockLogged =
            new System.Collections.Generic.HashSet<ulong>();

        /// <summary>
        /// Omniが配ったもの以外のMaterialPropertyBlockを持つかを返します。条件はBRG構築時の
        /// 失敗判定（<c>RadialSceneBatchBackend.Build</c>）と同じで、明示登録されたRendererは除きます。
        /// </summary>
        internal static bool HasExternalPropertyBlock(MeshRenderer renderer)
        {
            return renderer != null && renderer.HasPropertyBlock() &&
                !RadialBatchRendererRegistry.TryGetValues(renderer, out _) &&
                !RadialGlobalRenderSystem.IsOmniOwnedPropertyBlock(renderer) &&
                !RadialGlobalRenderSystem.IsWarpExcluded(renderer);
        }

        private static void LogExternalPropertyBlockExclusionOnce(MeshRenderer renderer)
        {
            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (!s_ExternalPropertyBlockLogged.Add(entityId))
            {
                return;
            }

            Debug.Log(
                $"[Omni][Scene BRG] {renderer.name} has an external MaterialPropertyBlock and remains on " +
                $"the native Radial renderer path. rendererEntityId={entityId}, " +
                $"backendGeneration={RadialSceneBatchRendererService.BackendGeneration}.",
                renderer);
        }

        private static void RequestRendererReevaluation()
        {
            RadialSceneBatchRendererService.RequestRebuild();
            RadialGlobalRenderSystem.MarkDirty();
        }
    }
}
