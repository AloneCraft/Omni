using System;
using L=Omni.Logical;

namespace Omni.Moon{
    /// <summary>
    /// 月の部品が使う Logical の座標の変換(表示の境界の方向・距離の計算用)。巨大な絶対座標は Logical のまま引き、差分だけを double にします。
    /// </summary>
    public static class MoonLogical{
        /// <summary>メートルの double を Logical の値にします(変換できなければ例外)。</summary>
        public static L.Scalar Number(double value){
            if(!L.Scalar.TryFromDouble(value,out L.Scalar result)){throw new ArithmeticException("Logical の値へ変換できません: "+value);}
            return result;
        }
        /// <summary>Logical の値を double(メートル)にします(変換できなければ例外)。</summary>
        public static double Read(L.Scalar value){
            if(!value.TryToDouble(out double result)){throw new ArithmeticException("Logical の値を double へ変換できません。");}
            return result;
        }
        /// <summary>メートルの座標から Logical の位置を作ります。</summary>
        public static L.Vector3 Local(double x,double y,double z)=>new L.Vector3(Number(x),Number(y),Number(z));
        /// <summary>Logical の回転を Unity の回転(float)にします(向きだけの表示の境界用)。</summary>
        public static UnityEngine.Quaternion UnityRotation(L.Quaternion rotation){
            if(!L.Quaternion.TryRotate(rotation,Local(0,0,1),out L.Vector3 forward)||!L.Quaternion.TryRotate(rotation,Local(0,1,0),out L.Vector3 up)){throw new ArithmeticException("回転を読めません。");}
            return UnityEngine.Quaternion.LookRotation(new UnityEngine.Vector3((float)Read(forward.X),(float)Read(forward.Y),(float)Read(forward.Z)),
                new UnityEngine.Vector3((float)Read(up.X),(float)Read(up.Y),(float)Read(up.Z)));
        }
        /// <summary>親空間の位置を、指定した Logical Transform のローカル座標(メートル)へ変換します。</summary>
        public static bool TryToLocal(L.Vector3 position,L.Transform frame,out double x,out double y,out double z){
            x=0;y=0;z=0;
            if(frame==null){return false;}
            if(!L.Vector3.TrySubtract(position,frame.LocalPosition,out L.Vector3 delta)){return false;}
            if(!L.Quaternion.TryConjugate(frame.LocalRotation,out L.Quaternion inverse)||!L.Quaternion.TryRotate(inverse,delta,out L.Vector3 local)){return false;}
            x=Read(local.X);y=Read(local.Y);z=Read(local.Z);return true;
        }
    }
}
