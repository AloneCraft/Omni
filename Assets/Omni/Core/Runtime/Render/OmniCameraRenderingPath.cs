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
            return TryGetUniversalRenderer(camera, out _, out RenderingMode mode) &&
                mode == RenderingMode.Forward;
        }

        /// <summary>カメラが使用する Universal Renderer と設定された描画方式を取得します。</summary>
        internal static bool TryGetUniversalRenderer(
            Camera camera, out ScriptableRenderer renderer, out RenderingMode mode)
        {
            bool found = TryGetUniversalRendererData(camera, out renderer, out UniversalRendererData data);
            mode = found ? data.renderingMode : default;
            return found;
        }

        internal static bool TryGetUniversalRendererData(
            Camera camera, out ScriptableRenderer renderer, out UniversalRendererData data)
        {
            renderer = null;
            data = null;
            if (camera == null)
            {
                return false;
            }

            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null)
            {
                return false;
            }

            if (camera.TryGetComponent(out UniversalAdditionalCameraData cameraData))
            {
                renderer = cameraData.scriptableRenderer;
            }

            if (renderer == null)
            {
                // 割り当て直後で URP がまだ Pipeline を作っていない間は、Asset の Renderer 配列が Renderer データより短い。
                // scriptableRenderer はその配列を既定の番号で直接引くので範囲外になる。GetRenderer は配列を作り直してから返す。
                renderer = pipeline.renderers.Length < pipeline.rendererDataList.Length
                    ? pipeline.GetRenderer(-1)
                    : pipeline.scriptableRenderer;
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
                    if (rendererDataList[index] is UniversalRendererData universal)
                    {
                        data = universal;
                        return true;
                    }

                    break;
                }
            }

            return false;
        }
    }
}
