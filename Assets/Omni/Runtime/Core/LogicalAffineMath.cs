using System;
namespace Omni.Core
{
    /// <summary>
    /// LogicalTransformのTRSと、Shearを保持できる3x3アフィン基底の相互変換を提供します。
    /// </summary>
    internal static class LogicalAffineMath
    {
        /// <summary>回転と符号付きXYZ Scaleから論理基底を構築します。</summary>
        internal static bool TryCreateBasis(
            in LogicalQuaternion rotation,
            in LogicalVector3 scale,
            out LogicalMatrix3x3 basis)
        {
            basis = LogicalMatrix3x3.Identity;

            var xAxis = new LogicalVector3(scale.X, LogicalScalar.Zero, LogicalScalar.Zero);
            var yAxis = new LogicalVector3(LogicalScalar.Zero, scale.Y, LogicalScalar.Zero);
            var zAxis = new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, scale.Z);

            if (!LogicalQuaternion.TryRotate(rotation, xAxis, out LogicalVector3 x) ||
                !LogicalQuaternion.TryRotate(rotation, yAxis, out LogicalVector3 y) ||
                !LogicalQuaternion.TryRotate(rotation, zAxis, out LogicalVector3 z))
            {
                return false;
            }

            basis = new LogicalMatrix3x3(
                x.X, y.X, z.X,
                x.Y, y.Y, z.Y,
                x.Z, y.Z, z.Z);
            return true;
        }

        /// <summary>
        /// 合成済み基底をRotationと符号付きScaleへ厳密分解します。<see cref="TryDecomposeBasis"/>と
        /// 同じGram-Schmidt手順を、浮動小数点やfloat3x3を一切経由せずLogicalVector3/LogicalScalarの
        /// 厳密な演算だけで行います（sqrt(x)=x*rsqrt(x)、<see cref="LogicalScalar.TrySqrt"/>参照）。
        /// Shearはこの境界で直交化により近似されますが、直交化自体の各ステップ（内積・外積・
        /// 正規化）は丸め誤差を蓄積させない厳密演算です。特異基底（3軸のいずれかがゼロベクトル）
        /// では一意な回転を復元できないため、<see cref="TryDecomposeBasis"/>と同じ方針で
        /// Scaleだけ求めて回転はfallbackRotationのまま返します。
        /// </summary>
        internal static bool TryDecomposeBasis(
            in LogicalMatrix3x3 basis,
            in LogicalQuaternion fallbackRotation,
            out LogicalQuaternion rotation,
            out LogicalVector3 scale)
        {
            rotation = fallbackRotation;
            scale = LogicalVector3.Zero;

            var c0 = new LogicalVector3(basis.M00, basis.M10, basis.M20);
            var c1 = new LogicalVector3(basis.M01, basis.M11, basis.M21);
            var c2 = new LogicalVector3(basis.M02, basis.M12, basis.M22);

            if (!LogicalVector3.TryDot(c0, c0, out LogicalScalar c0SquaredLength) ||
                !LogicalVector3.TryDot(c1, c1, out LogicalScalar c1SquaredLength) ||
                !LogicalVector3.TryDot(c2, c2, out LogicalScalar c2SquaredLength))
            {
                return false;
            }

            if (c0SquaredLength.IsZero || c1SquaredLength.IsZero || c2SquaredLength.IsZero)
            {
                return TryDecomposeDegenerateScale(
                    c0, c1, c2, c0SquaredLength, c1SquaredLength, c2SquaredLength, out scale);
            }

            if (!TrySqrtOrZero(c0SquaredLength, out LogicalScalar sx) || sx.IsZero ||
                !LogicalScalar.TryReciprocal(sx, out LogicalScalar invSx) ||
                !LogicalVector3.TryScale(c0, invSx, out LogicalVector3 x))
            {
                return false;
            }

            if (!LogicalVector3.TryDot(x, c1, out LogicalScalar xDotC1) ||
                !LogicalVector3.TryScale(x, xDotC1, out LogicalVector3 projection) ||
                !LogicalVector3.TrySubtract(c1, projection, out LogicalVector3 yUnnormalized))
            {
                return false;
            }

            if (!LogicalVector3.TryDot(yUnnormalized, yUnnormalized, out LogicalScalar ySquaredLength) ||
                ySquaredLength.IsZero)
            {
                // 直交化後のY残差がゼロ = c1がc0と平行（Shearが基底を退化させている）。
                // 一意なRotationを復元できないため、TryDecomposeBasisと同じくここで失敗する。
                return false;
            }

            if (!LogicalScalar.TrySqrt(ySquaredLength, out LogicalScalar sy) ||
                !LogicalScalar.TryReciprocal(sy, out LogicalScalar invSy) ||
                !LogicalVector3.TryScale(yUnnormalized, invSy, out LogicalVector3 y))
            {
                return false;
            }

            if (!LogicalVector3.TryCross(x, y, out LogicalVector3 zUnnormalized) ||
                !LogicalVector3.TryDot(zUnnormalized, zUnnormalized, out LogicalScalar zSquaredLength) ||
                zSquaredLength.IsZero)
            {
                return false;
            }

            if (!LogicalScalar.TrySqrt(zSquaredLength, out LogicalScalar zNorm) ||
                !LogicalScalar.TryReciprocal(zNorm, out LogicalScalar invZNorm) ||
                !LogicalVector3.TryScale(zUnnormalized, invZNorm, out LogicalVector3 z))
            {
                return false;
            }

            if (!LogicalVector3.TryDot(c2, z, out LogicalScalar sz))
            {
                return false;
            }

            var rotationBasis = new LogicalMatrix3x3(
                x.X, y.X, z.X,
                x.Y, y.Y, z.Y,
                x.Z, y.Z, z.Z);

            if (!TryCreateQuaternionFromOrthonormalBasis(rotationBasis, out rotation))
            {
                return false;
            }

            scale = new LogicalVector3(sx, sy, sz);
            return true;
        }

