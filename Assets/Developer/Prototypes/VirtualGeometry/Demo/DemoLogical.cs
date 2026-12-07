using Unity.Mathematics;
using LogicalQuaternion=Omni.Logical.Quaternion;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.Omni{
    /// <summary>精度デモが共有する、倍精度と Logical（固定小数点）の変換と、視点の向き。</summary>
    public static class DemoLogical{
        public static bool TryFromDouble3(double3 value,out LogicalVector3 result){
            result=default;
            if(!LogicalScalar.TryFromDouble(value.x,out LogicalScalar x)||!LogicalScalar.TryFromDouble(value.y,out LogicalScalar y)||!LogicalScalar.TryFromDouble(value.z,out LogicalScalar z)){return false;}
            result=new LogicalVector3(in x,in y,in z);
            return true;
        }

        public static bool TryToDouble3(in LogicalVector3 value,out double3 result){
            result=default;
            if(!value.X.TryToDouble(out double x)||!value.Y.TryToDouble(out double y)||!value.Z.TryToDouble(out double z)){return false;}
            result=new double3(x,y,z);
            return true;
        }

        public static bool TrySetPosition(LogicalTransform target,double3 position){
            if(!TryFromDouble3(position,out LogicalVector3 logical)){return false;}
            target.LocalPosition=logical;
            return true;
        }

        public static bool TrySetUniformScale(LogicalTransform target,double scale){
            if(!LogicalScalar.TryFromDouble(scale,out LogicalScalar s)){return false;}
            target.LocalScale=new LogicalVector3(in s,in s,in s);
            return true;
        }

        public static bool TryReadPosition(LogicalTransform source,out double3 position){
            return TryToDouble3(source.LocalPosition,out position);
        }

        /// <summary>yaw・pitch（度。pitch は水平から下向きが正）から前方。yaw 0 が +Z、yaw 90 が +X。</summary>
        public static double3 Forward(double yawDegrees,double pitchDegrees){
            double y=yawDegrees*math.PI_DBL/180.0,p=pitchDegrees*math.PI_DBL/180.0;
            return new double3(math.sin(y)*math.cos(p),-math.sin(p),math.cos(y)*math.cos(p));
        }

        /// <summary>yaw の右（水平）。</summary>
        public static double3 Right(double yawDegrees){
            double y=yawDegrees*math.PI_DBL/180.0;
            return new double3(math.cos(y),0,-math.sin(y));
        }

        public static UnityEngine.Quaternion LookRotation(double3 forward){
            return UnityEngine.Quaternion.LookRotation(new UnityEngine.Vector3((float)forward.x,(float)forward.y,(float)forward.z),UnityEngine.Vector3.up);
        }

        public static bool TrySetRotation(LogicalTransform target,UnityEngine.Quaternion rotation){
            if(!LogicalQuaternion.TryFromFloat4(rotation.x,rotation.y,rotation.z,rotation.w,out LogicalQuaternion logical)){return false;}
            target.LocalRotation=logical;
            return true;
        }
    }

    /// <summary>
    /// サッカーボールを「視点」に置く仕組み: ボールの中心を、視点（カメラの Logical 位置）から前方へ <see cref="Distance"/> の点に置く。
    /// 計算は倍精度で、Logical へは固定小数点で書く。距離を視点に合わせて変えれば、ボールは常に視野の中心にあり、
    /// 接触点へテレポートするときは「視点からの距離 = 接触点までの距離」にすると、ボールの中心が接触点に来る。
    /// </summary>
    public sealed class ViewpointBall{
        /// <summary>視点からボールの中心までの距離（m）。</summary>
        public double Distance{get;set;}=0.5;

        public const double MinimumDistance=0.0;
        public const double MaximumDistance=1e6;

        public double3 CenterFor(double3 viewpoint,double3 forward)=>viewpoint+forward*this.Distance;

        /// <summary>距離を倍率で変え、範囲に収める。</summary>
        public void Scale(double factor){
            this.Distance=math.clamp(this.Distance*factor,1e-3,MaximumDistance);
        }

        /// <summary>ボールを視点の前方へ置く。Logical にできなければ false（ボールは動かさない）。</summary>
        public bool Apply(LogicalTransform ball,double3 viewpoint,double3 forward){
            return DemoLogical.TrySetPosition(ball,this.CenterFor(viewpoint,forward));
        }
    }
}
