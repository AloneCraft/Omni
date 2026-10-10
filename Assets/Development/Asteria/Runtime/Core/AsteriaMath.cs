using System;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 倍精度と Logical の値の受け渡し（Asteria の配置計算から天体・区画・カメラの Logical 姿勢へ移す境界だけで使う）。
    /// デモどうしはコードを共有しないため、EarthToMoonMath と同じ規約の複製です。
    /// </summary>
    public static class AsteriaMath{
        /// <summary>倍精度 → Logical の Scalar（最近接偶数で丸め、非有限・範囲外は例外）。</summary>
        public static L.Scalar Number(double value){
            if(!AsteriaScalarConversion.TryFromDouble(value,out L.Scalar result)){throw new ArithmeticException($"Logical へ変換できません: {value}");}
            return result;
        }

        /// <summary>Logical の Scalar → 倍精度。</summary>
        public static double Read(L.Scalar value){
            if(!AsteriaScalarConversion.TryToDouble(value,out double result)){throw new ArithmeticException("倍精度へ変換できません。");}
            return result;
        }

        /// <summary>倍精度の 3 成分 → Logical のベクトル。</summary>
        public static L.Vector3 Vector(double x,double y,double z)=>new L.Vector3(Number(x),Number(y),Number(z));

        /// <summary>倍精度の四元数（正規化します）→ Logical の回転。</summary>
        public static L.Quaternion Rotation(double x,double y,double z,double w){
            double length=Math.Sqrt(x*x+y*y+z*z+w*w);
            if(!(length>0)){throw new ArithmeticException("回転が零です。");}
            x/=length;y/=length;z/=length;w/=length;
            if(!AsteriaScalarConversion.TryRotationFromDouble(x,out L.RotationScalar rx)||!AsteriaScalarConversion.TryRotationFromDouble(y,out L.RotationScalar ry)||
               !AsteriaScalarConversion.TryRotationFromDouble(z,out L.RotationScalar rz)||!AsteriaScalarConversion.TryRotationFromDouble(w,out L.RotationScalar rw)){
                throw new ArithmeticException("回転の Logical 変換に失敗しました。");
            }
            return new L.Quaternion(rx,ry,rz,rw);
        }

        /// <summary>Unity の四元数 → Logical の回転。</summary>
        public static L.Quaternion Rotation(UnityEngine.Quaternion q)=>Rotation(q.x,q.y,q.z,q.w);

        /// <summary>
        /// Unity の Camera の Logical の視点を求めます（Scene View の仮想視点、次に Transform の Logical 姿勢の順。RadialGlobalRenderSystem と同じ順序）。
        /// </summary>
        public static bool TryGetEye(UnityEngine.Camera camera,out L.Position3 eye){
            eye=default;
            var provider=RadialGlobalRenderSystem.SceneViewContextProvider;
            if(provider!=null){
                L.SceneViewRenderContext logical=provider(camera);
                if(logical.IsActive&&logical.TryGetCameraPosition(camera.transform,out eye)){return true;}
            }
            return L.RenderPose.TryResolve(camera.transform,out L.RenderPose pose)&&pose.TryGetPosition(out eye);
        }

        /// <summary>Transform の Logical の世界位置。</summary>
        public static bool TryGetWorldPosition(UnityEngine.Transform transform,out L.Position3 position){
            position=default;
            return L.RenderPose.TryResolve(transform,out L.RenderPose pose)&&pose.TryGetPosition(out position);
        }

        /// <summary>2 点の差（a − b）を倍精度で。</summary>
        public static bool TryDifference(L.Position3 a,L.Position3 b,out double x,out double y,out double z){
            x=y=z=0;
            if(!L.Position3.TryDifference(a,b,out L.Vector3 d)){return false;}
            x=Read(d.X);y=Read(d.Y);z=Read(d.Z);
            return true;
        }
    }
}
