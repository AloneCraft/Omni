using Omni;
using Omni;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// CameraCombinationVerificationのTMPラベルなど、カメラごとに論理姿勢が変わるRendererへ
    /// Transformを書き戻さず描画姿勢を供給するインターフェースです。
    /// </summary>
    public interface IRenderPoseProvider
    {
        /// <summary>
        /// 指定カメラの描画中に使う論理姿勢を返します。
        /// </summary>
        /// <param name="camera">現在描画中のカメラです。</param>
        /// <param name="context">GPU描画時に凍結されたScene View論理コンテキストです。</param>
        /// <param name="pose">Transformへ書き戻さない論理描画姿勢です。</param>
        bool TryGetRenderPose(
            Camera camera,in Omni.Logical.SceneViewRenderContext context,out Omni.Logical.RenderPose pose);
    }

    /// <summary>
    /// BRG上でカメラ正対するラベルへ、カメラ非依存の論理アンカー姿勢を供給します。
    /// </summary>
    /// <remarks>
    /// カメラごとの表面位置とbillboard基底はGPUの共有カメラpacketから導出します。
    /// そのため、ProviderはRendererのTransformを書き換えず、親球などの安定した正本だけを
    /// 返してください。
    /// </remarks>
    public interface IRadialBatchCameraFacingLabelProvider
    {
        /// <summary>カメラ非依存の論理アンカー姿勢を返します。</summary>
        bool TryGetBatchAnchorPose(out Omni.Logical.RenderPose pose);
    }
}
