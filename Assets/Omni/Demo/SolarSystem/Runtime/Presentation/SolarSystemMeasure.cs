using System;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem{
    /// <summary>2 つの天体の間の計測結果。距離はメートル、光の到達時間は秒。</summary>
    public readonly struct SolarMeasurement{
        public readonly SolarBody A,B;
        /// <summary>中心どうしの距離。</summary>
        public readonly double CenterDistanceMeters;
        /// <summary>表面どうしの最短距離（赤道半径の球とみなし、重なれば 0）。</summary>
        public readonly double SurfaceDistanceMeters;
        /// <summary>光が中心から中心へ進むのにかかる時間。</summary>
        public readonly double LightSeconds;
        public SolarMeasurement(SolarBody a,SolarBody b,double center,double surface,double lightSeconds){
            this.A=a;this.B=b;this.CenterDistanceMeters=center;this.SurfaceDistanceMeters=surface;this.LightSeconds=lightSeconds;
        }
    }

    /// <summary>
    /// 2 天体の計測（中心の距離・表面の距離・光の到達時間）と、その線分の画面への投影。距離は Logical の差を取ってから倍精度にします。
    /// 投影は近接面で切り、画面の矩形で切った線分を返します（天体がカメラの後ろにあっても、手前の端点から描ける）。画素は左上原点・y 下向き。
    /// </summary>
    public static class SolarSystemMeasure{
        /// <summary>真空中の光速（m/s、SI の定義値）。</summary>
        public const double SpeedOfLight=299792458.0;
        /// <summary>投影で端点を切る近接面（視線方向の距離、メートル）。</summary>
        public const double NearPlaneMeters=1.0;

        public static SolarMeasurement Compute(SolarSystemCameraController.IBodyState bodies,SolarBody a,SolarBody b){
            if(bodies==null){throw new ArgumentNullException(nameof(bodies));}
            double center=SolarSystemMath.Difference(bodies.Position(b),bodies.Position(a)).Length;
            double surface=Math.Max(0,center-bodies.Radius(a)-bodies.Radius(b));
            return new SolarMeasurement(a,b,center,surface,center/SpeedOfLight);
        }

        /// <summary>
        /// A と B の表面どうしを結ぶ線分（中心を結ぶ線上の、A の表面の点と B の表面の点）の画面上の端点。見えなければ false。
        /// 表面が重なる（距離 0）ときは中心どうしを結びます。
        /// </summary>
        public static bool ProjectSegment(L.Vector3 cameraPosition,Q cameraRotation,float verticalFovDegrees,float pixelWidth,float pixelHeight,
            SolarSystemCameraController.IBodyState bodies,SolarBody a,SolarBody b,out Vector2 start,out Vector2 end){
            Double3 fromCamera=SolarSystemMath.Difference(bodies.Position(a),cameraPosition);
            Double3 toB=SolarSystemMath.Difference(bodies.Position(b),bodies.Position(a));
            double length=toB.Length;
            Double3 pa=fromCamera,pb=fromCamera+toB;
            if(length>bodies.Radius(a)+bodies.Radius(b)){
                Double3 direction=toB*(1/length);
                pa=fromCamera+direction*bodies.Radius(a);
                pb=fromCamera+toB-direction*bodies.Radius(b);
            }
            return ProjectWorldSegment(cameraRotation,verticalFovDegrees,pixelWidth,pixelHeight,pa,pb,out start,out end);
        }

        /// <summary>カメラからの相対位置（Unity 軸、メートル）で与えた 2 点の線分を、近接面と画面の矩形で切って画素へ投影します。</summary>
        public static bool ProjectWorldSegment(Q cameraRotation,float verticalFovDegrees,float pixelWidth,float pixelHeight,
            Double3 a,Double3 b,out Vector2 start,out Vector2 end){
            start=end=default;
            Q inverse=Q.Inverse(cameraRotation);
            Double3 va=SolarSystemMath.ToDouble3(inverse*SolarSystemMath.ToVector3(a.Normalized))*a.Length;
            Double3 vb=SolarSystemMath.ToDouble3(inverse*SolarSystemMath.ToVector3(b.Normalized))*b.Length;
            // 近接面（z = NearPlaneMeters）より手前の部分だけを残す。
            bool aBehind=va.Z<NearPlaneMeters,bBehind=vb.Z<NearPlaneMeters;
            if(aBehind&&bBehind){return false;}
            if(aBehind){va=Lerp(va,vb,(NearPlaneMeters-va.Z)/(vb.Z-va.Z));}
            else if(bBehind){vb=Lerp(vb,va,(NearPlaneMeters-vb.Z)/(va.Z-vb.Z));}
            double tanHalf=Math.Tan(verticalFovDegrees*Math.PI/360.0);
            double aspect=pixelWidth/Math.Max(1.0,pixelHeight);
            Vector2 Project(Double3 v){
                double ndcX=v.X/v.Z/(tanHalf*aspect),ndcY=v.Y/v.Z/tanHalf;
                return new Vector2((float)((ndcX*0.5+0.5)*pixelWidth),(float)((0.5-ndcY*0.5)*pixelHeight));
            }
            start=Project(va);end=Project(vb);
            // 画素が float の範囲を超えないよう、描く前に画面の少し外側の矩形で切る。
            return SolarSystemOrbitProjection.Clip(ref start,ref end,-pixelWidth,-pixelHeight,pixelWidth*2,pixelHeight*2);
        }

        private static Double3 Lerp(Double3 a,Double3 b,double t)=>a+(b-a)*t;

        /// <summary>距離の表示（km・百万 km・au・光年の使い分けは HUD の FormatDistance に合わせて呼び出し側で行う）。光の到達時間の表示: 秒・分・時間・日。</summary>
        public static string FormatLightTime(double seconds,Func<string,string> unit){
            if(seconds<1){return (seconds*1000).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)+" "+unit("ms");}
            if(seconds<60){return seconds.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+" "+unit("s");}
            if(seconds<3600){return (seconds/60).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+" "+unit("min");}
            if(seconds<86400){return (seconds/3600).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+" "+unit("h");}
            return (seconds/86400).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+" "+unit("d");
        }
    }
}
