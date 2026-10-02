using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// 正本（永続Material）へ戻せないScene Materialを使うRendererを、Scene BRGの自動所有から外します。
    /// URP 3DサンプルのGardenのように、スクリプトがEditモードで照明ごとのMaterialを複製すると、
    /// そのRendererのsidecarを作れずPlay準備全体が止まり、Playに入れませんでした。
    /// そのRendererだけを通常のRadial MeshRenderer経路へ残します。
    /// Omniの実行時クローン（元Materialが分かるもの）と明示登録Rendererは対象外です。
    /// </summary>
    [InitializeOnLoad]
    internal static class RadialSceneBrgUnmappedMaterialRegistration
    {
        static RadialSceneBrgUnmappedMaterialRegistration()
        {
            RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(IsUnmapped);
        }

        internal static bool IsUnmapped(MeshRenderer renderer, int slot, Material material)
        {
            if (material == null || EditorUtility.IsPersistent(material))
            {
                return false;
            }

            if (RadialGlobalRenderSystem.TryGetRuntimeOriginalMaterial(renderer, slot, out Material original) &&
                original != null)
            {
                return false;
            }

            return !RadialBatchRendererRegistry.TryGetValues(renderer, out _);
        }
    }
}
