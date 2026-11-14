using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Omni.Sequencer.Path;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicHierarchy.unity の進行役（"CosmicHierarchy Director"）。再生位置 u を時間で進め、時刻 T（J2000.0 からの秒）を場面ごとの倍率で進め、
    /// <see cref="CosmicHierarchyShot.Evaluate"/> の結果をカメラ・動くノード（太陽・地球・月）・軌道線の Logical Transform と shader の global へ書きます。
    /// 露出（Post Process の postExposure）と BGM もここで扱います（CosmicScale の部品は CosmicScaleDirector 専用のため）。
    /// 起動引数・URL クエリ: cosmic-u=&lt;再生位置&gt;、cosmic-autoplay=0、cosmic-epoch=&lt;ISO 8601 の UTC、または J2000 からの秒&gt;、cosmic-lang=ja|en、cosmic-music=0、
    /// cosmic-relativity=0（光速に近い旅の見え方を切って始める）。
    /// 光速に近い旅（既定で有効、R キーで切り替え）: 光行差・ドップラー効果・ビーミングを描き、外の時間は旅行者の時計（場面ごとの早送り）と移動距離 ÷ 光速から
    /// √(τ² + (Δx/c)²) で進めます（<see cref="CosmicRelativity"/>）。以前は偶数周だけでしたが、「後半（2 周目）をベースに前半（1 周目）の良い演出
    /// （時間の早送りで公転が動く）を入れる」（2026-10-05 のユーザー指示）で一本化しました。
    /// Edit Mode（Play していないとき）も、HUD と一緒に動きます（2026-10-06 のユーザーの指示。CosmicScale と同じ仕組み、<see cref="ICosmicEditModeAnimated"/>）:
    /// 再生位置は止めたまま Inspector のスライダーで選んだ段を写し（Scene には保存しない）、シェーダーの時間だけを Editor から進めます。
    /// 時刻は Scene を作ったときの時刻（<see cref="m_StarMapTime"/>）のままにし、通過天体は割り当てません（Scene に保存した天体の位置・枠を変えない）。
    /// 入力・起動引数・BGM・光速に近い旅の描き替え・露出は Play 中だけです。主カメラの姿勢は段を変えたときだけ書き、保存の前に開始位置へ戻します。
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(-100)]
    public sealed class CosmicHierarchyDirector:MonoBehaviour,ICosmicEditModeAnimated,ILogicalTimelineSink,ILogicalTimelinePreview{
        public const string EpochArgument="cosmic-epoch=";
        public const string RelativityArgument="cosmic-relativity=";
        /// <summary>
        /// 見た目の β を平滑化する時定数（実時間の秒）。場面の境目でカメラの速さと向きが不連続に変わるため。0.3 秒では往路から復路への折り返しで
        /// 色が赤から紫へ一気に変わり、同じ天体に見えなかった（2026-10-06 のユーザー指摘）。1.5 秒では β のベクトルが数秒かけて 0 を通って向きを変える。
        /// </summary>
        public const double BetaSmoothingSeconds=1.5;
        /// <summary>
        /// 診断用の起動引数 cosmic-sky=off（スカイボックスの淡い光を描かない）| sgra-off（いて座A* の近くの空を星の地図だけにする）。
        /// Player の受入で空の重さを切り分けるためのもので、既定では何も変えません。
        /// </summary>
        public const string SkyDebugArgument="cosmic-sky=";
        private static bool s_DebugSkyOff,s_DebugSgrAOff;
        /// <summary>WriteGlobals が書いた、カメラの位置（天の川の座標系、kpc）と天の川の中にいる重み。</summary>
        private static Vector3 s_SkyOrigin;
        private static float s_SkyWeight;
        /// <summary>自動再生の1場面あたりの秒数。</summary>
        public const double SegmentSeconds=14.0;
        /// <summary>始めの静止と、最後の場面で止まってから突入するまでの秒数(以前は終わりを 12 と定義しながら、進行では 4 を直接使っていた。動きは 4 秒のまま)。</summary>
        public const double OpeningHoldSeconds=4.0,EndingHoldSeconds=4.0;
        public const double TravelSpeed=1.2;
        /// <summary>再生の速さ（u/秒）を目標へ寄せる時定数（秒）。止まった所から動き出すとき・場面の秒数が変わるとき・シークバーで飛ぶときに、いきなり全速にしない。</summary>
        public const double PaceSmoothingSeconds=1.2;
        public const double TimeWrapSeconds=3600.0;
        /// <summary>ドラッグ 1 画素あたりの回転（度）。</summary>
        public const double DragDegreesPerPixel=0.15;

        private static readonly int StateId=Shader.PropertyToID("_CosmicState");
        private static readonly int TimeId=Shader.PropertyToID("_CosmicTime");
        private static readonly int KeyLightId=Shader.PropertyToID("_CosmicKeyLight");
        private static readonly int MilkyWayXId=Shader.PropertyToID("_CosmicHierarchyMilkyWayX");
        private static readonly int MilkyWayYId=Shader.PropertyToID("_CosmicHierarchyMilkyWayY");
        private static readonly int MilkyWayZId=Shader.PropertyToID("_CosmicHierarchyMilkyWayZ");
        private static readonly int SkyOriginId=Shader.PropertyToID("_CosmicHierarchySkyOrigin");
        private static readonly int SkyLightId=Shader.PropertyToID("_CosmicHierarchySkyLight");
        private static readonly int StarMapId=Shader.PropertyToID("_CosmicHierarchyStarMap");
        private static readonly int StarMapInfoId=Shader.PropertyToID("_CosmicHierarchyStarMapInfo");
        private static readonly int GalaxyRotationId=Shader.PropertyToID("_CosmicGalaxyRotation");
        private static readonly int GalaxySunId=Shader.PropertyToID("_CosmicGalaxySun");
        private static readonly int GalaxyCurveId=Shader.PropertyToID("_CosmicGalaxyCurve");
        /// <summary>いて座A* の星の地図を焼き直す時刻の差（秒、0.5 Myr）。差動回転で星が動いた分を、レンズと突入の場面へ入るときに反映します。</summary>
        public static readonly double StarMapRebakeSeconds=0.5*CosmicGalacticRotation.SecondsPerMyr;
        private static readonly int PointExposureId=Shader.PropertyToID("_CosmicPointExposure");
        private static readonly int PlungePositionId=Shader.PropertyToID("_CosmicPlungePosition");
        private static readonly int PlungeVelocityId=Shader.PropertyToID("_CosmicPlungeVelocity");
        private static readonly int PlungeRightId=Shader.PropertyToID("_CosmicPlungeRight");
        private static readonly int PlungeUpId=Shader.PropertyToID("_CosmicPlungeUp");
        private static readonly int PlungeForwardId=Shader.PropertyToID("_CosmicPlungeForward");
        private static readonly int PlungeDiskId=Shader.PropertyToID("_CosmicPlungeDisk");
        private static readonly int PlungeDiskXId=Shader.PropertyToID("_CosmicPlungeDiskX");
        private static readonly int PlungeParamsId=Shader.PropertyToID("_CosmicPlungeParams");
        private static readonly int RelativityBetaId=Shader.PropertyToID("_CosmicRelativityBeta");
        private static readonly int RelativityViewId=Shader.PropertyToID("_CosmicRelativityView");
        /// <summary>
        /// 突入の円盤（Rs）と内縁の温度（K、表示上の値）。以前は NASA SVS 14576 の橙色に合わせた 5,200 K・明るさ 0.5 で、茶色く暗かった。
        /// 「降着円盤は眩しいべき」（2026-10-05 のユーザー要望）で、内縁を白〜青白く、Bloom のしきい値を超える明るさにしました。
        /// </summary>
        public const float PlungeDiskInner=3,PlungeDiskOuter=12,PlungeDiskTemperature=10000;
        /// <summary>
        /// 円盤の明るさ（突入とレンズのブラックホールで同じ値、切り替えで明るさが跳ばないように）。2.5 では円盤の内側が露出の後で 1〜4 程度で、
        /// 白く飛んでいる銀河の中心（99.9% 点 3〜6、最大 70〜96）より暗かった。「どの BH の降着円盤も眩しい明るさに」（2026-10-05 のユーザー要望）で
        /// 4 倍にしました（luma: の測定で 99.9% 点 4〜6、銀河の中心に並ぶ。8 倍では円盤が白一色に飛んで筋の模様とドップラー効果の明暗が消えた）。
        /// </summary>
        public const float PlungeDiskBrightness=10f;
        /// <summary>突入の最初に通常の画面から切り替える半径の区間（Rs、実時間で約 2 秒）。</summary>
        public const double PlungeCrossfadeStart=150,PlungeCrossfadeEnd=100;
        /// <summary>
        /// 地平面の近くで、カメラを中心の向きから「進む向きの反対側」へ回す角度（度）と、その半径の区間（Rs）。
        /// r ≲ 2 では影（捕まる光）が中心から進む向きの側へ寄り、空と円盤の像は反対側に残ります（シェーダーと同じ判定を CPU で再現した全方位の地図で確認、
        /// 2026-10-03）。中心を向いたままだと最後は像が画面の端へ逃げ、進む向きへ回すと影の中を見て真っ黒になります（同日の撮影）。
        /// </summary>
        public const double PlungeTurnDegrees=40,PlungeTurnStart=2.5,PlungeTurnEnd=0.3;
        /// <summary>
        /// 突入で円盤に近づく区間の露出の下げ幅（EV）と、その半径の区間（Rs）。円盤が画面を覆うと白く飛ぶため。円盤の内縁（3 Rs）より内側では
        /// 下げ幅を戻し、地平面の付近からは上げます（残るのは暗い空と円盤の細い像だけ）。
        /// </summary>
        public const double PlungeExposureDrop=2.3,PlungeExposureStart=20,PlungeExposureEnd=6,PlungeExposureRecoverStart=2.5,PlungeExposureRecoverEnd=1.2,PlungeExposureInsideBoost=0.8;
        /// <summary>突入の最後に暗転する時間と、暗転したまま止まる時間（実時間の秒）。</summary>
        public const double PlungeFadeSeconds=1.5,PlungeBlackSeconds=3.0;

        [Tooltip("星雲・銀河・宇宙の網の3次元密度を起動時に焼く compute shader（CosmicVolumeBake、CosmicScale と共有）。")]
        [SerializeField]private ComputeShader m_VolumeBake;
        [Tooltip("通過天体の枠（恒星は型ごとの球、体積は CosmicFlybyModel.VolumeLooks の順）。再生ごとに確率で置いた天体を割り当てます。")]
        [SerializeField]private L.Transform[] m_FlybySlots=Array.Empty<L.Transform>();
        [Tooltip("通過する恒星のコロナの殻（恒星の型の順）と、恒星の直径に対する殻の直径の比。")]
        [SerializeField]private L.Transform[] m_FlybyCoronas=Array.Empty<L.Transform>();
        [SerializeField]private float[] m_FlybyCoronaRatios=Array.Empty<float>();
        [Tooltip("いて座A* から見たデータの星の地図（レンズの画面外と突入の背景、CosmicHierarchySkyShading.hlsl）。Scene の生成時に焼きます。")]
        [SerializeField]private Texture2D m_StarMap;
        [Tooltip("いて座A* の星の地図を実行時に焼き直すときの元（天の川と恒星の点群のメッシュ）と、Scene の地図を焼いた時刻（J2000 からの秒）。")]
        [SerializeField]private Mesh m_MilkyWayCloudMesh;
        [SerializeField]private Mesh m_StarCloudMesh;
        [SerializeField]private double m_StarMapTime;
        private Texture2D m_RuntimeStarMap;
        private double m_StarMapBakedTime;
        [SerializeField]private Material m_SkyBakeMaterial;
        private CosmicHierarchySkyAtlas m_SkyAtlas;
        [SerializeField]private L.Transform m_CameraPose;
        [SerializeField]private Camera m_Camera;
        [Tooltip("階層のノード（CosmicHierarchyCatalog の順）。親からの相対位置を書きます。")]
        [SerializeField]private L.Transform[] m_Nodes=Array.Empty<L.Transform>();
        [Tooltip("ノードの本体（向きを書く。無ければ null）。")]
        [SerializeField]private L.Transform[] m_Bodies=Array.Empty<L.Transform>();
        [Tooltip("軌道線（月・地球・太陽）。")]
        [SerializeField]private L.Transform[] m_OrbitLines=Array.Empty<L.Transform>();
        [SerializeField]private Volume m_PostProcess;
        [SerializeField]private AudioSource m_Music;
        [SerializeField]private GameObject m_Observer;
        [SerializeField]private double m_StartU;
        [SerializeField,Range(0f,1f)]private float m_MusicVolume=0.4f;
        [Tooltip("自動再生の Timeline(クリップの並びの正本。始めの静止 → 旅 → 終わりの静止 → 突入 → 暗転)。クリップを動かす・伸ばすと再生が変わる。無い・不正なら自動再生は進まない。")]
        [SerializeField]private UnityEngine.Timeline.TimelineAsset m_AutoplayTimeline;
        public UnityEngine.Timeline.TimelineAsset AutoplayTimeline{get=>this.m_AutoplayTimeline;set=>this.m_AutoplayTimeline=value;}
        private string m_TimelineError;
        // Edit Mode の Timeline ウィンドウのスクラブ: 始める前の u(プレビューを終えたら戻す)。
        private bool m_PreviewActive;
        private double m_PreviewU;

        private CosmicHierarchyModel m_Model;
        private CosmicHierarchyState m_State;
        private readonly Vector4[] m_GlobalState=new Vector4[CosmicScaleDirector.MaxBodies];
        private ColorAdjustments m_Adjustments;
        private double m_U,m_Seconds,m_SimulationTime,m_DragYaw,m_DragPitch;
        /// <summary>前後の場面への移動（←→）の速さ（u/秒、符号つき）。</summary>
        private double m_Pace;
        // Play 中の再生位置の正本(Timeline の時刻)。u と突入の τ はこの時刻から CosmicHierarchyTimeline で求める。天体の時刻 T は含めない。
        private LogicalTimelineClock m_Clock;
        private LogicalTimelineDriver m_Timeline;
        private int m_ClockLoops;
        /// <summary>旅の区間の時計の速さ(0〜1)。止まった所や移動の後から動き出すとき、いきなり全速にしない(以前の再生の速さの平滑化と同じ時定数)。</summary>
        private double m_TravelRamp=1;
        private CosmicHierarchyTimeline.Phase m_Phase;
        // Seek・SeekPlunge で指定した値を、時計が動くまでそのまま使う(表の補間の丸めで受入の撮影の位置をずらさない)。
        private double m_ExactSeconds=double.NaN,m_ExactU,m_ExactTau=double.NaN;
        private double? m_Target;
        private bool m_Playing=true,m_Started,m_MusicDisabled;
        /// <summary>
        /// Edit Mode の表示で初期化した（一時停止の状態）。Play へ入るときに Scene を読み直さない設定（Enter Play Mode Options）では Start が呼ばれ直さず、
        /// Edit Mode の一時停止のまま再生が動かなかった（2026-10-07 のユーザー指摘「再生ボタン押したら画面が動かなくなっている」）。Play の最初の Update で再生用に初期化し直します。
        /// </summary>
        private bool m_EditModeSession;

        public void Configure(L.Transform cameraPose,Camera camera,L.Transform[] nodes,L.Transform[] bodies,L.Transform[] orbitLines){
            this.m_CameraPose=cameraPose;this.m_Camera=camera;this.m_Nodes=nodes;this.m_Bodies=bodies;this.m_OrbitLines=orbitLines;
        }
        public void ConfigureVolumeBake(ComputeShader bake){this.m_VolumeBake=bake;}
        /// <summary>通過天体の枠（CosmicFlybyModel.SlotCount 個、恒星の型ごとの球のあとに体積を VolumeLooks の順）と、恒星のコロナの殻とその直径の比。</summary>
        public void ConfigureFlybys(L.Transform[] slots,L.Transform[] coronas,float[] coronaRatios){this.m_FlybySlots=slots;this.m_FlybyCoronas=coronas;this.m_FlybyCoronaRatios=coronaRatios;}
        public void ConfigureSky(Texture2D starMap){this.m_StarMap=starMap;}
        /// <summary>星の地図を実行時に焼き直す元のメッシュと、Scene の地図を焼いた時刻。</summary>
        public void ConfigureStarMapSources(Mesh milkyWay,Mesh stars,double bakedTime){this.m_MilkyWayCloudMesh=milkyWay;this.m_StarCloudMesh=stars;this.m_StarMapTime=bakedTime;}
        /// <summary>星の地図を焼き直した回数（診断用）。</summary>
        public int StarMapRebakes{get;private set;}
        /// <summary>淡い光の小さな地図を描く材質（CosmicHierarchySkyBake.shader）。無ければ視線を直接積分します。</summary>
        public void ConfigureSkyBake(Material bake){this.m_SkyBakeMaterial=bake;}
        /// <summary>淡い光の小さな地図（診断用。Play 中だけ）。</summary>
        public CosmicHierarchySkyAtlas SkyAtlas=>this.m_SkyAtlas;
        /// <summary>星の地図を global に結びます（Edit モードの見た目のため Scene Builder からも呼びます）。</summary>
        public static void ApplyStarMap(Texture2D map){
            Shader.SetGlobalTexture(StarMapId,map!=null?(Texture)map:Texture2D.blackTexture);
            Shader.SetGlobalVector(StarMapInfoId,new Vector4(map!=null?map.height:1,1,map!=null?1:0,0));
        }
        public void ConfigurePresentation(Volume postProcess,AudioSource music,GameObject observer){this.m_PostProcess=postProcess;this.m_Music=music;this.m_Observer=observer;}

        public bool Started=>this.m_Started;
        public bool Playing{get=>this.m_Playing;set=>this.m_Playing=value;}
        public double U=>this.m_U;
        /// <summary>Play 中の Timeline の時刻(秒、1周の中)。Timeline が無い(Edit Mode)ときは NaN。</summary>
        public double TimelineSeconds=>this.m_Clock!=null?this.m_Clock.Seconds:double.NaN;
        /// <summary>Play の開始位置（Scene に保存する値）。Edit Mode の保存の前に、主カメラをこの位置の姿勢へ戻します。</summary>
        public double StartU=>this.m_StartU;
        /// <summary>再生位置の上限（最後の場面）。</summary>
        public double MaxU=>CosmicHierarchyShot.MaxU;
        /// <summary>再生位置 u の場面の名前（シークバーの目盛りの名前のうち、u 以前で最後のもの。Edit Mode の Inspector の表示）。</summary>
        public string EditModeStageName(double u){
            string id=CosmicHierarchySeekBar.Majors[0].id;
            foreach((int key,string name) in CosmicHierarchySeekBar.Majors){if(key<=Math.Floor(u+1e-6)){id=name;}}
            return CosmicHierarchyStrings.Get(id);
        }
        public double SimulationTime=>this.m_SimulationTime;
        public CosmicHierarchyModel Model=>this.m_Model;
        public CosmicHierarchyState State=>this.m_State;
        public Camera RenderCamera=>this.m_Camera;
        public GameObject Observer=>this.m_Observer;
        public bool UiHidden{get;set;}
        public bool TechVisible{get;set;}
        public bool MusicMuted{get;set;}
        public bool AnyInputSeen{get;private set;}
        public bool InputSuppressed{get;set;}
        /// <summary>1 フレームで進めるゲームの時間（秒）。0 なら実時間。録画（CosmicHierarchyRecorder）が実時間によらず 1/60 秒ずつ進めるのに使います。</summary>
        public static double FixedFrameSeconds;
        public event Action LanguageToggleRequested;
        /// <summary>今の再生位置で重力レンズの描画が要るか（CosmicLensPass が読む）。</summary>
        public static bool LensActive{get;private set;}
        /// <summary>突入の場面（全画面の光線追跡）を描くか（CosmicLensPass が読む）。</summary>
        public static bool PlungeActive{get;private set;}
        /// <summary>光速に近い旅の描き替え（光行差・ドップラー効果）を描くか（CosmicLensPass が読む）。</summary>
        public static bool RelativityActive{get;private set;}

        /// <summary>今の周回（1 から、突入の後に最初へ戻るたびに増える。録画の周回数に使う）。</summary>
        public int Lap=>this.m_Lap;
        /// <summary>光速に近い旅の見え方が有効か（既定で有効。R キーと起動引数 cosmic-relativity=0 で切り替える）。</summary>
        public bool RelativityEnabled{
            get=>this.m_RelativityEnabled;
            set{if(this.m_RelativityEnabled!=value){this.m_RelativityEnabled=value;this.ResetMotion();}}
        }
        /// <summary>マウスが画面の UI（シークバー）の上にあるか、UI をドラッグ中か。HUD が書き、視点のドラッグ回転を止めます。</summary>
        public bool PointerOnUi{get;set;}
        /// <summary>この周の旅で、外の宇宙で過ぎた時間と旅行者の時計（場面の倍率で早送りした時間、秒）。</summary>
        public double LapOutsideSeconds=>this.m_LapOutsideSeconds;
        public double LapProperSeconds=>this.m_LapProperSeconds;
        /// <summary>今の固有速度 w（m/s、直前のフレームの変位 ÷ 実時間）。</summary>
        public double ProperSpeed=>this.m_ProperSpeed;
        /// <summary>描き替えに使っている β（カメラの系、画角の上限で下げた後）と、平滑化した見た目の β の大きさ（上限で下げる前）。</summary>
        public CosmicVector AppliedBeta=>this.m_AppliedBeta;
        public double DisplayBeta=>this.m_BetaWorld.Length;
        /// <summary>画面の中心（見る向き）のドップラー因子。</summary>
        public double CenterDoppler=>CosmicRelativity.Doppler(new CosmicVector(0,0,1),this.m_AppliedBeta);
        /// <summary>静止系で描いている画面の縦の半画角の tan（描き替えが無効なら元の画角）。</summary>
        public double RestTanHalf=>this.m_RestTanHalf;
        private int m_Lap=1;
        private bool m_RelativityEnabled=true;
        private double m_LapOutsideSeconds,m_LapProperSeconds,m_ProperSpeed,m_StepLength,m_RestTanHalf=Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360);
        private CosmicVector m_BetaWorld,m_AppliedBeta;
        private L.Vector3 m_PreviousCamera;
        private bool m_PreviousValid,m_BetaPinned;
        private double m_PreviousU;
        /// <summary>経路の動きを測るための作業用の状態（前のフレームの u を今の時刻で評価する）。</summary>
        private CosmicHierarchyState m_PathScratch;
        /// <summary>突入中か、固有時（Rs/c）、今の状態、終わりまでの固有時（秒）。</summary>
        public bool Plunging=>this.m_Plunging;
        public double PlungeTau=>this.m_PlungeTau;
        public CosmicPlungeSample PlungeSample{get;private set;}
        public double PlungeRemainingSeconds=>(CosmicPlungeTrajectory.Default.Duration-this.m_PlungeTau)*RsOverC;
        public double PlungeHorizonSeconds=>(CosmicPlungeTrajectory.Default.HorizonTau-this.m_PlungeTau)*RsOverC;
        /// <summary>いて座A* の Rs/c（秒）。</summary>
        public static double RsOverC=>CosmicHierarchyCatalog.Find("SgrA").Radius/299792458.0;
        private bool m_Plunging;
        private double m_PlungeTau;
        private CosmicVector m_PlungeRadial,m_PlungeTangent,m_PlungeOrbitNormal,m_PlungeUp;
        /// <summary>検算の表示（無限遠へ出る光は白、捕まる光は黒、円盤なし）。自動化の影の大きさの照合だけが使います。</summary>
        public bool PlungeDiagnostic{get;set;}
        /// <summary>最後に書いた突入のカメラ（Rs 単位の位置、雨粒の系に対する速度、右・上・前）。</summary>
        private CosmicVector m_PlungePosition,m_PlungeBeta,m_PlungeRight,m_PlungeUpAxis,m_PlungeForward;

        private void Start(){
            if(!Application.isPlaying){this.EnsureEditMode();return;}
            this.m_Model=CosmicHierarchyModel.Default;
            this.m_State=new CosmicHierarchyState();
            string skyDebug=CosmicScaleDirector.FindArgument(SkyDebugArgument,Environment.GetCommandLineArgs(),Application.absoluteURL);
            s_DebugSkyOff=skyDebug=="off";s_DebugSgrAOff=skyDebug=="sgra-off";
            string[] arguments=Environment.GetCommandLineArgs();
            string start=CosmicScaleDirector.FindArgument(CosmicScaleDirector.StartArgument,arguments,Application.absoluteURL);
            this.m_U=start!=null&&double.TryParse(start,NumberStyles.Float,CultureInfo.InvariantCulture,out double u)?u:this.m_StartU;
            if(CosmicScaleDirector.FindArgument(CosmicScaleDirector.AutoplayArgument,arguments,Application.absoluteURL)=="0"){this.m_Playing=false;}
            this.m_SimulationTime=ParseEpoch(CosmicScaleDirector.FindArgument(EpochArgument,arguments,Application.absoluteURL),DateTime.UtcNow);
            string seed=CosmicScaleDirector.FindArgument(FlybySeedArgument,arguments,Application.absoluteURL);
            if(seed!=null&&int.TryParse(seed,NumberStyles.Integer,CultureInfo.InvariantCulture,out int fixedSeed)){this.m_FixedFlybySeed=fixedSeed;}
            this.RegenerateFlybys(this.m_FixedFlybySeed??Environment.TickCount);
            if(CosmicScaleDirector.FindArgument(RelativityArgument,arguments,Application.absoluteURL)=="0"){this.m_RelativityEnabled=false;}
            this.m_MusicDisabled=CosmicScaleMusic.IsDisabledByArguments(arguments,Application.absoluteURL);
            if(this.m_Music!=null){this.m_Music.loop=true;this.m_Music.playOnAwake=false;this.m_Music.spatialBlend=0;this.m_Music.volume=this.m_MusicVolume;}
            this.m_Started=true;
            ApplyStarMap(this.m_StarMap);
            this.m_StarMapBakedTime=this.m_StarMapTime;
            this.WriteStaticNodes();
            // 最初(u = 0)から始めるときは始めの静止から、途中から始めるときはその位置から(速さ 0 から)動き出す。
            this.EnsureTimeline();
            if(this.m_U<=0){this.m_Clock?.Seek(0);this.m_TravelRamp=1;}
            else{this.m_U=Math.Min(this.m_U,CosmicHierarchyShot.MaxU);this.SeekClock(CosmicHierarchyTimeline.SecondsAtU(this.m_U),this.m_U,double.NaN);this.m_TravelRamp=0;}
            this.Present();
            // いて座A* の空は位置が固定なので 1 回だけ描く（天の川の座標の軸の global は Apply が書いた）。
            if(this.m_SkyBakeMaterial!=null&&!s_DebugSgrAOff){
                this.m_SkyAtlas=new CosmicHierarchySkyAtlas(this.m_SkyBakeMaterial);
                this.m_SkyAtlas.BakeSgrA((float)CosmicMilkyWayLight.ArmAngle);
            }
        }

        private void OnDisable(){
            LensActive=false;PlungeActive=false;RelativityActive=false;
            // 淡い光の C# 側の腕と棒の角度（静的）を J2000 へ戻します（Play の後の Edit モードとテストへ残さない）。
            CosmicMilkyWayLight.ArmAngle=0;CosmicMilkyWayLight.BarAngle=0;
        }

        private void OnDestroy(){
            if(this.m_SkyAtlas!=null){this.m_SkyAtlas.Release();this.m_SkyAtlas=null;}
            if(this.m_RuntimeStarMap!=null){
                if(Application.isPlaying){Destroy(this.m_RuntimeStarMap);}else{DestroyImmediate(this.m_RuntimeStarMap);}
                this.m_RuntimeStarMap=null;
            }
        }

        /// <summary>
        /// Edit Mode の状態を用意します（初回は開始位置 <see cref="m_StartU"/>、時刻は Scene を作ったときの時刻）。主カメラが無いなど写せないときは false。
        /// ドメインの再読み込みでは状態が失われるので、そのたびに作り直します。
        /// </summary>
        private bool EnsureEditMode(){
            if(this.m_CameraPose==null||this.m_Camera==null){return false;}
            if(this.m_State==null||!this.m_Started){
                this.m_Model=CosmicHierarchyModel.Default;
                this.m_State=new CosmicHierarchyState();
                this.m_U=Math.Clamp(this.m_StartU,0,CosmicHierarchyShot.MaxU);
                this.m_SimulationTime=this.m_StarMapTime;
                this.m_Playing=false;
                this.m_Started=true;this.m_EditModeSession=true;
                ApplyStarMap(this.m_StarMap);
                this.Apply();
            }
            return true;
        }

        /// <summary>
        /// Edit Mode で写す段（再生位置 u）を変えます（Inspector のスライダー）。主カメラの姿勢を書くので Scene は変更扱いになりますが、
        /// 保存の前に開始位置へ戻します（<see cref="RestoreSavedPose"/>）。Play 中は何もしません。
        /// </summary>
        public void SetEditModeU(double u){
            if(Application.isPlaying||!this.EnsureEditMode()){return;}
            u=Math.Clamp(u,0,CosmicHierarchyShot.MaxU);
            if(u==this.m_U){return;}
            this.m_U=u;
            this.Apply();
        }

        /// <summary>Edit Mode のシェーダーの時間を進めます（Editor が前面にある間、CosmicEditModeAnimation が呼ぶ）。Play 中は何もしません。</summary>
        public void AdvanceEditModeTime(double seconds){
            if(Application.isPlaying){return;}
            this.m_Seconds=(this.m_Seconds+Math.Clamp(seconds,0,0.1))%TimeWrapSeconds;
        }

        /// <summary>主カメラの姿勢を開始位置の値へ戻します（Edit Mode の Scene の保存の前。Scene に保存する値を Play の開始と同じにする）。</summary>
        public void RestoreSavedPose(){
            if(Application.isPlaying||!this.EnsureEditMode()){return;}
            double start=Math.Clamp(this.m_StartU,0,CosmicHierarchyShot.MaxU);
            if(start==this.m_U){return;}
            this.m_U=start;
            this.Apply();
        }

        /// <summary>開始時刻（J2000.0 からの秒）。ISO 8601 の UTC か秒の数値。読めなければ <paramref name="fallback"/>。</summary>
        public static double ParseEpoch(string text,DateTime fallback){
            if(!string.IsNullOrEmpty(text)){
                if(double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)){return seconds;}
                if(DateTime.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out DateTime utc)){return CosmicOrbit.SecondsSinceJ2000(utc);}
            }
            return CosmicOrbit.SecondsSinceJ2000(fallback);
        }

        private void Update(){
            if(!Application.isPlaying){
                // Edit Mode: 姿勢は段を変えたときだけ書き、毎回は shader の global（時間など。Scene に保存されない値）だけを書きます。
                if(!this.EnsureEditMode()){return;}
                WriteGlobals(this.m_Model,this.m_State,this.m_Seconds,this.m_GlobalState);
                return;
            }
            // ドメインの読み直しの後に Edit Mode の Update が一度も回らないまま Play へ入ると、m_Started も false のままで、Start も呼ばれない（同じ理由）。
            if(this.m_EditModeSession||!this.m_Started){this.m_EditModeSession=false;this.m_Playing=true;this.Start();}
            if(!this.m_Started){return;}
            this.EnsureTimeline();
            double dt=FixedFrameSeconds>0?FixedFrameSeconds:Math.Min(Time.unscaledDeltaTime,0.1);
            this.m_Seconds=(this.m_Seconds+dt)%TimeWrapSeconds;
            if(!this.InputSuppressed){this.ReadInput();}
            this.Advance(dt);
            // 天体の時刻 T は Timeline に入れず、今までどおり毎フレーム積み上げる(Seek でも変えない)。
            if((this.m_Playing||this.m_Target.HasValue)&&!this.m_Plunging){
                if(this.RelativityEnabled){
                    // 光速に近い旅: 旅行者の時計は場面の倍率で早送り（τ、止まった場面でも公転が動く）、外の時間は √(τ² + (Δx / c)²)
                    // （Δx は直前のフレームのカメラの変位。速く動く場面では距離 ÷ 光速の分だけ進む）。
                    double proper=this.m_State.TimeRate*dt;
                    double outside=CosmicRelativity.OutsideSeconds(proper,this.m_StepLength);
                    this.m_SimulationTime+=outside;this.m_LapOutsideSeconds+=outside;this.m_LapProperSeconds+=proper;
                }else{
                    this.m_SimulationTime+=this.m_State.TimeRate*dt;
                }
            }
            this.Present();
            this.MeasureMotion(dt);
            this.ApplyRelativity();
            this.UpdateMusic();
        }

        /// <summary>
        /// Play 中の Timeline を用意する(CosmicScale と同じ作り)。クリップの並びの正本は保存した Timeline のアセット(<see cref="m_AutoplayTimeline"/>)。
        /// 時刻は <see cref="LogicalTimelineClock"/> が持ち、Scene の PlayableDirector(手動更新)がその時刻の有効なクリップ
        /// (始めの静止・旅・終わりの静止・突入・暗転)を渡す。アセットが無い・不正なら自動再生は進まない(エラーを 1 回出す)。
        /// </summary>
        private void EnsureTimeline(){
            if(this.m_Clock!=null&&this.m_Timeline!=null&&this.m_Timeline.Director!=null)return;
            var driver=CosmicTimelineAsset.Use(this,this.m_AutoplayTimeline,CosmicHierarchyTimeline.TryUse,"CosmicHierarchy",ref this.m_TimelineError);
            if(driver==null){this.m_Timeline=null;this.m_Clock=null;return;}
            double seconds=this.m_Clock!=null?this.m_Clock.Seconds:CosmicHierarchyTimeline.SecondsAtU(this.m_U);
            this.m_Clock=new LogicalTimelineClock(CosmicHierarchyTimeline.Duration,LogicalTimelineWrap.Loop){Playing=this.m_Playing};
            this.m_Clock.Seek(seconds);this.m_ClockLoops=this.m_Clock.Loops;
            this.m_Timeline=driver;
        }

        /// <summary>時計の今の時刻を Timeline で評価し、受け取った u・τ で書く(Play 中)。Timeline が無ければ今の値で書く。</summary>
        private void Present(){
            if(this.m_Timeline==null||this.m_Clock==null){this.Apply();return;}
            this.m_Timeline.Evaluate(this.m_Clock);
        }

        /// <summary>時計を移す。exactU・exactTau は、時計が次に動くまでそのまま使う値(NaN なら表から求める)。</summary>
        private void SeekClock(double seconds,double exactU,double exactTau){
            if(this.m_Clock==null){return;}
            this.m_Clock.Seek(seconds);
            this.m_ExactSeconds=this.m_Clock.Seconds;this.m_ExactU=exactU;this.m_ExactTau=exactTau;
        }

        void ILogicalTimelineSink.Present(in LogicalTimelineSample sample){
            if(!CosmicHierarchyTimeline.TryPhase(sample.ClipId,out CosmicHierarchyTimeline.Phase phase)){Debug.LogError("[CosmicHierarchy] unknown timeline clip: "+sample.ClipId);return;}
            if(!Application.isPlaying){
                // Edit Mode(Timeline ウィンドウのスクラブ): 始める前の u を覚え、プレビューを終えたら戻す(EndPreview)。
                // 突入(全画面の光線追跡)は Play 中だけなので、突入と暗転は最後の場面(u = MaxU)で見せる。
                if(!this.EnsureEditMode()){return;}
                if(!this.m_PreviewActive){this.m_PreviewActive=true;this.m_PreviewU=this.m_U;}
                this.m_Phase=phase;
                this.m_U=phase==CosmicHierarchyTimeline.Phase.Opening?0:phase==CosmicHierarchyTimeline.Phase.Travel?CosmicHierarchyTimeline.TravelU(sample.ClipSeconds):CosmicHierarchyShot.MaxU;
                this.Apply();
                return;
            }
            bool exact=this.m_Clock!=null&&this.m_Clock.Seconds==this.m_ExactSeconds;
            this.m_Phase=phase;
            switch(phase){
                case CosmicHierarchyTimeline.Phase.Opening:this.m_U=0;this.m_Plunging=false;break;
                case CosmicHierarchyTimeline.Phase.Travel:
                    this.m_U=exact&&!double.IsNaN(this.m_ExactU)?this.m_ExactU:CosmicHierarchyTimeline.TravelU(sample.ClipSeconds);this.m_Plunging=false;break;
                case CosmicHierarchyTimeline.Phase.Hold:this.m_U=CosmicHierarchyShot.MaxU;this.m_Plunging=false;break;
                case CosmicHierarchyTimeline.Phase.Plunge:
                    this.m_U=CosmicHierarchyShot.MaxU;
                    // 最後の場面のカメラから測地線を決める(以前は終わりの静止の後に BeginPlunge を呼んでいた)。
                    if(!this.m_Plunging){this.BeginPlunge();this.ResetMotion();}
                    this.m_PlungeTau=exact&&!double.IsNaN(this.m_ExactTau)?this.m_ExactTau:CosmicHierarchyTimeline.PlungeTau(sample.ClipSeconds);
                    break;
                default:
                    this.m_U=CosmicHierarchyShot.MaxU;
                    if(!this.m_Plunging){this.BeginPlunge();this.ResetMotion();}
                    this.m_PlungeTau=CosmicPlungeTrajectory.Default.Duration;break;
            }
            this.Apply();
        }
        void ILogicalTimelineSink.PresentNone(double sequenceSeconds){}

        /// <summary>スクラブで書き換える部品(主カメラの姿勢と画角、階層のノード・本体・軌道線)を登録する。プレビューを終えると Timeline が元へ戻す。</summary>
        void ILogicalTimelinePreview.GatherPreviewProperties(PlayableDirector director,UnityEngine.Timeline.IPropertyCollector driver){
            LogicalTimelinePreview.AddLogicalTransform(driver,this.m_CameraPose);
            if(this.m_Camera!=null){driver.AddFromComponent(this.m_Camera.gameObject,this.m_Camera);}
            CosmicTimelineAsset.AddAll(driver,this.m_Nodes);
            CosmicTimelineAsset.AddAll(driver,this.m_Bodies);
            CosmicTimelineAsset.AddAll(driver,this.m_OrbitLines);
        }
        /// <summary>プレビューを終えたとき: u(Scene に無い値)を始める前へ戻して書き直す。</summary>
        void ILogicalTimelinePreview.EndPreview(){
            if(!this.m_PreviewActive){return;}
            this.m_PreviewActive=false;
            this.m_U=this.m_PreviewU;
            this.Apply();
        }

        /// <summary>再生位置を直接設定します（自動化・受入・シークバー）。天体の時刻 T は変えません。</summary>
        public void Seek(double u){
            this.m_U=Math.Clamp(u,0,CosmicHierarchyShot.MaxU);this.m_Target=null;this.m_Plunging=false;this.ResetMotion();
            this.SeekClock(CosmicHierarchyTimeline.SecondsAtU(this.m_U),this.m_U,double.NaN);
            this.Present();
        }
        /// <summary>突入の固有時（Rs/c）へ直接移ります（自動化・受入）。最後の場面から始めた状態で、その固有時の位置に置きます。</summary>
        public void SeekPlunge(double tau){
            this.m_U=CosmicHierarchyShot.MaxU;this.m_Target=null;
            this.BeginPlunge();this.ResetMotion();
            this.m_PlungeTau=Math.Clamp(tau,0,CosmicPlungeTrajectory.Default.Duration);
            this.SeekClock(CosmicHierarchyTimeline.SecondsAtTau(this.m_PlungeTau),double.NaN,this.m_PlungeTau);
            this.Present();
        }
        /// <summary>時刻（J2000.0 からの秒）を直接設定します（自動化・受入の再現のため）。</summary>
        public void SetSimulationTime(double seconds){this.m_SimulationTime=seconds;this.Apply();}
        public void TravelTo(double u){this.m_Target=Math.Clamp(u,0,CosmicHierarchyShot.MaxU);}
        /// <summary>最初から再生します。<paramref name="nextLap"/> なら次の周回へ（突入の後）、そうでなければ周回を 1 へ戻します（Home キー）。</summary>
        public void Restart(bool nextLap=false){
            this.m_U=0;this.m_Target=null;this.m_Playing=true;this.m_DragYaw=0;this.m_DragPitch=0;this.m_Plunging=false;
            // 始めの静止から。旅は表の速さ(静止からの立ち上がりを含む)で進むので、速さの立ち上がりは重ねない。
            this.SeekClock(0,double.NaN,double.NaN);this.m_TravelRamp=1;
            this.m_Lap=nextLap?this.m_Lap+1:1;
            this.m_LapOutsideSeconds=0;this.m_LapProperSeconds=0;
            this.ResetMotion();
            // 通過天体は再生のたびに引き直します（種を固定したときは同じ）。
            this.RegenerateFlybys(this.m_FixedFlybySeed??unchecked(this.FlybySeed*1103515245+12345));
        }
        public void SetDrag(double yaw,double pitch){this.m_DragYaw=yaw;this.m_DragPitch=Math.Clamp(pitch,-80,80);this.Apply();}
        public double DragYaw=>this.m_DragYaw;
        public double DragPitch=>this.m_DragPitch;

        /// <summary>
        /// 再生位置を進めます。前後の場面への移動(←→、時刻の操作)は u を動かして時計をその時刻へ移し、
        /// それ以外は自動再生として時計を進めます(静止・突入・暗転・最初へ戻るは Timeline のクリップと時計のループ)。
        /// </summary>
        private void Advance(double dt){
            double blend=1-Math.Exp(-dt/PaceSmoothingSeconds);
            if(this.m_Target.HasValue){
                double delta=this.m_Target.Value-this.m_U;
                // 目標の速さは近づくほど下げ（ease out）、今の速さはそこへ時定数で寄せる（ease in）。
                double want=Math.Sign(delta)*TravelSpeed*Math.Max(0.25,Math.Min(1,Math.Abs(delta)));
                this.m_Pace+=(want-this.m_Pace)*blend;
                if(this.m_Pace*delta<=0){this.m_Pace=Math.Sign(delta)*TravelSpeed*0.05;}
                double step=this.m_Pace*dt;
                if(Math.Abs(delta)<=Math.Abs(step)){this.m_U=this.m_Target.Value;this.m_Target=null;this.m_Pace=0;this.m_TravelRamp=0;}
                else{this.m_U+=step;}
                this.m_Plunging=false;
                this.SeekClock(CosmicHierarchyTimeline.SecondsAtU(this.m_U),this.m_U,double.NaN);
                return;
            }
            if(this.m_Clock==null){return;}
            this.m_Clock.Playing=this.m_Playing;
            if(!this.m_Playing){this.m_TravelRamp=0;return;}
            // 旅の区間だけ、止まった所から速さを時定数で立ち上げる(静止・突入・暗転は実時間のまま)。
            bool travel=this.m_Phase==CosmicHierarchyTimeline.Phase.Travel;
            if(travel){this.m_TravelRamp+=(1-this.m_TravelRamp)*blend;}
            this.m_Clock.Speed=travel?this.m_TravelRamp:1;
            this.m_Clock.Advance(dt);
            // 暗転の後は最初へ戻り、次の周回にする(以前の突入の後の Restart(true) と同じ)。
            if(this.m_Clock.Loops!=this.m_ClockLoops){this.m_ClockLoops=this.m_Clock.Loops;this.Restart(true);}
        }

        private void ReadInput(){
            Keyboard k=Keyboard.current;Mouse m=Mouse.current;
            if(k!=null){
                if(k.spaceKey.wasPressedThisFrame){this.m_Playing=!this.m_Playing;}
                if(k.rightArrowKey.wasPressedThisFrame){
                    if(this.m_U>=CosmicHierarchyShot.MaxU-1e-6&&!this.m_Plunging){this.SeekPlunge(0);}
                    else{this.m_Plunging=false;this.TravelTo(Math.Floor(this.m_U+0.5)+1);}
                }
                if(k.leftArrowKey.wasPressedThisFrame){this.m_Plunging=false;this.TravelTo(Math.Ceiling(this.m_U-0.5)-1);}
                if(k.homeKey.wasPressedThisFrame){this.Restart();}
                if(k.hKey.wasPressedThisFrame){this.UiHidden=!this.UiHidden;}
                if(k.rKey.wasPressedThisFrame){this.RelativityEnabled=!this.RelativityEnabled;}
                if(k.f3Key.wasPressedThisFrame){this.TechVisible=!this.TechVisible;}
                if(k.lKey.wasPressedThisFrame){this.LanguageToggleRequested?.Invoke();}
                if(k.oKey.wasPressedThisFrame&&this.m_Observer!=null){this.m_Observer.SetActive(!this.m_Observer.activeSelf);}
                if(k.mKey.wasPressedThisFrame){this.MusicMuted=!this.MusicMuted;}
                if(k.anyKey.wasPressedThisFrame){this.AnyInputSeen=true;}
            }
            if(m==null){return;}
            float wheel=m.scroll.ReadValue().y;
            if(m.leftButton.wasPressedThisFrame||m.rightButton.wasPressedThisFrame||Math.Abs(wheel)>0.01f){this.AnyInputSeen=true;}
            if(Math.Abs(wheel)>0.01f){
                // ホイール 1 段（120）で 0.1 場面。前（上）へ回すと近づく。
                this.m_Playing=false;this.m_Target=null;this.m_Plunging=false;
                this.m_U=Math.Clamp(this.m_U-wheel/120.0*0.1,0,CosmicHierarchyShot.MaxU);
                this.SeekClock(CosmicHierarchyTimeline.SecondsAtU(this.m_U),this.m_U,double.NaN);
                // ホイールは場面を跳ぶ操作なので、旅の速さには数えません。
                this.ResetMotion();
            }
            if(m.leftButton.isPressed&&!this.PointerOnUi){
                // 左ドラッグで注視点のまわりに視点を回します（台本の向きに足すずれ。Home で戻ります。シークバーの上では回しません）。
                Vector2 delta=m.delta.ReadValue();
                if(delta.sqrMagnitude>0){
                    this.m_DragYaw+=delta.x*DragDegreesPerPixel;
                    this.m_DragPitch=Math.Clamp(this.m_DragPitch-delta.y*DragDegreesPerPixel,-80,80);
                }
            }
        }

        /// <summary>カメラ・動くノード・軌道線の Logical 姿勢と shader の global を、今の u・T で書きます。</summary>
        public void Apply(){
            if(this.m_State==null){return;}
            CosmicHierarchyShot.Evaluate(this.m_Model,this.m_U,this.m_SimulationTime,this.m_DragYaw,this.m_DragPitch,this.m_State);
            double t=this.m_SimulationTime;
            foreach(string id in new[]{"Sun","Earth","Moon"}){
                int i=CosmicHierarchyCatalog.IndexOf(id);
                L.Transform node=Get(this.m_Nodes,i);
                if(node!=null){node.LocalPosition=CosmicMath.Vector(this.m_Model.LocalPosition(i,t));node.SyncUnityTransform();}
                L.Transform body=Get(this.m_Bodies,i);
                if(body!=null){body.LocalRotation=this.m_Model.Rotation(i,t).ToLogical();body.SyncUnityTransform();}
            }
            // 天の川の体積は、腕のパターン速度で剛体回転します（体積の腕は密度波の模様。星の点は差動回転、CosmicPointCloudShading.hlsl）。
            int milkyWay=CosmicHierarchyCatalog.IndexOf("MilkyWay");
            L.Transform milkyWayBody=Get(this.m_Bodies,milkyWay);
            if(milkyWayBody!=null){
                milkyWayBody.LocalRotation=this.m_Model.MilkyWayBodyRotation(CosmicGalacticRotation.ArmAngle(t,this.m_Model.GalacticRotationSign)).ToLogical();
                milkyWayBody.SyncUnityTransform();
            }
            for(int line=0;line<CosmicHierarchyModel.OrbitLineCount;line++){
                L.Transform pose=Get(this.m_OrbitLines,line);
                if(pose==null){continue;}
                WriteOrbitLine(pose,this.m_Model.OrbitLine(line,t));
            }
            if(this.m_Plunging){this.ApplyPlunge();}
            // 通過天体は Play のたびに引き直すので、Edit Mode では割り当てません（Scene に保存した枠を変えない）。
            if(Application.isPlaying){this.UpdateFlybys();}
            PlungeActive=this.m_Plunging;
            if(this.m_CameraPose!=null){
                this.m_CameraPose.LocalPosition=this.m_State.CameraPosition;
                this.m_CameraPose.LocalRotation=this.m_State.CameraRotation.ToLogical();
                this.m_CameraPose.SyncUnityTransform();
            }
            LensActive=this.m_State.LensActive;
            // 焼いた体積（CosmicVolumeAtlas）。作成済みなら global を結び直すだけです。焼けない環境では解析的な経路になります。
            CosmicVolumeAtlas.EnsureBaked(this.m_VolumeBake);
            WriteGlobals(this.m_Model,this.m_State,this.m_Seconds,this.m_GlobalState);
            this.ApplyRelativity();
            // カメラの位置から見た淡い光の地図（天の川の外では使わないので描かない。動いたか腕が回ったときだけ描き直す）。
            float armAngle=(float)CosmicMilkyWayLight.ArmAngle;
            if(this.m_SkyAtlas!=null&&s_SkyWeight>0.001f){this.m_SkyAtlas.Update(s_SkyOrigin,armAngle);}
            // いて座A* の空（淡い光の地図と星の地図）は、レンズと突入の場面で、腕が回ったか星が動いていれば描き直します。
            if(Application.isPlaying&&(this.m_State.LensActive||this.m_Plunging)){
                if(this.m_SkyAtlas!=null&&!s_DebugSgrAOff&&CosmicHierarchySkyAtlas.AngleDifference(armAngle,this.m_SkyAtlas.SgrAAngle)>CosmicHierarchySkyAtlas.AngleTolerance){this.m_SkyAtlas.BakeSgrA(armAngle);}
                if(Math.Abs(this.m_SimulationTime-this.m_StarMapBakedTime)>StarMapRebakeSeconds&&this.m_MilkyWayCloudMesh!=null&&this.m_MilkyWayCloudMesh.isReadable){
                    this.m_RuntimeStarMap=CosmicHierarchyStarMap.Bake(this.m_Model,this.m_SimulationTime,this.m_MilkyWayCloudMesh,this.m_StarCloudMesh,this.m_RuntimeStarMap,out _,out _);
                    ApplyStarMap(this.m_RuntimeStarMap);
                    this.m_StarMapBakedTime=this.m_SimulationTime;
                    this.StarMapRebakes++;
                }
            }
            this.ApplyExposure();
        }

        /// <summary>通過天体の種を固定する起動引数（例: cosmic-flyby-seed=42）。無ければ再生のたびに変わります。</summary>
        public const string FlybySeedArgument="cosmic-flyby-seed=";
        /// <summary>今の通過天体の種と一覧（U の順）。</summary>
        public int FlybySeed{get;private set;}
        public IReadOnlyList<CosmicFlybyEvent> Flybys=>this.m_Flybys;
        /// <summary>今の画面で目に留まる通過天体（明るい・大きい順、HUD のラベル）。</summary>
        public IReadOnlyList<CosmicFlybyView> VisibleFlybys=>this.m_VisibleFlybys;
        private List<CosmicFlybyEvent> m_Flybys=new List<CosmicFlybyEvent>();
        private readonly List<CosmicFlybyView> m_VisibleFlybys=new List<CosmicFlybyView>();
        private List<CosmicFlybyModel.PathStepInfo> m_FlybyPath;
        private L.Vector3[] m_FlybyWorld;
        private int? m_FixedFlybySeed;
        private int[] m_SlotEvent=Array.Empty<int>();
        private double[] m_SlotScore=Array.Empty<double>(),m_SlotDistance=Array.Empty<double>();
        private L.Vector3[] m_SlotPosition=Array.Empty<L.Vector3>();
        private bool[] m_SlotOn=Array.Empty<bool>();
        /// <summary>通過する恒星の表面とコロナの明るさ（露出 0 EV のとき、CosmicEmission）。</summary>
        public const double FlybyStarEmission=0.8;

        /// <summary>通過天体を種 <paramref name="seed"/> で引き直します（経路は最初の1回だけ求めて使い回す）。自動化・受入は種を固定できます。</summary>
        public void RegenerateFlybys(int seed){
            if(this.m_Model==null){return;}
            if(this.m_FlybyPath==null){this.m_FlybyPath=CosmicFlybyModel.Path(this.m_Model,this.m_SimulationTime,out this.m_FlybyWorld);}
            this.FlybySeed=seed;
            this.m_Flybys=CosmicFlybyModel.Generate(this.m_Model,this.m_FlybyPath,this.m_FlybyWorld,seed);
        }

        /// <summary>種を固定して引き直します（自動化）。</summary>
        public void FixFlybySeed(int seed){this.m_FixedFlybySeed=seed;this.RegenerateFlybys(seed);this.Apply();}

        /// <summary>
        /// 今の u で目に留まる通過天体を枠へ割り当てます。恒星は型ごとに最も明るい 1 個、体積は見た目の型ごとに最も大きく見える 1 個。
        /// 割り当てのない枠は 1 m に縮め、明るさ 0（体積とコロナはシェーダーが描画を打ち切る）にします。SetActive は使いません
        /// （BRG から外す印が無効になり、切り替えが BRG の作り直しを招くため。CosmicHierarchySceneBuilder.ConfigureFlybys）。
        /// </summary>
        private void UpdateFlybys(){
            int slots=this.m_FlybySlots.Length,stars=CosmicFlybyModel.StarSlots;
            double pixelAngle=2*Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360)/1080;
            if(this.m_SlotEvent.Length!=slots){
                this.m_SlotEvent=new int[slots];this.m_SlotScore=new double[slots];this.m_SlotDistance=new double[slots];this.m_SlotPosition=new L.Vector3[slots];
                this.m_SlotOn=new bool[slots];
            }
            for(int s=0;s<slots;s++){this.m_SlotEvent[s]=-1;this.m_SlotScore[s]=0;}
            this.m_VisibleFlybys.Clear();
            if(!this.m_Plunging&&this.m_Flybys.Count>0&&slots>=CosmicFlybyModel.SlotCount){
                double u=this.m_State.U;
                int first=0,last=this.m_Flybys.Count;
                while(first<last){int mid=(first+last)/2;if(this.m_Flybys[mid].U<u-1.0){first=mid+1;}else{last=mid;}}
                for(int i=first;i<this.m_Flybys.Count&&this.m_Flybys[i].U<=u+1.0;i++){
                    CosmicFlybyEvent e=this.m_Flybys[i];
                    if(Math.Abs(u-e.U)>e.Window){continue;}
                    L.Vector3 position=CosmicFlybyModel.WorldPosition(e,this.m_State.World);
                    double distance=CosmicMath.Difference(position,this.m_State.CameraPosition).Length;
                    // 目に留まる度合い（1 以上で目に留まる）: 恒星は 1 等に対する明るさの比、体積は 2° に対する角度の比。
                    double score;int slot=-1;
                    if(e.Info.Kind==CosmicFlybyKind.Star){
                        score=Math.Pow(10,-0.4*(CosmicFlybyModel.Apparent(e.AbsoluteMagnitude,distance)-CosmicFlybyModel.StarNotableMagnitude));
                        if(score<0.02){continue;}
                        slot=e.Class;
                    }else{
                        score=e.Diameter/Math.Max(distance,1)/CosmicFlybyModel.NotableAngle;
                        if(score<0.3||distance<0.6*e.Diameter){continue;}
                        slot=stars+e.Info.Variant;
                    }
                    if(slot<0||score<=this.m_SlotScore[slot]){continue;}
                    this.m_SlotEvent[slot]=i;this.m_SlotScore[slot]=score;this.m_SlotDistance[slot]=distance;this.m_SlotPosition[slot]=position;
                }
            }
            for(int s=0;s<slots;s++){
                L.Transform pose=this.m_FlybySlots[s];
                int index=CosmicHierarchyModel.FlybyStateIndex(s);
                this.m_State.Fade[index]=0;this.m_State.Emission[index]=1;this.m_State.Angle[index]=0;this.m_State.Glow[index]=0;
                bool on=this.m_SlotEvent[s]>=0;
                if(pose==null){continue;}
                L.Transform corona=s<stars&&s<this.m_FlybyCoronas.Length?this.m_FlybyCoronas[s]:null;
                if(!on){
                    if(this.m_SlotOn.Length==slots&&this.m_SlotOn[s]){
                        L.Scalar one=CosmicMath.Number(1);
                        pose.LocalScale=new L.Vector3(one,one,one);pose.SyncUnityTransform();
                        if(corona!=null){corona.LocalScale=new L.Vector3(one,one,one);corona.SyncUnityTransform();}
                    }
                    if(this.m_SlotOn.Length==slots){this.m_SlotOn[s]=false;}
                    continue;
                }
                if(this.m_SlotOn.Length==slots){this.m_SlotOn[s]=true;}
                CosmicFlybyEvent e=this.m_Flybys[this.m_SlotEvent[s]];
                pose.LocalPosition=this.m_SlotPosition[s];
                double radius;
                if(s<stars){
                    // 円盤は拡大して見せます（明るいほど大きく）。表面の明るさは型の見た目のままで、遠いときは 1〜2 画素の点に見えます。
                    double pixels=CosmicFlybyModel.StarDiskPixels(e.Info,this.m_SlotScore[s]);
                    radius=this.m_SlotDistance[s]*Math.Tan(pixels*pixelAngle);
                    L.Scalar scale=CosmicMath.Number(2*radius);
                    pose.LocalRotation=e.Rotation.ToLogical();pose.LocalScale=new L.Vector3(scale,scale,scale);
                    this.m_State.Fade[index]=1;
                    // 表面とコロナの明るさ（CosmicEmission）は、この場面の露出を打ち消して一定にします（露出 +0.5 EV 前後では 1.0 で型の色と模様が白く飛び、0.35 では光らない玉に見えた）。
                    this.m_State.Emission[index]=(float)(FlybyStarEmission*Math.Pow(2,-this.m_State.ExposureEv));
                    if(corona!=null){
                        L.Scalar shell=CosmicMath.Number(2*radius*(s<this.m_FlybyCoronaRatios.Length?this.m_FlybyCoronaRatios[s]:1));
                        corona.LocalPosition=this.m_SlotPosition[s];corona.LocalRotation=e.Rotation.ToLogical();corona.LocalScale=new L.Vector3(shell,shell,shell);
                        corona.SyncUnityTransform();
                    }
                }else{
                    radius=e.Diameter*0.5;
                    double angle=e.Diameter/Math.Max(this.m_SlotDistance[s],1);
                    this.m_State.Fade[index]=(float)CosmicMath.SmoothStep(0.008,0.025,angle);
                    L.Scalar scale=CosmicMath.Number(e.Diameter);
                    pose.LocalRotation=e.Rotation.ToLogical();pose.LocalScale=new L.Vector3(scale,scale,scale);
                }
                pose.SyncUnityTransform();
                if(this.m_SlotScore[s]>=1){this.m_VisibleFlybys.Add(new CosmicFlybyView(this.m_SlotEvent[s],this.m_SlotPosition[s],this.m_SlotScore[s],radius));}
            }
            this.m_VisibleFlybys.Sort((a,b)=>b.Score.CompareTo(a.Score));
        }

        /// <summary>最後の場面のカメラの位置から、測地線に沿った突入を始めます。軌道面は、カメラの向きと円盤の法線から決めます。</summary>
        private void BeginPlunge(){
            int hole=CosmicHierarchyCatalog.IndexOf("SgrA");
            CosmicHierarchyShot.Evaluate(this.m_Model,CosmicHierarchyShot.MaxU,this.m_SimulationTime,0,0,this.m_State);
            CosmicVector offset=CosmicMath.Difference(this.m_State.CameraPosition,this.m_State.World[hole]);
            this.m_PlungeRadial=offset.Normalized;
            CosmicVector normal=this.m_Model.Rotation(hole,this.m_SimulationTime).Rotate(new CosmicVector(0,1,0));
            CosmicVector tangent=CosmicVector.Cross(normal,this.m_PlungeRadial);
            if(tangent.Length<1e-6){tangent=CosmicVector.Cross(new CosmicVector(0,1,0),this.m_PlungeRadial);}
            this.m_PlungeTangent=tangent.Normalized;
            // 画面の回転（ロール）は最後の場面のカメラから引き継ぎ、軌道を回る角度だけ軌道面の法線のまわりに回して運びます。
            this.m_PlungeOrbitNormal=CosmicVector.Cross(this.m_PlungeRadial,this.m_PlungeTangent).Normalized;
            this.m_PlungeUp=this.m_State.CameraRotation.Rotate(new CosmicVector(0,1,0));
            this.m_Plunging=true;this.m_PlungeTau=0;this.m_DragYaw=0;this.m_DragPitch=0;
        }

        /// <summary>突入中のカメラ（Logical）と、光線追跡の global を書きます。</summary>
        private void ApplyPlunge(){
            int hole=CosmicHierarchyCatalog.IndexOf("SgrA");
            CosmicPlungeSample sample=CosmicPlungeTrajectory.Default.At(this.m_PlungeTau);
            this.PlungeSample=sample;
            double rs=CosmicHierarchyCatalog.All[hole].Radius;
            CosmicVector radial=this.m_PlungeRadial*Math.Cos(sample.Phi)+this.m_PlungeTangent*Math.Sin(sample.Phi);
            CosmicVector forwardMotion=this.m_PlungeRadial*-Math.Sin(sample.Phi)+this.m_PlungeTangent*Math.Cos(sample.Phi);
            CosmicVector normal=this.m_Model.Rotation(hole,this.m_SimulationTime).Rotate(new CosmicVector(0,1,0));
            CosmicVector n=this.m_PlungeOrbitNormal;
            CosmicVector carriedUp=this.m_PlungeUp*Math.Cos(sample.Phi)+CosmicVector.Cross(n,this.m_PlungeUp)*Math.Sin(sample.Phi)+n*(CosmicVector.Dot(n,this.m_PlungeUp)*(1-Math.Cos(sample.Phi)));
            double turn=PlungeTurnDegrees*Math.PI/180*CosmicMath.SmoothStep(PlungeTurnStart,PlungeTurnEnd,sample.Radius);
            CosmicVector look=-radial*Math.Cos(turn)-forwardMotion*Math.Sin(turn);
            CosmicRotation rotation=CosmicHierarchyShot.Look(look,carriedUp);
            double opacity=CosmicMath.SmoothStep(PlungeCrossfadeStart,PlungeCrossfadeEnd,sample.Radius);
            this.m_State.CameraPosition=CosmicMath.Offset(this.m_State.World[hole],radial*(sample.Radius*rs));
            this.m_State.CameraRotation=rotation;
            this.m_State.Distance=sample.Radius*rs;
            // 切り替えの途中は、下に通常の画面（レンズのブラックホール）も描きます。
            this.m_State.LensActive=opacity<1;
            double drop=PlungeExposureDrop*CosmicMath.SmoothStep(PlungeExposureStart,PlungeExposureEnd,sample.Radius)*(1-CosmicMath.SmoothStep(PlungeExposureRecoverStart,PlungeExposureRecoverEnd,sample.Radius));
            double boost=PlungeExposureInsideBoost*CosmicMath.SmoothStep(PlungeExposureRecoverStart,PlungeExposureRecoverEnd,sample.Radius);
            this.m_State.ExposureEv=(float)(CosmicHierarchyShot.Keys[CosmicHierarchyShot.Keys.Length-1].ExposureEv-drop+boost);
            CosmicVector beta=radial*sample.BetaRadial+forwardMotion*sample.BetaTangential;
            CosmicVector right=rotation.Rotate(new CosmicVector(1,0,0)),up=rotation.Rotate(new CosmicVector(0,1,0)),forward=rotation.Rotate(new CosmicVector(0,0,1));
            CosmicVector diskX=this.m_Model.Rotation(hole,this.m_SimulationTime).Rotate(new CosmicVector(1,0,0));
            double tanHalf=Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360);
            CosmicPlungeTrajectory trajectory=CosmicPlungeTrajectory.Default;
            double fadeTau=PlungeFadeSeconds/RsOverC;
            float fade=(float)Math.Clamp((trajectory.Duration-this.m_PlungeTau)/fadeTau,0,1);
            Shader.SetGlobalVector(PlungePositionId,new Vector4((float)(radial.X*sample.Radius),(float)(radial.Y*sample.Radius),(float)(radial.Z*sample.Radius),(float)sample.Radius));
            this.m_PlungePosition=radial*sample.Radius;this.m_PlungeBeta=beta;this.m_PlungeRight=right;this.m_PlungeUpAxis=up;this.m_PlungeForward=forward;
            bool diagnostic=this.PlungeDiagnostic;
            Shader.SetGlobalVector(PlungeVelocityId,new Vector4((float)beta.X,(float)beta.Y,(float)beta.Z,diagnostic?1:(float)opacity));
            Shader.SetGlobalVector(PlungeRightId,new Vector4((float)right.X,(float)right.Y,(float)right.Z,0));
            Shader.SetGlobalVector(PlungeUpId,new Vector4((float)up.X,(float)up.Y,(float)up.Z,0));
            Shader.SetGlobalVector(PlungeForwardId,new Vector4((float)forward.X,(float)forward.Y,(float)forward.Z,(float)tanHalf));
            Shader.SetGlobalVector(PlungeDiskId,new Vector4((float)normal.X,(float)normal.Y,(float)normal.Z,diagnostic?1e6f:PlungeDiskInner));
            Shader.SetGlobalVector(PlungeDiskXId,new Vector4((float)diskX.X,(float)diskX.Y,(float)diskX.Z,diagnostic?0:PlungeDiskOuter));
            Shader.SetGlobalVector(PlungeParamsId,new Vector4(PlungeDiskTemperature,PlungeDiskBrightness,diagnostic?-1:1,diagnostic?1:fade));
        }

        /// <summary>今の突入のカメラから見た影の理論上の面積（画素²、幅 × 高さの描画先）。GPU の検算の表示と比べます。</summary>
        public double PlungeShadowAreaPixels(int width,int height)=>CosmicPlungeOptics.ShadowAreaPixels(this.m_PlungePosition,this.m_PlungeBeta,
            this.m_PlungeRight,this.m_PlungeUpAxis,this.m_PlungeForward,Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360),width,height);

        /// <summary>静的なノードの相対位置と向き（Scene の保存値と同じ。カタログを変えたときの食い違いを防ぐため起動時にも書きます）。</summary>
        private void WriteStaticNodes(){
            double t=this.m_SimulationTime;
            for(int i=0;i<CosmicHierarchyCatalog.Count;i++){
                L.Transform node=Get(this.m_Nodes,i);
                if(node!=null){node.LocalPosition=CosmicMath.Vector(this.m_Model.LocalPosition(i,t));node.SyncUnityTransform();}
                L.Transform body=Get(this.m_Bodies,i);
                if(body!=null){body.LocalRotation=this.m_Model.Rotation(i,t).ToLogical();body.SyncUnityTransform();}
            }
        }

        public static void WriteOrbitLine(L.Transform pose,CosmicOrbitLinePlacement placement){
            pose.LocalPosition=CosmicMath.Vector(placement.Center);
            pose.LocalRotation=placement.Rotation.ToLogical();
            L.Scalar scale=CosmicMath.Number(placement.SemiMajorAxis);
            pose.LocalScale=new L.Vector3(scale,scale,scale);
            pose.SyncUnityTransform();
        }

        private static L.Transform Get(L.Transform[] array,int index)=>array!=null&&index>=0&&index<array.Length?array[index]:null;

        /// <summary>shader の global を書きます（Edit モードの見た目を整えるため Scene Builder からも呼びます）。</summary>
        public static void WriteGlobals(CosmicHierarchyModel model,CosmicHierarchyState state,double seconds,Vector4[] buffer){
            CosmicNoiseVolume.EnsureGlobal();
            WriteGalaxyRotation(model,state.Time);
            for(int i=0;i<buffer.Length;i++){
                buffer[i]=i<state.Fade.Length?new Vector4(state.Fade[i],state.Emission[i],state.Angle[i],state.Glow[i]):Vector4.zero;
            }
            Shader.SetGlobalVectorArray(StateId,buffer);
            Shader.SetGlobalVector(TimeId,new Vector4((float)seconds,(float)(seconds/60.0),0,0));
            // 主光源: 地球から太陽への実際の向き（月の満ち欠けと地球の昼夜が今の配置どおりになります）。
            CosmicVector sun=model.SunDirectionFromEarth(state.Time);
            Shader.SetGlobalVector(KeyLightId,new Vector4((float)sun.X,(float)sun.Y,(float)sun.Z,1.05f));
            // 空はデータと一致させます（2026-10-05 のユーザー判断）: 星はすべて点群で、スカイボックス（CosmicHierarchySky）は天の川の分解できない淡い光だけを、
            // 点群と同じ密度の式で、天の川の座標系でのカメラの位置から積分します。架空の星の空の global（_CosmicSky）はこの Scene の材質では使わないので書きません
            // （書くと Edit Mode で CosmicScale.unity に切り替えたとき、その値が残って CosmicScale の空が変わる）。
            int milkyWay=CosmicHierarchyCatalog.IndexOf("MilkyWay");
            CosmicRotation disk=model.CloudRotation(1);
            CosmicVector axisX=disk.Rotate(new CosmicVector(1,0,0)),axisY=disk.Rotate(new CosmicVector(0,1,0)),axisZ=disk.Rotate(new CosmicVector(0,0,1));
            Shader.SetGlobalVector(MilkyWayXId,new Vector4((float)axisX.X,(float)axisX.Y,(float)axisX.Z,0));
            Shader.SetGlobalVector(MilkyWayYId,new Vector4((float)axisY.X,(float)axisY.Y,(float)axisY.Z,0));
            Shader.SetGlobalVector(MilkyWayZId,new Vector4((float)axisZ.X,(float)axisZ.Y,(float)axisZ.Z,0));
            CosmicVector camera=CosmicMath.Difference(state.CameraPosition,state.World[milkyWay]);
            CosmicVector local=new CosmicVector(CosmicVector.Dot(camera,axisX),CosmicVector.Dot(camera,axisY),CosmicVector.Dot(camera,axisZ))/CosmicHierarchyCatalog.Kiloparsec;
            float weight=s_DebugSkyOff?0f:(float)CosmicMilkyWayLight.InsideWeight(camera.Length/CosmicHierarchyCatalog.All[milkyWay].Radius);
            Shader.SetGlobalVector(SkyOriginId,new Vector4((float)local.X,(float)local.Y,(float)local.Z,weight));
            s_SkyOrigin=new Vector3((float)local.X,(float)local.Y,(float)local.Z);s_SkyWeight=weight;
            // 淡い光の目の順応（いて座A* の近くで空一面が明るくなりすぎないように。CosmicMilkyWayLight.AdaptationGain）。
            Shader.SetGlobalVector(SkyLightId,new Vector4(weight>0?(float)SkyAdaptationGain(local):1f,s_DebugSgrAOff?1f:0f,0,0));
            // 点群の露出: カメラと注視点の距離（pc）の常用対数（CosmicPointCloudShading.hlsl）。
            Shader.SetGlobalVector(PointExposureId,new Vector4((float)Math.Log10(Math.Max(state.Distance,1)/CosmicHierarchyCatalog.Parsec),0,0,0));
        }

        /// <summary>
        /// 天の川の差動回転の global（CosmicPointCloudShading.hlsl・CosmicHierarchySkyShading.hlsl）と、淡い光の C# 側の腕と棒の角度を、時刻 <paramref name="t"/> で書きます。
        /// _CosmicGalaxyRotation: x = J2000 からの Myr、y = 腕の角度、z = 棒の角度、w = 回転の向きの符号。_CosmicGalaxySun: xyz = 太陽の位置（天の川の点群の物体空間）、
        /// w = 太陽のまわりで点を描かない半径（物体空間）。_CosmicGalaxyCurve: x = Vc（km/s）、y = 立ち上がりの半径（kpc）、z = km/s/kpc → rad/Myr、w = R0（kpc）。
        /// </summary>
        public static void WriteGalaxyRotation(CosmicHierarchyModel model,double t){
            double sign=model.GalacticRotationSign;
            CosmicMilkyWayLight.ArmAngle=CosmicGalacticRotation.ArmAngle(t,sign);
            CosmicMilkyWayLight.BarAngle=CosmicGalacticRotation.BarAngle(t,sign);
            Shader.SetGlobalVector(GalaxyRotationId,new Vector4((float)CosmicGalacticRotation.Myr(t),(float)CosmicMilkyWayLight.ArmAngle,(float)CosmicMilkyWayLight.BarAngle,(float)sign));
            double unit=CosmicHierarchyCatalogData.MilkyWayCloudRadius/CosmicHierarchyCatalog.Kiloparsec;
            CosmicVector sun=CosmicHierarchyStarMap.SunKpc(model,t)/unit;
            Shader.SetGlobalVector(GalaxySunId,new Vector4((float)sun.X,(float)sun.Y,(float)sun.Z,(float)(CosmicHierarchyStarMap.SunHoleKpc/unit)));
            Shader.SetGlobalVector(GalaxyCurveId,new Vector4((float)CosmicGalacticRotation.FlatSpeed,(float)CosmicGalacticRotation.TurnoverKpc,
                (float)CosmicGalacticRotation.RadPerMyrPerKmsPerKpc,(float)(CosmicHierarchyCatalog.GalacticCenterDistance/CosmicHierarchyCatalog.Kiloparsec)));
        }

        private static CosmicVector s_AdaptationOrigin=new CosmicVector(double.NaN,0,0);
        private static double s_AdaptationGain=1,s_AdaptationArm;

        /// <summary>
        /// 淡い光の目の順応の倍率（位置は天の川の座標系、kpc）。空の平均の積分は重い（26 方向 × 48 歩）ので、前に計算した位置から
        /// 0.02 kpc + 距離の 5% 以上動いたときだけ計算し直します（平均はスケール長 2.6 kpc の規模でしか変わらない）。
        /// </summary>
        private static double SkyAdaptationGain(CosmicVector local){
            if(!((local-s_AdaptationOrigin).Length<=0.02+0.05*local.Length)||CosmicHierarchySkyAtlas.AngleDifference((float)CosmicMilkyWayLight.ArmAngle,(float)s_AdaptationArm)>CosmicHierarchySkyAtlas.AngleTolerance){
                s_AdaptationOrigin=local;s_AdaptationArm=CosmicMilkyWayLight.ArmAngle;
                s_AdaptationGain=CosmicMilkyWayLight.AdaptationGain(CosmicMilkyWayLight.MeanSurfaceBrightness(local));
            }
            return s_AdaptationGain;
        }

        private void ApplyExposure(){
            if(!Application.isPlaying||this.m_PostProcess==null){return;}
            if(this.m_Adjustments==null){
                // profile は実行時の複製を返すので、資産の値を書き換えません。
                if(!this.m_PostProcess.profile.TryGet(out this.m_Adjustments)){return;}
                this.m_Adjustments.postExposure.overrideState=true;
            }
            this.m_Adjustments.postExposure.value=this.m_State.ExposureEv;
        }

        /// <summary>次のフレームの変位を測り直します（跳んだ場面の差を旅の速さに数えない）。</summary>
        private void ResetMotion(){this.m_PreviousValid=false;this.m_StepLength=0;this.m_ProperSpeed=0;this.m_BetaWorld=CosmicVector.Zero;this.m_BetaPinned=false;}

        /// <summary>光速に近い旅の見え方を直接切り替えます（自動化）。時間の積算と速さの測定は始めからにします。</summary>
        public void SetRelativity(bool enabled){this.RelativityEnabled=enabled;this.m_LapOutsideSeconds=0;this.m_LapProperSeconds=0;this.ResetMotion();this.Apply();}

        /// <summary>
        /// 一時停止したまま、今の u を自動再生で通るときの速さ（台本の経路の接線 × 場面の秒数）を見た目の β に固定します（自動化の撮影。
        /// 再生を再開するか Seek するまで保ちます）。返り値は固有速度 w（m/s）。
        /// </summary>
        public double PinTravelVelocity(){
            const double h=1e-3;
            double u0=Math.Max(0,this.m_U-h),u1=Math.Min(CosmicHierarchyShot.MaxU,this.m_U+h);
            var a=new CosmicHierarchyState();var b=new CosmicHierarchyState();
            CosmicHierarchyShot.Evaluate(this.m_Model,u0,this.m_SimulationTime,this.m_DragYaw,this.m_DragPitch,a);
            CosmicHierarchyShot.Evaluate(this.m_Model,u1,this.m_SimulationTime,this.m_DragYaw,this.m_DragPitch,b);
            CosmicVector step=CosmicMath.Difference(b.CameraPosition,a.CameraPosition);
            double seconds=(u1-u0)*CosmicHierarchyShot.SegmentSeconds((int)Math.Floor(Math.Min(this.m_U,CosmicHierarchyShot.MaxU-1e-9)),SegmentSeconds);
            this.m_ProperSpeed=seconds>0?step.Length/seconds:0;
            this.m_BetaWorld=CosmicRelativity.TravelBeta(step,seconds,b.Distance);
            this.m_BetaPinned=true;
            this.Apply();
            return this.m_ProperSpeed;
        }

        /// <summary>
        /// 光速に近い旅で、このフレームのカメラの変位（ワールド、Logical の差）から固有速度と見た目の β（ワールドの軸、平滑化）を求めます。
        /// 外の時間は次のフレームでこの変位から進めます（1 フレーム遅れ）。突入中は測りません（突入は自前の光行差で描く）。
        /// </summary>
        private void MeasureMotion(double dt){
            if(!this.RelativityEnabled||this.m_Plunging||this.m_State==null){this.ResetMotion();return;}
            if(this.m_BetaPinned){
                if(!this.m_Playing){return;}
                this.m_BetaPinned=false;this.m_PreviousValid=false;
            }
            L.Vector3 camera=this.m_State.CameraPosition;
            CosmicVector target=CosmicVector.Zero;
            if(this.m_PreviousValid&&dt>0){
                CosmicVector step=CosmicMath.Difference(camera,this.m_PreviousCamera);
                this.m_StepLength=step.Length;
                this.m_ProperSpeed=this.m_StepLength/dt;
                // 見た目の β は経路の動きだけから求めます: 前のフレームの u を今の時刻・今のドラッグで評価したカメラとの差（CosmicRelativity.TravelBeta）。
                // 実際の変位には、時間の早送りで天体ごと動く分（太陽の銀河公転は 1秒 = 10万年で光速の約 24 億倍）とドラッグが入り、カメラが天体に対して
                // 止まって見えるのに β が上限になって、離れて見えない所で赤くなった（2026-10-06 のユーザー指摘）。外の時間と HUD の γ は実際の変位のまま。
                if(this.m_PathScratch==null){this.m_PathScratch=new CosmicHierarchyState();}
                CosmicHierarchyShot.Evaluate(this.m_Model,this.m_PreviousU,this.m_SimulationTime,this.m_DragYaw,this.m_DragPitch,this.m_PathScratch);
                target=CosmicRelativity.TravelBeta(CosmicMath.Difference(camera,this.m_PathScratch.CameraPosition),dt,this.m_State.Distance);
            }else{
                this.m_StepLength=0;this.m_ProperSpeed=0;
            }
            double blend=this.m_PreviousValid?1-Math.Exp(-dt/BetaSmoothingSeconds):1;
            this.m_BetaWorld=this.m_BetaWorld+(target-this.m_BetaWorld)*blend;
            this.m_PreviousCamera=camera;this.m_PreviousU=this.m_U;this.m_PreviousValid=true;
        }

        /// <summary>
        /// 光速に近い旅の描き替えの状態を書きます: β をカメラの系へ移し、静止系の画面が描ける画角（<see cref="CosmicRelativity.MaxRestTanHalf"/>）に収まるまで下げ、
        /// カメラの縦の画角を静止系の画面の画角にします（位置と向きは変えない。投影行列は Radial が描画中に扱うので、画角だけを変えます）。
        /// </summary>
        private void ApplyRelativity(){
            double tanHalf=Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360);
            bool on=Application.isPlaying&&this.RelativityEnabled&&!this.m_Plunging&&this.m_Camera!=null&&this.m_State!=null;
            CosmicVector beta=CosmicVector.Zero;
            double restTan=tanHalf;
            if(on){
                CosmicRotation rotation=this.m_State.CameraRotation;
                CosmicVector right=rotation.Rotate(new CosmicVector(1,0,0)),up=rotation.Rotate(new CosmicVector(0,1,0)),forward=rotation.Rotate(new CosmicVector(0,0,1));
                beta=new CosmicVector(CosmicVector.Dot(this.m_BetaWorld,right),CosmicVector.Dot(this.m_BetaWorld,up),CosmicVector.Dot(this.m_BetaWorld,forward));
                beta=CosmicRelativity.LimitBeta(beta,tanHalf,this.m_Camera.aspect>0?this.m_Camera.aspect:16.0/9.0,CosmicRelativity.MaxRestTanHalf,out restTan);
            }
            this.m_AppliedBeta=beta;this.m_RestTanHalf=restTan;
            RelativityActive=on&&beta.Length>1e-5;
            if(this.m_Camera!=null){this.m_Camera.fieldOfView=(float)(2*Math.Atan(RelativityActive?restTan:tanHalf)*180/Math.PI);}
            Shader.SetGlobalVector(RelativityBetaId,new Vector4((float)beta.X,(float)beta.Y,(float)beta.Z,RelativityActive?1:0));
            Shader.SetGlobalVector(RelativityViewId,new Vector4((float)tanHalf,(float)restTan,(float)CosmicRelativity.MaxGain,(float)CosmicRelativity.BrightnessExponent));
        }


        private void UpdateMusic(){
            if(this.m_Music==null||this.m_Music.clip==null||this.m_MusicDisabled){return;}
            this.m_Music.mute=this.MusicMuted;
            bool gestureRequired=Application.platform==RuntimePlatform.WebGLPlayer;
            if(!this.m_Music.isPlaying&&(!gestureRequired||this.AnyInputSeen)){this.m_Music.Play();}
        }
    }
}
