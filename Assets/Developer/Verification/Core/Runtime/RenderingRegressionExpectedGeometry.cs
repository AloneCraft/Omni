namespace Omni.Verification
{
    public enum RenderingRegressionIntersectionStatus
    {
        Hit,
        Miss,
        Invalid,
    }

    public readonly struct RenderingRegressionIntersection
    {
        public RenderingRegressionIntersection(
            RenderingRegressionIntersectionStatus status,
            Omni.Logical.Scalar distance,
            Omni.Logical.Position3 point,
            string reason)
        {
            Status = status;
            Distance = distance;
            Point = point;
            Reason = reason ?? string.Empty;
        }

        public RenderingRegressionIntersectionStatus Status { get; }
        public Omni.Logical.Scalar Distance { get; }
        public Omni.Logical.Position3 Point { get; }
        public string Reason { get; }
        public bool IsHit => Status == RenderingRegressionIntersectionStatus.Hit;
    }

    public static class RenderingRegressionExpectedGeometry
    {
        private enum SlabStatus
        {
            Continue,
            Miss,
            Invalid,
        }

        public static RenderingRegressionIntersection EvaluatePlane(
            in Omni.Logical.Position3 rayOrigin,
            in Omni.Logical.Vector3 rayDirection,
            in Omni.Logical.Position3 planePoint,
            in Omni.Logical.Vector3 planeNormal)
        {
            if (!IsNonZero(rayDirection) || !IsNonZero(planeNormal))
            {
                return Invalid("Ray direction and plane normal must be non-zero.");
            }
            if (!Omni.Logical.Position3.TryDifference(planePoint, rayOrigin, out var delta) ||
                !Omni.Logical.Vector3.TryDot(rayDirection, planeNormal, out var denominator) ||
                !Omni.Logical.Vector3.TryDot(delta, planeNormal, out var numerator))
            {
                return Invalid("Logical plane arithmetic overflowed.");
            }
            if (denominator.IsZero)
            {
                return Miss("Ray is parallel to the plane.");
            }
            if (!Omni.Logical.Scalar.TryDivide(numerator, denominator, out var distance))
            {
                return Invalid("Logical plane division failed.");
            }
            return BuildHit(rayOrigin, rayDirection, distance);
        }

        public static RenderingRegressionIntersection EvaluateTriangle(
            in Omni.Logical.Position3 rayOrigin,
            in Omni.Logical.Vector3 rayDirection,
            in Omni.Logical.Position3 a,
            in Omni.Logical.Position3 b,
            in Omni.Logical.Position3 c)
        {
            if (!IsNonZero(rayDirection) ||
                !Omni.Logical.Position3.TryDifference(b, a, out var edge1) ||
                !Omni.Logical.Position3.TryDifference(c, a, out var edge2) ||
                !Omni.Logical.Vector3.TryCross(edge1, edge2, out var normal) ||
                !IsNonZero(normal))
            {
                return Invalid("Ray direction or triangle is degenerate.");
            }
            if (!Omni.Logical.Vector3.TryCross(rayDirection, edge2, out var h) ||
                !Omni.Logical.Vector3.TryDot(edge1, h, out var determinant))
            {
                return Invalid("Logical triangle determinant overflowed.");
            }
            if (determinant.IsZero)
            {
                return Miss("Ray is parallel to the triangle.");
            }
            if (!Omni.Logical.Scalar.TryDivide(
                    Omni.Logical.Scalar.One, determinant, out var inverseDeterminant) ||
                !Omni.Logical.Position3.TryDifference(rayOrigin, a, out var fromA) ||
                !Omni.Logical.Vector3.TryDot(fromA, h, out var uNumerator) ||
                !Omni.Logical.Scalar.TryMultiply(uNumerator, inverseDeterminant, out var u))
            {
                return Invalid("Logical triangle U calculation failed.");
            }
            if (u.IsNegative || u > Omni.Logical.Scalar.One)
            {
                return Miss("Ray is outside triangle U bounds.");
            }
            return EvaluateTriangleV(rayOrigin, rayDirection, edge1, edge2,
                fromA, inverseDeterminant, u);
        }

        public static RenderingRegressionIntersection EvaluateAabb(
            in Omni.Logical.Position3 rayOrigin,
            in Omni.Logical.Vector3 rayDirection,
            in Omni.Logical.Position3 minimum,
            in Omni.Logical.Position3 maximum)
        {
            if (!IsNonZero(rayDirection) ||
                minimum.Value.X > maximum.Value.X ||
                minimum.Value.Y > maximum.Value.Y ||
                minimum.Value.Z > maximum.Value.Z)
            {
                return Invalid("Ray direction or AABB bounds are invalid.");
            }
            var near = Omni.Logical.Scalar.Zero;
            var far = Omni.Logical.Scalar.MaxValue;
            SlabStatus status = UpdateSlab(rayOrigin.Value.X, rayDirection.X,
                minimum.Value.X, maximum.Value.X, ref near, ref far);
            if (status != SlabStatus.Continue) return SlabFailure(status);
            status = UpdateSlab(rayOrigin.Value.Y, rayDirection.Y,
                minimum.Value.Y, maximum.Value.Y, ref near, ref far);
            if (status != SlabStatus.Continue) return SlabFailure(status);
            status = UpdateSlab(rayOrigin.Value.Z, rayDirection.Z,
                minimum.Value.Z, maximum.Value.Z, ref near, ref far);
            if (status != SlabStatus.Continue) return SlabFailure(status);
            return BuildHit(rayOrigin, rayDirection, near);
        }

        private static RenderingRegressionIntersection Invalid(string reason) =>
            new(RenderingRegressionIntersectionStatus.Invalid,
                Omni.Logical.Scalar.Zero, Omni.Logical.Position3.Zero, reason);

        private static RenderingRegressionIntersection SlabFailure(SlabStatus status) =>
            status == SlabStatus.Invalid
                ? Invalid("Logical AABB slab calculation failed.")
                : Miss("Ray does not intersect the AABB.");

        private static RenderingRegressionIntersection EvaluateTriangleV(
            in Omni.Logical.Position3 origin,
            in Omni.Logical.Vector3 direction,
            in Omni.Logical.Vector3 edge1,
            in Omni.Logical.Vector3 edge2,
            in Omni.Logical.Vector3 fromA,
            in Omni.Logical.Scalar inverseDeterminant,
            in Omni.Logical.Scalar u)
        {
            if (!Omni.Logical.Vector3.TryCross(fromA, edge1, out var q) ||
                !Omni.Logical.Vector3.TryDot(direction, q, out var vNumerator) ||
                !Omni.Logical.Scalar.TryMultiply(vNumerator, inverseDeterminant, out var v) ||
                !Omni.Logical.Scalar.TryAdd(u, v, out var uv))
            {
                return Invalid("Logical triangle V calculation failed.");
            }
            if (v.IsNegative || uv > Omni.Logical.Scalar.One)
            {
                return Miss("Ray is outside triangle V bounds.");
            }
            if (!Omni.Logical.Vector3.TryDot(edge2, q, out var distanceNumerator) ||
                !Omni.Logical.Scalar.TryMultiply(
                    distanceNumerator, inverseDeterminant, out var distance))
            {
                return Invalid("Logical triangle distance calculation failed.");
            }
            return BuildHit(origin, direction, distance);
        }

        private static SlabStatus UpdateSlab(
            in Omni.Logical.Scalar origin,
            in Omni.Logical.Scalar direction,
            in Omni.Logical.Scalar minimum,
            in Omni.Logical.Scalar maximum,
            ref Omni.Logical.Scalar near,
            ref Omni.Logical.Scalar far)
        {
            if (direction.IsZero)
            {
                return origin < minimum || origin > maximum
                    ? SlabStatus.Miss : SlabStatus.Continue;
            }
            if (!Omni.Logical.Scalar.TrySubtract(minimum, origin, out var minimumDelta) ||
                !Omni.Logical.Scalar.TrySubtract(maximum, origin, out var maximumDelta) ||
                !Omni.Logical.Scalar.TryDivide(minimumDelta, direction, out var first) ||
                !Omni.Logical.Scalar.TryDivide(maximumDelta, direction, out var second))
            {
                return SlabStatus.Invalid;
            }
            if (first > second)
            {
                (first, second) = (second, first);
            }
            if (first > near) near = first;
            if (second < far) far = second;
            return near > far ? SlabStatus.Miss : SlabStatus.Continue;
        }

        private static RenderingRegressionIntersection Miss(string reason) =>
            new(RenderingRegressionIntersectionStatus.Miss,
                Omni.Logical.Scalar.Zero, Omni.Logical.Position3.Zero, reason);

        private static bool IsNonZero(in Omni.Logical.Vector3 value) =>
            Omni.Logical.Vector3.TrySqrLength(value, out var squared) && !squared.IsZero;

        private static RenderingRegressionIntersection BuildHit(
            in Omni.Logical.Position3 origin,
            in Omni.Logical.Vector3 direction,
            in Omni.Logical.Scalar distance)
        {
            if (distance.IsNegative)
            {
                return Miss("Intersection is behind the ray origin.");
            }
            if (!Omni.Logical.Vector3.TryScale(direction, distance, out var offset) ||
                !Omni.Logical.Position3.TryAdd(origin, offset, out var point))
            {
                return Invalid("Logical hit point overflowed.");
            }
            return new RenderingRegressionIntersection(
                RenderingRegressionIntersectionStatus.Hit, distance, point, string.Empty);
        }
    }
}
