using System;
using Unity.Mathematics;

namespace Omni.Core
{
    /// <summary>
    /// LogicalTransformのTRSと、Shearを保持できる3x3アフィン基底の相互変換を提供します。
    /// </summary>
    internal static class LogicalAffineMath
    {
        private const double Epsilon = 1.0e-30;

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
        /// 合成済み基底をUnity互換のRotationと符号付きScaleへ近似分解します。
        /// Shearはこの境界でGram-Schmidt直交化により近似されます。
        /// </summary>
        internal static bool TryDecomposeBasis(
            in LogicalMatrix3x3 basis,
            in LogicalQuaternion fallbackRotation,
            out LogicalQuaternion rotation,
            out LogicalVector3 scale)
        {
            rotation = fallbackRotation;
            scale = LogicalVector3.Zero;

            double3 c0 = Column0(basis);
            double3 c1 = Column1(basis);
            double3 c2 = Column2(basis);
            if (!math.all(math.isfinite(c0)) || !math.all(math.isfinite(c1)) ||
                !math.all(math.isfinite(c2)))
            {
                return false;
            }

            double sx = math.length(c0);
            double syLength = math.length(c1);
            double szLength = math.length(c2);
            double determinant = math.dot(c0, math.cross(c1, c2));

            // 特異基底では一意な回転を復元できません。Scaleは保持し、回転は呼び出し側が
            // 与えた論理回転を使います。ゼロScaleを有効値として扱うための意図的な分岐です。
            if (sx <= Epsilon || syLength <= Epsilon || szLength <= Epsilon)
            {
                double signedZ = determinant < 0.0 ? -szLength : szLength;
                return TryCreateScale(sx, syLength, signedZ, out scale);
            }

            double3 x = c0 / sx;
            double3 yUnnormalized = c1 - (x * math.dot(x, c1));
            double sy = math.length(yUnnormalized);
            if (sy <= Epsilon)
            {
                return false;
            }

            double3 y = yUnnormalized / sy;
            double3 z = math.normalize(math.cross(x, y));
            double sz = math.dot(c2, z);

            var rotationMatrix = new float3x3((float3)x, (float3)y, (float3)z);
            quaternion unityRotation = math.normalize(new quaternion(rotationMatrix));
            if (!TryCreateQuaternion(unityRotation, out rotation) ||
                !TryCreateScale(sx, sy, sz, out scale))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 合成済み基底をRotationと符号付きScaleへ厳密分解します。<see cref="TryDecomposeBasis"/>と
        /// 同じGram-Schmidt手順を、doubleやfloat3x3を一切経由せずLogicalVector3/LogicalScalarの
        /// 厳密な演算だけで行います（sqrt(x)=x*rsqrt(x)、<see cref="LogicalScalar.TrySqrt"/>参照）。
        /// Shearはこの境界で直交化により近似されますが、直交化自体の各ステップ（内積・外積・
        /// 正規化）は丸め誤差を蓄積させない厳密演算です。特異基底（3軸のいずれかがゼロベクトル）
        /// では一意な回転を復元できないため、<see cref="TryDecomposeBasis"/>と同じ方針で
        /// Scaleだけ求めて回転はfallbackRotationのまま返します。
        /// </summary>
        internal static bool TryDecomposeBasisExact(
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
                return TryDecomposeDegenerateScaleExact(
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

            if (!TryCreateQuaternionFromOrthonormalBasisExact(rotationBasis, out rotation))
            {
                return false;
            }

            scale = new LogicalVector3(sx, sy, sz);
            return true;
        }

        /// <summary>
        /// <see cref="TryDecomposeBasisExact"/>の特異基底分岐です。回転は復元できないため
        /// fallbackRotationのまま呼び出し元へ返し、ここではScaleだけを求めます。
        /// </summary>
        private static bool TryDecomposeDegenerateScaleExact(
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
        /// 厳密に正規直交な基底（<see cref="TryDecomposeBasisExact"/>のGram-Schmidt結果）から
        /// Shepperdの方法でLogicalQuaternionを厳密に構築します。4通りの分岐（trace優先、
        /// 各対角成分優先）から最大の分母を持つものを選ぶのは、doubleのときと同じ理由
        /// （小さい分母での除算による誤差拡大を避けるため）で、厳密演算でも成り立ちます。
        /// </summary>
        private static bool TryCreateQuaternionFromOrthonormalBasisExact(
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

        /// <summary>LogicalQuaternionをUnity.Mathematicsのquaternionへ変換します。</summary>
        internal static quaternion ToQuaternion(in LogicalQuaternion value)
        {
            return new quaternion(
                (float)value.X.ToDouble(),
                (float)value.Y.ToDouble(),
                (float)value.Z.ToDouble(),
                (float)value.W.ToDouble());
        }

        /// <summary>正規化可能なquaternionをLogicalQuaternionへ変換します。</summary>
        internal static bool TryCreateQuaternion(quaternion value, out LogicalQuaternion result)
        {
            result = LogicalQuaternion.Identity;
            if (!math.all(math.isfinite(value.value)))
            {
                return false;
            }

            value = math.normalize(value);
            if (!LogicalRotationScalar.TryFromDouble(value.value.x, out LogicalRotationScalar x) ||
                !LogicalRotationScalar.TryFromDouble(value.value.y, out LogicalRotationScalar y) ||
                !LogicalRotationScalar.TryFromDouble(value.value.z, out LogicalRotationScalar z) ||
                !LogicalRotationScalar.TryFromDouble(value.value.w, out LogicalRotationScalar w))
            {
                return false;
            }

            return LogicalQuaternion.TryNormalize(new LogicalQuaternion(x, y, z, w), out result);
        }

        private static bool TryCreateScale(double x, double y, double z, out LogicalVector3 scale)
        {
            scale = LogicalVector3.Zero;
            if (!LogicalScalar.TryFromDouble(x, out LogicalScalar sx) ||
                !LogicalScalar.TryFromDouble(y, out LogicalScalar sy) ||
                !LogicalScalar.TryFromDouble(z, out LogicalScalar sz))
            {
                return false;
            }

            scale = new LogicalVector3(sx, sy, sz);
            return true;
        }

        private static double3 Column0(in LogicalMatrix3x3 value) =>
            new(value.M00.ToDouble(), value.M10.ToDouble(), value.M20.ToDouble());

        private static double3 Column1(in LogicalMatrix3x3 value) =>
            new(value.M01.ToDouble(), value.M11.ToDouble(), value.M21.ToDouble());

        private static double3 Column2(in LogicalMatrix3x3 value) =>
            new(value.M02.ToDouble(), value.M12.ToDouble(), value.M22.ToDouble());
    }
}
