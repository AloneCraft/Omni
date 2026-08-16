using ScaleSpace.Render;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// CameraCombinationVerificationのTMPラベルなど、カメラごとに論理姿勢が変わるRendererへ
    /// Transformを書き戻さず描画姿勢を供給するインターフェースです。
    /// </summary>
    public interface ILogicalRenderPoseProvider
    {
        /// <summary>
        /// 指定カメラの描画中に使う論理姿勢を返します。
        /// </summary>
        /// <param name="camera">現在描画中のカメラです。</param>
        /// <param name="context">GPU描画時に凍結されたScene View論理コンテキストです。</param>
        /// <param name="pose">Transformへ書き戻さない論理描画姿勢です。</param>
        bool TryGetLogicalRenderPose(
            Camera camera,in SceneViewLogicalRenderContext context,out LogicalRenderPose pose);
    }
}
