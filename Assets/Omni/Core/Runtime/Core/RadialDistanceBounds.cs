using Omni;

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
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Aabb bounds,
            out Omni.Logical.Scalar minimumDistance,
            out Omni.Logical.Scalar maximumDistance)
        {
            minimumDistance = Omni.Logical.Scalar.Zero;
            maximumDistance = Omni.Logical.Scalar.Zero;
            if (!bounds.TryGetMinimum(out Omni.Logical.Position3 minimum) ||
                !bounds.TryGetMaximum(out Omni.Logical.Position3 maximum) ||
                !TryPointToAabbRange(
                    cameraPosition, minimum, maximum,
                    out minimumDistance, out maximumDistance))
            {
                minimumDistance = Omni.Logical.Scalar.Zero;
                maximumDistance = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Logical AABBの最遠点までの距離を、平方根を使わないL1ノルムで保守的に上界評価します。
        /// Radial Boundsのように最大距離だけが必要な経路で、多倍長平方根を避けます。
        /// </summary>
        internal static bool TryGetMaximumDistanceUpperBound(
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Aabb bounds,
            out Omni.Logical.Scalar maximumDistanceUpperBound)
        {
            maximumDistanceUpperBound = Omni.Logical.Scalar.Zero;
            if (!bounds.TryGetMinimum(out Omni.Logical.Position3 minimum) ||
                !bounds.TryGetMaximum(out Omni.Logical.Position3 maximum) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.X, minimum.Value.X, maximum.Value.X,
                    out Omni.Logical.Scalar _, out Omni.Logical.Scalar maximumX) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Y, minimum.Value.Y, maximum.Value.Y,
                    out Omni.Logical.Scalar _, out Omni.Logical.Scalar maximumY) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Z, minimum.Value.Z, maximum.Value.Z,
                    out Omni.Logical.Scalar _, out Omni.Logical.Scalar maximumZ) ||
                !Omni.Logical.Scalar.TryAdd(maximumX, maximumY, out Omni.Logical.Scalar maximumXY) ||
                !Omni.Logical.Scalar.TryAdd(maximumXY, maximumZ, out maximumDistanceUpperBound))
            {
                maximumDistanceUpperBound = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Logicalカメラ位置からLogical AABBまでの最小・最大放射距離の二乗をrawのまま返します。
        /// 通常のShell cullingはこの値を比較し、平方根を境界ケースだけへ遅延します。
        /// </summary>
        /// <returns>二乗和を表現できる場合はtrue。失敗時は呼び出し側が可視側へ倒します。</returns>
        internal static bool TryGetSquaredRange(
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Aabb bounds,
            out Omni.Logical.WideInt minimumDistanceSquared,
            out Omni.Logical.WideInt maximumDistanceSquared)
        {
            minimumDistanceSquared = Omni.Logical.WideInt.Zero;
            maximumDistanceSquared = Omni.Logical.WideInt.Zero;
            if (!bounds.TryGetMinimum(out Omni.Logical.Position3 minimum) ||
                !bounds.TryGetMaximum(out Omni.Logical.Position3 maximum) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.X, minimum.Value.X, maximum.Value.X,
                    out Omni.Logical.Scalar minimumX, out Omni.Logical.Scalar maximumX) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Y, minimum.Value.Y, maximum.Value.Y,
                    out Omni.Logical.Scalar minimumY, out Omni.Logical.Scalar maximumY) ||
                !TryPointToIntervalRange(
                    cameraPosition.Value.Z, minimum.Value.Z, maximum.Value.Z,
                    out Omni.Logical.Scalar minimumZ, out Omni.Logical.Scalar maximumZ) ||
                !TryGetSquaredLength(
                    new Omni.Logical.Vector3(minimumX, minimumY, minimumZ), out minimumDistanceSquared) ||
                !TryGetSquaredLength(
                    new Omni.Logical.Vector3(maximumX, maximumY, maximumZ), out maximumDistanceSquared))
            {
                minimumDistanceSquared = Omni.Logical.WideInt.Zero;
                maximumDistanceSquared = Omni.Logical.WideInt.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 非負のraw二乗値を符号なしとして比較します。符号付きoverflowが混入した場合は判定不能としてfalseを返します。
        /// </summary>
        internal static bool TryCompareNonNegativeSquared(
            in Omni.Logical.WideInt left, in Omni.Logical.WideInt right, out int comparison)
        {
            comparison = 0;
            if (left.IsNegative || right.IsNegative)
            {
                return false;
            }

            for (int index = Omni.Logical.Precision.WideLimbCount - 1; index >= 0; index--)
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
            in Omni.Logical.Aabb cameraRegion,
            in Omni.Logical.Aabb bounds,
            out Omni.Logical.Scalar minimumDistance,
            out Omni.Logical.Scalar maximumDistance)
        {
            minimumDistance = Omni.Logical.Scalar.Zero;
            maximumDistance = Omni.Logical.Scalar.Zero;
            if (!cameraRegion.TryGetMinimum(out Omni.Logical.Position3 regionMinimum) ||
                !cameraRegion.TryGetMaximum(out Omni.Logical.Position3 regionMaximum) ||
                !bounds.TryGetMinimum(out Omni.Logical.Position3 boundsMinimum) ||
                !bounds.TryGetMaximum(out Omni.Logical.Position3 boundsMaximum) ||
                !TryAabbToAabbRange(
                    regionMinimum, regionMaximum, boundsMinimum, boundsMaximum,
                    out minimumDistance, out maximumDistance))
            {
                minimumDistance = Omni.Logical.Scalar.Zero;
                maximumDistance = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        private static bool TryPointToAabbRange(
            in Omni.Logical.Position3 point,
            in Omni.Logical.Position3 minimum,
            in Omni.Logical.Position3 maximum,
            out Omni.Logical.Scalar minimumDistance,
            out Omni.Logical.Scalar maximumDistance)
        {
            minimumDistance = Omni.Logical.Scalar.Zero;
            maximumDistance = Omni.Logical.Scalar.Zero;
            if (!TryPointToIntervalRange(
                    point.Value.X, minimum.Value.X, maximum.Value.X,
                    out Omni.Logical.Scalar minimumX, out Omni.Logical.Scalar maximumX) ||
                !TryPointToIntervalRange(
                    point.Value.Y, minimum.Value.Y, maximum.Value.Y,
                    out Omni.Logical.Scalar minimumY, out Omni.Logical.Scalar maximumY) ||
                !TryPointToIntervalRange(
                    point.Value.Z, minimum.Value.Z, maximum.Value.Z,
                    out Omni.Logical.Scalar minimumZ, out Omni.Logical.Scalar maximumZ) ||
                !Omni.Logical.Vector3.TryLength(
                    new Omni.Logical.Vector3(minimumX, minimumY, minimumZ), out minimumDistance) ||
                !TryGetConservativeMaximumLength(
                    new Omni.Logical.Vector3(maximumX, maximumY, maximumZ), out maximumDistance))
            {
                minimumDistance = Omni.Logical.Scalar.Zero;
                maximumDistance = Omni.Logical.Scalar.Zero;
                return false;
            }

            return true;
        }

        private static bool TryAabbToAabbRange(
            in Omni.Logical.Position3 leftMinimum,
            in Omni.Logical.Position3 leftMaximum,
            in Omni.Logical.Position3 rightMinimum,
            in Omni.Logical.Position3 rightMaximum,
            out Omni.Logical.Scalar minimumDistance,
            out Omni.Logical.Scalar maximumDistance)
        {
            minimumDistance = Omni.Logical.Scalar.Zero;
            maximumDistance = Omni.Logical.Scalar.Zero;
            if (!TryIntervalToIntervalRange(
                    leftMinimum.Value.X, leftMaximum.Value.X,
                    rightMinimum.Value.X, rightMaximum.Value.X,
                    out Omni.Logical.Scalar minimumX, out Omni.Logical.Scalar maximumX) ||
                !TryIntervalToIntervalRange(
                    leftMinimum.Value.Y, leftMaximum.Value.Y,
                    rightMinimum.Value.Y, rightMaximum.Value.Y,
                    out Omni.Logical.Scalar minimumY, out Omni.Logical.Scalar maximumY) ||
                !TryIntervalToIntervalRange(
                    leftMinimum.Value.Z, leftMaximum.Value.Z,
                    rightMinimum.Value.Z, rightMaximum.Value.Z,
                    out Omni.Logical.Scalar minimumZ, out Omni.Logical.Scalar maximumZ) ||
                !Omni.Logical.Vector3.TryLength(
                    new Omni.Logical.Vector3(minimumX, minimumY, minimumZ), out minimumDistance) ||
                !TryGetConservativeMaximumLength(
                    new Omni.Logical.Vector3(maximumX, maximumY, maximumZ), out maximumDistance))
            {
                minimumDistance = Omni.Logical.Scalar.Zero;
                maximumDistance = Omni.Logical.Scalar.Zero;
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
            in Omni.Logical.Vector3 vector,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;

            Omni.Logical.WideInt xSquared = Omni.Logical.WideInt.FromSignedProduct(vector.X.Raw, vector.X.Raw);
            Omni.Logical.WideInt ySquared = Omni.Logical.WideInt.FromSignedProduct(vector.Y.Raw, vector.Y.Raw);
            Omni.Logical.WideInt zSquared = Omni.Logical.WideInt.FromSignedProduct(vector.Z.Raw, vector.Z.Raw);
            if (!Omni.Logical.WideInt.TryAdd(xSquared, ySquared, out Omni.Logical.WideInt sumXY) ||
                !Omni.Logical.WideInt.TryAdd(sumXY, zSquared, out Omni.Logical.WideInt squaredLength))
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
            in Omni.Logical.Vector3 vector, out Omni.Logical.WideInt squaredLength)
        {
            squaredLength = Omni.Logical.WideInt.Zero;
            Omni.Logical.WideInt xSquared = Omni.Logical.WideInt.FromSignedProduct(vector.X.Raw, vector.X.Raw);
            Omni.Logical.WideInt ySquared = Omni.Logical.WideInt.FromSignedProduct(vector.Y.Raw, vector.Y.Raw);
            Omni.Logical.WideInt zSquared = Omni.Logical.WideInt.FromSignedProduct(vector.Z.Raw, vector.Z.Raw);
            if (!Omni.Logical.WideInt.TryAdd(xSquared, ySquared, out Omni.Logical.WideInt sumXY) ||
                !Omni.Logical.WideInt.TryAdd(sumXY, zSquared, out squaredLength) ||
                squaredLength.IsNegative)
            {
                squaredLength = Omni.Logical.WideInt.Zero;
                return false;
            }

            return true;
        }

        /// <summary>Logicalスカラーの二乗をraw積として返します。</summary>
        internal static bool TryGetSquaredLength(
            in Omni.Logical.Scalar value, out Omni.Logical.WideInt squaredLength)
        {
            squaredLength = Omni.Logical.WideInt.FromSignedProduct(value.Raw, value.Raw);
            if (squaredLength.IsNegative)
            {
                squaredLength = Omni.Logical.WideInt.Zero;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Logical raw値の二乗和を、raw表現のまま切り上げ平方根へ変換します。
        /// </summary>
        private static bool TryGetCeilingSquareRoot(
            in Omni.Logical.WideInt squaredLength,
            out Omni.Logical.Scalar result)
        {
            return Omni.Logical.FixedUnsigned.TryCeilingSquareRoot(
                squaredLength,
                out result);
        }
        private static bool TryPointToIntervalRange(
            in Omni.Logical.Scalar point,
            in Omni.Logical.Scalar minimum,
            in Omni.Logical.Scalar maximum,
            out Omni.Logical.Scalar minimumDistance,
            out Omni.Logical.Scalar maximumDistance)
        {
            minimumDistance = Omni.Logical.Scalar.Zero;
            maximumDistance = Omni.Logical.Scalar.Zero;
            if (point < minimum)
            {
                if (!Omni.Logical.Scalar.TrySubtract(minimum, point, out minimumDistance))
                    return false;
            }
            else if (point > maximum &&
                     !Omni.Logical.Scalar.TrySubtract(point, maximum, out minimumDistance))
            {
                return false;
            }

            if (!TryAbsoluteDifference(point, minimum, out Omni.Logical.Scalar minimumEndpointDistance) ||
                !TryAbsoluteDifference(point, maximum, out Omni.Logical.Scalar maximumEndpointDistance))
            {
                return false;
            }

            maximumDistance = maximumEndpointDistance > minimumEndpointDistance
                ? maximumEndpointDistance
                : minimumEndpointDistance;
            return true;
        }

        private static bool TryIntervalToIntervalRange(
            in Omni.Logical.Scalar leftMinimum,
            in Omni.Logical.Scalar leftMaximum,
            in Omni.Logical.Scalar rightMinimum,
            in Omni.Logical.Scalar rightMaximum,
            out Omni.Logical.Scalar minimumDistance,
            out Omni.Logical.Scalar maximumDistance)
        {
            minimumDistance = Omni.Logical.Scalar.Zero;
            maximumDistance = Omni.Logical.Scalar.Zero;
            if (leftMaximum < rightMinimum)
            {
                if (!Omni.Logical.Scalar.TrySubtract(rightMinimum, leftMaximum, out minimumDistance))
                    return false;
            }
            else if (rightMaximum < leftMinimum &&
                     !Omni.Logical.Scalar.TrySubtract(leftMinimum, rightMaximum, out minimumDistance))
            {
                return false;
            }

            if (!TryAbsoluteDifference(leftMinimum, rightMaximum, out Omni.Logical.Scalar acrossA) ||
                !TryAbsoluteDifference(leftMaximum, rightMinimum, out Omni.Logical.Scalar acrossB))
            {
                return false;
            }

            maximumDistance = acrossB > acrossA ? acrossB : acrossA;
            return true;
        }

        private static bool TryAbsoluteDifference(
            in Omni.Logical.Scalar left,
            in Omni.Logical.Scalar right,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            if (!Omni.Logical.Scalar.TrySubtract(left, right, out Omni.Logical.Scalar difference))
                return false;

            if (!difference.IsNegative)
            {
                result = difference;
                return true;
            }

            return Omni.Logical.Scalar.TryNegate(difference, out result);
        }
    }
}
