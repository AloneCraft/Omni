using Omni;

namespace Omni.Logical
{
    /// <summary>
    /// Scene View の高精度表示に使うワールド論理位置を提供します。
    /// <para>
    /// CameraCombinationVerification など、Unity の <c>Transform.position</c> だけでは
    /// 下位ビットを保持できない対象に付く <see cref="Omni.Logical.Transform"/> と同じ契約です。
    /// 実装しない対象は描画を継続できますが、Scene View 上では精度保証外として扱われます。
    /// </para>
    /// </summary>
    public interface ISceneViewPositionProvider
    {
        /// <summary>
        /// 固定小数点のワールド論理姿勢を取得します。
        /// </summary>
        /// <param name="worldPosition">論理ワールド位置。失敗時はゼロです。</param>
        /// <param name="worldRotation">論理ワールド回転。失敗時は恒等回転です。</param>
        /// <param name="worldScale">論理ワールド一様スケール。失敗時は1です。</param>
        /// <returns>精密な論理姿勢を取得できた場合はtrueです。</returns>
        bool TryGetWorld(
            out Omni.Logical.Position3 worldPosition,
            out Omni.Logical.Quaternion worldRotation,
            out Omni.Logical.Scalar worldScale);
    }
}
