using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    /// <summary>
    /// Camera が実際に使う URP Renderer の描き方を調べます。
    /// </summary>
    internal static class OmniCameraRenderingPath
    {
        /// <summary>
        /// Camera の Renderer が URP の Forward（Forward+ ではない）なら true を返します。
        /// Forward は追加ライト（2つ目以降の平行光、点光源、スポットライト）を物体ごとのライト一覧
        /// （unity_LightIndices／unity_LightData）で渡します。DOTS instancing（BatchRendererGroup）で描く物体は
        /// この一覧を持たないので、追加ライトが当たりません。Forward+ はクラスタで引くので影響を受けません。
        /// </summary>
        internal static bool UsesForwardPerObjectLights(Camera camera)
        {
            if (camera == null)
            {
                return false;
            }

            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null)
            {
                return false;
            }

            ScriptableRenderer renderer = null;
            if (camera.TryGetComponent(out UniversalAdditionalCameraData cameraData))
            {
                renderer = cameraData.scriptableRenderer;
            }

            if (renderer == null)
            {
                renderer = pipeline.scriptableRenderer;
            }

            if (renderer == null)
            {
                return false;
            }

            ReadOnlySpan<ScriptableRendererData> rendererDataList = pipeline.rendererDataList;
            for (int index = 0; index < rendererDataList.Length; index++)
            {
                if (pipeline.GetRenderer(index) == renderer)
                {
                    return rendererDataList[index] is UniversalRendererData universal &&
                        universal.renderingMode == RenderingMode.Forward;
                }
            }

            return false;
        }
    }
}
