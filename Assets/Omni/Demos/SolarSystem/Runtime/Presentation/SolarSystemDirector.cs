using System;
using System.Globalization;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using Omni.Sequencer.Path;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;
using V=UnityEngine.Vector3;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem.unity の進行役（"SolarSystem Director"）。1フレームを「時計 → 暦 → 天体 → カメラ → 照明」の順に一括で処理します。
    /// 天体・カメラの Logical 位置はここだけが書き、HUD（SolarSystemHud）と自動化（SolarSystemAutomation）はこの API を通して操作します。
    /// 操作: WASD/QE 移動、右ドラッグ 視点、ホイール 速度、Shift 加速、1〜8 惑星・9 月・0 太陽へジャンプ、Esc 追従解除、
    /// , . 時間倍率、/ 逆行、Space 停止、Backspace 現在時刻、L ラベル表示。
    /// 起動時の時刻は現在の UTC。起動引数・URL クエリ solar-epoch=&lt;ISO 8601&gt; / solar-timescale=&lt;倍率&gt;、または m_EpochOverrideUtc で固定できます。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed partial class SolarSystemDirector:MonoBehaviour,SolarSystemCameraController.IBodyState,ISolarBodyFrames,ILogicalTimelineSink{
        public const string EpochArgument="solar-epoch=";
        public const string TimeScaleArgument="solar-timescale=";
        [SerializeField]private SolarSystemBody[] m_Bodies=new SolarSystemBody[SolarBodies.Count];
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [Tooltip("空なら起動時の UTC。ISO 8601（例 2026-09-26T00:00:00Z）を入れるとその時刻から始めます。")]
        [SerializeField]private string m_EpochOverrideUtc="";
        [SerializeField]private double m_InitialTimeScale=24;
        [SerializeField]private SolarBody m_StartTarget;
        // 過去のSceneとのシリアライズ互換性のため保持する。起動先には使用しない。
        [SerializeField]private bool m_HasAuthoredStartTarget;
        [SerializeField]private double m_MinimumAltitudeFraction=0.02;
        [SerializeField]private double m_ExposureCompensation=SolarSystemLighting.DefaultExposureCompensation;
        [SerializeField]private double m_IntensityAt1Au=SolarSystemLighting.DefaultIntensityAt1Au;

        private SolarSystemClock m_Clock;
        private SolarSystemSimulation m_Simulation;
        private readonly SolarSystemCameraController m_CameraController=new SolarSystemCameraController();
        private readonly SolarSystemLighting m_Lighting=new SolarSystemLighting();
        private bool m_RightLook,m_Started;
        private SolarSystemHud m_InputHud;
        private Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost m_InputCatalogHost;
        private SolarSystemInputSnapshot? m_InjectedInput;
        private SolarBody? m_TrackTarget;
        private float m_DefaultFov = 50f;
        private SolarSystemTour m_Tour;
        private SolarSystemCameraController.State m_PreCompareCamera;
        private bool m_PreComparePaused;

        public SolarSystemClock Clock=>this.m_Clock;
        public SolarSystemSimulation Simulation=>this.m_Simulation;
        public SolarSystemCameraController CameraController=>this.m_CameraController;
        public SolarSystemLighting Lighting=>this.m_Lighting;
        public Camera RenderCamera=>this.m_Camera;
        public L.Transform CameraPose=>this.m_CameraPose;
        public SolarSystemBody[] Bodies=>this.m_Bodies;
        public bool Started=>this.m_Started;
        /// <summary>直近のカメラ進行の時間幅。固定録画と実時間操作を区別する。</summary>
        public double CameraDeltaSeconds{get;private set;}
        /// <summary>HUD がポインタの下にあると true。視点操作とホイールを止めます。</summary>
        public bool PointerOverUi{get;set;}
        /// <summary>画面の下端を HUD が覆う高さの比（SolarSystemHud がレイアウトのたびに設定します）。遠景の構図で除きます。</summary>
        public float BottomOccludedFraction{get;set;}
        public bool LabelsVisible{get;set;}=true;
        /// <summary>選択中の天体（HUD の情報パネルに出す）。クリック・Tab・ボタン・数字キーで変わり、Esc で外れます。</summary>
        public SolarBody? SelectedBody{get;private set;}
        /// <summary>小天体の層（SolarMinorBodySystem が OnEnable で登録します）。無ければ小天体は選べません。</summary>
        public SolarMinorBodySystem MinorBodies{get;set;}
        /// <summary>
        /// 小天体の層（点と軌道線）を描くか。撮影の受入（shots）の間だけ false にします。受入は背景の黒い画素から天体の円板の大きさを測るので、
        /// 全画面に薄く引く軌道線があると円板を測れません。性能の計測（tour など）は小天体を含めたまま測ります。
        /// </summary>
        public bool MinorBodiesVisible{get;set;}=true;
        /// <summary>「引き」の名場面を始めた実時間（秒）。流していなければ NaN。</summary>
        // 「引き」の名場面の再生(Logical Timeline)。再生していなければ null。
        private SolarSpacePathPlayback m_PullBackPlayback;
        public const string PullBackClipId="pullback",CatalogMinorClipId="minor-move";
        /// <summary>「近づく」演出を始めた実時間（秒）。流していなければ NaN。対象の天体と、止まる高さ（メートル）を併せて持ちます。</summary>
        private double m_ApproachStart=double.NaN;
        private SolarBody m_ApproachBody;
        private double m_ApproachStopAltitude;
        /// <summary>着陸を始めた実時間（秒）。降りていなければ NaN。対象の天体、着地点（天体固定座標の方向）、始めの方向と高度を併せて持ちます。</summary>
        private double m_LandingStart=double.NaN;
        private SolarBody m_LandingBody;
        private Double3 m_LandingDirection;
        // 着陸の経路の再生(Logical Timeline)。着陸していなければ null。
        private SolarSurfacePathPlayback m_LandingPlayback;
        private PlayableDirector m_PathDirector;
        private readonly SolarLandingProgress m_LandingProgress=new SolarLandingProgress();
        /// <summary>地形準備による減速を連続化した現在の着陸速度倍率。</summary>
        public double LandingRate=>this.m_CameraController.Surface is ISolarSurfaceMotion motion?motion.Rate:this.m_LandingProgress.Rate;
        /// <summary>着陸を始めてからの進み（秒）。現在の描画cutが不足する間は <see cref="LandingWaitSpeed"/> へ連続的に減速する。</summary>
        public double LandingElapsedSeconds=>this.m_LandingPlayback!=null?this.m_LandingPlayback.Elapsed:this.m_LandingFinalElapsed;
        private double m_LandingFinalElapsed;
        public string LandingFailure{get;private set;}
        /// <summary>着陸の所要時間（秒。地形が落ち着いている間は実時間）。</summary>
        public const double LandingSeconds=14;
        /// <summary>地形（高さ・色）が追いついていない間の、着陸の進む速さ（倍）。止めはしない（データが来なくても固まらない）。</summary>
        public const double LandingWaitSpeed=0.15;
        /// <summary>着陸の始めの高度の上限（赤道半径の倍数）。これより遠ければ、まずこの高さから降り始めます。</summary>
        public const double LandingStartRadii=4;
        /// <summary>既定の着地点の太陽高度（度）。陰影で起伏が見える昼側。</summary>
        public const double LandingSunElevationDegrees=25;
        /// <summary>起動時のグローバルミップマップ制限（終了時に戻す。URP の資産へ書き込みを残さない）。</summary>
        private int m_InitialMipmapLimit=-1;
        /// <summary>表面の画像の品質の段数（0 = 元の解像度、1 = 1/2、2 = 1/4、3 = 1/8）。</summary>
        public const int TextureQualityLevels=4;
        /// <summary>
        /// 表面の画像の品質。元の画像は落とさず、読み込む最大のミップを品質設定のグローバルミップマップ制限で選びます
        /// （2026-10-08 のユーザー指示「テクスチャは最高画質のものをダウンロードしたうえで、選択できるとよい」）。
        /// 0 が最高画質（既定）。値を下げると GPU メモリが 1/4 ずつ減ります。
        /// </summary>
        public int TextureQuality{
            get=>Mathf.Clamp(QualitySettings.globalTextureMipmapLimit,0,TextureQualityLevels-1);
            set{
                if(this.m_InitialMipmapLimit<0){this.m_InitialMipmapLimit=QualitySettings.globalTextureMipmapLimit;}
                QualitySettings.globalTextureMipmapLimit=Mathf.Clamp(value,0,TextureQualityLevels-1);
            }
        }
        public void CycleTextureQuality(){this.TextureQuality=(this.TextureQuality+1)%TextureQualityLevels;}
        private void OnDestroy(){if(this.m_InitialMipmapLimit>=0){QualitySettings.globalTextureMipmapLimit=this.m_InitialMipmapLimit;}}
        /// <summary>「近づく」演出の対象と止まる高さ（表面から、メートル）。流していなければ null。</summary>
        public SolarBody? ApproachBody=>double.IsNaN(this.m_ApproachStart)?(SolarBody?)null:this.m_ApproachBody;
        public double ApproachStopAltitudeMeters=>this.m_ApproachStopAltitude;
        /// <summary>H で UI（HUD）を隠す撮影用の表示。</summary>
        public bool UiHidden{get;set;}
        /// <summary>F3 の技術情報オーバーレイ。</summary>
        public bool TechVisible{get;set;}
        /// <summary>M で音楽をミュートするか。</summary>
        public bool MusicMuted{get;set;}
        public event Action<SolarBody?> SelectionChanged;
        public const string MusicArgument="solar-music=";
        private bool m_LeftDown,m_LeftDragged,m_RightDown,m_RightDragged;
        private Vector2 m_LeftDownPosition,m_RightDownPosition;
        private double m_LastClickTime=-10;
        private SolarBody? m_LastClickBody;
        /// <summary>左ボタンのドラッグと見なす、押した位置からの移動量（画素）。</summary>
        public const float DragThresholdPixels=6;
        public const double DoubleClickSeconds=0.35;
        /// <summary>入力が一度でもあったか（WebGL の自動再生制限のため、音楽は最初の入力の後に鳴らします）。</summary>
        public bool AnyInputSeen{get;private set;}
        /// <summary>軌道線（惑星は日心、月は地心の楕円）を表示するか。O キーで切り替えます。</summary>
        public bool OrbitsVisible{get;set;}=true;
        /// <summary>true の間は Input System を読まず、<see cref="InjectInput"/> の値だけを使います（自動化の固定ショット用）。</summary>
        public bool InputSuppressed{get;set;}
        /// <summary>今流している名場面（無ければ null）。カメラを動かす操作・別の天体への移動で外れます。</summary>
        public SolarPreset ActivePreset{get;private set;}
        public event Action<SolarPreset> PresetChanged;
        /// <summary>計測（2 天体の距離）の状態。Active の間、クリックは選択ではなく計測の天体の指定になります。</summary>
        public bool MeasureActive{get;private set;}
        public SolarBody? MeasureA{get;private set;}
        public SolarBody? MeasureB{get;private set;}
        public event Action MeasureChanged;
        /// <summary>今の大きさ比較の組（無ければ null）。比較中は天体を実寸のまま一列に並べた表示用の位置にし、暦の位置へは Esc で戻ります。</summary>
        public SolarCompareSet CompareSet{get;private set;}
        public bool CompareActive=>this.CompareSet!=null;
