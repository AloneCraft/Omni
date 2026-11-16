using System;
using Omni.Streaming;
using Omni.Streaming.Unity;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon{
    /// <summary>
    /// 月の地形(同じ GameObject の <see cref="PlanetHeightTerrainSource"/>)に、ストリーミングで届く高さを接続する。
    /// 高さ = ストリーミングした階層 <see cref="MoonDefinition.PackMaximumLevel"/> までの実データ(<see cref="StreamedPlanetHeightProvider"/>、Cell の格子は
    /// <see cref="StreamedCellHeightSource"/> が届けた高さで作る)+ それより細かい波長の増幅(波長 5 km 付近の細部と、波長 1 m 以下の砂)。
    /// 届いていない Cell は作られず、選択は親の Cell を描き続ける(偽の高さで埋めない)。
    /// <para>
    /// Edit Mode でも用意する(<see cref="MoonStreamingSettings.EditModeTerrain"/>、既定で有効。Timeline のスクラブで本物の地形を見る)。
    /// Edit Mode では <c>OnEnable</c> で用意し、<c>OnDisable</c>(スクリプトの読み直し・Scene を閉じる)と Edit Mode を出るときに全て片付ける。
    /// 足す部品(ストリーミングを進める・高さと色をつなぐ)は、隠した保存しない GameObject に置き、Scene を汚さない。
    /// 読み込みと組み立ての途中だけ、次のフレームを頼む(落ち着いたら止まる)。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-80)]
    [ExecuteAlways]
    public sealed class MoonStreamingSetup:MonoBehaviour{
        [SerializeField] private MoonStreamingSettings settings;
        [SerializeField] private Material material;
        // POM の高さテクスチャ(RHalf、ミップ全段つきの生のバイト列。MoonPomHeightBuilder が作る)。Resources に置くと月を使わないデモの Player にも
        // 入るので、Moon デモの Scene のこの部品から参照する(2026-11-16)。EarthToMoon と共有する MoonStreamingSettings には置かない
        // (置くと EarthToMoon にも入る)。無い層は POM を無効にしてエラーを出す。
        [SerializeField] private TextAsset pomHeight;
        [SerializeField] private TextAsset pomFineHeight;
        [SerializeField] private TextAsset pomMicroHeight;

        private MoonStreaming streaming;
        private MoonInitialColorInterest initialColorInterest;
        private bool initialColorComplete;
        public bool InitialColorRequestsActive=>this.initialColorInterest!=null;
        private PlanetHeightTerrainSource terrain;
        private VirtualizedGeometry.VirtualGeometryGeometryRenderer genericRenderer;
        private MoonGeometrySurface geometry;
        private IPlanetCellPropertySource cellProperties;
        private StreamedTerrainConnector connector;
        private IPlanetHeightProvider heights;
        private PlanetCraterField craterField;
        private CellTileCache tileCache;
        // Edit Mode で足す部品を置く、隠した保存しない GameObject(Play では使わない)。
        private GameObject editHelper;
        private bool initializeFailed;
        // Edit Mode: 地形の高さが届いたら姿勢を置き直す依頼(MoonOrbitTour)と、次のフレームを頼み続ける期限・進み具合。
        private Action editModeRefresh;
        private double editModeBusyUntil;
        private long editModeProgress=-1;
        private static readonly int TilesId=Shader.PropertyToID("_MoonTiles");
        private static readonly int PomHeightId=Shader.PropertyToID("_MoonPomHeight");
        private static readonly int PomParamsId=Shader.PropertyToID("_MoonPomParams");
        private static readonly int PomParams2Id=Shader.PropertyToID("_MoonPomParams2");
        private static readonly int PomParams3Id=Shader.PropertyToID("_MoonPomParams3");
        private static readonly int PomFineHeightId=Shader.PropertyToID("_MoonPomHeightFine");
        private static readonly int PomMicroHeightId=Shader.PropertyToID("_MoonPomHeightMicro");
        private static readonly int PomParams4Id=Shader.PropertyToID("_MoonPomParams4");
        private static readonly int PomParams5Id=Shader.PropertyToID("_MoonPomParams5");
        private static readonly int PomParams6Id=Shader.PropertyToID("_MoonPomParams6");
        private bool pomSelfShadow=true;
        private Texture2D pomTexture,pomFineTexture,pomMicroTexture;
        private bool pomFineEnabled=true;
        private float pomFineDepth=MoonDefinition.PomFineDepthMeters,pomMicroDepth=MoonDefinition.PomMicroDepthMeters;
        private int pomFineSteps=MoonDefinition.PomFineSteps;
        private float pomMinimumLod=MoonDefinition.PomMinimumLod;
        private bool pomEnabled=true;
        private bool displacement;
        private float displacementRange=(float)MoonDefinition.DisplacementRangeMeters;
        private float pomDepth=MoonDefinition.PomDepthMeters;
        private int pomSteps=MoonDefinition.PomSteps;
        private float pomResidualPixelScale=MoonDefinition.PomResidualPixelScale;
        private static readonly int DetailParamsId=Shader.PropertyToID("_MoonDetailParams");
        private bool detailEnabled=true;
        private bool detailCompensate=true;
        private float detailMinimumWeight=MoonDefinition.DetailMinimumWeight;

        // Moon/OldMoon 受入観測用。値は Unity 起動後の単調時刻で、未到達は -1。
        public double InitializeStarted{get;private set;}=-1;
        public double StreamingFactoryCompleted{get;private set;}=-1;
        public double GeometryConfigureCompleted{get;private set;}=-1;
        public MoonStreaming Streaming=>this.streaming;
        public PlanetHeightTerrainSource Terrain=>this.terrain;
        public MoonGeometrySurface Geometry=>this.geometry;
        public StreamedCellHeightSource HeightSource=>this.connector!=null?this.connector.Source:null;
        public IPlanetHeightProvider Heights=>this.heights;
        public CellTileCache TileCache=>this.tileCache;
        public StreamedCellTileSource Tiles=>this.connector!=null?this.connector.Tiles:null;
        public MoonStreamingSettings Settings=>this.settings;
        public bool Initialized=>this.streaming!=null&&this.geometry!=null;
        /// <summary>地面の POM が有効か(高さテクスチャがあるときだけ true になりうる)。検査で有無を切り替える。</summary>
        public bool PomEnabled{get=>this.pomEnabled&&this.pomTexture!=null;set{this.pomEnabled=value;this.WritePomParameters();}}
        public bool PomAvailable=>this.pomTexture!=null;
        /// <summary>細層・微層(目の高さ 1 cm の足元の細部)が有効か。検査で有無を切り替える。層のテクスチャが無ければ、有効にしても足されない。</summary>
        public bool PomFineEnabled{get=>this.pomFineEnabled&&(this.pomFineTexture!=null||this.pomMicroTexture!=null);set{this.pomFineEnabled=value;this.WritePomParameters();}}
        public bool PomFineAvailable=>this.pomFineTexture!=null&&this.pomMicroTexture!=null;
        /// <summary>細層・微層の深さ(m)。検査で変える(0 でその層だけ切る)。</summary>
        public float PomFineDepth{get=>this.pomFineDepth;set{this.pomFineDepth=Mathf.Max(0f,value);this.WritePomParameters();}}
        public float PomMicroDepth{get=>this.pomMicroDepth;set{this.pomMicroDepth=Mathf.Max(0f,value);this.WritePomParameters();}}
        /// <summary>粗層の LOD の下限(ミップ 1 段 = 2 倍ぼかす)。粗層の mm 級の高さ(実物の土より急)を均して、足元で斑点・筋にならないようにする。</summary>
        public float PomMinimumLod{get=>this.pomMinimumLod;set{this.pomMinimumLod=Mathf.Clamp(value,0f,8f);this.WritePomParameters();}}
        /// <summary>細層・微層の追跡の層数(粗層の命中点の先を、この層数で刻む)。検査で変える。</summary>
        public int PomFineSteps{get=>this.pomFineSteps;set{this.pomFineSteps=Mathf.Clamp(value,4,128);this.WritePomParameters();}}
        /// <summary>POM の深さ(m)。検査で変える。</summary>
        public float PomDepth{get=>this.pomDepth;set{this.pomDepth=Mathf.Max(0,value);this.WritePomParameters();}}
        /// <summary>粗層が Cell の頂点の本物の高さ(ディスプレースメント)か。起動時に決まる(Cell の頂点を作り直すので、実行中は替えない)。</summary>
        public bool Displacement=>this.displacement;
        /// <summary>ディスプレースメントの山谷の差(m)。起動引数 -moonDisplaceRange、URL の moon-displace-range で替えられる(実寸は <see cref="MoonDefinition.PomPhysicalRangeMeters"/>)。</summary>
        public float DisplacementRange=>this.displacementRange;
        public bool PomSelfShadow{get=>this.pomSelfShadow;set{this.pomSelfShadow=value;this.WritePomParameters();}}
        public int PomSteps{get=>this.pomSteps;set{this.pomSteps=Mathf.Clamp(value,8,256);this.WritePomParameters();}}
        /// <summary>POM の変位に入れる、メッシュが落とした帯域の最短の波長を決める画素の倍率(大きいほどなめらかな帯域だけ)。検査で変える。</summary>
        public float PomResidualPixelScale{get=>this.pomResidualPixelScale;set{this.pomResidualPixelScale=Mathf.Max(1f,value);this.WritePomParameters();}}
        /// <summary>メッシュより細かい凹凸(形と同じ関数の、メッシュが落とした octave を画素の法線へ足す)が有効か。検査で有無を切り替える。</summary>
        public bool DetailEnabled{get=>this.detailEnabled;set{this.detailEnabled=value;this.WriteDetailParameters();}}
        /// <summary>頂点の法線(2 quad 幅の中心差分)が弱めた、メッシュに入っている octave の勾配も補うか。</summary>
        public bool DetailCompensate{get=>this.detailCompensate;set{this.detailCompensate=value;this.WriteDetailParameters();}}
        /// <summary>評価する octave の重みの下限(0〜1)。メッシュにほぼ入っている octave を省いて負荷を抑える。</summary>
        public float DetailMinimumWeight{get=>this.detailMinimumWeight;set{this.detailMinimumWeight=Mathf.Clamp01(value);this.WriteDetailParameters();}}

        public void Configure(MoonStreamingSettings streamingSettings,Material terrainMaterial){
            this.settings=streamingSettings;this.material=terrainMaterial;
        }

        /// <summary>POM の高さテクスチャ(粗層・細層・微層)を設定します(Scene ビルダーが呼ぶ)。</summary>
        public void ConfigurePom(TextAsset coarse,TextAsset fine,TextAsset micro){
            this.pomHeight=coarse;this.pomFineHeight=fine;this.pomMicroHeight=micro;
        }

        private void Awake(){
            if(Application.isPlaying){this.Initialize();}
        }

        /// <summary>Edit Mode でも地形を用意するか。</summary>
        private bool EditModeTerrainEnabled=>this.settings==null||this.settings.EditModeTerrain;

        /// <summary>
        /// Edit Mode のスクラブで、地形の高さが届いていなかった姿勢を、届いたら置き直す依頼(<see cref="MoonOrbitTour"/> が出す)。null で取り消す。
        /// </summary>
        public void RequestEditModeRefresh(Action refresh){
            this.editModeRefresh=refresh;
            if(refresh!=null){this.KeepEditModeUpdating(3);}
        }

        // Editor で Enter Play Mode の Scene 再読み込みを無効にしていると、Awake が保存した設定の復元より前に走ることがある。Start でも(未初期化なら)初期化する。
        private void Start(){
            if(Application.isPlaying){this.Initialize();}
        }

        public void Initialize(){
            if(this.streaming!=null||this.initializeFailed){return;}
            this.InitializeStarted=Time.realtimeSinceStartupAsDouble;
            Debug.Log("[Moon] Initializing streaming ("+(this.settings!=null?this.settings.ResolveBaseLocation():"default settings")+")");
            this.terrain=this.GetComponent<PlanetHeightTerrainSource>();
            this.genericRenderer=this.GetComponent<VirtualizedGeometry.VirtualGeometryGeometryRenderer>();
            if(this.terrain==null&&this.genericRenderer==null){Debug.LogError("[Moon] A terrain or generic geometry renderer is required on "+this.name,this);this.initializeFailed=true;return;}
            // Edit Mode では、足す部品を隠した保存しない GameObject に置く(Scene に保存されず、変更扱いにもならない)。
            GameObject owner=this.gameObject;
            if(!Application.isPlaying){
                this.editHelper=new GameObject("Moon edit-mode streaming"){hideFlags=HideFlags.HideAndDontSave};
                owner=this.editHelper;
            }
            MoonStreamingSettings active=this.settings!=null?this.settings:ScriptableObject.CreateInstance<MoonStreamingSettings>();
            this.streaming=MoonStreaming.Create(active);
            this.StreamingFactoryCompleted=Time.realtimeSinceStartupAsDouble;
            this.StartInitialColorInterest();
            StreamingBehaviour driver=owner.GetComponent<StreamingBehaviour>();
            if(driver==null){driver=owner.AddComponent<StreamingBehaviour>();}
            driver.Attach(this.streaming.Host,this.streaming.FrameBudget);
            // 背面のタブ(ブラウザが描画を約 1 fps に絞る)でも取得と展開を進める。host の Tick は通信と CPU の展開(Deflate・コピー)だけで、GPU への転送(CellTileCache)と Cell の組み立ては
            // フレームの Update(StreamedTerrainConnector など)が行うので、Update の外から Tick しても Unity の API には触れない。
            driver.BackgroundPump=true;
            this.connector=owner.GetComponent<StreamedTerrainConnector>();
            if(this.connector==null){this.connector=owner.AddComponent<StreamedTerrainConnector>();}
            if(this.terrain!=null){this.connector.Connect(this.terrain,this.streaming.Host,MoonDefinition.HeightLayer,MoonDefinition.PackMaximumLevel);}
            else{this.connector.Connect(this.streaming.Host,MoonDefinition.HeightLayer,MoonDefinition.PackMaximumLevel);}

            // 色のタイル: GPU の Texture2DArray に置き、shader の global(_MoonTiles)にする。Cell ごとの slice と変換は Cell の draw の値として渡る。
            this.tileCache=new CellTileCache(MoonDefinition.TileCacheSlices,MoonDefinition.AlbedoTileSize);
            Shader.SetGlobalTexture(TilesId,this.tileCache.Texture);
            this.connector.ConnectTiles(this.streaming.Host,MoonDefinition.AlbedoLayer,MoonDefinition.AlbedoMaximumLevel,this.tileCache,MoonDefinition.AlbedoBorder);

            var streamed=new StreamedPlanetHeightProvider(this.connector.Source,MoonDefinition.HeightMaximumMeters);
            // 実データの帯域の限界(2 quad の波長)より短い細部を足す。さらに波長 1 m 以下の砂。
            double cutoff=2*MoonDefinition.QuadArcMeters(MoonDefinition.PackMaximumLevel);
            var detail=new PlanetAmplifiedHeightProvider(streamed,MoonDefinition.RadiusMeters,cutoff,MoonDefinition.DetailAmplitudeMeters,MoonDefinition.DetailHurst,
                MoonDefinition.MinimumWavelengthMeters,MoonDefinition.DetailSeed);
            var regolith=new PlanetAmplifiedHeightProvider(detail,MoonDefinition.RadiusMeters,MoonDefinition.RegolithWavelengthMeters,MoonDefinition.RegolithAmplitudeMeters,
                MoonDefinition.RegolithHurst,MoonDefinition.RegolithMinimumWavelengthMeters,MoonDefinition.RegolithSeed);
            // 生成クレーター(月全体の共通部品。EarthToMoon・SolarSystem と同じ値)。凹みはメッシュで表せる大きさだけ、細かいものは shader の陰影。
            this.craterField=new PlanetCraterField(MoonDefinition.RadiusMeters,MoonDefinition.CraterSettings);
            var craters=PlanetCraterHeightProvider.Create(regolith,this.craterField,MoonDefinition.CraterMinimumSpacingMeters);
            this.heights=craters;
            this.displacement=ResolveDisplacement();
            this.displacementRange=ResolveDisplacementRange();
            // ディスプレースメントでは、POM(細層・微層・自己影・谷の暗さ)は既定で使わない。-moonPomWithDisplacement / URL の moon-pom=1 で、変位と POM を一緒に使う。
            bool pomRequested=Array.IndexOf(Environment.GetCommandLineArgs(),"-moonPomWithDisplacement")>=0||MoonWebQuery.Get("moon-pom")=="1";
            if(this.displacement){
                if(!pomRequested){this.pomEnabled=false;}
                TextAsset coarse=this.pomHeight;
                if(coarse!=null){
                    try{
                        this.heights=new MoonPomDisplacementProvider(craters,new MoonPomHeightField(coarse.bytes,MoonDefinition.PomTextureSize),MoonDefinition.PomPeriodMeters,this.displacementRange);
                    }catch(Exception error){
                        Debug.LogError("[Moon] The displacement is unavailable ("+error.Message+"); falling back to POM.");
                        this.displacement=false;
                    }
                }else{
                    this.displacement=false;
                }
            }

            // 地面の POM: 高さテクスチャ(生のバイト列から作る)と、Cell ごとの座標系。テクスチャが無ければ POM は無効(shader の _MoonPomParams.x = 0)。
            // メッシュより細かい凹凸: 形と同じ 2 層の、メッシュの間隔では表せない octave を shader が画素ごとに足す(Cell ごとの格子の原点を書く)。
            this.CreatePomTexture();
            this.cellProperties=new ScopedCellProperties(this,new PlanetCraterShadingSource(
                new MoonCellProperties(this.connector.Tiles,MoonDefinition.PomPeriodMeters,detail,regolith),this.craterField,MoonDefinition.PoolCapacity));
            if(this.terrain!=null){this.terrain.CellProperties=this.cellProperties;}
            this.WritePomParameters();
            this.WriteDetailParameters();
            if(this.terrain!=null){
                if(this.material!=null){this.terrain.Material=this.material;}
                this.terrain.BuildMillisecondsPerFrame=4f;
                this.terrain.HeightShiftThreshold=MoonDefinition.HeightShiftThresholdMeters;
            }
            // Web 版の確認用: URL の moon-pixels=N で Cell の目標の画素数(大きいほど粗い)を替えられる(欠けの発生率と Cell 数・階層の関係を調べる)。
            float targetPixels=MoonDefinition.TargetPixels;
            string pixels=MoonWebQuery.Get("moon-pixels");
            if(!string.IsNullOrEmpty(pixels)&&float.TryParse(pixels,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float parsed)&&parsed>=1f&&parsed<=64f){targetPixels=parsed;}
// Web 版の確認用: URL の moon-occlusion=0 / moon-frustum=0 で、GPU のオクルージョンカリング / 視錐台カリングを切る(Cell が 1 フレームだけ消える原因の切り分け)。
            // Web 版の確認用(描画コストの切り分け): moon-pom=0 で地面の POM、moon-pom-fine=0 で細層・微層、moon-detail=0 でメッシュより細かい凹凸、
            // moon-pom-steps=N で粗層の追跡の層数、moon-pom-fine-steps=N で細層・微層の層数を替える。
            if(MoonWebQuery.Get("moon-pom")=="0"){this.PomEnabled=false;}
            if(MoonWebQuery.Get("moon-pom-fine")=="0"){this.PomFineEnabled=false;}
            if(MoonWebQuery.Get("moon-detail")=="0"){this.DetailEnabled=false;}
            if(int.TryParse(MoonWebQuery.Get("moon-pom-steps"),out int webPomSteps)){this.PomSteps=webPomSteps;}
            if(int.TryParse(MoonWebQuery.Get("moon-pom-fine-steps"),out int webFineSteps)){this.PomFineSteps=webFineSteps;}
            if(this.terrain!=null){
                if(MoonWebQuery.Get("moon-occlusion")=="0"){this.terrain.EnableOcclusionCulling=false;}
                if(MoonWebQuery.Get("moon-frustum")=="0"){this.terrain.EnableFrustumCulling=false;}
                this.terrain.Configure(this.heights,(float)MoonDefinition.RadiusMeters,MoonDefinition.MaximumLevel,targetPixels);
                this.geometry=new MoonSurfaceGeometry(this.terrain);
            }else{
                var placement=this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
                var producer=new PlanetMeshGeometrySource(this.heights,this.connector.Source,this.cellProperties,placement,(float)MoonDefinition.RadiusMeters,
                    MoonDefinition.MaximumLevel,key=>(float)MoonDefinition.QuadArcMeters(key.Level));
                producer.EnsureCanonicalHeight=(x,y,z,priority)=>this.connector.Source.RequestGridAt(x,y,z,priority)==PlanetCellHeightStatus.Ready;
                producer.MaximumPublicationRegions=MoonDefinition.DrawSlots;
                this.genericRenderer.Configure(producer,this.material,MoonDefinition.PoolCapacity,targetPixels,maximumDrawGroups:MoonDefinition.DrawSlots);
                this.geometry=new MoonGenericGeometry(producer,this.genericRenderer);
            }
            this.GeometryConfigureCompleted=Time.realtimeSinceStartupAsDouble;
        }

        private void StartInitialColorInterest(){
            if(this.isActiveAndEnabled&&this.streaming!=null&&(this.settings==null||this.settings.InitialColorPrefetch)&&!this.initialColorComplete&&this.initialColorInterest==null){
                this.initialColorInterest=new MoonInitialColorInterest(this.streaming.Host);
            }
        }

        private void OnEnable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged+=this.OnPlayModeStateChanged;
            if(!Application.isPlaying){
                if(this.EditModeTerrainEnabled){this.Initialize();this.KeepEditModeUpdating(3);}
                return;
            }
#endif
            this.StartInitialColorInterest();
        }

        private void OnDisable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            // Edit Mode: スクリプトの読み直し・Scene を閉じるときは、ストリーミングと GPU の資源を Editor に残さない。
            if(!Application.isPlaying){this.Shutdown();return;}
#endif
            this.initialColorInterest?.Dispose();this.initialColorInterest=null;
        }

