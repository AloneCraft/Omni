using System;
namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Core", sourceAssembly: null, sourceClassName: "LogicalAffineMath")]
    /// <summary>
    /// LogicalTransformのTRSと、Shearを保持できる3x3アフィン基底の相互変換を提供します。
    /// </summary>
    internal static class AffineMath
    {
        /// <summary>回転と符号付きXYZ Scaleから論理基底を構築します。</summary>
        internal static bool TryCreateBasis(
            in Omni.Logical.Quaternion rotation,
            in Omni.Logical.Vector3 scale,
            out Omni.Logical.Matrix3x3 basis)
        {
            basis = Omni.Logical.Matrix3x3.Identity;

            var xAxis = new Omni.Logical.Vector3(scale.X, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
            var yAxis = new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, scale.Y, Omni.Logical.Scalar.Zero);
            var zAxis = new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, scale.Z);

            if (!Omni.Logical.Quaternion.TryRotate(rotation, xAxis, out Omni.Logical.Vector3 x) ||
                !Omni.Logical.Quaternion.TryRotate(rotation, yAxis, out Omni.Logical.Vector3 y) ||
                !Omni.Logical.Quaternion.TryRotate(rotation, zAxis, out Omni.Logical.Vector3 z))
            {
                return false;
            }

            basis = new Omni.Logical.Matrix3x3(
                x.X, y.X, z.X,
                x.Y, y.Y, z.Y,
                x.Z, y.Z, z.Z);
            return true;
        }

        /// <summary>
        /// 合成済み基底をRotationと符号付きScaleへ厳密分解します。<see cref="TryDecomposeBasis"/>と
        /// 同じGram-Schmidt手順を、浮動小数点やfloat3x3を一切経由せずLogicalVector3/LogicalScalarの
        /// 厳密な演算だけで行います（sqrt(x)=x*rsqrt(x)、<see cref="Omni.Logical.Scalar.TrySqrt"/>参照）。
        /// Shearはこの境界で直交化により近似されますが、直交化自体の各ステップ（内積・外積・
        /// 正規化）は丸め誤差を蓄積させない厳密演算です。特異基底（3軸のいずれかがゼロベクトル）
        /// では一意な回転を復元できないため、<see cref="TryDecomposeBasis"/>と同じ方針で
        /// Scaleだけ求めて回転はfallbackRotationのまま返します。
        /// </summary>
        internal static bool TryDecomposeBasis(
            in Omni.Logical.Matrix3x3 basis,
            in Omni.Logical.Quaternion fallbackRotation,
            out Omni.Logical.Quaternion rotation,
            out Omni.Logical.Vector3 scale)
        {
            rotation = fallbackRotation;
            scale = Omni.Logical.Vector3.Zero;

            var c0 = new Omni.Logical.Vector3(basis.M00, basis.M10, basis.M20);
            var c1 = new Omni.Logical.Vector3(basis.M01, basis.M11, basis.M21);
            var c2 = new Omni.Logical.Vector3(basis.M02, basis.M12, basis.M22);

            if (!Omni.Logical.Vector3.TryDot(c0, c0, out Omni.Logical.Scalar c0SquaredLength) ||
                !Omni.Logical.Vector3.TryDot(c1, c1, out Omni.Logical.Scalar c1SquaredLength) ||
                !Omni.Logical.Vector3.TryDot(c2, c2, out Omni.Logical.Scalar c2SquaredLength))
            {
                return false;
            }

            if (c0SquaredLength.IsZero || c1SquaredLength.IsZero || c2SquaredLength.IsZero)
            {
                return TryDecomposeDegenerateScale(
                    c0, c1, c2, c0SquaredLength, c1SquaredLength, c2SquaredLength, out scale);
            }

            if (!TrySqrtOrZero(c0SquaredLength, out Omni.Logical.Scalar sx) || sx.IsZero ||
                !Omni.Logical.Scalar.TryReciprocal(sx, out Omni.Logical.Scalar invSx) ||
                !Omni.Logical.Vector3.TryScale(c0, invSx, out Omni.Logical.Vector3 x))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryDot(x, c1, out Omni.Logical.Scalar xDotC1) ||
                !Omni.Logical.Vector3.TryScale(x, xDotC1, out Omni.Logical.Vector3 projection) ||
                !Omni.Logical.Vector3.TrySubtract(c1, projection, out Omni.Logical.Vector3 yUnnormalized))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryDot(yUnnormalized, yUnnormalized, out Omni.Logical.Scalar ySquaredLength) ||
                ySquaredLength.IsZero)
            {
                // 直交化後のY残差がゼロ = c1がc0と平行（Shearが基底を退化させている）。
                // 一意なRotationを復元できないため、TryDecomposeBasisと同じくここで失敗する。
                return false;
            }

            if (!Omni.Logical.Scalar.TrySqrt(ySquaredLength, out Omni.Logical.Scalar sy) ||
                !Omni.Logical.Scalar.TryReciprocal(sy, out Omni.Logical.Scalar invSy) ||
                !Omni.Logical.Vector3.TryScale(yUnnormalized, invSy, out Omni.Logical.Vector3 y))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryCross(x, y, out Omni.Logical.Vector3 zUnnormalized) ||
                !Omni.Logical.Vector3.TryDot(zUnnormalized, zUnnormalized, out Omni.Logical.Scalar zSquaredLength) ||
                zSquaredLength.IsZero)
            {
                return false;
            }

            if (!Omni.Logical.Scalar.TrySqrt(zSquaredLength, out Omni.Logical.Scalar zNorm) ||
                !Omni.Logical.Scalar.TryReciprocal(zNorm, out Omni.Logical.Scalar invZNorm) ||
                !Omni.Logical.Vector3.TryScale(zUnnormalized, invZNorm, out Omni.Logical.Vector3 z))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryDot(c2, z, out Omni.Logical.Scalar sz))
            {
                return false;
            }

            var rotationBasis = new Omni.Logical.Matrix3x3(
                x.X, y.X, z.X,
                x.Y, y.Y, z.Y,
                x.Z, y.Z, z.Z);

            if (!TryCreateQuaternionFromOrthonormalBasis(rotationBasis, out rotation))
            {
                return false;
            }

            scale = new Omni.Logical.Vector3(sx, sy, sz);
            return true;
        }

        /// <summary>
        /// <see cref="TryDecomposeBasis"/>の特異基底分岐です。回転は復元できないため
        /// fallbackRotationのまま呼び出し元へ返し、ここではScaleだけを求めます。
        /// </summary>
        private static bool TryDecomposeDegenerateScale(
            in Omni.Logical.Vector3 c0, in Omni.Logical.Vector3 c1, in Omni.Logical.Vector3 c2,
            in Omni.Logical.Scalar c0SquaredLength, in Omni.Logical.Scalar c1SquaredLength, in Omni.Logical.Scalar c2SquaredLength,
            out Omni.Logical.Vector3 scale)
        {
            scale = Omni.Logical.Vector3.Zero;

            if (!TrySqrtOrZero(c0SquaredLength, out Omni.Logical.Scalar sx) ||
                !TrySqrtOrZero(c1SquaredLength, out Omni.Logical.Scalar sy) ||
                !TrySqrtOrZero(c2SquaredLength, out Omni.Logical.Scalar szMagnitude))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryCross(c1, c2, out Omni.Logical.Vector3 crossC1C2) ||
                !Omni.Logical.Vector3.TryDot(c0, crossC1C2, out Omni.Logical.Scalar determinant))
            {
                return false;
            }

            Omni.Logical.Scalar signedSz = szMagnitude;
            if (determinant.IsNegative && !Omni.Logical.Scalar.TryNegate(szMagnitude, out signedSz))
            {
                return false;
            }

            scale = new Omni.Logical.Vector3(sx, sy, signedSz);
            return true;
        }

        /// <summary>
        /// 共通Mathでゼロを含む非負の平方根を最近接へ丸めます。
        /// </summary>
        private static bool TrySqrtOrZero(in Omni.Logical.Scalar valueSquared, out Omni.Logical.Scalar result)
        {
            return Omni.Logical.Math.TrySqrt(valueSquared, out result);
        }

        /// <summary>
        /// 厳密に正規直交な基底（<see cref="TryDecomposeBasis"/>のGram-Schmidt結果）から
        /// Shepperdの方法でLogicalQuaternionを厳密に構築します。4通りの分岐（trace優先、
        /// 各対角成分優先）から最大の分母を持つものを選ぶのは、従来の浮動小数点のときと同じ理由
        /// （小さい分母での除算による誤差拡大を避けるため）で、厳密演算でも成り立ちます。
        /// </summary>
        private static bool TryCreateQuaternionFromOrthonormalBasis(
            in Omni.Logical.Matrix3x3 basis, out Omni.Logical.Quaternion result)
        {
            result = Omni.Logical.Quaternion.Identity;

            Omni.Logical.Scalar m00 = basis.M00, m01 = basis.M01, m02 = basis.M02;
            Omni.Logical.Scalar m10 = basis.M10, m11 = basis.M11, m12 = basis.M12;
            Omni.Logical.Scalar m20 = basis.M20, m21 = basis.M21, m22 = basis.M22;

            if (!Omni.Logical.Scalar.TryAdd(m00, m11, out Omni.Logical.Scalar m00PlusM11) ||
                !Omni.Logical.Scalar.TryAdd(m00PlusM11, m22, out Omni.Logical.Scalar trace))
            {
                return false;
            }

            Omni.Logical.Scalar qx, qy, qz, qw;

            if (trace > Omni.Logical.Scalar.Zero)
            {
                if (!TryDiagonalDominantDenominator(trace, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, out Omni.Logical.Scalar s) ||
                    !Omni.Logical.Scalar.TryReciprocal(s, out Omni.Logical.Scalar invS) ||
                    !TryQuarterOf(s, out qw) ||
                    !TryDifferenceScaled(m21, m12, invS, out qx) ||
                    !TryDifferenceScaled(m02, m20, invS, out qy) ||
                    !TryDifferenceScaled(m10, m01, invS, out qz))
                {
                    return false;
                }
            }
            else if (m00 > m11 && m00 > m22)
            {
                if (!TryDiagonalDominantDenominator(m00, m11, m22, out Omni.Logical.Scalar s) ||
                    !Omni.Logical.Scalar.TryReciprocal(s, out Omni.Logical.Scalar invS) ||
                    !TryDifferenceScaled(m21, m12, invS, out qw) ||
                    !TryQuarterOf(s, out qx) ||
                    !TrySumScaled(m01, m10, invS, out qy) ||
                    !TrySumScaled(m02, m20, invS, out qz))
                {
                    return false;
                }
            }
            else if (m11 > m22)
            {
                if (!TryDiagonalDominantDenominator(m11, m00, m22, out Omni.Logical.Scalar s) ||
                    !Omni.Logical.Scalar.TryReciprocal(s, out Omni.Logical.Scalar invS) ||
                    !TryDifferenceScaled(m02, m20, invS, out qw) ||
                    !TrySumScaled(m01, m10, invS, out qx) ||
                    !TryQuarterOf(s, out qy) ||
                    !TrySumScaled(m12, m21, invS, out qz))
                {
                    return false;
                }
            }
            else
            {
                if (!TryDiagonalDominantDenominator(m22, m00, m11, out Omni.Logical.Scalar s) ||
                    !Omni.Logical.Scalar.TryReciprocal(s, out Omni.Logical.Scalar invS) ||
                    !TryDifferenceScaled(m10, m01, invS, out qw) ||
                    !TrySumScaled(m02, m20, invS, out qx) ||
                    !TrySumScaled(m12, m21, invS, out qy) ||
                    !TryQuarterOf(s, out qz))
                {
                    return false;
                }
            }

            if (!TryRotationScalarFromScalar(qx, out Omni.Logical.RotationScalar rx) ||
                !TryRotationScalarFromScalar(qy, out Omni.Logical.RotationScalar ry) ||
                !TryRotationScalarFromScalar(qz, out Omni.Logical.RotationScalar rz) ||
                !TryRotationScalarFromScalar(qw, out Omni.Logical.RotationScalar rw))
            {
                return false;
            }

            return Omni.Logical.Quaternion.TryNormalize(new Omni.Logical.Quaternion(rx, ry, rz, rw), out result);
        }

        /// <summary>
        /// trace分岐ではa=trace,b=c=Zeroを渡してS=2*sqrt(a+1)を、対角優先分岐では
        /// a=優先対角成分,b,c=残り2つの対角成分を渡してS=2*sqrt(1+a-b-c)を返します。
        /// </summary>
        private static bool TryDiagonalDominantDenominator(
            in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, in Omni.Logical.Scalar c, out Omni.Logical.Scalar s)
        {
            s = Omni.Logical.Scalar.Zero;
            if (!Omni.Logical.Scalar.TrySubtract(a, b, out Omni.Logical.Scalar aMinusB) ||
                !Omni.Logical.Scalar.TrySubtract(aMinusB, c, out Omni.Logical.Scalar aMinusBMinusC) ||
                !Omni.Logical.Scalar.TryAdd(aMinusBMinusC, Omni.Logical.Scalar.One, out Omni.Logical.Scalar inner) ||
                !Omni.Logical.Scalar.TrySqrt(inner, out Omni.Logical.Scalar sqrtInner) ||
                !Omni.Logical.Scalar.TryAdd(sqrtInner, sqrtInner, out s))
            {
                return false;
            }

            return true;
        }

        /// <summary>value/4をビットシフトで厳密に求めます。</summary>
        private static bool TryQuarterOf(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result) =>
            Omni.Logical.Scalar.TryScaleByPowerOfTwo(value, -2, out result);

        /// <summary>(a-b)*invSを求めます。</summary>
        private static bool TryDifferenceScaled(
            in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, in Omni.Logical.Scalar invS, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Scalar.TrySubtract(a, b, out Omni.Logical.Scalar difference) &&
                Omni.Logical.Scalar.TryMultiply(difference, invS, out result);
        }

        /// <summary>(a+b)*invSを求めます。</summary>
        private static bool TrySumScaled(
            in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, in Omni.Logical.Scalar invS, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            return Omni.Logical.Scalar.TryAdd(a, b, out Omni.Logical.Scalar sum) &&
                Omni.Logical.Scalar.TryMultiply(sum, invS, out result);
        }

        /// <summary>
        /// LogicalScalar（位置・スケール用、小数部<see cref="Omni.Logical.Scalar.FractionalBits"/>ビット）を
        /// LogicalRotationScalar（小数部<see cref="Omni.Logical.RotationScalar.FractionalBits"/>ビット）へ、
        /// 同じRawビットパターンの再解釈ではなく同じ数値を保つビットシフトで変換します。
        /// 両者は同じLogicalIntRaw表現を共有し小数点位置だけが異なるため、
        /// <see cref="Omni.Logical.Scalar.TryScaleByPowerOfTwo"/>で数値を保ったままRawを再スケールし、
        /// 得られたRawをそのままLogicalRotationScalarとして再解釈します。
        /// </summary>
        private static bool TryRotationScalarFromScalar(in Omni.Logical.Scalar value, out Omni.Logical.RotationScalar result)
        {
            const int shift = Omni.Logical.RotationScalar.FractionalBits - Omni.Logical.Scalar.FractionalBits;
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(value, shift, out Omni.Logical.Scalar scaled))
            {
                result = Omni.Logical.RotationScalar.Zero;
                return false;
            }

            result = new Omni.Logical.RotationScalar(scaled.Raw);
            return true;
        }

    }
}
