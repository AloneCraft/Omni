using System;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem デモの太陽光。Directional Light 1灯を、太陽から「カメラから見て見かけの半径が最大の天体（太陽以外）」へ向けます。
    /// 方向は Logical で差を取ってから倍精度で求めるので、対象天体は位相・影の向きとも正確です。他の天体も同じ向きで照らされる近似ですが、
    /// 実寸では対象以外の天体は画素より小さく（地球と月の組でも方向差は 0.15° 以下）、見た目の差は出ません。
    /// 強さは逆二乗の減衰を露出補正 c で圧縮した I = I₁AU·(1AU/d)^(2(1−c)) です（c=1 で一定、c=0 で物理どおり）。
    /// 点光源は使いません（天文単位の距離で float の Proxy 位置と URP の減衰・カリングを検証していないため）。
    /// </summary>
    public sealed class SolarSystemLighting{
        public const double DefaultExposureCompensation=0.75;
        public const double DefaultIntensityAt1Au=2.0;
        /// <summary>対象を切り替えるのに必要な見かけの半径の比（ちらつき防止）。</summary>
        public const double Hysteresis=1.1;
        /// <summary>対象が変わったときに向きを移し替える時間（実時間の秒）。</summary>
        public const double CrossFadeSeconds=0.3;
        private SolarBody? m_Target;
        private SolarBody m_PreviousTarget;
        private double m_FadeElapsed=CrossFadeSeconds;

        public double ExposureCompensation{get;set;}=DefaultExposureCompensation;
        public double IntensityAt1Au{get;set;}=DefaultIntensityAt1Au;
        /// <summary>null 以外なら、見かけの大きさによらずこの天体を照明の対象にします（近づく・着陸・一覧からの移動で、向かう先の天体に露出を合わせる）。</summary>
        public SolarBody? ForcedTarget{get;set;}
        public SolarBody Target=>this.m_Target??SolarBody.Earth;
        /// <summary>光の進む向き（Unity 座標の単位ベクトル、太陽→対象）。</summary>
        public Double3 Direction{get;private set;}=new Double3(0,0,1);
        public double Intensity{get;private set;}=DefaultIntensityAt1Au;
        /// <summary>対象の太陽からの距離（メートル）。</summary>
        public double TargetDistance{get;private set;}=PlanetEphemeris.AstronomicalUnitMeters;

        /// <summary>見かけの半径が最大の天体を選び、向きと強さを更新します。</summary>
        public void Update(L.Vector3 cameraPosition,SolarSystemCameraController.IBodyState bodies,double realDeltaSeconds){
            SolarBody candidate=this.ForcedTarget??SelectTarget(cameraPosition,bodies,this.m_Target);
            if(this.m_Target.HasValue&&candidate!=this.m_Target.Value){
                this.m_PreviousTarget=this.m_Target.Value;this.m_FadeElapsed=0;
            }
            this.m_Target=candidate;
            this.m_FadeElapsed=Math.Min(CrossFadeSeconds,this.m_FadeElapsed+Math.Max(0,realDeltaSeconds));
            Double3 current=SunToBody(candidate,bodies,out double distance);
            if(this.m_FadeElapsed<CrossFadeSeconds){
                // 向きそのものは平滑化せず（高倍率では対象の方向が1フレームで大きく動く）、切替のときだけ新旧の「現在の向き」を移し替えます。
                Double3 previous=SunToBody(this.m_PreviousTarget,bodies,out _);
                current=SolarSystemMath.Slerp(previous,current,SolarSystemMath.SmoothStep(this.m_FadeElapsed/CrossFadeSeconds));
            }
            this.Direction=current;
            this.TargetDistance=distance;
            this.Intensity=IntensityFor(distance,this.IntensityAt1Au,this.ExposureCompensation);
        }

        /// <summary>I = I₁AU·(1AU/d)^(2(1−c))。</summary>
        public static double IntensityFor(double distanceMeters,double intensityAt1Au,double compensation){
            if(!(distanceMeters>0)){return intensityAt1Au;}
            return intensityAt1Au*Math.Pow(PlanetEphemeris.AstronomicalUnitMeters/distanceMeters,2*(1-Math.Clamp(compensation,0,1)));
        }

        /// <summary>カメラから見た見かけの半径が最大の天体（太陽以外）。現在の対象は比 <see cref="Hysteresis"/> を超えるまで維持します。</summary>
        public static SolarBody SelectTarget(L.Vector3 cameraPosition,SolarSystemCameraController.IBodyState bodies,SolarBody? current){
            SolarBody best=SolarBody.Earth;double bestSize=-1,currentSize=-1;
            foreach(SolarBody body in SolarBodies.All){
                if(body==SolarBody.Sun){continue;}
                double distance=SolarSystemMath.Difference(bodies.Position(body),cameraPosition).Length;
                double size=Math.Asin(Math.Min(1,bodies.Radius(body)/Math.Max(distance,1)));
                if(size>bestSize){bestSize=size;best=body;}
                if(current.HasValue&&body==current.Value){currentSize=size;}
            }
            if(current.HasValue&&current.Value!=SolarBody.Sun&&currentSize>0&&bestSize<currentSize*Hysteresis){return current.Value;}
            return best;
        }

        private static Double3 SunToBody(SolarBody body,SolarSystemCameraController.IBodyState bodies,out double distance){
            Double3 delta=SolarSystemMath.Difference(bodies.Position(body),bodies.Position(SolarBody.Sun));
            distance=delta.Length;
            return distance>0?delta*(1/distance):new Double3(0,0,1);
        }
    }
}