#if UNITY_EDITOR
        internal bool EditCompareActive{get;set;}
#endif
        public event Action CompareChanged;
        /// <summary>放置中の自動ツアーが流れているか（solar-tour=1 のときだけ）。</summary>
        public bool TourRunning=>this.m_Tour!=null&&this.m_Tour.Running;

        /// <summary>SolarSystemSceneBuilder が同じ Scene の参照を設定します。</summary>
        public void Configure(SolarSystemBody[] bodies,L.Transform cameraPose,Camera renderCamera){
            this.m_Bodies=bodies;this.m_CameraPose=cameraPose;this.m_Camera=renderCamera;
        }

        public L.Vector3 Position(SolarBody body)=>this.m_Simulation.Position(body);
        public double Radius(SolarBody body)=>SolarSystemEphemeris.RadiiMeters(body).X;
        /// <summary>天体固定座標から Unity 座標への回転(今のフレームの暦、倍精度)。</summary>
        public Matrix3 BodyToWorld(SolarBody body)=>this.m_Simulation.Frame.UnityRotation(body);

        private void Start(){
            if(!Application.isPlaying){return;}
            this.m_Simulation=new SolarSystemSimulation(SolarSystemSimulation.MoonMassFractionFromCatalog());
            this.m_Clock=new SolarSystemClock(ResolveEpoch(this.m_EpochOverrideUtc,Environment.GetCommandLineArgs(),Application.absoluteURL));
            this.m_Clock.SetScale(ResolveTimeScale(this.m_InitialTimeScale,Environment.GetCommandLineArgs(),Application.absoluteURL));
            this.m_CameraController.MinimumAltitudeFraction=this.m_MinimumAltitudeFraction;
            this.m_CameraController.Frames=this;
            this.m_Lighting.ExposureCompensation=this.m_ExposureCompensation;this.m_Lighting.IntensityAt1Au=this.m_IntensityAt1Au;
            this.EvaluateAndApply();
            this.m_CameraController.Place(InitialSunCameraPosition(this.m_Simulation.Position(SolarBody.Sun)),Q.identity);
            this.WriteCamera();
            this.UpdateLight(0);
            this.m_Started=true;
            this.Select(SolarBody.Sun);
            if(this.m_Camera!=null){this.m_DefaultFov=this.m_Camera.fieldOfView;}
            string[] arguments=Environment.GetCommandLineArgs();
            if(FindArgument(SolarSystemPresets.TourArgument,arguments,Application.absoluteURL)=="1"){this.m_Tour=new SolarSystemTour(SolarSystemPresets.All.Count,UnityEngine.Time.realtimeSinceStartupAsDouble);}
            SolarPreset startPreset=SolarSystemPresets.Find(FindArgument(SolarSystemPresets.PresetArgument,arguments,Application.absoluteURL));
            if(startPreset!=null){this.ApplyPreset(startPreset);}
            if(!Application.isEditor){QualitySettings.vSyncCount=1;Application.targetFrameRate=-1;}
        }

        /// <summary>通常起動時の視点は、太陽中心から半径3個分の手前に置く。</summary>
        internal static L.Vector3 InitialSunCameraPosition(L.Vector3 sun)=>SolarSystemMath.Add(sun,SolarSystemMath.Vector(0,0,-SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X*3));

        private void Update(){
            if(!Application.isPlaying||!this.m_Started){return;}
            // オフライン録画ではPNG保存やGPU待ちの実時間を移動へ混ぜず、記録する固定時刻にそろえる。
            float dt=UnityEngine.Time.captureFramerate>0?1f/UnityEngine.Time.captureFramerate:UnityEngine.Time.unscaledDeltaTime;
            this.CameraDeltaSeconds=dt;
            SolarSystemInputSnapshot input=this.m_InjectedInput??(this.InputSuppressed?new SolarSystemInputSnapshot():this.ReadInput());
            this.m_InjectedInput=null;input.DeltaTime=dt;
            // 名場面の追尾・視野は、カメラを動かす操作と別の天体への移動で外す。
            bool navigates=input.Move.sqrMagnitude>0||input.LookDelta!=Vector2.zero||input.OrbitDelta!=Vector2.zero||input.Jump.HasValue||input.Release||input.Overview.HasValue;
            if(input.Jump.HasValue&&this.CompareActive){this.EndCompare();}
            // 小天体の周回/zoomだけは現在の明示追従を維持する。他の移動入力は従来どおり解除する。
            if(input.OrbitDelta!=Vector2.zero&&!this.SelectedBody.HasValue){
                if(this.MinorBodies==null||this.MinorBodies.Selected<0||this.m_InputCatalogHost?.BeginSelectedMinorOrbit()!=true){input.OrbitDelta=Vector2.zero;}
            }
            bool minorOrbitOnly=this.CatalogMinorNavigationActive&&input.Move.sqrMagnitude==0&&input.LookDelta==Vector2.zero&&!input.Jump.HasValue&&!input.Release&&!input.Overview.HasValue;
            if(navigates&&!minorOrbitOnly||this.ExplorationRunning&&input.Scroll!=0){
                this.ClearPresetView(preserveFov:true);
                if(input.OrbitDelta!=Vector2.zero&&this.SelectedBody.HasValue){this.m_CameraController.FollowFromCurrent(this.SelectedBody.Value,this);}
                else if(!input.Jump.HasValue&&!input.Overview.HasValue){this.CancelCatalogNavigation();}
            }
            if(this.m_Tour!=null){this.UpdateTour(navigates||input.Scroll!=0||this.DetectActivity());}
            if(input.Overview.HasValue){this.ShowOverview(input.Overview.Value);input.Overview=null;}
            this.m_Clock.Advance(dt);
            using(SolarExecutionMarkers.Evaluate.Auto())this.EvaluateAndApply();
            using(SolarExecutionMarkers.CameraUpdate.Auto())if(!this.ExplorationRunning&&!this.UpdateCatalogMinorNavigation(input,dt)){this.m_CameraController.Update(input,this);}
            if(this.m_TrackTarget.HasValue){this.AimAtTrackTarget();}
            if(this.m_PullBackPlayback!=null){this.m_PullBackPlayback.Advance(dt);this.m_PullBackPlayback.Present();}
            if(!double.IsNaN(this.m_ApproachStart)){this.PlaceApproach(UnityEngine.Time.realtimeSinceStartupAsDouble-this.m_ApproachStart);}
            if(this.m_LandingPlayback!=null){
                // 経路を先読みし、今回準備できている区間までだけ降下時計を進める(Logical Timeline、SolarSurfacePathPlayback)。
                ISolarSurfaceProbe surface=this.m_CameraController.Surface;
                this.m_LandingPlayback.Advance(dt);
                if(this.m_LandingPlayback.Failure!=null){
                    // 地表が進めない理由を返したら、待ち続けずにその場で着陸を終える(探索と同じ有限の終了)。
                    this.LandingFailure=this.m_LandingPlayback.Failure;this.EndLanding();
                    (surface as ISolarSurfaceMotion)?.CancelMotion();
                }else this.m_LandingPlayback.Present();
            }
            using(SolarExecutionMarkers.Exploration.Auto())if(this.ExplorationRunning){this.UpdateExploration(dt);}
            this.UpdateTourEnlargement(dt);
            using(SolarExecutionMarkers.WriteCamera.Auto())this.WriteCamera();
            using(SolarExecutionMarkers.Light.Auto())this.UpdateLight(dt);
        }

        /// <summary>次のフレームの入力を差し替えます（自動化・テスト用）。</summary>
        public void InjectInput(SolarSystemInputSnapshot input){this.m_InjectedInput=input;}

        /// <summary>時刻を移して、その時刻の配置を直ちに反映します。</summary>
        public void SetEpoch(DateTime utc){Exploration.SaturnRingAppearance.MotionRevision++;this.m_Clock.SetUtc(utc);this.EvaluateAndApply();this.RefreshCamera();}
        public void JumpTo(SolarBody body){(this.m_CameraController.Surface as ISolarSurfacePrewarm)?.SelectPrewarm(body);this.InjectInput(new SolarSystemInputSnapshot{Jump=body});}

        /// <summary>選択を変えます（null で解除）。変わったときだけ <see cref="SelectionChanged"/> を呼びます。</summary>
        public void Select(SolarBody? body){
            if(body.HasValue&&this.MinorBodies!=null){this.MinorBodies.Selected=-1;}
            (this.m_CameraController?.Surface as ISolarSurfacePrewarm)?.SelectPrewarm(body);
            if(this.SelectedBody==body){return;}
            this.SelectedBody=body;
            this.SelectionChanged?.Invoke(body);
        }

        /// <summary>天体を選んで、その天体へ移動して周回します。</summary>
        public void GoTo(SolarBody body){this.Select(body);this.JumpTo(body);}

        /// <summary>惑星系の遠景: 惑星と、その衛星の軌道全体（遠点距離の円）が画面に収まる位置へ移動します（衛星の無い惑星は通常の移動）。</summary>
        public void ShowSystemOverview(SolarBody planet){
            if(SolarBodies.IsSatellite(planet)){planet=SolarBodies.Parent(planet);}
            this.ClearPresetView(true);
            var satellites=SolarBodies.SatellitesOf(planet);
            if(planet==SolarBody.Sun||satellites.Count==0){this.GoTo(planet);return;}
            double extent=0;
            foreach(SolarBody satellite in satellites){
                OrbitEllipse orbit=SolarSystemEphemeris.Orbit(satellite,this.m_Clock.TtSeconds);
                extent=Math.Max(extent,orbit.SemiMajorAxis*(1+orbit.Eccentricity));
            }
            extent=Math.Max(extent,this.Radius(planet)*1.5);
            Double3 hint=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(planet));
            Double3 offset=SolarSystemCameraController.OverviewOffset(extent,this.m_Camera.fieldOfView,this.m_Camera.aspect,hint,
                1-2*Mathf.Clamp(this.BottomOccludedFraction,0,0.45f));
            this.Select(planet);
            this.m_CameraController.TravelTo(planet,offset,this);
        }

        /// <summary>Tab（+1）・Shift+Tab（−1）で次に選ぶ衛星。選択中（無ければ追従中）の天体の惑星系、衛星の無い天体なら木星系。</summary>
        public SolarBody NextSatellite(int direction){
            SolarBody anchor=this.SelectedBody??this.m_CameraController.Target;
            SolarBody planet=SolarBodies.IsSatellite(anchor)?SolarBodies.Parent(anchor):anchor;
            var list=SolarBodies.SatellitesOf(planet);
            if(list.Count==0){planet=SolarBody.Jupiter;list=SolarBodies.SatellitesOf(planet);}
            int index=-1;
            for(int i=0;i<list.Count;i++){if(list[i]==anchor){index=i;}}
            int next=index<0?(direction>0?0:list.Count-1):((index+direction)%list.Count+list.Count)%list.Count;
            return list[next];
        }

        /// <summary>惑星系の衛星を順に選んで移動します。</summary>
        public void CycleSatellite(int direction)=>this.GoTo(this.NextSatellite(direction));

        private SolarPickResult PickAt(Vector2 screen){
            Camera camera=this.m_Camera;
            if(camera==null||this.m_Clock==null){return SolarPickResult.Unavailable;}
            Rect rect=camera.pixelRect;
            return SolarSystemPicking.Pick(this.m_CameraController.Position,this.m_CameraController.Rotation,camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,
                this,screen.x-rect.x,rect.yMax-screen.y,this.PointerOverUi);
        }

        private void HandleClick(Vector2 screen,bool left,ref SolarSystemInputSnapshot input){
            SolarPickResult result=this.PickAt(screen);
            if(this.MeasureActive){
                // 計測中のクリックは選択ではなく、計測する天体の指定（移動はしない）。
                if(result.Kind==SolarPickKind.Hit){this.MeasurePick(result.Body);}
                return;
            }
            if(result.Kind==SolarPickKind.Hit){
                double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
                bool again=left&&this.SelectedBody==result.Body;
                bool doubleClick=left&&this.m_LastClickBody==result.Body&&now-this.m_LastClickTime<DoubleClickSeconds;
                this.m_LastClickBody=result.Body;this.m_LastClickTime=now;
                this.Select(result.Body);
                if(again||doubleClick){input.Jump=result.Body;}
            }else if(result.Kind==SolarPickKind.Miss&&left){
                this.Select(null);
                // 詳しく描く天体に当たらなければ、小天体を探します（点の近くを押したとき）。
                if(this.MinorBodies!=null&&this.m_Camera!=null){
                    Rect rect=this.m_Camera.pixelRect;
                    this.MinorBodies.Selected=this.MinorBodies.Pick(this.m_CameraController.Position,this.m_CameraController.Rotation,this.m_Camera.fieldOfView,
                        this.m_Camera.pixelWidth,this.m_Camera.pixelHeight,screen.x-rect.x,rect.yMax-screen.y);
                }
            }
        }

        /// <summary>遠景へ移動します。Sun は太陽全体、惑星はその軌道全体（遠日点距離の円）が画面に入る位置で、到着後は太陽を追従します。</summary>
        public void ShowOverview(SolarBody scope){
            if(scope==SolarBody.Moon){throw new ArgumentOutOfRangeException(nameof(scope));}
            this.ClearPresetView();
            double extent=scope==SolarBody.Sun?this.Radius(SolarBody.Sun):
                PlanetEphemeris.AphelionDistance(scope,this.m_Clock.TtSeconds/(36525.0*86400.0));
            this.TravelToSunOverview(extent);
        }

        /// <summary>太陽を中心に、半径 extent（メートル）の円が画面に入る位置へ移動します。</summary>
        private void TravelToSunOverview(double extent){
            Double3 hint=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(SolarBody.Sun));
            Double3 offset=SolarSystemCameraController.OverviewOffset(extent,this.m_Camera.fieldOfView,this.m_Camera.aspect,hint,
                1-2*Mathf.Clamp(this.BottomOccludedFraction,0,0.45f));
            this.m_CameraController.TravelTo(SolarBody.Sun,offset,this);
        }

        /// <summary>
        /// 点で描く小天体（名前で指定）を選び、その天体の系の遠景へ移動します。惑星の衛星は惑星系の遠景、太陽の周りの天体は軌道の遠日点まで引いた太陽系の遠景。
        /// 情報パネルには小天体の物理量が出ます。名前が表に無ければ何もせず false を返します。
        /// </summary>
        public bool SelectMinorBody(string name){
            if(this.MinorBodies==null){return false;}
            int index=this.MinorBodies.Find(name);
            if(index<0){return false;}
            SolarMinorBodyTable.Row row=this.MinorBodies.Table[index];
            this.ClearPresetView();
            if(row.Parent>=0&&row.Parent<SolarMinorBodyTable.MinorParentBase){
                this.ShowSystemOverview((SolarBody)row.Parent);
            }else{
                this.TravelToSunOverview(row.SemiMajorAxis*(1+row.Eccentricity));
            }
            // 遠景の移動は惑星を選択するので、その選択を外してから小天体を選びます（小天体の選択は惑星の選択と排他）。
            this.Select(null);
            this.MinorBodies.Selected=index;
            return true;
        }

        /// <summary>
        /// 固定ショット用に、天体から見た配置へカメラを置いて追従します。
        /// distanceInRadii: 天体中心からの距離（赤道半径の倍数）。phaseDegrees: 太陽方向から黄道北まわりに回した角度（0 で昼側の真正面）。
        /// elevationDegrees: 黄道面から北への仰角。lookYawDegrees: 天体中心を向いた後に黄道北まわりに振る角度（縁を画面に入れる調査用）。
        /// </summary>
        public void PlaceShot(SolarBody body,double distanceInRadii,double phaseDegrees,double elevationDegrees,double lookYawDegrees=0){
            Double3 sunward=body==SolarBody.Sun?new Double3(0,0,-1):SolarSystemMath.Difference(this.Position(SolarBody.Sun),this.Position(body)).Normalized;
            V around=Q.AngleAxis((float)phaseDegrees,V.up)*SolarSystemMath.ToVector3(sunward);
            V axis=V.Cross(V.up,around);if(axis.sqrMagnitude<1e-8f){axis=V.right;}
            V direction=Q.AngleAxis(-(float)elevationDegrees,axis.normalized)*around;
            this.m_CameraController.PlaceRelative(body,SolarSystemMath.ToDouble3(direction.normalized)*(this.Radius(body)*distanceInRadii),this);
            if(lookYawDegrees!=0){this.m_CameraController.SetRotation(Q.AngleAxis((float)lookYawDegrees,V.up)*this.m_CameraController.Rotation);}
            this.WriteCamera();this.UpdateLight(1);
        }

        // ─────────────────────────── 計測と大きさ比較 ───────────────────────────

        /// <summary>計測を始めます: 続けて 2 つの天体をクリックします（大きさ比較の間は始められません）。</summary>
        public void BeginMeasure(){
            if(this.CompareActive){return;}
            this.MeasureActive=true;this.MeasureA=null;this.MeasureB=null;
            this.MeasureChanged?.Invoke();
        }

        public void CancelMeasure(){
            if(!this.MeasureActive){return;}
            this.MeasureActive=false;this.MeasureA=null;this.MeasureB=null;
            this.MeasureChanged?.Invoke();
        }

        /// <summary>計測する天体を指定します。1 つ目、2 つ目の順で、2 つ揃った後は新しい 1 つ目になります（同じ天体を 2 つ目には選べません）。</summary>
        public void MeasurePick(SolarBody body){
            if(!this.MeasureActive){return;}
            if(!this.MeasureA.HasValue||this.MeasureB.HasValue){this.MeasureA=body;this.MeasureB=null;}
            else if(body!=this.MeasureA.Value){this.MeasureB=body;}
            this.MeasureChanged?.Invoke();
        }

        /// <summary>2 つ揃っているときの計測値（天体の今の位置で毎回求めます）。</summary>
        public SolarMeasurement? CurrentMeasurement=>this.MeasureA.HasValue&&this.MeasureB.HasValue&&this.m_Started
            ?SolarSystemMeasure.Compute(this,this.MeasureA.Value,this.MeasureB.Value):(SolarMeasurement?)null;

        /// <summary>大きさ比較を始めます（実寸のまま一列に並べ、時間は止めます）。始める前のカメラ・時間倍率は <see cref="EndCompare"/> で戻ります。</summary>
        public void BeginCompare(SolarCompareSet set){
            if(set==null){throw new ArgumentNullException(nameof(set));}
            if(!this.CompareActive){
                this.m_PreCompareCamera=this.m_CameraController.Save();
                this.m_PreComparePaused=this.m_Clock.Paused;
            }
            this.CancelMeasure();this.ClearPresetView();this.Select(null);
            this.CompareSet=set;
            this.m_Clock.SetPaused(true);
            this.ApplyCompareLayout();
            this.CompareChanged?.Invoke();
        }

        /// <summary>大きさ比較を終え、天体を暦の位置へ、カメラと時間倍率を始める前へ戻します。</summary>
        public void EndCompare(){
            if(!this.CompareActive){return;}
            this.CompareSet=null;
            this.m_Simulation.ClearDisplayPoses();
            this.m_CameraController.Restore(this.m_PreCompareCamera);
            this.m_Clock.SetPaused(this.m_PreComparePaused);
            this.EvaluateAndApply();
            this.WriteCamera();this.UpdateLight(1);
            this.CompareChanged?.Invoke();
        }

        /// <summary>比較の組を順に切り替えます（最後の次は終了）。</summary>
        public void CycleCompare(){
            var sets=SolarSystemCompare.Sets;
            int index=-1;
            for(int i=0;i<sets.Count;i++){if(sets[i]==this.CompareSet){index=i;}}
            if(index+1>=sets.Count){this.EndCompare();}
            else{this.BeginCompare(sets[index+1]);}
        }

        private void ApplyCompareLayout(){
            float fov=this.m_Camera!=null?this.m_DefaultFov:50f;
            double aspect=this.m_Camera!=null?this.m_Camera.aspect:16.0/9.0;
            SolarCompareLayout layout=SolarSystemCompare.Layout(this.CompareSet,fov,aspect,this.BottomOccludedFraction);
            // 組に無い天体は、カメラの後ろ（描かれず、ラベル・ピッキングにも出ない）へ置く。
            var positions=new L.Vector3[SolarBodies.Count];
            L.Vector3 hidden=SolarSystemMath.Vector(new Double3(0,0,-4e13));
            for(int i=0;i<positions.Length;i++){positions[i]=hidden;}
            for(int i=0;i<layout.Bodies.Count;i++){positions[(int)layout.Bodies[i]]=SolarSystemMath.Vector(layout.Positions[i]);}
            this.m_Simulation.SetDisplayPoses(positions);
            this.EvaluateAndApply();
            this.m_CameraController.Place(SolarSystemMath.Vector(layout.CameraPosition),Q.identity);
            this.WriteCamera();this.UpdateLight(1);
        }

        /// <summary>この天体が今、描かれる位置にあるか（大きさ比較で組に無い天体は画面の外に置かれます）。</summary>
        public bool IsDisplayed(SolarBody body){
            if(this.CompareSet==null){return true;}
            foreach(SolarBody member in this.CompareSet.Bodies){if(member==body){return true;}}
            return false;
        }

        // ─────────────────────────── 名場面 ───────────────────────────

        /// <summary>名場面を流します: 時刻・時間倍率・カメラの配置・（LookFrom の）視野と追尾を一括で設定します。</summary>
        public void ApplyPreset(SolarPreset preset){
            if(preset==null){throw new ArgumentNullException(nameof(preset));}
            this.ClearPresetView();
            this.m_Clock.SetScale(preset.TimeScale);
            this.SetEpoch(preset.EpochUtc);
            switch(preset.Kind){
                case SolarPresetKind.Orbit:
                    this.Select(preset.Body);
                    this.PlaceShot(preset.Body,preset.DistanceInRadii,preset.PhaseDegrees,preset.ElevationDegrees);
                    break;
                case SolarPresetKind.LookFrom:
                    this.Select(preset.Target==SolarBody.Sun?(SolarBody?)null:preset.Target);
                    this.PlaceLookFrom(preset.Body,preset.Target,preset.DistanceInRadii,preset.FovDegrees);
                    break;
                case SolarPresetKind.Approach:
                    this.BeginApproach(preset.Body);
                    break;
                case SolarPresetKind.Region:
                    this.Select(null);
                    this.PlaceRegion(preset.DistanceInRadii,preset.PhaseDegrees,preset.ElevationDegrees,preset.FovDegrees);
                    break;
                case SolarPresetKind.PullBack:
                    this.Select(null);
                    this.EndPullBack();
                    this.m_PullBackPlayback=new SolarSpacePathPlayback(PullBackClipId,SolarSystemPullBack.Duration,this.PathDirector,this);
                    this.m_PullBackPlayback.Present();
                    break;
                default:
                    this.ShowSystemOverview(preset.Body);
                    break;
            }
            this.ActivePreset=preset;
            this.PresetChanged?.Invoke(preset);
        }

        /// <summary>
        /// 観測者の天体の近く（中心から distanceInRadii 倍、見る先の方向）へカメラを置き、見る先を毎フレーム画面の中心で追います。
        /// fovDegrees が正ならその縦の視野角にします（地球から惑星を見る狭い視野）。見る先が太陽以外なら照明の対象も見る先にします（露出を合わせる）。
        /// </summary>
        public void PlaceLookFrom(SolarBody observer,SolarBody target,double distanceInRadii,double fovDegrees){
            Double3 toTarget=SolarSystemMath.Difference(this.Position(target),this.Position(observer)).Normalized;
            this.m_CameraController.PlaceRelative(observer,toTarget*(this.Radius(observer)*distanceInRadii),this);
            this.m_TrackTarget=target;
            if(fovDegrees>0&&this.m_Camera!=null){this.m_Camera.fieldOfView=(float)fovDegrees;}
            this.m_Lighting.ForcedTarget=target==SolarBody.Sun?(SolarBody?)null:target;
            this.AimAtTrackTarget();
            this.WriteCamera();this.UpdateLight(1);
        }

        private void EndPullBack(){this.m_PullBackPlayback?.Release();this.m_PullBackPlayback=null;}
        /// <summary>「引き」の経路の <paramref name="seconds"/> 秒の位置へカメラを置き、経由する惑星（最後は太陽）を見ます（Timeline の受け手から。終わりの後は最後の位置のまま）。</summary>
        private void PlacePullBack(double seconds){
            SolarSystemPullBack.Evaluate(seconds,b=>SolarSystemMath.Read(this.Position(b)),this.Radius,out Double3 camera,out Double3 look);
            this.m_CameraController.Place(SolarSystemMath.Vector(camera),this.m_CameraController.Rotation);
            this.m_CameraController.AimAlong(look-camera);
            this.WriteCamera();
        }

        /// <summary>
        /// 天体の表面の画像の 1 テクセルが画面の 1 画素を超えて拡大されない高さまで、太陽の側から回り込んで降りていきます（<see cref="SolarSystemApproach"/>）。
        /// 止まる高さは、今読み込まれている画像の幅（品質設定のミップマップ制限の後）と、今の視野角・画面の高さから決めます。操作で外れます。
        /// </summary>
        public void BeginApproach(SolarBody body){
            if(body==SolarBody.Sun){throw new ArgumentException("太陽には近づけません（表面の画像がありません）。",nameof(body));}
            int width=this.LoadedTextureWidth(body);
            if(width<=0){throw new InvalidOperationException("表面の画像がありません: "+body);}
            float fov=this.m_Camera!=null?this.m_Camera.fieldOfView:50f;
            int height=this.m_Camera!=null&&this.m_Camera.pixelHeight>0?this.m_Camera.pixelHeight:Screen.height;
            this.ClearPresetView(preserveFov:true);
            this.m_ApproachBody=body;
            this.m_ApproachStopAltitude=SolarSystemApproach.StopAltitudeMeters(this.Radius(body),width,fov,Math.Max(height,1));
            this.Select(body);
            this.m_Lighting.ForcedTarget=body;
            this.m_ApproachStart=UnityEngine.Time.realtimeSinceStartupAsDouble;
            Double3 outward=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(body)).Normalized;
            if(!(outward.Length>0)){outward=new Double3(0,0,-1);}
            this.m_CameraController.TravelTo(body,outward*(this.Radius(body)+this.m_ApproachStopAltitude),this,SolarSystemApproach.DurationSeconds);
            this.UpdateLight(1);
        }

        /// <summary>着陸中の天体（降りていなければ null）。</summary>
        public SolarBody? LandingBody=>double.IsNaN(this.m_LandingStart)?(SolarBody?)null:this.m_LandingBody;

        /// <summary>地表（VG の地形）のある天体へ着陸できるか。</summary>
        public bool CanLand(SolarBody body)=>this.m_CameraController.Surface!=null&&this.m_CameraController.Surface.CanLand(body);

        /// <summary>
        /// 地表のある天体へ着陸し、地面の目の高さ（2 m）で地平線を見ます。軌道から地上まで、高度を対数で縮めながら <see cref="LandingSeconds"/> 秒で降ります。
        /// 地点（緯度・経度、度、東経が正）を指定しなければ、太陽高度が約 25° の昼側。時間倍率は 1 倍にします（地上で太陽が速く動かない）。操作で外れます。
        /// 地面の高さが届いていない間は、地面が取りうる最大の高さより下へは降りません（カメラの最低高度）。
        /// </summary>
        public void BeginLanding(SolarBody body,double? latitudeDegrees=null,double? longitudeDegrees=null){
            this.m_CameraController.CancelPendingSurfaceInput();
            (this.m_CameraController.Surface as ISolarSurfaceMotion)?.CancelMotion();
            this.LandingFailure=null;
            if(!this.CanLand(body)){throw new InvalidOperationException("地表のない天体には着陸できません: "+body);}
            this.ClearPresetView(preserveFov:true);
            this.Select(body);
            Matrix3 toWorld=this.BodyToWorld(body);
            Double3 offset=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(body));
            if(latitudeDegrees.HasValue&&longitudeDegrees.HasValue){
                double lat=latitudeDegrees.Value*Math.PI/180,lon=longitudeDegrees.Value*Math.PI/180;
                this.m_LandingDirection=new Double3(Math.Cos(lat)*Math.Cos(lon),Math.Sin(lat),Math.Cos(lat)*Math.Sin(lon));
            }else{
                Double3 sunLocal=toWorld.Transposed*(-SolarSystemMath.Read(this.Position(body))).Normalized;
                Double3 ideal=DaysideDirection(sunLocal,toWorld.Transposed*offset);
                // 着陸の最後は色の 1 画素の内側に入るので、理想の地点に最も近い「反射率が平均に近い」候補を選ぶ(暗い画素に降りて画面が真っ暗になるのを避ける)。
                this.m_LandingDirection=SolarLandingSiteChooser.Choose(this.m_CameraController.Surface?.LandingSites(body),sunLocal,ideal,LandingSunElevationDegrees);
            }
            // 到着地点を先に準備し、その足元は最大の細かさで保護する(途中は粗くても進むので、最後の数mだけは粗いメッシュに入らないように)。
            (this.m_CameraController.Surface as ISolarSurfacePrewarm)?.SetPrewarmArrival(body,this.m_LandingDirection);
            (this.m_CameraController.Surface as ISolarSurfaceMotionContact)?.SetMotionContact(body,this.m_LandingDirection);
            Double3 startDirection=(toWorld.Transposed*offset).Normalized;
            // 開始時の位置・姿勢を保つ。遠方から呼んでも4Rへ瞬間移動せず、その場所から降りる。向きは天体固定座標で持つ(経路は天体と一緒に回る)。
            this.m_CameraController.Surface.TryGroundRadius(body,startDirection,out double startGround);
            double eye=this.m_CameraController.Surface.EyeHeightMeters;
            double startAltitude=Math.Max(eye,offset.Length-startGround);
            Q startRotation=this.m_CameraController.Rotation;
            Q startLocal=SolarSystemCameraController.LocalRotation(toWorld.Transposed*SolarSystemMath.ToDouble3(startRotation*Vector3.forward),toWorld.Transposed*SolarSystemMath.ToDouble3(startRotation*Vector3.up));
            this.m_LandingBody=body;
            this.m_Lighting.ForcedTarget=body;
            // 地上では実時間で動かします（倍率が高いと太陽が空を走り、地面が回って見える）。
            if(this.m_Clock.Paused){this.m_Clock.SetPaused(false);}
            if(this.m_Clock.Reverse){this.m_Clock.ToggleReverse();}
            while(this.m_Clock.StepIndex>0){this.m_Clock.Slower();}
            this.EndLanding();this.LandingFailure=null;
            this.m_LandingProgress.Reset();this.m_LandingFinalElapsed=0;
            var path=new SolarLandingPath(body,startDirection,this.m_LandingDirection,startAltitude,eye,startLocal,LandingSeconds);
            this.m_LandingPlayback=new SolarSurfacePathPlayback(path,body,LandingClipId,this.m_CameraController,this,this.PathDirector,this,this.AdvanceLandingWithoutMotion);
            this.m_LandingStart=UnityEngine.Time.realtimeSinceStartupAsDouble;
            this.UpdateLight(1);
        }

        /// <summary>天体固定座標の太陽の向き sunLocal から、太陽高度が約 25° の地点（カメラのいる側 near へ寄せる）の方向。</summary>
        public static Double3 DaysideDirection(Double3 sunLocal,Double3 near){
            Double3 sun=sunLocal.Normalized;
            Double3 toward=near-sun*Double3.Dot(near,sun);
            if(!(toward.Length>1e-9)){toward=Double3.Cross(sun,new Double3(0,1,0));}
            if(!(toward.Length>1e-9)){toward=new Double3(1,0,0);}
            toward=toward.Normalized;
            double zenith=(90-LandingSunElevationDegrees)*Math.PI/180;
            return (sun*Math.Cos(zenith)+toward*Math.Sin(zenith)).Normalized;
        }

        /// <summary>着陸の Timeline のクリップの識別子。</summary>
        public const string LandingClipId="landing";
        /// <summary>経路の Timeline を評価する PlayableDirector(手動更新)。実行時に作り、Scene に保存しない。</summary>
        private PlayableDirector PathDirector{get{
            if(this.m_PathDirector==null&&!this.TryGetComponent(out this.m_PathDirector)){this.m_PathDirector=this.gameObject.AddComponent<PlayableDirector>();this.m_PathDirector.hideFlags=HideFlags.DontSave;}
            return this.m_PathDirector;
        }}
        /// <summary>地表が移動許可を持たない(テスト用の地表など)ときの着陸の進め方: 地表の準備に合わせて速度を落とす。</summary>
        private double AdvanceLandingWithoutMotion(double dt){
            ISolarSurfaceProbe surface=this.m_CameraController.Surface;
            bool settled=surface!=null&&surface.IsSurfaceBody(this.m_LandingBody)&&surface.NavigationReady;
            return this.m_LandingProgress.Advance(dt,settled);
        }
        /// <summary>着陸を終える(完了・失敗・操作による中断)。実行時に作った Timeline を破棄する。</summary>
        private void EndLanding(){
            if(this.m_LandingPlayback!=null){this.m_LandingFinalElapsed=this.m_LandingPlayback.Elapsed;this.m_LandingPlayback.Release();this.m_LandingPlayback=null;}
            this.m_LandingStart=double.NaN;
        }

        /// <summary>Timeline の有効なクリップの時刻で、経路の姿勢へ置く(書き手は今までどおりカメラ制御 → <see cref="WriteCamera"/>)。</summary>
        void ILogicalTimelineSink.Present(in LogicalTimelineSample sample){
            if(sample.ClipId==LandingClipId&&this.m_LandingPlayback!=null){this.PlaceLanding(sample.ClipSeconds);return;}
            if((sample.ClipId==ExplorationDescentClipId||sample.ClipId==ExplorationDepartureClipId)&&this.m_ExplorationPlayback!=null){this.m_ExplorationPlayback.Place(sample.ClipSeconds);return;}
            if(sample.ClipId==ExplorationTransferClipId&&this.m_ExplorationTransfer!=null){this.PlaceExplorationTransfer(sample.ClipSeconds);return;}
            if(sample.ClipId==ExplorationSaturnRingClipId&&this.m_ExplorationScene!=null){this.PlaceExplorationSaturnRing(sample.ClipSeconds);return;}
            if(sample.ClipId==ExplorationFinaleClipId&&this.m_ExplorationScene!=null){this.PlaceExplorationFinale(sample.ClipSeconds);return;}
            if(sample.ClipId==PullBackClipId&&this.m_PullBackPlayback!=null){this.PlacePullBack(sample.ClipSeconds);return;}
            if(sample.ClipId==CatalogMinorClipId&&this.m_CatalogMinorPlayback!=null){this.m_CatalogMinorNavigation.Update(this.m_CatalogMinorCenter,Math.Max(0,sample.ClipSeconds-this.m_CatalogMinorNavigation.Elapsed));}
        }
        void ILogicalTimelineSink.PresentNone(double sequenceSeconds){}

        // 着陸の経路(SolarLandingPath)の時刻 seconds へ置く。予測(先読み)と同じ意図・同じ解決(SolarSurfacePathPlayback)。
        private void PlaceLanding(double seconds){
            var playback=this.m_LandingPlayback;
            playback.Place(seconds);
            if(seconds>=playback.Path.Duration||playback.Finished){
                double eye=this.m_CameraController.Surface!=null?this.m_CameraController.Surface.EyeHeightMeters:2;
                if(this.m_CameraController.Surface is ISolarMeshSurfaceProbe mesh&&mesh.IsMeshBody(this.m_LandingBody)){
                    Double3 offset=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(this.m_LandingBody));
                    Double3 local=this.BodyToWorld(this.m_LandingBody).Transposed*offset;
                    var status=mesh.SampleMesh(this.m_LandingBody,local,out double ground);
                    double clearance=offset.Length-ground;
                    if(status!=SolarMeshGroundStatus.Hit||!this.m_CameraController.Surface.IsSurfaceBody(this.m_LandingBody)||!this.m_CameraController.Surface.NavigationReady||double.IsNaN(clearance)||double.IsInfinity(clearance)||Math.Abs(clearance-eye)>.5){this.LandingFailure="Mesh landing contact unavailable";this.m_CameraController.Place(this.m_CameraController.Position,this.m_CameraController.Rotation);this.ClearPresetView(preserveFov:true);return;}
                    this.LandingFailure=null;
                }
                this.EndLanding();
            }
        }

        /// <summary>
        /// 太陽の上空 <paramref name="distanceAu"/> 天文単位から太陽を見下ろします。方位は地球の方向から <paramref name="azimuthDegrees"/>、
        /// 黄道面からの仰角は <paramref name="elevationDegrees"/>。<paramref name="fovDegrees"/> が正ならその縦の視野角にします。
        /// </summary>
        public void PlaceRegion(double distanceAu,double azimuthDegrees,double elevationDegrees,double fovDegrees){
            Double3 earth=SolarSystemMath.Read(this.Position(SolarBody.Earth));
            Double3 horizontal=new Double3(earth.X,0,earth.Z).Normalized;
            double azimuth=azimuthDegrees*Math.PI/180,elevation=elevationDegrees*Math.PI/180;
            double c=Math.Cos(azimuth),s=Math.Sin(azimuth);
            horizontal=new Double3(horizontal.X*c-horizontal.Z*s,0,horizontal.X*s+horizontal.Z*c);
            Double3 camera=(horizontal*Math.Cos(elevation)+new Double3(0,Math.Sin(elevation),0))*(distanceAu*PlanetEphemeris.AstronomicalUnitMeters);
            this.m_CameraController.Place(SolarSystemMath.Vector(camera),this.m_CameraController.Rotation);
            this.m_CameraController.AimAlong(-camera);
            if(fovDegrees>0&&this.m_Camera!=null){this.m_Camera.fieldOfView=(float)fovDegrees;}
            this.WriteCamera();this.UpdateLight(1);
        }

        /// <summary>天体の表面の画像の、今読み込まれている幅（画素）。品質設定のミップマップ制限で小さくなります。画像が無ければ 0。</summary>
        public int LoadedTextureWidth(SolarBody body){
            SolarSystemBody view=this.m_Bodies!=null&&(int)body<this.m_Bodies.Length?this.m_Bodies[(int)body]:null;
            Renderer renderer=view!=null?view.GetComponentInChildren<Renderer>():null;
            Material material=renderer!=null?renderer.sharedMaterial:null;
            Texture texture=material!=null&&material.HasProperty("_BaseMap")?material.GetTexture("_BaseMap"):null;
            if(texture==null){return 0;}
            int limit=Mathf.Clamp(QualitySettings.globalTextureMipmapLimit,0,Mathf.Max(0,texture is Texture2D t?t.mipmapCount-1:0));
            return Mathf.Max(1,texture.width>>limit);
        }

        private void PlaceApproach(double seconds){
            // 品質（ミップマップ制限）を降下の途中で変えても、止まる高さが読み込まれた幅に追従する。
            int width=this.LoadedTextureWidth(this.m_ApproachBody);
            if(width>0&&this.m_Camera!=null&&this.m_Camera.pixelHeight>0){
                this.m_ApproachStopAltitude=SolarSystemApproach.StopAltitudeMeters(this.Radius(this.m_ApproachBody),width,this.m_Camera.fieldOfView,this.m_Camera.pixelHeight);
            }
            // 開始点はカメラcontrollerのTravelToで捕捉する。ここでは固定経路へ再配置しない。
            if(this.m_CameraController.CurrentMode!=SolarSystemCameraController.Mode.Travel){this.m_ApproachStart=double.NaN;}
            this.WriteCamera();
        }

        private void AimAtTrackTarget(){
            if(!this.m_TrackTarget.HasValue){return;}
            this.m_CameraController.AimAlong(SolarSystemMath.Difference(this.Position(this.m_TrackTarget.Value),this.m_CameraController.Position));
        }

        /// <summary>名場面の追尾と視野を戻します。keepPreset が true なら今の名場面は外しません（惑星系の遠景は名場面の一部）。</summary>
        private void ClearPresetView(bool keepPreset=false,bool preserveFov=false){
            this.CancelCatalogMinorNavigation();
            this.StopExploration();
            this.m_TrackTarget=null;this.m_Lighting.ForcedTarget=null;this.EndPullBack();this.m_ApproachStart=double.NaN;this.EndLanding();
            if(!preserveFov&&this.m_Camera!=null){this.m_Camera.fieldOfView=this.m_DefaultFov;}
            if(!keepPreset&&this.ActivePreset!=null){this.ActivePreset=null;this.PresetChanged?.Invoke(null);}
        }

        private bool DetectActivity(){
            Keyboard k=Keyboard.current;Mouse m=Mouse.current;
            if(k!=null&&k.anyKey.isPressed){return true;}
            if(m!=null&&(m.delta.ReadValue()!=Vector2.zero||m.leftButton.isPressed||m.rightButton.isPressed||m.scroll.ReadValue()!=Vector2.zero)){return true;}
            return false;
        }

        private void UpdateTour(bool activity){
            int next=this.m_Tour.Update(UnityEngine.Time.realtimeSinceStartupAsDouble,activity,this.ExplorationRunning);
            if(next>=0){this.ApplyPreset(SolarSystemPresets.All[next]);}
        }

        private void RefreshCamera(){
            if(this.m_CameraController.CurrentMode!=SolarSystemCameraController.Mode.Free){
                this.m_CameraController.Update(new SolarSystemInputSnapshot(),this);
            }
            this.WriteCamera();this.UpdateLight(1);
        }

        private void EvaluateAndApply(){
            this.m_Simulation.Evaluate(this.m_Clock.TtSeconds);
            this.m_Simulation.Apply(this.m_Bodies);
        }

        private void WriteCamera(){
            if(this.m_CameraPose==null){return;}
            this.m_CameraPose.LocalPosition=this.m_CameraController.Position;
            // 画面に映す向き(待ちの演出の角度を重ねた向き)。カメラ制御の向きは移動・先読みに使い、ここでは変えない。
            this.m_CameraPose.LocalRotation=SolarSystemMath.Rotation(this.m_CameraController.RenderRotation);
            this.m_CameraPose.SyncUnityTransform();
        }

        /// <summary>照明の対象（見かけが最大の天体）と強さを更新します。描画の照明は SolarSystemShading が天体ごとに求めます。</summary>
        private void UpdateLight(double dt){
            this.m_Lighting.Update(this.m_CameraController.Position,this,dt);
        }

        private SolarSystemInputSnapshot ReadInput(){
            var input=new SolarSystemInputSnapshot();
            // Webの音声開始条件はUIの入力消費より先に観測し、タッチも含める。
            Keyboard activityKeyboard=Keyboard.current;Mouse activityMouse=Mouse.current;Touchscreen activityTouch=Touchscreen.current;
            if(activityKeyboard?.anyKey.isPressed==true||activityMouse!=null&&(activityMouse.leftButton.wasPressedThisFrame||activityMouse.rightButton.wasPressedThisFrame||activityMouse.middleButton.wasPressedThisFrame)||activityTouch?.primaryTouch.press.wasPressedThisFrame==true){this.AnyInputSeen=true;}
            if(this.m_InputHud==null){this.m_InputHud=UnityEngine.Object.FindAnyObjectByType<SolarSystemHud>();}
            if(this.m_InputCatalogHost==null){this.m_InputCatalogHost=UnityEngine.Object.FindAnyObjectByType<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>();}
            this.m_InputHud?.UpdatePointerOverUi();
            if(this.m_InputHud?.HandleMenuInput()==true){this.m_LeftDown=false;this.m_RightDown=false;this.m_RightLook=false;return input;}
            bool uiKeyboard=this.CatalogTextInputActive||this.m_InputHud?.KeyboardInputActive==true;
            Keyboard k=uiKeyboard?null:Keyboard.current;Mouse m=Mouse.current;
            if(k!=null){
                V move=V.zero;
                if(k.wKey.isPressed){move.z+=1;}
                if(k.sKey.isPressed){move.z-=1;}
                if(k.aKey.isPressed){move.x-=1;}
                if(k.dKey.isPressed){move.x+=1;}
                if(k.qKey.isPressed){move.y-=1;}
                if(k.eKey.isPressed){move.y+=1;}
                input.Move=move;input.Boost=k.leftShiftKey.isPressed||k.rightShiftKey.isPressed;
                SolarBody? digit=JumpKey(k);
                if(digit.HasValue&&input.Boost){if(digit.Value!=SolarBody.Moon){input.Overview=digit;}}
                else if(digit.HasValue){input.Jump=digit;this.Select(digit);}
                if(k.escapeKey.wasPressedThisFrame){
                    // Esc: 選択があれば選択だけを外し、無ければ追従を解除して自由飛行へ。
                    if(this.MeasureActive){this.CancelMeasure();}
                    else if(this.CompareActive){this.EndCompare();}
                    else if(this.SelectedBody.HasValue){this.Select(null);}else{input.Release=true;}
                }
                if(k.fKey.wasPressedThisFrame&&this.SelectedBody.HasValue){input.Jump=this.SelectedBody.Value;}
                // 入力の読み取り中に JumpTo すると、直後の Update が積まれた要求を消すので、ジャンプは input へ入れます。
                if(k.tabKey.wasPressedThisFrame){SolarBody next=this.NextSatellite(input.Boost?-1:1);this.Select(next);input.Jump=next;}
                if(k.homeKey.wasPressedThisFrame){this.Select(SolarBody.Sun);input.Jump=SolarBody.Sun;}
                if(k.hKey.wasPressedThisFrame){this.UiHidden=!this.UiHidden;}
                if(k.f3Key.wasPressedThisFrame){this.TechVisible=!this.TechVisible;}
                if(k.mKey.wasPressedThisFrame){this.MusicMuted=!this.MusicMuted;}
                if(k.anyKey.isPressed){this.AnyInputSeen=true;}
                if(k.commaKey.wasPressedThisFrame){this.m_Clock.Slower();}
                if(k.periodKey.wasPressedThisFrame){this.m_Clock.Faster();}
                if(k.slashKey.wasPressedThisFrame){this.m_Clock.ToggleReverse();}
                if(k.spaceKey.wasPressedThisFrame){this.m_Clock.TogglePause();}
                if(k.backspaceKey.wasPressedThisFrame){this.m_Clock.SetUtc(DateTime.UtcNow);}
                if(k.lKey.wasPressedThisFrame){this.LabelsVisible=!this.LabelsVisible;}
                if(k.oKey.wasPressedThisFrame){this.OrbitsVisible=!this.OrbitsVisible;}
            }
            if(m!=null){
                Vector2 position=m.position.ReadValue();
                if(m.leftButton.wasPressedThisFrame||m.rightButton.wasPressedThisFrame||m.scroll.ReadValue()!=Vector2.zero){this.AnyInputSeen=true;}
                if(m.rightButton.wasPressedThisFrame){this.m_RightLook=!this.PointerOverUi;this.m_RightDown=!this.PointerOverUi;this.m_RightDragged=false;this.m_RightDownPosition=position;}
                if(!m.rightButton.isPressed){this.m_RightLook=false;}
                if(this.m_RightLook){input.LookDelta=m.delta.ReadValue();}
                if(this.m_RightDown&&m.rightButton.isPressed&&(position-this.m_RightDownPosition).sqrMagnitude>DragThresholdPixels*DragThresholdPixels){this.m_RightDragged=true;}
                if(m.rightButton.wasReleasedThisFrame&&this.m_RightDown){this.m_RightDown=false;if(!this.m_RightDragged){this.HandleClick(position,false,ref input);}}
                // 左ボタン: ドラッグで周回、動かさずに離すとクリック（選択）。
                if(m.leftButton.wasPressedThisFrame){this.m_LeftDown=!this.PointerOverUi;this.m_LeftDragged=false;this.m_LeftDownPosition=position;}
                if(this.m_LeftDown&&m.leftButton.isPressed){
                    if(!this.m_LeftDragged&&(position-this.m_LeftDownPosition).sqrMagnitude>DragThresholdPixels*DragThresholdPixels){this.m_LeftDragged=true;}
                    if(this.m_LeftDragged){input.OrbitDelta=m.delta.ReadValue();}
                }
                if(m.leftButton.wasReleasedThisFrame&&this.m_LeftDown){this.m_LeftDown=false;if(!this.m_LeftDragged){this.HandleClick(position,true,ref input);}}
                if(!this.PointerOverUi){input.Scroll=Mathf.Sign(m.scroll.ReadValue().y)*(Mathf.Abs(m.scroll.ReadValue().y)>0?1:0);}
            }
            return input;
        }

        private static SolarBody? JumpKey(Keyboard k){
            if(k.digit1Key.wasPressedThisFrame||k.numpad1Key.wasPressedThisFrame){return SolarBody.Mercury;}
            if(k.digit2Key.wasPressedThisFrame||k.numpad2Key.wasPressedThisFrame){return SolarBody.Venus;}
            if(k.digit3Key.wasPressedThisFrame||k.numpad3Key.wasPressedThisFrame){return SolarBody.Earth;}
            if(k.digit4Key.wasPressedThisFrame||k.numpad4Key.wasPressedThisFrame){return SolarBody.Mars;}
            if(k.digit5Key.wasPressedThisFrame||k.numpad5Key.wasPressedThisFrame){return SolarBody.Jupiter;}
            if(k.digit6Key.wasPressedThisFrame||k.numpad6Key.wasPressedThisFrame){return SolarBody.Saturn;}
            if(k.digit7Key.wasPressedThisFrame||k.numpad7Key.wasPressedThisFrame){return SolarBody.Uranus;}
            if(k.digit8Key.wasPressedThisFrame||k.numpad8Key.wasPressedThisFrame){return SolarBody.Neptune;}
            if(k.digit9Key.wasPressedThisFrame||k.numpad9Key.wasPressedThisFrame){return SolarBody.Moon;}
            if(k.digit0Key.wasPressedThisFrame||k.numpad0Key.wasPressedThisFrame){return SolarBody.Sun;}
            return null;
        }

        /// <summary>起動時刻: 起動引数・URL クエリの solar-epoch、次に Scene の上書き値、どちらも無ければ現在の UTC。</summary>
        public static DateTime ResolveEpoch(string sceneOverride,string[] arguments,string url){
            string text=FindArgument(EpochArgument,arguments,url);
            if(string.IsNullOrEmpty(text)){text=sceneOverride;}
            if(!string.IsNullOrWhiteSpace(text)&&DateTime.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out DateTime parsed)){
                return DateTime.SpecifyKind(parsed,DateTimeKind.Utc);
            }
            return DateTime.UtcNow;
        }

        public static double ResolveTimeScale(double fallback,string[] arguments,string url){
            string text=FindArgument(TimeScaleArgument,arguments,url);
            if(!string.IsNullOrEmpty(text)&&double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double value)&&!double.IsNaN(value)&&!double.IsInfinity(value)){return value;}
            return fallback;
        }

        /// <summary>起動引数・URL クエリの <paramref name="prefix"/>（例 "solar-lang="）の値。無ければ null。</summary>
        public static string FindArgumentValue(string prefix,string[] arguments,string url)=>FindArgument(prefix,arguments,url);

        private static string FindArgument(string prefix,string[] arguments,string url){
            if(arguments!=null){
                foreach(string argument in arguments){
                    string trimmed=argument.TrimStart('-');
                    if(trimmed.StartsWith(prefix,StringComparison.Ordinal)){return trimmed.Substring(prefix.Length);}
                }
            }
            if(!string.IsNullOrEmpty(url)){
                int query=url.IndexOf('?');
                if(query>=0){
                    foreach(string pair in url.Substring(query+1).Split('&')){
                        if(pair.StartsWith(prefix,StringComparison.Ordinal)){return Uri.UnescapeDataString(pair.Substring(prefix.Length));}
                    }
                }
            }
            return null;
        }
    }
}
