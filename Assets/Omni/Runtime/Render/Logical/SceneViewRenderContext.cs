using Omni;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// 1台のScene Viewが描画中に使う仮想論理視点です。
    /// Editor側がカメラ単位で供給し、Runtimeの描画処理はLogicalPivotを正本として
    /// オブジェクト相対座標を作ります。
    /// </summary>
    public readonly struct SceneViewRenderContext
    {
        /// <summary>無効なコンテキストです。</summary>
        public static readonly Omni.Logical.SceneViewRenderContext None = default;

        /// <summary>仮想論理視点が有効かどうかです。</summary>
        public readonly bool IsActive;

        /// <summary>Scene Viewピボットの固定小数点論理位置です。</summary>
        public readonly Omni.Logical.Position3 Pivot;

        /// <summary>描画用の物理ピボットです。現行のUnity Scene Viewとの互換用に保持します。</summary>
        public readonly global::UnityEngine.Vector3 PhysicalPivot;

        /// <summary>比較モード中かどうかです。</summary>
        public readonly bool IsComparisonMode;

        private readonly bool hasEye;
        private readonly Omni.Logical.Position3 logicalEye;

        /// <summary>
        /// Scene Viewの仮想論理視点を構築します。
        /// </summary>
        public SceneViewRenderContext(
            in Omni.Logical.Position3 logicalPivot, global::UnityEngine.Vector3 physicalPivot, bool isComparisonMode)
        {
            IsActive = true;
            Pivot = logicalPivot;
            PhysicalPivot = physicalPivot;
            IsComparisonMode = isComparisonMode;
            hasEye = false;
            logicalEye = default;
        }

        /// <summary>Editorが相対基準から求めた論理Eyeを描画時点で凍結します。</summary>
        public SceneViewRenderContext(in Omni.Logical.Position3 logicalPivot, global::UnityEngine.Vector3 physicalPivot,
            bool isComparisonMode, in Omni.Logical.Position3 logicalCameraPosition)
            : this(logicalPivot, physicalPivot, isComparisonMode)
        {
            hasEye = true;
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
            global::UnityEngine.Transform target, out global::UnityEngine.Vector3 relativeHi, out global::UnityEngine.Vector3 relativeLo, out bool precisionGuaranteed)
        {
            relativeHi = global::UnityEngine.Vector3.zero;
            relativeLo = global::UnityEngine.Vector3.zero;
            precisionGuaranteed = false;
            if (!IsActive || target == null)
            {
                return false;
            }

            if (!Omni.Logical.RenderPose.TryResolve(
                    target, out Omni.Logical.RenderPose pose) ||
                !pose.TryGetRelative(
                    Pivot, out Omni.Logical.Vector3 relative) ||
                !relative.TryToFloat3(out float3 high) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    high, out Omni.Logical.Vector3 highValue) ||
                !Omni.Logical.Vector3.TrySubtract(
                    relative, highValue, out Omni.Logical.Vector3 residual) ||
                !residual.TryToFloat3(out float3 low))
            {
                return false;
            }

            precisionGuaranteed = pose.PrecisionGuaranteed;
            relativeHi = new global::UnityEngine.Vector3(high.x, high.y, high.z);
            relativeLo = new global::UnityEngine.Vector3(low.x, low.y, low.z);
            return IsFinite(relativeHi) && IsFinite(relativeLo);
        }

        /// <summary>
        /// カメラ位置をScene Viewピボットの論理位置へ加えた、実際の仮想論理視点を返します。
        /// </summary>
        public bool TryGetCameraPosition(
            global::UnityEngine.Transform cameraTransform, out Omni.Logical.Position3 logicalCameraPosition)
        {
            logicalCameraPosition = Pivot;
            if (!IsActive || cameraTransform == null)
            {
                return false;
            }

            // Unityの絶対Transform位置から再計算すると、極小域ではproxyとの減算でEyeが丸まります。
            // 同じ描画コンテキストを使う面・輪郭・ピッキングは、同じ凍結した論理Eyeを参照します。
            if (hasEye)
            {
                logicalCameraPosition = logicalEye;
                return true;
            }

            global::UnityEngine.Vector3 offset = cameraTransform.position - PhysicalPivot;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(offset.x, offset.y, offset.z),
                    out Omni.Logical.Vector3 logicalOffset))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(
                Pivot, logicalOffset, out logicalCameraPosition);
        }

        private static bool IsFinite(global::UnityEngine.Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }
}
