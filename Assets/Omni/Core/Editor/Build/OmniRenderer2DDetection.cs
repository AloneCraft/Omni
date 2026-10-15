using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>
    /// URPの2D Renderer(Renderer2DData)かどうかを判定します。Radialは2D Rendererに対応しません
    /// (URPの2D ShaderはRadial変換の対象外)。Radial以外のカメラが2D Rendererを使うことは止めません。
    /// </summary>
    internal static class OmniRenderer2DDetection
    {
        internal static bool IsRenderer2DData(ScriptableRendererData rendererData)
        {
            return rendererData != null &&
                rendererData.GetType().FullName ==
                "UnityEngine.Rendering.Universal.Renderer2DData";
        }
    }
}
