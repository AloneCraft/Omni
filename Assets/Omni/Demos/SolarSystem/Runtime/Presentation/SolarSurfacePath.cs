using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using Omni.Sequencer.Path;
using UnityEngine;
using UnityEngine.Playables;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem{
    /// <summary>
    /// 着陸の経路(意図)。高度は対数で縮め、地点へは始めの 40% で回り込み、終わりの 40% で真下から地平線へ視線を上げる。
    /// 向きは始めの 20% で開始時の向きから寄せる。すべて天体固定座標で表し、地面の高さと天体の今の姿勢は含めない
    /// (後から届いて変わる値は解決 <see cref="SolarSystemCameraController.TryResolveSurface"/> が当てはめる)。開始時に確定し、途中で変えない。
    /// </summary>
    public sealed class SolarLandingPath:ILogicalPath{
        private readonly SolarBody m_Body;
        private readonly Double3 m_StartDirection,m_LandingDirection;
        private readonly double m_StartAltitude,m_EyeHeight;
        private readonly Q m_StartLocalRotation;

        /// <param name="startLocalRotation">開始時のカメラの向き(天体固定座標)。</param>
        public SolarLandingPath(SolarBody body,Double3 startDirection,Double3 landingDirection,double startAltitude,double eyeHeight,Q startLocalRotation,double duration){
            if(!(startAltitude>0)||!double.IsFinite(startAltitude))throw new ArgumentOutOfRangeException(nameof(startAltitude));
            if(!(eyeHeight>0)||!double.IsFinite(eyeHeight))throw new ArgumentOutOfRangeException(nameof(eyeHeight));
            if(!(duration>0)||!double.IsFinite(duration))throw new ArgumentOutOfRangeException(nameof(duration));
            this.m_Body=body;this.m_StartDirection=startDirection.Normalized;this.m_LandingDirection=landingDirection.Normalized;
            this.m_StartAltitude=startAltitude;this.m_EyeHeight=eyeHeight;this.m_StartLocalRotation=startLocalRotation;this.Duration=duration;
        }
        public double Duration{get;}
        public SolarBody Body=>this.m_Body;

        public bool TryEvaluate(double seconds,out LogicalPathIntent intent){
            intent=default;
            if(!double.IsFinite(seconds))return false;
            Evaluate(seconds,out Double3 direction,out double altitude,out Q rotation);
            intent=LogicalPathIntent.AtSurface(LogicalPathAnchorKind.AnchorFixed,(int)this.m_Body,SolarSystemMath.Vector(direction),SolarSystemMath.Number(altitude),SolarSystemMath.Rotation(rotation));
            return true;
        }

        /// <summary>意図を double と Unity の回転で求める(<see cref="TryEvaluate"/> と同じ式)。</summary>
        public void Evaluate(double seconds,out Double3 direction,out double altitude,out Q localRotation){
            double t=Math.Clamp(seconds/this.Duration,0,1),s=SolarSystemMath.SmoothStep(t);
            altitude=Math.Exp(Math.Log(this.m_StartAltitude)*(1-s)+Math.Log(this.m_EyeHeight)*s);
            direction=SolarSystemMath.Slerp(this.m_StartDirection,this.m_LandingDirection,SolarSystemMath.SmoothStep(Math.Min(1,t/.4)));
            Double3 up=direction.Normalized,east=Double3.Cross(new Double3(0,1,0),up);
            if(!(east.Length>1e-9))east=new Double3(1,0,0);
            east=east.Normalized;
            double pitch=(90-82*SolarSystemMath.SmoothStep(Math.Clamp((t-.6)/.4,0,1)))*Math.PI/180;
            Q surface=SolarSystemCameraController.LocalRotation((east*Math.Cos(pitch)-up*Math.Sin(pitch)).Normalized,(up*Math.Cos(pitch)+east*Math.Sin(pitch)).Normalized);
            localRotation=Q.Slerp(this.m_StartLocalRotation,surface,(float)SolarSystemDirector.ExplorationEase(Math.Min(1,t/.2)));
        }
    }

    /// <summary>
    /// SolarSystem の地表の経路を Logical Timeline で再生する。時計と先行カーソルは <see cref="LogicalPathPlayer"/>、
    /// 進める秒数は地表の移動許可(<see cref="SolarSystemCameraController.AdvanceSurfacePath"/>、粗い段階で覆えれば進む)、
    /// Timeline(手動更新の PlayableDirector)は有効なクリップの時刻を監督クラスへ渡すだけ。
    /// 予測(<see cref="Sample"/>)と配置(<see cref="Place"/>)は同じ意図を同じ解決 <see cref="SolarSystemCameraController.TryResolveSurface"/> で求める。
    /// </summary>
    /// <summary>
    /// 探索の降下・離脱の経路(意図)。天体固定の方向は一定で、高度は滑らかに対数で変える。
    /// 降下は始めの 20% で向きを寄せ、後半 45% で真下から地平線へ視線を上げる。離脱は真下を見ながら上がる。
    /// 以前の SampleExplorationRadial と UpdateExploration の二重実装を、この1つの意図と <see cref="SolarSurfacePathPlayback"/> の解決にまとめた。
    /// </summary>
    public sealed class SolarExplorationRadialPath:ILogicalPath{
        private readonly SolarBody m_Body;
        private readonly Double3 m_Direction;
        private readonly double m_StartAltitude,m_EndAltitude;
        private readonly Q m_StartLocalRotation;
        private readonly bool m_Departing;
        public SolarExplorationRadialPath(SolarBody body,Double3 direction,double startAltitude,double endAltitude,Q startLocalRotation,bool departing,double duration){
            if(!(startAltitude>0)||!double.IsFinite(startAltitude))throw new ArgumentOutOfRangeException(nameof(startAltitude));
            if(!(endAltitude>0)||!double.IsFinite(endAltitude))throw new ArgumentOutOfRangeException(nameof(endAltitude));
            if(!(duration>0)||!double.IsFinite(duration))throw new ArgumentOutOfRangeException(nameof(duration));
            this.m_Body=body;this.m_Direction=direction.Normalized;this.m_StartAltitude=startAltitude;this.m_EndAltitude=endAltitude;
            this.m_StartLocalRotation=startLocalRotation;this.m_Departing=departing;this.Duration=duration;
        }
        public double Duration{get;}
        public bool Departing=>this.m_Departing;
        public bool TryEvaluate(double seconds,out LogicalPathIntent intent){
            intent=default;
            if(!double.IsFinite(seconds))return false;
            this.Evaluate(seconds,out double altitude,out Q rotation);
            intent=LogicalPathIntent.AtSurface(LogicalPathAnchorKind.AnchorFixed,(int)this.m_Body,SolarSystemMath.Vector(this.m_Direction),SolarSystemMath.Number(altitude),SolarSystemMath.Rotation(rotation));
            return true;
        }
        public void Evaluate(double seconds,out double altitude,out Q localRotation){
            double progress=Math.Clamp(seconds/this.Duration,0,1),ease=SolarSystemDirector.ExplorationEase(progress);
            altitude=Math.Exp(Math.Log(this.m_StartAltitude)*(1-ease)+Math.Log(this.m_EndAltitude)*ease);
            Double3 up=this.m_Direction,east=Double3.Cross(new Double3(0,1,0),up);
            if(!(east.Length>1e-9))east=new Double3(1,0,0);
            east=east.Normalized;
            if(this.m_Departing){
                localRotation=Q.Slerp(this.m_StartLocalRotation,SolarSystemCameraController.LocalRotation(-up,east),(float)ease);
            }else{
                double pitch=(90-82*SolarSystemDirector.ExplorationEase(Math.Clamp((progress-.55)/.45,0,1)))*Math.PI/180;
                Q end=SolarSystemCameraController.LocalRotation(east*Math.Cos(pitch)-up*Math.Sin(pitch),up*Math.Cos(pitch)+east*Math.Sin(pitch));
                localRotation=Q.Slerp(this.m_StartLocalRotation,end,(float)SolarSystemDirector.ExplorationEase(Math.Min(1,progress/.2)));
            }
        }
    }

    /// <summary>
    /// 宇宙での自動移動(探索の乗り換えの弧、PullBack、小天体への移動)を Logical Timeline で再生する。
    /// 地表の準備は待たない(地表へ近づく区間は降下・着陸の経路が受け持つ)。時刻は <see cref="LogicalTimelineClock"/>(終わりで止まる)、
    /// Timeline(手動更新の PlayableDirector)はその時刻を監督クラスへ渡すだけで、置き方は今までの式のまま監督クラスが行う。
    /// </summary>
    public sealed class SolarSpacePathPlayback{
        private readonly LogicalTimelineClock m_Clock;
        private readonly LogicalTimelineDriver m_Timeline;
        public SolarSpacePathPlayback(string clipId,double duration,PlayableDirector director,ILogicalTimelineSink sink){
            this.ClipId=clipId;this.m_Clock=new LogicalTimelineClock(duration);
            if(director!=null&&sink!=null)this.m_Timeline=LogicalTimelineDriver.Create(director,sink,new[]{new LogicalTimelineClipSpec(clipId,0,duration)},"SolarSystem "+clipId);
        }
        public string ClipId{get;}
        public double Seconds=>this.m_Clock.Seconds;
        public double Duration=>this.m_Clock.Duration;
        public bool Finished=>this.m_Clock.Finished;
        /// <summary>実時間 dt だけ進める(録画の固定刻みを含む監督クラスの dt。以前の PullBack は壁時計の経過で、録画で早送りになっていた)。</summary>
        public void Advance(double dt){this.m_Clock.Advance(dt);}
        /// <summary>今の時刻を Timeline で評価し、受け手へ渡す。</summary>
        public void Present(){this.m_Timeline?.Evaluate(this.m_Clock);}
        public void Release(){this.m_Timeline?.Release();}
    }

    /// <summary>経路の配置でカメラを天体へどう結ぶか。位置と向きの解決は同じで、カメラ制御の状態の書き方だけが違う。</summary>
    public enum SolarPathPlacement{
        /// <summary>天体固定座標に固めて天体と一緒に回す(着陸)。</summary>
        Surface,
        /// <summary>天体を追従し、固めるかは近さで決める(探索の降下・離脱。地表の無い天体も通る)。</summary>
        Relative,
    }

    public sealed class SolarSurfacePathPlayback:ILogicalPathGate,ILogicalPathLookahead{
        /// <summary>地面の高さが後から下がったとき(未着の上界 → 実測)、地面を突き抜けずに寄せる時定数(秒)。以前の探索の降下と同じ。</summary>
        public const double GroundFollowSeconds=.5;
        private readonly SolarSystemCameraController m_Camera;
        private readonly SolarSystemCameraController.IBodyState m_Bodies;
        private readonly LogicalPathPlayer m_Player;
        private readonly LogicalTimelineDriver m_Timeline;
        private readonly Func<double,double> m_FallbackAdvance;
        private readonly SolarPathPlacement m_Placement;
        // 地面の高さの追従(解決側の唯一の状態)。実測が下がった分だけ上に残し、時定数で 0 へ寄せる。Seek・作り直しで 0 から。
        private double m_GroundLag,m_PlacedGround=double.NaN,m_LastDelta;
        // 地表の生成を待っているか(待ちの演出はカメラ制御が画面に映す向きにだけ重ねる。予測・配置の向きには入れない)。
        private bool m_Waiting;private double m_TiltDelta;

        /// <param name="fallbackAdvance">地表が移動許可を持たないとき(テスト用の地表など)、要求秒数から進める秒数を返す。</param>
        public SolarSurfacePathPlayback(ILogicalPath path,SolarBody body,string clipId,SolarSystemCameraController camera,SolarSystemCameraController.IBodyState bodies,PlayableDirector director,ILogicalTimelineSink sink,Func<double,double> fallbackAdvance,SolarPathPlacement placement=SolarPathPlacement.Surface){
            this.m_Placement=placement;
            this.Path=path??throw new ArgumentNullException(nameof(path));
            this.m_Camera=camera??throw new ArgumentNullException(nameof(camera));
            this.m_Bodies=bodies??throw new ArgumentNullException(nameof(bodies));
            this.m_FallbackAdvance=fallbackAdvance??(dt=>dt);
            this.Body=body;this.ClipId=clipId;
            this.m_Player=new LogicalPathPlayer(path,this,this);
            if(director!=null&&sink!=null)this.m_Timeline=LogicalTimelineDriver.Create(director,sink,new[]{new LogicalTimelineClipSpec(clipId,0,path.Duration)},"SolarSystem "+clipId);
        }

        public ILogicalPath Path{get;}
        public SolarBody Body{get;}
        public string ClipId{get;}
        public double Elapsed=>this.m_Player.Elapsed;
        public bool Finished=>this.m_Player.Finished;
        public string Failure=>this.m_Player.Failure;
        /// <summary>直前の差し出しで処理しきれなかった先読みの要点の数(診断用)。</summary>
        public int PendingKeypoints=>this.m_Player.PendingKeypoints;

        /// <summary>実時間 dt を要求し、許可された秒数だけ進める。先読みする長さは地表の実測の生成遅延に合わせる。</summary>
        public double Advance(double dt){
            if(this.m_Camera.Surface is ISolarSurfaceMotion motion&&double.IsFinite(motion.HorizonSeconds)&&motion.HorizonSeconds>=0)this.m_Player.HorizonSeconds=motion.HorizonSeconds;
            this.m_LastDelta=dt;this.m_TiltDelta=dt;
            double step=this.m_Player.Advance(dt);
            double requested=Math.Min(dt,Math.Max(0,this.Path.Duration-(this.Elapsed-step)));
            this.m_Waiting=requested>0&&step<requested*.999&&!string.IsNullOrEmpty((this.m_Camera.Surface as ISolarSurfaceMotion)?.MotionStatus);
            return step;
        }
        /// <summary>今の時刻を Timeline で評価し、受け手(監督クラス)へ渡す。Timeline が無ければ何もしない。</summary>
        public void Present(){this.m_Timeline?.Evaluate(this.Elapsed);}
        public void Abort(string reason){this.m_Player.Abort(reason);}
        /// <summary>実行時に作った Timeline を破棄する。</summary>
        public void Release(){this.m_Timeline?.Release();}

        /// <summary>時刻の将来姿勢(予測)。配置と同じ意図・同じ解決(地面の追従は <paramref name="seconds"/> 先の残りで当てる)。</summary>
        public SolarMotionPose Sample(double seconds){
            if(!this.Path.TryEvaluate(Math.Clamp(seconds,0,this.Path.Duration),out var intent))throw new InvalidOperationException("Path cannot be evaluated at "+seconds+" s.");
            return this.Preview(in intent,Math.Max(0,seconds-this.Elapsed));
        }
        /// <summary>時刻の姿勢へカメラを置く(配置)。地面の高さの追従をここで1回進める。</summary>
        public void Place(double seconds){
            if(!this.Path.TryEvaluate(Math.Clamp(seconds,0,this.Path.Duration),out var intent))throw new InvalidOperationException("Path cannot be evaluated at "+seconds+" s.");
            Read(in intent,out SolarBody body,out Double3 direction,out double altitude,out Q rotation);
            if(!this.m_Camera.TrySurfaceGround(body,direction,this.m_Bodies,out double raw))return;
            this.m_GroundLag=double.IsNaN(this.m_PlacedGround)?0:Math.Max(0,(this.m_PlacedGround-raw)*Math.Exp(-this.m_LastDelta/GroundFollowSeconds));
            this.m_PlacedGround=raw+this.m_GroundLag;this.m_LastDelta=0;
            this.m_Camera.ResolveSurfaceAt(body,direction,this.m_PlacedGround,altitude,rotation,this.m_Bodies,out Double3 offset,out L.Vector3 position,out Q world);
            if(this.m_Placement==SolarPathPlacement.Surface)this.m_Camera.PlaceResolvedOnSurface(body,offset,position,world);
            else this.m_Camera.PlaceResolvedRelative(body,offset,world,this.m_Bodies);
            // 生成を待っている間は、覆えている範囲で画面の視線を少し上げる(待ちが解けたら戻す)。経路の向きは変えない。
            this.m_Camera.StepWaitTilt(body,this.m_Waiting,false,this.m_TiltDelta,this.m_Bodies);
            this.m_TiltDelta=0;
        }
        /// <summary>意図の予測。<paramref name="ahead"/> 秒先では、地面の追従の残りを時定数で減らして当てる。</summary>
        public SolarMotionPose Preview(in LogicalPathIntent intent,double ahead=0){
            Read(in intent,out SolarBody body,out Double3 direction,out double altitude,out Q rotation);
            if(!this.m_Camera.TrySurfaceGround(body,direction,this.m_Bodies,out double ground))return this.m_Camera.PreviewOnSurface(body,direction,altitude,rotation,this.m_Bodies);
            ground+=this.m_GroundLag*Math.Exp(-ahead/GroundFollowSeconds);
            this.m_Camera.ResolveSurfaceAt(body,direction,ground,altitude,rotation,this.m_Bodies,out _,out L.Vector3 position,out Q world);
            return new SolarMotionPose(position,world);
        }
        private static void Read(in LogicalPathIntent intent,out SolarBody body,out Double3 direction,out double altitude,out Q rotation){
            if(intent.Placement!=LogicalPathPlacement.SurfaceAltitude||intent.AnchorKind!=LogicalPathAnchorKind.AnchorFixed)throw new NotSupportedException("SolarSystem surface paths use body-fixed surface intents.");
            body=(SolarBody)intent.Anchor;direction=SolarSystemMath.Read(intent.Direction);altitude=SolarSystemMath.Read(intent.Altitude);rotation=SolarSystemMath.UnityRotation(intent.Rotation);
        }

        LogicalPathPermit ILogicalPathGate.Request(ILogicalPath path,double pathSeconds,double requestedSeconds){
            if(!(this.m_Camera.Surface is ISolarSurfaceMotion))return LogicalPathPermit.Allow(Math.Clamp(this.m_FallbackAdvance(requestedSeconds),0,requestedSeconds));
            double allowed=this.m_Camera.AdvanceSurfacePath(this.Body,requestedSeconds,s=>this.Sample(pathSeconds+s));
            // 地表が進めない理由を返したら、待ち続けずに有限で終える。
            string failure=(this.m_Camera.Surface as ISolarSurfaceMotionFailure)?.MotionFailure;
            return string.IsNullOrEmpty(failure)?LogicalPathPermit.Allow(Math.Clamp(allowed,0,requestedSeconds)):LogicalPathPermit.Fail(failure);
        }

        /// <summary>先行カーソルの要点を、1フレームに1つだけ地表の任意先読みへ渡す(期限が近い順・寄与の大きい順に並んでいる)。</summary>
        int ILogicalPathLookahead.Offer(IReadOnlyList<LogicalPathKeypoint> keypoints){
            if(keypoints.Count==0)return 0;
            if(!(this.m_Camera.Surface is ISolarSurfaceLookahead lookahead))return 0;
            var first=keypoints[0];
            bool accepted=lookahead.Prefetch(this.Body,this.Preview(in first.Intent,first.Slack),first.Slack);
            return accepted?keypoints.Count-1:keypoints.Count;
        }
    }
}
