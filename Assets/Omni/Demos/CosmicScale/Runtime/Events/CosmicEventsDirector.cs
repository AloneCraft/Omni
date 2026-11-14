using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using Omni.Sequencer.Path;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicEvents.unity（宇宙イベント図鑑）の進行役（"CosmicEvents Director"）。再生位置（全体の実時間の秒）を進め、台本（<see cref="CosmicEventsScript"/>）から
    /// 今の場面・場面の進み・イベントの時刻を求め、今の場面の根だけを有効にして、その進め役（<see cref="CosmicEventStage"/>）を呼び、カメラの Logical 姿勢と
    /// shader の global を書きます。場面の境目は短く暗転します（HUD が <see cref="Fade"/> を黒の板で描く）。
    /// 起動引数・URL クエリ: cosmic-event=&lt;場面の ID か番号&gt;（そこから始める）、cosmic-autoplay=0、cosmic-lang=ja|en、cosmic-music=0。
    /// 操作: Space 一時停止、← → 前・次の場面、Home 最初から、ドラッグで視点を回す、H HUD、F3 技術情報、L 言語、M 音、O ワイプ。
    /// Edit Mode（Play していないとき）も、CosmicScale・CosmicHierarchy と同じ仕組み（<see cref="ICosmicEditModeAnimated"/>）で表示します:
    /// 再生位置は止めたまま Inspector のスライダーで選んだ位置を写し（Scene には保存しない）、場面の動き（回転など）だけを Editor から進めます。
    /// 入力・起動引数・BGM・効果音・露出は Play 中だけです。主カメラの姿勢は位置を変えたときだけ書き、保存の前に開始位置へ戻します。
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(-100)]
    public sealed class CosmicEventsDirector:MonoBehaviour,ICosmicEditModeAnimated,ILogicalTimelineSink,ILogicalTimelinePreview{
        public const string StartArgument="cosmic-event=";
        /// <summary>場面の境目の暗転の長さ（実時間の秒、境目の前後それぞれ）と、始めと終わりの静止の長さ。</summary>
        public const double FadeSeconds=0.7,OpeningHoldSeconds=3.0,EndingHoldSeconds=6.0;
        public const double TimeWrapSeconds=3600.0;
        /// <summary>ドラッグ 1 画素あたりの回転（度）と、縦の画角（度）。</summary>
        public const double DragDegreesPerPixel=0.15,VerticalFovDegrees=50;
        /// <summary>露出の基準（EV）。場面の進め役が <see cref="CosmicEventContext.ExposureEv"/> で足します。</summary>
        public const float BaseExposure=0.5f;

        private static readonly int StateId=Shader.PropertyToID("_CosmicState");
        private static readonly int TimeId=Shader.PropertyToID("_CosmicTime");
        private static readonly int KeyLightId=Shader.PropertyToID("_CosmicKeyLight");
        private static readonly int SkyId=Shader.PropertyToID("_CosmicSky");

        [Tooltip("星雲・銀河の3次元密度を起動時に焼く compute shader（CosmicVolumeBake、CosmicScale と共有）。")]
        [SerializeField]private ComputeShader m_VolumeBake;
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [Tooltip("場面の根（CosmicEventsScript.Scenes の順）。今の場面だけを有効にします。")]
        [SerializeField]private CosmicEventStage[] m_Stages=Array.Empty<CosmicEventStage>();
        [SerializeField]private Volume m_PostProcess;
        [SerializeField]private AudioSource m_Music,m_Effects,m_Loop;
        [SerializeField]private GameObject m_Observer;
        [Tooltip("Play の開始位置（全体の実時間の秒）。")]
        [SerializeField]private double m_StartPosition;
        [SerializeField,Range(0f,1f)]private float m_MusicVolume=0.4f;
        [SerializeField,Range(0f,1f)]private float m_EffectsVolume=0.8f;
        [Tooltip("自動再生の Timeline(クリップの並びの正本。始めの静止 → 各場面 → 終わりの静止)。クリップを動かす・伸ばすと再生が変わる。無い・不正なら自動再生は進まない。")]
        [SerializeField]private UnityEngine.Timeline.TimelineAsset m_AutoplayTimeline;
        public UnityEngine.Timeline.TimelineAsset AutoplayTimeline{get=>this.m_AutoplayTimeline;set=>this.m_AutoplayTimeline=value;}
        private string m_TimelineError;
        // Edit Mode の Timeline ウィンドウのスクラブ: 始める前の位置(プレビューを終えたら戻す)。
        private bool m_PreviewActive;
        private double m_PreviewPosition;

        private readonly Vector4[] m_GlobalState=new Vector4[CosmicScaleDirector.MaxBodies];
        private readonly CosmicEventContext m_Context=new CosmicEventContext();
        private ColorAdjustments m_Adjustments;
        private double m_Position,m_Seconds,m_EditSeconds,m_DragYaw,m_DragPitch,m_Fade,m_Distance;
        // Play 中の再生位置の正本(Timeline の時刻)。位置はこの時刻から CosmicEventsTimeline で求める。Edit Mode では使わない。
        private LogicalTimelineClock m_Clock;
        private LogicalTimelineDriver m_Timeline;
        private int m_ClockLoops;
        private CosmicVector m_Outward=new CosmicVector(0,0,1);
        private CosmicRotation m_Rotation=CosmicRotation.Identity;
        private L.Vector3 m_StageOrigin=L.Vector3.Zero;
        private int m_Scene=-1;
        private bool m_Playing=true,m_Started,m_MusicDisabled;
        private L.Vector3 m_WrittenPosition;
        private L.Quaternion m_WrittenRotation;
        private bool m_PoseWritten;

        public void Configure(L.Transform cameraPose,Camera camera,CosmicEventStage[] stages){this.m_CameraPose=cameraPose;this.m_Camera=camera;this.m_Stages=stages;}
        public void ConfigureVolumeBake(ComputeShader bake){this.m_VolumeBake=bake;}
        public void ConfigurePresentation(Volume postProcess,AudioSource music,AudioSource effects,AudioSource loop,GameObject observer){
            this.m_PostProcess=postProcess;this.m_Music=music;this.m_Effects=effects;this.m_Loop=loop;this.m_Observer=observer;
        }

        public bool Started=>this.m_Started;
        public bool Playing{get=>this.m_Playing;set=>this.m_Playing=value;}
        /// <summary>再生位置（全体の実時間の秒）。</summary>
        public double Position=>this.m_Position;
        /// <summary>Play 中の Timeline の時刻(秒、1周の中)。Timeline が無い(Edit Mode)ときは NaN。</summary>
        public double TimelineSeconds=>this.m_Clock!=null?this.m_Clock.Seconds:double.NaN;
        public int Scene=>Math.Max(this.m_Scene,0);
        public double Progress=>this.m_Context.Progress;
        public double EventTime=>this.m_Context.EventTime;
        public double Rate=>this.m_Context.Rate;
        /// <summary>場面の境目の暗転（0 = なし、1 = 真っ黒）。</summary>
        public double Fade=>this.m_Fade;
        /// <summary>主役までのカメラの距離（m）と、主役から見たカメラの向き（単位ベクトル、場面の根の軸）。</summary>
        public double CameraDistance=>this.m_Distance;
        public CosmicVector CameraOutward=>this.m_Outward;
        /// <summary>主カメラの Logical の位置と向き、今の場面の根の位置（HUD のラベルの投影）、今の場面のラベル。</summary>
        public L.Vector3 CameraPosition=>this.m_WrittenPosition;
        public CosmicRotation CameraRotation=>this.m_Rotation;
        public L.Vector3 StageOrigin=>this.m_StageOrigin;
        public System.Collections.Generic.IReadOnlyList<CosmicEventLabel> Labels=>this.m_Context.Labels;
        public double ExposureEv=>BaseExposure+this.m_Context.ExposureEv;
        public Camera RenderCamera=>this.m_Camera;
        public GameObject Observer=>this.m_Observer;
        public bool UiHidden{get;set;}
        public bool TechVisible{get;set;}
        public bool MusicMuted{get;set;}
        public bool AnyInputSeen{get;private set;}
        public bool InputSuppressed{get;set;}
        /// <summary>マウスが画面の UI（シークバー）の上にあるか、UI をドラッグ中か。HUD が書き、視点のドラッグ回転を止めます。</summary>
        public bool PointerOnUi{get;set;}
        /// <summary>1 フレームで進める時間（秒）。0 なら実時間。録画が実時間によらず 1/60 秒ずつ進めるのに使います。</summary>
        public static double FixedFrameSeconds;
        public event Action LanguageToggleRequested;

        // ICosmicEditModeAnimated（Edit Mode の Inspector のスライダー）。
        public double U=>this.m_Position;
        public double StartU=>this.m_StartPosition;
        public double MaxU=>CosmicEventsScript.TotalSeconds;
        public string EditModeStageName(double u)=>CosmicEventsStrings.Get(CosmicEventsScript.Scenes[CosmicEventsScript.SceneAt(u,out _)].TitleId);

        private void Start(){
            if(!Application.isPlaying){this.EnsureEditMode();return;}
            string[] arguments=Environment.GetCommandLineArgs();
            this.m_Position=StartOf(CosmicScaleDirector.FindArgument(StartArgument,arguments,Application.absoluteURL),this.m_StartPosition);
            if(CosmicScaleDirector.FindArgument(CosmicScaleDirector.AutoplayArgument,arguments,Application.absoluteURL)=="0"){this.m_Playing=false;}
            this.m_MusicDisabled=CosmicScaleMusic.IsDisabledByArguments(arguments,Application.absoluteURL);
            if(this.m_Music!=null){this.m_Music.loop=true;this.m_Music.playOnAwake=false;this.m_Music.spatialBlend=0;this.m_Music.volume=this.m_MusicVolume;}
            if(this.m_Effects!=null){this.m_Effects.loop=false;this.m_Effects.playOnAwake=false;this.m_Effects.spatialBlend=0;this.m_Effects.volume=this.m_EffectsVolume;}
            if(this.m_Loop!=null){this.m_Loop.loop=true;this.m_Loop.playOnAwake=false;this.m_Loop.spatialBlend=0;this.m_Loop.volume=0;}
            CosmicVolumeAtlas.EnsureBaked(this.m_VolumeBake);
            this.m_Started=true;
            // 最初(位置 0)から始めるときは始めの静止から、途中から始めるときはその位置からすぐ進む。
            this.EnsureTimeline();
            this.m_Clock?.Seek(this.m_Position<=0?0:CosmicEventsTimeline.SecondsAt(this.m_Position));
            this.Present();
        }

        /// <summary>
        /// Play 中の Timeline を用意する(CosmicScale と同じ作り)。クリップの並びの正本は保存した Timeline のアセット(<see cref="m_AutoplayTimeline"/>)。
        /// 時刻は <see cref="LogicalTimelineClock"/> が持ち、Scene の PlayableDirector(手動更新)がその時刻の有効な場面のクリップを渡す。
        /// アセットが無い・不正なら自動再生は進まない(エラーを 1 回出す)。
        /// </summary>
        private void EnsureTimeline(){
            if(this.m_Clock!=null&&this.m_Timeline!=null&&this.m_Timeline.Director!=null)return;
            var driver=CosmicTimelineAsset.Use(this,this.m_AutoplayTimeline,CosmicEventsTimeline.TryUse,"CosmicEvents",ref this.m_TimelineError);
            if(driver==null){this.m_Timeline=null;this.m_Clock=null;return;}
            double seconds=this.m_Clock!=null?this.m_Clock.Seconds:CosmicEventsTimeline.SecondsAt(this.m_Position);
            this.m_Clock=new LogicalTimelineClock(CosmicEventsTimeline.Duration,LogicalTimelineWrap.Loop){Playing=this.m_Playing};
            this.m_Clock.Seek(seconds);this.m_ClockLoops=this.m_Clock.Loops;
            this.m_Timeline=driver;
        }

        /// <summary>時計の今の時刻を Timeline で評価し、受け取った位置で書く。</summary>
        private void Present(){
            if(this.m_Timeline==null||this.m_Clock==null){this.Apply();return;}
            this.m_Timeline.Evaluate(this.m_Clock);
        }

        void ILogicalTimelineSink.Present(in LogicalTimelineSample sample){
            if(!CosmicEventsTimeline.TryPosition(in sample,out double position)){Debug.LogError("[CosmicEvents] unknown timeline clip: "+sample.ClipId);return;}
            if(!Application.isPlaying){
                // Edit Mode(Timeline ウィンドウのスクラブ): 始める前の位置を覚え、プレビューを終えたら戻す(EndPreview)。
                if(!this.EnsureEditMode()){return;}
                if(!this.m_PreviewActive){this.m_PreviewActive=true;this.m_PreviewPosition=this.m_Position;}
            }
            this.m_Position=position;
            this.Apply();
        }
        void ILogicalTimelineSink.PresentNone(double sequenceSeconds){}

        /// <summary>
        /// スクラブで書き換える部品(主カメラの姿勢と画角、場面の根の有効・無効、場面の中の Logical Transform)を登録する。プレビューを終えると Timeline が元へ戻す。
        /// </summary>
        void ILogicalTimelinePreview.GatherPreviewProperties(PlayableDirector director,UnityEngine.Timeline.IPropertyCollector driver){
            LogicalTimelinePreview.AddLogicalTransform(driver,this.m_CameraPose);
            if(this.m_Camera!=null){driver.AddFromComponent(this.m_Camera.gameObject,this.m_Camera);}
            foreach(var stage in this.m_Stages){
                if(stage==null){continue;}
                driver.AddFromName(stage.gameObject,"m_IsActive");
                CosmicTimelineAsset.AddAll(driver,stage.GetComponentsInChildren<L.Transform>(true));
            }
        }
        /// <summary>プレビューを終えたとき: 位置(Scene に無い値)を始める前へ戻し、場面の有効化とカメラを書き直す。</summary>
        void ILogicalTimelinePreview.EndPreview(){
            if(!this.m_PreviewActive){return;}
            this.m_PreviewActive=false;
            this.m_Position=this.m_PreviewPosition;
            this.m_Scene=-1;this.m_PoseWritten=false;
            this.Apply();
        }

        /// <summary>開始位置: 場面の ID か番号（1 から）ならその場面の始め、読めなければ <paramref name="fallback"/>。</summary>
        public static double StartOf(string text,double fallback){
            if(string.IsNullOrEmpty(text)){return fallback;}
            for(int i=0;i<CosmicEventsScript.Count;i++){if(string.Equals(CosmicEventsScript.Scenes[i].Id,text,StringComparison.OrdinalIgnoreCase)){return CosmicEventsScript.SceneStart(i);}}
            if(int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int number)){return CosmicEventsScript.SceneStart(Math.Clamp(number-1,0,CosmicEventsScript.Count-1));}
            return fallback;
        }

        private void OnDisable(){
            if(this.m_Scene>=0&&this.m_Scene<this.m_Stages.Length&&this.m_Stages[this.m_Scene]!=null){this.m_Stages[this.m_Scene].Exit(this.m_Context);}
            this.m_Scene=-1;
        }

        /// <summary>Edit Mode の状態を用意します（初回は開始位置）。主カメラが無いなど写せないときは false。</summary>
        private bool EnsureEditMode(){
            if(this.m_CameraPose==null||this.m_Camera==null){return false;}
            if(!this.m_Started){
                this.m_Position=Math.Clamp(this.m_StartPosition,0,CosmicEventsScript.TotalSeconds);
                this.m_Playing=false;
                this.m_Started=true;
                this.Apply();
            }
            return true;
        }

        /// <summary>Edit Mode で Game View の操作が段（位置）を選んだとき（Editor が覚えて、Scene の構成が変わっても写し直すため。CosmicScale の <c>EditModeUChosen</c> と同じ）。</summary>
        public static event Action<CosmicEventsDirector> EditModeUChosen;
        public void ChooseEditModeU(double u){
            if(Application.isPlaying){return;}
            this.SetEditModeU(u);
            EditModeUChosen?.Invoke(this);
        }

        public void SetEditModeU(double u){
            if(Application.isPlaying||!this.EnsureEditMode()){return;}
            u=Math.Clamp(u,0,CosmicEventsScript.TotalSeconds);
            if(u==this.m_Position){return;}
            this.m_Position=u;
            this.Apply();
        }

        public void AdvanceEditModeTime(double seconds){
            if(Application.isPlaying){return;}
            this.m_EditSeconds=(this.m_EditSeconds+Math.Clamp(seconds,0,0.1))%TimeWrapSeconds;
            this.m_Seconds=this.m_EditSeconds;
        }

        public void RestoreSavedPose(){
            if(Application.isPlaying||!this.EnsureEditMode()){return;}
            double start=Math.Clamp(this.m_StartPosition,0,CosmicEventsScript.TotalSeconds);
            if(start==this.m_Position){return;}
            this.m_Position=start;
            this.Apply();
        }

        private void Update(){
            if(!Application.isPlaying){
                // Edit Mode: 姿勢は位置を変えたときだけ書き（Apply の中で変わったときだけ）、場面の動きと global は毎回進めます。
                if(!this.EnsureEditMode()){return;}
                this.Apply();
                return;
            }
            if(!this.m_Started){return;}
            this.EnsureTimeline();
            double dt=FixedFrameSeconds>0?FixedFrameSeconds:Math.Min(Time.unscaledDeltaTime,0.1);
            this.m_Seconds=(this.m_Seconds+dt)%TimeWrapSeconds;
            if(!this.InputSuppressed){this.ReadInput();}
            this.Advance(dt);
            this.Present();
            this.UpdateMusic();
        }

        /// <summary>
        /// 自動再生として時計を進めます。始めと終わりの静止は Timeline のクリップ、最後から最初へ戻るのは時計のループ。
        /// 最初へ戻ったときは、以前の <see cref="Restart"/> と同じく視点のドラッグ(重ねる操作)も戻します。
        /// </summary>
        private void Advance(double dt){
            if(this.m_Clock==null){return;}
            this.m_Clock.Playing=this.m_Playing;
            this.m_Clock.Advance(dt);
            if(this.m_Clock.Loops!=this.m_ClockLoops){this.m_ClockLoops=this.m_Clock.Loops;this.m_DragYaw=0;this.m_DragPitch=0;}
        }

        /// <summary>再生位置を直接設定します（自動化・シークバー）。位置 0 はすぐ進み、最後は終わりの静止の後に最初へ戻ります。</summary>
        public void Seek(double position){
            this.m_Position=Math.Clamp(position,0,CosmicEventsScript.TotalSeconds);
            if(this.m_Clock!=null){this.m_Clock.Seek(CosmicEventsTimeline.SecondsAt(this.m_Position));this.Present();}
            else{this.Apply();}
        }
        /// <summary>場面 <paramref name="index"/> の進み <paramref name="progress"/> へ跳びます。</summary>
        public void SeekScene(int index,double progress=0){
            index=Math.Clamp(index,0,CosmicEventsScript.Count-1);
            this.Seek(CosmicEventsScript.SceneStart(index)+Math.Clamp(progress,0,1)*CosmicEventsScript.Scenes[index].Seconds);
        }
        /// <summary>始めの静止から再生し直し、視点のドラッグを戻します。</summary>
        public void Restart(){this.m_Position=0;this.m_Clock?.Seek(0);this.m_Playing=true;this.m_DragYaw=0;this.m_DragPitch=0;}
        /// <summary>Edit Mode で、Game View の左ドラッグ（Play 中の <see cref="ReadInput"/> と同じ回し方）を足します。Scene には保存しません。</summary>
        public void AddEditModeDrag(double deltaX,double deltaY){
            if(Application.isPlaying||!this.EnsureEditMode()){return;}
            this.m_DragYaw+=deltaX*DragDegreesPerPixel;
            this.m_DragPitch=Math.Clamp(this.m_DragPitch-deltaY*DragDegreesPerPixel,-80,80);
            this.Apply();
        }
        public void SetDrag(double yaw,double pitch){this.m_DragYaw=yaw;this.m_DragPitch=Math.Clamp(pitch,-80,80);this.Apply();}

        private void ReadInput(){
            Keyboard k=Keyboard.current;Mouse m=Mouse.current;
            if(k!=null){
                if(k.spaceKey.wasPressedThisFrame){this.m_Playing=!this.m_Playing;}
                if(k.rightArrowKey.wasPressedThisFrame){this.SeekScene(this.Scene+1);}
                if(k.leftArrowKey.wasPressedThisFrame){
                    // 場面の始めから 2 秒以内なら前の場面へ、それより後なら今の場面の始めへ。
                    double into=this.m_Position-CosmicEventsScript.SceneStart(this.Scene);
                    this.SeekScene(into<2?this.Scene-1:this.Scene);
                }
                if(k.homeKey.wasPressedThisFrame){this.Restart();}
                if(k.hKey.wasPressedThisFrame){this.UiHidden=!this.UiHidden;}
                if(k.f3Key.wasPressedThisFrame){this.TechVisible=!this.TechVisible;}
                if(k.lKey.wasPressedThisFrame){this.LanguageToggleRequested?.Invoke();}
                if(k.oKey.wasPressedThisFrame&&this.m_Observer!=null){this.m_Observer.SetActive(!this.m_Observer.activeSelf);}
                if(k.mKey.wasPressedThisFrame){this.MusicMuted=!this.MusicMuted;}
                if(k.anyKey.wasPressedThisFrame){this.AnyInputSeen=true;}
            }
            if(m==null){return;}
            if(m.leftButton.wasPressedThisFrame||m.rightButton.wasPressedThisFrame){this.AnyInputSeen=true;}
            if(m.leftButton.isPressed&&!this.PointerOnUi){
                // 左ドラッグで主役のまわりに視点を回します（台本の向きに足すずれ。Home で戻ります。シークバーの上では回しません）。
                Vector2 delta=m.delta.ReadValue();
                if(delta.sqrMagnitude>0){
                    this.m_DragYaw+=delta.x*DragDegreesPerPixel;
                    this.m_DragPitch=Math.Clamp(this.m_DragPitch-delta.y*DragDegreesPerPixel,-80,80);
                }
            }
        }

        /// <summary>今の再生位置の場面を有効にし、進め役を呼び、カメラの姿勢と shader の global を書きます。</summary>
        public void Apply(){
            if(this.m_CameraPose==null||this.m_Camera==null||CosmicEventsScript.Count==0){return;}
            int scene=CosmicEventsScript.SceneAt(this.m_Position,out double progress);
            CosmicEventContext c=this.m_Context;
            CosmicEventStage stage=scene<this.m_Stages.Length?this.m_Stages[scene]:null;
            if(scene!=this.m_Scene){
                if(this.m_Scene>=0&&this.m_Scene<this.m_Stages.Length&&this.m_Stages[this.m_Scene]!=null){this.m_Stages[this.m_Scene].Exit(c);}
                for(int i=0;i<this.m_Stages.Length;i++){
                    if(this.m_Stages[i]!=null&&this.m_Stages[i].gameObject.activeSelf!=(i==scene)){this.m_Stages[i].gameObject.SetActive(i==scene);}
                }
                this.m_Scene=scene;
                this.FillContext(scene,progress);
                if(stage!=null){stage.Enter(c);}
            }
            this.FillContext(scene,progress);
            if(stage!=null){stage.ApplyEvent(c);}
            // 境目の暗転（最初の場面の始めと最後の場面の終わりは暗転しない）。
            CosmicEventScene script=CosmicEventsScript.Scenes[scene];
            double into=progress*script.Seconds,remain=(1-progress)*script.Seconds;
            double fadeIn=scene==0?0:1-CosmicMath.SmoothStep(0,FadeSeconds,into);
            double fadeOut=scene==CosmicEventsScript.Count-1?0:1-CosmicMath.SmoothStep(0,FadeSeconds,remain);
            this.m_Fade=Math.Max(fadeIn,fadeOut);
            this.WriteCamera(scene,progress,stage);
            Shader.SetGlobalVectorArray(StateId,c.BodyState);
            double shader=c.ShaderSeconds%TimeWrapSeconds;
            Shader.SetGlobalVector(TimeId,new Vector4((float)shader,(float)(shader/60.0),0,0));
            Shader.SetGlobalVector(SkyId,new Vector4(1f,0.35f,0f,0f));
            CosmicNoiseVolume.EnsureGlobal();
            this.ApplyExposure();
        }

        private void FillContext(int scene,double progress){
            CosmicEventContext c=this.m_Context;
            c.Scene=scene;c.Progress=progress;
            c.EventTime=CosmicEventsScript.EventTime(scene,progress);
            c.Rate=CosmicEventsScript.Rate(scene,progress);
            c.SceneSeconds=progress*CosmicEventsScript.Scenes[scene].Seconds;
            c.EditSeconds=Application.isPlaying?0:this.m_EditSeconds;
            c.Playing=Application.isPlaying&&this.m_Playing;
            c.ShaderSeconds=this.m_Seconds;
            c.ExposureEv=0;
            c.Labels.Clear();
            c.Director=this;
            if(c.BodyState==null||c.BodyState.Length!=this.m_GlobalState.Length){c.BodyState=this.m_GlobalState;}
            for(int i=0;i<c.BodyState.Length;i++){c.BodyState[i]=new Vector4(1,1,0,0);}
            Shader.SetGlobalVector(KeyLightId,new Vector4(0,0.3f,-1,1));
        }

        /// <summary>主役（場面の Focus）のまわりの、台本の距離・方位・仰角（とドラッグのずれ）の位置から主役を見ます。Edit Mode では変わったときだけ書きます。</summary>
        private void WriteCamera(int scene,double progress,CosmicEventStage stage){
            (double distance,double yaw,double pitch)=CosmicEventsScript.CameraAt(scene,progress);
            yaw+=this.m_DragYaw;pitch=Math.Clamp(pitch+this.m_DragPitch,-80,80);
            this.m_Distance=distance;
            double y=yaw*Math.PI/180,p=pitch*Math.PI/180;
            var outward=new CosmicVector(Math.Cos(p)*Math.Sin(y),Math.Sin(p),Math.Cos(p)*Math.Cos(y));
            this.m_Outward=outward;
            L.Vector3 origin=L.Vector3.Zero;
            CosmicVector focus=CosmicVector.Zero;
            if(stage!=null){
                L.Transform root=stage.GetComponent<L.Transform>();
                if(root!=null){origin=root.LocalPosition;}
                focus=stage.Focus;
            }
            CosmicRotation rotation=CosmicHierarchyShot.Look(-outward,new CosmicVector(0,1,0));
            L.Vector3 position=CosmicMath.Offset(origin,focus+outward*distance);
            this.m_Rotation=rotation;this.m_StageOrigin=origin;
            L.Quaternion logical=rotation.ToLogical();
            if(!Application.isPlaying&&this.m_PoseWritten&&position.Equals(this.m_WrittenPosition)&&logical.Equals(this.m_WrittenRotation)){return;}
            // （HUD のラベルの投影のため、書いた位置は Play・Edit Mode とも m_WrittenPosition に残します。）
            this.m_CameraPose.LocalPosition=position;this.m_CameraPose.LocalRotation=logical;this.m_CameraPose.SyncUnityTransform();
            this.m_WrittenPosition=position;this.m_WrittenRotation=logical;this.m_PoseWritten=true;
            if(this.m_Camera!=null&&Math.Abs(this.m_Camera.fieldOfView-VerticalFovDegrees)>1e-3){this.m_Camera.fieldOfView=(float)VerticalFovDegrees;}
        }

        private void ApplyExposure(){
            if(!Application.isPlaying||this.m_PostProcess==null){return;}
            if(this.m_Adjustments==null){
                // profile は実行時の複製を返すので、資産の値を書き換えません。
                if(!this.m_PostProcess.profile.TryGet(out this.m_Adjustments)){return;}
                this.m_Adjustments.postExposure.overrideState=true;
            }
            this.m_Adjustments.postExposure.value=(float)this.ExposureEv;
        }

        /// <summary>効果音を 1 回鳴らします（Play 中だけ、音を切っているときは鳴らしません）。</summary>
        public void PlayCue(AudioClip clip,float volume){
            if(!Application.isPlaying||clip==null||this.m_Effects==null||this.MusicMuted){return;}
            this.m_Effects.PlayOneShot(clip,volume);
        }

        /// <summary>鳴り続ける効果音（ループ）を設定します。<paramref name="clip"/> が null か音量 0 なら止めます。</summary>
        public void SetLoop(AudioClip clip,float volume){
            if(!Application.isPlaying||this.m_Loop==null){return;}
            if(clip==null||volume<=0||this.MusicMuted){if(this.m_Loop.isPlaying){this.m_Loop.Stop();}return;}
            if(this.m_Loop.clip!=clip){this.m_Loop.clip=clip;}
            this.m_Loop.volume=volume*this.m_EffectsVolume;
            if(!this.m_Loop.isPlaying){this.m_Loop.Play();}
        }

        private void UpdateMusic(){
            if(this.m_Music==null||this.m_Music.clip==null||this.m_MusicDisabled){return;}
            this.m_Music.mute=this.MusicMuted;
            bool gestureRequired=Application.platform==RuntimePlatform.WebGLPlayer;
            if(!this.m_Music.isPlaying&&(!gestureRequired||this.AnyInputSeen)){this.m_Music.Play();}
        }
    }
}