        /// <summary>
        /// <see cref="TryDecomposeBasis"/>の特異基底分岐です。回転は復元できないため
        /// fallbackRotationのまま呼び出し元へ返し、ここではScaleだけを求めます。
        /// </summary>
        private static bool TryDecomposeDegenerateScale(
            in LogicalVector3 c0, in LogicalVector3 c1, in LogicalVector3 c2,
            in LogicalScalar c0SquaredLength, in LogicalScalar c1SquaredLength, in LogicalScalar c2SquaredLength,
            out LogicalVector3 scale)
        {
            scale = LogicalVector3.Zero;

            if (!TrySqrtOrZero(c0SquaredLength, out LogicalScalar sx) ||
                !TrySqrtOrZero(c1SquaredLength, out LogicalScalar sy) ||
                !TrySqrtOrZero(c2SquaredLength, out LogicalScalar szMagnitude))
            {
                return false;
            }

            if (!LogicalVector3.TryCross(c1, c2, out LogicalVector3 crossC1C2) ||
                !LogicalVector3.TryDot(c0, crossC1C2, out LogicalScalar determinant))
            {
                return false;
            }

            LogicalScalar signedSz = szMagnitude;
            if (determinant.IsNegative && !LogicalScalar.TryNegate(szMagnitude, out signedSz))
            {
                return false;
            }

            scale = new LogicalVector3(sx, sy, signedSz);
            return true;
        }

        /// <summary>
        /// 二乗値がゼロなら厳密にゼロを、そうでなければ<see cref="LogicalScalar.TrySqrt"/>を返します。
        /// TrySqrt自体はゼロで失敗するため（呼び出し元に判断を委ねる設計）、
        /// 「ゼロベクトルの長さはゼロ」という自明な場合をここで先に処理します。
        /// </summary>
        private static bool TrySqrtOrZero(in LogicalScalar valueSquared, out LogicalScalar result)
        {
            if (valueSquared.IsZero)
            {
                result = LogicalScalar.Zero;
                return true;
            }

            return LogicalScalar.TrySqrt(valueSquared, out result);
        }

