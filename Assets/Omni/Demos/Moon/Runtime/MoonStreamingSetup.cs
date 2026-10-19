using System;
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
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-80)]
    public sealed class MoonStreamingSetup:MonoBehaviour{
        [SerializeField] private MoonStreamingSettings settings;
        [SerializeField] private Material material;

        private MoonStreaming streaming;
        private PlanetHeightTerrainSource terrain;
        private StreamedTerrainConnector connector;
        private IPlanetHeightProvider heights;
        private CellTileCache tileCache;
        private static readonly int TilesId=Shader.PropertyToID("_MoonTiles");
        private static readonly int PomHeightId=Shader.PropertyToID("_MoonPomHeight");
        private static readonly int PomParamsId=Shader.PropertyToID("_MoonPomParams");
        private static readonly int PomParams2Id=Shader.PropertyToID("_MoonPomParams2");
        private static readonly int PomParams3Id=Shader.PropertyToID("_MoonPomParams3");
        private bool pomSelfShadow=true;
        private Texture2D pomTexture;
        private bool pomEnabled=true;
        private float pomDepth=MoonDefinition.PomDepthMeters;
        private int pomSteps=MoonDefinition.PomSteps;

        public MoonStreaming Streaming=>this.streaming;
        public PlanetHeightTerrainSource Terrain=>this.terrain;
        public StreamedCellHeightSource HeightSource=>this.connector!=null?this.connector.Source:null;
        public IPlanetHeightProvider Heights=>this.heights;
        public CellTileCache TileCache=>this.tileCache;
        public StreamedCellTileSource Tiles=>this.connector!=null?this.connector.Tiles:null;
        public MoonStreamingSettings Settings=>this.settings;
        public bool Initialized=>this.streaming!=null;
        /// <summary>地面の POM が有効か(高さテクスチャがあるときだけ true になりうる)。検査で有無を切り替える。</summary>
        public bool PomEnabled{get=>this.pomEnabled&&this.pomTexture!=null;set{this.pomEnabled=value;this.WritePomParameters();}}
        public bool PomAvailable=>this.pomTexture!=null;
        /// <summary>POM の深さ(m)。検査で変える。</summary>
        public float PomDepth{get=>this.pomDepth;set{this.pomDepth=Mathf.Max(0,value);this.WritePomParameters();}}
        public bool PomSelfShadow{get=>this.pomSelfShadow;set{this.pomSelfShadow=value;this.WritePomParameters();}}
        public int PomSteps{get=>this.pomSteps;set{this.pomSteps=Mathf.Clamp(value,8,256);this.WritePomParameters();}}

        public void Configure(MoonStreamingSettings streamingSettings,Material terrainMaterial){
            this.settings=streamingSettings;this.material=terrainMaterial;
        }

        private void Awake(){
            if(Application.isPlaying){this.Initialize();}
        }

        // Editor で Enter Play Mode の Scene 再読み込みを無効にしていると、Awake が保存した設定の復元より前に走ることがある。Start でも(未初期化なら)初期化する。
        private void Start(){
            if(Application.isPlaying){this.Initialize();}
        }

        public void Initialize(){
            if(this.streaming!=null){return;}
            Debug.Log("[Moon] Initializing streaming ("+(this.settings!=null?this.settings.ResolveBaseLocation():"default settings")+")");
            this.terrain=this.GetComponent<PlanetHeightTerrainSource>();
            if(this.terrain==null){Debug.LogError("[Moon] PlanetHeightTerrainSource is missing on "+this.name,this);return;}
            MoonStreamingSettings active=this.settings!=null?this.settings:ScriptableObject.CreateInstance<MoonStreamingSettings>();
            this.streaming=MoonStreaming.Create(active);
            StreamingBehaviour driver=this.GetComponent<StreamingBehaviour>();
            if(driver==null){driver=this.gameObject.AddComponent<StreamingBehaviour>();}
            driver.Attach(this.streaming.Host,this.streaming.FrameBudget);
            // 背面のタブ(ブラウザが描画を約 1 fps に絞る)でも取得と展開を進める。host の Tick は通信と CPU の展開(Deflate・コピー)だけで、GPU への転送(CellTileCache)と Cell の組み立ては
            // フレームの Update(StreamedTerrainConnector など)が行うので、Update の外から Tick しても Unity の API には触れない。
            driver.BackgroundPump=true;
            this.connector=this.GetComponent<StreamedTerrainConnector>();
            if(this.connector==null){this.connector=this.gameObject.AddComponent<StreamedTerrainConnector>();}
            this.connector.Connect(this.terrain,this.streaming.Host,MoonDefinition.HeightLayer,MoonDefinition.PackMaximumLevel);

            // 色のタイル: GPU の Texture2DArray に置き、shader の global(_MoonTiles)にする。Cell ごとの slice と変換は Cell の draw の値として渡る。
            this.tileCache=new CellTileCache(MoonDefinition.TileCacheSlices,MoonDefinition.AlbedoTileSize);
            Shader.SetGlobalTexture(TilesId,this.tileCache.Texture);
            this.connector.ConnectTiles(this.streaming.Host,MoonDefinition.AlbedoLayer,MoonDefinition.AlbedoMaximumLevel,this.tileCache,MoonDefinition.AlbedoBorder);

            // 地面の POM: 高さテクスチャ(生のバイト列から作る)と、Cell ごとの座標系。テクスチャが無ければ POM は無効(shader の _MoonPomParams.x = 0)。
            this.CreatePomTexture();
            this.terrain.CellProperties=new MoonCellProperties(this.terrain.CellProperties,MoonDefinition.PomPeriodMeters);
            this.WritePomParameters();

            var streamed=new StreamedPlanetHeightProvider(this.connector.Source,MoonDefinition.HeightMaximumMeters);
            // 実データの帯域の限界(2 quad の波長)より短い細部を足す。さらに波長 1 m 以下の砂。
            double cutoff=2*MoonDefinition.QuadArcMeters(MoonDefinition.PackMaximumLevel);
            var detail=new PlanetAmplifiedHeightProvider(streamed,MoonDefinition.RadiusMeters,cutoff,MoonDefinition.DetailAmplitudeMeters,MoonDefinition.DetailHurst,
                MoonDefinition.MinimumWavelengthMeters,MoonDefinition.DetailSeed);
            this.heights=new PlanetAmplifiedHeightProvider(detail,MoonDefinition.RadiusMeters,MoonDefinition.RegolithWavelengthMeters,MoonDefinition.RegolithAmplitudeMeters,
                MoonDefinition.RegolithHurst,MoonDefinition.MinimumWavelengthMeters,MoonDefinition.RegolithSeed);
            if(this.material!=null){this.terrain.Material=this.material;}
            this.terrain.BuildMillisecondsPerFrame=4f;
            // Web 版の確認用: URL の moon-pixels=N で Cell の目標の画素数(大きいほど粗い)を替えられる(欠けの発生率と Cell 数・階層の関係を調べる)。
            float targetPixels=MoonDefinition.TargetPixels;
            string pixels=MoonWebQuery.Get("moon-pixels");
            if(!string.IsNullOrEmpty(pixels)&&float.TryParse(pixels,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float parsed)&&parsed>=1f&&parsed<=64f){targetPixels=parsed;}
// Web 版の確認用: URL の moon-occlusion=0 / moon-frustum=0 で、GPU のオクルージョンカリング / 視錐台カリングを切る(Cell が 1 フレームだけ消える原因の切り分け)。
            if(MoonWebQuery.Get("moon-occlusion")=="0"){this.terrain.EnableOcclusionCulling=false;}
            if(MoonWebQuery.Get("moon-frustum")=="0"){this.terrain.EnableFrustumCulling=false;}
            this.terrain.Configure(this.heights,(float)MoonDefinition.RadiusMeters,MoonDefinition.MaximumLevel,targetPixels);
        }

        private void CreatePomTexture(){
            TextAsset bytes=Resources.Load<TextAsset>(MoonDefinition.PomHeightResource);
            if(bytes==null){Shader.SetGlobalTexture(PomHeightId,Texture2D.blackTexture);return;}
            int size=MoonDefinition.PomTextureSize;
            var texture=new Texture2D(size,size,TextureFormat.RHalf,true,true){name="MoonPomHeight",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=1};
            try{
                texture.LoadRawTextureData(bytes.GetData<byte>());
            }catch(Exception error){
                Debug.LogError("[Moon] The POM height texture does not match the expected format ("+error.Message+"); POM is disabled.");
                Destroy(texture);Shader.SetGlobalTexture(PomHeightId,Texture2D.blackTexture);return;
            }
            texture.Apply(false,true);
            this.pomTexture=texture;
            Shader.SetGlobalTexture(PomHeightId,texture);
        }

        // x = 有効(0/1)、y = 深さ(m)、z/w = 深さを 0 に落とす距離の開始/終了(m)。params2: x = 最大層数、y = 周期(m)、z = テクスチャの画素数、w = 谷の暗さ。
        private void WritePomParameters(){
            bool on=this.pomEnabled&&this.pomTexture!=null;
            Shader.SetGlobalVector(PomParamsId,new Vector4(on?1f:0f,this.pomDepth,MoonDefinition.PomFadeStartMeters,MoonDefinition.PomFadeEndMeters));
            Shader.SetGlobalVector(PomParams2Id,new Vector4(this.pomSteps,(float)MoonDefinition.PomPeriodMeters,MoonDefinition.PomTextureSize,MoonDefinition.PomCavity));
            Shader.SetGlobalVector(PomParams3Id,new Vector4(this.pomSelfShadow?1f:0f,0,0,0));
        }

        private void OnDestroy(){
            Shader.SetGlobalVector(PomParamsId,Vector4.zero);
            if(this.pomTexture!=null){Destroy(this.pomTexture);this.pomTexture=null;}
            this.streaming?.Dispose();
            this.streaming=null;
            this.tileCache?.Dispose();
            this.tileCache=null;
        }
    }
}