#if UNITY_EDITOR
        // Play へ入るとき Scene を読み直さない設定では OnDisable が呼ばれないので、Edit Mode で用意した物をここで片付ける(Play では Update が用意し直す)。
        private void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange change){
            if(change==UnityEditor.PlayModeStateChange.ExitingEditMode&&this!=null){this.Shutdown();}
        }
#endif

        private void Update(){
            if(Application.isPlaying){
                // Edit Mode で用意した物を Play へ入る前に片付けたとき(Scene を読み直さない設定)は、ここで用意し直す。
                if(this.streaming==null){this.Initialize();}
            }
#if UNITY_EDITOR
            else{this.UpdateEditMode();return;}
#endif
            if(this.initialColorInterest!=null&&this.initialColorInterest.Update()){
                this.initialColorComplete=true;this.initialColorInterest=null;
            }
        }

#if UNITY_EDITOR
        /// <summary>
        /// Edit Mode の 1 フレーム: 姿勢の置き直しの依頼を試し、読み込みと組み立てが進んでいる間(と、その後の少しの間)だけ次のフレームを頼む。
        /// 進まなくなったら頼まない(Editor を回し続けない)。
        /// </summary>
        private void UpdateEditMode(){
            if(this.streaming==null){return;}
            if(this.editModeRefresh!=null){Action refresh=this.editModeRefresh;this.editModeRefresh=null;refresh();}
            StreamingStats stats=this.streaming.Host.GetStats();
            MoonGeometrySurface surface=this.geometry;
            long progress=stats.Resident*31+stats.Pending*7+(surface!=null?surface.LastDrawnCells*3+surface.PendingGeneration+surface.LastNotReadyCells*5:0);
            if(progress!=this.editModeProgress){this.editModeProgress=progress;this.KeepEditModeUpdating(2);}
            if(this.editModeRefresh!=null||UnityEditor.EditorApplication.timeSinceStartup<this.editModeBusyUntil){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
        }
#endif

        private void KeepEditModeUpdating(double seconds){
#if UNITY_EDITOR
            if(Application.isPlaying){return;}
            this.editModeBusyUntil=Math.Max(this.editModeBusyUntil,UnityEditor.EditorApplication.timeSinceStartup+seconds);
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
        }

        /// <summary>
        /// 用意した物を全て片付ける(ストリーミング、地形の接続、色のタイル、汎用版の GPU の資源、POM のテクスチャ、Edit Mode で足した部品)。
        /// もう一度 <see cref="Initialize"/> できる状態へ戻す。
        /// </summary>
        private void Shutdown(){
            this.editModeRefresh=null;this.editModeProgress=-1;this.editModeBusyUntil=0;
            this.initialColorInterest?.Dispose();this.initialColorInterest=null;
            this.WriteSourceVector(PomParamsId,Vector4.zero);
            this.WriteSourceVector(DetailParamsId,Vector4.zero);
            this.WriteSourceVector(PomParams4Id,Vector4.zero);
            DestroyAsset(ref this.pomTexture);DestroyAsset(ref this.pomFineTexture);DestroyAsset(ref this.pomMicroTexture);
            if(this.genericRenderer!=null){this.genericRenderer.ReleaseGeometry();}
            if(this.connector!=null){this.connector.Disconnect();}
            if(!Application.isPlaying&&this.terrain!=null){
                // Edit Mode の Surface 版は、用意する前と同じ高さ 0 の球へ戻す(片付けた高さを使い続けない)。
                this.terrain.CellProperties=null;
                this.terrain.Configure(PlanetZeroHeightProvider.Instance,(float)MoonDefinition.RadiusMeters,MoonDefinition.MaximumLevel,MoonDefinition.TargetPixels);
            }
            if(this.editHelper!=null){DestroyImmediate(this.editHelper);this.editHelper=null;}
            this.streaming?.Dispose();
            this.streaming=null;
            this.tileCache?.Dispose();
            this.tileCache=null;
            this.connector=null;this.geometry=null;this.heights=null;this.cellProperties=null;this.craterField=null;
            this.initializeFailed=false;
        }

        private static void DestroyAsset(ref Texture2D texture){
            if(texture==null){return;}
            if(Application.isPlaying){Destroy(texture);}else{DestroyImmediate(texture);}
            texture=null;
        }

        private readonly System.Collections.Generic.Dictionary<int,Vector4> sourceVectors=new System.Collections.Generic.Dictionary<int,Vector4>();
        private void WriteSourceVector(int id,Vector4 value){this.sourceVectors[id]=value;Shader.SetGlobalVector(id,value);}

        /// <summary>同時に存在するMoon/OldMoonのtile cacheと材質設定が、globalの上書きで混ざることを防ぐ。</summary>
        private sealed class ScopedCellProperties:IPlanetCellPropertySource{
            private readonly MoonStreamingSetup owner;
            private readonly IPlanetCellPropertySource inner;
            public ScopedCellProperties(MoonStreamingSetup owner,IPlanetCellPropertySource inner){this.owner=owner;this.inner=inner;}
            public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
                this.inner.WriteProperties(in key,priority,block);
                this.owner.initialColorInterest?.RecordGeometryRequest();
                block.SetVector("_MoonMeshToMaterial",Vector4.zero);block.SetVector("_MoonMeshToMaterialLow",Vector4.zero);
                if(this.owner.tileCache!=null){block.SetTexture(TilesId,this.owner.tileCache.Texture);}
                block.SetTexture(PomHeightId,this.owner.pomTexture!=null?this.owner.pomTexture:Texture2D.blackTexture);
                block.SetTexture(PomFineHeightId,this.owner.pomFineTexture!=null?this.owner.pomFineTexture:Texture2D.blackTexture);
                block.SetTexture(PomMicroHeightId,this.owner.pomMicroTexture!=null?this.owner.pomMicroTexture:Texture2D.blackTexture);
                foreach(var parameter in this.owner.sourceVectors){block.SetVector(parameter.Key,parameter.Value);}
            }
        }

        private static float ResolveDisplacementRange(){
            float range=(float)MoonDefinition.DisplacementRangeMeters;
            string[] arguments=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(arguments,"-moonDisplaceRange");
            string text=index>=0&&index+1<arguments.Length?arguments[index+1]:MoonWebQuery.Get("moon-displace-range");
            if(!string.IsNullOrEmpty(text)&&float.TryParse(text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float parsed)&&parsed>0f&&parsed<=1f){range=parsed;}
            return range;
        }

        // ディスプレースメントにするか: 起動引数 -moonDisplace / -moonPomOnly、URL の moon-displace=0/1、なければ既定。
        private static bool ResolveDisplacement(){
            string[] arguments=Environment.GetCommandLineArgs();
            if(Array.IndexOf(arguments,"-moonPomOnly")>=0){return false;}
            if(Array.IndexOf(arguments,"-moonDisplace")>=0){return true;}
            string query=MoonWebQuery.Get("moon-displace");
            if(query=="1"){return true;}
            if(query=="0"){return false;}
            return MoonDefinition.DisplacementDefault;
        }

        private void CreatePomTexture(){
            this.pomTexture=LoadPomTexture(this.pomHeight,MoonDefinition.PomTextureSize,"MoonPomHeight",PomHeightId);
            // 細層・微層(無ければその層だけ無効。粗層は必須)。
            this.pomFineTexture=LoadPomTexture(this.pomFineHeight,MoonDefinition.PomFineTextureSize,"MoonPomHeightFine",PomFineHeightId);
            this.pomMicroTexture=LoadPomTexture(this.pomMicroHeight,MoonDefinition.PomMicroTextureSize,"MoonPomHeightMicro",PomMicroHeightId);
        }

        // Resources の生のバイト列(RHalf、ミップ全段)から、繰り返す高さテクスチャを作って global にする。無い・形式が合わないときは null(global は黒)。
        private static Texture2D LoadPomTexture(TextAsset bytes,int size,string textureName,int globalId){
            if(bytes==null){
                Debug.LogError("[Moon] The POM height texture '"+textureName+"' is not set on MoonStreamingSetup; the layer is disabled.");
                Shader.SetGlobalTexture(globalId,Texture2D.blackTexture);return null;
            }
            var texture=new Texture2D(size,size,TextureFormat.RHalf,true,true){name=textureName,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=1};
            try{
                texture.LoadRawTextureData(bytes.GetData<byte>());
            }catch(Exception error){
                Debug.LogError("[Moon] The POM height texture '"+textureName+"' does not match the expected format ("+error.Message+"); the layer is disabled.");
                DestroyAsset(ref texture);Shader.SetGlobalTexture(globalId,Texture2D.blackTexture);return null;
            }
            texture.Apply(false,true);
            Shader.SetGlobalTexture(globalId,texture);
            return texture;
        }

        // x = 有効(0/1)、y = 深さ(m)、z/w = 深さを 0 に落とす距離の開始/終了(m)。params2: x = 最大層数、y = 周期(m)、z = テクスチャの画素数、w = 谷の暗さ。
        // params3: x = 自己影、y = メッシュが落とした帯域のうち POM に入れる octave の振幅の下限(画素の大きさの倍率)、z = POM に入れる帯域の最短の波長の画素の倍率。
        // params4: 細層の深さ(m)・微層の深さ(m)(無い層は 0)、細層・微層の粗層に対する倍率(周期が整数分の 1)。
        // params5: 細層のフェードの開始・終了(目からの距離 m)、微層のフェードの開始・終了。
        // params6: 細層・微層のテクスチャの画素数。
        private void WritePomParameters(){
            bool on=this.pomEnabled&&this.pomTexture!=null;
            // ディスプレースメントでは、粗層の高さは頂点の本物の高さ(実寸)なので、自己影・谷の暗さ・残りの帯域の法線は実寸の山谷の差で測る。追跡(視差)は shader が省く(params3.w)。
            float depth=this.displacement?this.displacementRange:this.pomDepth;
            this.WriteSourceVector(PomParamsId,new Vector4(on?1f:0f,depth,MoonDefinition.PomFadeStartMeters,MoonDefinition.PomFadeEndMeters));
            this.WriteSourceVector(PomParams2Id,new Vector4(this.pomSteps,(float)MoonDefinition.PomPeriodMeters,MoonDefinition.PomTextureSize,MoonDefinition.PomCavity));
            this.WriteSourceVector(PomParams3Id,new Vector4(this.pomSelfShadow?1f:0f,MoonDefinition.PomResidualMinimumAmplitudePixels,this.pomResidualPixelScale,this.displacement?1f:0f));
            float fine=this.pomFineEnabled&&this.pomFineTexture!=null?this.pomFineDepth:0f,micro=this.pomFineEnabled&&this.pomMicroTexture!=null?this.pomMicroDepth:0f;
            this.WriteSourceVector(PomParams4Id,new Vector4(fine,micro,MoonDefinition.PomFineScale,MoonDefinition.PomMicroScale));
            this.WriteSourceVector(PomParams5Id,new Vector4(MoonDefinition.PomFineFadeStartMeters,MoonDefinition.PomFineFadeEndMeters,MoonDefinition.PomMicroFadeStartMeters,MoonDefinition.PomMicroFadeEndMeters));
            this.WriteSourceVector(PomParams6Id,new Vector4(MoonDefinition.PomFineTextureSize,MoonDefinition.PomMicroTextureSize,this.pomFineSteps,this.displacement?0f:this.pomMinimumLod));
        }

        // x = 有効(0/1)、y = 頂点の法線が弱めた勾配も補うか(0/1)、z = noise を評価する球の半径(m)、w = 評価する octave の重みの下限。
        private void WriteDetailParameters(){
            this.WriteSourceVector(DetailParamsId,new Vector4(this.detailEnabled?1f:0f,this.detailCompensate?1f:0f,(float)MoonDefinition.RadiusMeters,this.detailMinimumWeight));
        }

        private void OnDestroy(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
#endif
            this.Shutdown();
        }
    }
}
