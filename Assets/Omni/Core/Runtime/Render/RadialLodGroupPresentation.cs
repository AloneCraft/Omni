using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni{
    /// <summary>
    /// 有限代理Transformを使う木などのLODGroupへ、描画Cameraから見たLogical位置と大きさを渡します。
    /// Unity自身のLOD選択・cross fadeを使い、選択番号や著者のLOD設定は変更しません。
    /// </summary>
    internal static class RadialLodGroupPresentation{
        private sealed class Record{
            internal LODGroup Group;
            internal Omni.Logical.Transform Owner;
            internal Vector3 OriginalReference;
            internal float OriginalSize;
            internal Vector3 AppliedReference;
            internal float AppliedSize;
        }

        private static readonly List<Record> s_Records=new();
        private static readonly List<Record> s_Applied=new();
        private static readonly Dictionary<LODGroup,Record> s_Generated=new();

        /// <summary>Scene構成の変更時だけ対象を収集し直します。</summary>
        internal static void Refresh(){
            RestoreAll();
            s_Records.Clear();
            LODGroup[] groups=UnityEngine.Object.FindObjectsByType<LODGroup>(
                FindObjectsInactive.Include);
            foreach(LODGroup group in groups){
                if(s_Generated.ContainsKey(group)){
                    continue;
                }
                var owner=group.GetComponentInParent<Omni.Logical.Transform>();
                if(owner!=null){
                    s_Records.Add(new Record{Group=group,Owner=owner});
                }
            }
        }

        // Terrain の非保存LODは描画準備中に作られるため、Scene走査とは別に寿命を管理します。
        internal static void RegisterGenerated(LODGroup group,Omni.Logical.Transform owner){
            s_Generated.Add(group,new Record{Group=group,Owner=owner});
        }

        internal static void UnregisterGenerated(LODGroup group){
            s_Generated.Remove(group);
        }

        /// <summary>Camera単位でLOD評価用の入力を取得します。Logical raw値には書き込みません。</summary>
        internal static void Apply(Camera camera){
            RestoreAll();
            if(camera==null||!Omni.Logical.RenderPose.TryResolve(camera.transform,out var eye)){
                return;
            }
            foreach(Record record in s_Records){
                ApplyRecord(record,camera,in eye);
            }
            foreach(Record record in s_Generated.Values){
                if(record.Group!=null) record.Owner=record.Group.GetComponentInParent<Omni.Logical.Transform>();
                ApplyRecord(record,camera,in eye);
            }
        }

        private static void ApplyRecord(Record record,Camera camera,in Omni.Logical.RenderPose eye){
            LODGroup group=record.Group;
            if(group==null||record.Owner==null||!group.enabled||
                !group.gameObject.activeInHierarchy||!record.Owner.IsPoseNeutralizedForFiniteProxy){
                return;
            }
            Vector3 reference=group.localReferencePoint;
            float size=group.size;
            if(!TryBuild(group,camera,in eye,reference,size,out Vector3 projectedReference,out float projectedSize)){
                return;
            }
            record.OriginalReference=reference;
            record.OriginalSize=size;
            record.AppliedReference=projectedReference;
            record.AppliedSize=projectedSize;
            s_Applied.Add(record);
            group.localReferencePoint=projectedReference;
            group.size=projectedSize;
        }

        private static bool TryBuild(LODGroup group,Camera camera,in Omni.Logical.RenderPose eye,
            Vector3 reference,float size,out Vector3 projectedReference,out float projectedSize){
            projectedReference=default;
            projectedSize=0f;
            var localBounds=new Bounds(reference,Vector3.zero);
            if(!float.IsFinite(size)||size<=0f||
                !Omni.Logical.RenderPose.TryResolve(group.transform,out var pose)||
                !pose.TryGetWorldAabb(in localBounds,out var bounds)||
                !Omni.Logical.Position3.TryDifference(bounds.Center,eye.Position,out var relative)||
                !relative.X.TryToDouble(out double x)||!relative.Y.TryToDouble(out double y)||
                !relative.Z.TryToDouble(out double z)||!TryScale(in pose.Basis,out double scale)){
                return false;
            }
            Vector3 nativeScale=group.transform.lossyScale;
            double nativeMaximum=Math.Max(Math.Abs(nativeScale.x),
                Math.Max(Math.Abs(nativeScale.y),Math.Abs(nativeScale.z)));
            if(!(nativeMaximum>0.0)||!double.IsFinite(nativeMaximum)){
                return false;
            }
            // 遠距離のfloat二乗overflowを避けます。透視投影では距離と直径を同率で縮めるので
            // screen-relative heightとUnityのLOD閾値は変わりません。
            double maximum=Math.Max(Math.Abs(x),Math.Max(Math.Abs(y),Math.Abs(z)));
            double factor=1.0;
            if(maximum>65536.0){
                factor=65536.0/maximum;
            }
            double diameter=size*scale/nativeMaximum;
            if(!camera.orthographic){
                diameter*=factor;
            }
            Vector3 world=camera.transform.position+new Vector3((float)(x*factor),(float)(y*factor),(float)(z*factor));
            projectedReference=group.transform.InverseTransformPoint(world);
            projectedSize=(float)diameter;
            return IsFinite(projectedReference)&&float.IsFinite(projectedSize)&&projectedSize>0f;
        }

        private static bool TryScale(in Omni.Logical.Matrix3x3 basis,out double scale){
            scale=0.0;
            if(!basis.M00.TryToDouble(out double a)||!basis.M10.TryToDouble(out double b)||
                !basis.M20.TryToDouble(out double c)||!basis.M01.TryToDouble(out double d)||
                !basis.M11.TryToDouble(out double e)||!basis.M21.TryToDouble(out double f)||
                !basis.M02.TryToDouble(out double g)||!basis.M12.TryToDouble(out double h)||
                !basis.M22.TryToDouble(out double i)){
                return false;
            }
            scale=Math.Sqrt(Math.Max(a*a+b*b+c*c,Math.Max(d*d+e*e+f*f,g*g+h*h+i*i)));
            return double.IsFinite(scale)&&scale>0.0;
        }

        private static bool IsFinite(Vector3 value){
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }

        /// <summary>自分の適用値だけを戻し、描画中の外部編集は上書きしません。</summary>
        internal static void RestoreAll(){
            foreach(Record record in s_Applied){
                if(record.Group==null){
                    continue;
                }
                if(record.Group.localReferencePoint.Equals(record.AppliedReference)){
                    record.Group.localReferencePoint=record.OriginalReference;
                }
                if(record.Group.size==record.AppliedSize){
                    record.Group.size=record.OriginalSize;
                }
            }
            s_Applied.Clear();
        }

        internal static void ClearAll(){
            RestoreAll();
            s_Records.Clear();
            s_Generated.Clear();
        }
    }
}
