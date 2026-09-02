using Omni;
using BigInteger = System.Numerics.BigInteger;

namespace Omni.Core
{
    /// <summary>
    /// Logicalカメラ位置またはLogical可動領域とLogical AABBから、放射距離の保守的な範囲を求めます。
    /// GPU側のRadial Warpが再写像するのはこのEuclidean距離であり、Unity行列のZ深度ではありません。
    /// ここで扱う空間値はすべてLogicalであり、失敗時の呼び出し側は可視側へ倒さなければなりません。
    /// </summary>
    public static class RadialDistanceBounds
    {
        /// <summary>
        /// Logicalカメラ位置からLogical AABBまでの放射距離範囲を返します。
        /// カメラがAABB内部にある場合、最小距離はゼロです。
        /// </summary>
        public static bool TryGetRange(
            in LogicalPosition3 cameraPosition,
            in LogicalAabb bounds,
            out LogicalScalar minimumDistance,
            out LogicalScalar maximumDistance)
        {
            minimumDistance = LogicalScalar.Zero;
            maximumDistance = LogicalScalar.Zero;
            if (!bounds.TryGetMinimum(out LogicalPosition3 minimum) ||
                !bounds.TryGetMaximum(out LogicalPosition3 maximum) ||
                !TryPointToAabbRange(
                    cameraPosition, minimum, maximum,
                    out minimumDistance, out maximumDistance))
            {
                minimumDistance = LogicalScalar.Zero;
                maximumDistance = LogicalScalar.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Logical AABBの最遠点までの距離を、平方根を使わないL1ノルムで保守的に上界評価します。
        /// Radial Boundsのように最大距離だけが必要な経路で、多倍長平方根を避けます。
        /// </summary>
        internal static bool TryGetMaximumDistanceUpperBound(
            in LogicalPosition3 cameraPosition,
            in LogicalAabb bounds,
            out LogicalScalar maximumDistanceUpperBound)
        {
            maximumDistanceUpperBound = LogicalScalar.Zero;
            if (!bounds.TryGetMinimum(out LogicalPosition3 minimum) ||
                !bounds.TryGetMaximum(out LogicalPosition3 maximum) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.X, minimum.Value.X, maximum.Value.X,
                    out LogicalScalar _, out LogicalScalar maximumX) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Y, minimum.Value.Y, maximum.Value.Y,
                    out LogicalScalar _, out LogicalScalar maximumY) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Z, minimum.Value.Z, maximum.Value.Z,
                    out LogicalScalar _, out LogicalScalar maximumZ) ||
                !LogicalScalar.TryAdd(maximumX, maximumY, out LogicalScalar maximumXY) ||
                !LogicalScalar.TryAdd(maximumXY, maximumZ, out maximumDistanceUpperBound))
            {
                maximumDistanceUpperBound = LogicalScalar.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Logicalカメラ位置からLogical AABBまでの最小・最大放射距離の二乗をrawのまま返します。
        /// 通常のShell cullingはこの値を比較し、平方根とBigIntegerを境界ケースだけへ遅延します。
        /// </summary>
        /// <returns>二乗和を表現できる場合はtrue。失敗時は呼び出し側が可視側へ倒します。</returns>
        internal static bool TryGetSquaredRange(
            in LogicalPosition3 cameraPosition,
            in LogicalAabb bounds,
            out LogicalWideInt minimumDistanceSquared,
            out LogicalWideInt maximumDistanceSquared)
        {
            minimumDistanceSquared = LogicalWideInt.Zero;
            maximumDistanceSquared = LogicalWideInt.Zero;
            if (!bounds.TryGetMinimum(out LogicalPosition3 minimum) ||
                !bounds.TryGetMaximum(out LogicalPosition3 maximum) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.X, minimum.Value.X, maximum.Value.X,
                    out LogicalScalar minimumX, out LogicalScalar maximumX) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Y, minimum.Value.Y, maximum.Value.Y,
                    out LogicalScalar minimumY, out LogicalScalar maximumY) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Z, minimum.Value.Z, maximum.Value.Z,
                    out LogicalScalar minimumZ, out LogicalScalar maximumZ) ||
                !TryGetSquaredLength(
                    new LogicalVector3(minimumX, minimumY, minimumZ), out minimumDistanceSquared) ||
                !TryGetSquaredLength(
                    new LogicalVector3(maximumX, maximumY, maximumZ), out maximumDistanceSquared))
            {
                minimumDistanceSquared = LogicalWideInt.Zero;
                maximumDistanceSquared = LogicalWideInt.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 非負のraw二乗値を符号なしとして比較します。符号付きoverflowが混入した場合は判定不能としてfalseを返します。
        /// </summary>
        internal static bool TryCompareNonNegativeSquared(
            in LogicalWideInt left, in LogicalWideInt right, out int comparison)
        {
            comparison = 0;
            if (left.IsNegative || right.IsNegative)
            {
                return false;
            }

            for (int index = LogicalPrecision.WideLimbCount - 1; index >= 0; index--)
            {
                ulong leftLimb = left.GetLimb(index);
                ulong rightLimb = right.GetLimb(index);
                if (leftLimb == rightLimb)
                {
                    continue;
                }

                comparison = leftLimb < rightLimb ? -1 : 1;
                return true;
            }

            return true;
        }

        /// <summary>
        /// Logicalカメラ可動領域からLogical AABBまでの放射距離範囲を返します。
        /// 可動領域内のどのカメラ位置からも成り立つ保守的な範囲で、ベイク時の距離帯分類に使います。
        /// </summary>
        public static bool TryGetRangeFromRegion(
            in LogicalAabb cameraRegion,
            in LogicalAabb bounds,
            out LogicalScalar minimumDistance,
            out LogicalScalar maximumDistance)
        {
            minimumDistance = LogicalScalar.Zero;
            maximumDistance = LogicalScalar.Zero;
            if (!cameraRegion.TryGetMinimum(out LogicalPosition3 regionMinimum) ||
                !cameraRegion.TryGetMaximum(out LogicalPosition3 regionMaximum) ||
                !bounds.TryGetMinimum(out LogicalPosition3 boundsMinimum) ||
                !bounds.TryGetMaximum(out LogicalPosition3 boundsMaximum) ||
                !TryAabbToAabbRange(
                    regionMinimum, regionMaximum, boundsMinimum, boundsMaximum,
                    out minimumDistance, out maximumDistance))
            {
                minimumDistance = LogicalScalar.Zero;
                maximumDistance = LogicalScalar.Zero;
                return false;
            }

            return true;
        }

        private static bool TryPointToAabbRange(
            in LogicalPosition3 point,
            in LogicalPosition3 minimum,
            in LogicalPosition3 maximum,
            out LogicalScalar minimumDistance,
            out LogicalScalar maximumDistance)
        {
            minimumDistance = LogicalScalar.Zero;
            maximumDistance = LogicalScalar.Zero;
            if (!TryPointToIntervalRange(
                    point.Value.X, minimum.Value.X, maximum.Value.X,
                    out LogicalScalar minimumX, out LogicalScalar maximumX) ||
                !TryPointToIntervalRange(
                    point.Value.Y, minimum.Value.Y, maximum.Value.Y,
                    out LogicalScalar minimumY, out LogicalScalar maximumY) ||
                !TryPointToIntervalRange(
                    point.Value.Z, minimum.Value.Z, maximum.Value.Z,
                    out LogicalScalar minimumZ, out LogicalScalar maximumZ) ||
                !LogicalVector3.TryLength(
                    new LogicalVector3(minimumX, minimumY, minimumZ), out minimumDistance) ||
                !TryGetConservativeMaximumLength(
                    new LogicalVector3(maximumX, maximumY, maximumZ), out maximumDistance))
            {
                minimumDistance = LogicalScalar.Zero;
                maximumDistance = LogicalScalar.Zero;
                return false;
            }

            return true;
        }

        private static bool TryAabbToAabbRange(
            in LogicalPosition3 leftMinimum,
            in LogicalPosition3 leftMaximum,
            in LogicalPosition3 rightMinimum,
            in LogicalPosition3 rightMaximum,
            out LogicalScalar minimumDistance,
            out LogicalScalar maximumDistance)
        {
            minimumDistance = LogicalScalar.Zero;
            maximumDistance = LogicalScalar.Zero;
            if (!TryIntervalToIntervalRange(
                    leftMinimum.Value.X, leftMaximum.Value.X,
                    rightMinimum.Value.X, rightMaximum.Value.X,
                    out LogicalScalar minimumX, out LogicalScalar maximumX) ||
                !TryIntervalToIntervalRange(
                    leftMinimum.Value.Y, leftMaximum.Value.Y,
                    rightMinimum.Value.Y, rightMaximum.Value.Y,
                    out LogicalScalar minimumY, out LogicalScalar maximumY) ||
                !TryIntervalToIntervalRange(
                    leftMinimum.Value.Z, leftMaximum.Value.Z,
                    rightMinimum.Value.Z, rightMaximum.Value.Z,
                    out LogicalScalar minimumZ, out LogicalScalar maximumZ) ||
                !LogicalVector3.TryLength(
                    new LogicalVector3(minimumX, minimumY, minimumZ), out minimumDistance) ||
                !TryGetConservativeMaximumLength(
                    new LogicalVector3(maximumX, maximumY, maximumZ), out maximumDistance))
            {
                minimumDistance = LogicalScalar.Zero;
                maximumDistance = LogicalScalar.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 最大距離をraw整数の二乗和から切り上げ平方根として求めます。
        /// 近似平方根で内側へ丸めると可視物を落とすため、表現不能時はfalseを返して
        /// 呼び出し側をfail-openへ倒します。
        /// </summary>
        private static bool TryGetConservativeMaximumLength(
            in LogicalVector3 vector,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;

            LogicalWideInt xSquared = LogicalWideInt.FromSignedProduct(vector.X.Raw, vector.X.Raw);
            LogicalWideInt ySquared = LogicalWideInt.FromSignedProduct(vector.Y.Raw, vector.Y.Raw);
            LogicalWideInt zSquared = LogicalWideInt.FromSignedProduct(vector.Z.Raw, vector.Z.Raw);
            if (!LogicalWideInt.TryAdd(xSquared, ySquared, out LogicalWideInt sumXY) ||
                !LogicalWideInt.TryAdd(sumXY, zSquared, out LogicalWideInt squaredLength))
            {
                return false;
            }

            return TryGetCeilingSquareRoot(squaredLength, out result);
        }

        /// <summary>
        /// Logicalベクトルの長さ二乗をraw積の和として返します。固定小数点への丸めを挟まないため、
        /// Shell cullingの閾値比較にそのまま使えます。
        /// </summary>
        internal static bool TryGetSquaredLength(
            in LogicalVector3 vector, out LogicalWideInt squaredLength)
        {
            squaredLength = LogicalWideInt.Zero;
            LogicalWideInt xSquared = LogicalWideInt.FromSignedProduct(vector.X.Raw, vector.X.Raw);
            LogicalWideInt ySquared = LogicalWideInt.FromSignedProduct(vector.Y.Raw, vector.Y.Raw);
            LogicalWideInt zSquared = LogicalWideInt.FromSignedProduct(vector.Z.Raw, vector.Z.Raw);
            if (!LogicalWideInt.TryAdd(xSquared, ySquared, out LogicalWideInt sumXY) ||
                !LogicalWideInt.TryAdd(sumXY, zSquared, out squaredLength) ||
                squaredLength.IsNegative)
            {
                squaredLength = LogicalWideInt.Zero;
                return false;
            }

            return true;
        }

        /// <summary>Logicalスカラーの二乗をraw積として返します。</summary>
        internal static bool TryGetSquaredLength(
            in LogicalScalar value, out LogicalWideInt squaredLength)
        {
            squaredLength = LogicalWideInt.FromSignedProduct(value.Raw, value.Raw);
            if (squaredLength.IsNegative)
            {
                squaredLength = LogicalWideInt.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Logical raw値の二乗和を、raw表現のまま切り上げ平方根へ変換します。
        /// </summary>
        private static bool TryGetCeilingSquareRoot(
            in LogicalWideInt squaredLength,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            if (squaredLength.IsNegative)
            {
                return false;
            }

            BigInteger radicand = ToNonNegativeBigInteger(squaredLength);
            if (radicand.IsZero)
            {
                return true;
            }

            BigInteger root = IntegerSquareRootFloor(radicand);
            if ((root * root) < radicand)
            {
                root += BigInteger.One;
            }

            BigInteger positiveLimit = BigInteger.One << (LogicalPrecision.TotalBits - 1);
            if (root >= positiveLimit)
            {
                return false;
            }

            var limbs = new ulong[LogicalPrecision.LimbCount];
            BigInteger limbMask = (BigInteger.One << 64) - BigInteger.One;
            for (int index = 0; index < limbs.Length; index++)
            {
                limbs[index] = (ulong)(root & limbMask);
                root >>= 64;
            }

            if (!root.IsZero)
            {
                return false;
            }

            result = new LogicalScalar(LogicalIntRaw.FromLimbArray(limbs));
            return true;
        }

        /// <summary>負でないWide整数をBigIntegerへ正確に展開します。</summary>
        private static BigInteger ToNonNegativeBigInteger(in LogicalWideInt value)
        {
            BigInteger result = BigInteger.Zero;
            for (int index = LogicalPrecision.WideLimbCount - 1; index >= 0; index--)
            {
                result <<= 64;
                result |= value.GetLimb(index);
            }

            return result;
        }

        /// <summary>負でない整数の床平方根をNewton反復で求めます。</summary>
        private static BigInteger IntegerSquareRootFloor(BigInteger value)
        {
            BigInteger remaining = value;
            int bitLength = 0;
            while (remaining > BigInteger.Zero)
            {
                remaining >>= 1;
                bitLength++;
            }

            BigInteger estimate = BigInteger.One << ((bitLength + 1) / 2);
            while (true)
            {
                BigInteger next = (estimate + (value / estimate)) >> 1;
                if (next >= estimate)
                {
                    return estimate;
                }

                estimate = next;
            }
        }

        private static bool TryPointToIntervalRange(
            in LogicalScalar point,
            in LogicalScalar minimum,
            in LogicalScalar maximum,
            out LogicalScalar minimumDistance,
            out LogicalScalar maximumDistance)
        {
            minimumDistance = LogicalScalar.Zero;
            maximumDistance = LogicalScalar.Zero;
            if (point < minimum)
            {
                if (!LogicalScalar.TrySubtract(minimum, point, out minimumDistance))
                    return false;
            }
            else if (point > maximum &&
                     !LogicalScalar.TrySubtract(point, maximum, out minimumDistance))
            {
                return false;
            }

            if (!TryAbsoluteDifference(point, minimum, out LogicalScalar minimumEndpointDistance) ||
                !TryAbsoluteDifference(point, maximum, out LogicalScalar maximumEndpointDistance))
            {
                return false;
            }

            maximumDistance = maximumEndpointDistance > minimumEndpointDistance
                ? maximumEndpointDistance
                : minimumEndpointDistance;
            return true;
        }

        private static bool TryIntervalToIntervalRange(
            in LogicalScalar leftMinimum,
            in LogicalScalar leftMaximum,
            in LogicalScalar rightMinimum,
            in LogicalScalar rightMaximum,
            out LogicalScalar minimumDistance,
            out LogicalScalar maximumDistance)
        {
            minimumDistance = LogicalScalar.Zero;
            maximumDistance = LogicalScalar.Zero;
            if (leftMaximum < rightMinimum)
            {
                if (!LogicalScalar.TrySubtract(rightMinimum, leftMaximum, out minimumDistance))
                    return false;
            }
            else if (rightMaximum < leftMinimum &&
                     !LogicalScalar.TrySubtract(leftMinimum, rightMaximum, out minimumDistance))
            {
                return false;
            }

            if (!TryAbsoluteDifference(leftMinimum, rightMaximum, out LogicalScalar acrossA) ||
                !TryAbsoluteDifference(leftMaximum, rightMinimum, out LogicalScalar acrossB))
            {
                return false;
            }

            maximumDistance = acrossB > acrossA ? acrossB : acrossA;
            return true;
        }

        private static bool TryAbsoluteDifference(
            in LogicalScalar left,
            in LogicalScalar right,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            if (!LogicalScalar.TrySubtract(left, right, out LogicalScalar difference))
                return false;

            if (!difference.IsNegative)
            {
                result = difference;
                return true;
            }

            return LogicalScalar.TryNegate(difference, out result);
        }
    }
}
