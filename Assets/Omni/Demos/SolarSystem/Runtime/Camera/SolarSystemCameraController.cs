using System;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;
using V=UnityEngine.Vector3;

namespace Omni.SolarSystem{
    /// <summary>1フレーム分の操作入力。SolarSystemDirector が Input System から作り、EditMode テストは直接作ります。</summary>
    public struct SolarSystemInputSnapshot{
        /// <summary>移動（x=右、y=上、z=前、各 −1〜1）。</summary>
        public V Move;
        /// <summary>視点回転に使うマウス移動量（画素）。右ボタンを押している間だけ非ゼロ。</summary>
        public Vector2 LookDelta;
        /// <summary>左ドラッグで周回するためのマウス移動量（画素）。追従中の天体のまわりを回します（自由飛行では無視）。</summary>
        public Vector2 OrbitDelta;
        /// <summary>ホイールの段数（上が正）。追従中は天体との距離（上で近づく）、自由飛行では移動速度の係数を変えます。</summary>
        public float Scroll;
        public bool Boost;
        /// <summary>移動先の天体（null なら要求なし）。</summary>
        public SolarBody? Jump;
        /// <summary>追従を解除して自由飛行へ戻す要求。</summary>
        public bool Release;
        /// <summary>遠景へ移動します（Sun: 太陽全体、惑星: その軌道全体）。</summary>
        public SolarBody? Overview;
        /// <summary>実時間の経過秒。</summary>
        public float DeltaTime;
    }

    /// <summary>
    /// SolarSystem デモのカメラ操作（自由飛行・天体へのジャンプ・追従）。位置は LogicalWorld 空間の Logical Vector3（メートル）が正本で、
    /// 追従中は「天体位置 + オフセット」を Logical のまま加算するので、時間倍率が高く天体が高速に動いても天体に対してカメラは揺れません。
    /// 向きは表示境界の値なので Unity の Quaternion で持ちます（ヨー軸は黄道北 = Unity の +Y）。
    /// 速度は最寄りの天体の表面までの高度に比例します（表面に近づくほど遅くなり、実寸でも操作できる）。
    /// </summary>
    public sealed class SolarSystemCameraController{
        public enum Mode{Free,Travel,Follow}
        /// <summary>ジャンプの所要時間（秒、実時間）。</summary>
        public const double TravelSeconds=2.5;
        public const double MinimumSpeedFactor=0.005,MaximumSpeedFactor=50,DefaultSpeedFactor=0.5;
        public const double MinimumSpeed=1,MaximumSpeed=1e13;
        private const float LookDegreesPerPixel=0.12f;
        private const float OrbitDegreesPerPixel=0.25f;
        /// <summary>周回中のホイール 1 段あたりの距離の倍率。</summary>
        public const double ZoomStep=1.2;

        private L.Vector3 m_Position;
        private Q m_Rotation=Q.identity;
        private Mode m_Mode=Mode.Free;
        private SolarBody m_Target=SolarBody.Earth;
        private Double3 m_Offset,m_TravelStartOffset,m_TravelEndOffset;
        private Q m_TravelStartRotation;
        private double m_TravelElapsed,m_TravelDuration=TravelSeconds;
        private bool m_RingTravel;
        private bool m_GasInteriorAllowed;
        internal double GasCinematicSeconds=>this.m_TravelElapsed;
        internal Double3 GasEntryDirection{get{double angle=Math.Atan2(this.m_RingOffset.Z,this.m_RingOffset.X)+210/this.m_RingRadius+Math.PI;return new Double3(Math.Cos(angle),0,Math.Sin(angle));}}
        internal static bool IsGasGiant(SolarBody body)=>body==SolarBody.Jupiter||body==SolarBody.Saturn||body==SolarBody.Uranus||body==SolarBody.Neptune;
        private double BodyMinimumRadius(SolarBody body,IBodyState bodies)=>IsGasGiant(body)&&(this.CloudApproachEnabled||this.m_GasInteriorAllowed)?Math.Max(1,bodies.Radius(body)-60000):bodies.Radius(body)*(1+this.AltitudeFloor(body));
        private Double3 m_RingStartLocal,m_RingOffset;
        private double m_RingRadius,m_RingEndDistance;
        private double m_SpeedFactor=DefaultSpeedFactor;
        private double m_FreeMotionSpeed=double.NaN;

        /// <summary>最低高度（赤道半径に対する比）。天体表面へ入らないよう、通常は |C−P| ≥ R(1+比) を保ちます。明示的なガス内部飛行のみ−60kmまで許します（地形の天体は地面基準、<see cref="Surface"/>）。</summary>
        public double MinimumAltitudeFraction{get;set;}=0.02;
        /// <summary>探索開始後は巨大惑星の雲頂近傍まで許す。固体地表の接地とは区別する。</summary>
        public bool CloudApproachEnabled{get;set;}
        private double AltitudeFloor(SolarBody body)=>this.CloudApproachEnabled&&
            (body==SolarBody.Jupiter||body==SolarBody.Saturn||body==SolarBody.Uranus||body==SolarBody.Neptune)?0.0001:this.MinimumAltitudeFraction;
        /// <summary>
        /// 地表（VG の地形）の問い合わせ口。地形が有効な天体では、ズーム・移動の速さ・最低高度を地面からの高度で決め、目の高さまで降りられます。
        /// null（または地形の無い天体）なら従来どおり。
        /// </summary>
        public ISolarSurfaceProbe Surface{get;set;}
        /// <summary>天体固定座標の回転。地形の天体の近くでカメラを天体と一緒に回します（無ければ回しません）。</summary>
        public ISolarBodyFrames Frames{get;set;}
        /// <summary>天体と一緒に回り始める高度と、やめる高度（赤道半径に対する比。間はヒステリシス）。</summary>
        public const double BodyLockAltitudeRadii=1.0,BodyUnlockAltitudeRadii=1.5;
        /// <summary>地形の天体での移動の速さの下限の高度（メートル）。地上の目の高さでも歩ける速さにします。</summary>
        public const double SurfaceMinimumSpeedAltitude=0.5;
        private bool m_BodyLocked;
        private Double3 m_LocalOffset;
        private Q m_LocalRotation=Q.identity;
        private bool m_RingFreeLocked;
        private double m_RingFreeCarryWeight;
        private Double3 m_RingFreeLocal;
        private Q m_RingFreeRotation=Q.identity;
        /// <summary>追従中の天体と一緒に回っているか（天体固定座標でカメラを保持しているか）。</summary>
        public bool BodyLocked=>this.m_BodyLocked;
        public L.Vector3 Position=>this.m_Position;
        public Q Rotation=>this.m_Rotation;
        public Mode CurrentMode=>this.m_Mode;
        public SolarBody Target=>this.m_Target;
        public double SpeedFactor=>this.m_SpeedFactor;
        /// <summary>直近のフレームで使った移動速度（メートル/秒、Boost 込み）。HUD 表示用。</summary>
        public double LastSpeed{get;private set;}

        public void Place(L.Vector3 position,Q rotation){Exploration.SaturnRingAppearance.MotionRevision++;this.m_Position=position;this.m_Rotation=Normalize(rotation);this.m_Mode=Mode.Free;this.m_BodyLocked=false;this.m_RingFreeLocked=false;this.m_FreeMotionSpeed=double.NaN;}
        /// <summary>位置と操作モードを変えずに向きだけを設定します（受入の固定ショットで天体の縁を画面に入れるため）。</summary>
        public void SetRotation(Q rotation){
            this.m_Rotation=Normalize(rotation);
            if(this.m_BodyLocked&&this.Frames!=null){this.StoreLocal(this.m_Target);}
            if(this.m_RingFreeLocked&&this.Frames!=null){this.m_RingFreeRotation=Normalize(Q.Inverse(BodyRotation(this.Frames.BodyToWorld(SolarBody.Saturn)))*this.m_Rotation);}
        }

