using System;
using Omni.PlanetSurface;
using Unity.Collections;
using UnityEngine;
using global::VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon.unityのEarthRootに付き、地球をVG(Virtual Geometry)の地形(PlanetHeightTerrainSource)で表示します。
    /// 高さはNASA/GEBCOの陸標高(海面=0)を低周波の正本とし、月面のような手続き地形帯域は加えません(起伏比0)。
    /// 島(施設パッドを含む)は高さ上書き層(EarthToMoonIslandHeight)として重ねます。表示はEarthTerrainVG(昼・夜・雲・陸海反射・島)です。
    /// 同じEarthRootに付けるPlanetHeightTerrainSource・OmniPlanetPlacementがCellの選択・配置・描画を受け持ち、ここは高さの正本(描画・接地が共有)と組み立てを持ちます。
    /// 旧PlanetSurfaceLodの分割と、準備前の立方体球(EarthFallback_*)・局所の海面(SeaPatch)は使いません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonEarthSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>VGのCell(cube-sphereの四分木)の最大階層(地球で1辺が約0.6 m、頂点の間隔が約9 mm)と、1画素あたりの目標のCellの大きさ(画素)。</summary>
        public const int MaximumLevel=24;
        public const float TargetPixels=4f;
        /// <summary>Cellの頂点を作る1フレームの既定の予算(ミリ秒)。待機・受入・録画のロックステップが<see cref="OverrideUpdateBudget"/>で上げます。</summary>
        public const float DefaultBuildMilliseconds=4f;
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        /// <summary>島の高さ格子(float32、EarthToMoonIslandLayout.Resolution四方)とその内容hash。</summary>
        [SerializeField]private TextAsset m_IslandHeights;
        [SerializeField]private string m_IslandHash="";
        private PlanetHeightTerrainSource m_Terrain;
        private IPlanetSurfaceHeightSource m_HeightSource;
        private double? m_BudgetOverride;
        private string m_ReportedReason;
        private int m_IdleFrames;

        /// <summary>VGの地形の材質(.vgshader)はScene BRGの変換の対象ではないので、公開しません(公開するとBRGの準備が.vgshaderの宣言を読めずにPlayを止めます)。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination){
        }

        /// <summary>VGの地形のCellを作る供給元(EarthRootのPlanetHeightTerrainSource)。Start前はnullです。</summary>
        public PlanetHeightTerrainSource Terrain=>this.m_Terrain;
        /// <summary>現在の地形の診断値を返します。地形が未初期化なら既定値(IsSettledはfalse)です。</summary>
        public EarthToMoonTerrainDiagnostics Diagnostics=>EarthToMoonTerrainDiagnostics.Read(this.m_Terrain);
        public double RadiusMeters=>this.m_Definition.RadiusMeters;

        /// <summary>EarthToMoonSceneBuilderから参照を設定します。</summary>
        /// <param name="definition">Configuration/EarthSurface.asset(BodyId=Earth、起伏比0、岩なし)。</param>
        /// <param name="material">地球の地形の材質(EarthTerrainVG.vgshaderを使うEarthTerrain.mat)。</param>
        /// <param name="viewer">Main CameraのLogical Transform。EarthRootと同じ親空間である必要があります。</param>
        /// <param name="islandHeights">島の高さ格子。nullなら島を重ねません。</param>
        /// <param name="islandHash">島の高さ格子の内容hash。</param>
        public void Configure(PlanetSurfaceDefinition definition,Material material,L.Transform viewer,TextAsset islandHeights,string islandHash){
            this.m_Definition=definition;this.m_Material=material;this.m_Viewer=viewer;this.m_HeightSource=null;
            this.m_IslandHeights=islandHeights;this.m_IslandHash=islandHash??"";
        }

        private void Start(){
            if(this.m_Definition==null||this.m_Material==null||this.m_Viewer==null||this.m_Definition.BaseHeight==null){
                SurfaceVerificationLog.Error("[EarthToMoon] 地球の参照が不足しています。EarthToMoonSceneBuilderを実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Terrain=this.GetComponent<PlanetHeightTerrainSource>();
            if(this.m_Terrain==null||this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){
                SurfaceVerificationLog.Error("[EarthToMoon] EarthRootにPlanetHeightTerrainSourceとOmniPlanetPlacementがありません。EarthToMoonSceneBuilderを実行してください。");
                this.enabled=false;
                return;
            }
            // 標高データはmain threadで取り出し、スレッドごとの高さ正本(同じ読み取り専用データを共有)をワーカーが作る。
            NativeArray<float> heights=this.m_Definition.BaseHeight.GetData<float>();
            NativeArray<float> island=default;
            bool hasIsland=this.m_IslandHeights!=null;
            if(hasIsland){island=this.m_IslandHeights.GetData<float>();}
            int width=this.m_Definition.HeightWidth,rows=this.m_Definition.HeightHeight;
            double radius=this.m_Definition.RadiusMeters;
            SurfaceGenerationSettings generation=this.m_Definition.Generation;
            string hash=this.m_IslandHash;
            Func<IBandLimitedSurfaceHeightSource> factory=()=>(IBandLimitedSurfaceHeightSource)CreateHeightSource(heights,width,rows,radius,generation,hasIsland,island,hash);
            this.m_Terrain.Material=this.m_Material;
            this.m_Terrain.BuildMillisecondsPerFrame=this.m_BudgetOverride.HasValue?(float)this.m_BudgetOverride.Value:DefaultBuildMilliseconds;
            this.m_Terrain.Configure(new EarthToMoonEarthHeightProvider(factory,this.HeightSource.MaximumAbsoluteHeightMeters),(float)radius,MaximumLevel,TargetPixels);
            SurfaceVerificationLog.Info("[EarthToMoonEarth] GEBCO land elevation + sea level + island layer("+hasIsland+"); VG terrain.");
        }

        /// <summary>VGが地球を描けない理由(Rendererに描画Featureが無い・非対応のAPI・buffer不足など)を、変わったときに1回だけ警告へ出します。</summary>
        private void Update(){
            if(this.m_Terrain==null){return;}
            string reason=this.m_Terrain.LastError;
            Camera camera=Camera.main;
            if(string.IsNullOrEmpty(reason)&&camera!=null){reason=this.m_Terrain.UnsupportedReason(camera);}
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.UsedSlots==0&&++this.m_IdleFrames==300){reason="Cellが一度も選ばれません。使っているRendererにVGの描画Feature(Virtual Geometry)があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[EarthToMoonEarth] VG: "+reason,this);
        }

        /// <summary>
        /// 地形のCellを作る1フレームの予算(ミリ秒)を一時的に変えます。再生開始前の待機・受入撮影・録画のロックステップの間だけ上げ、nullで既定値へ戻します。
        /// 収束後の形状は予算に依存しません。
        /// </summary>
        public void OverrideUpdateBudget(double? milliseconds){
            double value=DefaultBuildMilliseconds;
            if(milliseconds.HasValue){value=milliseconds.Value;}
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_BudgetOverride=milliseconds;
            if(this.m_Terrain!=null){this.m_Terrain.BuildMillisecondsPerFrame=(float)value;}
        }
        public double UpdateBudgetMilliseconds{
            get{
                if(this.m_BudgetOverride.HasValue){return this.m_BudgetOverride.Value;}
                return DefaultBuildMilliseconds;
            }
        }

        /// <summary>描画・接地が共有する地球の高さ正本です(main thread用)。</summary>
        public IPlanetSurfaceHeightSource HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_Definition,this.m_IslandHeights,this.m_IslandHash);}
                return this.m_HeightSource;
            }
        }

        /// <summary>
        /// 地球の標高に島の上書き層を重ねた高さ正本です。島の格子はTextAssetの読み取り専用ビューで参照し、複製しません。
        /// 島の海底は海面0で頭打ちにします。
        /// </summary>
        public static IPlanetSurfaceHeightSource CreateHeightSource(PlanetSurfaceDefinition definition,TextAsset islandHeights,string islandHash){
            if(definition==null||definition.BaseHeight==null){throw new ArgumentException("地球の定義と標高が必要です。");}
            NativeArray<float> island=default;
            if(islandHeights!=null){island=islandHeights.GetData<float>();}
            return CreateHeightSource(definition.BaseHeight.GetData<float>(),definition.HeightWidth,definition.HeightHeight,definition.RadiusMeters,definition.Generation,islandHeights!=null,island,islandHash);
        }

        /// <summary>
        /// 標高データ(読み取り専用のNativeArray)から高さ正本を作ります。Unityのオブジェクトを触らないので、データを事前にmain threadで取り出せば
        /// ワーカースレッドからも呼べます(<see cref="EarthToMoonEarthHeightProvider"/>がスレッドごとに1つ作ります)。
        /// </summary>
        public static IPlanetSurfaceHeightSource CreateHeightSource(NativeArray<float> heights,int width,int rows,double radius,SurfaceGenerationSettings generation,bool hasIsland,NativeArray<float> island,string islandHash){
            if(heights.Length!=(long)width*rows){throw new ArgumentException("地球標高の寸法が不正です。");}
            var grid=new SphericalHeightGrid(width,rows,(x,y)=>heights[y*width+x],20000);
            var natural=new ConstrainedSurfaceEvaluator(grid,radius,generation);
            if(!hasIsland){return natural;}
            int count=EarthToMoonIslandLayout.Resolution*EarthToMoonIslandLayout.Resolution;
            if(island.Length!=count){throw new ArgumentException("島の高さ格子の寸法が不正です。");}
            if(string.IsNullOrWhiteSpace(islandHash)){throw new ArgumentException("島の高さ格子の内容hashが必要です。");}
            var layer=new EarthToMoonIslandHeight(radius,i=>island[i],islandHash,true);
            return new LayeredSurfaceHeightSource(natural,Array.Empty<ISurfaceHeightOverride>(),new ISurfaceHeightOverride[]{layer});
        }

        /// <summary>島の高さ上書き層(描画と同じ格子、海底は海面0で頭打ち)を返します。受入ショット(S3)の汀線探索に使います。</summary>
        public EarthToMoonIslandHeight CreateIslandLayer(){
            if(this.m_Definition==null||this.m_IslandHeights==null){throw new InvalidOperationException("島の高さ格子が設定されていません。");}
            var island=this.m_IslandHeights.GetData<float>();
            if(island.Length!=EarthToMoonIslandLayout.Resolution*EarthToMoonIslandLayout.Resolution){throw new InvalidOperationException("島の高さ格子の寸法が不正です。");}
            return new EarthToMoonIslandHeight(this.m_Definition.RadiusMeters,i=>island[i],this.m_IslandHash,true);
        }

        /// <summary>親空間位置の地表(海面を含む)からの高さ(メートル)を返します。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            if(!EarthToMoonMath.TryToLocal(position,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new SurfaceVector(x,y,z);
            if(point.Length==0){throw new InvalidOperationException("地球中心では地表クリアランスを定義できません。");}
            return SurfaceHeightContact.GetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters);
        }

        /// <summary>方向を維持し、描画と同じ地表(海面を含む)から指定距離(メートル)の親空間位置へ投影します。歩行モードの接地に使います。</summary>
        public L.Vector3 SetParentSpaceSurfaceClearance(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            if(!EarthToMoonMath.TryToLocal(position,pose,out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new SurfaceVector(x,y,z);
            if(point.Length==0){throw new InvalidOperationException("地球中心では地表位置へ投影できません。");}
            SurfaceVector projected=SurfaceHeightContact.SetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters,clearance);
            // 親空間でのdeltaを拡大するだけなので、巨大な絶対座標をfloatへ変換しません。
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(projected.Length/point.Length)));
        }

        /// <summary>親空間位置の真下の地形の標高(メートル、平均半径基準。海と島の海底は0)です。</summary>
        public double GetSurfaceHeightMeters(L.Vector3 position){
            if(!EarthToMoonMath.TryToLocal(position,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new SurfaceVector(x,y,z);
            if(point.Length==0){throw new InvalidOperationException("地球中心では標高を定義できません。");}
            SurfaceVector unit=point.Normalized;
            return this.HeightSource.SampleHeightMeters(unit.X,unit.Y,unit.Z);
        }

        /// <summary>
        /// PlanetSurfaceの天体座標(+Z北極、+Y経度0、+X東経90度)を、EarthToMoonRideModel.EarthGeographicの親空間へ向ける回転です。
        /// 北極は+Y、経度0と東経90度はアンカー経度(-150)を+Zに置いた向きになります。
        /// </summary>
        public static Quaternion BodyRotation(){
            L.Vector3 north=EarthToMoonRideModel.EarthGeographic(90,0,0);
            L.Vector3 meridian=EarthToMoonRideModel.EarthGeographic(0,0,0);
            Vector3 up=Direction(meridian),forward=Direction(north);
            // LookRotationはローカル+Zをforward(北)、+Yをup(経度0)へ向け、+Xは右手系の東経90度になります。
            return Quaternion.LookRotation(forward,up);
        }
        private static Vector3 Direction(L.Vector3 v){
            return new Vector3((float)EarthToMoonMath.Read(v.X),(float)EarthToMoonMath.Read(v.Y),(float)EarthToMoonMath.Read(v.Z)).normalized;
        }
    }
}
