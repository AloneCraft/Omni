using System;
using UnityEngine;
using Q=UnityEngine.Quaternion;
using L=Omni.Logical;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// 「近づく」演出のカメラの経路（2026-10-08 のユーザー指示「高解像度を使うならテクスチャが 1px を 1 倍を超えて拡大しない程度まで近づく演出して」）。
    /// 天体の表面の画像の 1 テクセルが画面の 1 画素より大きく引き伸ばされる手前で止まります。止まる高さは、赤道上の 1 テクセルの長さ
    /// （2πR ÷ 画像の幅）を、画面の 1 画素の見込み角（2·tan(視野/2) ÷ 画面の高さ）で割った距離です。
    /// 画像の幅は実際に読み込まれている幅（品質設定のミップマップ制限で下げた後）です。計算は純粋（UnityEngine に依存しない）。
    /// </summary>
    public static class SolarSystemApproach{
        /// <summary>降下の長さ（実時間の秒）。止まった後はその位置に留まります。</summary>
        public const double DurationSeconds=8;
        /// <summary>降下の始まりの距離（天体の半径の倍数）の下限。止まる距離がこれに近い天体は、止まる距離の <see cref="MinimumRatio"/> 倍から始めます。</summary>
        public const double StartRadii=8,MinimumRatio=2.5;
        /// <summary>止まる高さの下限（半径の倍数）。カメラの最低高度（2%）より上に保ちます。</summary>
        public const double MinimumAltitudeFraction=0.03;
        /// <summary>太陽の側から回り込む位相角と仰角（度）の、始めと終わり。終わりは斜めの光で地形の陰影が出る向きです。</summary>
        public const double StartPhaseDegrees=70,EndPhaseDegrees=32,StartElevationDegrees=30,EndElevationDegrees=8;

        /// <summary>
        /// 1 テクセルが 1 画素に等しくなる、表面からの高さ（メートル）。<paramref name="textureWidth"/> は読み込まれている幅（画素）、
        /// <paramref name="fovDegrees"/> は縦の視野角、<paramref name="screenHeight"/> は画面の縦の画素数。
        /// </summary>
        public static double StopAltitudeMeters(double radiusMeters,int textureWidth,double fovDegrees,int screenHeight){
            if(!(radiusMeters>0)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            if(textureWidth<=0){throw new ArgumentOutOfRangeException(nameof(textureWidth));}
            if(!(fovDegrees>0&&fovDegrees<180)){throw new ArgumentOutOfRangeException(nameof(fovDegrees));}
            if(screenHeight<=0){throw new ArgumentOutOfRangeException(nameof(screenHeight));}
            double texel=2*Math.PI*radiusMeters/textureWidth;
            double pixelAngle=2*Math.Tan(fovDegrees*Math.PI/360)/screenHeight;
            return Math.Max(texel/pixelAngle,radiusMeters*MinimumAltitudeFraction);
        }

        /// <summary>画面の中心の 1 画素が覆う地表の長さ（メートル）。高さ <paramref name="altitudeMeters"/> で真下を見たとき。</summary>
        public static double PixelFootprintMeters(double altitudeMeters,double fovDegrees,int screenHeight)=>altitudeMeters*2*Math.Tan(fovDegrees*Math.PI/360)/screenHeight;

        /// <summary>天体の中心からカメラまでの距離（メートル）の、始め。</summary>
        public static double StartDistanceMeters(double radiusMeters,double stopAltitudeMeters){
            double end=radiusMeters+stopAltitudeMeters;
            return Math.Max(radiusMeters*StartRadii,end*MinimumRatio);
        }

        /// <summary>
        /// 経過 <paramref name="seconds"/> 秒のカメラ位置（太陽中心の座標）。天体の中心を見ます。太陽の側（昼の面）から回り込みながら、距離は対数で縮め、
        /// 終点の高さで止まります。<paramref name="sunward"/> は天体から太陽へ向かう単位ベクトル。
        /// </summary>
        public static Double3 Evaluate(double seconds,Double3 center,Double3 sunward,double radiusMeters,double stopAltitudeMeters){
            double s=Smooth(seconds/DurationSeconds);
            double start=StartDistanceMeters(radiusMeters,stopAltitudeMeters),end=radiusMeters+stopAltitudeMeters;
            double distance=Math.Exp(Math.Log(start)+(Math.Log(end)-Math.Log(start))*s);
            double phase=(StartPhaseDegrees+(EndPhaseDegrees-StartPhaseDegrees)*s)*Math.PI/180;
            double elevation=(StartElevationDegrees+(EndElevationDegrees-StartElevationDegrees)*s)*Math.PI/180;
            Double3 around=RotateY(sunward,phase);
            Double3 axis=Double3.Cross(new Double3(0,1,0),around);
            axis=axis.Length<1e-9?new Double3(1,0,0):axis.Normalized;
            Double3 direction=Rodrigues(around,axis,-elevation).Normalized;
            return center+direction*distance;
        }

        private static double Smooth(double x){x=Math.Max(0,Math.Min(1,x));return x*x*(3-2*x);}

        private static Double3 RotateY(Double3 v,double angle){
            double c=Math.Cos(angle),s=Math.Sin(angle);
            return new Double3(v.X*c-v.Z*s,v.Y,v.X*s+v.Z*c);
        }

        private static Double3 Rodrigues(Double3 v,Double3 axis,double angle){
            double c=Math.Cos(angle),s=Math.Sin(angle);
            return v*c+Double3.Cross(axis,v)*s+axis*(Double3.Dot(axis,v)*(1-c));
        }
    }
}

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem Directorの連続探索。現在位置から出発し、離脱→惑星間の弧→接近→観察を切れ目なく接続する。
    /// ツアー中は暦を止めて再現性を保ち、終了時に元の停止状態へ戻す。衝突/重力シミュレーションではない。
    /// </summary>
    public sealed partial class SolarSystemDirector{
        private enum ExplorationPhase{Depart,Transfer,Descend,Observe}
        private static readonly SolarBody[] ExplorationPlanets={SolarBody.Mercury,SolarBody.Venus,SolarBody.Earth,SolarBody.Mars,SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune};
        private ExplorationPhase m_ExplorationPhase;
        private SolarBody m_ExplorationBody;
        private SolarBody[] m_ExplorationPlan;
        private int m_ExplorationIndex;
        private double m_ExplorationElapsed,m_ExplorationReal,m_ExplorationStartAltitude,m_ExplorationEndAltitude,m_ExplorationGround;
        private bool m_ExplorationPreviousPaused;
        private L.Vector3 m_ExplorationStart,m_ExplorationEnd;
        private Double3 m_ExplorationDirection;
        private Q m_ExplorationStartRotation,m_ExplorationEndRotation;
        private readonly SolarLandingProgress m_ExplorationProgress=new SolarLandingProgress();

        public bool ExplorationRunning{get;private set;}
        public string ExplorationFailure{get;private set;}
        public int ExplorationVisited{get;private set;}
        public SolarBody ExplorationBody=>this.m_ExplorationBody;
        public string ExplorationStage=>this.m_ExplorationPhase.ToString();
        public double ExplorationProgressSeconds=>this.m_ExplorationElapsed;
        // 太陽から全8惑星を回る基準尺は117秒。準備待ち時間は計測結果で別に扱う。
        public const double ExplorationTransitSeconds=4,ExplorationDescentSeconds=7,ExplorationDepartureSeconds=3,ExplorationObservationSeconds=1;

        /// <summary>全8惑星のツアーを現在位置から開始する。操作で中断できる。</summary>
        public void BeginExplorationTour(){this.BeginExploration((SolarBody[])ExplorationPlanets.Clone());}
        /// <summary>指定惑星まで連続移動して近景を観察する。固体惑星は地面、巨大惑星は雲頂近傍。</summary>
        public void ExplorePlanet(SolarBody body){
            if(Array.IndexOf(ExplorationPlanets,body)<0){throw new ArgumentOutOfRangeException(nameof(body));}
            this.BeginExploration(new[]{body});
        }
        /// <summary>現在の視点を保持して自動探索を終了する。</summary>
        public void StopExploration(){
            if(!this.ExplorationRunning){return;}
            (this.m_CameraController.Surface as ISolarSurfacePrewarm)?.CancelPrewarm();
            this.ExplorationRunning=false;this.m_Clock.SetPaused(this.m_ExplorationPreviousPaused);
            (this.m_CameraController.Surface as ISolarSurfaceMotion)?.CancelMotion();
            this.m_Lighting.ForcedTarget=null;
        }

        private void BeginExploration(SolarBody[] plan){
            this.m_CameraController.CancelPendingSurfaceInput();
            (this.m_CameraController.Surface as ISolarSurfaceMotion)?.CancelMotion();
            this.StopExploration();this.ClearPresetView(preserveFov:true);
            this.m_CameraController.CloudApproachEnabled=true;this.m_ExplorationPlan=plan;this.m_ExplorationIndex=0;this.ExplorationVisited=0;this.ExplorationFailure=null;
            this.m_ExplorationPreviousPaused=this.m_Clock.Paused;this.m_Clock.SetPaused(true);this.ExplorationRunning=true;
            this.m_ExplorationReal=0;
            this.m_CameraController.SurfaceAltitude(this.m_CameraController.Position,this,out SolarBody nearest);
            double distance=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(nearest)).Length;
            if(nearest!=SolarBody.Sun&&distance<this.Radius(nearest)*18){this.BeginExplorationRadial(nearest,true);}
            else{this.BeginExplorationTransfer();}
        }

        private Double3 ExplorationLocalDirection(SolarBody body){
            Double3 sun=SolarSystemMath.Difference(this.Position(SolarBody.Sun),this.Position(body)).Normalized;
            Double3 local=this.BodyToWorld(body).Transposed*sun;
            Double3 ideal=DaysideDirection(local,new Double3(0.4,0.3,1).Normalized);
            if(body==SolarBody.Earth){
                // 地球は海面の一色を避け、実標高を確認した山地のうち昼側を優先する。
                var sites=this.m_CameraController.Surface.LandingSites(body);
                if(sites!=null){foreach(Double3 site in sites){double light=Double3.Dot(site,local);if(light>.21&&light<.90){return site;}}}
            }
            return this.CanLand(body)?SolarLandingSiteChooser.Choose(this.m_CameraController.Surface.LandingSites(body),local,ideal,LandingSunElevationDegrees):ideal;
        }

        private void BeginExplorationTransfer(){
            this.m_ExplorationBody=this.m_ExplorationPlan[this.m_ExplorationIndex];this.Select(this.m_ExplorationBody);
            this.m_ExplorationDirection=this.ExplorationLocalDirection(this.m_ExplorationBody);
            (this.m_CameraController.Surface as ISolarSurfacePrewarm)?.SetPrewarmArrival(this.m_ExplorationBody,this.m_ExplorationDirection);
            Double3 offset=this.BodyToWorld(this.m_ExplorationBody)*(this.m_ExplorationDirection*(9*this.Radius(this.m_ExplorationBody)));
            this.m_ExplorationStart=this.m_CameraController.Position;
            this.m_ExplorationEnd=SolarSystemMath.Add(this.Position(this.m_ExplorationBody),SolarSystemMath.Vector(offset));
            this.m_ExplorationStartRotation=this.m_CameraController.Rotation;
            Double3 east=Double3.Cross(new Double3(0,1,0),this.m_ExplorationDirection).Normalized;
            // 終点を一度だけ確定する。動く目標との最短経路を毎フレーム選び直すと180°境界で反転する。
            this.m_ExplorationEndRotation=Q.LookRotation(SolarSystemMath.ToVector3(-offset.Normalized),SolarSystemMath.ToVector3(this.BodyToWorld(this.m_ExplorationBody)*east));
            this.m_ExplorationPhase=ExplorationPhase.Transfer;this.m_ExplorationElapsed=0;
            this.m_Lighting.ForcedTarget=this.m_ExplorationBody;
        }

        private void BeginExplorationRadial(SolarBody body,bool depart){
            this.m_ExplorationBody=body;this.m_Lighting.ForcedTarget=body;
            Double3 offset=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(body));
            this.m_ExplorationDirection=(this.BodyToWorld(body).Transposed*offset).Normalized;
            double ground=this.ExplorationGroundRadius(body,this.m_ExplorationDirection);this.m_ExplorationGround=ground;
            this.m_ExplorationStartAltitude=Math.Max(2,offset.Length-ground);
            this.m_ExplorationEndAltitude=depart?18*this.Radius(body):this.CanLand(body)?2:Math.Max(10000,this.Radius(body)*.002);
            this.m_ExplorationStartRotation=this.m_CameraController.Rotation;
            this.m_ExplorationPhase=depart?ExplorationPhase.Depart:ExplorationPhase.Descend;
            this.m_ExplorationElapsed=0;this.m_ExplorationProgress.Reset();
        }

        private SolarMotionPose SampleExplorationRadial(double seconds,bool departing){
            double duration=departing?ExplorationDepartureSeconds:ExplorationDescentSeconds;
            double progress=Math.Clamp(seconds/duration,0,1),ease=ExplorationEase(progress);
            double altitude=Math.Exp(Math.Log(this.m_ExplorationStartAltitude)*(1-ease)+Math.Log(this.m_ExplorationEndAltitude)*ease);
            Matrix3 frame=this.BodyToWorld(this.m_ExplorationBody);Double3 up=this.m_ExplorationDirection,east=Double3.Cross(new Double3(0,1,0),up).Normalized;
            var offset=frame*(up*(this.m_ExplorationGround+altitude));
            var position=SolarSystemMath.Add(this.Position(this.m_ExplorationBody),SolarSystemMath.Vector(offset));
            double pitch=(departing?8+82*ease:90-82*ExplorationEase(Math.Clamp((progress-.55)/.45,0,1)))*Math.PI/180;
            Q rotation;
            if(departing){var end=Q.LookRotation(SolarSystemMath.ToVector3(-(frame*up)),SolarSystemMath.ToVector3(frame*east));rotation=Q.Slerp(this.m_ExplorationStartRotation,end,(float)ease);}
            else{var end=Q.LookRotation(SolarSystemMath.ToVector3(frame*(east*Math.Cos(pitch)-up*Math.Sin(pitch))),SolarSystemMath.ToVector3(frame*(up*Math.Cos(pitch)+east*Math.Sin(pitch))));rotation=Q.Slerp(this.m_ExplorationStartRotation,end,(float)ExplorationEase(Math.Min(1,progress/.2)));}
            return new SolarMotionPose(position,rotation);
        }
        private double ExplorationGroundRadius(SolarBody body,Double3 localDirection){
            double ground=this.Radius(body);
            if(this.CanLand(body)){this.m_CameraController.Surface.TryGroundRadius(body,localDirection,out ground);}
            return ground;
        }

        private void UpdateExploration(double dt){
            this.m_ExplorationReal+=dt;
            if(this.m_ExplorationReal>1200){this.ExplorationFailure="Exploration exceeded finite timeout";this.StopExploration();return;}
            SolarBody body=this.m_ExplorationBody;
            if(this.m_ExplorationPhase==ExplorationPhase.Transfer){
                this.m_ExplorationElapsed+=dt;
                double t=Math.Clamp(this.m_ExplorationElapsed/ExplorationTransitSeconds,0,1);
                Double3 delta=SolarSystemMath.Difference(this.m_ExplorationEnd,this.m_ExplorationStart);
                double s=ExplorationTransferWeight(t,delta.Length);
                // 弧は黄道面の上へ逃がす。端点の位置・速度・加速度は両側で一致する。
                Double3 arc=new Double3(0,delta.Length*.22*Math.Pow(Math.Sin(Math.PI*s),2),0);
                L.Vector3 point=s<.5?SolarSystemMath.Add(this.m_ExplorationStart,SolarSystemMath.Vector(delta*s+arc)):
                    SolarSystemMath.Add(this.m_ExplorationEnd,SolarSystemMath.Vector(delta*(s-1)+arc));
                this.m_CameraController.Place(point,this.m_CameraController.Rotation);
                this.m_CameraController.SetRotation(Q.Slerp(this.m_ExplorationStartRotation,this.m_ExplorationEndRotation,(float)ExplorationEase(t)));
                if(t>=1){this.BeginExplorationRadial(body,false);}
                return;
            }
            ISolarSurfaceProbe surface=this.m_CameraController.Surface;
            bool ready=!this.CanLand(body)||(surface!=null&&surface.IsSurfaceBody(body)&&surface.NavigationReady);
            if(this.m_ExplorationPhase==ExplorationPhase.Observe){
                if(ready){this.m_ExplorationElapsed+=dt;}
                if(this.m_ExplorationElapsed>=ExplorationObservationSeconds){
                    this.ExplorationVisited++;
                    if(this.m_ExplorationIndex+1==this.m_ExplorationPlan.Length){this.StopExploration();return;}
                    this.BeginExplorationRadial(body,true);
                }
                return;
            }
            bool departing=this.m_ExplorationPhase==ExplorationPhase.Depart;
            double duration=departing?ExplorationDepartureSeconds:ExplorationDescentSeconds;
            this.m_ExplorationElapsed+=surface is ISolarSurfaceMotion
                ?this.m_CameraController.AdvanceSurfacePath(body,dt,seconds=>this.SampleExplorationRadial(this.m_ExplorationElapsed+seconds,departing))
                :this.m_ExplorationProgress.Advance(dt,departing||ready);
            if(surface is ISolarSurfaceMotionFailure motionSurface&&!string.IsNullOrEmpty(motionSurface.MotionFailure)){
                this.ExplorationFailure=motionSurface.MotionFailure;this.StopExploration();return;
            }
            double progress=Math.Clamp(this.m_ExplorationElapsed/duration,0,1),ease=ExplorationEase(progress);
            double altitude=Math.Exp(Math.Log(this.m_ExplorationStartAltitude)*(1-ease)+Math.Log(this.m_ExplorationEndAltitude)*ease);
            double actualGround=this.ExplorationGroundRadius(body,this.m_ExplorationDirection);
            // 未取得時の安全な上界から実測へ移るときも、地面を突き抜けず連続的に降ろす。
            this.m_ExplorationGround=Math.Max(actualGround,actualGround+(this.m_ExplorationGround-actualGround)*Math.Exp(-dt/.5));
            double radius=this.m_ExplorationGround;
            Matrix3 frame=this.BodyToWorld(body);
            this.m_CameraController.PlaceRelative(body,frame*(this.m_ExplorationDirection*(radius+altitude)),this);
            Double3 up=this.m_ExplorationDirection,east=Double3.Cross(new Double3(0,1,0),up).Normalized;
            double pitch=(departing?8+82*ease:90-82*ExplorationEase(Math.Clamp((progress-.55)/.45,0,1)))*Math.PI/180;
            Double3 forward=frame*(east*Math.Cos(pitch)-up*Math.Sin(pitch));
            Double3 cameraUp=frame*(up*Math.Cos(pitch)+east*Math.Sin(pitch));
            Q endRotation=Q.LookRotation(SolarSystemMath.ToVector3(forward),SolarSystemMath.ToVector3(cameraUp));
            if(departing){
                Q departureEnd=Q.LookRotation(SolarSystemMath.ToVector3(-(frame*up)),SolarSystemMath.ToVector3(frame*east));
                this.m_CameraController.SetRotation(Q.Slerp(this.m_ExplorationStartRotation,departureEnd,(float)ease));
            }else{
                this.m_CameraController.SetRotation(Q.Slerp(this.m_ExplorationStartRotation,endRotation,(float)ExplorationEase(Math.Min(1,progress/.2))));
            }
            if(progress>=1){
                if(departing){
                    if(this.ExplorationVisited>0){this.m_ExplorationIndex++;}
                    this.BeginExplorationTransfer();
                }else{this.m_ExplorationPhase=ExplorationPhase.Observe;this.m_ExplorationElapsed=0;(surface as ISolarSurfaceMotion)?.CancelMotion();}
            }
        }

        /// <summary>太陽系の距離を圧縮しても、両端付近の小さな移動へ十分な時間を配る連続重み。</summary>
        public static double ExplorationTransferWeight(double t,double distanceMeters){
            if(t<=0){return 0;}if(t>=1){return 1;}
            double k=Math.Clamp(Math.Log(Math.Max(1,distanceMeters)/(9*2439400))+6,10,22);
            double edge=1/(1+Math.Exp(k)),s=ExplorationEase(t);
            // 後半は終点からの差を計算し、1に近い重みの桁落ちを抑える。
            if(s>.5){return 1-(1/(1+Math.Exp(k*(2*s-1)))-edge)/(1-2*edge);}
            return (1/(1+Math.Exp(-k*(2*s-1)))-edge)/(1-2*edge);
        }

        /// <summary>端点の速度と加速度が0の補間。入力は0..1へ制限する。</summary>
        public static double ExplorationEase(double t){t=Math.Clamp(t,0,1);return t*t*t*(10+t*(-15+6*t));}
    }
}
