using System;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace Omni.Earth{
    /// <summary>
    /// 地球の地表を、汎用の VG(同じ GameObject の <see cref="VirtualGeometryGeometryRenderer"/>)で描く。
    /// 高さは標高の格子(正距円筒、海は 0)を <see cref="PlanetEquirectangularHeightProvider"/> で補間し、格子より短い起伏を足した値
    /// (<see cref="EarthReliefHeightProvider"/>)。一度に読むので、高さのパックは使わない。
    /// 向きは VG と同じ(<see cref="EarthDefinition"/>)。色はシェーダーが方向から画像を引く。
    /// Edit Mode でも用意する。<c>OnDisable</c> と Edit Mode を出るときに片付ける。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-80)]
    [ExecuteAlways]
    public sealed class EarthSurfaceSetup:MonoBehaviour{
        [SerializeField] private TextAsset baseHeight;
        [SerializeField] private int heightWidth=EarthDefinition.HeightWidth,heightRows=EarthDefinition.HeightRows;
        [SerializeField] private Material material;
        /// <summary>地域の実在の標高(焼いた EDEM。粗い格子と細かい格子)。粗い方が無ければ地域を混ぜない。</summary>
        [SerializeField] private TextAsset regionCoarse,regionFine;
        /// <summary>地域の湖と川(焼いた ELAK・ERIV)。水の地図を作り、水面を描き、水の上の起伏を消す。</summary>
        [SerializeField] private TextAsset regionLakes,regionRivers;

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
        public bool Initialized=>this.source!=null;
        /// <summary>用意できなかった理由(なければ null)。</summary>
        public string Failure{get;private set;}

        public void Configure(TextAsset height,int width,int rows,Material terrainMaterial){
            this.baseHeight=height;this.heightWidth=width;this.heightRows=rows;this.material=terrainMaterial;
        }

        /// <summary>地域の実在の標高を設定する(<see cref="EarthRegionalHeightProvider"/> で全体の高さへ混ぜる)。</summary>
        public void ConfigureRegion(TextAsset coarse,TextAsset fine,TextAsset lakes=null,TextAsset rivers=null){
            this.regionCoarse=coarse;this.regionFine=fine;this.regionLakes=lakes;this.regionRivers=rivers;
        }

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
                EarthRegionalHeightProvider regional=null;
                if(this.regionCoarse!=null){
                    EarthRegionDem coarse=EarthRegionDem.Read(this.regionCoarse.bytes);
                    EarthRegionWaterMask water=this.regionLakes!=null||this.regionRivers!=null
                        ?new EarthRegionWaterMask(coarse,this.regionLakes!=null?EarthRegionLakes.Read(this.regionLakes.bytes):null,
                            this.regionRivers!=null?EarthRegionRivers.Read(this.regionRivers.bytes):null)
                        :null;
                    regional=new EarthRegionalHeightProvider(relief,coarse,this.regionFine!=null?EarthRegionDem.Read(this.regionFine.bytes):null,water);
                }
                this.heights=regional!=null?regional:relief;
                this.PublishRegion(regional);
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
