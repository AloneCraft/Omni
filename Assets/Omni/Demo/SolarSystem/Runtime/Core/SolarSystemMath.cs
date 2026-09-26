using System;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;
using V=UnityEngine.Vector3;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem デモの検査付き Logical 演算。天体とカメラの位置は Logical（メートル）が正本で、倍精度は暦の評価・
    /// 差分を取った後の方向と距離・表示境界だけに使います。変換に失敗したら例外にします（Fail Closed）。
    /// </summary>
    public static class SolarSystemMath{
        public static L.Scalar Number(double value){
            if(!SolarSystemScalarConversion.TryFromDouble(value,out L.Scalar result)){throw new ArithmeticException("Logical 変換に失敗しました: "+value.ToString("R",System.Globalization.CultureInfo.InvariantCulture));}
            return result;
        }
        public static double Read(L.Scalar value){SolarSystemScalarConversion.TryToDouble(value,out double result);return result;}
        public static L.Vector3 Vector(Double3 value)=>new L.Vector3(Number(value.X),Number(value.Y),Number(value.Z));
        public static L.Vector3 Vector(double x,double y,double z)=>new L.Vector3(Number(x),Number(y),Number(z));
        public static Double3 Read(L.Vector3 value)=>new Double3(Read(value.X),Read(value.Y),Read(value.Z));
        public static L.Vector3 Add(L.Vector3 a,L.Vector3 b){if(!L.Vector3.TryAdd(a,b,out L.Vector3 r)){throw new ArithmeticException("Logical 位置の加算に失敗しました。");}return r;}
        public static L.Vector3 Subtract(L.Vector3 a,L.Vector3 b){if(!L.Vector3.TrySubtract(a,b,out L.Vector3 r)){throw new ArithmeticException("Logical 位置の差分に失敗しました。");}return r;}
        /// <summary>a − b を Logical で求めてから倍精度にします（巨大な絶対座標を先に狭めないため）。</summary>
        public static Double3 Difference(L.Vector3 a,L.Vector3 b)=>Read(Subtract(a,b));

        /// <summary>倍精度の回転行列（Unity 座標）から Logical 四元数を作ります。成分は float を経由せず小数126bit へ丸めます。</summary>
        public static L.Quaternion Rotation(Matrix3 rotation){
            rotation.ToQuaternion(out double x,out double y,out double z,out double w);
            return Rotation(x,y,z,w);
        }
        public static L.Quaternion Rotation(Q rotation)=>Rotation(rotation.x,rotation.y,rotation.z,rotation.w);
        public static L.Quaternion Rotation(double x,double y,double z,double w){
            if(!SolarSystemScalarConversion.TryRotationFromDouble(x,out L.RotationScalar rx)||!SolarSystemScalarConversion.TryRotationFromDouble(y,out L.RotationScalar ry)||
               !SolarSystemScalarConversion.TryRotationFromDouble(z,out L.RotationScalar rz)||!SolarSystemScalarConversion.TryRotationFromDouble(w,out L.RotationScalar rw)){
                throw new ArithmeticException("回転の Logical 変換に失敗しました。");
            }
            return new L.Quaternion(rx,ry,rz,rw);
        }
        /// <summary>Logical 四元数を Unity の回転へ読みます（カメラの向きなど表示境界用）。</summary>
        public static Q UnityRotation(L.Quaternion rotation){
            if(!rotation.TryToFloat4(out float x,out float y,out float z,out float w)){throw new ArithmeticException("回転の読み取りに失敗しました。");}
            return new Q(x,y,z,w);
        }
        public static V ToVector3(Double3 value)=>new V((float)value.X,(float)value.Y,(float)value.Z);
        public static Double3 ToDouble3(V value)=>new Double3(value.x,value.y,value.z);
        /// <summary>方向の球面線形補間（単位ベクトル、t は 0..1）。</summary>
        public static Double3 Slerp(Double3 a,Double3 b,double t){
            double dot=Math.Clamp(Double3.Dot(a,b),-1,1);
            double angle=Math.Acos(dot);
            if(angle<1e-9){return a;}
            if(Math.PI-angle<1e-6){
                // 真反対は補間面が一意に決まらないので、a に直交する任意の軸を経由します。
                Double3 axis=Math.Abs(a.Y)<0.9?Double3.Cross(a,new Double3(0,1,0)).Normalized:Double3.Cross(a,new Double3(1,0,0)).Normalized;
                return (a*Math.Cos(angle*t)+axis*Math.Sin(angle*t)).Normalized;
            }
            double sin=Math.Sin(angle);
            return (a*(Math.Sin((1-t)*angle)/sin)+b*(Math.Sin(t*angle)/sin)).Normalized;
        }
        public static double SmoothStep(double t){t=Math.Clamp(t,0,1);return t*t*(3-2*t);}
    }
}
