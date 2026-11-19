using System;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon{
    /// <summary>
    /// Moon デモの足元の差し込み。デモ共通の月(Prefab Demos/Shared/Moon/Moon.prefab の写し、<see cref="MoonSurface"/>)に付け、目の高さ 1 cm まで寄るための作り方を足す。
    /// <list type="bullet">
    /// <item>高さ: 届いた標高 + 細部 + 砂(最短の波長 30 µm)+ 生成クレーター(凹みは 5 cm 間隔まで)。<see cref="IMoonSurfaceHeights"/>。</item>
    /// <item>Cell: 最大 <see cref="MoonDefinition.MaximumLevel"/> 段、粗い高さの絵を頂点の本物の高さにする(頂点の変位、<see cref="MoonPomDisplacementProvider"/>、山谷の差 3 cm)、
    /// メッシュより細かい凹凸の法線(<see cref="MoonCellProperties"/> と _MoonDetailParams)、原点を地面の高さまで持ち上げる。<see cref="IMoonSurfaceCells"/>。</item>
    /// <item>初回の色の先読み、Web 版の URL の調整(moon-pixels・moon-occlusion・moon-frustum・moon-detail・moon-displace・moon-displace-range)。</item>
    /// </list>
    /// POM(視差で凹みを見せる描き方)は使わない(2026-11-19 の利用者の判断: 比較の B「頂点の変位・POM なし」が軽く、Prefab へまとめやすい)。
    /// 読み込み・高さの接続・色・Edit Mode の地形は <see cref="MoonSurface"/> が受け持つ。周回・HUD・自動化はこの部品の窓口を使う。
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [DefaultExecutionOrder(-90)]
    [RequireComponent(typeof(MoonSurface))]
    public sealed class MoonStreamingSetup:MonoBehaviour,IMoonSurfaceHeights,IMoonSurfaceCells{
        // 粗い高さの絵(RHalf、ミップ全段つきの生のバイト列。MoonPomHeightBuilder が作る)。頂点の変位に使う。
        // Resources に置くと月を使わないデモの Player にも入るので、Moon デモの Scene のこの部品から参照する。
        [SerializeField] private TextAsset pomHeight;

        private MoonSurface surface;
        private MoonInitialColorInterest initialColorInterest;
        private bool initialColorComplete;
        private MoonPomHeightField heightField;
        private bool heightFieldFailed;
        private PlanetAmplifiedHeightProvider detail,regolith;
        private MoonGeometrySurface geometry;
        private PlanetHeightTerrainSource geometryTerrain;
        private bool displacement=MoonDefinition.DisplacementDefault;
        private float displacementRange=(float)MoonDefinition.DisplacementRangeMeters;
        private bool detailEnabled=true;
        private bool detailCompensate=true;
        private float detailMinimumWeight=MoonDefinition.DetailMinimumWeight;
        private static readonly int DetailParamsId=Shader.PropertyToID("_MoonDetailParams");

        // Moon の受入の観測用。値は Unity 起動後の単調時刻で、未到達は -1。
        public double InitializeStarted{get;private set;}=-1;
        public double StreamingFactoryCompleted{get;private set;}=-1;
        public double GeometryConfigureCompleted{get;private set;}=-1;

        /// <summary>デモ共通の月の部品。</summary>
        public MoonSurface Surface{get{if(this.surface==null){this.surface=this.GetComponent<MoonSurface>();}return this.surface;}}
        public MoonStreaming Streaming=>this.Surface!=null?this.Surface.Streams?.Streaming:null;
        public PlanetHeightTerrainSource Terrain=>this.Initialized?this.GetComponent<PlanetHeightTerrainSource>():null;
        /// <summary>周回・HUD・受入が使う地面。</summary>
        public MoonGeometrySurface Geometry{get{
            PlanetHeightTerrainSource terrain=this.Terrain;
            if(terrain==null){return null;}
            if(this.geometry==null||this.geometryTerrain!=terrain){this.geometry=new MoonSurfaceGeometry(terrain);this.geometryTerrain=terrain;}
            return this.geometry;
        }}
        public StreamedCellHeightSource HeightSource=>this.Surface!=null&&this.Surface.Streams?.Connector!=null?this.Surface.Streams.Connector.Source:null;
        /// <summary>Cell が描く高さ(頂点の変位を含む。届いていない所は NaN)。</summary>
        public IPlanetHeightProvider Heights=>this.Surface!=null?this.Surface.CellSurfaceHeights:null;
        public CellTileCache TileCache=>this.Surface!=null?this.Surface.Streams?.TileCache:null;
        public StreamedCellTileSource Tiles=>this.Surface!=null&&this.Surface.Streams?.Connector!=null?this.Surface.Streams.Connector.Tiles:null;
        public MoonStreamingSettings Settings=>this.Surface!=null?this.Surface.Settings:null;
        public bool Initialized=>this.Surface!=null&&this.Surface.Initialized;
        public bool InitialColorRequestsActive=>this.initialColorInterest!=null;
        /// <summary>粗い高さが Cell の頂点の本物の高さか(起動時に決まる。Cell の頂点を作り直すので、実行中は替えない)。</summary>
        public bool Displacement=>this.displacement&&this.heightField!=null;
        /// <summary>頂点の変位の山谷の差(m)。起動引数 -moonDisplaceRange、URL の moon-displace-range で替えられる(実寸は <see cref="MoonDefinition.PomPhysicalRangeMeters"/>)。</summary>
        public float DisplacementRange=>this.displacementRange;
        /// <summary>メッシュより細かい凹凸(形と同じ関数の、メッシュが落とした octave を画素の法線へ足す)が有効か。検査で有無を切り替える。</summary>
        public bool DetailEnabled{get=>this.detailEnabled;set=>this.detailEnabled=value;}
        /// <summary>頂点の法線(2 quad 幅の中心差分)が弱めた、メッシュに入っている octave の勾配も補うか。</summary>
        public bool DetailCompensate{get=>this.detailCompensate;set=>this.detailCompensate=value;}
        /// <summary>評価する octave の重みの下限(0〜1)。メッシュにほぼ入っている octave を省いて負荷を抑える。</summary>
        public float DetailMinimumWeight{get=>this.detailMinimumWeight;set=>this.detailMinimumWeight=Mathf.Clamp01(value);}

        /// <summary>粗い高さの絵を設定します(Scene を作る道具が呼ぶ)。</summary>
        public void ConfigurePom(TextAsset coarse){this.pomHeight=coarse;this.heightField=null;this.heightFieldFailed=false;}

        /// <summary>月を用意します(<see cref="MoonSurface.Initialize"/>)。</summary>
        public void Initialize(){
            this.ResolveOptions();
            this.Surface?.Initialize();
            this.ObserveInitialized();
        }

        /// <summary>Edit Mode のスクラブで、地形の高さが届いていなかった姿勢を、届いたら置き直す依頼(<see cref="MoonOrbitTour"/> が出す)。</summary>
        public void RequestEditModeRefresh(Action refresh){this.Surface?.RequestEditModeRefresh(refresh);}

        // MoonSurface(-80)より先に起動の指定を読む(高さと Cell の作り方は MoonSurface の用意の中で使う)。
        private void Awake(){this.ResolveOptions();}
        private void OnEnable(){this.ResolveOptions();}

        private void ResolveOptions(){
            if(this.InitializeStarted<0){this.InitializeStarted=Time.realtimeSinceStartupAsDouble;}
            this.displacement=ResolveDisplacement();
            this.displacementRange=ResolveDisplacementRange();
            if(MoonWebQuery.Get("moon-detail")=="0"){this.detailEnabled=false;}
        }

        private void Update(){
            this.ObserveInitialized();
            if(!Application.isPlaying){return;}
            if(this.initialColorInterest==null&&!this.initialColorComplete&&this.Streaming!=null&&(this.Settings==null||this.Settings.InitialColorPrefetch)){
                this.initialColorInterest=new MoonInitialColorInterest(this.Streaming.Host);
            }
            if(this.initialColorInterest!=null&&this.initialColorInterest.Update()){
                this.initialColorComplete=true;this.initialColorInterest.Dispose();this.initialColorInterest=null;
            }
        }

        private void ObserveInitialized(){
            if(this.Streaming!=null&&this.StreamingFactoryCompleted<0){this.StreamingFactoryCompleted=Time.realtimeSinceStartupAsDouble;}
            if(this.Initialized&&this.GeometryConfigureCompleted<0){this.GeometryConfigureCompleted=Time.realtimeSinceStartupAsDouble;}
            if(!this.Initialized&&this.GeometryConfigureCompleted>=0){
                // Edit Mode で片付けた後は、次の用意を測り直す。
                this.InitializeStarted=Time.realtimeSinceStartupAsDouble;this.StreamingFactoryCompleted=-1;this.GeometryConfigureCompleted=-1;
            }
        }

        private void OnDisable(){
            this.initialColorInterest?.Dispose();this.initialColorInterest=null;
        }

        // ── IMoonSurfaceHeights ──

        public PlanetCraterHeightProvider CreateHeights(IPlanetHeightProvider basis,out Func<PlanetDouble3,double> rockWeight){
            // 実データの帯域の限界(2 quad の波長)より短い細部を足す。さらに波長 1 m 以下の砂(目の高さ 1 cm まで寄るので、砂の最短の波長は 30 µm)。
            this.regolith=MoonHeightLayers.AddDetail(basis,MoonDefinition.RegolithMinimumWavelengthMeters,out this.detail);
            rockWeight=_=>1.0;
            // 生成クレーター(月全体の共通部品)。凹みはメッシュで表せる大きさ(最小の直径 0.5 m も凹ませる 5 cm 間隔)まで、細かいものは shader の陰影。
            return PlanetCraterHeightProvider.Create(this.regolith,new PlanetCraterField(MoonDefinition.RadiusMeters,MoonDefinition.CraterSettings),MoonDefinition.CraterMinimumSpacingMeters);
        }

        // ── IMoonSurfaceCells ──

        public int MaximumLevel=>MoonDefinition.MaximumLevel;

        /// <summary>目標の画素。Web 版の確認用に URL の moon-pixels=N で替えられる(欠けの発生率と Cell 数・階層の関係を調べる)。</summary>
        public float TargetPixels{get{
            string pixels=MoonWebQuery.Get("moon-pixels");
            if(!string.IsNullOrEmpty(pixels)&&float.TryParse(pixels,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float parsed)&&parsed>=1f&&parsed<=64f){return parsed;}
            return MoonDefinition.TargetPixels;
        }}

        public IPlanetHeightProvider WrapHeights(PlanetCraterHeightProvider heights){
            if(!this.displacement||!this.LoadHeightField()){return heights;}
            return new MoonPomDisplacementProvider(heights,this.heightField,MoonDefinition.PomPeriodMeters,this.displacementRange);
        }

        public IPlanetCellPropertySource WrapCellProperties(IPlanetCellPropertySource inner){
            // メッシュより細かい凹凸: 形と同じ 2 層の、メッシュの間隔では表せない octave を shader が画素ごとに足す(Cell ごとの格子の原点を書く)。
            return new DetailCellProperties(this,new MoonCellProperties(inner,MoonDefinition.PomPeriodMeters,this.detail,this.regolith));
        }

        public void ConfigureTerrain(PlanetHeightTerrainSource terrain){
            // 全ての Cell が原点を地表の高さまで持ち上げる(目の高さ 1 cm の画素 0.0145 mm より float の刻みが粗くならないように)。
            terrain.HeightShiftThreshold=MoonDefinition.HeightShiftThresholdMeters;
            // Web 版の確認用: URL の moon-occlusion=0 / moon-frustum=0 で、GPU のオクルージョンカリング / 視錐台カリングを切る。
            if(MoonWebQuery.Get("moon-occlusion")=="0"){terrain.EnableOcclusionCulling=false;}
            if(MoonWebQuery.Get("moon-frustum")=="0"){terrain.EnableFrustumCulling=false;}
        }

        private bool LoadHeightField(){
            if(this.heightField!=null){return true;}
            if(this.heightFieldFailed){return false;}
            if(this.pomHeight==null){
                Debug.LogError("[Moon] 粗い高さの絵(MoonPomHeight)が MoonStreamingSetup にありません。頂点の変位を使わずに描きます。",this);
                this.heightFieldFailed=true;return false;
            }
            try{
                this.heightField=new MoonPomHeightField(this.pomHeight.bytes,MoonDefinition.PomTextureSize);
                return true;
            }catch(Exception error){
                Debug.LogError("[Moon] 粗い高さの絵を読めません("+error.Message+")。頂点の変位を使わずに描きます。",this);
                this.heightFieldFailed=true;return false;
            }
        }

        /// <summary>x = 有効(0/1)、y = 頂点の法線が弱めた勾配も補う(0/1)、z = noise を評価する球の半径(m)、w = 評価する octave の重みの下限。</summary>
        private Vector4 DetailParameters=>new Vector4(this.detailEnabled?1f:0f,this.detailCompensate?1f:0f,(float)MoonDefinition.RadiusMeters,this.detailMinimumWeight);

        /// <summary>Cell ごとの値に、メッシュより細かい凹凸の値と初回の色の先読みの記録を足す。</summary>
        private sealed class DetailCellProperties:IPlanetCellPropertySource{
            private readonly MoonStreamingSetup owner;
            private readonly IPlanetCellPropertySource inner;
            public DetailCellProperties(MoonStreamingSetup owner,IPlanetCellPropertySource inner){this.owner=owner;this.inner=inner;}
            public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
                this.inner.WriteProperties(in key,priority,block);
                this.owner.initialColorInterest?.RecordGeometryRequest();
                block.SetVector(DetailParamsId,this.owner.DetailParameters);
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

        // 頂点の変位にするか: 起動引数 -moonDisplace / -moonNoDisplace、URL の moon-displace=0/1、なければ既定。
        private static bool ResolveDisplacement(){
            string[] arguments=Environment.GetCommandLineArgs();
            if(Array.IndexOf(arguments,"-moonNoDisplace")>=0){return false;}
            if(Array.IndexOf(arguments,"-moonDisplace")>=0){return true;}
            string query=MoonWebQuery.Get("moon-displace");
            if(query=="1"){return true;}
            if(query=="0"){return false;}
            return MoonDefinition.DisplacementDefault;
        }
    }
}