        /// <summary>
        /// 厳密に正規直交な基底（<see cref="TryDecomposeBasis"/>のGram-Schmidt結果）から
        /// Shepperdの方法でLogicalQuaternionを厳密に構築します。4通りの分岐（trace優先、
        /// 各対角成分優先）から最大の分母を持つものを選ぶのは、従来の浮動小数点のときと同じ理由
        /// （小さい分母での除算による誤差拡大を避けるため）で、厳密演算でも成り立ちます。
        /// </summary>
        private static bool TryCreateQuaternionFromOrthonormalBasis(
            in LogicalMatrix3x3 basis, out LogicalQuaternion result)
        {
            result = LogicalQuaternion.Identity;

            LogicalScalar m00 = basis.M00, m01 = basis.M01, m02 = basis.M02;
            LogicalScalar m10 = basis.M10, m11 = basis.M11, m12 = basis.M12;
            LogicalScalar m20 = basis.M20, m21 = basis.M21, m22 = basis.M22;

            if (!LogicalScalar.TryAdd(m00, m11, out LogicalScalar m00PlusM11) ||
                !LogicalScalar.TryAdd(m00PlusM11, m22, out LogicalScalar trace))
            {
                return false;
            }

            LogicalScalar qx, qy, qz, qw;

            if (trace > LogicalScalar.Zero)
            {
                if (!TryDiagonalDominantDenominator(trace, LogicalScalar.Zero, LogicalScalar.Zero, out LogicalScalar s) ||
                    !LogicalScalar.TryReciprocal(s, out LogicalScalar invS) ||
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
                if (!TryDiagonalDominantDenominator(m00, m11, m22, out LogicalScalar s) ||
                    !LogicalScalar.TryReciprocal(s, out LogicalScalar invS) ||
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
                if (!TryDiagonalDominantDenominator(m11, m00, m22, out LogicalScalar s) ||
                    !LogicalScalar.TryReciprocal(s, out LogicalScalar invS) ||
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
                if (!TryDiagonalDominantDenominator(m22, m00, m11, out LogicalScalar s) ||
                    !LogicalScalar.TryReciprocal(s, out LogicalScalar invS) ||
                    !TryDifferenceScaled(m10, m01, invS, out qw) ||
                    !TrySumScaled(m02, m20, invS, out qx) ||
                    !TrySumScaled(m12, m21, invS, out qy) ||
                    !TryQuarterOf(s, out qz))
                {
                    return false;
                }
            }

            if (!TryRotationScalarFromScalar(qx, out LogicalRotationScalar rx) ||
                !TryRotationScalarFromScalar(qy, out LogicalRotationScalar ry) ||
                !TryRotationScalarFromScalar(qz, out LogicalRotationScalar rz) ||
                !TryRotationScalarFromScalar(qw, out LogicalRotationScalar rw))
            {
                return false;
            }

            return LogicalQuaternion.TryNormalize(new LogicalQuaternion(rx, ry, rz, rw), out result);
        }

        /// <summary>
        /// trace分岐ではa=trace,b=c=Zeroを渡してS=2*sqrt(a+1)を、対角優先分岐では
        /// a=優先対角成分,b,c=残り2つの対角成分を渡してS=2*sqrt(1+a-b-c)を返します。
        /// </summary>
        private static bool TryDiagonalDominantDenominator(
            in LogicalScalar a, in LogicalScalar b, in LogicalScalar c, out LogicalScalar s)
        {
            s = LogicalScalar.Zero;
            if (!LogicalScalar.TrySubtract(a, b, out LogicalScalar aMinusB) ||
                !LogicalScalar.TrySubtract(aMinusB, c, out LogicalScalar aMinusBMinusC) ||
                !LogicalScalar.TryAdd(aMinusBMinusC, LogicalScalar.One, out LogicalScalar inner) ||
                !LogicalScalar.TrySqrt(inner, out LogicalScalar sqrtInner) ||
                !LogicalScalar.TryAdd(sqrtInner, sqrtInner, out s))
            {
                return false;
            }

            return true;
        }

        /// <summary>value/4をビットシフトで厳密に求めます。</summary>
        private static bool TryQuarterOf(in LogicalScalar value, out LogicalScalar result) =>
            LogicalScalar.TryScaleByPowerOfTwo(value, -2, out result);

        /// <summary>(a-b)*invSを求めます。</summary>
        private static bool TryDifferenceScaled(
            in LogicalScalar a, in LogicalScalar b, in LogicalScalar invS, out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            return LogicalScalar.TrySubtract(a, b, out LogicalScalar difference) &&
                LogicalScalar.TryMultiply(difference, invS, out result);
        }

        /// <summary>(a+b)*invSを求めます。</summary>
        private static bool TrySumScaled(
            in LogicalScalar a, in LogicalScalar b, in LogicalScalar invS, out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            return LogicalScalar.TryAdd(a, b, out LogicalScalar sum) &&
                LogicalScalar.TryMultiply(sum, invS, out result);
        }

        /// <summary>
        /// LogicalScalar（位置・スケール用、小数部<see cref="LogicalScalar.FractionalBits"/>ビット）を
        /// LogicalRotationScalar（小数部<see cref="LogicalRotationScalar.FractionalBits"/>ビット）へ、
        /// 同じRawビットパターンの再解釈ではなく同じ数値を保つビットシフトで変換します。
        /// 両者は同じLogicalIntRaw表現を共有し小数点位置だけが異なるため、
        /// <see cref="LogicalScalar.TryScaleByPowerOfTwo"/>で数値を保ったままRawを再スケールし、
        /// 得られたRawをそのままLogicalRotationScalarとして再解釈します。
        /// </summary>
        private static bool TryRotationScalarFromScalar(in LogicalScalar value, out LogicalRotationScalar result)
        {
            const int shift = LogicalRotationScalar.FractionalBits - LogicalScalar.FractionalBits;
            if (!LogicalScalar.TryScaleByPowerOfTwo(value, shift, out LogicalScalar scaled))
            {
                result = LogicalRotationScalar.Zero;
                return false;
            }

            result = new LogicalRotationScalar(scaled.Raw);
            return true;
        }

    }
}
