using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 1台のScene Viewが描画中に使う仮想論理視点です。
    /// Editor側がカメラ単位で供給し、Runtimeの描画処理はLogicalPivotを正本として
    /// オブジェクト相対座標を作ります。
    /// </summary>
    public readonly struct SceneViewLogicalRenderContext
    {
        /// <summary>無効なコンテキストです。</summary>
        public static readonly SceneViewLogicalRenderContext None = default;

        /// <summary>仮想論理視点が有効かどうかです。</summary>
        public readonly bool IsActive;

        /// <summary>Scene Viewピボットの固定小数点論理位置です。</summary>
        public readonly LogicalPosition3 LogicalPivot;

        /// <summary>描画用の物理ピボットです。現行のUnity Scene Viewとの互換用に保持します。</summary>
        public readonly Vector3 PhysicalPivot;

        /// <summary>比較モード中かどうかです。</summary>
        public readonly bool IsComparisonMode;

        private readonly bool hasLogicalEye;
        private readonly LogicalPosition3 logicalEye;

        /// <summary>
        /// Scene Viewの仮想論理視点を構築します。
        /// </summary>
        public SceneViewLogicalRenderContext(
            in LogicalPosition3 logicalPivot, Vector3 physicalPivot, bool isComparisonMode)
        {
            IsActive = true;
            LogicalPivot = logicalPivot;
            PhysicalPivot = physicalPivot;
            IsComparisonMode = isComparisonMode;
            hasLogicalEye = false;
            logicalEye = default;
        }

        /// <summary>Editorが相対基準から求めた論理Eyeを描画時点で凍結します。</summary>
        public SceneViewLogicalRenderContext(in LogicalPosition3 logicalPivot, Vector3 physicalPivot,
            bool isComparisonMode, in LogicalPosition3 logicalCameraPosition)
            : this(logicalPivot, physicalPivot, isComparisonMode)
        {
            hasLogicalEye = true;
            logicalEye = logicalCameraPosition;
        }

        /// <summary>
        /// 指定Transformの原点を、仮想論理ピボットからのHi/Lo相対座標へ変換します。
        /// </summary>
        /// <param name="target">描画対象Transform。nullなら失敗します。</param>
        /// <param name="relativeHi">float化した相対座標の上位値です。</param>
        /// <param name="relativeLo">上位値からこぼれた残差です。</param>
        /// <param name="precisionGuaranteed">論理位置プロバイダーを使えた場合はtrueです。</param>
        /// <returns>有限な相対座標を構築できた場合はtrueです。</returns>
        public bool TryGetObjectRelativeHiLo(
            Transform target, out Vector3 relativeHi, out Vector3 relativeLo, out bool precisionGuaranteed)
        {
            relativeHi = Vector3.zero;
            relativeLo = Vector3.zero;
            precisionGuaranteed = false;
            if (!IsActive || target == null)
            {
                return false;
            }

            if (!LogicalRenderPose.TryResolve(
                    target, out LogicalRenderPose pose) ||
                !pose.TryGetRelative(
                    LogicalPivot, out LogicalVector3 relative) ||
                !relative.TryToFloat3(out float3 high) ||
                !LogicalVector3.TryFromFloat3(
                    high, out LogicalVector3 highLogical) ||
                !LogicalVector3.TrySubtract(
                    relative, highLogical, out LogicalVector3 residual) ||
                !residual.TryToFloat3(out float3 low))
            {
                return false;
            }

            precisionGuaranteed = pose.PrecisionGuaranteed;
            relativeHi = new Vector3(high.x, high.y, high.z);
            relativeLo = new Vector3(low.x, low.y, low.z);
            return IsFinite(relativeHi) && IsFinite(relativeLo);
        }

        /// <summary>
        /// カメラ位置をScene Viewピボットの論理位置へ加えた、実際の仮想論理視点を返します。
        /// </summary>
        public bool TryGetLogicalCameraPosition(
            Transform cameraTransform, out LogicalPosition3 logicalCameraPosition)
        {
            logicalCameraPosition = LogicalPivot;
            if (!IsActive || cameraTransform == null)
            {
                return false;
            }

            // Unityの絶対Transform位置から再計算すると、極小域ではproxyとの減算でEyeが丸まります。
            // 同じ描画コンテキストを使う面・輪郭・ピッキングは、同じ凍結した論理Eyeを参照します。
            if (hasLogicalEye)
            {
                logicalCameraPosition = logicalEye;
                return true;
            }

            Vector3 offset = cameraTransform.position - PhysicalPivot;
            if (!LogicalVector3.TryFromFloat3(
                    new float3(offset.x, offset.y, offset.z),
                    out LogicalVector3 logicalOffset))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(
                LogicalPivot, logicalOffset, out logicalCameraPosition);
        }

        private static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }
}
