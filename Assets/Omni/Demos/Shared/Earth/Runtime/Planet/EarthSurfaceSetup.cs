using System;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace Omni.Earth{
    /// <summary>地球の使い方(Prefab を置く Scene が選ぶ)。</summary>
    public enum EarthUsage{
        /// <summary>遠くから見るだけ。地域の実在の標高・侵食・地表の岩と木を用意しない(CosmicScale・SolarSystem)。</summary>
        Distant,
        /// <summary>地上まで降りる。地域の標高と侵食を混ぜ、カメラの近くに岩と木を置く(EarthToMoon)。</summary>
        Landing,
    }

    /// <summary>
    /// 地球の地表を、汎用の VG(同じ GameObject の <see cref="VirtualGeometryGeometryRenderer"/>)で描く。
    /// 高さは標高の格子(正距円筒、海は 0)を <see cref="PlanetEquirectangularHeightProvider"/> で補間し、格子より短い起伏を足した値
    /// (<see cref="EarthReliefHeightProvider"/>)。一度に読むので、高さのパックは使わない。
    /// 向きは VG と同じ(<see cref="EarthDefinition"/>)。色はシェーダーが方向から画像を引く。
    /// Edit Mode でも用意する。<c>OnDisable</c> と Edit Mode を出るときに片付ける。
    /// Prefab にできるよう、Scene の物(カメラ)は直列化の口(<see cref="Viewer"/>)で後から受け取る。
    /// 地球の部品が global に置く値は名前が _Earth で始まるので、同じ Scene の別の天体とは混ざらない(地球は 1 つだけ置く)。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-80)]
    [ExecuteAlways]
    public sealed class EarthSurfaceSetup:MonoBehaviour,IEarthGroundSource{
        [SerializeField] private TextAsset baseHeight;
        [SerializeField] private int heightWidth=EarthDefinition.HeightWidth,heightRows=EarthDefinition.HeightRows;
        [SerializeField] private Material material;
        /// <summary>地域の実在の標高(焼いた EDEM。粗い格子と細かい格子)。粗い方が無ければ地域を混ぜない。</summary>
        [SerializeField] private TextAsset regionCoarse,regionFine;
        /// <summary>地域の湖と川(焼いた ELAK・ERIV)。水の地図を作り、水面を描き、水の上の起伏を消す。</summary>
        [SerializeField] private TextAsset regionLakes,regionRivers;
        /// <summary>降りる場所の周りの侵食(EarthErosion.compute と、その決まり)。計算シェーダーが無ければ侵食しない。</summary>
        [SerializeField] private ComputeShader erosionShader;
        [SerializeField] private EarthErosionSettings erosion=new EarthErosionSettings();
        /// <summary>使い方。遠くから見るだけなら、地域の標高・侵食・地表の岩と木を用意しない。</summary>
        [SerializeField] private EarthUsage usage=EarthUsage.Landing;
        /// <summary>地表の岩と木を置く基準のカメラ(Scene の物。Prefab を置いた側が渡す。空なら Scene の主なカメラ)。</summary>
        [SerializeField] private Camera viewer;

        private VirtualGeometryGeometryRenderer geometryRenderer;
        private PlanetMeshGeometrySource source;
        private IThreadSafePlanetHeightProvider heights;
        private bool initializeFailed;
        private double editModeBusyUntil;
        private int editModeProgress=-1;

        /// <summary>地表を描く部品(用意の前は null)。</summary>
        public VirtualGeometryGeometryRenderer GeometryRenderer=>this.geometryRenderer;
        /// <summary>Cell の形の供給元(用意の前は null)。</summary>
        public PlanetMeshGeometrySource Source=>this.source;
        /// <summary>高さの正本(描画と接地が共有する。用意の前は null)。</summary>
        public IThreadSafePlanetHeightProvider Heights=>this.heights;

        /// <summary>単位方向の下の地面の海面からの高さ(m。海は 0。<see cref="IEarthGroundSource"/>)。地表の高さがまだ無ければ NaN。</summary>
        public double GroundHeightMeters(double x,double y,double z){
            if(this.heights==null){return double.NaN;}
            return System.Math.Max(0,this.heights.SampleHeightMeters(x,y,z,0));
        }
        public bool Initialized=>this.source!=null;
        /// <summary>侵食の結果(使っていなければ null)と、その状態の説明。</summary>
        public EarthErosionPatch ErosionPatch{get;private set;}
        public string ErosionStatus{get;private set;}
        /// <summary>用意できなかった理由(なければ null)。</summary>
        public string Failure{get;private set;}

        /// <summary>使い方。用意した後に変えると、用意し直す。</summary>
        public EarthUsage Usage{
            get=>this.usage;
            set{
                if(this.usage==value){return;}
                this.usage=value;
                if(this.source!=null||this.initializeFailed){this.Shutdown();if(this.isActiveAndEnabled){this.Initialize();}}
            }
        }

        /// <summary>地表の岩と木を置く基準のカメラ。渡されていなければ Scene の主なカメラ(MainCamera の札)。</summary>
        public Camera Viewer{
            get=>this.viewer!=null?this.viewer:Camera.main;
            set=>this.viewer=value;
        }

        public void Configure(TextAsset height,int width,int rows,Material terrainMaterial){
            this.baseHeight=height;this.heightWidth=width;this.heightRows=rows;this.material=terrainMaterial;
        }

        /// <summary>地域の実在の標高を設定する(<see cref="EarthRegionalHeightProvider"/> で全体の高さへ混ぜる)。</summary>
        public void ConfigureRegion(TextAsset coarse,TextAsset fine,TextAsset lakes=null,TextAsset rivers=null){
            this.regionCoarse=coarse;this.regionFine=fine;this.regionLakes=lakes;this.regionRivers=rivers;
        }

        /// <summary>降りる場所の周りの侵食の計算シェーダーを設定する(地域の標高があるときだけ使う)。</summary>
        public void ConfigureErosion(ComputeShader shader){this.erosionShader=shader;}

        private void Awake(){
            if(Application.isPlaying){this.Initialize();}
        }

        // Enter Play Mode の Scene 再読み込みを無効にしていると、Awake が設定の復元より前に走ることがある。Start でも(未初期化なら)用意する。
        private void Start(){
            if(Application.isPlaying){this.Initialize();}
        }

        public void Initialize(){
            if(this.source!=null||this.initializeFailed){return;}
            this.geometryRenderer=this.GetComponent<VirtualGeometryGeometryRenderer>();
            var placement=this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
            if(this.geometryRenderer==null||placement==null){this.Fail("VirtualGeometryGeometryRenderer と OmniPlanetPlacement が必要です。");return;}
            if(this.baseHeight==null||this.material==null){this.Fail("標高のデータと材質が設定されていません。EarthSceneBuilder を実行してください。");return;}
            float[] values=this.baseHeight.GetData<float>().ToArray();
            if(values.Length!=(long)this.heightWidth*this.heightRows){this.Fail("標高の寸法が合いません: "+values.Length+" != "+this.heightWidth+" x "+this.heightRows);return;}
            try{
                // 標高の格子に、格子より短い波長の起伏を足す(海と海岸は足さない)。
                var relief=new EarthReliefHeightProvider(new PlanetEquirectangularHeightProvider(values,this.heightWidth,this.heightRows,EarthDefinition.RadiusMeters));
                // 地域の実在の標高があれば、縁でなめらかに混ぜる(壊れたデータなら例外で用意を止める)。
                // 遠くから見るだけなら、地域の標高も侵食も使わない(重い計算と GPU の画像を避ける)。
                EarthRegionalHeightProvider regional=null;
                if(this.usage==EarthUsage.Landing&&this.regionCoarse!=null){
                    EarthRegionDem coarse=EarthRegionDem.Read(this.regionCoarse.bytes);
                    EarthRegionWaterMask water=this.regionLakes!=null||this.regionRivers!=null
                        ?new EarthRegionWaterMask(coarse,this.regionLakes!=null?EarthRegionLakes.Read(this.regionLakes.bytes):null,
                            this.regionRivers!=null?EarthRegionRivers.Read(this.regionRivers.bytes):null)
                        :null;
                    regional=new EarthRegionalHeightProvider(relief,coarse,this.regionFine!=null?EarthRegionDem.Read(this.regionFine.bytes):null,water);
                }
                this.heights=regional!=null?regional:relief;
                // 降りる場所の周りの侵食(GPU で計算し、結果を高さの正本へ混ぜる)。作れなければ、理由を出して侵食なしの高さを使う。
                this.ErosionPatch=null;this.ErosionStatus=null;
                if(regional!=null&&this.erosionShader!=null){
                    string key=this.regionCoarse.name+":"+this.regionCoarse.dataSize+"|"+(this.regionFine!=null?this.regionFine.name+":"+this.regionFine.dataSize:"-")
                        +"|"+(this.regionLakes!=null?this.regionLakes.dataSize:0)+"|"+(this.regionRivers!=null?this.regionRivers.dataSize:0);
                    EarthErosionPatch patch=EarthErosionSimulator.Run(this.erosionShader,this.erosion,regional,key,out string erosionFailure);
                    if(patch!=null){
                        this.ErosionPatch=patch;
                        this.heights=new EarthErodedHeightProvider(regional,patch);
                        this.ErosionStatus=EarthErosionSimulator.LastReport;
                    }else{
                        this.ErosionStatus=erosionFailure;
                        Debug.LogWarning("[Earth] 侵食を使いません: "+erosionFailure,this);
                    }
                }
                this.PublishRegion(regional);
                this.PublishErosion(this.ErosionPatch);
                this.PublishGround(values);
                this.source=new PlanetMeshGeometrySource(this.heights,null,null,placement,(float)EarthDefinition.RadiusMeters,EarthDefinition.MaximumLevel,
                    key=>(float)EarthDefinition.QuadArcMeters(key.Level));
                this.source.MaximumPublicationRegions=EarthDefinition.DrawSlots;
                this.geometryRenderer.Configure(this.source,this.material,EarthDefinition.PoolCapacity,EarthDefinition.TargetPixels,maximumDrawGroups:EarthDefinition.DrawSlots);
            }catch(Exception error){
                this.source=null;this.heights=null;
                this.Fail("地表を用意できません: "+error.Message);
                return;
            }
            this.Failure=null;
        }

        private static readonly int RegionHeightId=Shader.PropertyToID("_EarthRegionHeight");
        private static readonly int RegionGridId=Shader.PropertyToID("_EarthRegionGrid");
        private static readonly int RegionSizeId=Shader.PropertyToID("_EarthRegionSize");
        private static readonly int RegionWaterId=Shader.PropertyToID("_EarthRegionWater");
        private Texture2D regionTexture,waterTexture;

        /// <summary>
        /// 地域の粗い格子の標高を GPU の画像にして global に置く(地表のシェーダーが、材質を決める大きな斜面の法線と、山の影に使う)。
        /// _EarthRegionGrid = (北端の緯度、西端の経度、点の間隔(度)、1 で有効)、_EarthRegionSize = (幅、高さ、Offset、Scale × 65535)。
        /// </summary>
        private void PublishRegion(EarthRegionalHeightProvider regional){
            this.ReleaseRegion();
            if(regional==null){return;}
            EarthRegionDem dem=regional.Coarse;
            this.regionTexture=dem.CreateHeightTexture("EarthRegionHeight");
            Shader.SetGlobalTexture(RegionHeightId,this.regionTexture);
            Shader.SetGlobalVector(RegionGridId,new Vector4((float)dem.North,(float)dem.West,(float)dem.StepDegrees,1));
            Shader.SetGlobalVector(RegionSizeId,new Vector4(dem.Width,dem.Height,dem.Offset,dem.Scale*65535f));
            // 水の地図(無ければ黒の 1 画素。シェーダーは 0 を読む)
            this.waterTexture=regional.Water!=null?regional.Water.CreateTexture("EarthRegionWater"):null;
            Shader.SetGlobalTexture(RegionWaterId,this.waterTexture!=null?this.waterTexture:(Texture)Texture2D.blackTexture);
        }

        private static readonly int ErosionHeightId=Shader.PropertyToID("_EarthErosionHeight");
        private static readonly int ErosionMapsId=Shader.PropertyToID("_EarthErosionMaps");
        private static readonly int ErosionGridId=Shader.PropertyToID("_EarthErosionGrid");
        private static readonly int ErosionParamsId=Shader.PropertyToID("_EarthErosionParams");
        /// <summary>崩れた石の厚さを画像にするときの、1 にあたる厚さ(m)。</summary>
        public const double ErosionLooseMeters=4.0;
        private Texture2D erosionHeightTexture,erosionMapsTexture;

        /// <summary>
        /// 侵食の結果を GPU の画像にして global に置く(地表のシェーダーが、材質を決める斜面の向きと、崩れた石・水の集まりに使う。EarthErosion.hlsl)。
        /// _EarthErosionGrid = (北端の緯度、西端の経度、南北の点の間隔(度)、東西の点の間隔(度))、
        /// _EarthErosionParams = (点の数、高さの最小 m、高さの幅 m、1 で有効)。
        /// </summary>
        private void PublishErosion(EarthErosionPatch patch){
            DestroyTexture(ref this.erosionHeightTexture);
            DestroyTexture(ref this.erosionMapsTexture);
            if(patch==null){Shader.SetGlobalVector(ErosionParamsId,Vector4.zero);return;}
            patch.CreateTextures(ErosionLooseMeters,out this.erosionHeightTexture,out this.erosionMapsTexture);
            Shader.SetGlobalTexture(ErosionHeightId,this.erosionHeightTexture);
            Shader.SetGlobalTexture(ErosionMapsId,this.erosionMapsTexture);
            Shader.SetGlobalVector(ErosionGridId,new Vector4((float)patch.North,(float)patch.West,(float)patch.LatitudeStep,(float)patch.LongitudeStep));
            Shader.SetGlobalVector(ErosionParamsId,new Vector4(patch.Points,patch.MinimumHeight,patch.MaximumHeight-patch.MinimumHeight,1));
            Shader.SetGlobalVector(ErosionExtraId,new Vector4((float)patch.FeatherMeters,(float)ErosionLooseMeters,(float)patch.CellMeters,0));
        }
        private static readonly int ErosionExtraId=Shader.PropertyToID("_EarthErosionExtra");

        private static readonly int GroundHeightId=Shader.PropertyToID("_EarthGroundHeight");
        private static readonly int GroundHeightParamsId=Shader.PropertyToID("_EarthGroundHeightParams");
        private Texture2D groundTexture;

        /// <summary>
        /// 地球全体の標高の格子(m、海は 0)を GPU の画像(RHalf、mip あり)にして global に置く。立体の雲の層を、地面の高さの分だけ持ち上げるのに使う
        /// (EarthClouds.hlsl の EarthCloudGroundKm)。画像の行 0 は南端(v = 0。シェーダーの v = 緯度 / π + 0.5 と同じ)なので、北からの行を逆に並べる。
        /// </summary>
        private void PublishGround(float[] values){
            DestroyTexture(ref this.groundTexture);
            int width=this.heightWidth,rows=this.heightRows;
            var halves=new ushort[(long)width*rows];
            for(int r=0;r<rows;r++){
                int source=(rows-1-r)*width,target=r*width;
                for(int c=0;c<width;c++){halves[target+c]=Mathf.FloatToHalf(Mathf.Max(0,values[source+c]));}
            }
            this.groundTexture=new Texture2D(width,rows,TextureFormat.RHalf,true,true){
                name="EarthGroundHeight",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,hideFlags=HideFlags.DontSave};
            this.groundTexture.wrapModeU=TextureWrapMode.Repeat;
            this.groundTexture.SetPixelData(halves,0);
            this.groundTexture.Apply(true,true);
            Shader.SetGlobalTexture(GroundHeightId,this.groundTexture);
            Shader.SetGlobalVector(GroundHeightParamsId,new Vector4(1,0,0,0));
        }

        private void ReleaseRegion(){
            Shader.SetGlobalVector(RegionGridId,Vector4.zero);
            DestroyTexture(ref this.regionTexture);
            DestroyTexture(ref this.waterTexture);
            Shader.SetGlobalVector(ErosionParamsId,Vector4.zero);
            DestroyTexture(ref this.erosionHeightTexture);
            DestroyTexture(ref this.erosionMapsTexture);
        }

        private static void DestroyTexture(ref Texture2D texture){
            if(texture==null){return;}
            if(Application.isPlaying){Destroy(texture);}else{DestroyImmediate(texture);}
            texture=null;
        }

        private void Fail(string reason){
            this.Failure=reason;this.initializeFailed=true;
            Debug.LogError("[Earth] "+reason,this);
        }

        private void OnEnable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged+=this.OnPlayModeStateChanged;
            if(!Application.isPlaying){this.Initialize();this.KeepEditModeUpdating(3);}
#endif
        }

        private void OnDisable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            // Edit Mode: スクリプトの読み直し・Scene を閉じるときは、GPU の資源を Editor に残さない。
            if(!Application.isPlaying){this.Shutdown();}
#endif
        }

