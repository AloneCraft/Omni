using System;
using Omni.Celestial;
using UnityEngine;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoon の月側演出設定。外観Prefabとは独立した秒・Logicalメートルの経路を保持します。</summary>
    public sealed class EarthToMoonDefinition:ScriptableObject{
        [Serializable]
        public sealed class Shot{
            public double Time;
            public string X="0",Y="0",Z="0";
            public string LookX="0",LookY="0",LookZ="0";
            public string Title="",Caption="";
        }

        [SerializeField]private Shot[] m_Shots=Array.Empty<Shot>();
        [SerializeField]private double m_Duration=85;
        [SerializeField]private bool m_Journey,m_LunarPreview;
        public bool Journey=>this.m_Journey;
        public bool LunarPreview=>this.m_LunarPreview;
        public double EarthAnchorLatitude=>EarthToMoonRideModel.EarthLatitude;
        public double EarthAnchorLongitude=>EarthToMoonRideModel.EarthLongitude;
        public double MoonAnchorLatitude=>EarthToMoonRideModel.MoonLatitude;
        public double MoonAnchorLongitude=>EarthToMoonRideModel.MoonLongitude;
        public double PassengerEyeHeight=>EarthToMoonRideModel.EyeHeight;
        public double EarthDockAltitude=>EarthToMoonTetherModel.EarthStationAltitude;
        public double MoonDockAltitude=>EarthToMoonRideModel.MoonStationHeight;
        public double MainTime(double seconds){if(this.m_LunarPreview){return 265+Math.Clamp(seconds/85,0,1)*95;}return seconds;}
        /// <summary>承認済み本編または同じ月側経路を使う確認区間を設定します。</summary>
        public void ConfigureJourney(bool lunarPreview){
            this.m_Journey=true;this.m_LunarPreview=lunarPreview;this.m_Duration=360;
            int first=0;if(lunarPreview){this.m_Duration=85;first=6;}
            this.m_Shots=new Shot[EarthToMoonRideModel.ChapterTimes.Length-first];
            for(int i=first;i<EarthToMoonRideModel.ChapterTimes.Length;i++){
                double t=EarthToMoonRideModel.ChapterTimes[i];if(lunarPreview){t=(t-265)*85/95;}
                this.m_Shots[i-first]=new Shot{Time=t,Title=EarthToMoonRideModel.Titles[i],Caption=EarthToMoonRideModel.Captions[i]};
            }
        }
        public Shot[] Shots=>this.m_Shots;
        public double Duration=>this.m_Duration;

        /// <summary>Builderから確定した経路を設定します。位置は月北極表面を原点とする文字列メートルです。</summary>
        public void Configure(Shot[] shots,double duration){this.m_Shots=shots;this.m_Duration=duration;}

        /// <summary>任意時刻の姿勢を純粋計算します。絶対位置はfloatへ変換しません。</summary>
        public void Sample(double time,out L.Position3 position,out L.Quaternion rotation){
            if(this.m_Journey){
                EarthToMoonRideModel.Frame frame=EarthToMoonRideModel.Evaluate(this.MainTime(time));
                position=new L.Position3(frame.Camera.Position);rotation=EarthToMoonMath.Rotation(frame.Camera.Rotation);return;
            }
            int index=this.IndexAt(time);
            Shot a=this.m_Shots[index];
            Shot b=this.m_Shots[Math.Min(index+1,this.m_Shots.Length-1)];
            double t=0;
            if(b.Time>a.Time){t=System.Math.Clamp((time-a.Time)/(b.Time-a.Time),0,1);}
            double eased=t*t*t*(t*(t*6-15)+10);
            L.Scalar f=EarthToMoonMath.Number(eased);
            L.Vector3 eye=EarthToMoonMath.Lerp(ParseEye(a),ParseEye(b),f);
            L.Vector3 look=EarthToMoonMath.Lerp(ParseLook(a),ParseLook(b),f);
            position=new L.Position3(EarthToMoonMath.Add(EarthToMoonMath.SurfaceOrigin,eye));
            rotation=EarthToMoonMath.Look(EarthToMoonMath.Subtract(look,eye));
        }

        public int IndexAt(double time){
            int index=0;
            for(int i=1;i<this.m_Shots.Length;i++){if(time>=this.m_Shots[i].Time){index=i;}else{break;}}
            return index;
        }
        private static L.Vector3 ParseEye(Shot s)=>EarthToMoonMath.Vector(s.X,s.Y,s.Z);
        private static L.Vector3 ParseLook(Shot s)=>EarthToMoonMath.Vector(s.LookX,s.LookY,s.LookZ);
    }

    /// <summary>EarthToMoon専用の検査付きLogical演算。浮動小数は入力増分・Mesh・無次元方向の境界だけに使います。</summary>
    public static class EarthToMoonMath{
        private static bool s_Ready;
        private static L.Scalar s_MoonRadius,s_EarthRadius,s_Distance;
        public static L.Scalar MoonRadius{get{Initialize();return s_MoonRadius;}}
        public static L.Scalar EarthRadius{get{Initialize();return s_EarthRadius;}}
        public static L.Scalar Distance{get{Initialize();return s_Distance;}}
        public static L.Vector3 MoonCenter=>new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,Distance);
        public static L.Vector3 SurfaceOrigin=>new L.Vector3(L.Scalar.Zero,MoonRadius,Distance);
        private static void Initialize(){
            if(s_Ready){return;}
            CelestialCatalogSnapshot c=CelestialCatalogRuntime.GetSnapshotOrThrow();
            if(!c.TryGet("Earth",out CelestialBodySnapshot e)||!c.TryGet("Moon",out CelestialBodySnapshot m)||
                !e.Physical.TryGetRadiusMeters(out s_EarthRadius)||!m.Physical.TryGetRadiusMeters(out s_MoonRadius)){
                throw new InvalidOperationException("地球と月の共有カタログが不正です。");
            }
            s_Distance=m.Orbit.SemiMajorAxisMeters;s_Ready=true;
        }
        public static L.Scalar Number(double n){if(!L.Scalar.TryFromDouble(n,out L.Scalar r)){throw new ArithmeticException("Logical変換失敗");}return r;}
        public static L.Scalar Text(string n)=>L.ScalarField.FromString(n);
        public static L.Vector3 Vector(string x,string y,string z)=>new L.Vector3(Text(x),Text(y),Text(z));
        public static L.Vector3 Local(double x,double y,double z)=>new L.Vector3(Number(x),Number(y),Number(z));
        public static double Read(L.Scalar n){if(!n.TryToDouble(out double v)){throw new ArithmeticException("表示境界変換失敗");}return v;}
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
        /// <summary>仮月面の高さ。北極接平面上のメートルを受け取り、実測地形とは区別します。</summary>
        public static double TerrainHeight(double x,double z){
            double d=System.Math.Sqrt((x-180)*(x-180)+(z-200)*(z-200));
            double bowl=-22*System.Math.Exp(-d*d/(95*95));
            double rim=10*System.Math.Exp(-System.Math.Pow((d-130)/22,2));
            double detail=0.7*System.Math.Sin(x*0.025)*System.Math.Sin(z*0.023);
            double fade=System.Math.Clamp(1-System.Math.Max(System.Math.Abs(x),System.Math.Abs(z))/2500,0,1);
            return (bowl+rim+detail)*fade;
        }
    }
}