        /// <summary>カメラの状態（位置・向き・追従・速度係数）。大きさ比較から戻るときに復元します。移動中は途中の位置で自由飛行にします。</summary>
        public readonly struct State{
            public readonly Mode Mode;public readonly SolarBody Target;public readonly Double3 Offset;
            public readonly L.Vector3 Position;public readonly Q Rotation;public readonly double SpeedFactor;
            public State(Mode mode,SolarBody target,Double3 offset,L.Vector3 position,Q rotation,double speedFactor){
                this.Mode=mode;this.Target=target;this.Offset=offset;this.Position=position;this.Rotation=rotation;this.SpeedFactor=speedFactor;
            }
        }

        public State Save()=>new State(this.m_Mode==Mode.Travel?Mode.Free:this.m_Mode,this.m_Target,this.m_Offset,this.m_Position,this.m_Rotation,this.m_SpeedFactor);

        public void Restore(State state){
            Exploration.SaturnRingAppearance.MotionRevision++;
            this.m_Mode=state.Mode;this.m_Target=state.Target;this.m_Offset=state.Offset;this.m_GasInteriorAllowed=IsGasGiant(state.Target)&&state.Offset.Length<SolarSystemEphemeris.RadiiMeters(state.Target).X*(1+this.AltitudeFloor(state.Target));this.m_RingTravel=false;
            this.m_Position=state.Position;this.m_Rotation=state.Rotation;this.m_SpeedFactor=state.SpeedFactor;
            this.m_BodyLocked=false;this.m_RingFreeLocked=false;this.m_FreeMotionSpeed=double.NaN;
        }

        /// <summary>向きだけを、与えた方向（Unity 座標、黄道北を上）へ向けます。位置とモードは変えません（名場面で別の天体を追うため）。</summary>
        public void AimAlong(Double3 direction){if(direction.Length>0){this.SetRotation(LookAt(direction));}}

        /// <summary>天体から見た配置でカメラを置き、その天体を追従します（受入の固定ショットと自動化で使います）。</summary>
        public void PlaceRelative(SolarBody target,Double3 offset,IBodyState bodies){
            Exploration.SaturnRingAppearance.MotionRevision++;
            this.m_FreeMotionSpeed=double.NaN;
            this.m_Target=target;this.m_GasInteriorAllowed=IsGasGiant(target)&&offset.Length<bodies.Radius(target)*(1+this.AltitudeFloor(target));this.m_Offset=offset;this.m_Mode=Mode.Follow;this.m_BodyLocked=false;
            this.m_Position=SolarSystemMath.Add(bodies.Position(target),SolarSystemMath.Vector(offset));
            this.m_Rotation=LookAt(-offset);
            this.UpdateBodyLock(bodies);
        }

        /// <summary>
        /// 地形の天体の、天体固定座標の点の真上に置き、天体と一緒に回します（地表の固定の姿勢・着陸の演出で使います）。
        /// localDirection は天体固定座標の方向、altitude は地面からの高度（メートル）、forwardLocal / upLocal は天体固定座標での視線と上の向き。
        /// 地面の高さが分からなければ、地面が取りうる最大の半径の上に置きます。
        /// </summary>
        public void PlaceOnSurface(SolarBody target,Double3 localDirection,double altitude,Double3 forwardLocal,Double3 upLocal,IBodyState bodies){
            this.PlaceOnSurface(target,localDirection,altitude,LocalRotation(forwardLocal,upLocal),bodies);
        }
        /// <summary>天体固定座標の向き <paramref name="localRotation"/> で地表の点の真上に置きます(経路の意図をそのまま置く)。地面の高さが取れなければ動かしません。</summary>
        public void PlaceOnSurface(SolarBody target,Double3 localDirection,double altitude,Q localRotation,IBodyState bodies){
            if(!this.TryResolveSurface(target,localDirection,altitude,localRotation,bodies,out Double3 offset,out L.Vector3 position,out Q rotation))return;
            this.PlaceResolvedOnSurface(target,offset,position,rotation);
        }
        /// <summary>解決済みの姿勢で、天体固定座標に置いて天体と一緒に回します(地表の経路の配置)。</summary>
        public void PlaceResolvedOnSurface(SolarBody target,Double3 offset,L.Vector3 position,Q rotation){
            this.m_Target=target;this.m_Mode=Mode.Follow;
            this.m_Offset=offset;this.m_Position=position;this.m_Rotation=Normalize(rotation);
            this.m_BodyLocked=true;
            this.StoreLocal(target);
        }
        /// <summary>解決済みの姿勢で、天体を追従して置きます(天体固定に固めるかは近さで決める <see cref="PlaceRelative"/> と同じ。探索の降下・離脱)。</summary>
        public void PlaceResolvedRelative(SolarBody target,Double3 offset,Q rotation,IBodyState bodies){
            this.PlaceRelative(target,offset,bodies);
            this.SetRotation(rotation);
        }

        /// <summary>
        /// 天体固定座標の方向の地面の半径。メッシュの天体はメッシュ(取れなければ false)、地形の天体は <see cref="ISolarSurfaceProbe.TryGroundRadius"/>
        /// (高さが未着なら取りうる最大の半径)、地表の無い天体(ガス惑星など)は天体の半径。
        /// </summary>
        public bool TrySurfaceGround(SolarBody target,Double3 localDirection,IBodyState bodies,out double ground){
            Double3 direction=localDirection.Normalized;
            ground=bodies.Radius(target);
            if(this.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(target)){
                mesh.SampleMesh(target,direction,out ground);
                return ground>0&&!double.IsNaN(ground)&&!double.IsInfinity(ground);
            }
            if(this.Surface!=null&&(this.Surface.TryGroundRadius(target,direction,out double radius)||radius>0)){ground=radius;}
            return true;
        }
        /// <summary>地面の半径 <paramref name="ground"/> を与えて、地表の意図を世界の姿勢にします(<see cref="TryResolveSurface"/> の後半)。</summary>
        public void ResolveSurfaceAt(SolarBody target,Double3 localDirection,double ground,double altitude,Q localRotation,IBodyState bodies,out Double3 offset,out L.Vector3 position,out Q rotation){
            if(this.Frames==null){throw new InvalidOperationException("天体固定座標の回転（Frames）がありません。");}
            Matrix3 toWorld=this.Frames.BodyToWorld(target);
            offset=toWorld*(localDirection.Normalized*(ground+Math.Max(0,altitude)));
            position=SolarSystemMath.Add(bodies.Position(target),SolarSystemMath.Vector(offset));
            Double3 forward=toWorld*SolarSystemMath.ToDouble3(localRotation*Vector3.forward),up=toWorld*SolarSystemMath.ToDouble3(localRotation*Vector3.up);
            rotation=Normalize(Q.LookRotation(SolarSystemMath.ToVector3(forward.Normalized),SolarSystemMath.ToVector3(up.Normalized)));
        }

        /// <summary>天体固定座標の視線と上の向きから、天体固定座標での回転を作ります。</summary>
        public static Q LocalRotation(Double3 forwardLocal,Double3 upLocal)=>Normalize(Q.LookRotation(SolarSystemMath.ToVector3(forwardLocal.Normalized),SolarSystemMath.ToVector3(upLocal.Normalized)));

