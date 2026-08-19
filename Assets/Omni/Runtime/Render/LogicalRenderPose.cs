using System;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// LogicalTransformまたは通常Transformから解決した、描画専用の論理ワールド姿勢です。
    /// CameraCombinationVerificationを含むScene ViewとPlay Modeの双方で、GPU本体、
    /// 選択輪郭、有限描画プロキシが同じ中心と基底を参照します。
    /// </summary>
    public readonly struct LogicalRenderPose
    {
        private const int MaximumHierarchyDepth=256;

        /// <summary>固定小数点で保持する論理ワールド原点です。</summary>
        public readonly LogicalPosition3 AnchorPosition;

        /// <summary>通常Transform子のローカル移動を合成した、原点からのdouble残差です。</summary>
        public readonly double3 AnchorOffset;

        /// <summary>回転、非一様Scale、Shearを含むobject-to-logical基底です。</summary>
        public readonly double3x3 Basis;

        /// <summary>固定小数点のLogicalTransformを起点に解決できた場合はtrueです。</summary>
        public readonly bool PrecisionGuaranteed;

        /// <summary>この姿勢の解決元です。診断表示以外では座標の正本に使いません。</summary>
        public readonly Transform Source;

        private LogicalRenderPose(
            in LogicalPosition3 anchorPosition,in double3 anchorOffset,
            in double3x3 basis,bool precisionGuaranteed,Transform source)
        {
            this.AnchorPosition=anchorPosition;
            this.AnchorOffset=anchorOffset;
            this.Basis=basis;
            this.PrecisionGuaranteed=precisionGuaranteed;
            this.Source=source;
        }

        /// <summary>
        /// 指定Transformの論理ワールド姿勢を解決します。LogicalTransformの通常Transform子も、
        /// 論理親の固定小数点基底へ子のローカルTRSを順に合成します。
        /// </summary>
        /// <param name="target">解決対象。nullの場合は失敗します。</param>
        /// <param name="pose">解決した論理描画姿勢です。</param>
        public static bool TryResolve(Transform target,out LogicalRenderPose pose)
        {
            pose=default;
            if(target==null)
            {
                return false;
            }

            if(TryFindLogicalOwner(target,out LogicalTransform owner,out Transform ownerTransform)&&
                owner.TryGetWorldLogicalAffine(
                    out LogicalPosition3 ownerPosition,out LogicalMatrix3x3 ownerBasis))
            {
                double3x3 basis=ToDouble(ownerBasis);
                double3 offset=double3.zero;

                // 未初期化のLogicalTransformを掴んだ場合はここで打ち切ります（詳細は
                // IsDegenerateのdoc）。下のUnity Transformフォールバックへ落としては
                // いけません。安全域外の対象はTransformが中立化されて原点・スケール1に
                // なっているため、フォールバックすると結局「安全域内」と誤判定され、
                // ゼロ基底を弾いた意味が無くなります。
                if(IsDegenerate(basis))
                {
                    return false;
                }

                if(IsFinite(basis)&&TryAccumulateChildPose(
                    target,ownerTransform,0,ref offset,ref basis))
                {
                    pose=new LogicalRenderPose(ownerPosition,offset,basis,true,target);
                    return true;
                }
            }

            Vector3 worldPosition=target.position;
            double3 logicalPosition=LogicalFloatOrigin.Origin+new double3(
                worldPosition.x,worldPosition.y,worldPosition.z);
            double3x3 worldBasis=CreateWorldBasis(target);
            if(!TryCreatePosition(logicalPosition,out LogicalPosition3 position)||
                !IsFinite(worldBasis))
            {
                return false;
            }

            pose=new LogicalRenderPose(position,double3.zero,worldBasis,false,target);
            return true;
        }

        /// <summary>指定論理中心から見た相対中心を、固定小数点減算後にdouble化します。</summary>
        public bool TryGetRelative(
            in LogicalPosition3 logicalCenter,out double3 relative)
        {
            relative=double3.zero;
            if(!LogicalPosition3.TryDifference(
                this.AnchorPosition,logicalCenter,out LogicalVector3 exactDifference))
            {
                return false;
            }

            relative=ToDouble(exactDifference)+this.AnchorOffset;
            return math.all(math.isfinite(relative));
        }

        /// <summary>double残差を固定小数点へ戻し、この姿勢の論理ワールド原点を返します。</summary>
        public bool TryGetLogicalPosition(out LogicalPosition3 position)
        {
            position=this.AnchorPosition;
            if(!TryCreateVector(this.AnchorOffset,out LogicalVector3 offset))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(this.AnchorPosition,offset,out position);
        }

        /// <summary>
        /// この姿勢を親として、ワールド論理オフセットとワールド基底を持つ派生姿勢を作ります。
        /// SphereLabelBillboard等のカメラ単位姿勢をTransformへ書き戻さず表現するために使います。
        /// </summary>
        public bool TryCreateWorldDerived(
            in double3 worldOffset,in double3x3 worldBasis,Transform source,
            out LogicalRenderPose pose)
        {
            pose=default;
            double3 offset=this.AnchorOffset+worldOffset;
            if(!math.all(math.isfinite(offset))||!IsFinite(worldBasis))
            {
                return false;
            }

            pose=new LogicalRenderPose(
                this.AnchorPosition,offset,worldBasis,this.PrecisionGuaranteed,source);
            return true;
        }

        /// <summary>論理ワールド原点をdoubleへ変換します。安全域判定と診断表示用です。</summary>
        public bool TryGetWorldPosition(out double3 position)
        {
            position=ToDouble(this.AnchorPosition.Value)+this.AnchorOffset;
            return math.all(math.isfinite(position));
        }

        private static bool TryFindLogicalOwner(
            Transform target,out LogicalTransform owner,out Transform ownerTransform)
        {
            owner=null;
            ownerTransform=target;
            while(ownerTransform!=null)
            {
                if(ownerTransform.TryGetComponent(out owner))
                {
                    return true;
                }

                ownerTransform=ownerTransform.parent;
            }

            return false;
        }

        private static bool TryAccumulateChildPose(
            Transform current,Transform owner,int depth,ref double3 offset,ref double3x3 basis)
        {
            if(current==owner)
            {
                return true;
            }

            if(current==null||current.parent==null||depth>MaximumHierarchyDepth||
                !TryAccumulateChildPose(current.parent,owner,depth+1,ref offset,ref basis))
            {
                return false;
            }

            Vector3 localPosition=current.localPosition;
            offset+=math.mul(basis,new double3(
                localPosition.x,localPosition.y,localPosition.z));
            basis=math.mul(basis,CreateLocalBasis(current));
            return math.all(math.isfinite(offset))&&IsFinite(basis);
        }

        private static double3x3 CreateWorldBasis(Transform target)
        {
            Matrix4x4 matrix=target.localToWorldMatrix;
            return new double3x3(
                new double3(matrix.m00,matrix.m10,matrix.m20),
                new double3(matrix.m01,matrix.m11,matrix.m21),
                new double3(matrix.m02,matrix.m12,matrix.m22));
        }

        private static double3x3 CreateLocalBasis(Transform target)
        {
            Quaternion rotation=target.localRotation;
            Vector3 scale=target.localScale;
            var quaternionValue=new quaternion(
                rotation.x,rotation.y,rotation.z,rotation.w);
            var rotationBasis=new float3x3(quaternionValue);
            return new double3x3(
                new double3(rotationBasis.c0.x,rotationBasis.c0.y,rotationBasis.c0.z)*scale.x,
                new double3(rotationBasis.c1.x,rotationBasis.c1.y,rotationBasis.c1.z)*scale.y,
                new double3(rotationBasis.c2.x,rotationBasis.c2.y,rotationBasis.c2.z)*scale.z);
        }

        private static bool TryCreatePosition(
            in double3 value,out LogicalPosition3 position)
        {
            position=LogicalPosition3.Zero;
            if(!TryCreateVector(value,out LogicalVector3 vector))
            {
                return false;
            }

            position=new LogicalPosition3(vector);
            return true;
        }

        private static bool TryCreateVector(in double3 value,out LogicalVector3 vector)
        {
            vector=LogicalVector3.Zero;
            if(!math.all(math.isfinite(value))||
                !LogicalScalar.TryFromDouble(value.x,out LogicalScalar x)||
                !LogicalScalar.TryFromDouble(value.y,out LogicalScalar y)||
                !LogicalScalar.TryFromDouble(value.z,out LogicalScalar z))
            {
                return false;
            }

            vector=new LogicalVector3(x,y,z);
            return true;
        }

        internal static double3x3 ToDouble(in LogicalMatrix3x3 value)
        {
            return new double3x3(
                new double3(value.M00.ToDouble(),value.M10.ToDouble(),value.M20.ToDouble()),
                new double3(value.M01.ToDouble(),value.M11.ToDouble(),value.M21.ToDouble()),
                new double3(value.M02.ToDouble(),value.M12.ToDouble(),value.M22.ToDouble()));
        }

        internal static double3 ToDouble(in LogicalVector3 value)
        {
            return new double3(value.X.ToDouble(),value.Y.ToDouble(),value.Z.ToDouble());
        }

        internal static bool IsFinite(in double3x3 value)
        {
            return math.all(math.isfinite(value.c0))&&math.all(math.isfinite(value.c1))&&
                math.all(math.isfinite(value.c2));
        }

        /// <summary>
        /// 基底が完全なゼロ行列（3軸すべて長さ0）ならtrueです。未初期化のLogicalTransformを
        /// 掴んだ印で、姿勢として使ってはいけません。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 固定小数点レイヤはゼロスケールを<b>有効値として意図的に許容</b>します
        /// （<c>LogicalAffineMath.TryCreateBasis</c>はスケール0でもゼロ行列を返してtrue、
        /// <c>TryDecomposeBasis</c>も特異基底をtrueで通す）。そのため未初期化の
        /// LogicalTransform（<c>AddComponent</c>直後で<c>OnEnable</c>未達、または非アクティブで
        /// <c>OnEnable</c>が来ない個体）を掴むと、ゼロ行列が「成功」として返ります。しかも
        /// <c>TryFindLogicalOwner</c>は<c>enabled</c>も<c>activeInHierarchy</c>も見ないので、
        /// 無効な祖先の値が子孫全部へ伝播します。
        /// </para>
        /// <para>
        /// これを素通しすると<c>LogicalPhysicalSafety.Evaluate</c>が
        /// <c>worldExtents = |basis|·extents = 0</c> から min=max=(0,0,0) を得て
        /// <b>「安全域内」と誤判定</b>し、安全域外の巨大オブジェクトが中立化された
        /// Unity Transform（原点・スケール1）のまま素の経路で描かれます（実機で
        /// 「原点付近に極小の球」として観測）。
        /// </para>
        /// <para>
        /// 判定を「3軸すべてゼロ」に限っているのは、1軸だけスケール0の<b>意図的に潰した
        /// オブジェクト</b>を巻き添えにしないためです。そちらは位置が正しく残るので、
        /// 安全域判定も正しく働きます。
        /// </para>
        /// </remarks>
        internal static bool IsDegenerate(in double3x3 value)
        {
            return math.lengthsq(value.c0)<=0.0&&math.lengthsq(value.c1)<=0.0&&
                math.lengthsq(value.c2)<=0.0;
        }
    }
}
