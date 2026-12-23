using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Rendering.Radial
{
    /// <summary>
    /// Camera位置に依存しないobject-to-logical基底と法線基底の有限GPU packetです。
    /// Rendererの姿勢が変わらない間、複数Camera・複数Repaintで再利用できます。
    /// </summary>
    internal readonly struct BasisPacket
    {
        internal readonly float Exponent;
        internal readonly Vector4 Row0;
        internal readonly Vector4 Row1;
        internal readonly Vector4 Row2;
        internal readonly Vector4 NormalRow0;
        internal readonly Vector4 NormalRow1;
        internal readonly Vector4 NormalRow2;

        internal BasisPacket(
            float exponent,
            Vector4 row0,
            Vector4 row1,
            Vector4 row2,
            Vector4 normalRow0,
            Vector4 normalRow1,
            Vector4 normalRow2)
        {
            Exponent = exponent;
            Row0 = row0;
            Row1 = row1;
            Row2 = row2;
            NormalRow0 = normalRow0;
            NormalRow1 = normalRow1;
            NormalRow2 = normalRow2;
        }
    }

    /// <summary>
    /// 1台のRadialカメラから見た、1オブジェクトの一時的な表示変換です。
    /// Componentではなく、Scene/Prefabへシリアライズされません。
    /// </summary>
    public readonly struct DrawTransform
    {
        /// <summary>カメラ相対位置へ掛ける2進指数です。</summary>
        public readonly float RelativePositionExponent;

        /// <summary>object-to-logical基底へ掛ける2進指数です。</summary>
        public readonly float BasisExponent;

        /// <summary>2進指数を除いたカメラ相対位置です。</summary>
        public readonly global::UnityEngine.Vector3 RelativePositionMantissa;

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

        private DrawTransform(
            float relativePositionExponent,
            float basisExponent,
            global::UnityEngine.Vector3 relativePositionMantissa,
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
            global::UnityEngine.Transform radialCenter,
            global::UnityEngine.Transform target,
            out Omni.Rendering.Radial.DrawTransform result)
        {
            result = default;
            if (radialCenter == null || target == null)
            {
                return false;
            }

            if (Omni.Logical.RenderPose.TryResolve(
                    radialCenter, out Omni.Logical.RenderPose centerPose) &&
                Omni.Logical.RenderPose.TryResolve(
                    target, out Omni.Logical.RenderPose targetPose) &&
                targetPose.TryGetRelative(
                    centerPose.Position, out Omni.Logical.Vector3 relative))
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
            in Omni.Logical.Position3 logicalCenter,in Omni.Logical.RenderPose pose,
            out Omni.Rendering.Radial.DrawTransform result)
        {
            result=default;
            if (!pose.TryGetRelative(
                    logicalCenter, out Omni.Logical.Vector3 relative))
            {
                return false;
            }

            return TryEncode(
                relative, pose.Basis, pose.PrecisionGuaranteed, out result);
        }

        internal static bool TryCreate(
            in Omni.Logical.Position3 logicalCenter,
            in Omni.Logical.RenderPose pose,
            in Omni.Rendering.Radial.BasisPacket basisPacket,
            out Omni.Rendering.Radial.DrawTransform result,
            bool retainDepthResidual = false)
        {
            result = default;
            if (!pose.TryGetRelative(
                    logicalCenter, out Omni.Logical.Vector3 relative) ||
                !TryEncodeVector(
                    relative,
                    out int positionExponent,
                    out global::UnityEngine.Vector3 positionMantissa))
            {
                return false;
            }

            // Only the camera-scoped Renderer packet owns these spare components.
            // The cached basis stays independent of the camera and of the depth format.
            Vector4 row0 = basisPacket.Row0, row1 = basisPacket.Row1, row2 = basisPacket.Row2;
            if (retainDepthResidual && relative.X.TryToDouble(out double x) &&
                relative.Y.TryToDouble(out double y) && relative.Z.TryToDouble(out double z))
            {
                double scale = System.BitConverter.Int64BitsToDouble((1023L - positionExponent) << 52);
                row0.w = (float)(x * scale - positionMantissa.x);
                row1.w = (float)(y * scale - positionMantissa.y);
                row2.w = (float)(z * scale - positionMantissa.z);
            }
            result = new Omni.Rendering.Radial.DrawTransform(
                positionExponent,
                basisPacket.Exponent,
                positionMantissa,
                row0,
                row1,
                row2,
                basisPacket.NormalRow0,
                basisPacket.NormalRow1,
                basisPacket.NormalRow2,
                pose.PrecisionGuaranteed);
            return IsFinite(result.RelativePositionMantissa);
        }

        internal static bool TryCreateBasisPacket(
            in Omni.Logical.Matrix3x3 basis,
            out Omni.Rendering.Radial.BasisPacket packet)
        {
            packet = default;
            if (!TryEncodeMatrix(
                    basis,
                    out int basisExponent,
                    out Vector4 basisRow0,
                    out Vector4 basisRow1,
                    out Vector4 basisRow2))
            {
                return false;
            }

            if (!TryCreateFiniteNormalRows(
                    basisRow0,
                    basisRow1,
                    basisRow2,
                    out Vector4 normalRow0,
                    out Vector4 normalRow1,
                    out Vector4 normalRow2) &&
                !TryCreateNormalRows(
                    basis,
                    out normalRow0,
                    out normalRow1,
                    out normalRow2))
            {
                return false;
            }

            packet = new Omni.Rendering.Radial.BasisPacket(
                basisExponent,
                basisRow0,
                basisRow1,
                basisRow2,
                normalRow0,
                normalRow1,
                normalRow2);
            return true;
        }

        /// <summary>
        /// カメラの目など、基底を伴わないLogical相対ベクトルをGPU用の仮数・指数へ符号化します。
        /// 絶対float座標を復元せず、<see cref="Omni.Rendering.Radial.DrawTransform"/>と同じ丸め規約を共有します。
        /// </summary>
        internal static bool TryEncodeRelativeVector(
            in Omni.Logical.Vector3 value,
            out global::UnityEngine.Vector3 mantissa,
            out float exponent)
        {
            mantissa = global::UnityEngine.Vector3.zero;
            exponent = 0.0f;
            if (!TryEncodeVector(value, out int encodedExponent, out mantissa))
            {
                return false;
            }

            exponent = encodedExponent;
            return true;
        }

        /// <summary>
        /// 論理Basisを共通の2進指数と有限float行列へ符号化します。
        /// CameraCombinationVerificationの球面ラベルが、カメラごとに任意精度逆行列を
        /// 再計算せず、方向と姿勢だけを有限描画空間で評価するために使います。
        /// </summary>
        /// <param name="value">object-to-logicalの論理Basis。</param>
        /// <param name="mantissa">共通指数を除いた列優先float行列。失敗時は単位行列。</param>
        /// <param name="exponent">全成分へ共通して掛ける2進指数。</param>
        /// <returns>全成分を有限floatへ符号化できた場合はtrue。</returns>
        internal static bool TryEncodeBasis(
            in Omni.Logical.Matrix3x3 value,
            out float3x3 mantissa,
            out int exponent)
        {
            mantissa = float3x3.identity;
            if (!TryEncodeMatrix(
                    value,
                    out exponent,
                    out Vector4 row0,
                    out Vector4 row1,
                    out Vector4 row2))
            {
                return false;
            }

            // float3x3のコンストラクターは列を受け取るため、行優先packetから転置せず
            // 元のmatrix * vectorと同じ意味になる列を組み立てます。
            mantissa = new float3x3(
                new float3(row0.x, row1.x, row2.x),
                new float3(row0.y, row1.y, row2.y),
                new float3(row0.z, row1.z, row2.z));
            return math.all(math.isfinite(mantissa.c0)) &&
                math.all(math.isfinite(mantissa.c1)) &&
                math.all(math.isfinite(mantissa.c2));
        }

        /// <summary>
        /// GPUのRadial頂点処理と同じ仮数・指数演算で、ローカル頂点を
        /// ワープ中心相対のLogical頂点へ合成します。
        /// </summary>
        /// <remarks>
        /// Mesh頂点は描画時だけ存在する連続な相対値です。Logicalの最小量子より小さい
        /// 表面オフセットを保持するため、合成結果をLogical.Vector3へ戻しません。
        /// </remarks>
        public bool TryComposeLocalPoint(
            in float3 positionOS,
            out float3 relativeMantissa,
            out float relativeExponent)
        {
            relativeMantissa = float3.zero;
            relativeExponent = 0.0f;
            if (!math.all(math.isfinite(positionOS)) ||
                !float.IsFinite(RelativePositionExponent) ||
                !float.IsFinite(BasisExponent))
            {
                return false;
            }

            float3 row0 = new(BasisRow0.x, BasisRow0.y, BasisRow0.z);
            float3 row1 = new(BasisRow1.x, BasisRow1.y, BasisRow1.z);
            float3 row2 = new(BasisRow2.x, BasisRow2.y, BasisRow2.z);
            float3 localMantissa = new(
                math.dot(row0, positionOS),
                math.dot(row1, positionOS),
                math.dot(row2, positionOS));
            float3 centerMantissa = new(
                RelativePositionMantissa.x,
                RelativePositionMantissa.y,
                RelativePositionMantissa.z);
            if (!math.all(math.isfinite(localMantissa)) ||
                !math.all(math.isfinite(centerMantissa)))
            {
                return false;
            }

            relativeExponent = math.max(
                RelativePositionExponent, BasisExponent);
            float centerShift = math.clamp(
                RelativePositionExponent - relativeExponent, -126.0f, 0.0f);
            float localShift = math.clamp(
                BasisExponent - relativeExponent, -126.0f, 0.0f);
            relativeMantissa =
                centerMantissa * math.exp2(centerShift) +
                localMantissa * math.exp2(localShift);
            return math.all(math.isfinite(relativeMantissa));
        }

        private static bool TryEncode(
            in Omni.Logical.Vector3 relative,
            in Omni.Logical.Matrix3x3 basis,
            bool precisionGuaranteed,
            out Omni.Rendering.Radial.DrawTransform result)
        {
            result = default;
            if (!TryEncodeVector(
                    relative,
                    out int positionExponent,
                    out global::UnityEngine.Vector3 positionMantissa) ||
                !TryCreateBasisPacket(
                    basis,
                    out Omni.Rendering.Radial.BasisPacket basisPacket))
            {
                return false;
            }

            // 頂点が実際に使う有限basisと同じ行列から法線逆転置を作ります。
            // 任意精度basis.TryInverseは正しい一方、3x3のWideInt除算をCamera×Rendererごとに
            // 実行していたためCameraCombinationVerificationで描画時間の99%以上を占めました。
            // basis全体へ掛かる2^basisExponentは法線の正規化で消える共通係数なので、
            // GPUへ渡すmantissaの逆転置を有限floatで求めても方向は同一です。
            // 極端な異方性で有限行列が退化した場合だけ従来の任意精度経路へ戻します。
            result = new Omni.Rendering.Radial.DrawTransform(
                positionExponent,
                basisPacket.Exponent,
                positionMantissa,
                basisPacket.Row0,
                basisPacket.Row1,
                basisPacket.Row2,
                basisPacket.NormalRow0,
                basisPacket.NormalRow1,
                basisPacket.NormalRow2,
                precisionGuaranteed);
            return IsFinite(result.RelativePositionMantissa) &&
                IsFinite(result.BasisRow0) && IsFinite(result.BasisRow1) &&
                IsFinite(result.BasisRow2) && IsFinite(result.NormalRow0) &&
                IsFinite(result.NormalRow1) && IsFinite(result.NormalRow2);
        }

        private static bool TryCreateFiniteNormalRows(
            in Vector4 basisRow0,
            in Vector4 basisRow1,
            in Vector4 basisRow2,
            out Vector4 normalRow0,
            out Vector4 normalRow1,
            out Vector4 normalRow2)
        {
            normalRow0 = normalRow1 = normalRow2 = default;
            var basis = new float3x3(
                new float3(basisRow0.x, basisRow1.x, basisRow2.x),
                new float3(basisRow0.y, basisRow1.y, basisRow2.y),
                new float3(basisRow0.z, basisRow1.z, basisRow2.z));
            float determinant = math.determinant(basis);
            if (!float.IsFinite(determinant) || math.abs(determinant) <= 1.0e-20f)
            {
                return false;
            }

            float3x3 normal = math.transpose(math.inverse(basis));
            if (!math.all(math.isfinite(normal.c0)) ||
                !math.all(math.isfinite(normal.c1)) ||
                !math.all(math.isfinite(normal.c2)))
            {
                return false;
            }

            float maximum = math.cmax(math.abs(normal.c0));
            maximum = math.max(maximum, math.cmax(math.abs(normal.c1)));
            maximum = math.max(maximum, math.cmax(math.abs(normal.c2)));
            if (!float.IsFinite(maximum) || maximum <= 0.0f)
            {
                return false;
            }

            normal /= maximum;
            normalRow0 = new Vector4(normal.c0.x, normal.c1.x, normal.c2.x, 0.0f);
            normalRow1 = new Vector4(normal.c0.y, normal.c1.y, normal.c2.y, 0.0f);
            normalRow2 = new Vector4(normal.c0.z, normal.c1.z, normal.c2.z, 0.0f);
            return IsFinite(normalRow0) && IsFinite(normalRow1) && IsFinite(normalRow2);
        }

        private static bool TryCreateNormalRows(
            in Omni.Logical.Matrix3x3 basis,
            out Vector4 normalRow0,
            out Vector4 normalRow1,
            out Vector4 normalRow2)
        {
            Omni.Logical.Matrix3x3 normalBasis = Omni.Logical.Matrix3x3.Identity;
            if (basis.TryInverse(out Omni.Logical.Matrix3x3 inverse))
            {
                normalBasis = Transpose(inverse);
            }

            return TryEncodeMatrix(
                normalBasis,
                out _,
                out normalRow0,
                out normalRow1,
                out normalRow2);
        }

        private static bool TryEncodeVector(
            in Omni.Logical.Vector3 value,
            out int exponent,
            out global::UnityEngine.Vector3 mantissa)
        {
            exponent = Mathf.Max(
                ExponentFor(value.X),
                Mathf.Max(ExponentFor(value.Y), ExponentFor(value.Z)));
            if (exponent == ZeroExponent)
            {
                exponent = 0;
            }

            mantissa = default;
            if (!TryScaleToFloat(value.X, exponent, out float x) ||
                !TryScaleToFloat(value.Y, exponent, out float y) ||
                !TryScaleToFloat(value.Z, exponent, out float z))
            {
                return false;
            }

            mantissa = new global::UnityEngine.Vector3(x, y, z);
            return IsFinite(mantissa);
        }

        private static bool TryEncodeMatrix(
            in Omni.Logical.Matrix3x3 value,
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
            if (exponent == ZeroExponent)
            {
                exponent = 0;
            }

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
            in Omni.Logical.Scalar value,
            int exponent,
            out float scaled)
        {
            scaled = default;
            return Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    value, -exponent, out Omni.Logical.Scalar normalized) &&
                normalized.TryToFloat(out scaled);
        }

        /// <summary>
        /// 0の成分の指数です。共通指数（成分の指数の最大値）に加えません。以前は0を返していたため、
        /// (0, 0, 2^-95)のように0の成分を含むと共通指数が0になり、仮数が正規化されませんでした。
        /// Q95.96の極小の値（1e-29 m）では、長さを求める2乗がfloatの範囲を下回って0になり、写像が潰れていました。
        /// </summary>
        private const int ZeroExponent = int.MinValue;

        private static int ExponentFor(in Omni.Logical.Scalar value)
        {
            if (value.IsZero)
            {
                return ZeroExponent;
            }

            Omni.Logical.IntRaw magnitude = value.Raw;
            if (value.IsNegative &&
                Omni.Logical.IntRaw.TryNegate(value.Raw, out Omni.Logical.IntRaw positive))
            {
                magnitude = positive;
            }

            return Omni.Logical.BitUtility.HighestSetBitPosition(magnitude) -
                Omni.Logical.Scalar.FractionalBits;
        }

        private static Omni.Logical.Matrix3x3 Transpose(
            in Omni.Logical.Matrix3x3 value)
        {
            return new Omni.Logical.Matrix3x3(
                value.M00, value.M10, value.M20,
                value.M01, value.M11, value.M21,
                value.M02, value.M12, value.M22);
        }

        private static bool IsFinite(global::UnityEngine.Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool IsFinite(Vector4 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) &&
            float.IsFinite(value.z) && float.IsFinite(value.w);
    }
}
