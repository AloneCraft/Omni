using System;
using System.Collections.Generic;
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

        /// <summary>LogicalTransformから精度を保って導出できた場合はtrueです。</summary>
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
        /// 対象がLogicalTransform階層なら、基準中心はLogicalTransform、または
        /// Float Origin + Camera Transformから論理位置を解決し、減算後にだけfloat化します。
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

            if(LogicalRenderPose.TryResolve(target,out LogicalRenderPose targetPose))
            {
                if(LogicalRenderPose.TryResolve(
                    radialCenter,out LogicalRenderPose centerPose)&&
                    centerPose.TryGetLogicalPosition(out LogicalPosition3 centerPosition)&&
                    targetPose.TryGetRelative(centerPosition,out double3 relative))
                {
                    return TryEncode(
                        relative,targetPose.Basis,targetPose.PrecisionGuaranteed,out result);
                }

                // 基準カメラ自身がLogicalTransformを持たない通常のRadialCameraでは、
                // Camera TransformはFloat Origin相対の視点オフセットです。
                // Logical targetをTransformスナップショットへ落とさず、
                // Origin + Camera.positionを論理中心として固定小数点差分を取ります。
                if(TryResolveFloatOriginCenter(
                    radialCenter.position,out LogicalPosition3 floatOriginCenter)&&
                    targetPose.TryGetRelative(floatOriginCenter,out relative))
                {
                    return TryEncode(
                        relative,targetPose.Basis,targetPose.PrecisionGuaranteed,out result);
                }
            }

            return TryCreateFloatFallback(radialCenter.position, target, out result);
        }

        /// <summary>
        /// Editorの仮想Scene Viewなど、外部が保持する高精度な論理カメラ位置から構築します。
        /// </summary>
        public static bool TryCreate(
            in LogicalPosition3 logicalCenter,
            Vector3 physicalCenter,
            Transform target,
            out RadialTransform result)
        {
            result = default;
            if (target == null)
            {
                return false;
            }

            if(LogicalRenderPose.TryResolve(target,out LogicalRenderPose pose)&&
                TryCreate(logicalCenter,in pose,out result))
            {
                return true;
            }

            return TryCreateFloatFallback(physicalCenter,target,out result);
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
            if(!pose.TryGetRelative(logicalCenter,out double3 relative))
            {
                return false;
            }

            return TryEncode(relative,pose.Basis,pose.PrecisionGuaranteed,out result);
        }

        /// <summary>
        /// 高精度なLogical中心から見た対象の相対中心とobject-to-logical基底を解決します。
        /// GPU本体とEditor輪郭が同じ座標系を使うための共通経路です。
        /// </summary>
        public static bool TryResolveCameraRelative(
            in LogicalPosition3 logicalCenter,Transform target,out double3 relative,
            out double3x3 basis,out bool precisionGuaranteed)
        {
            relative=double3.zero;
            basis=double3x3.identity;
            precisionGuaranteed=false;
            if (target==null)
            {
                return false;
            }

            if(LogicalRenderPose.TryResolve(target,out LogicalRenderPose pose)&&
                pose.TryGetRelative(logicalCenter,out relative))
            {
                basis=pose.Basis;
                precisionGuaranteed=pose.PrecisionGuaranteed;
                return math.all(math.isfinite(relative))&&IsFinite(basis);
            }

            if (!TryResolveFloatOriginCenter(
                    target.position,out LogicalPosition3 floatOriginTarget)||
                !LogicalPosition3.TryDifference(
                    floatOriginTarget,logicalCenter,out LogicalVector3 exactDifference))
            {
                return false;
            }

            relative=ToDouble(exactDifference);
            basis=CreateWorldBasis(target);
            return math.all(math.isfinite(relative))&&IsFinite(basis);
        }

        private readonly struct LogicalAnchor
        {
            internal readonly LogicalPosition3 Position;
            internal readonly double3 Offset;
            internal readonly double3x3 Basis;

            internal LogicalAnchor(
                in LogicalPosition3 position,
                in double3 offset,
                in double3x3 basis)
            {
                Position = position;
                Offset = offset;
                Basis = basis;
            }
        }

        private static bool TryResolveLogicalAnchor(Transform target, out LogicalAnchor anchor)
        {
            anchor = default;
            if (target == null)
            {
                return false;
            }

            Transform ownerTransform = target;
            LogicalTransform owner = null;
            while (ownerTransform != null)
            {
                if (ownerTransform.TryGetComponent(out owner))
                {
                    break;
                }

                ownerTransform = ownerTransform.parent;
            }

            if (owner == null ||
                !owner.TryGetWorldLogicalAffine(
                    out LogicalPosition3 ownerPosition, out LogicalMatrix3x3 ownerBasis))
            {
                return false;
            }

            double3x3 basis = ToDouble(ownerBasis);
            double3 offset = double3.zero;
            if (!IsFinite(basis))
            {
                return false;
            }

            var chain = new List<Transform>();
            for (Transform current = target; current != ownerTransform; current = current.parent)
            {
                if (current == null)
                {
                    return false;
                }

                chain.Add(current);
            }

            chain.Reverse();
            for (int i = 0; i < chain.Count; i++)
            {
                Transform current = chain[i];
                Vector3 localPosition = current.localPosition;
                offset += math.mul(basis, new double3(
                    localPosition.x, localPosition.y, localPosition.z));
                basis = math.mul(basis, CreateLocalBasis(current));
                if (!math.all(math.isfinite(offset)) || !IsFinite(basis))
                {
                    return false;
                }
            }

            anchor = new LogicalAnchor(ownerPosition, offset, basis);
            return true;
        }

        private static bool TryCreateFloatFallback(
            Vector3 physicalCenter,
            Transform target,
            out RadialTransform result)
        {
            Vector3 position = target.position;
            double3 relative = new(
                (double)position.x - physicalCenter.x,
                (double)position.y - physicalCenter.y,
                (double)position.z - physicalCenter.z);

            return TryEncode(relative,CreateWorldBasis(target),false,out result);
        }

        /// <summary>通常Transformの回転・スケールをdouble基底へ変換します。</summary>
        private static double3x3 CreateWorldBasis(Transform target)
        {
            Matrix4x4 matrix=target.localToWorldMatrix;
            return new double3x3(
                new double3(matrix.m00,matrix.m10,matrix.m20),
                new double3(matrix.m01,matrix.m11,matrix.m21),
                new double3(matrix.m02,matrix.m12,matrix.m22));
        }

        private static bool TryResolveFloatOriginCenter(
            Vector3 physicalCenter, out LogicalPosition3 logicalCenter)
        {
            logicalCenter = LogicalPosition3.Zero;
            double3 origin = LogicalFloatOrigin.Origin;
            if (!LogicalScalar.TryFromDouble(origin.x, out LogicalScalar ox) ||
                !LogicalScalar.TryFromDouble(origin.y, out LogicalScalar oy) ||
                !LogicalScalar.TryFromDouble(origin.z, out LogicalScalar oz) ||
                !LogicalScalar.TryFromDouble(physicalCenter.x, out LogicalScalar px) ||
                !LogicalScalar.TryFromDouble(physicalCenter.y, out LogicalScalar py) ||
                !LogicalScalar.TryFromDouble(physicalCenter.z, out LogicalScalar pz) ||
                !LogicalScalar.TryAdd(ox, px, out LogicalScalar x) ||
                !LogicalScalar.TryAdd(oy, py, out LogicalScalar y) ||
                !LogicalScalar.TryAdd(oz, pz, out LogicalScalar z))
            {
                return false;
            }

            logicalCenter = new LogicalPosition3(new LogicalVector3(x, y, z));
            return true;
        }

        private static bool TryEncode(
            in double3 relative,
            in double3x3 basis,
            bool precisionGuaranteed,
            out RadialTransform result)
        {
            result = default;
            if (!math.all(math.isfinite(relative)) || !IsFinite(basis))
            {
                return false;
            }

            int positionExponent = ExponentFor(math.cmax(math.abs(relative)));
            double basisMaximum = math.cmax(math.abs(basis.c0));
            basisMaximum = Math.Max(basisMaximum, math.cmax(math.abs(basis.c1)));
            basisMaximum = Math.Max(basisMaximum, math.cmax(math.abs(basis.c2)));
            int basisExponent = ExponentFor(basisMaximum);
            double3 scaledPosition = relative * Math.Pow(2.0, -positionExponent);
            double3x3 scaledBasis = basis * Math.Pow(2.0, -basisExponent);
            if (!math.all(math.isfinite(scaledPosition)) || !IsFinite(scaledBasis))
            {
                return false;
            }

            double3x3 normalBasis = double3x3.identity;
            double determinant = math.determinant(basis);
            if (double.IsFinite(determinant) && Math.Abs(determinant) > 1.0e-300)
            {
                normalBasis = math.transpose(math.inverse(basis));
                if (!IsFinite(normalBasis))
                {
                    normalBasis = double3x3.identity;
                }
            }

            result = new RadialTransform(
                positionExponent,
                basisExponent,
                ToVector3(scaledPosition),
                Row(scaledBasis, 0), Row(scaledBasis, 1), Row(scaledBasis, 2),
                Row(normalBasis, 0), Row(normalBasis, 1), Row(normalBasis, 2),
                precisionGuaranteed);
            return IsFinite(result.RelativePositionMantissa) &&
                IsFinite(result.BasisRow0) && IsFinite(result.BasisRow1) &&
                IsFinite(result.BasisRow2) && IsFinite(result.NormalRow0) &&
                IsFinite(result.NormalRow1) && IsFinite(result.NormalRow2);
        }

        private static double3x3 CreateLocalBasis(Transform transform)
        {
            Quaternion rotation = transform.localRotation;
            Vector3 scale = transform.localScale;
            var q = new quaternion(rotation.x, rotation.y, rotation.z, rotation.w);
            float3x3 r = new(q);
            return new double3x3(
                new double3(r.c0.x, r.c0.y, r.c0.z) * scale.x,
                new double3(r.c1.x, r.c1.y, r.c1.z) * scale.y,
                new double3(r.c2.x, r.c2.y, r.c2.z) * scale.z);
        }

        private static double3x3 ToDouble(in LogicalMatrix3x3 value) =>
            new(
                new double3(value.M00.ToDouble(), value.M10.ToDouble(), value.M20.ToDouble()),
                new double3(value.M01.ToDouble(), value.M11.ToDouble(), value.M21.ToDouble()),
                new double3(value.M02.ToDouble(), value.M12.ToDouble(), value.M22.ToDouble()));

        private static double3 ToDouble(in LogicalVector3 value) =>
            new(value.X.ToDouble(), value.Y.ToDouble(), value.Z.ToDouble());

        private static Vector3 ToVector3(in double3 value) =>
            new((float)value.x, (float)value.y, (float)value.z);

        private static Vector4 Row(in double3x3 value, int row) => row switch
        {
            0 => new Vector4((float)value.c0.x, (float)value.c1.x, (float)value.c2.x, 0.0f),
            1 => new Vector4((float)value.c0.y, (float)value.c1.y, (float)value.c2.y, 0.0f),
            _ => new Vector4((float)value.c0.z, (float)value.c1.z, (float)value.c2.z, 0.0f),
        };

        private static int ExponentFor(double maximum) => maximum > 0.0
            ? (int)Math.Floor(Math.Log(maximum, 2.0))
            : 0;

        private static bool IsFinite(in double3x3 value) =>
            math.all(math.isfinite(value.c0)) && math.all(math.isfinite(value.c1)) &&
            math.all(math.isfinite(value.c2));

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool IsFinite(Vector4 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) &&
            float.IsFinite(value.z) && float.IsFinite(value.w);
    }
}