        /// <summary>
        /// 地表の意図(天体固定の方向・地面からの高度・天体固定の向き)を、今の地面の高さと天体の姿勢で世界の位置・向きにします。
        /// 予測(<see cref="PreviewOnSurface(SolarBody,Double3,double,Q,IBodyState)"/>)と配置(<see cref="PlaceOnSurface(SolarBody,Double3,double,Q,IBodyState)"/>)が
        /// 同じ地面の高さ(<see cref="TrySurfaceGround"/>)を使うための唯一の解決。
        /// メッシュの天体で地面が取れないときは false(以前の配置と同じく動かさない)。
        /// </summary>
        public bool TryResolveSurface(SolarBody target,Double3 localDirection,double altitude,Q localRotation,IBodyState bodies,out Double3 offset,out L.Vector3 position,out Q rotation){
            if(this.Frames==null){throw new InvalidOperationException("天体固定座標の回転（Frames）がありません。");}
            offset=default;position=default;rotation=Q.identity;
            if(!this.TrySurfaceGround(target,localDirection,bodies,out double ground))return false;
            this.ResolveSurfaceAt(target,localDirection,ground,altitude,localRotation,bodies,out offset,out position,out rotation);
            return true;
        }

        /// <summary>天体の位置・半径の参照（SolarSystemDirector の現在フレーム）。</summary>
        public interface IBodyState{
            L.Vector3 Position(SolarBody body);
            double Radius(SolarBody body);
        }

