using System;
using Omni.Demos.Bodies;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.Moon{
    /// <summary>
    /// 月の高さを組み立てる差し込み口です。月の共通の部品(<see cref="MoonSurface"/>)と同じ GameObject に付けると、高さの組み立てをデモが受け持てます
    /// (例: EarthToMoon は到着地点の実測標高 SLDEM と基地の地ならしを重ねる)。付けなければ、月全体に共通の組み立て(<see cref="MoonSurface.CreateDefaultHeights"/>)を使います。
    /// </summary>
    public interface IMoonSurfaceHeights{
        /// <summary>
        /// 月全体の標高(<paramref name="basis"/>、pack から届いた高さ。VG の向き。複数のスレッドから呼べる)から、Cell と接地・岩が使う高さの正本を作ります。
        /// </summary>
        /// <param name="rockWeight">方向ごとに岩を置く重み(0..1)。</param>
        PlanetCraterHeightProvider CreateHeights(IPlanetHeightProvider basis,out Func<PlanetDouble3,double> rockWeight);
    }

    /// <summary>
    /// 月の Cell の作り方を変える差し込み口です(足元まで寄るデモ用。例: Moon デモの頂点の変位とメッシュより細かい凹凸の法線)。
    /// 月の共通の部品(<see cref="MoonSurface"/>)と同じ GameObject に付けると使われます。付けなければ共通の作り方(最大 <see cref="MoonSurface.DefaultMaximumLevel"/> 段)です。
    /// </summary>
    public interface IMoonSurfaceCells{
        /// <summary>Cell の最大の階層。</summary>
        int MaximumLevel{get;}
        /// <summary>1 画素あたりの目標の Cell の大きさ(画素)。</summary>
        float TargetPixels{get;}
        /// <summary>Cell と接地が使う高さに、足元の形(頂点の変位など)を足します。足さないなら <paramref name="heights"/> をそのまま返します。</summary>
        IPlanetHeightProvider WrapHeights(PlanetCraterHeightProvider heights);
        /// <summary>Cell ごとの値(色・クレーターの陰影の内側)に、足元の値を足します。足さないなら <paramref name="inner"/> をそのまま返します。</summary>
        IPlanetCellPropertySource WrapCellProperties(IPlanetCellPropertySource inner);
        /// <summary>地形の設定(原点の持ち上げなど)を変えます。高さを渡す前に呼びます。</summary>
        void ConfigureTerrain(PlanetHeightTerrainSource terrain);
    }

    /// <summary>
    /// 月の地面の共通の部品(デモ共通の Prefab Demos/Shared/Moon/Moon.prefab の本体)。月を VG(Virtual Geometry)の地形(同じ GameObject の
    /// <see cref="PlanetHeightTerrainSource"/>)で描きます。月全体の標高と色は pack(StreamingAssets/MoonPacks、LOLA と LROC)を少しずつ読みます(<see cref="MoonSurfaceStreams"/>)。
    /// 高さは、届いた標高に細部と砂の凸凹(月の共通の値 <see cref="BodySurfaceProfiles.Moon"/>)と生成クレーターを重ねたもの。デモは <see cref="IMoonSurfaceHeights"/> で
    /// 場所の固有の層を差し込めます。接地・岩の問い合わせは、細かい格子が届いていない所を常駐する粗い層(<see cref="ResidentLevel"/>)で答えます。
    /// 色は pack の色タイルを材質の複製に置き(同じ Scene に月が 2 つあっても衝突しない)、届くまでは材質の月全体の画像を使います。近くの岩は <see cref="MoonRocks"/>。
    /// 月のローカル座標は VG の向き(+X が経度 0・緯度 0、+Z が東経 90 度、+Y が北極)。2026-11-19 に EarthToMoon の月の部品から共通にした。
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [DefaultExecutionOrder(-80)]
    public sealed class MoonSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>VG の Cell の既定の最大階層(月で 1 辺が約 16 cm、頂点の間隔が約 2.5 mm)と、1 画素あたりの目標の Cell の大きさ(画素)。足元まで寄るデモは <see cref="IMoonSurfaceCells"/> で変えます。</summary>
        public const int DefaultMaximumLevel=24;
        public const float DefaultTargetPixels=4f;
        /// <summary>Cell の頂点を作る 1 フレームの既定の予算(ミリ秒)。待機・受入・録画のロックステップが <see cref="OverrideUpdateBudget"/> で上げます。</summary>
        public const float DefaultBuildMilliseconds=4f;
        /// <summary>生成クレーターの凹みを形状へ入れる、最も細かいメッシュ間隔(m)。これより小さいクレーターはシェーダーの陰影だけです。</summary>
        public const double MinimumMeshSpacingMeters=0.25;
        /// <summary>接地・岩の問い合わせの予備にする常駐する粗い層の階層(約 5.3 km 間隔、384 Cell、約 3.5 MB。2026-11-12 の測定で決めた)。</summary>
        public const int ResidentLevel=3;
        /// <summary>色のゆらぎの強さ(色に掛ける 1 ± この値)。SolarSystem の地表と同じ値。</summary>
        public const float ColorNoiseStrength=.08f;
        /// <summary>岩の複製材質だけ 1 にする、月面の材質のプロパティ。</summary>
        public const string RockFlagProperty=MoonRocks.RockFlagProperty;
        /// <summary>月の基準半径(m)。LOLA と pack の高さの基準。</summary>
        public static double RadiusMeters=>MoonDefinition.RadiusMeters;

        [SerializeField]private Material m_Material;
        [SerializeField]private Material m_RockMaterial;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private TextAsset m_RockShapes;
        /// <summary>pack の読み込みの設定(デモ共通の Demos/Shared/Moon/Configuration/MoonStreamingSettings.asset)。</summary>
        [SerializeField]private MoonStreamingSettings m_StreamingSettings;
        [SerializeField]private bool m_Rocks=true;
        /// <summary>Edit Mode でも地形を用意するか(Timeline のスクラブで本物の地形を見る。既定は Play だけ)。</summary>
        [SerializeField]private bool m_EditModeTerrain;
        /// <summary>描画の止まった背面のタブ(Web 版)でも取得と展開を進めるか。</summary>
        [SerializeField]private bool m_BackgroundPump;

        private PlanetHeightTerrainSource m_Terrain;
        private MoonRocks m_RockField;
        private MoonSurfaceStreams m_Streams;
        private Material m_TerrainMaterialInstance;
        private PlanetCraterHeightProvider m_CellHeights,m_QueryHeights;
        private IPlanetHeightProvider m_CellSurface,m_QuerySurface;
        private IMoonSurfaceCells m_Cells;
        private bool m_InitializeFailed;
        // Edit Mode で足す部品を置く、隠した保存しない GameObject(Play では使わない)。
        private GameObject m_EditHelper;
        private Action m_EditModeRefresh;
        private double m_EditModeBusyUntil;
        private long m_EditModeProgress=-1;
        private double? m_BudgetOverride;
        private string m_ReportedReason;
        private int m_IdleFrames;
        private static readonly int TilesId=Shader.PropertyToID("_E2MoonTiles");

        /// <summary>月面の Cell の高さを同時に計算するワーカーの数。論理コアの半分(2〜16)。</summary>
        public static int TerrainWorkerCount()=>Mathf.Clamp(Environment.ProcessorCount/2,2,16);

        /// <summary>VG の地形の材質と岩の材質の元をビルド時の BRG の依存の収集へ公開します(岩は実行時に複製します)。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination){
            if(this.m_RockMaterial!=null){destination.Add(this.m_RockMaterial);}
        }

        /// <summary>VG の地形の Cell を作る供給元。Start 前は null です。</summary>
        public PlanetHeightTerrainSource Terrain=>this.m_Terrain;
        /// <summary>近くの岩。Start 前と、岩を使わないときは null です。</summary>
        public MoonRocks Rocks=>this.m_RockField;
        /// <summary>常駐する粗い層。Start 前は null です。</summary>
        public ResidentCellHeights ResidentHeights=>this.m_Streams?.Resident;
        /// <summary>現在の地形の診断値。地形が未初期化なら既定値(IsSettled は false)です。</summary>
        public PlanetTerrainDiagnostics Diagnostics=>PlanetTerrainDiagnostics.Read(this.m_Terrain);
        /// <summary>視点(月と同じ親空間の Logical Transform)。設定が無ければ Main Camera の Logical Transform を使います。</summary>
        public L.Transform Viewer{get=>this.m_Viewer;set=>this.m_Viewer=value;}
        /// <summary>接地・岩が使う地形の正本(生成クレーターの凹みを含む。届いていない所は常駐する粗い層で答える)。Start 前は null です。</summary>
        public PlanetCraterHeightProvider HeightSource=>this.m_QueryHeights;
        /// <summary>VG の Cell を作る地形の正本(届いていない所は NaN)。Start 前は null です。</summary>
        public PlanetCraterHeightProvider CellHeightSource=>this.m_CellHeights;
        /// <summary>Cell が描く高さ(足元の形の差し込み <see cref="IMoonSurfaceCells.WrapHeights"/> を含む。届いていない所は NaN)。</summary>
        public IPlanetHeightProvider CellSurfaceHeights=>this.m_CellSurface;
        /// <summary>接地が使う高さ(足元の形を含む。届いていない所は常駐する粗い層で答える)。</summary>
        public IPlanetHeightProvider SurfaceHeights=>this.m_QuerySurface;
        /// <summary>pack の読み込みと地形への接続。用意する前は null です。</summary>
        public MoonSurfaceStreams Streams=>this.m_Streams;
        /// <summary>pack の読み込みの設定。</summary>
        public MoonStreamingSettings Settings=>this.m_StreamingSettings;
        /// <summary>地形を用意し終えたか。</summary>
        public bool Initialized=>this.m_Streams!=null&&this.m_CellSurface!=null;
        /// <summary>Cell の最大の階層(差し込みが無ければ <see cref="DefaultMaximumLevel"/>)。</summary>
        public int MaximumLevel=>this.m_Cells?.MaximumLevel??DefaultMaximumLevel;
        /// <summary>Edit Mode でも地形を用意するか。</summary>
        public bool EditModeTerrain{get=>this.m_EditModeTerrain;set=>this.m_EditModeTerrain=value;}
        /// <summary>背面のタブでも読み込みを進めるか。</summary>
        public bool BackgroundPump{get=>this.m_BackgroundPump;set=>this.m_BackgroundPump=value;}
        /// <summary>近くの岩を使うか(用意する前に決めます)。</summary>
        public bool RocksEnabled{get=>this.m_Rocks;set=>this.m_Rocks=value;}

        /// <summary>Prefab と Scene を作る道具から、月面に必要な資産の参照を設定します。</summary>
        /// <param name="streamingSettings">pack の読み込みの設定。</param>
        /// <param name="terrainMaterial">VG の地形の材質(LunarTerrainVG.vgshader を使う LunarTerrain.mat)。</param>
        /// <param name="rockMaterial">岩の材質の元(LunarRockLit を使う LunarSurface.mat)。実行時に複製して <see cref="RockFlagProperty"/>=1 にします。</param>
        /// <param name="viewer">視点の Logical Transform(月と同じ親空間)。null なら Main Camera を使います。</param>
        /// <param name="rockShapes">岩の型(moon-rock-shapes.json)。null なら 20 面体です。</param>
        public void Configure(MoonStreamingSettings streamingSettings,Material terrainMaterial,Material rockMaterial,L.Transform viewer,TextAsset rockShapes){
            this.m_StreamingSettings=streamingSettings;this.m_Material=terrainMaterial;this.m_RockMaterial=rockMaterial;this.m_Viewer=viewer;this.m_RockShapes=rockShapes;
        }

        /// <summary>月全体に共通の高さの組み立て: 届いた標高 → 細部・砂 → 生成クレーター。岩はどこにでも置く。</summary>
        public static PlanetCraterHeightProvider CreateDefaultHeights(IPlanetHeightProvider basis,out Func<PlanetDouble3,double> rockWeight){
            PlanetAmplifiedHeightProvider regolith=MoonHeightLayers.AddDetail(basis,MoonDefinition.MinimumWavelengthMeters,out _);
            rockWeight=_=>1.0;
            return PlanetCraterHeightProvider.Create(regolith,new PlanetCraterField(MoonDefinition.RadiusMeters,MoonDefinition.CraterSettings),MinimumMeshSpacingMeters);
        }

        private void Awake(){
            if(Application.isPlaying){this.Initialize();}
        }

        // Enter Play Mode で Scene を読み直さない設定では、Awake が保存した設定の復元より前に走ることがある。Start でも(未初期化なら)初期化する。
        private void Start(){
            if(Application.isPlaying){this.Initialize();}
        }

        /// <summary>地形を用意します(既に用意していれば何もしない)。Play では Awake/Start が、Edit Mode では <see cref="EditModeTerrain"/> のとき OnEnable が呼びます。</summary>
        public void Initialize(){
            if(this.m_Streams!=null||this.m_InitializeFailed){return;}
            if(this.m_StreamingSettings==null||this.m_Material==null){
                Debug.LogError("[Moon] 月面の参照(読み込みの設定・材質)が不足しています。月の Prefab(MoonPrefabBuilder)か、Scene を作る道具を実行してください。",this);
                this.m_InitializeFailed=true;return;
            }
            this.m_Terrain=this.GetComponent<PlanetHeightTerrainSource>();
            if(this.m_Terrain==null||this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){
                Debug.LogError("[Moon] 月に PlanetHeightTerrainSource と OmniPlanetPlacement がありません。",this);
                this.m_InitializeFailed=true;return;
            }
            if(this.m_Viewer==null){
                Camera main=Camera.main;
                if(main!=null){this.m_Viewer=main.GetComponent<L.Transform>();}
            }
            // Edit Mode では、足す部品(読み込みを進める・高さと色をつなぐ)を隠した保存しない GameObject に置く(Scene に保存されず、変更扱いにもならない)。
            GameObject owner=this.gameObject;
            if(!Application.isPlaying){
                this.m_EditHelper=new GameObject("Moon edit-mode streaming"){hideFlags=HideFlags.HideAndDontSave};
                owner=this.m_EditHelper;
            }
            this.m_Streams=MoonSurfaceStreams.Create(owner,this.m_StreamingSettings,this.m_Terrain,this.m_BackgroundPump,ResidentLevel);
            var streamed=this.m_Streams.StreamedHeights;
            IMoonSurfaceHeights layers=this.GetComponent<IMoonSurfaceHeights>();
            this.m_Cells=this.GetComponent<IMoonSurfaceCells>();
            Func<PlanetDouble3,double> rockWeight;
            // Cell を作る正本(届いていない所は NaN で、偽の高さで作らない)と、接地・岩の正本(届いていない所は常駐する粗い層で答える)。
            if(layers!=null){
                this.m_CellHeights=layers.CreateHeights(streamed,out _);
                this.m_QueryHeights=layers.CreateHeights(new PlanetFallbackHeightProvider(streamed,this.m_Streams.Resident),out rockWeight);
            }else{
                this.m_CellHeights=CreateDefaultHeights(streamed,out _);
                this.m_QueryHeights=CreateDefaultHeights(new PlanetFallbackHeightProvider(streamed,this.m_Streams.Resident),out rockWeight);
            }
            this.m_CellSurface=this.m_Cells!=null?this.m_Cells.WrapHeights(this.m_CellHeights):this.m_CellHeights;
            this.m_QuerySurface=this.m_Cells!=null?this.m_Cells.WrapHeights(this.m_QueryHeights):this.m_QueryHeights;
            // 色: pack の色タイルを Cell ごとに読み(届くまでは材質の月全体の画像)、色画像より細かい帯域に色のゆらぎを掛ける。
            // タイルの配列は材質の複製に置く(元の材質の資産を書き換えない)。生成クレーターの陰影へ、高さと同じクレーターの場の値を渡す。
            IPlanetCellPropertySource color=new PlanetNoiseColorSource(this.m_Streams.Connector.Tiles,RadiusMeters,MoonDefinition.AlbedoSourceMeters,ColorNoiseStrength,
                BodySurfaceProfiles.Moon.ColorSeed,this.m_Terrain.PoolCapacity);
            if(this.m_Cells!=null){color=this.m_Cells.WrapCellProperties(color);}
            this.m_Terrain.CellProperties=new PlanetCraterShadingSource(color,this.m_CellHeights.Field,this.m_Terrain.PoolCapacity);
            this.m_TerrainMaterialInstance=new Material(this.m_Material){name=this.m_Material.name+" (Instance)",hideFlags=HideFlags.DontSave};
            this.m_TerrainMaterialInstance.SetTexture(TilesId,this.m_Streams.TileCache.Texture);
            this.m_Terrain.Material=this.m_TerrainMaterialInstance;
            this.m_Terrain.BuildMillisecondsPerFrame=this.m_BudgetOverride.HasValue?(float)this.m_BudgetOverride.Value:DefaultBuildMilliseconds;
            this.m_Terrain.WorkerCount=TerrainWorkerCount();
            this.m_Cells?.ConfigureTerrain(this.m_Terrain);
            this.m_Terrain.Configure(this.m_CellSurface,(float)RadiusMeters,this.MaximumLevel,this.m_Cells?.TargetPixels??DefaultTargetPixels);
            if(Application.isPlaying&&this.m_Rocks&&this.m_RockMaterial!=null){
                this.m_RockField=this.GetComponent<MoonRocks>();
                if(this.m_RockField==null){this.m_RockField=this.gameObject.AddComponent<MoonRocks>();}
                // 岩は接地と同じ正本と、岩を置く重みを使う。分布とシードは月の共通の値。
                this.m_RockField.Initialize(this.m_QueryHeights,rockWeight,RadiusMeters,BodySurfaceProfiles.Moon.Rocks,this.m_RockMaterial,this.m_Viewer,ParseRockShapes(this.m_RockShapes));
            }
            Debug.Log("[Moon] VG terrain: Moon packs (level "+MoonDefinition.PackMaximumLevel+", resident level "+ResidentLevel+", maximum level "+this.MaximumLevel+") + "+
                (layers!=null?layers.GetType().Name:"detail/regolith/craters")+(this.m_Cells!=null?" + "+this.m_Cells.GetType().Name:"")+".",this);
        }

        private void OnEnable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged+=this.OnPlayModeStateChanged;
            if(!Application.isPlaying&&this.m_EditModeTerrain){this.Initialize();this.KeepEditModeUpdating(3);}
