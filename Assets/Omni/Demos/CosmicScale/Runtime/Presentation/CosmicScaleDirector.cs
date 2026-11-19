using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using Omni.Sequencer.Path;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale.unity の進行役（"CosmicScale Director"）。再生位置 u を時間で進め（自動再生）、入力で前後し、
    /// <see cref="CosmicShot.Evaluate"/> の結果を Main Camera の Logical Transform と shader の global（表示の重み・発光・時間・主光源・空）へ書きます。
    /// 天体の Logical 姿勢は Scene に保存した配置のまま変えません（自転・流れはシェーダーが時間で描きます）。
    /// 起動引数・URL クエリ: cosmic-u=&lt;再生位置&gt;、cosmic-autoplay=0（止めた状態で始める）、cosmic-lang=ja|en、cosmic-wipe=0（ワイプを消して始める）。
    /// Edit Mode（Play していないとき）も、HUD と上下 2 分割の俯瞰と一緒に動きます（2026-10-06 のユーザーの指示）: 再生位置は止めたまま、
    /// Inspector のスライダーで選んだ段（<see cref="SetEditModeU"/>。Scene には保存しない）を写し、シェーダーの時間だけを Editor から進めます
    /// （<see cref="AdvanceEditModeTime"/>、CosmicEditModeAnimation）。入力・起動引数・BGM は Play 中だけです。
    /// Edit Mode では主カメラの姿勢・画角は段を変えたときだけ書き（毎フレーム書くと Scene が変更扱いになり続ける）、保存の前に
    /// 開始位置（<see cref="m_StartU"/>）へ戻します（<see cref="RestoreSavedPose"/>）。
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(-100)]
    public sealed class CosmicScaleDirector:MonoBehaviour,ICosmicEditModeAnimated,ILogicalTimelineSink,ILogicalPathGate,ILogicalTimelinePreview{
        public const string StartArgument="cosmic-u=",AutoplayArgument="cosmic-autoplay=",WipeArgument="cosmic-wipe=",DebugArgument="cosmic-debug=",HideArgument="cosmic-hide=",GasMapsArgument="cosmic-gasmaps=";
        /// <summary>自動再生の1段あたりの秒数。ナレーション（Audio/Voice、話す速さ 1.0）の最長の台詞が段の中に収まる長さ（2026-10-21 に 6.0 → 7.0。台詞を速めて収めると画面と合わなかった）。</summary>
        public const double SegmentSeconds=7.0;
        /// <summary>最初（陽子）と最後（観測可能な宇宙）で止まる秒数。最後の後は最初へ戻ります。</summary>
        public const double OpeningHoldSeconds=3.0,EndingHoldSeconds=10.0;
        /// <summary>前後の段への移動の最大速さ（段/秒）。</summary>
        public const double TravelSpeed=1.6;
        /// <summary>シェーダーへ渡す時間を畳む周期（秒）。長時間の再生で float の精度が落ちないようにします。</summary>
        public const double TimeWrapSeconds=3600.0;
        public const int MaxBodies=64;

        private static readonly int StateId=Shader.PropertyToID("_CosmicState");
        private static readonly int TimeId=Shader.PropertyToID("_CosmicTime");
        private static readonly int KeyLightId=Shader.PropertyToID("_CosmicKeyLight");
        private static readonly int SkyId=Shader.PropertyToID("_CosmicSky");
        private static readonly int DebugViewId=Shader.PropertyToID("_CosmicDebugView");
        /// <summary>x = 主カメラの 1 画素の角度（rad）。原子と陽子の印（CosmicMicroMarks）は、俯瞰カメラでも主カメラから見た大きさで表示を決めます。</summary>
        private static readonly int MainViewId=Shader.PropertyToID("_CosmicMainView");
        private static readonly int LensNeighborsId=Shader.PropertyToID("_CosmicLensNeighbors");
        private static readonly int LensFadeId=Shader.PropertyToID("_CosmicLensFade");
        /// <summary>レンズの天体の数の上限（描画の順位の上限。シェーダーの配列と同じ）。</summary>
        public const int MaxLensGuards=8;
        private static Vector4[] s_LensNeighbors;
        private static readonly Vector4[] s_LensFade=new Vector4[MaxLensGuards];
        /// <summary>惑星を照らす演出用の主光源（天体から光源への向き、Logical の世界軸）。カメラ側の左上から。物理的な照明ではありません。</summary>
        /// <summary>いま shader へ書いている主光源（<see cref="CosmicShotState.KeyLight"/>。月へ着地する区間は地平線すれすれ）。月の接触の影が読む。</summary>
        public static Vector3 ActiveKeyLight{get;private set;}=KeyLightDirection;
        public static readonly Vector3 KeyLightDirection=new Vector3(-0.78f,0.42f,-0.46f).normalized;

        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [SerializeField]private L.Transform m_GolfBall,m_SoccerBall,m_MoonTerrain;
        private RadialCamera m_Radial;
        [SerializeField]private double m_StartU;
        [Tooltip("Radial で圧縮した世界を主カメラの上から見下ろす俯瞰（RadialObserverRig、画面の下半分）。O キーで表示を切り替えます。")]
        [SerializeField]private GameObject m_Observer;
        [Tooltip("星雲・銀河の3次元密度を起動時に焼く compute shader（CosmicVolumeBake）。")]
        [SerializeField]private ComputeShader m_VolumeBake;
        [Tooltip("木星・海王星の表面の NASA の画像（Windows のビルドが使う。WebGPU のビルドは参照を外して手続きで描く）。")]
        [SerializeField]private CosmicGasGiantMapSet m_GasGiantMaps;

        private CosmicLayout m_Layout;
        private CosmicShotState m_State;
        private readonly Vector4[] m_GlobalState=new Vector4[MaxBodies];
        private double m_U,m_Time;
        private double? m_Target;
        private bool m_Playing=true,m_Started;
        // Play 中の再生位置の正本(Timeline の時刻)。u はこの時刻から CosmicScaleTimeline で求める。Edit Mode では使わない。
        private LogicalTimelineClock m_Clock;
        private LogicalTimelineDriver m_Timeline;
        [Tooltip("自動再生の Timeline(クリップの並びの正本。始めの静止 → 各段 → 終わりの静止)。クリップを動かす・伸ばすと再生が変わる。無い・不正なら自動再生は進まない。")]
        [SerializeField] private UnityEngine.Timeline.TimelineAsset m_AutoplayTimeline;
        private string m_TimelineError;
        // Edit Mode の Timeline ウィンドウのスクラブ: 始める前の u(プレビューを終えたら戻す)。
        private bool m_PreviewActive;
        private double m_PreviewU;
        public UnityEngine.Timeline.TimelineAsset AutoplayTimeline{get=>this.m_AutoplayTimeline;set=>this.m_AutoplayTimeline=value;}
        private readonly CosmicDragScrub m_Drag=new CosmicDragScrub();
        private bool m_DragByTouch;

        /// <summary>
        /// 画面の位置（Input System の座標、左下が原点）が HUD の操作部品（俯瞰の画角のスライダー）の上なら true を返す関数。
        /// その上で押し始めたマウス・タッチは、段の前後のドラッグにしません（スライダーを動かすと段が動いていた）。
        /// </summary>
        public Func<Vector2,bool> PointerOverControl;
        private double m_LastTouchTime=double.NegativeInfinity;

        public void Configure(L.Transform cameraPose,Camera camera){this.m_CameraPose=cameraPose;this.m_Camera=camera;}
        /// <summary>月の地形とボール 2 つ（CosmicMoonApproach が毎フレーム位置を決める。月が近づいてボールに着地する）。</summary>
        public void ConfigureBalls(L.Transform golf,L.Transform soccer,L.Transform moonTerrain){this.m_GolfBall=golf;this.m_SoccerBall=soccer;this.m_MoonTerrain=moonTerrain;}
        /// <summary>Edit Mode の Update の回数（自動化の editstate の診断）。</summary>
        public int EditModeUpdates{get;private set;}
        /// <summary>Play の開始位置（Scene に保存する値）。Edit Mode の保存の前に、主カメラをこの位置の姿勢へ戻します。</summary>
        public double StartU=>this.m_StartU;
        /// <summary>再生位置の上限（最後の段）。</summary>
        public double MaxU=>CosmicShot.MaxU;
        /// <summary>再生位置 u の主役の名前（Edit Mode の Inspector の表示）。</summary>
        public string EditModeStageName(double u)=>CosmicStrings.Name(CosmicCatalog.All[Math.Clamp((int)Math.Round(u),0,CosmicCatalog.Count-1)]);
        public void ConfigureObserver(GameObject observer){this.m_Observer=observer;}
        public void ConfigureVolumeBake(ComputeShader bake){this.m_VolumeBake=bake;}
        public void ConfigureGasGiantMaps(CosmicGasGiantMapSet maps){this.m_GasGiantMaps=maps;if(this.isActiveAndEnabled){CosmicGasGiantMaps.Use(maps);}}
        public CosmicGasGiantMapSet GasGiantMaps=>this.m_GasGiantMaps;
        /// <summary>ワイプ（RadialObserverRig）。無ければ null。</summary>
        public GameObject Observer=>this.m_Observer;

        public bool Started=>this.m_Started;
        public bool Playing{get=>this.m_Playing;set=>this.m_Playing=value;}
        public double U=>this.m_U;
        /// <summary>Play 中の Timeline の時刻(秒、1周の中)。Timeline が無い(Edit Mode)ときは NaN。</summary>
        public double TimelineSeconds=>this.m_Clock!=null?this.m_Clock.Seconds:double.NaN;
        public CosmicLayout Layout=>this.m_Layout;
        public CosmicShotState State=>this.m_State;
        public Camera RenderCamera=>this.m_Camera;
        public bool UiHidden{get;set;}
        public bool TechVisible{get;set;}
        /// <summary>BGM のミュート（M キー）。</summary>
        public bool MusicMuted{get;set;}
        /// <summary>キーかマウスの入力が一度でもあったか（Web の自動再生制限のため、BGM はこれを待って鳴らす）。</summary>
        public bool AnyInputSeen{get;private set;}
        /// <summary>自動化・受入が入力を止めるとき true（キーとホイールを読まない）。</summary>
        public bool InputSuppressed{get;set;}
        /// <summary>最後の操作がタッチだったか（HUD の操作の説明を切り替える）。モバイルのブラウザでは最初から true。</summary>
        public bool TouchInput{get;private set;}
        /// <summary>ドラッグ・フリックの状態（受入・テスト用）。</summary>
        public CosmicDragScrub Drag=>this.m_Drag;
        /// <summary>言語の切り替えが要求されたとき HUD が受け取ります。</summary>
        public event Action LanguageToggleRequested;
        /// <summary>言語の切り替えを HUD に頼みます（L キー、Edit Mode は Inspector のボタン）。</summary>
        public void RequestLanguageToggle()=>this.LanguageToggleRequested?.Invoke();

        /// <summary>
        /// 起動引数・URL の開始位置 u（cosmic-u）を読みます。数として読めない値と有限でない値（NaN・無限大）は <paramref name="fallback"/>。
        /// 有限でない u は時刻への変換が例外になり、Start が途中で止まって毎フレーム例外が出るため。範囲の丸めは呼び出し側が行います。
        /// </summary>
        public static double ParseStartU(string text,double fallback){
            return text!=null&&double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double u)&&double.IsFinite(u)?u:fallback;
        }

        private void Start(){
            if(!Application.isPlaying){this.EnsureEditMode();return;}
            this.m_Layout=CosmicLayout.Default;
            this.m_State=new CosmicShotState(CosmicCatalog.Count);
            string[] arguments=Environment.GetCommandLineArgs();
            string start=FindArgument(StartArgument,arguments,Application.absoluteURL);
            this.m_U=ParseStartU(start,this.m_StartU);
            // Edit Mode（EnsureEditMode）は m_Playing = false にする。その状態を Play に持ち越さず、Play は既定で自動再生にする（cosmic-autoplay=0 のときだけ止める）。
            this.m_Playing=FindArgument(AutoplayArgument,arguments,Application.absoluteURL)!="0";
            // 診断の表示（cosmic-debug=<番号>。CosmicCommon.hlsl の _CosmicDebugView）。
            string debugView=FindArgument(DebugArgument,arguments,Application.absoluteURL);
            Shader.SetGlobalFloat(DebugViewId,debugView!=null&&int.TryParse(debugView,NumberStyles.Integer,CultureInfo.InvariantCulture,out int mode)?mode:0);
            // 診断: cosmic-gasmaps=0 で、画像があってもガス惑星を手続きだけで描きます（Windows の Player で手続きの見た目と見比べる）。
            if(FindArgument(GasMapsArgument,arguments,Application.absoluteURL)=="0"){CosmicGasGiantMaps.Enabled=false;}
            if(FindArgument(WipeArgument,arguments,Application.absoluteURL)=="0"&&this.m_Observer!=null){this.m_Observer.SetActive(false);}
            // 診断: cosmic-hide=<役割 ID の前方一致>[,<…>] で、生成物を最初から隠します（Player で、どの物が描画に効いているかの切り分け）。
            HideRoles(FindArgument(HideArgument,arguments,Application.absoluteURL));
            this.TouchInput=Application.isMobilePlatform;
            this.m_Started=true;
            // 最初(u = 0)から始めるときは始めの静止から、途中から始めるときはその位置からすぐ進む(以前の m_Hold と同じ)。
            this.EnsureTimeline();
            this.m_Clock?.Seek(this.m_U<=0?0:CosmicScaleTimeline.SecondsAt(this.m_U));
            this.Present();
        }

        /// <summary>
        /// Play 中の Timeline を用意する。クリップの並びの正本は保存した Timeline のアセット(<see cref="m_AutoplayTimeline"/>)で、
        /// 時刻 ↔ u の対応(<see cref="CosmicScaleTimeline"/>)もその並びから求める。時刻は <see cref="LogicalTimelineClock"/> が持ち、
        /// Scene の PlayableDirector(手動更新)がその時刻の有効なクリップを <see cref="Present(in LogicalTimelineSample)"/> へ渡す。
        /// アセットが無い・不正なら自動再生は進まない(エラーを 1 回出す)。
        /// </summary>
        private void EnsureTimeline(){
            if(this.m_Clock!=null&&this.m_Timeline!=null&&this.m_Timeline.Director!=null)return;
            var driver=CosmicTimelineAsset.Use(this,this.m_AutoplayTimeline,CosmicScaleTimeline.TryUse,"CosmicScale",ref this.m_TimelineError);
            if(driver==null){this.m_Timeline=null;this.m_Clock=null;return;}
            double seconds=this.m_Clock!=null?this.m_Clock.Seconds:CosmicScaleTimeline.SecondsAt(this.m_U);
            this.m_Clock=new LogicalTimelineClock(CosmicScaleTimeline.Duration,LogicalTimelineWrap.Loop){Playing=this.m_Playing};
            this.m_Clock.Seek(seconds);
            this.m_Timeline=driver;
        }

        /// <summary>時計の今の時刻を Timeline で評価し、受け取った u で書く。</summary>
        private void Present(){
            if(this.m_Timeline==null||this.m_Clock==null){this.Apply();return;}
            this.m_Timeline.Evaluate(this.m_Clock);
        }

        /// <summary>Timeline の有効なクリップの時刻から u を求めて書く(書き手は今までどおり <see cref="Apply"/>)。</summary>
        void ILogicalTimelineSink.Present(in LogicalTimelineSample sample){
            if(!CosmicScaleTimeline.TryU(in sample,out double u)){Debug.LogError("[CosmicScale] unknown timeline clip: "+sample.ClipId);return;}
            if(!Application.isPlaying){
                // Edit Mode(Timeline ウィンドウのスクラブ): 始める前の u を覚え、プレビューを終えたら戻す(EndPreview)。
                if(!this.EnsureEditMode()){return;}
                if(!this.m_PreviewActive){this.m_PreviewActive=true;this.m_PreviewU=this.m_U;}
            }
            this.m_U=u;
            this.Apply();
        }
        void ILogicalTimelineSink.PresentNone(double sequenceSeconds){}

        /// <summary>スクラブで書き換える部品(主カメラの姿勢・画角・Radial の near と far、月と 2 つのボール)を登録する。プレビューを終えると Timeline が元へ戻す。</summary>
        void ILogicalTimelinePreview.GatherPreviewProperties(PlayableDirector director,UnityEngine.Timeline.IPropertyCollector driver){
            LogicalTimelinePreview.AddLogicalTransform(driver,this.m_CameraPose);
            if(this.m_Camera!=null){
                driver.AddFromComponent(this.m_Camera.gameObject,this.m_Camera);
                if(this.m_Camera.TryGetComponent(out RadialCamera radial)){driver.AddFromComponent(radial.gameObject,radial);}
            }
            CosmicTimelineAsset.AddAll(driver,new[]{this.m_GolfBall,this.m_SoccerBall,this.m_MoonTerrain});
        }
        /// <summary>プレビューを終えたとき: u(Scene に無い値)を始める前へ戻して書き直す(shader の global も前の段へ戻る)。</summary>
        void ILogicalTimelinePreview.EndPreview(){
            if(!this.m_PreviewActive){return;}
            this.m_PreviewActive=false;
            this.m_U=this.m_PreviewU;
            this.Apply();
        }

        /// <summary>再生位置 u を時刻の操作(ドラッグ・勢い・目標の段・ホイール・Seek)で動かし、時計をその時刻へ移す。</summary>
        private void SetU(double u){
            this.m_U=Math.Clamp(u,0,CosmicShot.MaxU);
            this.m_Clock?.Seek(CosmicScaleTimeline.SecondsAt(this.m_U));
        }

        private void Update(){
            if(!Application.isPlaying){
                // Edit Mode: 姿勢は段を変えたときだけ書き、毎回は shader の global（時間など。Scene に保存されない値）だけを書きます。
                if(!this.EnsureEditMode()){return;}
                this.EditModeUpdates++;
                this.WriteMainView();
                WriteGlobals(this.m_State,this.m_Time,this.m_GlobalState,this.m_Time);
                return;
            }
            if(!this.m_Started){return;}
            // 再生中のドメインの再読み込み（スクリプトの再コンパイル）では、シリアライズできない状態だけが失われるので作り直します。
            if(this.m_State==null){this.m_Layout=CosmicLayout.Default;this.m_State=new CosmicShotState(CosmicCatalog.Count);}
            this.EnsureTimeline();
            // 録画中（Recorder が固定の時間刻みを設定している間）はその刻みで進めます。実時間で進めると、録画の負荷で
            // Editor が遅くなった分だけ動画が早送りになりました（実時間 217 秒の通し再生が 120 秒の動画になった）。
            double dt=Math.Min(Time.captureDeltaTime>0?Time.captureDeltaTime:Time.unscaledDeltaTime,0.1);
            this.m_Time=(this.m_Time+dt)%TimeWrapSeconds;
            this.AdvanceBallSpin(dt);
            if(!this.InputSuppressed){this.ReadInput();}
            else if(this.m_Drag.Pressed||this.m_Drag.Active){this.m_Drag.Cancel();}
            this.Advance(dt);
            this.Present();
        }

        /// <summary>
        /// Edit Mode の状態を用意します（初回は開始位置 <see cref="m_StartU"/> を写す）。主カメラが無いなど写せないときは false。
        /// ドメインの再読み込みでは状態が失われるので、そのたびに作り直します。
        /// </summary>
        private bool EnsureEditMode(){
            if(this.m_CameraPose==null||this.m_Camera==null){return false;}
            if(this.m_State==null||!this.m_Started){
                this.m_Layout=CosmicLayout.Default;
                this.m_State=new CosmicShotState(CosmicCatalog.Count);
                this.m_U=Math.Clamp(this.m_StartU,0,CosmicShot.MaxU);
                this.m_Playing=false;
                this.m_Started=true;
                this.Apply();
            }
            return true;
        }

        /// <summary>
        /// Edit Mode で写す段（再生位置 u）を変えます（Inspector のスライダー）。主カメラの姿勢・画角を書くので Scene は変更扱いになりますが、
        /// 保存の前に開始位置へ戻します（<see cref="RestoreSavedPose"/>）。Play 中は何もしません。
        /// </summary>
        public void SetEditModeU(double u){
            if(Application.isPlaying||!this.EnsureEditMode()){return;}
            u=Math.Clamp(u,0,CosmicShot.MaxU);
            if(u==this.m_U){return;}
            this.m_U=u;
            this.Apply();
        }

        /// <summary>
        /// Edit Mode で画面の操作（シークバー・矢印キーなど、CosmicScaleHud の OnGUI）が段を選んだとき。Editor（CosmicEditModeAnimation）が受け、
        /// 選んだ段を覚えて描き直しを頼みます（ランタイムの assembly から Editor の API を呼ばないため）。
        /// </summary>
        public static event Action<CosmicScaleDirector> EditModeUChosen;

        /// <summary>Edit Mode で画面の操作が段を選びます（<see cref="SetEditModeU"/> の後に <see cref="EditModeUChosen"/>）。Play 中は何もしません。</summary>
        public void ChooseEditModeU(double u){
            if(Application.isPlaying){return;}
            this.SetEditModeU(u);
            EditModeUChosen?.Invoke(this);
        }

        /// <summary>Edit Mode のシェーダーの時間を進めます（Editor が前面にある間、CosmicEditModeAnimation が呼ぶ）。Play 中は何もしません。</summary>
        public void AdvanceEditModeTime(double seconds){
            if(Application.isPlaying){return;}
            this.m_Time=(this.m_Time+Math.Clamp(seconds,0,0.1))%TimeWrapSeconds;
        }

        /// <summary>主カメラの姿勢・画角を開始位置の値へ戻します（Edit Mode の Scene の保存の前。Scene に保存する値を Play の開始と同じにする）。</summary>
        public void RestoreSavedPose(){
            if(Application.isPlaying||!this.EnsureEditMode()){return;}
            double start=Math.Clamp(this.m_StartU,0,CosmicShot.MaxU);
            if(start==this.m_U){return;}
            this.m_U=start;
            this.Apply();
        }

        /// <summary>再生位置を直接設定します（自動化・受入・スクラブ）。</summary>
        public void Seek(double u){this.m_Drag.Cancel();this.SetU(u);this.m_Target=null;this.Present();}
        /// <summary>前後の段へ滑らかに移動します。</summary>
        public void TravelTo(double u){this.m_Drag.Cancel();this.m_Target=Math.Clamp(u,0,CosmicShot.MaxU);}
        /// <summary>最初の静止から再生し直します。</summary>
        public void Restart(){this.m_Drag.Cancel();this.m_U=0;this.m_Clock?.Seek(0);this.m_Target=null;this.m_Playing=true;}

        /// <summary>
        /// 再生位置を進めます。ドラッグ・勢い・目標の段への移動(時刻の操作)は u を動かして時計をその時刻へ移し、
        /// それ以外は自動再生として時計を進めます(始めと終わりの静止・最後から最初へ戻るは Timeline のクリップと時計のループ)。
        /// </summary>
        private void Advance(double dt){
            // ドラッグ中は指に合わせた位置のまま、離した後は勢いの先の段へ寄せます（その間は自動再生を止める）。
            if(this.m_Drag.Dragging){return;}
            if(this.m_Drag.Coasting){
                // 勢いが最後の段で止まったときは、u = MaxU の時刻(終わりの静止の始まり)へ移るので、静止の後に最初へ戻る。
                this.SetU(this.m_Drag.Step(this.m_U,dt));
                return;
            }
            if(this.m_Target.HasValue){
                double delta=this.m_Target.Value-this.m_U;
                double step=TravelSpeed*dt*Math.Max(0.25,Math.Min(1,Math.Abs(delta)));
                if(Math.Abs(delta)<=step){this.SetU(this.m_Target.Value);this.m_Target=null;}
                else{this.SetU(this.m_U+Math.Sign(delta)*step);}
                return;
            }
            if(this.m_Clock==null){return;}
            this.m_Clock.Playing=this.m_Playing;
            this.m_Clock.Advance(dt,this);
        }

        /// <summary>自動再生のゲート: 月の接地の Cell を待つ間は進めない(上限 <see cref="TerrainWaitSeconds"/> 秒)。</summary>
        LogicalPathPermit ILogicalPathGate.Request(ILogicalPath path,double pathSeconds,double requestedSeconds){
            this.m_U=CosmicScaleTimeline.UAtSeconds(pathSeconds);
            return LogicalPathPermit.Allow(this.HoldForMoonTerrain(requestedSeconds)?0:requestedSeconds);
        }

        /// <summary>月の接地の Cell が生成済みになるのを、自動再生が待つ秒数の上限。超えたら警告を 1 回出して進む（待ちを無期限にしない）。</summary>
        public const double TerrainWaitSeconds=10.0;
        private double m_TerrainWaited;
        private bool m_TerrainTimedOut;
        private CosmicMoonTerrain m_MoonTerrainSource;

        /// <summary>
        /// ボールが着地して（近づく動きが終わる <see cref="CosmicMoonApproach.EndB"/>）から、回転が摩擦で止まるまでの時定数（秒）。2026-10-21 のユーザーの指示
        /// 「ボールが月に着陸したときは回転せずに摩擦で止めるべき」。着地前は一定の速さで回り（時間そのまま）、着地後は速さが指数で減って止まる。
        /// </summary>
        public const double BallFrictionSeconds=0.4;
        private double m_BallSpin,m_BallSpinSpeed=1;

        /// <summary>ボールの回転の速さ（着地前の 1 に対する比）の次の値。着地するまでは 1、着地したあとは摩擦で指数的に 0 へ。</summary>
        public static double NextBallSpinSpeed(double speed,bool landed,double dt)=>landed?speed*Math.Exp(-Math.Max(dt,0)/BallFrictionSeconds):1.0;

        private void AdvanceBallSpin(double dt){
            int soccer=CosmicMoonApproach.SoccerIndex;
            bool landed=soccer>=0&&this.m_U-soccer>=CosmicMoonApproach.EndB;
            this.m_BallSpinSpeed=NextBallSpinSpeed(this.m_BallSpinSpeed,landed,dt);
            this.m_BallSpin=(this.m_BallSpin+dt*this.m_BallSpinSpeed)%TimeWrapSeconds;
        }

        /// <summary>自動再生が、月の地形の生成を待って止まっているか（ナレーションも止める）。</summary>
        public bool WaitingForTerrain{get;private set;}
        /// <summary>地形の生成を待って止まった時間の合計（秒。受入が書き出す）。</summary>
        public double TerrainWaitedTotal{get;private set;}

        /// <summary>
        /// 月が近づき始めてから月の段の手前までは、接地を解き（接地点の高さは pack から届く）、接地の Cell（と降りる道）が生成済みになってから進める。先読みで普通は待たない。
        /// 間に合わないまま進むと、粗い Cell にボールが埋まり、Cell の切れ目が見える。
        /// </summary>
        private bool HoldForMoonTerrain(double dt){
            this.WaitingForTerrain=false;
            if(!CosmicMoonApproach.NeedsTerrain(this.m_U)){this.m_TerrainWaited=0;this.m_TerrainTimedOut=false;return false;}
            if(this.m_MoonTerrainSource==null&&this.m_MoonTerrain!=null){this.m_MoonTerrainSource=this.m_MoonTerrain.GetComponent<CosmicMoonTerrain>();}
            CosmicMoonTerrain terrain=this.m_MoonTerrainSource;
            if(terrain==null||terrain.ContactReady||this.m_TerrainTimedOut){return false;}
            this.m_TerrainWaited+=dt;this.TerrainWaitedTotal+=dt;
            if(this.m_TerrainWaited>=TerrainWaitSeconds){
                this.m_TerrainTimedOut=true;
                Debug.LogWarning("[CosmicScale] 月の接地の Cell の生成が "+TerrainWaitSeconds.ToString("0")+" 秒以内に終わりません。そのまま進めます（u="+this.m_U.ToString("0.000")+"）。");
                return false;
            }
            this.WaitingForTerrain=true;
            return true;
        }

        private void ReadInput(){
            Keyboard k=Keyboard.current;Mouse m=Mouse.current;
            if(k!=null){
                if(k.spaceKey.wasPressedThisFrame){this.m_Playing=!this.m_Playing;}
                if(k.rightArrowKey.wasPressedThisFrame){this.TravelTo(Math.Floor(this.m_U+0.5)+1);}
                if(k.leftArrowKey.wasPressedThisFrame){this.TravelTo(Math.Ceiling(this.m_U-0.5)-1);}
                if(k.homeKey.wasPressedThisFrame){this.Restart();}
                // End は最後の段へ（シークバーの右端の「End」。2026-10-06 のユーザーの指示）。
                if(k.endKey.wasPressedThisFrame){this.Seek(CosmicShot.MaxU);}
                if(k.hKey.wasPressedThisFrame){this.UiHidden=!this.UiHidden;}
                if(k.f3Key.wasPressedThisFrame){this.TechVisible=!this.TechVisible;}
                if(k.lKey.wasPressedThisFrame){this.RequestLanguageToggle();}
                if(k.oKey.wasPressedThisFrame&&this.m_Observer!=null){this.m_Observer.SetActive(!this.m_Observer.activeSelf);}
                if(k.mKey.wasPressedThisFrame){this.MusicMuted=!this.MusicMuted;}
                if(k.anyKey.wasPressedThisFrame){this.AnyInputSeen=true;}
            }
            if(m!=null&&(m.leftButton.wasPressedThisFrame||m.rightButton.wasPressedThisFrame||Math.Abs(m.scroll.ReadValue().y)>0.01f)){this.AnyInputSeen=true;}
            if(m!=null){
                float wheel=m.scroll.ReadValue().y;
                if(Math.Abs(wheel)>0.01f){
                    // ホイール 1 段（120）で 0.1 段。前（上）へ回すと近づく。
                    this.m_Drag.Cancel();
                    this.m_Playing=false;this.m_Target=null;
                    this.SetU(this.m_U-wheel/120.0*0.1);
                }
            }
            this.ReadDrag(m);
        }

        /// <summary>
        /// マウスの左ドラッグとタッチ（最初の指）のスワイプで前後します（<see cref="CosmicDragScrub"/>）。タッチのタップは一時停止と再開です。
        /// モバイルのブラウザはタッチと一緒に互換のマウスの事象も出すので、タッチの後しばらくはマウスを読みません（二重に動かさない）。
        /// </summary>
        private void ReadDrag(Mouse m){
            double now=Time.realtimeSinceStartupAsDouble;
            Touchscreen touch=Touchscreen.current;
            bool touchPressed=false,touchReleased=false;Vector2 touchPosition=default;
            if(touch!=null){
                var primary=touch.primaryTouch;
                touchPressed=primary.press.isPressed;
                touchReleased=primary.press.wasReleasedThisFrame;
                touchPosition=primary.position.ReadValue();
                if(touchPressed||touchReleased){this.m_LastTouchTime=now;this.TouchInput=true;this.AnyInputSeen=true;}
            }
            bool useTouch=touchPressed||touchReleased||(this.m_Drag.Pressed&&this.m_DragByTouch);
            bool pressed,released;Vector2 position;
            if(useTouch){
                pressed=touchPressed;released=touchReleased||!touchPressed;position=touchPosition;
            }else if(m!=null&&now-this.m_LastTouchTime>0.5){
                pressed=m.leftButton.isPressed;released=m.leftButton.wasReleasedThisFrame||!pressed;position=m.position.ReadValue();
                if(m.leftButton.wasPressedThisFrame){this.TouchInput=false;}
            }else{
                pressed=false;released=this.m_Drag.Pressed;position=default;
            }
            if(pressed&&!this.m_Drag.Pressed){
                if(this.PointerOverControl!=null&&this.PointerOverControl(position)){return;}
                this.m_DragByTouch=useTouch;
                this.m_Drag.Press(position.x,position.y,this.m_U,now);
                return;
            }
            if(!this.m_Drag.Pressed){return;}
            if(pressed){
                double? u=this.m_Drag.Move(position.x,position.y,Screen.width,Screen.height,CosmicShot.MaxU,now);
                if(u.HasValue){this.m_Target=null;this.SetU(u.Value);}
                return;
            }
            if(released){
                bool tap=this.m_Drag.Release(this.m_U,CosmicShot.MaxU,now);
                // タッチのタップは一時停止と再開（スマホには Space キーが無いため）。マウスのクリックでは何もしません。
                if(tap&&this.m_DragByTouch){this.m_Playing=!this.m_Playing;}
            }
        }

        /// <summary>カメラの Logical 姿勢と shader の global を現在の u で書きます。</summary>
        public void Apply(){
            if(this.m_State==null){return;}
            CosmicShot.Evaluate(this.m_Layout,this.m_U,this.m_State);
            if(this.m_CameraPose!=null){
                this.m_CameraPose.LocalPosition=this.m_State.CameraPosition;
                this.m_CameraPose.LocalRotation=CosmicMath.Rotation(this.m_State.CameraRotation);
                this.m_CameraPose.SyncUnityTransform();
            }
            if(this.m_State.HasBalls){
                // 月（VG の地形）・ゴルフボール・サッカーボール: 月が近づいて着地する（CosmicMoonApproach）。
                if(this.m_GolfBall!=null){this.m_GolfBall.LocalPosition=this.m_State.GolfPosition;this.m_GolfBall.SyncUnityTransform();}
                if(this.m_SoccerBall!=null){this.m_SoccerBall.LocalPosition=this.m_State.SoccerPosition;this.m_SoccerBall.SyncUnityTransform();}
                if(this.m_MoonTerrain!=null){this.m_MoonTerrain.LocalPosition=this.m_State.MoonPosition;this.m_MoonTerrain.SyncUnityTransform();}
            }
            if(this.m_Camera!=null){
                this.m_Camera.fieldOfView=(float)this.m_State.VerticalFovDegrees;
                // 論理 near は、カメラから最も近い物の面の手前に収まるよう、小さい物の段で小さくします（View Scale M = Camera の Near ÷ 論理 near）。
                if(this.m_Radial==null){this.m_Radial=this.m_Camera.GetComponent<RadialCamera>();}
                // 論理 far は観測可能な宇宙の奥側の縁まで（CosmicShot.LogicalFarAt。俯瞰の視錐台の far の面が見える距離になる）。
                if(this.m_Radial!=null){this.m_Radial.nearClip=CosmicMath.Number(this.m_State.LogicalNear);this.m_Radial.farClip=CosmicMath.Number(this.m_State.LogicalFar);}
                this.WriteMainView();
            }
            CosmicVolumeAtlas.EnsureBaked(this.m_VolumeBake);
            WriteGlobals(this.m_State,this.m_Time,this.m_GlobalState,Application.isPlaying?this.m_BallSpin:this.m_Time);
        }

        /// <summary>主カメラの 1 画素の角度（_CosmicMainView.x）。画面の大きさ（Game View の分割）で変わるので、Edit Mode では毎回書きます。</summary>
        private void WriteMainView(){
            if(this.m_Camera==null){return;}
            float pixelAngle=2f*Mathf.Tan(this.m_Camera.fieldOfView*0.5f*Mathf.Deg2Rad)/Mathf.Max(1,this.m_Camera.pixelHeight);
            Shader.SetGlobalVector(MainViewId,new Vector4(pixelAngle,0,0,0));
        }

        private void OnEnable(){CosmicGasGiantMaps.Use(this.m_GasGiantMaps);}
        private void OnDisable(){Shader.SetGlobalVector(MainViewId,Vector4.zero);CosmicGasGiantMaps.Clear();}

        private static readonly int RingEyeId=Shader.PropertyToID("_CosmicRingEye"),RingAnchorId=Shader.PropertyToID("_CosmicRingAnchor");
        /// <summary>土星の環の近景（氷の粒）を描く高さの上限（m）と、粒の座標の基準点の格子（m、環の粒の格子 2 m の倍数）。</summary>
        public const double RingNearHeight=3000,RingAnchorSize=1024;

        /// <summary>
        /// 土星の環の近景のための、カメラの環の面の座標（CosmicSaturnRingShading.hlsl の _CosmicRingEye・_CosmicRingAnchor）。
        /// 土星の中心からの差を Logical のまま求めてから倍精度で環の面の座標へ回し、基準点（<see cref="RingAnchorSize"/> m の格子）からの差（m）と
        /// 基準点の格子の通し番号に分けます（物体空間の float では、中心から 1.3 億 m の所の数 m の粒を表せない）。
        /// 環の面のすぐ上（高さ <see cref="RingNearHeight"/> m 未満）のときだけ w = 1。
        /// </summary>
        public static void WriteRingEye(CosmicShotState state){
            int k=CosmicShot.RingIndex;
            var eye=Vector4.zero;var anchor=Vector4.zero;
            if(k>=0&&state!=null){
                CosmicVector offset=CosmicMath.Difference(state.CameraPosition,CosmicLayout.Default[k].Center);
                CosmicVector local=CosmicVector.Rotate(Quaternion.Inverse(CosmicLayout.OrientationOf(CosmicCatalog.All[k])),offset);
                if(Math.Abs(local.Y)<RingNearHeight){
                    double ax=Math.Floor(local.X/RingAnchorSize),az=Math.Floor(local.Z/RingAnchorSize);
                    eye=new Vector4((float)(local.X-ax*RingAnchorSize),(float)local.Y,(float)(local.Z-az*RingAnchorSize),1);
                    // 格子の通し番号（2 m の格子で、基準点 1 つあたり 512 個）。int に収まるよう 65536 の剰余を取ります。
                    int cells=(int)(RingAnchorSize/2.0);
                    anchor=new Vector4((float)(Mod(ax,65536)*cells),0,(float)(Mod(az,65536)*cells),0);
                }
            }
            Shader.SetGlobalVector(RingEyeId,eye);
            Shader.SetGlobalVector(RingAnchorId,anchor);
        }
        private static double Mod(double a,double m)=>a-Math.Floor(a/m)*m;

        /// <summary>shader の global を書きます（Edit モードの見た目を整えるため Scene Builder からも呼びます）。</summary>
        public static void WriteGlobals(CosmicShotState state,double time,Vector4[] buffer,double? ballSpin=null){
            CosmicNoiseVolume.EnsureGlobal();
            for(int i=0;i<buffer.Length;i++){
                buffer[i]=i<state.Fade.Length?new Vector4(state.Fade[i],state.Emission[i],0,0):Vector4.zero;
            }
            Shader.SetGlobalVectorArray(StateId,buffer);
            Shader.SetGlobalVector(TimeId,new Vector4((float)time,(float)(time/60.0),(float)(ballSpin??time),0));
            ActiveKeyLight=state.KeyLight;
            Shader.SetGlobalVector(KeyLightId,new Vector4(state.KeyLight.x,state.KeyLight.y,state.KeyLight.z,1.05f));
            WriteRingEye(state);
            CosmicGasGiantMaps.Write();
            // 空: x = 星の明るさ（銀河の外へ出たら減らす）、y = 遠方の銀河の場、z = 入れ子の重み。
            double galaxy=CosmicMath.SmoothStep(CosmicCatalog.AnchorIndex-0.5,CosmicCatalog.AnchorIndex+0.6,state.U);
            float stars=(float)(1-galaxy);
            float field=(float)(galaxy*(1-state.MapWeight));
            Shader.SetGlobalVector(SkyId,new Vector4(stars,field,state.MapWeight,0));
            s_LensNeighbors??=LensNeighbors(CosmicLayout.Default);
            WriteLensFades(state,s_LensFade);
            Shader.SetGlobalVectorArray(LensNeighborsId,s_LensNeighbors);
            Shader.SetGlobalVectorArray(LensFadeId,s_LensFade);
        }

        /// <summary>
        /// 広げたレンズ（並びのクエーサー型）が、先に描いた（描画の順位が小さい）レンズの天体の像とレンズを消さないための値。
        /// 置き換えはそれまでの色を上書きするので、無いと隣の M87 などの像を曲げた星空で塗っていた。
        /// [自分の順位 × 8 + 相手の順位] = (相手の中心, 相手の境界の球の半径)。自分の中心からの差を Logical の世界の軸のまま、自分の物体
        /// （殻の単位直径の球。半径 0.5 が自分の境界の球）の大きさで割った値です。シェーダーは光線（目と向き）を星空を引くのと同じ変換で
        /// 世界の軸へ戻して比べます（物体空間の回転の約束に依らない。C# で物体空間へ回すと、シェーダーと約束が食い違って守る範囲がずれた）。
        /// 天体の位置・大きさは変わらないので一度だけ求めます。目の位置に依らないので、主カメラでも Scene View でも同じ規約です。
        /// シェーダーは光線（目から画素の向き）が相手の中心に最も近づく距離 ÷ 相手の半径で、0.85 未満は置き換えず、1 まででそのまま戻します
        /// （相手のレンズが曲げる光線だけを守る。境目で曲がりを連続に戻すので星が跳ばない）。
        /// </summary>
        public static Vector4[] LensNeighbors(CosmicLayout layout){
            var neighbors=new Vector4[MaxLensGuards*MaxLensGuards];
            for(int own=0;own<CosmicCatalog.Count;own++){
                CosmicEntry ownEntry=CosmicCatalog.All[own];
                int ownRank=CosmicLayout.LensDrawRank(ownEntry);
                if(ownRank<0||ownRank>=MaxLensGuards){continue;}
                for(int other=0;other<CosmicCatalog.Count;other++){
                    CosmicEntry otherEntry=CosmicCatalog.All[other];
                    int otherRank=CosmicLayout.LensDrawRank(otherEntry);
                    if(other==own||otherRank<0||otherRank>=MaxLensGuards){continue;}
                    Vector3 center=ToLensUnits(ownEntry,CosmicMath.Difference(layout[other].Center,layout[own].Center));
                    float radius=(float)(otherEntry.VisualRadiusMeters*CosmicLayout.LensScale(otherEntry)/LensObjectScaleMeters(ownEntry));
                    neighbors[ownRank*MaxLensGuards+otherRank]=new Vector4(center.x,center.y,center.z,radius);
                }
            }
            return neighbors;
        }

        /// <summary>レンズの天体の物体（単位直径の球）の大きさ（m）。Scene の物体の Scale と材質の _CosmicP0.x（× 2 Rs）と同じ。</summary>
        public static double LensObjectScaleMeters(CosmicEntry entry)=>entry.DiameterMeters*entry.Extent*CosmicLayout.LensScale(entry);

        /// <summary>レンズの天体の中心からの差（m、Logical の世界の軸）を、世界の軸のまま、その物体（単位直径の球）の大きさを単位にした値へ。</summary>
        public static Vector3 ToLensUnits(CosmicEntry entry,CosmicVector offset)=>(offset/LensObjectScaleMeters(entry)).ToVector3();

        /// <summary>描画の順位ごとの効き方（x = その天体の表示の重み。次の天体として現れる途中に、後のレンズの置き換えが急に切り替わらないように）。</summary>
        public static void WriteLensFades(CosmicShotState state,Vector4[] fades){
            for(int i=0;i<fades.Length;i++){fades[i]=Vector4.zero;}
            for(int k=0;k<CosmicCatalog.Count&&k<state.Fade.Length;k++){
                int rank=CosmicLayout.LensDrawRank(CosmicCatalog.All[k]);
                if(rank>=0&&rank<fades.Length){fades[rank]=new Vector4(Mathf.Clamp01(state.Fade[k]),0,0,0);}
            }
        }

        /// <summary>
        /// シェーダーの CosmicLensGuardScale と同じ式（テスト用）。順位 <paramref name="rank"/> の広げたレンズの、目 <paramref name="originOS"/> から
        /// 向き <paramref name="directionOS"/>（単位）の光線の曲がりの倍率（1 = そのまま、0 = 置き換えない）。目と向きは <see cref="ToLensUnits"/> と同じ
        /// 世界の軸・自分の物体の大きさの単位です。
        /// </summary>
        public static float LensGuardScale(Vector4[] neighbors,Vector4[] fades,int rank,Vector3 originOS,Vector3 directionOS){
            float scale=1f;
            for(int g=0;g<Math.Min(rank,MaxLensGuards);g++){
                float weight=fades[g].x;
                if(!(weight>0f)){continue;}
                Vector4 n=neighbors[rank*MaxLensGuards+g];
                if(!(n.w>0f)){continue;}
                Vector3 toCenter=new Vector3(n.x,n.y,n.z)-originOS;
                float along=Mathf.Max(Vector3.Dot(toCenter,directionOS),0f);
                float closest=(toCenter-directionOS*along).magnitude;
                scale*=Mathf.Lerp(1f,SmoothStep(0.85f,1f,closest/n.w),weight);
            }
            return scale;
        }

        private static float SmoothStep(float a,float b,float x){float t=Mathf.Clamp01((x-a)/(b-a));return t*t*(3f-2f*t);}

        /// <summary>起動引数・URL クエリの <paramref name="prefix"/>（例 "cosmic-u="）の値。無ければ null。</summary>
        /// <summary>役割 ID（<see cref="CosmicScaleGeneratedRole"/>）が、カンマ区切りのどれかで始まる生成物を非アクティブにします。</summary>
        private static void HideRoles(string prefixes){
            if(string.IsNullOrEmpty(prefixes)){return;}
            string[] parts=prefixes.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
            foreach(CosmicScaleGeneratedRole role in FindObjectsByType<CosmicScaleGeneratedRole>(FindObjectsInactive.Include)){
                foreach(string part in parts){
                    if(role.Id!=null&&role.Id.StartsWith(part.Trim(),StringComparison.Ordinal)){role.gameObject.SetActive(false);Debug.Log("[CosmicScale] cosmic-hide: "+role.Id);break;}
                }
            }
        }

        public static string FindArgument(string prefix,string[] arguments,string url){
            if(arguments!=null){
                foreach(string argument in arguments){
                    string a=argument.TrimStart('-');
                    if(a.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){return a.Substring(prefix.Length);}
                }
            }
            if(!string.IsNullOrEmpty(url)){
                int q=url.IndexOf('?');
                if(q>=0){
                    foreach(string part in url.Substring(q+1).Split('&')){
                        if(part.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){return Uri.UnescapeDataString(part.Substring(prefix.Length));}
                    }
                }
            }
            return null;
        }
    }
}