        private SolarSystemCameraController m_PredictionCamera;
        private float m_PendingZoom;
        private Vector2 m_PendingOrbit;
        private bool m_ManualMotionActive;
        /// <summary>手動操作で地表の生成を待つ間、視線を少し上げる演出(<see cref="SolarWaitTilt"/>)。</summary>
        private readonly SolarWaitTilt m_WaitTilt=new SolarWaitTilt();
        /// <summary>手動操作の待ちの演出で今足している角度(度、診断用)。</summary>
        public double WaitTiltDegrees=>this.m_WaitTilt.Degrees;
        public double RequestedSpeed{get;private set;}
        /// <summary>UIの要求経路と予測を分離し、停止中も同じ移動意図を先読みする。</summary>
        public void Update(SolarSystemInputSnapshot input,IBodyState bodies){
            if(!(this.Surface is ISolarSurfaceMotion motion)||input.DeltaTime<=0||input.Jump.HasValue||input.Release){
                if(input.Jump.HasValue||input.Release){if(input.Release)(this.Surface as ISolarSurfacePrewarm)?.CancelPrewarm();this.CancelPendingSurfaceInput();motionReset();}
                this.UpdateUnconstrained(input,bodies);return;
            }
            if(this.m_Mode==Mode.Follow){
                if(input.Scroll!=0&&Math.Sign(input.Scroll)!=Math.Sign(this.m_PendingZoom))this.m_PendingZoom=0;
                this.m_PendingZoom+=input.Scroll;
                if(input.OrbitDelta!=Vector2.zero&&Vector2.Dot(input.OrbitDelta,this.m_PendingOrbit)<0)this.m_PendingOrbit=Vector2.zero;
                this.m_PendingOrbit+=input.OrbitDelta;
                input.Scroll=this.m_PendingZoom;input.OrbitDelta=this.m_PendingOrbit;
            }
            double dt=input.DeltaTime;
            if(this.m_Mode!=Mode.Travel&&input.Move.sqrMagnitude<1e-8f&&input.Scroll==0&&input.OrbitDelta==Vector2.zero){
                this.UpdateUnconstrained(input,bodies);this.LastSpeed=0;this.RequestedSpeed=0;
                if(this.m_ManualMotionActive){motion.CancelMotion();this.m_ManualMotionActive=false;}
                // 止まったら、待ちの演出で上げた視線を(覆えている範囲で)元へ戻す。
                this.StepWaitTilt(this.ManualBody(bodies),false,input.LookDelta!=Vector2.zero,dt,bodies);
                return;
            }
            this.m_ManualMotionActive=true;
            SolarBody body=this.ManualBody(bodies);
            if(this.m_PredictionCamera==null)this.m_PredictionCamera=(SolarSystemCameraController)this.MemberwiseClone();
            SolarMotionPose Sample(double seconds){
                var prediction=this.m_PredictionCamera;prediction.CopyPredictionState(this);
                var future=input;future.DeltaTime=(float)seconds;
                future.LookDelta=input.LookDelta;
                future.Scroll=input.Scroll*(float)Math.Clamp(seconds/dt,0,1);
                future.OrbitDelta=input.OrbitDelta*(float)Math.Clamp(seconds/dt,0,4);
                prediction.UpdateUnconstrained(future,bodies);
                return new SolarMotionPose(prediction.Position,prediction.Rotation);
            }
            var start=Sample(0);var wanted=Sample(dt);
            this.RequestedSpeed=SolarSystemMath.Difference(wanted.Position,start.Position).Length/dt;
            double allowed=motion.AdvanceMotion(body,dt,Sample,this.m_Mode==Mode.Travel?SolarMotionKind.Path:SolarMotionKind.Manual),fraction=Math.Clamp(allowed/dt,0,1);
            var accepted=input;accepted.DeltaTime=(float)allowed;accepted.Scroll*=(float)fraction;accepted.OrbitDelta*=(float)fraction;
            this.UpdateUnconstrained(accepted,bodies);
            this.m_PendingZoom-=accepted.Scroll;this.m_PendingOrbit-=accepted.OrbitDelta;
            this.LastSpeed=this.RequestedSpeed*fraction;
            // 地表の生成を待って進めなかった間は、覆えている範囲で視線を少し上げる(待ちが解けたら戻す)。旅行は経路が向きを決めるので重ねない。
            bool waiting=this.m_Mode!=Mode.Travel&&fraction<.999&&!string.IsNullOrEmpty(motion.MotionStatus);
            this.StepWaitTilt(body,waiting,input.LookDelta!=Vector2.zero,dt,bodies);
            void motionReset(){(this.Surface as ISolarSurfaceMotion)?.CancelMotion();}
        }
        private SolarBody ManualBody(IBodyState bodies){
            SolarBody body=this.m_Target;
            if(this.m_Mode==Mode.Free)this.SurfaceAltitude(this.m_Position,bodies,out body);
            return body;
        }
        /// <summary>
        /// 待ちの演出を1フレーム進める(手動操作と、監督クラスの自動移動から呼ぶ)。角度は画面に映す向き(<see cref="RenderRotation"/>)にだけ重ね、
        /// カメラ制御の向き(移動の向き・先読み・進んでよいかの判定)には入れない(視線を上げても進む向きは上へ曲がらない)。
        /// 利用者が視線を動かしたら、その時の見た目の向きを利用者の向きとして引き継いでやめる。
        /// </summary>
        public void StepWaitTilt(SolarBody body,bool waiting,bool userLooked,double dt,IBodyState bodies){
            if(userLooked){this.ReleaseWaitTilt();return;}
            if(!waiting&&this.m_WaitTilt.Degrees<=0)return;
            Q current=this.m_Rotation;
            var coverage=this.Surface as ISolarSurfaceCoverage;
            this.m_WaitTilt.Step(waiting,dt,next=>coverage==null||coverage.IsViewCovered(body,new SolarMotionPose(this.m_Position,SolarWaitTilt.Pitch(current,next))));
        }
        /// <summary>演出をやめ、今の見た目の向きをカメラ制御の向きとして残す。</summary>
        public void ReleaseWaitTilt(){
            if(this.m_WaitTilt.Degrees>0)this.SetRotation(SolarWaitTilt.Pitch(this.m_Rotation,this.m_WaitTilt.Degrees));
            this.m_WaitTilt.Cancel();
        }
        /// <summary>画面に映す向き。カメラ制御の向きに、待ちの演出の角度を重ねたもの。</summary>
        public Q RenderRotation=>this.m_WaitTilt.Degrees>0?SolarWaitTilt.Pitch(this.m_Rotation,this.m_WaitTilt.Degrees):this.m_Rotation;
        private void CopyPredictionState(SolarSystemCameraController source){this.m_Position=source.m_Position;this.m_Rotation=source.m_Rotation;this.m_Mode=source.m_Mode;this.m_Target=source.m_Target;this.m_Offset=source.m_Offset;this.m_TravelStartOffset=source.m_TravelStartOffset;this.m_TravelEndOffset=source.m_TravelEndOffset;this.m_TravelStartRotation=source.m_TravelStartRotation;this.m_TravelElapsed=source.m_TravelElapsed;this.m_TravelDuration=source.m_TravelDuration;this.m_RingTravel=source.m_RingTravel;this.m_GasInteriorAllowed=source.m_GasInteriorAllowed;this.m_RingStartLocal=source.m_RingStartLocal;this.m_RingOffset=source.m_RingOffset;this.m_RingRadius=source.m_RingRadius;this.m_RingEndDistance=source.m_RingEndDistance;this.m_SpeedFactor=source.m_SpeedFactor;this.m_FreeMotionSpeed=source.m_FreeMotionSpeed;this.m_BodyLocked=source.m_BodyLocked;this.m_LocalOffset=source.m_LocalOffset;this.m_LocalRotation=source.m_LocalRotation;this.m_RingFreeLocked=source.m_RingFreeLocked;this.m_RingFreeCarryWeight=source.m_RingFreeCarryWeight;this.m_RingFreeLocal=source.m_RingFreeLocal;this.m_RingFreeRotation=source.m_RingFreeRotation;this.Surface=source.Surface;this.Frames=source.Frames;this.CloudApproachEnabled=source.CloudApproachEnabled;this.MinimumAltitudeFraction=source.MinimumAltitudeFraction;}
        /// <summary>Directorの自動経路も手動と同じ地表生成ゲートを通す。</summary>
        public double AdvanceSurfacePath(SolarBody body,double dt,Func<double,SolarMotionPose> sample){
            this.CancelPendingSurfaceInput();
            double allowed=this.Surface is ISolarSurfaceMotion motion?motion.AdvanceMotion(body,dt,sample,SolarMotionKind.Path):dt;
            if(dt>0){this.RequestedSpeed=SolarSystemMath.Difference(sample(dt).Position,sample(0).Position).Length/dt;this.LastSpeed=SolarSystemMath.Difference(sample(allowed).Position,sample(0).Position).Length/dt;}
            return allowed;
        }
        /// <summary>自動経路への切替で、未消化の手動入力だけを取り消す。経路の進行時計はリセットしない。</summary>
        public void CancelPendingSurfaceInput(){this.m_PendingZoom=0;this.m_PendingOrbit=Vector2.zero;this.m_ManualMotionActive=false;}
        /// <summary>PlaceOnSurfaceと同じ境界計算で将来姿勢を返す。実カメラ・モードを書き換えない。</summary>
        public SolarMotionPose PreviewOnSurface(SolarBody body,Double3 direction,double altitude,Double3 forward,Double3 up,IBodyState bodies)=>
            this.PreviewOnSurface(body,direction,altitude,LocalRotation(forward,up),bodies);
        /// <summary>
        /// 配置と同じ解決(<see cref="TryResolveSurface"/>)で将来姿勢を返す。メッシュの地面がまだ取れない予測だけは、
        /// 先読みを止めないよう、地面の上界(<see cref="ISolarSurfaceProbe.TryGroundRadius"/>)で代わりに求める。
        /// </summary>
        public SolarMotionPose PreviewOnSurface(SolarBody body,Double3 direction,double altitude,Q localRotation,IBodyState bodies){
            if(this.TryResolveSurface(body,direction,altitude,localRotation,bodies,out _,out L.Vector3 position,out Q rotation))return new SolarMotionPose(position,rotation);
            direction=direction.Normalized;double ground=bodies.Radius(body);
            if(this.Surface!=null)this.Surface.TryGroundRadius(body,direction,out ground);
            Matrix3 frame=this.Frames.BodyToWorld(body);
            position=SolarSystemMath.Add(bodies.Position(body),SolarSystemMath.Vector(frame*(direction*(ground+Math.Max(0,altitude)))));
            rotation=Normalize(Q.LookRotation(SolarSystemMath.ToVector3((frame*SolarSystemMath.ToDouble3(localRotation*Vector3.forward)).Normalized),SolarSystemMath.ToVector3((frame*SolarSystemMath.ToDouble3(localRotation*Vector3.up)).Normalized)));
            return new SolarMotionPose(position,rotation);
        }
        private void UpdateUnconstrained(SolarSystemInputSnapshot input,IBodyState bodies){
            if(bodies==null){throw new ArgumentNullException(nameof(bodies));}
            if(this.m_Mode==Mode.Follow&&this.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(this.m_Target)&&!mesh.TryMeshUpperBound(this.m_Target,out _)&&!input.Release)return;
            double dt=Math.Max(0,(double)input.DeltaTime);
            if(this.m_RingFreeLocked&&this.m_Mode==Mode.Free&&this.Frames!=null){
                Matrix3 frame=this.Frames.BodyToWorld(SolarBody.Saturn);
                var carried=SolarSystemMath.Add(bodies.Position(SolarBody.Saturn),SolarSystemMath.Vector(frame*this.m_RingFreeLocal));
                this.m_Position=SolarSystemMath.Add(this.m_Position,SolarSystemMath.Vector(SolarSystemMath.Difference(carried,this.m_Position)*this.m_RingFreeCarryWeight));
                this.m_Rotation=Normalize(Q.Slerp(this.m_Rotation,BodyRotation(frame)*this.m_RingFreeRotation,(float)this.m_RingFreeCarryWeight));
            }
            // 天体と一緒に回っている間は、前のフレームの天体固定座標の配置から、今の天体の向きでの位置と向きを作り直してから操作を加えます。
            if(this.m_BodyLocked&&this.m_Mode==Mode.Follow&&this.Frames!=null){this.RestoreLocal(bodies);}
            if(Math.Abs(input.Scroll)>0){
                if(this.m_Mode==Mode.Follow){this.Zoom(input.Scroll,bodies);}
                else{this.m_SpeedFactor=Math.Clamp(this.m_SpeedFactor*Math.Pow(1.65,Math.Sign(input.Scroll)),MinimumSpeedFactor,MaximumSpeedFactor);}
            }
            if(input.OrbitDelta!=Vector2.zero&&this.m_Mode==Mode.Follow){this.Orbit(input.OrbitDelta,bodies);}
            if(input.Jump.HasValue){this.BeginTravel(input.Jump.Value,bodies);}
            if(input.Release&&this.m_Mode!=Mode.Free){this.m_Mode=Mode.Free;}
            this.Look(input.LookDelta);
            switch(this.m_Mode){
                case Mode.Travel:this.UpdateTravel(dt,bodies,input.LookDelta!=Vector2.zero);break;
                case Mode.Follow:this.UpdateFollow(input,dt,bodies);break;
                default:this.UpdateFree(input,dt,bodies);break;
            }
            this.UpdateBodyLock(bodies);
            double ringDistance=this.m_Mode==Mode.Free?this.RingDistance(this.m_Position,bodies):double.PositiveInfinity;
            this.m_RingFreeLocked=this.m_Mode==Mode.Free&&this.Frames!=null&&ringDistance<60000;
            this.m_RingFreeCarryWeight=this.m_RingFreeLocked?RingEase(1-ringDistance/60000):0;
            if(this.m_RingFreeLocked){
                Matrix3 frame=this.Frames.BodyToWorld(SolarBody.Saturn);
                this.m_RingFreeLocal=frame.Transposed*SolarSystemMath.Difference(this.m_Position,bodies.Position(SolarBody.Saturn));
                this.m_RingFreeRotation=Normalize(Q.Inverse(BodyRotation(frame))*this.m_Rotation);
            }
        }

