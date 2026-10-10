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

        /// <summary>
        /// このScene ViewカメラではRadial比較対象を描画・Picking・影から除外するかどうかです。
        /// </summary>
        public readonly bool SuppressRadialComparisonTargets;

        private readonly bool hasEye;
        private readonly Omni.Logical.Position3 logicalEye;

        /// <summary>自己中心Scene Viewの論理Eyeから表示Eyeへのメートル残差。Logicalの固定小数点へ丸めず、保存しません。</summary>
        internal readonly double3 EyePresentationResidual;

        /// <summary>
        /// Scene Viewの仮想論理視点を構築します。
        /// </summary>
        public SceneViewRenderContext(
            in Omni.Logical.Position3 logicalPivot, global::UnityEngine.Vector3 physicalPivot, bool isComparisonMode)
            : this(
                logicalPivot,
                physicalPivot,
                isComparisonMode,
                suppressRadialComparisonTargets: false)
        {
        }

        /// <summary>
        /// Scene Viewの仮想論理視点と、カメラ単位の比較対象抑止を構築します。
        /// </summary>
        public SceneViewRenderContext(
            in Omni.Logical.Position3 logicalPivot,
            global::UnityEngine.Vector3 physicalPivot,
            bool isComparisonMode,
            bool suppressRadialComparisonTargets)
        {
            IsActive = true;
            Pivot = logicalPivot;
            PhysicalPivot = physicalPivot;
            IsComparisonMode = isComparisonMode;
            SuppressRadialComparisonTargets = suppressRadialComparisonTargets;
            hasEye = false;
            logicalEye = default;
            EyePresentationResidual = double3.zero;
        }

        /// <summary>Editorが相対基準から求めた論理Eyeを描画時点で凍結します。</summary>
        public SceneViewRenderContext(in Omni.Logical.Position3 logicalPivot, global::UnityEngine.Vector3 physicalPivot,
            bool isComparisonMode, in Omni.Logical.Position3 logicalCameraPosition)
            : this(
                logicalPivot,
                physicalPivot,
                isComparisonMode,
                logicalCameraPosition,
                suppressRadialComparisonTargets: false)
        {
        }

        /// <summary>
        /// Editorが相対基準から求めた論理Eyeと、カメラ単位の比較対象抑止を凍結します。
        /// </summary>
        public SceneViewRenderContext(
            in Omni.Logical.Position3 logicalPivot,
            global::UnityEngine.Vector3 physicalPivot,
            bool isComparisonMode,
            in Omni.Logical.Position3 logicalCameraPosition,
            bool suppressRadialComparisonTargets)
            : this(
                logicalPivot,
                physicalPivot,
                isComparisonMode,
                suppressRadialComparisonTargets)
        {
            hasEye = true;
            logicalEye = logicalCameraPosition;
        }

        /// <summary>極小Orbitの論理Eyeと連続表示残差を同じ描画時点で凍結します。</summary>
        internal SceneViewRenderContext(in Position3 logicalPivot, global::UnityEngine.Vector3 physicalPivot,
            bool isComparisonMode, in Position3 logicalCameraPosition, in double3 eyePresentationResidual)
            : this(
                logicalPivot,
                physicalPivot,
                isComparisonMode,
                logicalCameraPosition,
                eyePresentationResidual,
                suppressRadialComparisonTargets: false)
        {
        }

        /// <summary>極小Orbitの論理Eye、表示残差、比較対象抑止を同じ描画時点で凍結します。</summary>
        internal SceneViewRenderContext(
            in Position3 logicalPivot,
            global::UnityEngine.Vector3 physicalPivot,
            bool isComparisonMode,
            in Position3 logicalCameraPosition,
            in double3 eyePresentationResidual,
            bool suppressRadialComparisonTargets)
            : this(
                logicalPivot,
                physicalPivot,
                isComparisonMode,
                logicalCameraPosition,
                suppressRadialComparisonTargets)
        {
            EyePresentationResidual = math.all(math.isfinite(eyePresentationResidual))
                ? eyePresentationResidual : double3.zero;
        }

        /// <summary>表示残差をGPUと共通の2進仮数・指数へ変換します。</summary>
        internal bool TryEncodeEyePresentationResidual(out float3 mantissa, out float exponent)
        {
            mantissa = float3.zero;
            exponent = 0;
            double maximum = math.cmax(math.abs(EyePresentationResidual));
            if (!double.IsFinite(maximum)) return false;
            if (maximum == 0) return true;
            exponent = (float)System.Math.Floor(System.Math.Log(maximum, 2));
            mantissa = (float3)(EyePresentationResidual / System.Math.Pow(2, exponent));
            return math.all(math.isfinite(mantissa));
        }

        /// <summary>GPU同様、Radial写像前の相対値から残差を引き、非線形写像の量子境界を解消します。</summary>
        internal bool TrySubtractEyePresentationResidual(ref float3 mantissa, ref float exponent)
        {
            if (math.all(EyePresentationResidual == double3.zero)) return true;
            if (!TryEncodeEyePresentationResidual(out float3 eye, out float eyeExponent)) return false;
            float commonExponent = math.max(exponent, eyeExponent);
            mantissa = mantissa * math.exp2(math.clamp(exponent - commonExponent, -126f, 0f)) -
                eye * math.exp2(math.clamp(eyeExponent - commonExponent, -126f, 0f));
            exponent = commonExponent;
            return math.all(math.isfinite(mantissa));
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
