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
    public sealed class SolarSurfacePathPlayback:ILogicalPathGate,ILogicalPathLookahead{
        private readonly SolarSystemCameraController m_Camera;
        private readonly SolarSystemCameraController.IBodyState m_Bodies;
        private readonly LogicalPathPlayer m_Player;
        private readonly LogicalTimelineDriver m_Timeline;
        private readonly Func<double,double> m_FallbackAdvance;

        /// <param name="fallbackAdvance">地表が移動許可を持たないとき(テスト用の地表など)、要求秒数から進める秒数を返す。</param>
        public SolarSurfacePathPlayback(ILogicalPath path,SolarBody body,string clipId,SolarSystemCameraController camera,SolarSystemCameraController.IBodyState bodies,PlayableDirector director,ILogicalTimelineSink sink,Func<double,double> fallbackAdvance){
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
            return this.m_Player.Advance(dt);
        }
        /// <summary>今の時刻を Timeline で評価し、受け手(監督クラス)へ渡す。Timeline が無ければ何もしない。</summary>
        public void Present(){this.m_Timeline?.Evaluate(this.Elapsed);}
        public void Abort(string reason){this.m_Player.Abort(reason);}
        /// <summary>実行時に作った Timeline を破棄する。</summary>
        public void Release(){this.m_Timeline?.Release();}

        /// <summary>時刻の将来姿勢(予測)。配置と同じ意図・同じ解決。</summary>
        public SolarMotionPose Sample(double seconds){
            if(!this.Path.TryEvaluate(Math.Clamp(seconds,0,this.Path.Duration),out var intent))throw new InvalidOperationException("Path cannot be evaluated at "+seconds+" s.");
            return this.Preview(in intent);
        }
        /// <summary>時刻の姿勢へカメラを置く(配置)。</summary>
        public void Place(double seconds){
            if(!this.Path.TryEvaluate(Math.Clamp(seconds,0,this.Path.Duration),out var intent))throw new InvalidOperationException("Path cannot be evaluated at "+seconds+" s.");
            Read(in intent,out SolarBody body,out Double3 direction,out double altitude,out Q rotation);
            this.m_Camera.PlaceOnSurface(body,direction,altitude,rotation,this.m_Bodies);
        }
        public SolarMotionPose Preview(in LogicalPathIntent intent){
            Read(in intent,out SolarBody body,out Double3 direction,out double altitude,out Q rotation);
            return this.m_Camera.PreviewOnSurface(body,direction,altitude,rotation,this.m_Bodies);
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
            bool accepted=lookahead.Prefetch(this.Body,this.Preview(in first.Intent),first.Slack);
            return accepted?keypoints.Count-1:keypoints.Count;
        }
    }
}