        // 地形の天体の近く（高度 < BodyLockAltitudeRadii·R）で追従しているときは、天体固定座標でカメラを保持します（地表が足元で流れない）。
        private void UpdateBodyLock(IBodyState bodies){
            bool eligible=this.m_Mode==Mode.Follow&&this.Frames!=null&&((this.Surface!=null&&this.Surface.IsSurfaceBody(this.m_Target))||(IsGasGiant(this.m_Target)&&this.m_GasInteriorAllowed));
            if(!eligible){this.m_BodyLocked=false;return;}
            double radius=bodies.Radius(this.m_Target);
            double altitude=this.m_Offset.Length-radius;
            if(!this.m_BodyLocked&&altitude<BodyLockAltitudeRadii*radius){this.m_BodyLocked=true;}
            else if(this.m_BodyLocked&&altitude>BodyUnlockAltitudeRadii*radius){this.m_BodyLocked=false;}
            if(this.m_BodyLocked){this.StoreLocal(this.m_Target);}
        }

        private void StoreLocal(SolarBody target){
            Matrix3 toWorld=this.Frames.BodyToWorld(target);
            this.m_LocalOffset=toWorld.Transposed*this.m_Offset;
            this.m_LocalRotation=Normalize(Q.Inverse(BodyRotation(toWorld))*this.m_Rotation);
        }

        private void RestoreLocal(IBodyState bodies){
            Matrix3 toWorld=this.Frames.BodyToWorld(this.m_Target);
            this.m_Offset=toWorld*this.m_LocalOffset;
            this.m_Rotation=Normalize(BodyRotation(toWorld)*this.m_LocalRotation);
            this.m_Position=SolarSystemMath.Add(bodies.Position(this.m_Target),SolarSystemMath.Vector(this.m_Offset));
        }

        private static Q BodyRotation(Matrix3 toWorld){
            toWorld.ToQuaternion(out double x,out double y,out double z,out double w);
            return Normalize(new Q((float)x,(float)y,(float)z,(float)w));
        }

        /// <summary>
        /// 地形の天体なら、offset（天体中心からの Unity 座標）の向きの地面の半径（メートル）を ground に入れて true。
        /// 地面の高さがまだ分からない所は、地面が取りうる最大の半径（下りすぎない側）。地形の無い天体は false。
        /// </summary>
        public bool TryGroundRadius(SolarBody body,Double3 offset,out double ground){
            ground=0;
            if(this.Surface==null||this.Frames==null){return false;}
            if(this.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(body)){
                Double3 meshLocal=this.Frames.BodyToWorld(body).Transposed*offset;
                mesh.SampleMesh(body,meshLocal,out ground);
                return ground>0&&!double.IsNaN(ground)&&!double.IsInfinity(ground);
            }
            if(!this.Surface.IsSurfaceBody(body)){return false;}
            Double3 local=this.Frames.BodyToWorld(body).Transposed*offset;
            double length=local.Length;
            if(!(length>0)){return false;}
            this.Surface.TryGroundRadius(body,local*(1/length),out ground);
            return true;
        }

        /// <summary>天体 body の表面からの高度（地形の天体は地面から、他は赤道半径の球から）。</summary>
        public double AltitudeAbove(SolarBody body,Double3 offset,IBodyState bodies){
            if(this.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(body)){
                if(this.Frames==null)return double.NaN;
                var status=mesh.SampleMesh(body,this.Frames.BodyToWorld(body).Transposed*offset,out double radius);
                return status==SolarMeshGroundStatus.Hit&&radius>0&&double.IsFinite(radius)?offset.Length-radius:double.NaN;
            }
            return this.TryGroundRadius(body,offset,out double ground)?offset.Length-ground:offset.Length-bodies.Radius(body);
        }

        /// <summary>現在の位置・姿勢を保ったまま、選択天体を周回中心へ引き継ぐ。移動中の手動操作にも使う。</summary>
        public void FollowFromCurrent(SolarBody target,IBodyState bodies){
            this.m_Target=target;this.m_Offset=SolarSystemMath.Difference(this.m_Position,bodies.Position(target));
            this.m_Mode=Mode.Follow;this.m_BodyLocked=false;
        }

        /// <summary>追従中の天体のまわりを周回します。ヨーは黄道北まわり、ピッチはカメラの右軸まわりで、天体を向いたまま回ります。</summary>
        public void Orbit(Vector2 delta,IBodyState bodies){
            if(delta==Vector2.zero||this.m_Mode!=Mode.Follow){return;}
            if(this.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(this.m_Target)&&!mesh.TryMeshUpperBound(this.m_Target,out _))return;
            // 距離は倍精度で保ち（float の長さだと周回のたびに数 m ずつずれる）、向きだけを float で回します。
            double length=this.m_Offset.Length;
            if(!(length>0)){return;}
            V direction=SolarSystemMath.ToVector3(this.m_Offset*(1.0/length));
            // 地形の天体では、角度を地面からの高度に比例させます（地上の近くで 1 画素あたり何 km も動かない）。
            float degreesPerPixel=OrbitDegreesPerPixel;
            if(this.TryGroundRadius(this.m_Target,this.m_Offset,out double ground)){
                degreesPerPixel*=(float)Math.Clamp((length-ground)/bodies.Radius(this.m_Target),1e-6,1);
            }
            // 右ドラッグでは表面がカーソルと同じ右へ動くよう、カメラは天体の左へ回ります（Omni の Scene View の Alt+LMB トラックボールと同じ向き）。
            V rotated=Q.AngleAxis(delta.x*degreesPerPixel,V.up)*direction;
            V axis=V.Cross(V.up,rotated);
            if(axis.sqrMagnitude<1e-8f){axis=V.right;}
            V pitched=Q.AngleAxis(delta.y*degreesPerPixel,axis.normalized)*rotated;
            // 黄道北の真上・真下を越えて裏返らないよう、極から 1° 以内の方向は捨てます。
            if(Mathf.Abs(V.Dot(pitched.normalized,V.up))<0.9998f){rotated=pitched;}
            this.m_Offset=SolarSystemMath.ToDouble3(rotated).Normalized*length;
            this.KeepAboveGround();
            this.m_Position=SolarSystemMath.Add(bodies.Position(this.m_Target),SolarSystemMath.Vector(this.m_Offset));
            this.m_Rotation=LookAt(-this.m_Offset);
            if(this.m_BodyLocked){this.StoreLocal(this.m_Target);}
        }

        // 追従中の天体の地面より下へ入らないよう、オフセットの長さを地面 + 目の高さ以上にします（地形の天体だけ）。
        private void KeepAboveGround(){
            if(!this.TryGroundRadius(this.m_Target,this.m_Offset,out double ground)){return;}
            double minimum=ground+this.Surface.EyeHeightMeters;
            double length=this.m_Offset.Length;
            if(length<minimum&&length>0){this.m_Offset=this.m_Offset*(minimum/length);}
        }

