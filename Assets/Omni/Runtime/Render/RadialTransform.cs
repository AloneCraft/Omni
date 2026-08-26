using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 1台のRadialカメラから見た、1オブジェクトの一時的な表示変換です。
    /// Componentではなく、Scene/Prefabへシリアライズされません。
    /// </summary>
    public readonly struct RadialTransform
    {
        /// <summary>カメラ相対位置へ掛ける2進指数です。</summary>
        public readonly float RelativePositionExponent;

        /// <summary>object-to-logical基底へ掛ける2進指数です。</summary>
        public readonly float BasisExponent;

        /// <summary>2進指数を除いたカメラ相対位置です。</summary>
        public readonly Vector3 RelativePositionMantissa;

        /// <summary>2進指数を除いたobject-to-logical基底の第1行です。</summary>
        public readonly Vector4 BasisRow0;
        /// <summary>2進指数を除いたobject-to-logical基底の第2行です。</summary>
        public readonly Vector4 BasisRow1;
        /// <summary>2進指数を除いたobject-to-logical基底の第3行です。</summary>
        public readonly Vector4 BasisRow2;

        /// <summary>法線用の逆転置基底第1行です。</summary>
        public readonly Vector4 NormalRow0;
        /// <summary>法線用の逆転置基底第2行です。</summary>
        public readonly Vector4 NormalRow1;
        /// <summary>法線用の逆転置基底第3行です。</summary>
        public readonly Vector4 NormalRow2;

        /// <summary>対象のLogicalTransformから精度を保って導出できた場合はtrueです。</summary>
        public readonly bool PrecisionGuaranteed;

        private RadialTransform(
            float relativePositionExponent,
            float basisExponent,
            Vector3 relativePositionMantissa,
            Vector4 basisRow0,
            Vector4 basisRow1,
            Vector4 basisRow2,
            Vector4 normalRow0,
            Vector4 normalRow1,
            Vector4 normalRow2,
            bool precisionGuaranteed)
        {
            RelativePositionExponent = relativePositionExponent;
            BasisExponent = basisExponent;
            RelativePositionMantissa = relativePositionMantissa;
            BasisRow0 = basisRow0;
            BasisRow1 = basisRow1;
            BasisRow2 = basisRow2;
            NormalRow0 = normalRow0;
            NormalRow1 = normalRow1;
            NormalRow2 = normalRow2;
            PrecisionGuaranteed = precisionGuaranteed;
        }

        /// <summary>
        /// 指定したRadial中心と対象から、カメラ相対表示変換を構築します。
        /// 対象と基準中心をLogical姿勢として解決し、減算後にmantissa/exponentへ分離します。
        /// </summary>
        public static bool TryCreate(
            Transform radialCenter,
            Transform target,
            out RadialTransform result)
        {
            result = default;
            if (radialCenter == null || target == null)
            {
                return false;
            }

            if (LogicalRenderPose.TryResolve(
                    radialCenter, out LogicalRenderPose centerPose) &&
                LogicalRenderPose.TryResolve(
                    target, out LogicalRenderPose targetPose) &&
                targetPose.TryGetRelative(
                    centerPose.Position, out LogicalVector3 relative))
            {
                return TryEncode(
                    relative,
                    targetPose.Basis,
                    // 中心はfloat境界から無損失にLogical化して相対差分へ使うだけです。
                    // 対象の位置・基底がLogical正本なら、中心が通常Transformでも対象姿勢の
                    // 精度保証を不要に落としてはいけません。
                    targetPose.PrecisionGuaranteed,
                    out result);
            }

            return false;
        }

        /// <summary>
        /// 解決済みの論理描画姿勢から、指定論理中心に対するRadialTransformを構築します。
        /// GPU本体、有限描画プロキシ、独自選択輪郭が同じ姿勢を再利用するための経路です。
        /// </summary>
        public static bool TryCreate(
            in LogicalPosition3 logicalCenter,in LogicalRenderPose pose,
            out RadialTransform result)
        {
            result=default;
            if (!pose.TryGetRelative(
                    logicalCenter, out LogicalVector3 relative))
            {
                return false;
            }

            return TryEncode(
                relative, pose.Basis, pose.PrecisionGuaranteed, out result);
        }

        /// <summary>
        /// カメラの目など、基底を伴わないLogical相対ベクトルをGPU用の仮数・指数へ符号化します。
        /// 絶対float座標を復元せず、<see cref="RadialTransform"/>と同じ丸め規約を共有します。
        /// </summary>
        internal static bool TryEncodeRelativeVector(
            in LogicalVector3 value,
            out Vector3 mantissa,
            out float exponent)
        {
            mantissa = Vector3.zero;
            exponent = 0.0f;
            if (!TryEncodeVector(value, out int encodedExponent, out mantissa))
            {
                return false;
            }

            exponent = encodedExponent;
            return true;
        }
        private static bool TryEncode(
            in LogicalVector3 relative,
            in LogicalMatrix3x3 basis,
            bool precisionGuaranteed,
            out RadialTransform result)
        {
            result = default;
            if (!TryEncodeVector(
                    relative,
                    out int positionExponent,
                    out Vector3 positionMantissa) ||
                !TryEncodeMatrix(
                    basis,
                    out int basisExponent,
                    out Vector4 basisRow0,
                    out Vector4 basisRow1,
                    out Vector4 basisRow2))
            {
                return false;
            }

            LogicalMatrix3x3 normalBasis = LogicalMatrix3x3.Identity;
            if (basis.TryInverse(out LogicalMatrix3x3 inverse))
            {
                normalBasis = Transpose(inverse);
            }

            if (!TryEncodeMatrix(
                    normalBasis,
                    out _,
                    out Vector4 normalRow0,
                    out Vector4 normalRow1,
                    out Vector4 normalRow2))
            {
                return false;
            }

            result = new RadialTransform(
                positionExponent,
                basisExponent,
                positionMantissa,
                basisRow0,
                basisRow1,
                basisRow2,
                normalRow0,
                normalRow1,
                normalRow2,
                precisionGuaranteed);
            return IsFinite(result.RelativePositionMantissa) &&
                IsFinite(result.BasisRow0) && IsFinite(result.BasisRow1) &&
                IsFinite(result.BasisRow2) && IsFinite(result.NormalRow0) &&
                IsFinite(result.NormalRow1) && IsFinite(result.NormalRow2);
        }

        private static bool TryEncodeVector(
            in LogicalVector3 value,
            out int exponent,
            out Vector3 mantissa)
        {
            exponent = Mathf.Max(
                ExponentFor(value.X),
                Mathf.Max(ExponentFor(value.Y), ExponentFor(value.Z)));
            mantissa = default;
            if (!TryScaleToFloat(value.X, exponent, out float x) ||
                !TryScaleToFloat(value.Y, exponent, out float y) ||
                !TryScaleToFloat(value.Z, exponent, out float z))
            {
                return false;
            }

            mantissa = new Vector3(x, y, z);
            return IsFinite(mantissa);
        }

        private static bool TryEncodeMatrix(
            in LogicalMatrix3x3 value,
            out int exponent,
            out Vector4 row0,
            out Vector4 row1,
            out Vector4 row2)
        {
            exponent = ExponentFor(value.M00);
            exponent = Mathf.Max(exponent, ExponentFor(value.M01));
            exponent = Mathf.Max(exponent, ExponentFor(value.M02));
            exponent = Mathf.Max(exponent, ExponentFor(value.M10));
            exponent = Mathf.Max(exponent, ExponentFor(value.M11));
            exponent = Mathf.Max(exponent, ExponentFor(value.M12));
            exponent = Mathf.Max(exponent, ExponentFor(value.M20));
            exponent = Mathf.Max(exponent, ExponentFor(value.M21));
            exponent = Mathf.Max(exponent, ExponentFor(value.M22));
            row0 = row1 = row2 = default;

            if (!TryScaleToFloat(value.M00, exponent, out float m00) ||
                !TryScaleToFloat(value.M01, exponent, out float m01) ||
                !TryScaleToFloat(value.M02, exponent, out float m02) ||
                !TryScaleToFloat(value.M10, exponent, out float m10) ||
                !TryScaleToFloat(value.M11, exponent, out float m11) ||
                !TryScaleToFloat(value.M12, exponent, out float m12) ||
                !TryScaleToFloat(value.M20, exponent, out float m20) ||
                !TryScaleToFloat(value.M21, exponent, out float m21) ||
                !TryScaleToFloat(value.M22, exponent, out float m22))
            {
                return false;
            }

            row0 = new Vector4(m00, m01, m02, 0.0f);
            row1 = new Vector4(m10, m11, m12, 0.0f);
            row2 = new Vector4(m20, m21, m22, 0.0f);
            return IsFinite(row0) && IsFinite(row1) && IsFinite(row2);
        }

        private static bool TryScaleToFloat(
            in LogicalScalar value,
            int exponent,
            out float scaled)
        {
            scaled = default;
            return LogicalScalar.TryScaleByPowerOfTwo(
                    value, -exponent, out LogicalScalar normalized) &&
                normalized.TryToFloat(out scaled);
        }

        private static int ExponentFor(in LogicalScalar value)
        {
            if (value.IsZero)
            {
                return 0;
            }

            LogicalIntRaw magnitude = value.Raw;
            if (value.IsNegative &&
                LogicalIntRaw.TryNegate(value.Raw, out LogicalIntRaw positive))
            {
                magnitude = positive;
            }

            return LogicalBitUtility.HighestSetBitPosition(magnitude) -
                LogicalScalar.FractionalBits;
        }

        private static LogicalMatrix3x3 Transpose(
            in LogicalMatrix3x3 value)
        {
            return new LogicalMatrix3x3(
                value.M00, value.M10, value.M20,
                value.M01, value.M11, value.M21,
                value.M02, value.M12, value.M22);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool IsFinite(Vector4 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) &&
            float.IsFinite(value.z) && float.IsFinite(value.w);
    }
}
