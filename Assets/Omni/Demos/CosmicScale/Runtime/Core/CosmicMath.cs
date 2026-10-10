using System;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;
using V=UnityEngine.Vector3;

namespace Omni.CosmicScale{
    /// <summary>倍精度の3次元ベクトル。Logical で差を取った後の方向・距離と、配置計算の局所的な差分だけに使います。</summary>
    public readonly struct CosmicVector{
        public readonly double X,Y,Z;
        public CosmicVector(double x,double y,double z){this.X=x;this.Y=y;this.Z=z;}
        public static readonly CosmicVector Zero=new CosmicVector(0,0,0);
        public double Length=>Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
        public CosmicVector Normalized{get{double l=this.Length;return l>0?this/l:Zero;}}
        public static CosmicVector operator+(CosmicVector a,CosmicVector b)=>new CosmicVector(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static CosmicVector operator-(CosmicVector a,CosmicVector b)=>new CosmicVector(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static CosmicVector operator-(CosmicVector a)=>new CosmicVector(-a.X,-a.Y,-a.Z);
        public static CosmicVector operator*(CosmicVector a,double s)=>new CosmicVector(a.X*s,a.Y*s,a.Z*s);
        public static CosmicVector operator/(CosmicVector a,double s)=>new CosmicVector(a.X/s,a.Y/s,a.Z/s);
        public static double Dot(CosmicVector a,CosmicVector b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        public static CosmicVector Cross(CosmicVector a,CosmicVector b)=>new CosmicVector(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        /// <summary>Unity の回転を倍精度ベクトルへ掛けます（表示境界の方向計算用。float の回転で十分な精度の用途だけ）。</summary>
        public static CosmicVector Rotate(Q rotation,CosmicVector value){
            // 四元数の回転 v' = v + 2w(q×v) + 2q×(q×v) を倍精度で計算します。
            var q=new CosmicVector(rotation.x,rotation.y,rotation.z);double w=rotation.w;
            CosmicVector t=Cross(q,value)*2;
            return value+t*w+Cross(q,t);
        }
        public V ToVector3()=>new V((float)this.X,(float)this.Y,(float)this.Z);
        public override string ToString()=>FormattableString.Invariant($"({this.X:R}, {this.Y:R}, {this.Z:R})");
    }

    /// <summary>
    /// CosmicScale デモの検査付き Logical 演算。天体とカメラの位置は Logical（メートル）が正本で、倍精度は差分を取った後の方向と距離・
    /// 表示境界・局所的な配置の差分だけに使います。変換に失敗したら例外にします（Fail Closed）。
    /// </summary>
    public static class CosmicMath{
        public static L.Scalar Number(double value){
            if(!CosmicScalarConversion.TryFromDouble(value,out L.Scalar result)){throw new ArithmeticException("Logical 変換に失敗しました: "+value.ToString("R",System.Globalization.CultureInfo.InvariantCulture));}
            return result;
        }
        /// <summary>Logical の最小の刻み（2^-96 m ≈ 1.26×10^-29 m。Q95.96）。</summary>
        public const double Resolution=1.0/79228162514264337593543950336.0;
        /// <summary>正の間隔を Logical の刻みの倍数へ切り上げます（原子の大きさの並びで、丸めて物体どうしが接したり重なったりしないように）。
        /// 1e6 m 以上は相対誤差が 1e-16 のため、そのまま返します。</summary>
        public static double CeilToResolution(double value)=>value>=1e6?value:Math.Ceiling(value/Resolution)*Resolution;
        /// <summary>十進文字列（指数表記可）を浮動小数点を経由せずに Logical へ読みます。</summary>
        public static L.Scalar Parse(string text){
            if(!L.Scalar.TryParse(text,out L.Scalar result)){throw new FormatException("Logical の十進数として読めません: "+text);}
            return result;
        }
        public static double Read(L.Scalar value){CosmicScalarConversion.TryToDouble(value,out double result);return result;}
        public static L.Vector3 Vector(CosmicVector value)=>new L.Vector3(Number(value.X),Number(value.Y),Number(value.Z));
        public static CosmicVector Read(L.Vector3 value)=>new CosmicVector(Read(value.X),Read(value.Y),Read(value.Z));
        public static L.Vector3 Add(L.Vector3 a,L.Vector3 b){if(!L.Vector3.TryAdd(a,b,out L.Vector3 r)){throw new ArithmeticException("Logical 位置の加算に失敗しました。");}return r;}
        public static L.Vector3 Subtract(L.Vector3 a,L.Vector3 b){if(!L.Vector3.TrySubtract(a,b,out L.Vector3 r)){throw new ArithmeticException("Logical 位置の差分に失敗しました。");}return r;}
        /// <summary>a − b を Logical で求めてから倍精度にします（巨大な絶対座標を先に狭めないため）。</summary>
        public static CosmicVector Difference(L.Vector3 a,L.Vector3 b)=>Read(Subtract(a,b));
        /// <summary>Logical の位置へ倍精度の局所的な差分を足します（差分は位置そのものより十分小さい前提）。</summary>
        public static L.Vector3 Offset(L.Vector3 position,CosmicVector delta)=>Add(position,Vector(delta));

        public static L.Quaternion Rotation(Q rotation)=>Rotation(rotation.x,rotation.y,rotation.z,rotation.w);
        public static L.Quaternion Rotation(double x,double y,double z,double w){
            double length=Math.Sqrt(x*x+y*y+z*z+w*w);
            if(!(length>0)){throw new ArithmeticException("回転が零です。");}
            x/=length;y/=length;z/=length;w/=length;
            if(!CosmicScalarConversion.TryRotationFromDouble(x,out L.RotationScalar rx)||!CosmicScalarConversion.TryRotationFromDouble(y,out L.RotationScalar ry)||
               !CosmicScalarConversion.TryRotationFromDouble(z,out L.RotationScalar rz)||!CosmicScalarConversion.TryRotationFromDouble(w,out L.RotationScalar rw)){
                throw new ArithmeticException("回転の Logical 変換に失敗しました。");
            }
            return new L.Quaternion(rx,ry,rz,rw);
        }
        public static double SmoothStep(double edge0,double edge1,double x){
            double t=Math.Clamp((x-edge0)/(edge1-edge0),0,1);
            return t*t*(3-2*t);
        }
        public static double Lerp(double a,double b,double t)=>a+(b-a)*t;
    }
}