        /// <summary>
        /// 追従中の天体との距離をホイール 1 段あたり <see cref="ZoomStep"/> 倍します（上で近づく）。表面には入りません。
        /// 地形の天体では地面からの高度を倍率で変え、目の高さまで近づけます（軌道から地上まで同じ操作で連続して降りる）。
        /// </summary>
        public void Zoom(float steps,IBodyState bodies){
            if(this.m_Mode!=Mode.Follow||steps==0){return;}
            if(this.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(this.m_Target)&&!mesh.TryMeshUpperBound(this.m_Target,out _))return;
            double length=this.m_Offset.Length;
            double wanted;
            if(this.TryGroundRadius(this.m_Target,this.m_Offset,out double ground)){
                double eye=this.Surface.EyeHeightMeters;
                double altitude=Math.Max(eye,length-ground);
                wanted=ground+Math.Max(eye,altitude*Math.Pow(ZoomStep,-steps));
            }else{
                double minimum=this.BodyMinimumRadius(this.m_Target,bodies);
                wanted=Math.Max(minimum,length*Math.Pow(ZoomStep,-steps));
            }
            this.m_Offset=this.m_Offset*(wanted/Math.Max(length,1e-9));
            this.m_Position=SolarSystemMath.Add(bodies.Position(this.m_Target),SolarSystemMath.Vector(this.m_Offset));
            if(this.m_BodyLocked){this.StoreLocal(this.m_Target);}
        }

        private void Look(Vector2 delta){
            if(delta==Vector2.zero){return;}
            // 天体と一緒に回っている間は、地面の鉛直（天体中心からの向き）を上にして見回します。それ以外は黄道北。
            V up=V.up;
            if(this.m_BodyLocked&&this.m_Offset.Length>0){up=SolarSystemMath.ToVector3(this.m_Offset.Normalized);}
            Q yaw=Q.AngleAxis(delta.x*LookDegreesPerPixel,up);
            Q rotated=yaw*this.m_Rotation;
            Q pitched=rotated*Q.AngleAxis(-delta.y*LookDegreesPerPixel,V.right);
            // 上の向きの真上・真下を越えて裏返らないよう、前方が極から 1° 以内になる回転は捨てます。
            if(Mathf.Abs(V.Dot(pitched*V.forward,up))<0.9998f){rotated=pitched;}
            this.m_Rotation=Normalize(rotated);
        }

        private void UpdateFree(SolarSystemInputSnapshot input,double dt,IBodyState bodies){
            double altitude=this.SurfaceAltitude(this.m_Position,bodies,out SolarBody nearest);
            bool surface=this.TryGroundRadius(nearest,SolarSystemMath.Difference(this.m_Position,bodies.Position(nearest)),out _);
            Double3 step=this.MoveStep(input,dt,altitude,surface,this.RingSpeedLimit(this.m_Position,bodies));
            this.m_Position=this.KeepOutsideBodies(SolarSystemMath.Add(this.m_Position,SolarSystemMath.Vector(step)),bodies);
        }

        private void UpdateFollow(SolarSystemInputSnapshot input,double dt,IBodyState bodies){
            bool surface=this.TryGroundRadius(this.m_Target,this.m_Offset,out double ground);
            double altitude=this.m_Offset.Length-(surface?ground:bodies.Radius(this.m_Target));
            this.m_Offset+=this.MoveStep(input,dt,altitude,surface,this.RingSpeedLimit(this.m_Position,bodies));
            this.m_Position=SolarSystemMath.Add(bodies.Position(this.m_Target),SolarSystemMath.Vector(this.m_Offset));
            L.Vector3 kept=this.KeepOutsideBodies(this.m_Position,bodies);
            if(!kept.Equals(this.m_Position)){
                this.m_Position=kept;
                this.m_Offset=SolarSystemMath.Difference(kept,bodies.Position(this.m_Target));
            }
        }

        // 輪内の速度を粒の数メートルの大きさに合わせる。輪から離れると元の速度へ連続的に戻す。
        private double RingDistance(L.Vector3 position,IBodyState bodies){
            if(this.Frames==null)return double.PositiveInfinity;
            Double3 local=this.Frames.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(position,bodies.Position(SolarBody.Saturn));
            double radial=Math.Sqrt(local.X*local.X+local.Z*local.Z);
            const double inner=74658000,outer=136780000;
            double edgeDistance=Math.Max(Math.Max(inner-radial,radial-outer),0);
            double heightDistance=Math.Max(Math.Abs(local.Y)-SaturnRingClearanceMeters,0);
            return Math.Sqrt(edgeDistance*edgeDistance+heightDistance*heightDistance);
        }
        private double RingSpeedLimit(L.Vector3 position,IBodyState bodies){
            double distance=this.RingDistance(position,bodies);
            double localSpeed=Math.Clamp(this.m_SpeedFactor*8,.05,5);
            // 1kmの薄い判定帯では高速飛行が1フレームで通り抜けてしまう。
            // 残距離から手前で制動し、0.6秒の速度緩和より長い接近時間を確保する。
            return localSpeed+.3*distance;
        }
        private Double3 MoveStep(SolarSystemInputSnapshot input,double dt,double altitude,bool surface=false,double ringSpeedLimit=double.PositiveInfinity){
            // 地形の天体では、地上の近くでも歩ける速さにします（高度の下限 0.5 m、速さの下限なし）。
            double speed=surface
                ?Math.Min(this.m_SpeedFactor*Math.Max(altitude,SurfaceMinimumSpeedAltitude),MaximumSpeed)
                :Math.Clamp(this.m_SpeedFactor*Math.Max(altitude,1000.0),MinimumSpeed,MaximumSpeed);
            speed=Math.Min(speed,ringSpeedLimit);
            if(input.Boost){speed*=8;}
            // 対数速度を緩和し、輪の境界で速度を瞬時に切り替えない。
            if(!surface){
                if(double.IsNaN(this.m_FreeMotionSpeed))this.m_FreeMotionSpeed=speed;
                if(dt>0)this.m_FreeMotionSpeed=Math.Exp(Math.Log(Math.Max(.001,this.m_FreeMotionSpeed))+(Math.Log(Math.Max(.001,speed))-Math.Log(Math.Max(.001,this.m_FreeMotionSpeed)))*(1-Math.Exp(-dt/.6)));
                speed=this.m_FreeMotionSpeed;
            }
            this.LastSpeed=speed;
            V move=input.Move;
            if(move.sqrMagnitude<1e-8||dt<=0){return Double3.Zero;}
            V direction=this.m_Rotation*V.ClampMagnitude(move,1);
            return SolarSystemMath.ToDouble3(direction)*(speed*dt);
        }

        private void BeginTravel(SolarBody target,IBodyState bodies){this.TravelTo(target,ArrivalOffset(target,bodies),bodies);}

        /// <summary>天体からのオフセット endOffset へ移動し、到着後はその天体を追従します。</summary>
        public void TravelTo(SolarBody target,Double3 endOffset,IBodyState bodies,double duration=TravelSeconds){
            if(!double.IsFinite(duration)||duration<=0){throw new ArgumentOutOfRangeException(nameof(duration));}
            (this.Surface as ISolarSurfacePrewarm)?.SetPrewarmArrival(target,this.Frames!=null?this.Frames.BodyToWorld(target).Transposed*endOffset:endOffset);
            this.m_RingTravel=false;
            this.m_TravelDuration=duration;
            this.m_BodyLocked=false;
            this.m_TravelStartOffset=SolarSystemMath.Difference(this.m_Position,bodies.Position(target));
            this.m_TravelEndOffset=endOffset;
            this.m_TravelStartRotation=this.m_Rotation;
            this.m_TravelElapsed=0;this.m_Target=target;this.m_Mode=Mode.Travel;
        }

