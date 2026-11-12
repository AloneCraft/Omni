using System;
// SurfaceVerificationLog は段 6 で EarthToMoon へ移すまで PlanetSurface のもの。
using Omni.PlanetSurface;
using Unity.Collections;
using UnityEngine;
using global::VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon.unityのEarthRootに付き、地球をVG(Virtual Geometry)の地形(PlanetHeightTerrainSource)で表示します。
    /// 高さはNASA/GEBCOの陸標高(海面=0、2880×1440の正距円筒)をVGの供給元(PlanetEquirectangularHeightProvider)で補間した値とし、月面のような手続きの凸凹は加えません。
    /// 地球の天体座標(+Z北極、+Y経度0、+X東経90度)から供給元の向きへは PlanetAxisMappedHeightProvider で回します。
    /// 島(施設パッドを含む)はVGの重ね書き層(PlanetLayeredHeightProvider、EarthToMoonIslandHeight)として重ねます。表示はEarthTerrainVG(昼・夜・雲・陸海反射・島)です。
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
        /// <summary>地球の陸標高(float32メートル、北の行から南へ、経度-180度の列から東へ)とその寸法。</summary>
        [SerializeField]private TextAsset m_BaseHeight;
        [SerializeField]private int m_HeightWidth=2880,m_HeightRows=1440;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        /// <summary>島の高さ格子(float32、EarthToMoonIslandLayout.Resolution四方)とその内容hash。</summary>
        [SerializeField]private TextAsset m_IslandHeights;
        [SerializeField]private string m_IslandHash="";
        private PlanetHeightTerrainSource m_Terrain;
        private IThreadSafePlanetHeightProvider m_HeightSource;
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
        /// <summary>地球の基準半径(m)。天体カタログの値です。</summary>
        public double RadiusMeters=>EarthToMoonMath.Read(EarthToMoonMath.EarthRadius);

        /// <summary>EarthToMoonSceneBuilderから参照を設定します。</summary>
        /// <param name="baseHeight">地球の陸標高(Data/earth-gebco08-2880x1440-meters.bytes)。</param>
        /// <param name="width">標高の横の画素数。</param>
        /// <param name="rows">標高の縦の画素数。</param>
        /// <param name="material">地球の地形の材質(EarthTerrainVG.vgshaderを使うEarthTerrain.mat)。</param>
        /// <param name="viewer">Main CameraのLogical Transform。EarthRootと同じ親空間である必要があります。</param>
        /// <param name="islandHeights">島の高さ格子。nullなら島を重ねません。</param>
        /// <param name="islandHash">島の高さ格子の内容hash。</param>
        public void Configure(TextAsset baseHeight,int width,int rows,Material material,L.Transform viewer,TextAsset islandHeights,string islandHash){
            this.m_BaseHeight=baseHeight;this.m_HeightWidth=width;this.m_HeightRows=rows;this.m_Material=material;this.m_Viewer=viewer;this.m_HeightSource=null;
            this.m_IslandHeights=islandHeights;this.m_IslandHash=islandHash??"";
        }

        private void Start(){
            if(this.m_BaseHeight==null||this.m_Material==null||this.m_Viewer==null){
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
            // 高さの正本は状態を持たないので、同じインスタンスをCellの頂点を作るワーカースレッドから同時に呼べる。
            bool hasIsland=this.m_IslandHeights!=null;
            double radius=this.RadiusMeters;
            this.m_Terrain.Material=this.m_Material;
            this.m_Terrain.BuildMillisecondsPerFrame=this.m_BudgetOverride.HasValue?(float)this.m_BudgetOverride.Value:DefaultBuildMilliseconds;
            this.m_Terrain.Configure(this.HeightSource,(float)radius,MaximumLevel,TargetPixels);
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

        /// <summary>描画・接地が共有する地球の高さ正本です(状態を持たず、複数のスレッドから呼べます)。</summary>
        public IThreadSafePlanetHeightProvider HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_BaseHeight,this.m_HeightWidth,this.m_HeightRows,this.RadiusMeters,this.m_IslandHeights,this.m_IslandHash);}
                return this.m_HeightSource;
            }
        }

        /// <summary>
        /// 地球の標高(正距円筒、VGの供給元で補間)に島の上書き層を重ねた高さ正本です。標高は配列へ1回だけ写します(約16 MB)。
        /// 島の格子はTextAssetの読み取り専用ビューで参照し、複製しません。島の海底は海面0で頭打ちにします。
        /// </summary>
        public static IThreadSafePlanetHeightProvider CreateHeightSource(TextAsset baseHeight,int width,int rows,double radius,TextAsset islandHeights,string islandHash){
            if(baseHeight==null){throw new ArgumentException("地球の標高が必要です。");}
            NativeArray<float> island=default;
            if(islandHeights!=null){island=islandHeights.GetData<float>();}
            return CreateHeightSource(baseHeight.GetData<float>().ToArray(),width,rows,radius,islandHeights!=null,island,islandHash);
        }

        /// <summary>
        /// 標高の配列から高さ正本を作ります。Unityのオブジェクトを触らないので、データを事前にmain threadで取り出せばワーカースレッドからも呼べます。
        /// 標高は北の行から南へ、経度-180度の列から東へ並んだ海抜メートルです。
        /// </summary>
        public static IThreadSafePlanetHeightProvider CreateHeightSource(float[] heights,int width,int rows,double radius,bool hasIsland,NativeArray<float> island,string islandHash){
            if(heights==null||heights.Length!=(long)width*rows){throw new ArgumentException("地球標高の寸法が不正です。");}
            var natural=PlanetAxisMappedHeightProvider.ZNorthYPrimeMeridianToEquirectangular(new PlanetEquirectangularHeightProvider(heights,width,rows,radius));
            if(!hasIsland){return natural;}
            int count=EarthToMoonIslandLayout.Resolution*EarthToMoonIslandLayout.Resolution;
            if(island.Length!=count){throw new ArgumentException("島の高さ格子の寸法が不正です。");}
            if(string.IsNullOrWhiteSpace(islandHash)){throw new ArgumentException("島の高さ格子の内容hashが必要です。");}
            var layer=new EarthToMoonIslandHeight(radius,i=>island[i],islandHash,true);
            return new PlanetLayeredHeightProvider(natural,layer);
        }

        /// <summary>島の高さ上書き層(描画と同じ格子、海底は海面0で頭打ち)を返します。受入ショット(S3)の汀線探索に使います。</summary>
        public EarthToMoonIslandHeight CreateIslandLayer(){
            if(this.m_IslandHeights==null){throw new InvalidOperationException("島の高さ格子が設定されていません。");}
            var island=this.m_IslandHeights.GetData<float>();
            if(island.Length!=EarthToMoonIslandLayout.Resolution*EarthToMoonIslandLayout.Resolution){throw new InvalidOperationException("島の高さ格子の寸法が不正です。");}
            return new EarthToMoonIslandHeight(this.RadiusMeters,i=>island[i],this.m_IslandHash,true);
        }

        /// <summary>親空間位置の地表(海面を含む)からの高さ(メートル)を返します。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            if(!EarthToMoonMath.TryToLocal(position,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new PlanetDouble3(x,y,z);
            if(PlanetHeightClearance.Length(point)==0){throw new InvalidOperationException("地球中心では地表クリアランスを定義できません。");}
            return PlanetHeightClearance.GetClearanceMeters(point,this.HeightSource,this.RadiusMeters);
        }

        /// <summary>方向を維持し、描画と同じ地表(海面を含む)から指定距離(メートル)の親空間位置へ投影します。歩行モードの接地に使います。</summary>
        public L.Vector3 SetParentSpaceSurfaceClearance(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            if(!EarthToMoonMath.TryToLocal(position,pose,out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new PlanetDouble3(x,y,z);
            double length=PlanetHeightClearance.Length(point);
            if(length==0){throw new InvalidOperationException("地球中心では地表位置へ投影できません。");}
            PlanetDouble3 projected=PlanetHeightClearance.SetClearanceMeters(point,this.HeightSource,this.RadiusMeters,clearance);
            // 親空間でのdeltaを拡大するだけなので、巨大な絶対座標をfloatへ変換しません。
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(PlanetHeightClearance.Length(projected)/length)));
        }

        /// <summary>親空間位置の真下の地形の標高(メートル、平均半径基準。海と島の海底は0)です。</summary>
        public double GetSurfaceHeightMeters(L.Vector3 position){
            if(!EarthToMoonMath.TryToLocal(position,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new PlanetDouble3(x,y,z);
            if(PlanetHeightClearance.Length(point)==0){throw new InvalidOperationException("地球中心では標高を定義できません。");}
            PlanetDouble3 unit=PlanetHeightClearance.Normalize(point);
            return this.HeightSource.SampleHeightMeters(unit.X,unit.Y,unit.Z,0);
        }
        /// <summary>
        /// 地球の天体座標(+Z北極、+Y経度0、+X東経90度)を、EarthToMoonRideModel.EarthGeographicの親空間へ向ける回転です。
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