#if UNITY_EDITOR
        // Play へ入るとき Scene を読み直さない設定では OnDisable が呼ばれないので、Edit Mode で用意した物をここで片付ける。
        private void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange change){
            if(change==UnityEditor.PlayModeStateChange.ExitingEditMode&&this!=null){this.Shutdown();}
        }
#endif

        private void Update(){
            if(Application.isPlaying){
                if(this.source==null){this.Initialize();}
                return;
            }
#if UNITY_EDITOR
            // Edit Mode: Cell の組み立てが進んでいる間(と、その後の少しの間)だけ次のフレームを頼む。進まなくなったら頼まない。
            if(this.geometryRenderer==null||this.source==null){return;}
            int progress=this.geometryRenderer.PendingGeneration*7+this.geometryRenderer.DrawnCount*3+this.geometryRenderer.SelectedCount;
            if(progress!=this.editModeProgress){this.editModeProgress=progress;this.KeepEditModeUpdating(2);}
            if(UnityEditor.EditorApplication.timeSinceStartup<this.editModeBusyUntil){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
#endif
        }

        private void KeepEditModeUpdating(double seconds){
#if UNITY_EDITOR
            if(Application.isPlaying){return;}
            this.editModeBusyUntil=Math.Max(this.editModeBusyUntil,UnityEditor.EditorApplication.timeSinceStartup+seconds);
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
        }

        /// <summary>用意した物を片付け、もう一度 <see cref="Initialize"/> できる状態へ戻す。</summary>
        private void Shutdown(){
            if(this.geometryRenderer!=null){this.geometryRenderer.ReleaseGeometry();}
            this.source?.Dispose();
            this.ReleaseRegion();
            DestroyTexture(ref this.groundTexture);
            Shader.SetGlobalVector(GroundHeightParamsId,Vector4.zero);
            this.source=null;this.heights=null;this.initializeFailed=false;this.Failure=null;
            this.editModeProgress=-1;this.editModeBusyUntil=0;
        }

        private void OnDestroy(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
#endif
            this.Shutdown();
        }
    }
}