        /// <summary>環粒子レイヤーとの共有境界。位置は土星固定座標・m。Active=falseなら近接粒子の可視性を要求しない。</summary>
        public bool SaturnRingTravelActive=>this.m_RingTravel&&this.m_Mode==Mode.Travel;
        public Double3 SaturnRingCameraLocalOffset{get;private set;}
        public string SaturnRingTravelStage{get;private set;}
        public double SaturnRingProximityWeight{get;private set;}
        /// <summary>SolarSystemの土星環近接。環面からの物理高さは24m。半径倍率を高さへ流用しない。</summary>
        public const double SaturnRingClearanceMeters=24;
        public const double SaturnRingEntryClearanceMeters=60000;
        public const double SaturnRingTotalSeconds=30;

        /// <summary>SolarSystem一覧の土星2回目専用。輪15秒・ガス内部15秒の連続案内を行う。</summary>
        public void TravelViaSaturnRing(double ringRadiusMeters,IBodyState bodies){
            if(this.Frames==null){throw new InvalidOperationException("土星固定座標がありません。");}
            double radius=bodies.Radius(SolarBody.Saturn);
            if(!double.IsFinite(ringRadiusMeters)||ringRadiusMeters<=radius){throw new ArgumentOutOfRangeException(nameof(ringRadiusMeters));}
            this.TravelTo(SolarBody.Saturn,new Double3(0,0,-radius*1.02),bodies,SaturnRingTotalSeconds);
            this.m_RingStartLocal=this.Frames.BodyToWorld(SolarBody.Saturn).Transposed*this.m_TravelStartOffset;
            this.m_RingRadius=ringRadiusMeters;
            this.m_RingEndDistance=radius+Math.Max(10000,radius*Math.Max(.02,this.MinimumAltitudeFraction));
            // 環の120度側は惑星の本影を避け、半周後の雲頂も昼側へ接続できる。
            var towardSun=this.Frames.BodyToWorld(SolarBody.Saturn).Transposed*SolarSystemMath.Difference(bodies.Position(SolarBody.Sun),bodies.Position(SolarBody.Saturn));
            double angle=Math.Atan2(towardSun.Z,towardSun.X)+2*Math.PI/3;
            this.m_RingOffset=new Double3(Math.Cos(angle)*ringRadiusMeters,SaturnRingClearanceMeters,Math.Sin(angle)*ringRadiusMeters);
            this.SaturnRingCameraLocalOffset=this.m_RingStartLocal;
            this.SaturnRingTravelStage="Connect";this.SaturnRingProximityWeight=0;
            this.m_RingTravel=true;this.m_GasInteriorAllowed=true;
        }

        // 姿勢補間と自由飛行の距離減衰に使う。
        private static double RingEase(double t){t=Math.Clamp(t,0,1);return t*t*t*(10+t*(-15+6*t));}
        private static Double3 RingBlend(Double3 a,Double3 b,double t){
            double al=Math.Max(a.Length,1),bl=Math.Max(b.Length,1);
            return SolarSystemMath.Slerp(a*(1/al),b*(1/bl),t)*Math.Exp(Math.Log(al)*(1-t)+Math.Log(bl)*t);
        }
        // 端点の位置と速度を共有し、区間境界で停止させない。
        private static Double3 RingHermite(Double3 a,Double3 b,Double3 va,Double3 vb,Double3 aa,Double3 ab,double duration,double t){
            t=Math.Clamp(t,0,1);double t2=t*t,t3=t2*t,t4=t3*t,t5=t4*t;
            var v=va*duration;var acceleration=aa*(duration*duration);
            var d=b-a-v-acceleration*.5;var dv=vb*duration-v-acceleration;var da=(ab-aa)*(duration*duration);
            return a+v*t+acceleration*(.5*t2)+(d*10-dv*4+da*.5)*t3+(d*(-15)+dv*7-da)*t4+(d*6-dv*3+da*.5)*t5;
        }
        private void UpdateRingTravel(double dt,IBodyState bodies,bool userLooked){
            // 演出の15:15を品質制御のMotionRateで片側だけ延ばさない。
            this.m_TravelElapsed+=dt;
            double seconds=Math.Min(this.m_TravelElapsed,SaturnRingTotalSeconds);
            double radius=bodies.Radius(SolarBody.Saturn);
            double startAngle=Math.Atan2(this.m_RingOffset.Z,this.m_RingOffset.X);
            var overhead=new Double3(this.m_RingOffset.X,256,this.m_RingOffset.Z);
            var tangent=new Double3(-Math.Sin(startAngle),0,Math.Cos(startAngle));
            var velocity=tangent*30+new Double3(0,-232.0/3,0);
            Double3 local;
            if(seconds<=4){
                this.SaturnRingTravelStage="Connect";this.SaturnRingProximityWeight=0;
                double t=seconds/4,k=Math.Log(Math.Max(1.01,(overhead-this.m_RingStartLocal).Length/60));
                double progress=(1-Math.Exp(-k*RingEase(t)))/(1-Math.Exp(-k));
                local=RingBlend(this.m_RingStartLocal,overhead,progress)+velocity*(4*(-4*t*t*t+7*t*t*t*t-3*t*t*t*t*t));
            }else if(seconds<=7){
                this.SaturnRingTravelStage="Enter";
                double angle=startAngle+90/this.m_RingRadius;
                var entry=new Double3(Math.Cos(angle)*this.m_RingRadius,24,Math.Sin(angle)*this.m_RingRadius);
                var entryTangent=new Double3(-Math.Sin(angle),0,Math.Cos(angle));
                local=RingHermite(overhead,entry,velocity,entryTangent*30,Double3.Zero,new Double3(-entry.X,0,-entry.Z)*(900/(this.m_RingRadius*this.m_RingRadius)),3,(seconds-4)/3);
                this.SaturnRingProximityWeight=RingEase((256-local.Y)/232);
            }else{
                local=SolarGasCinematicPath.AfterEntry(seconds,radius,this.m_RingRadius,startAngle);
                this.SaturnRingTravelStage=seconds<11?"Orbit":seconds<15?"FastOrbit":seconds<18?"CloudEntry":seconds<26?"GasInterior":"GasSettle";
                this.SaturnRingProximityWeight=seconds<=11?1:1-RingEase(seconds-11);
            }
            this.SaturnRingCameraLocalOffset=local;
            Matrix3 frame=this.Frames.BodyToWorld(SolarBody.Saturn);
            this.m_Offset=frame*local;
            this.m_Position=SolarSystemMath.Add(bodies.Position(SolarBody.Saturn),SolarSystemMath.Vector(this.m_Offset));
            if(!userLooked){
                var normal=new Double3(0,1,0);tangent=new Double3(-local.Z,0,local.X).Normalized;
                Q ringLook=Q.LookRotation(SolarSystemMath.ToVector3(frame*(tangent-normal*1.5).Normalized),SolarSystemMath.ToVector3(frame*(tangent*1.5+normal).Normalized));
                Q goal=Q.Slerp(LookAt(-this.m_Offset),ringLook,(float)this.SaturnRingProximityWeight);
                if(seconds>11){
                    // 接線より20度内向き。円盤の水平線と、大きくなる土星の縁を同時に見せる。
                    var horizon=(tangent*.94-local.Normalized*.342-normal*.035).Normalized;
                    Q horizonLook=Q.LookRotation(SolarSystemMath.ToVector3(frame*horizon),SolarSystemMath.ToVector3(frame*normal));
                    var down=(-local.Normalized+tangent*.15).Normalized;
                    Q diveLook=Q.LookRotation(SolarSystemMath.ToVector3(frame*down),SolarSystemMath.ToVector3(frame*normal));
                    goal=Q.Slerp(ringLook,horizonLook,(float)RingEase((seconds-11)/1.2));
                    goal=Q.Slerp(goal,diveLook,(float)RingEase((seconds-13.5)/2.5));
                }
                this.m_Rotation=Normalize(Q.Slerp(this.m_TravelStartRotation,goal,(float)RingEase(Math.Min(1,seconds/3))));
            }
            if(seconds>=SaturnRingTotalSeconds){this.m_RingTravel=false;this.SaturnRingProximityWeight=0;this.SaturnRingTravelStage="Complete";this.m_Mode=Mode.Follow;}
        }

