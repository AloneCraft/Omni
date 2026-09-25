using System;
using System.Collections.Generic;
using Omni.PlanetSurface;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2.unityのDemo Director。Timelineと自由入力の書き込みを排他にし、本編(360秒)と月側確認区間(85秒)を再生します。
    /// EarthToMoonDirectorのforkで、F/R/H/Space、WASDQE+右ドラッグの操作は同じです。
    /// </summary>
    [ExecuteAlways]
    public sealed class EarthToMoon2Director:MonoBehaviour{
        [SerializeField]private EarthToMoon2Definition m_Definition;
        [SerializeField]private PlayableDirector m_Timeline;
        [SerializeField]private L.BakePlaybackController m_BakeControl;
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private AudioSource m_Ambience;
        [SerializeField]private EarthToMoon2Definition m_MainDefinition,m_PreviewDefinition;
        [SerializeField]private PlayableAsset m_MainTimeline,m_PreviewTimeline;
        [SerializeField]private string m_SceneGuid,m_MainGuid,m_MainHash,m_PreviewGuid,m_PreviewHash;
        [SerializeField]private EarthToMoon2RideRig m_Rig;
        [SerializeField]private EarthToMoon2MoonSurface m_MoonSurface;
        [SerializeField]private EarthToMoon2EarthSurface m_EarthSurface;
        private readonly List<EarthToMoon2RideModel.Pose> m_FreePath=new List<EarthToMoon2RideModel.Pose>();
        private bool m_Free,m_Returning,m_RightLook;
        private double m_ReturnCursor;
        private float m_Speed=3;
        private int m_SavedVSync,m_SavedFrameRate;
        private bool m_FramePacingApplied;
        private string m_FramePacingLabel="60 FPS LOCK";
        private double m_WarmupStarted=-1,m_WarmupLeavesSince;
        private int m_WarmupLeaves=-1;
        /// <summary>再生開始前の表面LODの待機中だけ上げる更新予算(ミリ秒)、葉の数が変わらなければ落ち着いたとみなす時間(秒)、待機の上限(秒)です。</summary>
        public const double WarmupBudgetMilliseconds=40,WarmupStableSeconds=2,WarmupTimeoutSeconds=30;
        /// <summary>要求階層までこの段数以内に細分化できれば、再生を始めます(浮いて見えたのは階層0〜2の数千km規模のパッチで、階層13では正しく乗った)。</summary>
        public const int WarmupLevelDeficit=4;
        /// <summary>再生開始前に、カメラに近い天体の表面LODが落ち着くのを待っている間はtrueです(演出は0秒で止まっています)。</summary>
        public bool WarmingUp=>this.m_WarmupStarted>=0;
        public bool Returning=>this.m_Returning;
        public bool PointerSeeking{get;set;}
        public bool PointerOverUi{get;set;}
        public int PointerSeekRequests{get;private set;}
        public event Action FreeCameraEntered;
        public bool Free=>this.m_Free;
        /// <summary>trueの間、自由カメラの移動と視点操作を外部(歩行モードEarthToMoon2Walker)がMoveFreeで書きます。</summary>
        public bool ExternalFreeMotion{get;set;}
        public float Speed=>this.m_Speed;
        public double TimeSeconds=>this.m_Timeline.time;
        public double Duration=>this.m_Definition.Duration;
        public EarthToMoon2Definition Definition=>this.m_Definition;
        public L.Transform CameraPose=>this.m_CameraPose;
        public Camera RenderCamera=>this.m_Camera;
        public PlayableDirector Timeline=>this.m_Timeline;
        public bool Playing=>this.m_Timeline.state==PlayState.Playing;
        public string FramePacingLabel=>this.m_FramePacingLabel;
        public EarthToMoon2MoonSurface MoonSurface=>this.m_MoonSurface;

        /// <summary>Builderが同じSceneの参照を設定します。</summary>
        public void Configure(EarthToMoon2Definition definition,PlayableDirector timeline,L.BakePlaybackController control,L.Transform pose,Camera camera,AudioSource ambience,EarthToMoon2MoonSurface moonSurface){
            this.m_Definition=definition;this.m_Timeline=timeline;this.m_BakeControl=control;this.m_CameraPose=pose;this.m_Camera=camera;this.m_Ambience=ambience;this.m_MoonSurface=moonSurface;
        }
        /// <summary>Builderが本編と確認区間のTimeline・Bake検証値を設定します。</summary>
        public void ConfigureSequences(EarthToMoon2Definition main,EarthToMoon2Definition preview,PlayableAsset mainTimeline,PlayableAsset previewTimeline,string sceneGuid,string mainGuid,string mainHash,string previewGuid,string previewHash,EarthToMoon2RideRig rig){
            this.m_MainDefinition=main;this.m_PreviewDefinition=preview;this.m_MainTimeline=mainTimeline;this.m_PreviewTimeline=previewTimeline;
            this.m_SceneGuid=sceneGuid;this.m_MainGuid=mainGuid;this.m_MainHash=mainHash;this.m_PreviewGuid=previewGuid;this.m_PreviewHash=previewHash;this.m_Rig=rig;
        }
        /// <summary>Builderが地球の表面(再生開始前の待機の判定に使う)を設定します。</summary>
        public void ConfigureEarthSurface(EarthToMoon2EarthSurface earthSurface){this.m_EarthSurface=earthSurface;}
        /// <summary>本編(false)または月側確認区間(true)を選び、先頭から再生します。</summary>
        public void SelectSequence(bool preview){
            if(this.m_MainDefinition==null){this.Replay();return;}
            this.m_Timeline.Stop();this.m_Definition=this.m_MainDefinition;this.m_Timeline.playableAsset=this.m_MainTimeline;
            string guid=this.m_MainGuid,hash=this.m_MainHash;
            if(preview){this.m_Definition=this.m_PreviewDefinition;this.m_Timeline.playableAsset=this.m_PreviewTimeline;guid=this.m_PreviewGuid;hash=this.m_PreviewHash;}
            this.m_BakeControl.ConfigureExpectations(this.m_SceneGuid,guid,hash);this.m_Timeline.RebuildGraph();this.Replay();
        }
        public void PointerSeek(double seconds){if(!this.PointerSeeking){return;}this.PointerSeekRequests++;this.Seek(seconds);}

        private void Start(){
            if(!Application.isPlaying){return;}
            this.m_SavedVSync=QualitySettings.vSyncCount;this.m_SavedFrameRate=Application.targetFrameRate;
            this.ApplyStableSixtyFps();
            this.SelectSequence(false);
        }
        private void OnDisable(){
            this.EndWarmup();
            if(Application.isPlaying&&this.m_FramePacingApplied){QualitySettings.vSyncCount=this.m_SavedVSync;Application.targetFrameRate=this.m_SavedFrameRate;this.m_FramePacingApplied=false;}
        }
        /// <summary>表示リフレッシュへ同期して60 FPS以上を優先し、同期不能時だけソフト制限を使います。</summary>
        private void ApplyStableSixtyFps(){
            if(Application.isEditor){
                QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;this.m_FramePacingLabel="UNLIMITED / 120 Hz BAKE";this.m_FramePacingApplied=true;return;
            }
            double refresh=Screen.currentResolution.refreshRateRatio.value;
            if(refresh>=59.5){QualitySettings.vSyncCount=1;Application.targetFrameRate=-1;this.m_FramePacingLabel=$"VSYNC {refresh:0.#} Hz / 60 FPS MIN";}
            else{QualitySettings.vSyncCount=0;Application.targetFrameRate=60;this.m_FramePacingLabel="60 FPS / SOFTWARE";}
            this.m_FramePacingApplied=true;
        }
        private void Update(){
            if(!Application.isPlaying||this.m_Timeline==null){return;}
            if(this.WarmingUp){this.UpdateWarmup();return;}
            Keyboard k=Keyboard.current;
            if(k!=null&&!this.m_Returning){
                if(k.escapeKey.wasPressedThisFrame){Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
                if(k.fKey.wasPressedThisFrame){this.EnterFree();}
                if(k.rKey.wasPressedThisFrame){this.Replay();}
                if(k.hKey.wasPressedThisFrame){this.ResumeCinematic();}
                if(k.spaceKey.wasPressedThisFrame&&!this.m_Free){this.TogglePause();}
            }
            if(this.m_Returning){this.UpdateReturn();}
            else if(this.m_Free){this.UpdateFree();}
            else if(this.TimeSeconds>=this.Duration-0.02){this.EnterFree();}
        }
        /// <summary>先頭から再生します。明示的な再開操作のみ開始地点へ再配置します。</summary>
        public void Replay(){
            this.Seek(0);
            if(Application.isPlaying&&this.BeginWarmup()){return;}
            this.StartPlayback();
        }
        private void StartPlayback(){this.m_Timeline.Play();if(this.m_Ambience!=null&&!this.m_Ambience.isPlaying){this.m_Ambience.Play();}}

        /// <summary>
        /// 表面LODの準備判定です。要求階層に達して作業が止まったか、要求階層までWarmupLevelDeficit段以内に細分化したか、
        /// 1段以上細分化したうえで葉の数がWarmupStableSeconds変わらなければ準備済みです。
        /// 完全な収束は待ちません(高度3kmでは細分化が表示パッチの上限近くまで続き、待機が上限まで延びて、再生開始後の描画も重くなった)。
        /// </summary>
        public static bool SurfaceReady(int deepestLevel,int desiredLevel,string workStage,double stableSeconds){
            if(desiredLevel>0&&deepestLevel>=desiredLevel&&workStage=="idle"){return true;}
            if(desiredLevel>0&&deepestLevel>=desiredLevel-WarmupLevelDeficit){return true;}
            return deepestLevel>0&&stableSeconds>=WarmupStableSeconds;
        }

        /// <summary>
        /// 再生開始前に、演出を0秒で止めたまま、カメラに近い天体の表面LODが落ち着くのを待ちます(Play直後はLODが最も粗く、
        /// 冒頭の降下中も粗いパッチのまま描かれて、地上ステーションが海の上に浮いて見えたため)。待機中だけ地球の更新予算を上げます。
        /// </summary>
        private bool BeginWarmup(){
            if(this.WarmupLod()==null){return false;}
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
            this.m_WarmupStarted=now;this.m_WarmupLeaves=-1;this.m_WarmupLeavesSince=now;
            if(this.m_EarthSurface!=null){this.m_EarthSurface.OverrideUpdateBudget(WarmupBudgetMilliseconds);}
            if(this.m_MoonSurface!=null){this.m_MoonSurface.OverrideUpdateBudget(WarmupBudgetMilliseconds);}
            // 画面を覆っている間は補間を見せる必要がないため、補間なしで同じフレームに分割を重ねます(共有coreのopt-in)。
            this.SetFastRefinement(true);
            return true;
        }
        private void UpdateWarmup(){
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
            PlanetSurfaceLod lod=this.WarmupLod();
            bool ready=true;
            if(lod!=null){
                PlanetSurfaceDiagnostics d=lod.Diagnostics;
                if(d.LeafCount!=this.m_WarmupLeaves){this.m_WarmupLeaves=d.LeafCount;this.m_WarmupLeavesSince=now;}
                ready=SurfaceReady(d.DeepestLevel,d.DesiredLevel,lod.LastTerrainWorkStage,now-this.m_WarmupLeavesSince);
            }
            if(!ready&&now-this.m_WarmupStarted<WarmupTimeoutSeconds){return;}
            this.EndWarmup();
            this.StartPlayback();
        }
        private void EndWarmup(){
            if(this.m_WarmupStarted<0){return;}
            this.m_WarmupStarted=-1;
            if(this.m_EarthSurface!=null){this.m_EarthSurface.OverrideUpdateBudget(null);}
            if(this.m_MoonSurface!=null){this.m_MoonSurface.OverrideUpdateBudget(null);}
            this.SetFastRefinement(false);
        }
        /// <summary>地球と月の表面LODのFastRefinement(共有coreのopt-in)を切り替えます。受入撮影の待機でも使います。</summary>
        public void SetFastRefinement(bool enabled){
            if(this.m_EarthSurface!=null){
                var earth=this.m_EarthSurface.GetComponent<PlanetSurfaceLod>();
                if(earth!=null){earth.FastRefinement=enabled;}
            }
            if(this.m_MoonSurface!=null&&this.m_MoonSurface.Lod!=null){this.m_MoonSurface.Lod.FastRefinement=enabled;}
        }
        /// <summary>カメラに近い天体の表面LODです。まだ初期化されていなければnullです。</summary>
        private PlanetSurfaceLod WarmupLod(){
            PlanetSurfaceLod earth=null,moon=null;
            if(this.m_EarthSurface!=null&&this.m_EarthSurface.isActiveAndEnabled){earth=this.m_EarthSurface.GetComponent<PlanetSurfaceLod>();}
            if(this.m_MoonSurface!=null&&this.m_MoonSurface.isActiveAndEnabled){moon=this.m_MoonSurface.Lod;}
            if(moon!=null&&this.Altitude<this.EarthAltitude){return moon;}
            return earth;
        }
        public void TogglePause(){
            if(this.m_Returning){return;}
            if(this.m_Free){this.ResumeCinematic();return;}
            if(this.Playing){this.m_Timeline.Pause();if(this.m_Ambience!=null){this.m_Ambience.Pause();}}
            else{this.m_Timeline.Play();if(this.m_Ambience!=null){this.m_Ambience.UnPause();}}
        }
        /// <summary>演出時刻(秒)へ移動し、カメラ・乗り物・扉を同時刻へ復元します。</summary>
        public void Seek(double seconds){
            this.EndWarmup();
            this.m_Free=false;this.m_Returning=false;this.m_FreePath.Clear();this.m_BakeControl.ExternalOverride=L.PoseBakeRejection.None;
            if(this.m_Ambience!=null){this.m_Ambience.Pause();}
            this.m_Timeline.Pause();this.m_Timeline.time=Math.Clamp(seconds,0,this.Duration-0.001);this.m_Timeline.Evaluate();
            this.ApplyTimelineFallbackWhenBakeUnavailable();
            if(this.m_Rig!=null){this.m_Rig.Apply(this.TimeSeconds,this.m_Definition.LunarPreview);}
        }
        private void LateUpdate(){
            if(!Application.isPlaying||this.m_Timeline==null||this.m_Free||this.m_Returning){return;}
            this.ApplyTimelineFallbackWhenBakeUnavailable();
            if(this.m_Rig!=null){this.m_Rig.Apply(this.TimeSeconds,this.m_Definition.LunarPreview);}
        }
        /// <summary>PoseBakeが対象を解決できない間だけ、同一のLogical経路を評価して姿勢を維持します。</summary>
        private void ApplyTimelineFallbackWhenBakeUnavailable(){
            if(this.m_Definition==null||this.m_CameraPose==null||this.m_Timeline==null||
               (this.m_BakeControl!=null&&this.m_BakeControl.AllChannelsApplied)){return;}
            this.m_Definition.Sample(this.m_Timeline.time,out L.Position3 position,out L.Quaternion rotation);
            this.WritePose(position.Value,rotation);
        }
        public void EnterFree(){
            if(this.m_Free||this.m_Returning){return;}
            this.EndWarmup();
            this.m_Timeline.Pause();this.m_BakeControl.ExternalOverride=L.PoseBakeRejection.UserCameraOverride;
            if(this.m_Ambience!=null){this.m_Ambience.Pause();}
            this.m_FreePath.Clear();this.RecordFreePose();
            this.m_Free=true;
            this.FreeCameraEntered?.Invoke();
        }
        /// <summary>自由カメラへ切り替え、指定した姿勢に置きます。受入の固定ショット(自動撮影)で使います。</summary>
        public void PlaceFree(L.Vector3 position,Q rotation){
            this.EnterFree();
            this.WritePose(position,EarthToMoon2Math.Rotation(rotation));
            this.m_FreePath.Clear();this.RecordFreePose();
        }
        /// <summary>自由カメラ中だけ、外部の操作(歩行モード)が決めた姿勢を書き、「演出へ復帰」の経路へ記録します。</summary>
        public void MoveFree(L.Vector3 position,Q rotation){
            if(!this.m_Free||this.m_Returning){return;}
            this.WritePose(position,EarthToMoon2Math.Rotation(rotation));
            this.RecordFreePose();
        }
        private void RecordFreePose(){this.m_FreePath.Add(new EarthToMoon2RideModel.Pose(this.m_CameraPose.LocalPosition,EarthToMoon2Math.UnityRotation(this.m_CameraPose.LocalRotation)));}
        public void ResumeCinematic(){
            if(!this.m_Free||this.m_FreePath.Count==0){return;}
            this.RecordFreePose();this.m_Free=false;this.m_Returning=true;this.m_ReturnCursor=this.m_FreePath.Count-1;
        }
        private void UpdateReturn(){
            // 記録間隔はフレーム単位。最長約12秒で全記録点を逆順補間します。
            this.m_ReturnCursor=Math.Max(0,this.m_ReturnCursor-UnityEngine.Time.unscaledDeltaTime*Math.Max(30,this.m_FreePath.Count/12d));
            int a=(int)this.m_ReturnCursor,b=Math.Min(a+1,this.m_FreePath.Count-1);double f=this.m_ReturnCursor-a;
            var p=this.m_FreePath[a];var q=this.m_FreePath[b];
            this.WritePose(EarthToMoon2Math.Lerp(p.Position,q.Position,EarthToMoon2Math.Number(f)),EarthToMoon2Math.Rotation(Q.Slerp(p.Rotation,q.Rotation,(float)f)));
            if(this.m_ReturnCursor<=0){
                this.m_Returning=false;this.m_FreePath.Clear();this.m_BakeControl.ExternalOverride=L.PoseBakeRejection.None;this.m_Timeline.Play();
                if(this.m_Ambience!=null){this.m_Ambience.UnPause();}
            }
        }
        public void ReturnToFacility(){this.Seek(this.Duration-0.001);this.EnterFree();this.m_Speed=3;}
        /// <summary>カメラの月面からの高度(メートル)。月の平均半径基準です。</summary>
        public double Altitude=>EarthToMoon2Math.Length(EarthToMoon2Math.Subtract(this.m_CameraPose.LocalPosition,EarthToMoon2Math.MoonCenter))-EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius);
        /// <summary>カメラの地球中心からの距離(メートル)。</summary>
        public double DistanceFromEarth=>EarthToMoon2Math.Length(this.m_CameraPose.LocalPosition);
        /// <summary>カメラの地球平均半径からの高度(メートル)。</summary>
        public double EarthAltitude=>this.DistanceFromEarth-EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);

        private void UpdateFree(){
            Mouse m=Mouse.current;Keyboard k=Keyboard.current;if(m==null||k==null){return;}
            if(this.PointerSeeking||this.ExternalFreeMotion){return;}
            if(!this.PointerOverUi&&Mathf.Abs(m.scroll.ReadValue().y)>0){this.m_Speed=Mathf.Clamp(this.m_Speed*Mathf.Pow(1.65f,Mathf.Sign(m.scroll.ReadValue().y)),0.02f,10000000f);}
            if(m.rightButton.wasPressedThisFrame){this.m_RightLook=!this.PointerOverUi;}
            if(!m.rightButton.isPressed){this.m_RightLook=false;}
            Q rotation=EarthToMoon2Math.UnityRotation(this.m_CameraPose.LocalRotation);
            if(this.m_RightLook){
                Vector2 delta=m.delta.ReadValue();
                V up=V.back;if(this.DistanceFromEarth<EarthToMoon2Math.Read(EarthToMoon2Math.Distance)/2){up=V.forward;}
                rotation=Q.AngleAxis(delta.x*0.12f,up)*rotation*Q.AngleAxis(-delta.y*0.12f,V.right);
            }
            V input=V.zero;
            if(k.wKey.isPressed){input.z+=1;}
            if(k.sKey.isPressed){input.z-=1;}
            if(k.aKey.isPressed){input.x-=1;}
            if(k.dKey.isPressed){input.x+=1;}
            if(k.qKey.isPressed){input.y-=1;}
            if(k.eKey.isPressed){input.y+=1;}
            float boost=1;if(k.leftShiftKey.isPressed){boost=8;}
            V direction=rotation*input.normalized;
            L.Vector3 step=EarthToMoon2Math.Scale(EarthToMoon2Math.Local(direction.x,direction.y,direction.z),EarthToMoon2Math.Number(this.m_Speed*boost*UnityEngine.Time.unscaledDeltaTime));
            L.Vector3 p=EarthToMoon2Math.Add(this.m_CameraPose.LocalPosition,step);
            p=this.KeepOutsideMoon(p);
            p=this.KeepOutsideEarth(p);
            this.WritePose(p,EarthToMoon2Math.Rotation(rotation));
            this.RecordFreePose();
        }
        private L.Vector3 KeepOutsideMoon(L.Vector3 p){
            if(this.m_MoonSurface!=null&&this.m_MoonSurface.isActiveAndEnabled){return this.m_MoonSurface.ClampParentSpacePosition(p,EarthToMoon2RideModel.EyeHeight);}
            return KeepOutsideSphere(p,EarthToMoon2Math.MoonCenter,EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius)+0.25);
        }
        // 地球でも月と同じく、描画と同じ地表(島と海面)から目の高さより下へ入れません。
        // (以前は平均半径の外側だけを保証していたため、海抜より高い島の陸では地面の中へ入れ、地表を下から見て縦縞の壁が見えました。)
        private L.Vector3 KeepOutsideEarth(L.Vector3 p){
            if(this.m_EarthSurface!=null&&this.m_EarthSurface.isActiveAndEnabled){
                if(this.m_EarthSurface.GetSurfaceClearanceMeters(p)>=EarthToMoon2RideModel.EyeHeight){return p;}
                return this.m_EarthSurface.SetParentSpaceSurfaceClearance(p,EarthToMoon2RideModel.EyeHeight);
            }
            return KeepOutsideSphere(p,L.Vector3.Zero,EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius)+0.25);
        }
        private static L.Vector3 KeepOutsideSphere(L.Vector3 p,L.Vector3 center,double minimum){
            L.Vector3 delta=EarthToMoon2Math.Subtract(p,center);
            if(EarthToMoon2Math.Length(delta)>=minimum){return p;}
            if(!L.Vector3.TryNormalize(delta,out L.Vector3 normal)){normal=EarthToMoon2Math.Local(0,1,0);}
            return EarthToMoon2Math.Add(center,EarthToMoon2Math.Scale(normal,EarthToMoon2Math.Number(minimum)));
        }
        private void WritePose(L.Vector3 p,L.Quaternion q){this.m_CameraPose.LocalPosition=p;this.m_CameraPose.LocalRotation=q;this.m_CameraPose.SyncUnityTransform();}
    }
}
