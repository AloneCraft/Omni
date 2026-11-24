using Omni.Moon;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon.unityのDemo Director。Timelineと自由入力の書き込みを排他にし、本編(360秒)と月側確認区間(85秒)を再生します。
    /// 旧EarthToMoonDirectorのforkで、F/R/H/Space、WASDQE+右ドラッグの操作は同じです。
    /// </summary>
    [ExecuteAlways]
    public sealed class EarthToMoonDirector:MonoBehaviour{
        [SerializeField] private global::Omni.Celestial.CelestialCatalogAsset m_CelestialCatalog;
        public global::Omni.Celestial.CelestialCatalogAsset CelestialCatalog => this.m_CelestialCatalog;
#if UNITY_EDITOR
        public void AssignCelestialCatalogForEditor() => this.m_CelestialCatalog = global::Omni.Demos.Celestial.DemoCelestialCatalog.LoadForEditor();
#endif

        [SerializeField]private EarthToMoonDefinition m_Definition;
        [SerializeField]private PlayableDirector m_Timeline;
        [SerializeField]private L.BakePlaybackController m_BakeControl;
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private AudioSource m_Ambience;
        [SerializeField]private EarthToMoonDefinition m_MainDefinition,m_PreviewDefinition;
        [SerializeField]private PlayableAsset m_MainTimeline,m_PreviewTimeline;
        [SerializeField]private string m_SceneGuid,m_MainGuid,m_MainHash,m_PreviewGuid,m_PreviewHash;
        [SerializeField]private EarthToMoonRideRig m_Rig;
        [SerializeField]private MoonSurface m_MoonSurface;
        [SerializeField]private EarthToMoonEarthSurface m_EarthSurface;
        private readonly List<EarthToMoonRideModel.Pose> m_FreePath=new List<EarthToMoonRideModel.Pose>();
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
        /// <summary>録画のロックステップ中に、1フレームの表面LODの収束を待つ実時間の上限(秒)と、その間の更新予算(ミリ秒)です。</summary>
        public const double LockstepBudgetMilliseconds=40;
        private bool m_Lockstep;
        private double m_LockstepMaxWaitSeconds,m_LockstepTotalWaitSeconds;
        private int m_LockstepFrames,m_LockstepWaitedFrames,m_LockstepUnsettledFrames;
        private bool m_LockstepLastSettled;
        /// <summary>
        /// 録画のロックステップ中はtrueです。毎フレーム、表面LODが落ち着くまで同じフレームの中で更新を繰り返してから描画されます
        /// (Recorderは1フレーム1/60秒で進むので、待っても演出の時間は進まず、重複フレームも出ません)。
        /// </summary>
        public bool RecordingLockstep=>this.m_Lockstep;
        /// <summary>ロックステップを始めてからの統計(総フレーム数、2回以上の更新が要ったフレーム数、上限で打ち切った未収束フレーム数、最長と合計の待ち秒)です。</summary>
        public int LockstepFrames=>this.m_LockstepFrames;
        public int LockstepWaitedFrames=>this.m_LockstepWaitedFrames;
        public int LockstepUnsettledFrames=>this.m_LockstepUnsettledFrames;
        public double LockstepMaxWaitSeconds=>this.m_LockstepMaxWaitSeconds;
        public double LockstepTotalWaitSeconds=>this.m_LockstepTotalWaitSeconds;
        /// <summary>直近のフレームで、地球と月の表面LODがどちらも落ち着いて終わったか。録画の開始前に先頭で収束したかの確認に使います。</summary>
        public bool LockstepLastSettled=>this.m_LockstepLastSettled;
        /// <summary>再生開始前に、カメラに近い天体の表面LODが落ち着くのを待っている間はtrueです(演出は0秒で止まっています)。</summary>
        public bool WarmingUp=>this.m_WarmupStarted>=0;
        public bool Returning=>this.m_Returning;
        public bool PointerSeeking{get;set;}
        public bool PointerOverUi{get;set;}
        public int PointerSeekRequests{get;private set;}
        public event Action FreeCameraEntered;
        public bool Free=>this.m_Free;
        /// <summary>trueの間、自由カメラの移動と視点操作を外部(歩行モードEarthToMoonWalker)がMoveFreeで書きます。</summary>
        public bool ExternalFreeMotion{get;set;}
        public float Speed=>this.m_Speed;
        public double TimeSeconds=>this.m_Timeline.time;
        /// <summary>再生の長さ(Timeline のアセットの長さ。アセットが無ければ章の定義の長さ)。</summary>
        public double Duration=>this.m_Timeline!=null&&this.m_Timeline.playableAsset!=null?this.m_Timeline.playableAsset.duration:this.m_Definition.Duration;
        public EarthToMoonDefinition Definition=>this.m_Definition;
        public L.Transform CameraPose=>this.m_CameraPose;
        public Camera RenderCamera=>this.m_Camera;
        public PlayableDirector Timeline=>this.m_Timeline;
        public bool Playing=>this.m_Timeline.state==PlayState.Playing;
        public string FramePacingLabel=>this.m_FramePacingLabel;
        public MoonSurface MoonSurface=>this.m_MoonSurface;

        /// <summary>Builderが同じSceneの参照を設定します。</summary>
        public void Configure(EarthToMoonDefinition definition,PlayableDirector timeline,L.BakePlaybackController control,L.Transform pose,Camera camera,AudioSource ambience,MoonSurface moonSurface){
            this.m_Definition=definition;this.m_Timeline=timeline;this.m_BakeControl=control;this.m_CameraPose=pose;this.m_Camera=camera;this.m_Ambience=ambience;this.m_MoonSurface=moonSurface;
        }
        /// <summary>Builderが本編と確認区間のTimeline・Bake検証値を設定します。</summary>
        public void ConfigureSequences(EarthToMoonDefinition main,EarthToMoonDefinition preview,PlayableAsset mainTimeline,PlayableAsset previewTimeline,string sceneGuid,string mainGuid,string mainHash,string previewGuid,string previewHash,EarthToMoonRideRig rig){
            this.m_MainDefinition=main;this.m_PreviewDefinition=preview;this.m_MainTimeline=mainTimeline;this.m_PreviewTimeline=previewTimeline;
            this.m_SceneGuid=sceneGuid;this.m_MainGuid=mainGuid;this.m_MainHash=mainHash;this.m_PreviewGuid=previewGuid;this.m_PreviewHash=previewHash;this.m_Rig=rig;
        }
        /// <summary>Builderが地球の表面(再生開始前の待機の判定に使う)を設定します。</summary>
        public void ConfigureEarthSurface(EarthToMoonEarthSurface earthSurface){this.m_EarthSurface=earthSurface;}
        /// <summary>本編(false)または月側確認区間(true)を選び、先頭から再生します。</summary>
        public void SelectSequence(bool preview){
            if(this.m_MainDefinition==null){this.Replay();return;}
            this.m_Timeline.Stop();this.m_Definition=this.m_MainDefinition;this.m_Timeline.playableAsset=this.m_MainTimeline;
            string guid=this.m_MainGuid,hash=this.m_MainHash;
            if(preview){this.m_Definition=this.m_PreviewDefinition;this.m_Timeline.playableAsset=this.m_PreviewTimeline;guid=this.m_PreviewGuid;hash=this.m_PreviewHash;}
            this.m_BakeControl.ConfigureExpectations(this.m_SceneGuid,guid,hash);this.m_Timeline.RebuildGraph();this.Replay();
        }
        /// <summary>
        /// 時刻 <paramref name="seconds"/> の章を、今の Timeline のアセットの字幕のクリップから求める(クリップが正本。動かすと字幕の時刻が変わる)。
        /// その時刻より前に始まった最後のクリップの章(クリップの間の隙間は前の章のまま。最初のクリップより前は最初の章)。
        /// 最後のクリップが終わった後は、その次の章(最後の章。本編と月側確認区間の終わりで「自由に観察」を出すため。最後のクリップの章が最後の章なら、その章のまま)。
        /// <paramref name="ordinal"/> は字幕のクリップの中の順番(0 から。最後の章の後は字幕のクリップの数)。字幕のクリップが無い・章番号が未設定なら false。
        /// </summary>
        public bool TryChapterAt(double seconds,out int chapter,out int ordinal){
            chapter=-1;ordinal=-1;
            if(this.m_Timeline==null||!(this.m_Timeline.playableAsset is TimelineAsset timeline)){return false;}
            var clips=new List<(double start,double end,int chapter)>();
            foreach(TrackAsset output in timeline.GetOutputTracks()){
                if(!(output is EarthToMoonPresentationTrack)){continue;}
                foreach(TimelineClip clip in output.GetClips()){if(clip.asset is EarthToMoonPresentationPlayableClip c){clips.Add((clip.start,clip.start+clip.duration,c.Chapter));}}
            }
            if(clips.Count==0){return false;}
            clips.Sort((a,b)=>a.start.CompareTo(b.start));
            var last=clips[clips.Count-1];
            double lastEnd=double.MinValue;
            foreach(var c in clips){lastEnd=Math.Max(lastEnd,c.end);}
            if(seconds>=lastEnd&&last.chapter>=0&&last.chapter+1<EarthToMoonRideModel.Titles.Length){
                chapter=last.chapter+1;ordinal=clips.Count;return true;
            }
            int found=0;
            for(int i=1;i<clips.Count;i++){if(seconds>=clips[i].start){found=i;}else{break;}}
            chapter=clips[found].chapter;ordinal=found;
            return chapter>=0&&chapter<EarthToMoonRideModel.Titles.Length;
        }

        /// <summary>今の Timeline のアセットのカメラの焼き込みから、時刻 <paramref name="seconds"/> の姿勢を読む(再生と同じ正本と検証)。</summary>
        public bool TrySampleCamera(double seconds,out L.Position3 position,out L.Quaternion rotation){
            position=L.Position3.Zero;rotation=L.Quaternion.Identity;
            if(this.m_Timeline==null||!(this.m_Timeline.playableAsset is TimelineAsset timeline)){return false;}
            string scene=this.m_BakeControl!=null?this.m_BakeControl.ExpectedSceneGuid:null,source=this.m_BakeControl!=null?this.m_BakeControl.ExpectedSourceGuid:null,hash=this.m_BakeControl!=null?this.m_BakeControl.ExpectedContentHash:null;
            return L.PoseBakeTrack.TrySamplePose(timeline,"Camera",seconds,scene,source,hash,out position,out rotation,out _);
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
            this.SetRecordingLockstep(false);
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
        /// 地形(VG)の準備判定です。選ばれたCellがすべて描けて、作っているCellが無い状態(IsSettled)が、WarmupStableSeconds続けば準備済みです。
        /// </summary>
        public static bool TerrainReady(PlanetTerrainDiagnostics diagnostics,double stableSeconds){
            return diagnostics.IsSettled&&stableSeconds>=WarmupStableSeconds;
        }

        /// <summary>
        /// 再生開始前に、演出を0秒で止めたまま、カメラに近い天体の表面LODが落ち着くのを待ちます(Play直後はLODが最も粗く、
        /// 冒頭の降下中も粗いパッチのまま描かれて、地上ステーションが海の上に浮いて見えたため)。待機中だけ地球の更新予算を上げます。
        /// </summary>
        private bool BeginWarmup(){
            // 録画のロックステップ中は準備中の幕を録画に入れません。開始地点の収束は録画の開始前に、毎フレームの収束待ちで済ませます。
            if(this.m_Lockstep||!this.HasWarmupTarget){return false;}
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
            this.m_WarmupStarted=now;this.m_WarmupLeaves=-1;this.m_WarmupLeavesSince=now;
            if(this.m_EarthSurface!=null){this.m_EarthSurface.OverrideUpdateBudget(WarmupBudgetMilliseconds);}
            if(this.m_MoonSurface!=null){this.m_MoonSurface.OverrideUpdateBudget(WarmupBudgetMilliseconds);}
            return true;
        }
        private void UpdateWarmup(){
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
            bool ready=true;
            if(this.TryGetWarmupDiagnostics(out PlanetTerrainDiagnostics d)){
                if(d.DrawnCells!=this.m_WarmupLeaves){this.m_WarmupLeaves=d.DrawnCells;this.m_WarmupLeavesSince=now;}
                ready=TerrainReady(d,now-this.m_WarmupLeavesSince);
            }
            if(!ready&&now-this.m_WarmupStarted<WarmupTimeoutSeconds){return;}
            this.EndWarmup();
            this.StartPlayback();
        }
        private void EndWarmup(){
            if(this.m_WarmupStarted<0){return;}
            this.m_WarmupStarted=-1;
            // 録画のロックステップは予算と補間なしの設定を自分で持つので、待機の終わりで戻しません。
            if(this.m_Lockstep){return;}
            if(this.m_EarthSurface!=null){this.m_EarthSurface.OverrideUpdateBudget(null);}
            if(this.m_MoonSurface!=null){this.m_MoonSurface.OverrideUpdateBudget(null);}
        }
        /// <summary>カメラに近い天体(月が近ければ月、そうでなければ地球)の地形の診断値です。まだ初期化されていなければfalseです。</summary>
        private bool TryGetWarmupDiagnostics(out PlanetTerrainDiagnostics diagnostics){
            diagnostics=default;
            if(this.MoonIsWarmupTarget()){diagnostics=this.m_MoonSurface.Diagnostics;return true;}
            if(this.m_EarthSurface!=null&&this.m_EarthSurface.isActiveAndEnabled&&this.m_EarthSurface.Terrain!=null){diagnostics=this.m_EarthSurface.Diagnostics;return true;}
            return false;
        }
        private bool HasWarmupTarget=>this.MoonIsWarmupTarget()||(this.m_EarthSurface!=null&&this.m_EarthSurface.isActiveAndEnabled&&this.m_EarthSurface.Terrain!=null);
        /// <summary>カメラに近い天体が月か(月がVGの地形で初期化済みで、月の表面の方が近い)。</summary>
        private bool MoonIsWarmupTarget(){
            return this.m_MoonSurface!=null&&this.m_MoonSurface.isActiveAndEnabled&&this.m_MoonSurface.Terrain!=null&&this.Altitude<this.EarthAltitude;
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
            if(!Application.isPlaying||this.m_Timeline==null){return;}
            this.UpdatePrefetch();
            if(!this.m_Free&&!this.m_Returning){
                this.ApplyTimelineFallbackWhenBakeUnavailable();
                if(this.m_Rig!=null){this.m_Rig.Apply(this.TimeSeconds,this.m_Definition.LunarPreview);}
            }
            if(this.m_Lockstep){this.RecordLockstepFrame();}
        }

        /// <summary>月面の先読みで見る、台本の先の時刻(秒)。降下では 2 秒ごとに見える Cell が 1 段細かくなるので、その少し先まで。</summary>
        public static readonly double[] PrefetchSecondsAhead={1,2};
        /// <summary>先読みを評価する間隔(秒)。Cell の選択を毎フレーム何回も走らせない。</summary>
        public const double PrefetchIntervalSeconds=.1;
        /// <summary>先の視点がこの高さ(m)より月に近いときだけ先読みする(遠い間は月の Cell が少なく、要らない)。</summary>
        public const double PrefetchMaximumAltitudeMeters=2.0e6;
        private double m_NextPrefetch;
        private bool m_Prefetching;
        /// <summary>先読みを止めます(検証で、先読みの有無を比べるため)。</summary>
        public bool PrefetchDisabled{get;set;}
        /// <summary>直近の先読みで、先の視点に要る Cell のうちまだ作れていない数(診断用)。</summary>
        public int LastPrefetchMissing{get;private set;}

        /// <summary>
        /// 台本どおりに再生している間、先の時刻のカメラの視点で見える月の Cell を前もって作らせます(<see cref="MoonSurface.Prefetch"/>)。
        /// 視点は再生と同じ Timeline のアセットのカメラの焼き込み(<see cref="TrySampleCamera"/>)から求めます。自由視点・戻り・止めている間は取り消します。
        /// </summary>
        private void UpdatePrefetch(){
            bool active=!this.PrefetchDisabled&&this.Playing&&!this.m_Free&&!this.m_Returning&&!this.PointerSeeking&&!this.WarmingUp&&
                        this.m_MoonSurface!=null&&this.m_MoonSurface.isActiveAndEnabled&&this.m_Camera!=null&&this.m_Definition!=null;
            if(!active){if(this.m_Prefetching){this.m_MoonSurface?.CancelPrefetch();this.m_Prefetching=false;}return;}
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
            if(now<this.m_NextPrefetch){return;}
            this.m_NextPrefetch=now+PrefetchIntervalSeconds;
            double time=this.m_Timeline.time;int missing=0;
            double moonRadius=EarthToMoonMath.Read(EarthToMoonMath.MoonRadius);
            foreach(double ahead in PrefetchSecondsAhead){
                double at=time+ahead;
                if(at>=this.Duration){break;}
                if(!this.TrySampleCamera(at,out L.Position3 position,out L.Quaternion rotation)){continue;}
                double altitude=EarthToMoonMath.Length(EarthToMoonMath.Subtract(position.Value,EarthToMoonMath.MoonCenter))-moonRadius;
                if(altitude>PrefetchMaximumAltitudeMeters){continue;}
                missing+=this.m_MoonSurface.Prefetch(position.Value,rotation,this.m_Camera,ahead).Missing;
                this.m_Prefetching=true;
            }
            this.LastPrefetchMissing=missing;
        }

        /// <summary>
        /// 録画のロックステップを切り替えます。入ると準備中の待機を終え、地球と月の更新予算をLockstepBudgetMillisecondsへ上げ、
        /// 補間なしの細分化(FastRefinement)にして統計を0へ戻します。切ると既定の予算と補間へ戻します。
        /// </summary>
        public void SetRecordingLockstep(bool enabled){
            if(this.m_Lockstep==enabled){return;}
            this.m_Lockstep=enabled;
            if(enabled){
                this.EndWarmup();
                this.ResetLockstepStats();
                if(this.m_EarthSurface!=null){this.m_EarthSurface.OverrideUpdateBudget(LockstepBudgetMilliseconds);}
                if(this.m_MoonSurface!=null){this.m_MoonSurface.OverrideUpdateBudget(LockstepBudgetMilliseconds);}
                return;
            }
            if(this.m_EarthSurface!=null){this.m_EarthSurface.OverrideUpdateBudget(null);}
            if(this.m_MoonSurface!=null){this.m_MoonSurface.OverrideUpdateBudget(null);}
        }

        /// <summary>ロックステップの統計を0へ戻します。録画の開始位置で先に収束させた後、本編の録画の分だけを数えるために使います。</summary>
        public void ResetLockstepStats(){
            this.m_LockstepFrames=0;this.m_LockstepWaitedFrames=0;this.m_LockstepUnsettledFrames=0;
            this.m_LockstepMaxWaitSeconds=0;this.m_LockstepTotalWaitSeconds=0;this.m_LockstepLastSettled=false;
        }

        /// <summary>
        /// 姿勢を適用した後(LateUpdate)の、録画のロックステップの1フレームの記録です。地球と月の地形(VG)のCellは描画の中で作られ、フレームの中で繰り返し進められないので、
        /// 待たずに、そのフレームで地形が落ち着いていたか(IsSettled)だけを数えます。落ち着いていないフレームを数えて、録画の品質の判断に使います。
        /// 録画の間は、Cellを作る予算を上げて(OverrideUpdateBudget)います。
        /// </summary>
        private void RecordLockstepFrame(){
            bool settled=true;
            if(this.m_EarthSurface!=null&&this.m_EarthSurface.isActiveAndEnabled&&this.m_EarthSurface.Terrain!=null&&!this.m_EarthSurface.Diagnostics.IsSettled){settled=false;}
            if(this.m_MoonSurface!=null&&this.m_MoonSurface.isActiveAndEnabled&&this.m_MoonSurface.Terrain!=null&&!this.m_MoonSurface.Diagnostics.IsSettled){settled=false;}
            this.m_LockstepFrames++;
            this.m_LockstepLastSettled=settled;
            if(!settled){this.m_LockstepUnsettledFrames++;}
        }
        /// <summary>PoseBakeが対象を解決できない間だけ、同じアセットの焼き込みを読んで姿勢を維持します(焼き込みが使えなければ何もしない)。</summary>
        private void ApplyTimelineFallbackWhenBakeUnavailable(){
            if(this.m_Definition==null||this.m_CameraPose==null||this.m_Timeline==null||
               (this.m_BakeControl!=null&&this.m_BakeControl.AllChannelsApplied)){return;}
            if(!this.TrySampleCamera(this.m_Timeline.time,out L.Position3 position,out L.Quaternion rotation)){return;}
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
            this.WritePose(position,EarthToMoonMath.Rotation(rotation));
            this.m_FreePath.Clear();this.RecordFreePose();
        }
        /// <summary>自由カメラ中だけ、外部の操作(歩行モード)が決めた姿勢を書き、「演出へ復帰」の経路へ記録します。</summary>
        public void MoveFree(L.Vector3 position,Q rotation){
            if(!this.m_Free||this.m_Returning){return;}
            this.WritePose(position,EarthToMoonMath.Rotation(rotation));
            this.RecordFreePose();
        }
        private void RecordFreePose(){this.m_FreePath.Add(new EarthToMoonRideModel.Pose(this.m_CameraPose.LocalPosition,EarthToMoonMath.UnityRotation(this.m_CameraPose.LocalRotation)));}
        public void ResumeCinematic(){
            if(!this.m_Free||this.m_FreePath.Count==0){return;}
            this.RecordFreePose();this.m_Free=false;this.m_Returning=true;this.m_ReturnCursor=this.m_FreePath.Count-1;
        }
        private void UpdateReturn(){
            // 記録間隔はフレーム単位。最長約12秒で全記録点を逆順補間します。
            this.m_ReturnCursor=Math.Max(0,this.m_ReturnCursor-UnityEngine.Time.unscaledDeltaTime*Math.Max(30,this.m_FreePath.Count/12d));
            int a=(int)this.m_ReturnCursor,b=Math.Min(a+1,this.m_FreePath.Count-1);double f=this.m_ReturnCursor-a;
            var p=this.m_FreePath[a];var q=this.m_FreePath[b];
            this.WritePose(EarthToMoonMath.Lerp(p.Position,q.Position,EarthToMoonMath.Number(f)),EarthToMoonMath.Rotation(Q.Slerp(p.Rotation,q.Rotation,(float)f)));
            if(this.m_ReturnCursor<=0){
                this.m_Returning=false;this.m_FreePath.Clear();this.m_BakeControl.ExternalOverride=L.PoseBakeRejection.None;this.m_Timeline.Play();
                if(this.m_Ambience!=null){this.m_Ambience.UnPause();}
            }
        }
        public void ReturnToFacility(){this.Seek(this.Duration-0.001);this.EnterFree();this.m_Speed=3;}
        /// <summary>カメラの月面からの高度(メートル)。月の平均半径基準です。</summary>
        public double Altitude=>EarthToMoonMath.Length(EarthToMoonMath.Subtract(this.m_CameraPose.LocalPosition,EarthToMoonMath.MoonCenter))-EarthToMoonMath.Read(EarthToMoonMath.MoonRadius);
        /// <summary>カメラの地球中心からの距離(メートル)。</summary>
        public double DistanceFromEarth=>EarthToMoonMath.Length(this.m_CameraPose.LocalPosition);
        /// <summary>カメラの地球平均半径からの高度(メートル)。</summary>
        public double EarthAltitude=>this.DistanceFromEarth-EarthToMoonMath.Read(EarthToMoonMath.EarthRadius);

        private void UpdateFree(){
            Mouse m=Mouse.current;Keyboard k=Keyboard.current;if(m==null||k==null){return;}
            if(this.PointerSeeking||this.ExternalFreeMotion){return;}
            if(!this.PointerOverUi&&Mathf.Abs(m.scroll.ReadValue().y)>0){this.m_Speed=Mathf.Clamp(this.m_Speed*Mathf.Pow(1.65f,Mathf.Sign(m.scroll.ReadValue().y)),0.02f,10000000f);}
            if(m.rightButton.wasPressedThisFrame){this.m_RightLook=!this.PointerOverUi;}
            if(!m.rightButton.isPressed){this.m_RightLook=false;}
            Q rotation=EarthToMoonMath.UnityRotation(this.m_CameraPose.LocalRotation);
            if(this.m_RightLook){
                Vector2 delta=m.delta.ReadValue();
                V up=V.back;if(this.DistanceFromEarth<EarthToMoonMath.Read(EarthToMoonMath.Distance)/2){up=V.forward;}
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
            L.Vector3 step=EarthToMoonMath.Scale(EarthToMoonMath.Local(direction.x,direction.y,direction.z),EarthToMoonMath.Number(this.m_Speed*boost*UnityEngine.Time.unscaledDeltaTime));
            L.Vector3 p=EarthToMoonMath.Add(this.m_CameraPose.LocalPosition,step);
            p=this.KeepOutsideMoon(p);
            p=this.KeepOutsideEarth(p);
            this.WritePose(p,EarthToMoonMath.Rotation(rotation));
            this.RecordFreePose();
        }
        private L.Vector3 KeepOutsideMoon(L.Vector3 p){
            if(this.m_MoonSurface!=null&&this.m_MoonSurface.isActiveAndEnabled){return this.m_MoonSurface.ClampParentSpacePosition(p,EarthToMoonRideModel.EyeHeight);}
            return KeepOutsideSphere(p,EarthToMoonMath.MoonCenter,EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)+0.25);
        }
        // 地球でも月と同じく、描画と同じ地表(島と海面)から目の高さより下へ入れません。
        // (以前は平均半径の外側だけを保証していたため、海抜より高い島の陸では地面の中へ入れ、地表を下から見て縦縞の壁が見えました。)
        private L.Vector3 KeepOutsideEarth(L.Vector3 p){
            if(this.m_EarthSurface!=null&&this.m_EarthSurface.isActiveAndEnabled){
                if(this.m_EarthSurface.GetSurfaceClearanceMeters(p)>=EarthToMoonRideModel.EyeHeight){return p;}
                return this.m_EarthSurface.SetParentSpaceSurfaceClearance(p,EarthToMoonRideModel.EyeHeight);
            }
            return KeepOutsideSphere(p,L.Vector3.Zero,EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)+0.25);
        }
        private static L.Vector3 KeepOutsideSphere(L.Vector3 p,L.Vector3 center,double minimum){
            L.Vector3 delta=EarthToMoonMath.Subtract(p,center);
            if(EarthToMoonMath.Length(delta)>=minimum){return p;}
            if(!L.Vector3.TryNormalize(delta,out L.Vector3 normal)){normal=EarthToMoonMath.Local(0,1,0);}
            return EarthToMoonMath.Add(center,EarthToMoonMath.Scale(normal,EarthToMoonMath.Number(minimum)));
        }
        private void WritePose(L.Vector3 p,L.Quaternion q){this.m_CameraPose.LocalPosition=p;this.m_CameraPose.LocalRotation=q;this.m_CameraPose.SyncUnityTransform();}
    }
}