        private void UpdateTravel(double dt,IBodyState bodies,bool userLooked){
            if(this.m_RingTravel){this.UpdateRingTravel(dt,bodies,userLooked);return;}
            this.m_TravelElapsed+=dt;
            double t=SolarSystemMath.SmoothStep(this.m_TravelElapsed/this.m_TravelDuration);
            double startDistance=Math.Max(this.m_TravelStartOffset.Length,1);
            double endDistance=this.m_TravelEndOffset.Length;
            // 距離は対数で、方向は球面線形で補間し、天体（移動中）に対する相対位置として置きます。
            double distance=Math.Exp(Math.Log(startDistance)*(1-t)+Math.Log(endDistance)*t);
            Double3 direction=SolarSystemMath.Slerp(this.m_TravelStartOffset*(1/startDistance),this.m_TravelEndOffset.Normalized,t);
            this.m_Offset=direction*distance;
            this.m_Position=SolarSystemMath.Add(bodies.Position(this.m_Target),SolarSystemMath.Vector(this.m_Offset));
            if(!userLooked){
                double lookT=SolarSystemMath.SmoothStep(Math.Min(1,this.m_TravelElapsed/(this.m_TravelDuration*0.4)));
                this.m_Rotation=Normalize(Q.Slerp(this.m_TravelStartRotation,LookAt(-this.m_Offset),(float)lookT));
            }
            if(this.m_TravelElapsed>=this.m_TravelDuration){this.m_Mode=Mode.Follow;}
        }

        /// <summary>到着位置（天体からのオフセット、メートル）。昼側を位相角 25°・黄道面から 10° 上で見る、半径の4倍（土星は環が入る7倍）。太陽は現在の方向のまま4倍。</summary>
        public static Double3 ArrivalOffset(SolarBody target,IBodyState bodies){
            double radius=bodies.Radius(target);
            double distance=radius*(target==SolarBody.Saturn?7:4);
            Double3 sunward;
            if(target==SolarBody.Sun){
                sunward=new Double3(0.3,0.2,-1).Normalized;
            }else{
                sunward=SolarSystemMath.Difference(bodies.Position(SolarBody.Sun),bodies.Position(target)).Normalized;
            }
            Q turn=Q.AngleAxis(25f,V.up);
            V around=turn*SolarSystemMath.ToVector3(sunward);
            V tilted=Q.AngleAxis(-10f,V.Cross(V.up,around).normalized)*around;
            return SolarSystemMath.ToDouble3(tilted.normalized)*distance;
        }

        /// <summary>遠景の仰角（黄道面から北へ、度）。軌道の楕円が潰れず、黄道面の広がりも分かる角度。</summary>
        public const double OverviewElevationDegrees=55;
        /// <summary>遠景で半径 extent の球が画面に収まるときの余白（半径に対する倍率）。</summary>
        public const double OverviewMargin=1.15;

        /// <summary>
        /// 太陽中心で半径 extentMeters の球（太陽そのもの、または遠日点距離で囲んだ軌道）全体が画面に入る太陽からのオフセット。
        /// 方位は horizontalHint（太陽から見た今のカメラの方向）の黄道面への射影を保ち、仰角は OverviewElevationDegrees。
        /// visibleHeightFraction: 画面中央を挟んで上下対称に使える高さの比（下端を HUD が覆う分を除く、0〜1）。
        /// </summary>
        public static Double3 OverviewOffset(double extentMeters,double verticalFovDegrees,double aspect,Double3 horizontalHint,double visibleHeightFraction=1){
            double halfVertical=Math.Atan(Math.Tan(verticalFovDegrees*0.5*Math.PI/180)*Math.Clamp(visibleHeightFraction,0.1,1));
            double halfHorizontal=Math.Atan(Math.Tan(halfVertical)*Math.Max(aspect,1e-3));
            double distance=extentMeters*OverviewMargin/Math.Sin(Math.Min(halfVertical,halfHorizontal));
            Double3 flat=new Double3(horizontalHint.X,0,horizontalHint.Z);
            flat=flat.Length>0?flat*(1/flat.Length):new Double3(0,0,-1);
            double elevation=OverviewElevationDegrees*Math.PI/180;
            return new Double3(flat.X*Math.Cos(elevation),Math.Sin(elevation),flat.Z*Math.Cos(elevation))*distance;
        }

        /// <summary>最寄りの天体の表面までの高度（メートル）。</summary>
        public double SurfaceAltitude(L.Vector3 position,IBodyState bodies,out SolarBody nearest){
            double best=double.PositiveInfinity;nearest=SolarBody.Sun;
            foreach(SolarBody body in SolarBodies.All){
                double altitude=this.AltitudeAbove(body,SolarSystemMath.Difference(position,bodies.Position(body)),bodies);
                if(altitude<best){best=altitude;nearest=body;}
            }
            return best;
        }

        private L.Vector3 KeepOutsideBodies(L.Vector3 position,IBodyState bodies){
            foreach(SolarBody body in SolarBodies.All){
                Double3 delta=SolarSystemMath.Difference(position,bodies.Position(body));
                // 対象meshが未知なら停止。他の静的canonical meshは正規化とIAU尺度から保守上界を得る。
                bool unknownMesh=this.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(body)&&!mesh.TryMeshUpperBound(body,out _);
                double minimum;
                if(unknownMesh){
                    if(this.m_Mode!=Mode.Free&&body==this.m_Target)return this.m_Position;
                    if(!SolarMeshSafetyBounds.TryCanonicalUpper(SolarSystemEphemeris.RadiiMeters(body),out double upper))return this.m_Position;
                    minimum=upper+this.Surface.EyeHeightMeters;
                }else{
                    minimum=this.TryGroundRadius(body,delta,out double ground)?ground+this.Surface.EyeHeightMeters:this.BodyMinimumRadius(body,bodies);
                }
                double length=delta.Length;
                if(length>=minimum){continue;}
                Double3 normal=length>0?delta*(1/length):new Double3(0,1,0);
                position=SolarSystemMath.Add(bodies.Position(body),SolarSystemMath.Vector(normal*minimum));
            }
            return position;
        }

        private static Q LookAt(Double3 direction){
            V forward=SolarSystemMath.ToVector3(direction.Normalized);
            V up=Mathf.Abs(V.Dot(forward,V.up))>0.995f?V.forward:V.up;
            return Q.LookRotation(forward,up);
        }
        private static Q Normalize(Q q){
            float length=Mathf.Sqrt(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w);
            if(!(length>0)){return Q.identity;}
            return new Q(q.x/length,q.y/length,q.z/length,q.w/length);
        }
    }
}
