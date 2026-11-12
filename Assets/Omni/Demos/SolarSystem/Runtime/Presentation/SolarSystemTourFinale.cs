using System;
using UnityEngine;
using Q=UnityEngine.Quaternion;
using L=Omni.Logical;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// 8惑星ツアーの土星の環の区間と最後の演出（全景 → 天体を拡大したまま太陽へ寄る → 実寸へ縮む）の純粋な計算。
    /// 2026-11-12 のユーザー指示「土星とリングをアピール」「ラストは太陽系全体が入る視点」「太陽と惑星と衛星を巨大化して目立たせる」
    /// 「大小関係だけは維持すること」による。拡大は表示だけで、暦（Logical の位置・半径の正本）は変えない。
    /// </summary>
    public static class SolarTourFinale{
        /// <summary>大きさを縮める指数。半径 R の天体は太陽の表示半径 × (R / 太陽の半径)^指数 になる。単調なので大小関係は入れ替わらない。</summary>
        public const double SizeExponent=.15;
        /// <summary>太陽の表示半径の、画面の縦の半分に対する割合（1080 画素で約 12 画素）。</summary>
        public const double SunScreenFraction=12.0/540.0;
        /// <summary>太陽の表示半径の上限（水星の軌道長半径に対する割合）。全景で内側の軌道を飲み込まない。</summary>
        public const double SunMercuryOrbitFraction=.6;
        public const double MercurySemiMajorAxisMeters=.387098*PlanetEphemeris.AstronomicalUnitMeters;
        /// <summary>全景と寄った先で、軌道が画面に収まる余白の倍率。</summary>
        public const double FrameMargin=1.2;
        /// <summary>全景を見下ろす黄道面からの仰角（度）。</summary>
        public const double ElevationDegrees=50;

        /// <summary>太陽から distance の位置で縦の視野の半角の正接が tanHalfFov のとき、太陽を表示する半径（メートル）。</summary>
        public static double SunDisplayRadius(double distance,double tanHalfFov){
            if(!(distance>0)||!(tanHalfFov>0)){return SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X;}
            return Math.Max(SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X,Math.Min(SunMercuryOrbitFraction*MercurySemiMajorAxisMeters,distance*tanHalfFov*SunScreenFraction));
        }

        /// <summary>実際の半径 radius の天体を完全に拡大したときの表示半径。実寸より小さくはしない。</summary>
        public static double DisplayRadius(double radius,double sunRadius,double sunDisplayRadius){
            double target=sunDisplayRadius*Math.Pow(radius/sunRadius,SizeExponent);
            return Math.Max(radius,target);
        }

        /// <summary>拡大の重み weight（0 = 実寸、1 = 完全）での表示半径。倍率が数千倍になるので対数で補間する。weight 0 では実寸を正確に返す。</summary>
        public static double Blend(double radius,double target,double weight){
            if(!(weight>0)||!(target>radius)){return radius;}
            if(weight>=1){return target;}
            return Math.Exp(Math.Log(radius)+(Math.Log(target)-Math.Log(radius))*weight);
        }

        /// <summary>拡大した親に衛星が埋もれないよう、親からの距離を広げる（実際の距離より縮めない）。親が実寸のときは実際の距離のまま。</summary>
        public static double SatelliteDistance(double distance,double parentRadius,double parentDisplayRadius){
            if(!(distance>0)||!(parentRadius>0)){return distance;}
            return Math.Max(distance,parentDisplayRadius*(1.4+.5*Math.Sqrt(distance/parentRadius)));
        }

        /// <summary>半径 orbitRadius の軌道を、仰角 elevationDegrees から縦の視野 fovDegrees・縦横比 aspect の画面へ収める距離。</summary>
        public static double FitDistance(double orbitRadius,double fovDegrees,double aspect,double elevationDegrees=ElevationDegrees){
            double tanV=Math.Tan(Math.Clamp(fovDegrees,1,170)*Math.PI/360),tanH=tanV*Math.Max(.1,aspect);
            double sin=Math.Sin(elevationDegrees*Math.PI/180);
            // 手前側の軌道は近いぶん大きく映るので、その分も足して収める。
            double vertical=orbitRadius*sin/tanV+orbitRadius*Math.Cos(elevationDegrees*Math.PI/180),horizontal=orbitRadius/tanH+orbitRadius;
            return FrameMargin*Math.Max(vertical,horizontal);
        }

        /// <summary>方向を球面補間し、長さを対数で補間する（距離の桁が大きく変わる移動で、両端付近にも時間を配る）。</summary>
        public static Double3 LogBlend(Double3 a,Double3 b,double t){
            double al=Math.Max(a.Length,1),bl=Math.Max(b.Length,1);
            return SolarSystemMath.Slerp(a*(1/al),b*(1/bl),t)*Math.Exp(Math.Log(al)*(1-t)+Math.Log(bl)*t);
        }

        /// <summary>
        /// 土星の区間の、土星固定座標でのカメラの位置（半径の倍数ではなくメートル）。start は乗り換えの終点（土星から 9R）。
        /// 斜め上へ回り込んで環の全体と影を見せ、環の面を横切って下側へ抜け、もう一度横切って start へ戻る。両端の速度は 0。
        /// </summary>
        public static Double3 SaturnRingOffset(Double3 start,double progress){
            double e=SolarSystemDirector.ExplorationEase(progress);
            double length=start.Length,radius=SolarSystemEphemeris.RadiiMeters(SolarBody.Saturn).X;
            double elevation0=Math.Asin(Math.Clamp(start.Y/Math.Max(length,1),-1,1)),azimuth0=Math.Atan2(start.Z,start.X);
            double azimuth=azimuth0+70*Math.PI/180*Math.Sin(Math.PI*e);
            double elevation=Math.Clamp(elevation0+40*Math.PI/180*Math.Sin(2*Math.PI*e),-75*Math.PI/180,75*Math.PI/180);
            double distance=length-(length-6*radius)*Math.Sin(Math.PI*e);
            if(e<=0||e>=1){return start;}
            return new Double3(Math.Cos(elevation)*Math.Cos(azimuth),Math.Sin(elevation),Math.Cos(elevation)*Math.Sin(azimuth))*distance;
        }
    }

    public sealed partial class SolarSystemDirector{
        // 拡大の重み(0 = 実寸、1 = 完全)。ツアーの最後の演出が書き、途中で止めたときは ExplorationShrinkSeconds で 0 へ戻す。
        private double m_TourEnlargeWeight,m_TourRestoreFrom=-1,m_TourRestoreElapsed;
        private bool m_TourEnlargeApplied;
        private readonly double[] m_TourDisplayRadius=new double[SolarBodies.Count];
        /// <summary>天体の表示上の拡大の重み（0 = 実寸）。</summary>
        public double TourEnlargeWeight=>this.m_TourEnlargeWeight;
        /// <summary>天体の表示上の拡大が残っているか（実寸へ戻りきっていない）。</summary>
        public bool TourEnlargeApplied=>this.m_TourEnlargeApplied;

        private void BeginTourEnlargeRestore(){
            if(this.m_TourEnlargeWeight>0){this.m_TourRestoreFrom=this.m_TourEnlargeWeight;this.m_TourRestoreElapsed=0;}
        }

        /// <summary>演出の重みを書き込む（最後の演出の区間から）。戻している途中なら、その戻しを取り消す。</summary>
        private void SetTourEnlargeWeight(double weight){this.m_TourRestoreFrom=-1;this.m_TourEnlargeWeight=Math.Clamp(weight,0,1);}

        /// <summary>カメラを動かした後、そのフレームの天体の表示の大きさと衛星の表示位置を書く。暦の位置は EvaluateAndApply が毎フレーム書き直す。</summary>
        private void UpdateTourEnlargement(double dt){
            if(this.m_TourRestoreFrom>0){
                this.m_TourRestoreElapsed+=dt;
                this.m_TourEnlargeWeight=this.m_TourRestoreElapsed>=ExplorationShrinkSeconds?0:this.m_TourRestoreFrom*(1-ExplorationEase(this.m_TourRestoreElapsed/ExplorationShrinkSeconds));
                if(this.m_TourEnlargeWeight<=0){this.m_TourRestoreFrom=-1;}
            }
            if(this.m_TourEnlargeWeight<=0&&!this.m_TourEnlargeApplied){return;}
            this.ApplyTourEnlargement(this.m_TourEnlargeWeight);
            this.m_TourEnlargeApplied=this.m_TourEnlargeWeight>0;
        }

        private void ApplyTourEnlargement(double weight){
            SolarSystemBody[] bodies=this.m_Bodies;
            if(bodies==null){return;}
            double sunRadius=this.Radius(SolarBody.Sun);
            double distance=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(SolarBody.Sun)).Length;
            double tanHalf=this.m_Camera!=null?Math.Tan(this.m_Camera.fieldOfView*Math.PI/360):Math.Tan(30*Math.PI/180);
            double sunTarget=SolarTourFinale.SunDisplayRadius(distance,tanHalf);
            foreach(SolarBody body in SolarBodies.All){
                double radius=this.Radius(body);
                this.m_TourDisplayRadius[(int)body]=SolarTourFinale.Blend(radius,SolarTourFinale.DisplayRadius(radius,sunRadius,sunTarget),weight);
            }
            ISolarSurfaceProbe surface=this.m_CameraController.Surface;
            foreach(SolarSystemBody view in bodies){
                if(view==null){continue;}
                SolarBody body=view.Body;
                // 地形へ切り替えた天体のメッシュの大きさは地表側が持つ。近くに居るときは拡大しない。
                if(surface!=null&&surface.IsSurfaceBody(body)){continue;}
                double scale=this.m_TourDisplayRadius[(int)body]/this.Radius(body);
                Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
                view.Pose.LocalScale=scale==1?SolarSystemBody.DiameterScale(body):SolarSystemMath.Vector(radii.X*2*scale,radii.Z*2*scale,radii.Y*2*scale);
                L.Vector3 position=this.Position(body);
                if(SolarBodies.IsSatellite(body)){
                    SolarBody parent=SolarBodies.Parent(body);
                    Double3 relative=SolarSystemMath.Difference(position,this.Position(parent));
                    double length=relative.Length;
                    double spread=SolarTourFinale.SatelliteDistance(length,this.Radius(parent),this.m_TourDisplayRadius[(int)parent]);
                    if(length>0&&spread!=length){position=SolarSystemMath.Add(this.Position(parent),SolarSystemMath.Vector(relative*(spread/length)));}
                }
                view.Apply(position,this.m_Simulation.Rotation(body));
            }
        }

        // ---- 土星の区間 ----
        private Double3 m_SaturnRingStart;

        private void BeginExplorationSaturnRing(){
            this.m_ExplorationPhase=ExplorationPhase.SaturnRing;this.m_ExplorationElapsed=0;
            this.ReleaseExplorationPlayback();
            this.m_SaturnRingStart=this.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(SolarBody.Saturn));
            this.m_ExplorationScene=new SolarSpacePathPlayback(ExplorationSaturnRingClipId,ExplorationSaturnRingSeconds,this.PathDirector,this);
            this.m_Lighting.ForcedTarget=SolarBody.Saturn;
        }

        /// <summary>土星の区間の時刻 seconds へ置く。向きは乗り換えの終点の向きから土星（北が上）へ移り、最後に同じ向きへ戻して降下へつなぐ。</summary>
        private void PlaceExplorationSaturnRing(double seconds){
            double t=Math.Clamp(seconds/ExplorationSaturnRingSeconds,0,1);
            Matrix3 frame=this.BodyToWorld(SolarBody.Saturn);
            Double3 local=SolarTourFinale.SaturnRingOffset(this.m_SaturnRingStart,t);
            Double3 offset=frame*local;
            this.m_CameraController.Place(SolarSystemMath.Add(this.Position(SolarBody.Saturn),SolarSystemMath.Vector(offset)),this.m_CameraController.Rotation);
            Q look=Q.LookRotation(SolarSystemMath.ToVector3(-offset.Normalized),SolarSystemMath.ToVector3(frame*new Double3(0,1,0)));
            Q rotation=Q.Slerp(this.m_ExplorationEndRotation,look,(float)ExplorationEase(t/.15));
            rotation=Q.Slerp(rotation,this.m_ExplorationEndRotation,(float)ExplorationEase((t-.85)/.15));
            this.m_CameraController.SetRotation(rotation);
        }

        // ---- 最後の演出（太陽中心の Unity 軸でのカメラの位置）----
        private Double3 m_FinaleStart,m_FinaleOverview,m_FinaleInner;
        private Q m_FinaleStartRotation;

        private void BeginExplorationFinale(){
            this.m_ExplorationPhase=ExplorationPhase.Overview;this.m_ExplorationElapsed=0;
            this.ReleaseExplorationPlayback();
            L.Vector3 sun=this.Position(SolarBody.Sun);
            this.m_FinaleStart=SolarSystemMath.Difference(this.m_CameraController.Position,sun);
            this.m_FinaleStartRotation=this.m_CameraController.Rotation;
            double outer=0,inner=0;
            foreach(SolarBody planet in ExplorationPlanets){
                double d=SolarSystemMath.Difference(this.Position(planet),sun).Length;
                outer=Math.Max(outer,d);
                // 寄った先は水星〜火星の軌道が収まる引き。
                if(Array.IndexOf(ExplorationPlanets,planet)<4){inner=Math.Max(inner,d);}
            }
            float fov=this.m_Camera!=null?this.m_Camera.fieldOfView:60;double aspect=this.m_Camera!=null?this.m_Camera.aspect:16.0/9.0;
            Double3 horizontal=new Double3(this.m_FinaleStart.X,0,this.m_FinaleStart.Z);
            horizontal=horizontal.Length>0?horizontal.Normalized:new Double3(0,0,-1);
            double elevation=SolarTourFinale.ElevationDegrees*Math.PI/180;
            Double3 direction=horizontal*Math.Cos(elevation)+new Double3(0,Math.Sin(elevation),0);
            this.m_FinaleOverview=direction*SolarTourFinale.FitDistance(outer,fov,aspect);
            this.m_FinaleInner=direction*SolarTourFinale.FitDistance(inner,fov,aspect);
            this.m_ExplorationScene=new SolarSpacePathPlayback(ExplorationFinaleClipId,ExplorationFinaleSeconds,this.PathDirector,this);
            this.m_Lighting.ForcedTarget=null;
        }

        /// <summary>最後の演出の時刻 seconds へ置き、拡大の重みを書く。</summary>
        private void PlaceExplorationFinale(double seconds){
            Double3 offset;double weight;
            if(seconds<ExplorationOverviewSeconds){
                this.m_ExplorationPhase=ExplorationPhase.Overview;
                offset=SolarTourFinale.LogBlend(this.m_FinaleStart,this.m_FinaleOverview,ExplorationEase(seconds/ExplorationOverviewSeconds));weight=0;
            }else if(seconds<ExplorationOverviewSeconds+ExplorationEnlargeSeconds){
                this.m_ExplorationPhase=ExplorationPhase.Enlarge;
                double local=seconds-ExplorationOverviewSeconds;
                // 全景で膨らませてから寄り始める。
                weight=ExplorationEase(local/ExplorationEnlargeGrowSeconds);
                offset=SolarTourFinale.LogBlend(this.m_FinaleOverview,this.m_FinaleInner,ExplorationEase((local-ExplorationEnlargeGrowSeconds)/(ExplorationEnlargeSeconds-ExplorationEnlargeGrowSeconds)));
            }else{
                this.m_ExplorationPhase=ExplorationPhase.Shrink;
                offset=this.m_FinaleInner;weight=1-ExplorationEase((seconds-ExplorationOverviewSeconds-ExplorationEnlargeSeconds)/ExplorationShrinkSeconds);
            }
            Q look=Q.LookRotation(SolarSystemMath.ToVector3(-offset.Normalized),Vector3.up);
            Q rotation=Q.Slerp(this.m_FinaleStartRotation,look,(float)ExplorationEase(seconds/(ExplorationOverviewSeconds*.5)));
            this.m_CameraController.Place(SolarSystemMath.Add(this.Position(SolarBody.Sun),SolarSystemMath.Vector(offset)),rotation);
            this.SetTourEnlargeWeight(weight);
        }
    }
}