#endif
        }

        private void OnDisable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            // Edit Mode: スクリプトの読み直し・Scene を閉じるときは、読み込みと GPU の資源を Editor に残さない。
            if(!Application.isPlaying){this.Shutdown();}
#endif
        }

#if UNITY_EDITOR
        // Play へ入るとき Scene を読み直さない設定では OnDisable が呼ばれないので、Edit Mode で用意した物をここで片付ける(Play では Awake/Update が用意し直す)。
        private void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange change){
            if(change==UnityEditor.PlayModeStateChange.ExitingEditMode&&this!=null){this.Shutdown();}
        }
#endif

        /// <summary>
        /// Edit Mode のスクラブで、地形の高さが届いていなかった姿勢を、届いたら置き直す依頼(周回のツアーが出す)。null で取り消す。
        /// </summary>
        public void RequestEditModeRefresh(Action refresh){
            this.m_EditModeRefresh=refresh;
            if(refresh!=null){this.KeepEditModeUpdating(3);}
        }

        private void Update(){
            if(Application.isPlaying){
                // Edit Mode で用意した物を Play へ入る前に片付けたとき(Scene を読み直さない設定)は、ここで用意し直す。
                if(this.m_Streams==null){this.Initialize();}
            }
#if UNITY_EDITOR
            else{this.UpdateEditMode();}
#endif
            if(this.m_Terrain==null||this.m_Streams==null){return;}
            this.m_Streams.Tick();
            // 視点の真下の細かい格子を確保し続ける(接地・岩が読む。Cell を作らない利用者は毎フレーム確保を更新する)。
            if(this.m_Streams.Connector?.Source!=null&&this.m_Viewer!=null&&
               MoonLogical.TryToLocal(this.m_Viewer.LocalPosition,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){
                double length=Math.Sqrt(x*x+y*y+z*z);
                if(length>0){this.m_Streams.Connector.Source.RequestGridAt(x/length,y/length,z/length,1f);}
            }
            if(!Application.isPlaying){return;}
            // VG が月を描けない理由(Renderer に描画 Feature が無い・非対応の API・buffer 不足など)を、変わったときに 1 回だけ警告へ出します。
            string reason=this.m_Terrain.LastError;
            Camera camera=Camera.main;
            if(string.IsNullOrEmpty(reason)&&camera!=null){reason=this.m_Terrain.UnsupportedReason(camera);}
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.UsedSlots==0&&++this.m_IdleFrames==300){reason="Cell が一度も選ばれません。使っている Renderer に VG の描画 Feature(Virtual Geometry)があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[Moon] VG: "+reason,this);
        }

