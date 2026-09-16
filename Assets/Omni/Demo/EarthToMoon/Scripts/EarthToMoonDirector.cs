using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoon の Demo Director。Timelineと自由入力の書き込みを排他にし、月側Quality Gateを再生します。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoonDirector:MonoBehaviour{
        [SerializeField]private EarthToMoonDefinition m_Definition;
        [SerializeField]private PlayableDirector m_Timeline;
        [SerializeField]private L.BakePlaybackController m_BakeControl;
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private AudioSource m_Ambience;
        private bool m_Free,m_Transit;
        [SerializeField]private EarthToMoonDefinition m_MainDefinition,m_PreviewDefinition;
        [SerializeField]private PlayableAsset m_MainTimeline,m_PreviewTimeline;
        [SerializeField]private string m_SceneGuid,m_MainGuid,m_MainHash,m_PreviewGuid,m_PreviewHash;
        [SerializeField]private EarthToMoonRideRig m_Rig;
        [SerializeField]private EarthToMoonLunarSurface m_LunarSurface;
        private readonly List<EarthToMoonRideModel.Pose> m_FreePath=new List<EarthToMoonRideModel.Pose>();
        private bool m_Returning,m_RightLook;
        private double m_ReturnCursor;
        public bool Returning=>this.m_Returning;
        public bool PointerSeeking{get;set;}
        public bool PointerOverUi{get;set;}
        public int PointerSeekRequests{get;private set;}
        public event Action FreeCameraEntered;
        public void ConfigureSequences(EarthToMoonDefinition main,EarthToMoonDefinition preview,PlayableAsset mainTimeline,PlayableAsset previewTimeline,string sceneGuid,string mainGuid,string mainHash,string previewGuid,string previewHash,EarthToMoonRideRig rig){
            this.m_MainDefinition=main;this.m_PreviewDefinition=preview;this.m_MainTimeline=mainTimeline;this.m_PreviewTimeline=previewTimeline;
            this.m_SceneGuid=sceneGuid;this.m_MainGuid=mainGuid;this.m_MainHash=mainHash;this.m_PreviewGuid=previewGuid;this.m_PreviewHash=previewHash;this.m_Rig=rig;
        }
        public void SelectSequence(bool preview){
            if(this.m_MainDefinition==null){this.Replay();return;}
            this.m_Timeline.Stop();this.m_Definition=this.m_MainDefinition;this.m_Timeline.playableAsset=this.m_MainTimeline;
            string guid=this.m_MainGuid,hash=this.m_MainHash;
            if(preview){this.m_Definition=this.m_PreviewDefinition;this.m_Timeline.playableAsset=this.m_PreviewTimeline;guid=this.m_PreviewGuid;hash=this.m_PreviewHash;}
            this.m_BakeControl.ConfigureExpectations(this.m_SceneGuid,guid,hash);this.m_Timeline.RebuildGraph();this.Replay();
        }
        public void PointerSeek(double seconds){if(!this.PointerSeeking){return;}this.PointerSeekRequests++;this.Seek(seconds);}
        private float m_Speed=3,m_TransitTime;
        private L.Vector3 m_TransitStart;
        private int m_SavedVSync,m_SavedFrameRate;
        private bool m_FramePacingApplied;
        private string m_FramePacingLabel="60 FPS LOCK";
        public bool Free=>this.m_Free;
        public bool Transit=>this.m_Transit;
        public float Speed=>this.m_Speed;
        public double TimeSeconds=>this.m_Timeline.time;
        public double Duration=>this.m_Definition.Duration;
        public EarthToMoonDefinition Definition=>this.m_Definition;
        public L.Transform CameraPose=>this.m_CameraPose;
        public Camera RenderCamera=>this.m_Camera;
        public PlayableDirector Timeline=>this.m_Timeline;
        public bool Playing=>this.m_Timeline.state==PlayState.Playing;
        public string FramePacingLabel=>this.m_FramePacingLabel;

        /// <summary>Builderが同じSceneの参照を設定します。</summary>
        public void Configure(EarthToMoonDefinition definition,PlayableDirector timeline,L.BakePlaybackController control,L.Transform pose,Camera camera,AudioSource ambience){
            this.m_Definition=definition;this.m_Timeline=timeline;this.m_BakeControl=control;this.m_CameraPose=pose;this.m_Camera=camera;this.m_Ambience=ambience;
        }
        private void Start(){
            if(!Application.isPlaying){return;}
            this.m_SavedVSync=QualitySettings.vSyncCount;this.m_SavedFrameRate=Application.targetFrameRate;
            this.ApplyStableSixtyFps();
            this.SelectSequence(false);
        }
        private void OnDisable(){
            if(Application.isPlaying&&this.m_FramePacingApplied){QualitySettings.vSyncCount=this.m_SavedVSync;Application.targetFrameRate=this.m_SavedFrameRate;this.m_FramePacingApplied=false;}
        }
        /// <summary>表示リフレッシュへ同期して60 FPS以上を優先し、同期不能時だけソフト制限を使います。</summary>
        private void ApplyStableSixtyFps(){
            if(Application.isEditor){
                QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;this.m_FramePacingLabel="UNLIMITED / 120 Hz BAKE";this.m_FramePacingApplied=true;return;
            }
            double refresh=Screen.currentResolution.refreshRateRatio.value;
            bool canSync=refresh>=59.5;
            if(canSync){QualitySettings.vSyncCount=1;Application.targetFrameRate=-1;this.m_FramePacingLabel=$"VSYNC {refresh:0.#} Hz / 60 FPS MIN";}
            else{QualitySettings.vSyncCount=0;Application.targetFrameRate=60;this.m_FramePacingLabel="60 FPS / SOFTWARE";}
            this.m_FramePacingApplied=true;
        }
        private void Update(){
            if(!Application.isPlaying||this.m_Timeline==null){return;}
            Keyboard k=Keyboard.current;
            if(k!=null&&!this.m_Returning){
                if(k.escapeKey.wasPressedThisFrame){Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
                if(k.fKey.wasPressedThisFrame){this.EnterFree();}
                if(k.rKey.wasPressedThisFrame){this.Replay();}
                if(k.hKey.wasPressedThisFrame){this.ResumeCinematic();}
                if(k.spaceKey.wasPressedThisFrame&&!this.m_Free){this.TogglePause();}
            }
            if(this.m_Returning){this.UpdateReturn();}
            else if(this.m_Transit){this.UpdateTransit();}
            else if(this.m_Free){this.UpdateFree();}
            else if(this.TimeSeconds>=this.Duration-0.02){this.EnterFree();}
        }
        /// <summary>月全景から85秒区間を再生します。明示的な再開操作のみ開始地点へ再配置します。</summary>
        public void Replay(){this.Seek(0);this.m_Timeline.Play();if(this.m_Ambience!=null&&!this.m_Ambience.isPlaying){this.m_Ambience.Play();}}
        public void TogglePause(){if(this.m_Returning){return;}if(this.m_Free){this.ResumeCinematic();return;}if(this.Playing){this.m_Timeline.Pause();if(this.m_Ambience!=null){this.m_Ambience.Pause();}}else{this.m_Timeline.Play();if(this.m_Ambience!=null){this.m_Ambience.UnPause();}}}
        public void Seek(double seconds){
            this.m_Free=false;this.m_Transit=false;this.m_Returning=false;this.m_FreePath.Clear();this.m_BakeControl.ExternalOverride=L.PoseBakeRejection.None;
            if(this.m_Ambience!=null){this.m_Ambience.Pause();}
            this.m_Timeline.Pause();this.m_Timeline.time=System.Math.Clamp(seconds,0,this.Duration-0.001);this.m_Timeline.Evaluate();
            this.ApplyTimelineFallbackWhenBakeUnavailable();
            if(this.m_Rig!=null){this.m_Rig.Apply(this.TimeSeconds,this.m_Definition.LunarPreview);}
        }
        private void LateUpdate(){
            if(!Application.isPlaying||this.m_Timeline==null||this.m_Free||this.m_Transit||this.m_Returning){return;}
            this.ApplyTimelineFallbackWhenBakeUnavailable();
            if(this.m_Rig!=null){this.m_Rig.Apply(this.TimeSeconds,this.m_Definition.LunarPreview);}
        }
        /// <summary>PoseBakeが対象を解決できない間だけ、同一のLogical経路を連続評価して姿勢を維持します。</summary>
        private void ApplyTimelineFallbackWhenBakeUnavailable(){
            if(this.m_Definition!=null&&this.m_Definition.Journey){return;}
            if(this.m_Definition==null||this.m_CameraPose==null||this.m_Timeline==null||
               (this.m_BakeControl!=null&&this.m_BakeControl.AllChannelsApplied)){return;}
            this.m_Definition.Sample(this.m_Timeline.time,out L.Position3 position,out L.Quaternion rotation);
            this.WritePose(position.Value,rotation);
        }        public void EnterFree(){
            if(this.m_Free||this.m_Returning){return;}
            this.m_Timeline.Pause();this.m_BakeControl.ExternalOverride=L.PoseBakeRejection.UserCameraOverride;
            if(this.m_Ambience!=null){this.m_Ambience.Pause();}
            this.m_FreePath.Clear();this.RecordFreePose();
            this.m_Transit=false;this.m_Free=true;
            this.FreeCameraEntered?.Invoke();
        }
        private void RecordFreePose(){this.m_FreePath.Add(new EarthToMoonRideModel.Pose(this.m_CameraPose.LocalPosition,EarthToMoonMath.UnityRotation(this.m_CameraPose.LocalRotation)));}
        public void ResumeCinematic(){
            if(!this.m_Free||this.m_FreePath.Count==0){return;}this.RecordFreePose();this.m_Free=false;this.m_Returning=true;this.m_ReturnCursor=this.m_FreePath.Count-1;
        }
        private void UpdateReturn(){
            // 記録間隔はフレーム単位。最長約12秒で全記録点を逆順補間します。
            this.m_ReturnCursor=Math.Max(0,this.m_ReturnCursor-UnityEngine.Time.unscaledDeltaTime*Math.Max(30,this.m_FreePath.Count/12d));
            int a=(int)this.m_ReturnCursor,b=Math.Min(a+1,this.m_FreePath.Count-1);double f=this.m_ReturnCursor-a;
            var p=this.m_FreePath[a];var q=this.m_FreePath[b];
            this.WritePose(EarthToMoonMath.Lerp(p.Position,q.Position,EarthToMoonMath.Number(f)),EarthToMoonMath.Rotation(Q.Slerp(p.Rotation,q.Rotation,(float)f)));
            if(this.m_ReturnCursor<=0){this.m_Returning=false;this.m_FreePath.Clear();this.m_BakeControl.ExternalOverride=L.PoseBakeRejection.None;this.m_Timeline.Play();if(this.m_Ambience!=null){this.m_Ambience.UnPause();}}
        }
        public void ReturnToFacility(){this.Seek(this.Duration-0.001);this.EnterFree();this.m_Speed=3;}
        public double Altitude=>EarthToMoonMath.Length(EarthToMoonMath.Subtract(this.m_CameraPose.LocalPosition,EarthToMoonMath.MoonCenter))-EarthToMoonMath.Read(EarthToMoonMath.MoonRadius);
        public double DistanceFromEarth=>EarthToMoonMath.Length(this.m_CameraPose.LocalPosition);

        /// <summary>同じLogical World内の地球近傍から月全景まで30秒で移動する、段階Aの独立確認です。</summary>
        public void StartDistanceProof(){
            this.EnterFree();this.m_Free=false;this.m_Transit=true;this.m_TransitTime=0;
            this.m_TransitStart=EarthToMoonMath.Local(-12000000,10000000,-10000000);
        }
        private void UpdateTransit(){
            this.m_TransitTime+=UnityEngine.Time.unscaledDeltaTime;
            float t=Mathf.Clamp01(this.m_TransitTime/30f);double e=t*t*t*(t*(t*6-15)+10);
            this.m_Definition.Sample(0,out L.Position3 end,out L.Quaternion rotation);
            L.Vector3 p=EarthToMoonMath.Lerp(this.m_TransitStart,end.Value,EarthToMoonMath.Number(e));
            this.WritePose(p,EarthToMoonMath.Look(EarthToMoonMath.Subtract(EarthToMoonMath.MoonCenter,p)));
            if(t>=1){this.Replay();}
        }
        private void UpdateFree(){
            Mouse m=Mouse.current;Keyboard k=Keyboard.current;if(m==null||k==null){return;}
            if(this.PointerSeeking){return;}
            if(!this.PointerOverUi&&Mathf.Abs(m.scroll.ReadValue().y)>0){this.m_Speed=Mathf.Clamp(this.m_Speed*Mathf.Pow(1.65f,Mathf.Sign(m.scroll.ReadValue().y)),0.02f,10000000f);}
            if(m.rightButton.wasPressedThisFrame){this.m_RightLook=!this.PointerOverUi;}if(!m.rightButton.isPressed){this.m_RightLook=false;}
            Q rotation=EarthToMoonMath.UnityRotation(this.m_CameraPose.LocalRotation);
            if(this.m_RightLook){
                Vector2 delta=m.delta.ReadValue();
                V up=V.up;if(this.m_Definition.Journey){up=V.back;if(this.DistanceFromEarth<EarthToMoonMath.Read(EarthToMoonMath.Distance)/2){up=V.forward;}}
                rotation=Q.AngleAxis(delta.x*0.12f,up)*rotation*Q.AngleAxis(-delta.y*0.12f,V.right);
            }
            V input=V.zero;
            if(k.wKey.isPressed){input.z+=1;}if(k.sKey.isPressed){input.z-=1;}
            if(k.aKey.isPressed){input.x-=1;}if(k.dKey.isPressed){input.x+=1;}
            if(k.qKey.isPressed){input.y-=1;}if(k.eKey.isPressed){input.y+=1;}
            float boost=1;if(k.leftShiftKey.isPressed){boost=8;}
            V direction=rotation*input.normalized;
            L.Vector3 step=EarthToMoonMath.Scale(EarthToMoonMath.Local(direction.x,direction.y,direction.z),EarthToMoonMath.Number(this.m_Speed*boost*UnityEngine.Time.unscaledDeltaTime));
            L.Vector3 p=EarthToMoonMath.Add(this.m_CameraPose.LocalPosition,step);
            p=KeepOutside(p,EarthToMoonMath.MoonCenter,EarthToMoonMath.MoonRadius,true);
            p=KeepOutside(p,L.Vector3.Zero,EarthToMoonMath.EarthRadius,false);
            this.WritePose(p,EarthToMoonMath.Rotation(rotation));
            this.RecordFreePose();
        }
        private L.Vector3 KeepOutside(L.Vector3 p,L.Vector3 center,L.Scalar radius,bool moon){
            if(moon&&this.m_LunarSurface!=null){return this.m_LunarSurface.ClampParentSpacePosition(p,EarthToMoonRideModel.EyeHeight);}
            L.Vector3 delta=EarthToMoonMath.Subtract(p,center);double length=EarthToMoonMath.Length(delta);
            double minimum=EarthToMoonMath.Read(radius)+0.25;
            if(moon){
                double x=EarthToMoonMath.Read(delta.X),z=EarthToMoonMath.Read(delta.Y);
                if(EarthToMoonMath.Read(delta.Z)<0&&Math.Abs(x)<2500&&Math.Abs(z)<2500){minimum+=Math.Max(0,EarthToMoonMath.TerrainHeight(x,z))+0.2;}
            }
            if(length>=minimum){return p;}
            if(!L.Vector3.TryNormalize(delta,out L.Vector3 normal)){normal=EarthToMoonMath.Local(0,1,0);}
            return EarthToMoonMath.Add(center,EarthToMoonMath.Scale(normal,EarthToMoonMath.Number(minimum)));
        }
        private void WritePose(L.Vector3 p,L.Quaternion q){this.m_CameraPose.LocalPosition=p;this.m_CameraPose.LocalRotation=q;this.m_CameraPose.SyncUnityTransform();}
    }
}
