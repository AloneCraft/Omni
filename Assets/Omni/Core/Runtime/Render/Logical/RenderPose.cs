using Omni;
using System;
using Omni.Core;
using Omni.Diagnostics;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>Logicalワールド軸に沿ったAABBです。</summary>
    public readonly struct Aabb : IEquatable<Omni.Logical.Aabb>
    {
        /// <summary>AABBのLogicalワールド中心です。</summary>
        public readonly Omni.Logical.Position3 Center;

        /// <summary>非負のLogicalワールド半径です。</summary>
        public readonly Omni.Logical.Vector3 Extents;

        private Aabb(
            in Omni.Logical.Position3 center,
            in Omni.Logical.Vector3 extents)
        {
            Center = center;
            Extents = extents;
        }

        /// <summary>中心と非負ExtentsからAABBを生成します。</summary>
        public static bool TryCreate(
            in Omni.Logical.Position3 center,
            in Omni.Logical.Vector3 extents,
            out Omni.Logical.Aabb bounds)
        {
            bounds = default;
            if (extents.X < Omni.Logical.Scalar.Zero ||
                extents.Y < Omni.Logical.Scalar.Zero ||
                extents.Z < Omni.Logical.Scalar.Zero)
            {
                return false;
            }

            bounds = new Omni.Logical.Aabb(center, extents);
            return true;
        }

        /// <summary>AABBのLogical最小座標を返します。</summary>
        public bool TryGetMinimum(out Omni.Logical.Position3 minimum)
        {
            minimum = Omni.Logical.Position3.Zero;
            return Omni.Logical.Vector3.TryNegate(Extents, out Omni.Logical.Vector3 negative) &&
                Omni.Logical.Position3.TryAdd(Center, negative, out minimum);
        }

        /// <summary>AABBのLogical最大座標を返します。</summary>
        public bool TryGetMaximum(out Omni.Logical.Position3 maximum)
        {
            return Omni.Logical.Position3.TryAdd(Center, Extents, out maximum);
        }

        /// <inheritdoc />
        public bool Equals(Omni.Logical.Aabb other)
        {
            return Center.Equals(other.Center) && Extents.Equals(other.Extents);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is Omni.Logical.Aabb other && Equals(other);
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
    public readonly struct RenderPose
    {
        private const int MaximumHierarchyDepth = 256;

        /// <summary>Logicalワールド位置です。</summary>
        public readonly Omni.Logical.Position3 Position;

        /// <summary>回転、非一様Scale、Shearを含むobject-to-logical基底です。</summary>
        public readonly Omni.Logical.Matrix3x3 Basis;

        /// <summary>LogicalTransformを起点に解決できた場合はtrueです。</summary>
        public readonly bool PrecisionGuaranteed;

        private RenderPose(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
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
            global::UnityEngine.Transform target,
            out Omni.Logical.RenderPose pose)
        {
            using(OmniPerformanceMarkers.RenderPose.Auto())
            {
                return TryResolveCore(target,out pose);
            }
        }

        private static bool TryResolveCore(
            global::UnityEngine.Transform target,
            out Omni.Logical.RenderPose pose)
        {
            pose = default;
            if (target == null)
            {
                return false;
            }

            if (TryFindOwner(
                    target, out Omni.Logical.Transform owner, out global::UnityEngine.Transform ownerTransform) &&
                owner.TryGetWorldAffine(
                    out Omni.Logical.Position3 ownerPosition,
                    out Omni.Logical.Matrix3x3 ownerBasis))
            {
                if (IsDegenerate(ownerBasis))
                {
                    return false;
                }

                Omni.Logical.Position3 position = ownerPosition;
                Omni.Logical.Matrix3x3 basis = ownerBasis;
                if (TryAccumulateChildPose(
                        target, ownerTransform, 0, ref position, ref basis))
                {
                    pose = new Omni.Logical.RenderPose(position, basis, true);
                    return true;
                }
            }

            global::UnityEngine.Vector3 worldPosition = target.position;
            if (!Omni.Logical.Position3.TryFromFloat3(
                    new float3(worldPosition.x, worldPosition.y, worldPosition.z),
                    out Omni.Logical.Position3 fallbackPosition) ||
                !TryCreateWorldBasis(target, out Omni.Logical.Matrix3x3 fallbackBasis) ||
                IsDegenerate(fallbackBasis))
            {
                return false;
            }

            pose = new Omni.Logical.RenderPose(
                fallbackPosition, fallbackBasis, false);
            return true;
        }

        /// <summary>Logical値から描画姿勢を生成します。</summary>
        public static bool TryCreate(
            in Omni.Logical.Position3 position,
            in Omni.Logical.Matrix3x3 basis,
            bool precisionGuaranteed,
            out Omni.Logical.RenderPose pose)
        {
            pose = default;
            if (IsDegenerate(basis))
            {
                return false;
            }

            pose = new Omni.Logical.RenderPose(
                position, basis, precisionGuaranteed);
            return true;
        }

        /// <summary>指定Logical中心から見た相対中心をLogicalVector3で返します。</summary>
        public bool TryGetRelative(
            in Omni.Logical.Position3 logicalCenter,
            out Omni.Logical.Vector3 relative)
        {
            return Omni.Logical.Position3.TryDifference(
                Position, logicalCenter, out relative);
        }

        /// <summary>Logicalワールド位置を返します。</summary>
        public bool TryGetWorldPosition(out Omni.Logical.Position3 position)
        {
            position = Position;
            return true;
        }

        /// <summary>既存の呼び出し側向けにLogicalワールド位置を返します。</summary>
        public bool TryGetPosition(out Omni.Logical.Position3 position)
        {
            return TryGetWorldPosition(out position);
        }

        /// <summary>Logicalワールドoffsetとbasisを持つ派生姿勢を生成します。</summary>
        public bool TryCreateWorldDerived(
            in Omni.Logical.Vector3 worldOffset,
            in Omni.Logical.Matrix3x3 worldBasis,
            out Omni.Logical.RenderPose pose)
        {
            pose = default;
            if (IsDegenerate(worldBasis) ||
                !Omni.Logical.Position3.TryAdd(
                    Position, worldOffset, out Omni.Logical.Position3 position))
            {
                return false;
            }

            pose = new Omni.Logical.RenderPose(
                position, worldBasis, PrecisionGuaranteed);
            return true;
        }

        /// <summary>Unity がワールド座標で生成した頂点から Logical ワールドへの姿勢を作ります。</summary>
        internal bool TryForUnityWorldVertices(global::UnityEngine.Transform source, out Omni.Logical.RenderPose pose)
        {
            pose = default;
            global::UnityEngine.Vector3 origin = source.position;
            return TryCreateWorldBasis(source, out Omni.Logical.Matrix3x3 nativeBasis) &&
                nativeBasis.TryInverse(out Omni.Logical.Matrix3x3 nativeInverse) &&
                Omni.Logical.Matrix3x3.TryMultiply(Basis, nativeInverse, out Omni.Logical.Matrix3x3 drawBasis) &&
                Omni.Logical.Vector3.TryFromFloat3(new float3(-origin.x, -origin.y, -origin.z), out Omni.Logical.Vector3 nativeOffset) &&
                Omni.Logical.Matrix3x3.TryMultiplyVector(drawBasis, nativeOffset, out Omni.Logical.Vector3 positionOffset) &&
                TryCreateWorldDerived(positionOffset, drawBasis, out pose);
        }

        /// <summary>
        /// RendererのローカルBoundsをLogicalワールドAABBへ変換します。
        /// 下流のカリングはこのLogical値を権威値として保持できます。
        /// </summary>
        public bool TryGetWorldAabb(
            in Bounds localBounds,
            out Omni.Logical.Aabb worldBounds)
        {
            worldBounds = default;
            global::UnityEngine.Vector3 localCenterValue = localBounds.center;
            global::UnityEngine.Vector3 localExtentsValue = localBounds.extents;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(
                        localCenterValue.x,
                        localCenterValue.y,
                        localCenterValue.z),
                    out Omni.Logical.Vector3 localCenter) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(
                        localExtentsValue.x,
                        localExtentsValue.y,
                        localExtentsValue.z),
                    out Omni.Logical.Vector3 localExtents) ||
                !Omni.Logical.Matrix3x3.TryMultiplyVector(
                    Basis, localCenter, out Omni.Logical.Vector3 centerOffset) ||
                !Omni.Logical.Position3.TryAdd(
                    Position, centerOffset, out Omni.Logical.Position3 worldCenter) ||
                !TryAbsolute(Basis, out Omni.Logical.Matrix3x3 absoluteBasis) ||
                !Omni.Logical.Matrix3x3.TryMultiplyVector(
                    absoluteBasis, localExtents, out Omni.Logical.Vector3 worldExtents))
            {
                return false;
            }

            return Omni.Logical.Aabb.TryCreate(
                worldCenter, worldExtents, out worldBounds);
        }

        private static bool TryFindOwner(
            global::UnityEngine.Transform target,
            out Omni.Logical.Transform owner,
            out global::UnityEngine.Transform ownerTransform)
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
            global::UnityEngine.Transform current,
            global::UnityEngine.Transform owner,
            int depth,
            ref Omni.Logical.Position3 position,
            ref Omni.Logical.Matrix3x3 basis)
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

            global::UnityEngine.Vector3 localPositionValue = current.localPosition;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(
                        localPositionValue.x,
                        localPositionValue.y,
                        localPositionValue.z),
                    out Omni.Logical.Vector3 localPosition) ||
                !Omni.Logical.Matrix3x3.TryMultiplyVector(
                    basis, localPosition, out Omni.Logical.Vector3 worldOffset) ||
                !Omni.Logical.Position3.TryAdd(
                    position, worldOffset, out Omni.Logical.Position3 accumulatedPosition))
            {
                return false;
            }

            global::UnityEngine.Quaternion rotation = current.localRotation;
            global::UnityEngine.Vector3 scale = current.localScale;
            // 平行移動だけの子は親の基底を引き継ぐ。Unity の近似比較では微小回転や拡縮が消える。
            if (rotation.x == 0f && rotation.y == 0f && rotation.z == 0f &&
                (rotation.w == 1f || rotation.w == -1f) &&
                scale.x == 1f && scale.y == 1f && scale.z == 1f)
            {
                position = accumulatedPosition;
                return true;
            }

            if (!TryCreateLocalBasis(rotation, scale, out Omni.Logical.Matrix3x3 localBasis) ||
                !Omni.Logical.Matrix3x3.TryMultiply(
                    basis, localBasis, out Omni.Logical.Matrix3x3 accumulatedBasis))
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
            global::UnityEngine.Quaternion rotation,
            global::UnityEngine.Vector3 scale,
            out Omni.Logical.Matrix3x3 basis)
        {
            basis = Omni.Logical.Matrix3x3.Identity;
            if (!Omni.Logical.Quaternion.TryFromFloat4(
                    rotation.x,
                    rotation.y,
                    rotation.z,
                    rotation.w,
                    out Omni.Logical.Quaternion logicalRotation) ||
                !Omni.Logical.Quaternion.TryNormalize(
                    logicalRotation, out Omni.Logical.Quaternion normalizedRotation) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(scale.x, scale.y, scale.z),
                    out Omni.Logical.Vector3 logicalScale))
            {
                return false;
            }

            return Omni.Logical.AffineMath.TryCreateBasis(
                normalizedRotation, logicalScale, out basis);
        }

        private static bool TryCreateWorldBasis(
            global::UnityEngine.Transform target,
            out Omni.Logical.Matrix3x3 basis)
        {
            basis = Omni.Logical.Matrix3x3.Identity;
            Matrix4x4 matrix = target.localToWorldMatrix;
            if (!Omni.Logical.Scalar.TryFromFloat(matrix.m00, out Omni.Logical.Scalar m00) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m01, out Omni.Logical.Scalar m01) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m02, out Omni.Logical.Scalar m02) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m10, out Omni.Logical.Scalar m10) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m11, out Omni.Logical.Scalar m11) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m12, out Omni.Logical.Scalar m12) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m20, out Omni.Logical.Scalar m20) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m21, out Omni.Logical.Scalar m21) ||
                !Omni.Logical.Scalar.TryFromFloat(matrix.m22, out Omni.Logical.Scalar m22))
            {
                return false;
            }

            basis = new Omni.Logical.Matrix3x3(
                m00, m01, m02,
                m10, m11, m12,
                m20, m21, m22);
            return true;
        }

        private static bool TryAbsolute(
            in Omni.Logical.Matrix3x3 value,
            out Omni.Logical.Matrix3x3 absolute)
        {
            absolute = Omni.Logical.Matrix3x3.Identity;
            if (!TryAbsolute(value.M00, out Omni.Logical.Scalar m00) ||
                !TryAbsolute(value.M01, out Omni.Logical.Scalar m01) ||
                !TryAbsolute(value.M02, out Omni.Logical.Scalar m02) ||
                !TryAbsolute(value.M10, out Omni.Logical.Scalar m10) ||
                !TryAbsolute(value.M11, out Omni.Logical.Scalar m11) ||
                !TryAbsolute(value.M12, out Omni.Logical.Scalar m12) ||
                !TryAbsolute(value.M20, out Omni.Logical.Scalar m20) ||
                !TryAbsolute(value.M21, out Omni.Logical.Scalar m21) ||
                !TryAbsolute(value.M22, out Omni.Logical.Scalar m22))
            {
                return false;
            }

            absolute = new Omni.Logical.Matrix3x3(
                m00, m01, m02,
                m10, m11, m12,
                m20, m21, m22);
            return true;
        }

        private static bool TryAbsolute(
            in Omni.Logical.Scalar value,
            out Omni.Logical.Scalar absolute)
        {
            return Omni.Logical.Math.TryAbs(value, out absolute);
        }

        /// <summary>3軸すべてがゼロの未初期化基底ならtrueです。</summary>
        internal static bool IsDegenerate(in Omni.Logical.Matrix3x3 value)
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
