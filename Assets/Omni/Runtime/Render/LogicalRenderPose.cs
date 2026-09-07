using System;
using Omni.Core;
using Omni.Diagnostics;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>Logicalワールド軸に沿ったAABBです。</summary>
    public readonly struct LogicalAabb : IEquatable<LogicalAabb>
    {
        /// <summary>AABBのLogicalワールド中心です。</summary>
        public readonly LogicalPosition3 Center;

        /// <summary>非負のLogicalワールド半径です。</summary>
        public readonly LogicalVector3 Extents;

        private LogicalAabb(
            in LogicalPosition3 center,
            in LogicalVector3 extents)
        {
            Center = center;
            Extents = extents;
        }

        /// <summary>中心と非負ExtentsからAABBを生成します。</summary>
        public static bool TryCreate(
            in LogicalPosition3 center,
            in LogicalVector3 extents,
            out LogicalAabb bounds)
        {
            bounds = default;
            if (extents.X < LogicalScalar.Zero ||
                extents.Y < LogicalScalar.Zero ||
                extents.Z < LogicalScalar.Zero)
            {
                return false;
            }

            bounds = new LogicalAabb(center, extents);
            return true;
        }

        /// <summary>AABBのLogical最小座標を返します。</summary>
        public bool TryGetMinimum(out LogicalPosition3 minimum)
        {
            minimum = LogicalPosition3.Zero;
            return LogicalVector3.TryNegate(Extents, out LogicalVector3 negative) &&
                LogicalPosition3.TryAdd(Center, negative, out minimum);
        }

        /// <summary>AABBのLogical最大座標を返します。</summary>
        public bool TryGetMaximum(out LogicalPosition3 maximum)
        {
            return LogicalPosition3.TryAdd(Center, Extents, out maximum);
        }

        /// <inheritdoc />
        public bool Equals(LogicalAabb other)
        {
            return Center.Equals(other.Center) && Extents.Equals(other.Extents);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is LogicalAabb other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Center, Extents);
        }
    }

    /// <summary>
    /// LogicalTransformまたは通常Transformから解決する描画用Logicalワールド姿勢です。
    /// PositionとBasisだけを空間値の正本とし、浮動小数の残差は保持しません。
    /// </summary>
    public readonly struct LogicalRenderPose
    {
        private const int MaximumHierarchyDepth = 256;

        /// <summary>Logicalワールド位置です。</summary>
        public readonly LogicalPosition3 Position;

        /// <summary>回転、非一様Scale、Shearを含むobject-to-logical基底です。</summary>
        public readonly LogicalMatrix3x3 Basis;

        /// <summary>LogicalTransformを起点に解決できた場合はtrueです。</summary>
        public readonly bool PrecisionGuaranteed;

        private LogicalRenderPose(
            in LogicalPosition3 position,
            in LogicalMatrix3x3 basis,
            bool precisionGuaranteed)
        {
            Position = position;
            Basis = basis;
            PrecisionGuaranteed = precisionGuaranteed;
        }

        /// <summary>
        /// 指定TransformのLogicalワールド姿勢を解決します。
        /// LogicalTransformの通常Transform子もLogical演算で親子合成します。
        /// </summary>
        public static bool TryResolve(
            Transform target,
            out LogicalRenderPose pose)
        {
            using(OmniPerformanceMarkers.LogicalRenderPose.Auto())
            {
                return TryResolveCore(target,out pose);
            }
        }

        private static bool TryResolveCore(
            Transform target,
            out LogicalRenderPose pose)
        {
            pose = default;
            if (target == null)
            {
                return false;
            }

            if (TryFindLogicalOwner(
                    target, out LogicalTransform owner, out Transform ownerTransform) &&
                owner.TryGetWorldLogicalAffine(
                    out LogicalPosition3 ownerPosition,
                    out LogicalMatrix3x3 ownerBasis))
            {
                if (IsDegenerate(ownerBasis))
                {
                    return false;
                }

                LogicalPosition3 position = ownerPosition;
                LogicalMatrix3x3 basis = ownerBasis;
                if (TryAccumulateChildPose(
                        target, ownerTransform, 0, ref position, ref basis))
                {
                    pose = new LogicalRenderPose(position, basis, true);
                    return true;
                }
            }

            Vector3 worldPosition = target.position;
            if (!LogicalPosition3.TryFromFloat3(
                    new float3(worldPosition.x, worldPosition.y, worldPosition.z),
                    out LogicalPosition3 fallbackPosition) ||
                !TryCreateWorldBasis(target, out LogicalMatrix3x3 fallbackBasis) ||
                IsDegenerate(fallbackBasis))
            {
                return false;
            }

            pose = new LogicalRenderPose(
                fallbackPosition, fallbackBasis, false);
            return true;
        }

        /// <summary>Logical値から描画姿勢を生成します。</summary>
        public static bool TryCreate(
            in LogicalPosition3 position,
            in LogicalMatrix3x3 basis,
            bool precisionGuaranteed,
            out LogicalRenderPose pose)
        {
            pose = default;
            if (IsDegenerate(basis))
            {
                return false;
            }

            pose = new LogicalRenderPose(
                position, basis, precisionGuaranteed);
            return true;
        }

        /// <summary>指定Logical中心から見た相対中心をLogicalVector3で返します。</summary>
        public bool TryGetRelative(
            in LogicalPosition3 logicalCenter,
            out LogicalVector3 relative)
        {
            return LogicalPosition3.TryDifference(
                Position, logicalCenter, out relative);
        }

        /// <summary>Logicalワールド位置を返します。</summary>
        public bool TryGetWorldPosition(out LogicalPosition3 position)
        {
            position = Position;
            return true;
        }

        /// <summary>既存の呼び出し側向けにLogicalワールド位置を返します。</summary>
        public bool TryGetLogicalPosition(out LogicalPosition3 position)
        {
            return TryGetWorldPosition(out position);
        }

        /// <summary>Logicalワールドoffsetとbasisを持つ派生姿勢を生成します。</summary>
        public bool TryCreateWorldDerived(
            in LogicalVector3 worldOffset,
            in LogicalMatrix3x3 worldBasis,
            out LogicalRenderPose pose)
        {
            pose = default;
            if (IsDegenerate(worldBasis) ||
                !LogicalPosition3.TryAdd(
                    Position, worldOffset, out LogicalPosition3 position))
            {
                return false;
            }

            pose = new LogicalRenderPose(
                position, worldBasis, PrecisionGuaranteed);
            return true;
        }

        /// <summary>
        /// RendererのローカルBoundsをLogicalワールドAABBへ変換します。
        /// 下流のカリングはこのLogical値を権威値として保持できます。
        /// </summary>
        public bool TryGetWorldAabb(
            in Bounds localBounds,
            out LogicalAabb worldBounds)
        {
            worldBounds = default;
            Vector3 localCenterValue = localBounds.center;
            Vector3 localExtentsValue = localBounds.extents;
            if (!LogicalVector3.TryFromFloat3(
                    new float3(
                        localCenterValue.x,
                        localCenterValue.y,
                        localCenterValue.z),
                    out LogicalVector3 localCenter) ||
                !LogicalVector3.TryFromFloat3(
                    new float3(
                        localExtentsValue.x,
                        localExtentsValue.y,
                        localExtentsValue.z),
                    out LogicalVector3 localExtents) ||
                !LogicalMatrix3x3.TryMultiplyVector(
                    Basis, localCenter, out LogicalVector3 centerOffset) ||
                !LogicalPosition3.TryAdd(
                    Position, centerOffset, out LogicalPosition3 worldCenter) ||
                !TryAbsolute(Basis, out LogicalMatrix3x3 absoluteBasis) ||
                !LogicalMatrix3x3.TryMultiplyVector(
                    absoluteBasis, localExtents, out LogicalVector3 worldExtents))
            {
                return false;
            }

            return LogicalAabb.TryCreate(
                worldCenter, worldExtents, out worldBounds);
        }

        private static bool TryFindLogicalOwner(
            Transform target,
            out LogicalTransform owner,
            out Transform ownerTransform)
        {
            owner = null;
            ownerTransform = target;
            while (ownerTransform != null)
            {
                if (ownerTransform.TryGetComponent(out owner))
                {
                    return true;
                }

                ownerTransform = ownerTransform.parent;
            }

            return false;
        }

        private static bool TryAccumulateChildPose(
            Transform current,
            Transform owner,
            int depth,
            ref LogicalPosition3 position,
            ref LogicalMatrix3x3 basis)
        {
            if (current == owner)
            {
                return true;
            }

            if (current == null ||
                current.parent == null ||
                depth > MaximumHierarchyDepth ||
                !TryAccumulateChildPose(
                    current.parent,
                    owner,
                    depth + 1,
                    ref position,
                    ref basis))
            {
                return false;
            }

            Vector3 localPositionValue = current.localPosition;
            if (!LogicalVector3.TryFromFloat3(
                    new float3(
                        localPositionValue.x,
                        localPositionValue.y,
                        localPositionValue.z),
                    out LogicalVector3 localPosition) ||
                !LogicalMatrix3x3.TryMultiplyVector(
                    basis, localPosition, out LogicalVector3 worldOffset) ||
                !LogicalPosition3.TryAdd(
                    position, worldOffset, out LogicalPosition3 accumulatedPosition) ||
                !TryCreateLocalBasis(
                    current, out LogicalMatrix3x3 localBasis) ||
                !LogicalMatrix3x3.TryMultiply(
                    basis, localBasis, out LogicalMatrix3x3 accumulatedBasis))
            {
                return false;
            }

            // in引数とout引数へ同じ変数を渡すと、outの初期化時に親の値を失います。
            // 親子姿勢は必ず中間値で合成してから、最後に現在値へ反映します。
            position = accumulatedPosition;
            basis = accumulatedBasis;
            return true;
        }

        private static bool TryCreateLocalBasis(
            Transform target,
            out LogicalMatrix3x3 basis)
        {
            basis = LogicalMatrix3x3.Identity;
            Quaternion rotation = target.localRotation;
            Vector3 scale = target.localScale;
            if (!LogicalQuaternion.TryFromFloat4(
                    rotation.x,
                    rotation.y,
                    rotation.z,
                    rotation.w,
                    out LogicalQuaternion logicalRotation) ||
                !LogicalQuaternion.TryNormalize(
                    logicalRotation, out LogicalQuaternion normalizedRotation) ||
                !LogicalVector3.TryFromFloat3(
                    new float3(scale.x, scale.y, scale.z),
                    out LogicalVector3 logicalScale))
            {
                return false;
            }

            return LogicalAffineMath.TryCreateBasis(
                normalizedRotation, logicalScale, out basis);
        }

        private static bool TryCreateWorldBasis(
            Transform target,
            out LogicalMatrix3x3 basis)
        {
            basis = LogicalMatrix3x3.Identity;
            Matrix4x4 matrix = target.localToWorldMatrix;
            if (!LogicalScalar.TryFromFloat(matrix.m00, out LogicalScalar m00) ||
                !LogicalScalar.TryFromFloat(matrix.m01, out LogicalScalar m01) ||
                !LogicalScalar.TryFromFloat(matrix.m02, out LogicalScalar m02) ||
                !LogicalScalar.TryFromFloat(matrix.m10, out LogicalScalar m10) ||
                !LogicalScalar.TryFromFloat(matrix.m11, out LogicalScalar m11) ||
                !LogicalScalar.TryFromFloat(matrix.m12, out LogicalScalar m12) ||
                !LogicalScalar.TryFromFloat(matrix.m20, out LogicalScalar m20) ||
                !LogicalScalar.TryFromFloat(matrix.m21, out LogicalScalar m21) ||
                !LogicalScalar.TryFromFloat(matrix.m22, out LogicalScalar m22))
            {
                return false;
            }

            basis = new LogicalMatrix3x3(
                m00, m01, m02,
                m10, m11, m12,
                m20, m21, m22);
            return true;
        }

        private static bool TryAbsolute(
            in LogicalMatrix3x3 value,
            out LogicalMatrix3x3 absolute)
        {
            absolute = LogicalMatrix3x3.Identity;
            if (!TryAbsolute(value.M00, out LogicalScalar m00) ||
                !TryAbsolute(value.M01, out LogicalScalar m01) ||
                !TryAbsolute(value.M02, out LogicalScalar m02) ||
                !TryAbsolute(value.M10, out LogicalScalar m10) ||
                !TryAbsolute(value.M11, out LogicalScalar m11) ||
                !TryAbsolute(value.M12, out LogicalScalar m12) ||
                !TryAbsolute(value.M20, out LogicalScalar m20) ||
                !TryAbsolute(value.M21, out LogicalScalar m21) ||
                !TryAbsolute(value.M22, out LogicalScalar m22))
            {
                return false;
            }

            absolute = new LogicalMatrix3x3(
                m00, m01, m02,
                m10, m11, m12,
                m20, m21, m22);
            return true;
        }

        private static bool TryAbsolute(
            in LogicalScalar value,
            out LogicalScalar absolute)
        {
            if (!value.IsNegative)
            {
                absolute = value;
                return true;
            }

            return LogicalScalar.TryNegate(value, out absolute);
        }

        /// <summary>3軸すべてがゼロの未初期化基底ならtrueです。</summary>
        internal static bool IsDegenerate(in LogicalMatrix3x3 value)
        {
            return value.M00.IsZero &&
                value.M10.IsZero &&
                value.M20.IsZero &&
                value.M01.IsZero &&
                value.M11.IsZero &&
                value.M21.IsZero &&
                value.M02.IsZero &&
                value.M12.IsZero &&
                value.M22.IsZero;
        }
    }
}