#if UNITY_EDITOR
        /// <summary>
        /// Edit Mode の 1 フレーム: 姿勢の置き直しの依頼を試し、読み込みと組み立てが進んでいる間(と、その後の少しの間)だけ次のフレームを頼む。
        /// 進まなくなったら頼まない(Editor を回し続けない)。
        /// </summary>
        private void UpdateEditMode(){
            if(this.m_Streams==null){return;}
            if(this.m_EditModeRefresh!=null){Action refresh=this.m_EditModeRefresh;this.m_EditModeRefresh=null;refresh();}
            Omni.Streaming.StreamingStats stats=this.m_Streams.Streaming.Host.GetStats();
            long progress=stats.Resident*31+stats.Pending*7+(this.m_Terrain!=null?this.m_Terrain.LastDrawnCells*3+this.m_Terrain.PendingGeneration+this.m_Terrain.LastNotReadyCells*5:0);
            if(progress!=this.m_EditModeProgress){this.m_EditModeProgress=progress;this.KeepEditModeUpdating(2);}
            if(this.m_EditModeRefresh!=null||UnityEditor.EditorApplication.timeSinceStartup<this.m_EditModeBusyUntil){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
        }
#endif

        private void KeepEditModeUpdating(double seconds){
#if UNITY_EDITOR
            if(Application.isPlaying){return;}
            this.m_EditModeBusyUntil=Math.Max(this.m_EditModeBusyUntil,UnityEditor.EditorApplication.timeSinceStartup+seconds);
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
        }

        /// <summary>用意した物を全て片付け、もう一度 <see cref="Initialize"/> できる状態へ戻します。</summary>
        private void Shutdown(){
            this.m_EditModeRefresh=null;this.m_EditModeProgress=-1;this.m_EditModeBusyUntil=0;
            if(this.m_Terrain!=null&&this.m_Terrain.CellProperties is PlanetCraterShadingSource){this.m_Terrain.CellProperties=null;}
            this.m_Streams?.Dispose();this.m_Streams=null;
            if(!Application.isPlaying&&this.m_Terrain!=null){
                // Edit Mode では、用意する前と同じ高さ 0 の球へ戻す(片付けた高さを使い続けない)。
                this.m_Terrain.Configure(PlanetZeroHeightProvider.Instance,(float)RadiusMeters,this.MaximumLevel,DefaultTargetPixels);
            }
            if(this.m_EditHelper!=null){DestroyImmediate(this.m_EditHelper);this.m_EditHelper=null;}
            if(this.m_TerrainMaterialInstance!=null){
                if(Application.isPlaying){Destroy(this.m_TerrainMaterialInstance);}else{DestroyImmediate(this.m_TerrainMaterialInstance);}
                this.m_TerrainMaterialInstance=null;
            }
            this.m_CellHeights=null;this.m_QueryHeights=null;this.m_CellSurface=null;this.m_QuerySurface=null;this.m_Cells=null;
            this.m_InitializeFailed=false;
        }

        private void OnDestroy(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
#endif
            this.Shutdown();
        }

        /// <summary>
        /// 地形の Cell を作る 1 フレームの予算(ミリ秒)を一時的に変えます。再生開始前の待機・受入撮影・録画のロックステップの間だけ上げ、null で既定値へ戻します。
        /// 収束後の形状は予算に依存しません。
        /// </summary>
        public void OverrideUpdateBudget(double? milliseconds){
            double value=DefaultBuildMilliseconds;
            if(milliseconds.HasValue){value=milliseconds.Value;}
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_BudgetOverride=milliseconds;
            if(this.m_Terrain!=null){this.m_Terrain.BuildMillisecondsPerFrame=(float)value;}
        }

        /// <summary>現在の Cell を作る予算(ミリ秒)です。</summary>
        public double UpdateBudgetMilliseconds=>this.m_BudgetOverride??DefaultBuildMilliseconds;

        [Serializable]
        private sealed class RockShapeFile{
            public float[] flat=Array.Empty<float>();
        }
        /// <summary>岩の型(12 頂点 × 3 成分の平らな配列)を読みます。null または空なら null(20 面体)です。</summary>
        public static Vector3[][] ParseRockShapes(TextAsset file){
            if(file==null){return null;}
            float[] flat=JsonUtility.FromJson<RockShapeFile>(file.text).flat;
            if(flat.Length==0||flat.Length%36!=0){throw new ArgumentException("岩の型の値の数が不正です: "+flat.Length);}
            var shapes=new Vector3[flat.Length/36][];
            for(int i=0;i<shapes.Length;i++){
                shapes[i]=new Vector3[12];
                for(int j=0;j<12;j++){
                    int k=i*36+j*3;
                    shapes[i][j]=new Vector3(flat[k],flat[k+1],flat[k+2]);
                }
            }
            return shapes;
        }

        /// <summary>共通の Logical 親空間のカメラ位置を、月面の標高 + clearance(m)以上へ拘束します。足元の高さが届いていなければ、位置を変えません。</summary>
        public L.Vector3 ClampParentSpacePosition(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            PlanetDouble3 point=ToLocalSurfacePosition(position,pose);
            double length=point.Length;
            if(length==0||this.m_QuerySurface==null){return position;}
            PlanetDouble3 unit=point/length;
            double ground=this.m_QuerySurface.SampleHeightMeters(unit.X,unit.Y,unit.Z,0);
            if(!double.IsFinite(ground)){return position;}
            double target=RadiusMeters+ground+clearance;
            if(length>=target){return position;}
            // 親空間での差分を拡大するだけなので、巨大な絶対座標を float へ変換しません。
            return ScaleAround(pose.LocalPosition,position,target/length);
        }

        /// <summary>描画・岩・接地と同じ地形の正本から、親空間の位置の地表からの高さ(m)を返します。足元の高さが届いていなければ NaN です。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            PlanetDouble3 point=ToLocalSurfacePosition(position,this.GetComponent<L.Transform>());
            double length=point.Length;
            if(length==0){throw new InvalidOperationException("月の中心では地表からの高さを定義できません。");}
            if(this.m_QuerySurface==null){return double.NaN;}
            PlanetDouble3 unit=point/length;
            return length-(RadiusMeters+this.m_QuerySurface.SampleHeightMeters(unit.X,unit.Y,unit.Z,0));
        }

        /// <summary>方向を保ち、描画と同じ地表から指定の距離(m)の親空間の位置へ投影します。歩くときの接地に使います。</summary>
        public L.Vector3 SetParentSpaceSurfaceClearance(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            PlanetDouble3 point=ToLocalSurfacePosition(position,pose);
            double length=point.Length;
            if(length==0){throw new InvalidOperationException("月の中心では地表へ投影できません。");}
            if(this.m_QuerySurface==null){throw new InvalidOperationException("月面の高さがまだ準備できていません。");}
            PlanetDouble3 projected=PlanetHeightClearance.SetClearanceMeters(point,this.m_QuerySurface,RadiusMeters,clearance);
            return ScaleAround(pose.LocalPosition,position,projected.Length/length);
        }

        private readonly Plane[] m_PredictionPlanes=new Plane[6];
        /// <summary>先読みが選んでよい、生成済みの Cell から先の段数(<see cref="PlanetLayerSource.PredictionLevelsBeyondGenerated"/>)。</summary>
        public const int PrefetchLevelsBeyondGenerated=1;
        /// <summary>
        /// 先の視点(<paramref name="position"/>・<paramref name="rotation"/>、カメラと同じ親空間)で見える Cell を、低い優先度で前もって作らせます
        /// (VG の <see cref="PlanetLayerSource.Predict"/>)。描画・選択の履歴は変えません。先の視点が作れないときは何もしません。
        /// </summary>
        public PlanetPredictionResult Prefetch(L.Vector3 position,L.Quaternion rotation,Camera camera,double secondsAhead){
            if(this.m_Terrain==null||this.m_Terrain.Selector==null||camera==null||camera.scaledPixelHeight<1||camera.scaledPixelWidth<1){return default;}
            var pose=this.GetComponent<L.Transform>();
            if(!MoonLogical.TryToLocal(position,pose,out double x,out double y,out double z)){return default;}
            // 向きは float で足りる(位置は Logical のまま選択へ渡す)。
            Quaternion local=Quaternion.Inverse(MoonLogical.UnityRotation(pose.LocalRotation))*MoonLogical.UnityRotation(rotation);
            float near=Mathf.Max(.001f,camera.nearClipPlane);
            float far=Mathf.Max(near*2,(float)(Math.Sqrt(x*x+y*y+z*z)+RadiusMeters*3));
            float aspect=(float)camera.scaledPixelWidth/camera.scaledPixelHeight;
            Matrix4x4 projection=Matrix4x4.Perspective(camera.fieldOfView,aspect,near,far);
            GeometryUtility.CalculateFrustumPlanes(projection,this.m_PredictionPlanes);
            float scale=camera.scaledPixelHeight/(2*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f));
            // 月ローカル → カメラ空間(Unity のカメラ空間は -Z が前)。カメラは原点。
            Matrix4x4 toCamera=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(local));
            var view=new PlanetSelectionView(MoonLogical.Local(x,y,z),this.m_Terrain.Selector.LogicalRadius,toCamera,Vector3.zero,1,this.m_PredictionPlanes,scale,near,false,true);
            this.m_Terrain.PredictionEnabled=true;
            // 月の高さの供給元は Cell ごとの高さの範囲を返さないので、生成済みの Cell の 1 段先までに限る。
            this.m_Terrain.PredictionLevelsBeyondGenerated=PrefetchLevelsBeyondGenerated;
            return this.m_Terrain.Predict(in view,(float)(1/(1+Math.Max(0,secondsAhead))));
        }

        /// <summary>先読みの要求を取り消します(シーク・自由視点・再生の停止)。作り終わった Cell は消しません。</summary>
        public void CancelPrefetch(){this.m_Terrain?.CancelPrediction();}

        private static PlanetDouble3 ToLocalSurfacePosition(L.Vector3 position,L.Transform pose){
            if(!MoonLogical.TryToLocal(position,pose,out double x,out double y,out double z)){throw new InvalidOperationException("月のローカル座標へ変換できません。");}
            return new PlanetDouble3(x,y,z);
        }

        /// <summary>中心 <paramref name="center"/> から <paramref name="position"/> への差分を <paramref name="factor"/> 倍した位置(Logical のまま計算)。</summary>
        private static L.Vector3 ScaleAround(L.Vector3 center,L.Vector3 position,double factor){
            if(!L.Vector3.TrySubtract(position,center,out L.Vector3 delta)||!L.Vector3.TryScale(delta,MoonLogical.Number(factor),out L.Vector3 scaled)||!L.Vector3.TryAdd(center,scaled,out L.Vector3 result)){
                throw new ArithmeticException("月面の位置を計算できません。");
            }
            return result;
        }
    }
}
