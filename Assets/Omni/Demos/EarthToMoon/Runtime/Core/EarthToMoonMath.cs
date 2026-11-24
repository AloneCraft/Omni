using System;
using Omni.Celestial;
using UnityEngine;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoon専用の検査付きLogical演算。旧EarthToMoonMathと同じ規約で、浮動小数は入力増分・Mesh・無次元方向の境界だけに使います。</summary>
    public static class EarthToMoonMath{
        private static bool s_Ready;
        private static L.Scalar s_MoonRadius,s_EarthRadius,s_Distance;
        public static L.Scalar MoonRadius{get{Initialize();return s_MoonRadius;}}
        public static L.Scalar EarthRadius{get{Initialize();return s_EarthRadius;}}
        public static L.Scalar Distance{get{Initialize();return s_Distance;}}
        public static L.Vector3 MoonCenter=>new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,Distance);
        internal static CelestialCatalogSnapshot ReadCatalog(){
#if UNITY_EDITOR
            if(!Application.isPlaying){
                return CelestialCatalogRuntime.GetSnapshotOrThrow(global::Omni.Demos.Celestial.DemoCelestialCatalog.LoadForEditor());
            }
#endif
            var director=UnityEngine.Object.FindAnyObjectByType<EarthToMoonDirector>(FindObjectsInactive.Include);
            var asset=director!=null?director.CelestialCatalog:null;
#if UNITY_EDITOR
            if(asset==null){asset=global::Omni.Demos.Celestial.DemoCelestialCatalog.LoadForEditor();}
#endif
            return CelestialCatalogRuntime.GetSnapshotOrThrow(asset);
        }

        private static void Initialize(){
            if(s_Ready){return;}
            CelestialCatalogSnapshot c=ReadCatalog();
            if(!c.TryGet("Earth",out CelestialBodySnapshot e)||!c.TryGet("Moon",out CelestialBodySnapshot m)||
                !e.Physical.TryGetRadiusMeters(out s_EarthRadius)||!m.Physical.TryGetRadiusMeters(out s_MoonRadius)){
                throw new InvalidOperationException("地球と月の共有カタログが不正です。");
            }
            s_Distance=m.Orbit.SemiMajorAxisMeters;s_Ready=true;
        }
        public static L.Scalar Number(double n){if(!EarthToMoonScalarConversion.TryFromDouble(n,out L.Scalar r)){throw new ArithmeticException("Logical変換失敗");}return r;}
        public static L.Scalar Text(string n)=>L.ScalarField.FromString(n);
        public static L.Vector3 Vector(string x,string y,string z)=>new L.Vector3(Text(x),Text(y),Text(z));
        public static L.Vector3 Local(double x,double y,double z)=>new L.Vector3(Number(x),Number(y),Number(z));
        public static double Read(L.Scalar n){if(!EarthToMoonScalarConversion.TryToDouble(n,out double v)){throw new ArithmeticException("表示境界変換失敗");}return v;}
        public static L.Vector3 Add(L.Vector3 a,L.Vector3 b){if(!L.Vector3.TryAdd(a,b,out L.Vector3 r)){throw new ArithmeticException("位置加算失敗");}return r;}
        public static L.Vector3 Subtract(L.Vector3 a,L.Vector3 b){if(!L.Vector3.TrySubtract(a,b,out L.Vector3 r)){throw new ArithmeticException("位置差分失敗");}return r;}
        public static L.Vector3 Scale(L.Vector3 a,L.Scalar s){if(!L.Vector3.TryScale(a,s,out L.Vector3 r)){throw new ArithmeticException("距離積失敗");}return r;}
        public static L.Vector3 Lerp(L.Vector3 a,L.Vector3 b,L.Scalar t){if(!L.Vector3.TryLerp(a,b,t,out L.Vector3 r)){throw new ArithmeticException("補間失敗");}return r;}
        public static double Length(L.Vector3 v){if(!L.Vector3.TryLength(v,out L.Scalar n)){throw new ArithmeticException("長さ計算失敗");}return Read(n);}
        public static L.Quaternion Rotation(Q q){if(!L.Quaternion.TryFromFloat4(q.x,q.y,q.z,q.w,out L.Quaternion r)){throw new ArithmeticException("回転変換失敗");}return r;}
        public static Q UnityRotation(L.Quaternion q){
            if(!L.Quaternion.TryRotate(q,Local(0,0,1),out L.Vector3 f)||!L.Quaternion.TryRotate(q,Local(0,1,0),out L.Vector3 u)){throw new ArithmeticException("回転読取失敗");}
            return Q.LookRotation(new V((float)Read(f.X),(float)Read(f.Y),(float)Read(f.Z)),new V((float)Read(u.X),(float)Read(u.Y),(float)Read(u.Z)));
        }
        public static L.Quaternion Look(L.Vector3 delta){
            if(!L.Vector3.TryNormalize(delta,out L.Vector3 n)){return L.Quaternion.Identity;}
            V direction=new V((float)Read(n.X),(float)Read(n.Y),(float)Read(n.Z));
            V up=V.up;if(Mathf.Abs(V.Dot(direction,up))>0.995f){up=V.forward;}
            return Rotation(Q.LookRotation(direction,up));
        }
        /// <summary>親空間の差分を、指定した親Logical Transformのローカル座標(メートル)へ変換します。表示境界の方向・距離計算用です。</summary>
        public static bool TryToLocal(L.Vector3 position,L.Transform frame,out double x,out double y,out double z){
            x=0;y=0;z=0;
            if(frame==null){return false;}
            L.Vector3 delta=Subtract(position,frame.LocalPosition);
            if(!L.Quaternion.TryConjugate(frame.LocalRotation,out L.Quaternion inverse)||!L.Quaternion.TryRotate(inverse,delta,out L.Vector3 local)){return false;}
            x=Read(local.X);y=Read(local.Y);z=Read(local.Z);return true;
        }
    }
}
