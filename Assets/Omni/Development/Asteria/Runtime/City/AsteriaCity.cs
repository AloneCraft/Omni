using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.VirtualObject;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の City（惑星の中心の Logical Transform、回転なし）に付き、中央都市区の都市（設計書 DevelopmentDocs/Plans/AsteriaCityGeneration.md）の
    /// 建物・公園・広場・回廊・運河を、カメラの近くの区画だけ実行時に作ります（Scene には保存しない）。
    /// 計画は起動時に実証都市の窓（寸法表 city.plan.demo、中心と 1 辺 + 余白）で作ります。
    /// 遠景は、同じ計画から焼いたラスタ（AsteriaCityRaster）を地表シェーダーが窓の中で塗ります（SCALE-1）。
    /// 窓の外は、中央都市区の全体の粗い計画（AsteriaCityRegion。升 500 m）と、その平均を保つ細部（近隣・街路・街区。AsteriaCityDetail）を地表シェーダーが塗り、
    /// 外縁（半径 150 km）の手前でその外側の模様へつなぎます。
    /// 作った区画は小さなテクスチャ（_AsteriaCityTiles、区画ごとに 1 画素）でシェーダーへ知らせ、そこの地面は舗装だけにします（建物はメッシュ）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaCity:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>区画を作る範囲（平面上のカメラからの距離、m）と、片付ける距離。</summary>
        public const double ReferenceBuildRange=14000,ReferenceReleaseRange=16000;
        /// <summary>区画を作るカメラの高さの上限（m）。</summary>
        public const double ReferenceMaximumViewerAltitude=30000;
        /// <summary>区画を片付ける高さは、作る高さの上限のこの倍（境で全区画の作り直しを繰り返さない）。</summary>
        public const double ReleaseAltitudeFactor=1.1;
        /// <summary>詳細（屋根のパラペット・庇・屋上設備）へ上がる、区画の大きさ（区画の 1 辺が画面に占める画素）。2 km の区画で約 1.9 km 以内（屋根の 1 m が約 0.5 画素になる距離）。</summary>
        public const double DetailEnterPixels=1000;
        /// <summary>詳細の試験の区画に要る建物の数の下限。</summary>
        public const int DetailMinimumBuildings=30;
        /// <summary>キットの外装（トリムシートを実寸に敷いた壁と屋根）へ上がる、区画の大きさ（区画の 1 辺が画面に占める画素）。2 km の区画で約 470 m 以内。窓（2 m）が見え始めるのは約 500 m。
        /// これより遠くは、基本の区画のシェーダーが描く窓の平均のほうが安定して明るい。</summary>
        public const double ShellEnterPixels=4000;
        /// <summary>外装の入口の手前で、あらかじめ区画の表現を持ち始める大きさの割合（段 0 のまま持つ。入口から離れたら手放す）。</summary>
        public const double ShellWatchFactor=0.8;
        /// <summary>1 フレームに作る区画の数。</summary>
        public const int TilesPerFrame=1;
        /// <summary>近景の細部（各階の縁の出っ張り・縦のフィン）を作る範囲。視点から水平 NearRadius 以内の建物の、視点の上下 NearHalfWindow の階だけ。</summary>
        public const float NearRadius=180f,NearHalfWindow=60f;
        /// <summary>視点が作った位置からこれだけ動いたら作り直す（m）。範囲の余裕（NearRadius の内側）に収まるので、動いている間も細部が途切れない。</summary>
        public const float NearRebuildDistance=40f;
        /// <summary>近景の細部を作る視点の高さの上限（区画の地面から、m）。これより上は、範囲の高さ（上下 NearHalfWindow）が建物に届かない。</summary>
        public const float NearMaxAltitude=1500f;

        private static readonly int PlanId=Shader.PropertyToID("_AsteriaCityPlan");
        private static readonly int LightsId=Shader.PropertyToID("_AsteriaCityLights");
        private static readonly int PlanRectId=Shader.PropertyToID("_AsteriaCityPlanRect");
        private static readonly int TilesId=Shader.PropertyToID("_AsteriaCityTiles");
        private static readonly int TileInfoId=Shader.PropertyToID("_AsteriaCityTileInfo");
        private static readonly int Axes0Id=Shader.PropertyToID("_AsteriaCityAxes0");
        private static readonly int Axes1Id=Shader.PropertyToID("_AsteriaCityAxes1");
        private static readonly int Axes2Id=Shader.PropertyToID("_AsteriaCityAxes2");
        private static readonly int RegionPlanId=Shader.PropertyToID("_AsteriaCityRegionPlan");
        private static readonly int RegionLightsId=Shader.PropertyToID("_AsteriaCityRegionLights");
        private static readonly int RegionRectId=Shader.PropertyToID("_AsteriaCityRegionRect");
        private static readonly int RegionFrameId=Shader.PropertyToID("_AsteriaCityRegionFrame");
        private static readonly int RegionDetailId=Shader.PropertyToID("_AsteriaCityRegionDetail");
        private static readonly int RegionRolesId=Shader.PropertyToID("_AsteriaCityRegionRoles");
        /// <summary>1 フレームに粗い計画（段 2）を作ってよい時間（ミリ秒。BUD-1）。</summary>
        public const double RegionMillisecondsPerFrame=3;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        // キットの外装（DevelopmentDocs/Plans/AsteriaBlenderKit.md「統合」）。ビルドでは preloaded のティアの採用結果（AsteriaKitCatalog.Current）が優先される。
        [SerializeField]private AsteriaKitCatalog m_KitCatalog;

        private Camera m_ViewerCamera;
        private AsteriaCityModel m_Model;
        private AsteriaTileSet m_Tiles;
        private HashSet<long> m_Planned;
        private Texture2D m_Plan,m_Lights,m_Mask,m_RegionPlan,m_RegionLights;
        private AsteriaCityRegion m_Region;
        private System.Diagnostics.Stopwatch m_RegionWatch;
        private int m_TileX0,m_TileY0,m_TileCount;
        private bool m_MaskDirty;
        private bool m_Near;
        // 詳細の試験: 名所の塔（Hero）がある区画 1 つ
        private AsteriaTileSet m_DetailTiles;
        private AsteriaCityTileDetail m_Detail;
        private VirtualObjectController m_DetailController;
        private long m_DetailKey;
        private int m_DetailX,m_DetailY;
        // キットの外装: 作った区画ごとに、段（LOD2・LOD1）の Virtual Object を持つ
        private sealed class ShellEntry{
            public VirtualObjectController Controller;
            public AsteriaCityKitShell Shell;
        }
        private AsteriaTileSet m_ShellTiles;
        // 近景の細部: 外装を描いている区画ごとに、視点の近くだけの細部を作る。作り直しは新しい世代を作り終えてから古い世代を手放す（途切れさせない）
        private sealed class NearEntry{
            public AsteriaCityKitShell Current,Pending;
            public Vector3 CurrentAnchor,PendingAnchor;
            public int Generation;
        }
        private AsteriaTileSet m_NearTiles;
        private readonly Dictionary<long,NearEntry> m_Near2=new();
        private readonly List<long> m_NearRemove=new();
        private AsteriaKitCatalog m_Catalog;
        private readonly Dictionary<long,ShellEntry> m_Shells=new();
        private readonly List<long> m_ShellRemove=new();
        private readonly List<long> m_ShellKeys=new();
        private readonly List<long> m_Wanted=new();
        private readonly List<long> m_Release=new();

        /// <summary>作った区画の数。</summary>
        public int TileCount=>this.m_Tiles?.Count??0;
        /// <summary>まだ作っていない、カメラの近くの区画の数（撮影の待ちに使います）。</summary>
        public int PendingCount{get;private set;}
        /// <summary>作った区画の頂点の合計（診断用）。</summary>
        public int VertexCount=>this.m_Tiles?.VertexCount??0;
        /// <summary>最後に区画を 1 つ作るのにかかった時間（ミリ秒、診断用）。</summary>
        public double LastBuildMilliseconds{get;private set;}
        /// <summary>計画を作るのにかかった時間（ミリ秒、診断用）。</summary>
        public double PlanMilliseconds=>this.m_Model?.PlanMilliseconds??0;
        /// <summary>遠景のラスタを焼くのにかかった時間（ミリ秒、診断用）。</summary>
        public double RasterMilliseconds{get;private set;}
        /// <summary>中央都市区の粗い計画（段 2）の準備の進み（0..1）と、作るのにかかった時間（ミリ秒、診断用）。</summary>
        public float RegionProgress=>this.m_Region==null?0:(float)this.m_Region.RowsDone/this.m_Region.Grid.Ny;
        public double RegionMilliseconds{get;private set;}
        /// <summary>計画の街区・建物の数（診断用）。</summary>
        public int BlockCount=>this.m_Model?.Blocks.Blocks.Count??0;
        public int BuildingCount=>this.m_Model?.Blocks.Buildings.Count??0;
        /// <summary>詳細の試験の区画の枠（中心の地面の位置と、X 東・Y 上・Z 北の回転。天体座標）。Start の後。</summary>
        public bool TryGetDetailFrame(out AsteriaLocalFrame frame){
            if(this.m_Detail==null||this.m_Model==null){frame=default;return false;}
            frame=this.m_Model.TileFrame(this.m_DetailX,this.m_DetailY);
            return true;
        }

        /// <summary>false にすると、詳細は段 0（基本の区画だけ）へ戻る（A/B の比較用）。</summary>
        public bool DetailEnabled{get;set;}=true;
        /// <summary>詳細を描いているか（試験の区画）。</summary>
        public bool DetailShown=>this.m_Detail!=null&&this.m_Detail.IsShown;
        /// <summary>詳細が描いている三角形の数と、最後に作るのにかかった時間（ミリ秒）、直近の区画の大きさ（画素）。</summary>
        public int DetailTriangles=>this.m_Detail?.TriangleCount??0;
        public double DetailBuildMilliseconds=>this.m_Detail?.LastBuildMilliseconds??0;
        /// <summary>詳細を作り終えるまでの合計（ミリ秒）と、Prepare を呼んだ回数（1 回あたりが 1 フレームの停止の目安）。</summary>
        public double DetailTotalBuildMilliseconds=>this.m_Detail?.TotalBuildMilliseconds??0;
        public int DetailPrepareCalls=>this.m_Detail?.PrepareCalls??0;
        public double DetailPixels{get;private set;}
        /// <summary>高さの条件（区画を作る範囲）に入っているか（ヒステリシス後）。</summary>
        public bool NearGate=>this.m_Near;

        /// <summary>false にすると、キットの外装は段 0（描かない）へ戻る（A/B の比較用）。</summary>
        public bool ShellEnabled{get;set;}=true;
        /// <summary>キットの外装が使えるか（カタログと材質がある）。</summary>
        public bool ShellAvailable=>this.m_Catalog!=null&&this.m_Catalog.Material!=null;
        /// <summary>採用しているカタログのティア（無ければ null）。</summary>
        public string ShellTier=>this.m_Catalog?.Tier;
        /// <summary>外装の表現を持っている区画の数、いま描いている区画の数、描いている三角形の合計（診断用）。</summary>
        public int ShellTileCount=>this.m_Shells.Count;
        public int ShellShown{get;private set;}
        public int ShellTriangles{get;private set;}
        /// <summary>外装の最後に作った区画の作成時間（合計 ms、診断用）。</summary>
        public double ShellLastBuildMilliseconds{get;private set;}

        /// <summary>false にすると、近景の細部（出っ張り・フィン）は作らない（A/B の比較用）。外装が使えなければ何も作らない。</summary>
        public bool NearEnabled{get;set;}=true;
        /// <summary>近景の細部を描いている区画の数と三角形の合計、作り直した回数、直近の Prepare 1 回の最長（ミリ秒。診断用）。</summary>
        public int NearShown{get;private set;}
        public int NearTriangles{get;private set;}
        public int NearRebuilds{get;private set;}
        public double NearMaxCallMilliseconds{get;private set;}

        /// <summary>
        /// 区画を作る高さの条件。作る側の上限は limit、いったん作ったあとは limit × <see cref="ReleaseAltitudeFactor"/> まで保つ
        /// （境で上下しても全区画を作り直さない。AGENTS.md 不変条件: 状態切替はヒステリシス）。
        /// </summary>
        public static bool IsNearAltitude(bool wasNear,double altitude,double limit)=>altitude<=(wasNear?limit*ReleaseAltitudeFactor:limit);

        /// <summary>名所の塔の足元の地面の高さ（m、基準半径から。撮影の高さの目安）。</summary>
        public double HeroGround=>this.m_Model==null?double.NaN:this.m_Model.Ground(this.m_Model.Environment.Hero.X,this.m_Model.Environment.Hero.Y);

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,Material material,L.Transform viewer,AsteriaKitCatalog kitCatalog=null){
            this.m_Shading=shading;
            this.m_Material=material;
            this.m_Viewer=viewer;
            this.m_KitCatalog=kitCatalog;
        }

        /// <summary>実行時に作る区画の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
            if(this.m_KitCatalog!=null&&this.m_KitCatalog.Material!=null){destination.Add(this.m_KitCatalog.Material);}
            AsteriaKitCatalog current=AsteriaKitCatalog.Current;
            if(current!=null&&current.Material!=null&&!destination.Contains(current.Material)){destination.Add(current.Material);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Material==null||this.m_Viewer==null){
                Debug.LogError("[Asteria] 都市の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_ViewerCamera=this.m_Viewer.GetComponent<Camera>();
            AsteriaWorld world=this.m_Shading.World;
            AsteriaNode demo=world.Node("city","plan","demo");
            double[] center=demo.Numbers("center");
            double size=demo.Number("size")+2*demo.Number("margin");
            this.m_Model=new AsteriaCityModel(world,new AsteriaHeightSource(world,this.m_Shading.Layout),new CityPoint(center[0],center[1]),size);
            this.m_Planned=new HashSet<long>(this.m_Model.TileKeys);
            this.m_Tiles=new AsteriaTileSet(this.transform,"CityTile",this.m_Material);
            this.m_DetailTiles=new AsteriaTileSet(this.transform,"CityDetail",this.m_Material);
            // キットの外装: ビルドのティアの採用結果があればそれ、無ければ City が参照するマスター
            this.m_Catalog=AsteriaKitCatalog.Current!=null?AsteriaKitCatalog.Current:this.m_KitCatalog;
            if(this.ShellAvailable){
                this.m_ShellTiles=new AsteriaTileSet(this.transform,"CityShell_",this.m_Catalog.Material);
                this.m_NearTiles=new AsteriaTileSet(this.transform,"CityNear_",this.m_Catalog.Material);
            }
            // 名所の塔の区画そのものは広場で建物が少ないので、塔にいちばん近い、建物の多い区画
            if(this.m_Model.TryNearestBuildingTile(this.m_Model.Environment.Hero.X,this.m_Model.Environment.Hero.Y,DetailMinimumBuildings,out int detailX,out int detailY)&&
               this.m_Planned.Contains(AsteriaCityModel.Key(detailX,detailY))){
                this.m_DetailKey=AsteriaCityModel.Key(detailX,detailY);
                this.m_DetailX=detailX;this.m_DetailY=detailY;
                this.m_Detail=new AsteriaCityTileDetail(this.m_Model,this.m_DetailTiles,detailX,detailY);
                this.m_DetailController=new VirtualObjectController(new VirtualObjectSelector(new[]{DetailEnterPixels},1.25),new IVirtualRepresentation[]{null,this.m_Detail});
            }
            this.PublishRaster();
            Debug.Log(FormattableString.Invariant($"[Asteria] 都市の計画: 街区 {this.BlockCount}・建物 {this.BuildingCount}・区画 {this.m_Planned.Count}（{this.PlanMilliseconds:0} ms、遠景のラスタ {this.RasterMilliseconds:0} ms）"));
        }

        /// <summary>遠景のラスタと区画の印を作り、シェーダーへ渡します。</summary>
        private void PublishRaster(){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            double trunkWidth=this.m_Shading.World.Node("landmarks","maglev").Number("trackWidth");
            var raster=new AsteriaCityRaster(this.m_Model.Environment,this.m_Model.Skeleton,this.m_Model.Corridors,this.m_Model.Blocks,this.m_Model.Districts.Grid,trunkWidth);
            CityGrid g=raster.Grid;
            // 窓の外（中央都市区の全体）の粗い計画: 窓の統計から表を作り、升は Update で少しずつ作る（作り終えたら地表へ渡す）
            this.m_RegionWatch=System.Diagnostics.Stopwatch.StartNew();
            this.m_Region=new AsteriaCityRegion(this.m_Model.Environment,this.m_Model.Skeleton,this.m_Shading.Layout,raster,trunkWidth);
            this.m_RegionWatch.Stop();
            this.RegionMilliseconds=this.m_RegionWatch.Elapsed.TotalMilliseconds;
            this.m_Plan=new Texture2D(g.Nx,g.Ny,TextureFormat.RGBA32,true,true){name="AsteriaCityPlan",hideFlags=HideFlags.DontSave,filterMode=FilterMode.Trilinear,anisoLevel=8,wrapMode=TextureWrapMode.Clamp};
            this.m_Plan.SetPixelData(raster.Surface,0);
            this.m_Plan.Apply(true,true);
            this.m_Lights=new Texture2D(g.Nx,g.Ny,TextureFormat.RGBA32,true,true){name="AsteriaCityLights",hideFlags=HideFlags.DontSave,filterMode=FilterMode.Trilinear,anisoLevel=8,wrapMode=TextureWrapMode.Clamp};
            this.m_Lights.SetPixelData(raster.Lights,0);
            this.m_Lights.Apply(true,true);
            // 区画の印は窓を覆う正方形（区画の番号の原点 m_TileX0・m_TileY0）
            CityGrid w=this.m_Model.Districts.Grid;
            AsteriaCityModel.TileOf(w.X0,w.Y0,out this.m_TileX0,out this.m_TileY0);
            AsteriaCityModel.TileOf(w.X1,w.Y1,out int tx1,out int ty1);
            this.m_TileCount=Math.Max(tx1-this.m_TileX0,ty1-this.m_TileY0)+1;
            this.m_Mask=new Texture2D(this.m_TileCount,this.m_TileCount,TextureFormat.R8,false,true){name="AsteriaCityTiles",hideFlags=HideFlags.DontSave,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            this.m_Mask.SetPixelData(new byte[this.m_TileCount*this.m_TileCount],0);
            this.m_Mask.Apply(false,false);
            this.m_Model.LayoutAxes(out Vector4 axis0,out Vector4 axis1,out Vector4 axis2);
            Shader.SetGlobalVector(Axes0Id,axis0);
            Shader.SetGlobalVector(Axes1Id,axis1);
            Shader.SetGlobalVector(Axes2Id,axis2);
            Shader.SetGlobalTexture(PlanId,this.m_Plan);
            Shader.SetGlobalTexture(LightsId,this.m_Lights);
            Shader.SetGlobalVector(PlanRectId,new Vector4((float)g.X0,(float)g.Y0,(float)(g.Nx*g.Cell),(float)(g.Ny*g.Cell)));
            Shader.SetGlobalTexture(TilesId,this.m_Mask);
            Shader.SetGlobalVector(TileInfoId,new Vector4((float)AsteriaCityModel.TileSize,this.m_TileX0,this.m_TileY0,this.m_TileCount));
            this.RasterMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>シェーダーへ知らせる、作った区画の印。</summary>
        private void Mark(long key,bool built){
            AsteriaCityModel.FromKey(key,out int ix,out int iy);
            int i=ix-this.m_TileX0,j=iy-this.m_TileY0;
            if(i<0||j<0||i>=this.m_TileCount||j>=this.m_TileCount){return;}
            this.m_Mask.SetPixel(i,j,new Color(built?1:0,0,0,0));
            this.m_MaskDirty=true;
        }

        /// <summary>粗い計画の升を少しずつ作り、作り終えたら地表のシェーダーへ渡します。</summary>
        private void StepRegion(){
            if(this.m_Region==null||this.m_Region.Done&&this.m_RegionPlan!=null){return;}
            this.m_RegionWatch.Start();
            if(!this.m_Region.Done){this.m_Region.StepFor(RegionMillisecondsPerFrame);}
            if(this.m_Region.Done){this.PublishRegion();}
            this.m_RegionWatch.Stop();
            this.RegionMilliseconds=this.m_RegionWatch.Elapsed.TotalMilliseconds;
        }

        private void PublishRegion(){
            CityGrid g=this.m_Region.Grid;
            this.m_RegionPlan=new Texture2D(g.Nx,g.Ny,TextureFormat.RGBA32,true,true){name="AsteriaCityRegionPlan",hideFlags=HideFlags.DontSave,filterMode=FilterMode.Trilinear,anisoLevel=8,wrapMode=TextureWrapMode.Clamp};
            this.m_RegionPlan.SetPixelData(this.m_Region.Plan,0);
            this.m_RegionPlan.Apply(true,true);
            this.m_RegionLights=new Texture2D(g.Nx,g.Ny,TextureFormat.RGBA32,true,true){name="AsteriaCityRegionLights",hideFlags=HideFlags.DontSave,filterMode=FilterMode.Trilinear,anisoLevel=8,wrapMode=TextureWrapMode.Clamp};
            this.m_RegionLights.SetPixelData(this.m_Region.Lights,0);
            this.m_RegionLights.Apply(true,true);
            Shader.SetGlobalTexture(RegionPlanId,this.m_RegionPlan);
            Shader.SetGlobalTexture(RegionLightsId,this.m_RegionLights);
            Shader.SetGlobalVector(RegionRectId,new Vector4((float)g.X0,(float)g.Y0,(float)(g.Nx*g.Cell),(float)(g.Ny*g.Cell)));
            // 升より細かい模様（近隣・街路・街区）の規則。粗い計画の平均を保ったまま、地表のシェーダーが画素ごとに足す
            this.m_Region.Detail.ShaderValues(out float[] frame,out float[] parameters,out float[] roleValues);
            Shader.SetGlobalVector(RegionFrameId,new Vector4(frame[0],frame[1],frame[2],frame[3]));
            Shader.SetGlobalVector(RegionDetailId,new Vector4(parameters[0],parameters[1],parameters[2],parameters[3]));
            var roles=new Vector4[AsteriaCityDetail.RoleSlots];
            for(int slot=0;slot<roles.Length;slot++){roles[slot]=new Vector4(roleValues[4*slot],roleValues[4*slot+1],roleValues[4*slot+2],roleValues[4*slot+3]);}
            Shader.SetGlobalVectorArray(RegionRolesId,roles);
        }

        private void Update(){
            if(this.m_Model==null){return;}
            this.StepRegion();
            this.m_Tiles.Flush(false);
            this.m_DetailTiles.Flush(false);
            this.m_ShellTiles?.Flush(false);
            this.m_NearTiles?.Flush(false);
            double scale=AsteriaViewScale.Factor(this.m_ViewerCamera);
            double BuildRange=ReferenceBuildRange*scale,ReleaseRange=ReferenceReleaseRange*scale;
            bool near=this.TryViewer(out double vx,out double vy,out double altitude)&&IsNearAltitude(this.m_Near,altitude,ReferenceMaximumViewerAltitude*scale);
            this.m_Near=near;
            this.m_Wanted.Clear();
            this.m_Release.Clear();
            if(near){
                foreach(long key in this.m_Planned){
                    if(this.m_Tiles.Contains(key)||Distance(key,vx,vy)>BuildRange){continue;}
                    this.m_Wanted.Add(key);
                }
                this.m_Wanted.Sort((a,b)=>Distance(a,vx,vy).CompareTo(Distance(b,vx,vy)));
            }
            foreach(long key in this.m_Tiles.Keys){
                if(!near||Distance(key,vx,vy)>ReleaseRange){this.m_Release.Add(key);}
            }
            foreach(long key in this.m_Release){
                this.m_Tiles.Release(key);
                this.Mark(key,false);
            }
            int built=0;
            foreach(long key in this.m_Wanted){
                if(built>=TilesPerFrame){break;}
                this.Create(key);
                built++;
            }
            this.PendingCount=this.m_Wanted.Count-built;
            if(this.m_MaskDirty){this.m_Mask.Apply(false,false);this.m_MaskDirty=false;}
            this.UpdateDetail();
            this.UpdateShells();
            this.UpdateNear();
        }

        /// <summary>
        /// 近景の細部を、外装を描いている区画のうち視点の近くの区画ごとに持つ。視点が作った位置から NearRebuildDistance 動いたら新しい世代を作り（外装と同じ 3 ms/回の予算）、
        /// 作り終えたら新旧を入れ替える（旧を手放すのは新を描いた後）。外装が無い（遠い・片付いた）区画、視点が高い、無効のときは持たない。
        /// </summary>
        private void UpdateNear(){
            this.NearShown=this.NearTriangles=0;
            if(this.m_NearTiles==null){return;}
            double ex=0,ey=0,ez=0;
            bool active=this.NearEnabled&&this.ShellEnabled&&this.m_ViewerCamera!=null&&this.TryEyeOffset(out ex,out ey,out ez);
            this.m_NearRemove.Clear();
            foreach(KeyValuePair<long,NearEntry> pair in this.m_Near2){
                if(!active||!this.m_Shells.TryGetValue(pair.Key,out ShellEntry shell)||!shell.Shell.IsShown){this.m_NearRemove.Add(pair.Key);}
            }
            if(active){
                foreach(KeyValuePair<long,ShellEntry> pair in this.m_Shells){
                    if(!pair.Value.Shell.IsShown){continue;}
                    AsteriaCityModel.FromKey(pair.Key,out int ix,out int iy);
                    AsteriaLocalFrame frame=this.m_Model.TileFrame(ix,iy);
                    Vector3 eye=frame.Local(ex,ey,ez);
                    this.m_Near2.TryGetValue(pair.Key,out NearEntry entry);
                    float half=(float)AsteriaCityModel.TileSize*0.5f;
                    float dx=Mathf.Max(0f,Mathf.Abs(eye.x)-half),dz=Mathf.Max(0f,Mathf.Abs(eye.z)-half);
                    // 区画の外側へ作る範囲が広がる分の余裕（作り直しの距離）を含めて、近い区画だけ
                    bool wanted=eye.y<=NearMaxAltitude&&Mathf.Sqrt(dx*dx+dz*dz)<=NearRadius-NearRebuildDistance;
                    if(!wanted){
                        if(entry!=null){this.m_NearRemove.Add(pair.Key);}
                        continue;
                    }
                    if(entry==null){
                        entry=new NearEntry();
                        this.m_Near2.Add(pair.Key,entry);
                    }
                    if(entry.Pending==null&&(entry.Current==null||(eye-entry.CurrentAnchor).sqrMagnitude>NearRebuildDistance*NearRebuildDistance)){
                        entry.Generation++;
                        entry.PendingAnchor=eye;
                        entry.Pending=new AsteriaCityKitShell(this.m_Model,this.m_NearTiles,this.m_Catalog,ix,iy,new AsteriaCityModel.NearView(eye,NearRadius,NearHalfWindow),entry.Generation);
                    }
                    if(entry.Pending!=null){
                        entry.Pending.Prepare();
                        if(entry.Pending.MaxBuildMilliseconds>this.NearMaxCallMilliseconds){this.NearMaxCallMilliseconds=entry.Pending.MaxBuildMilliseconds;}
                        if(entry.Pending.IsReady){
                            entry.Pending.Show();
                            if(entry.Current!=null){entry.Current.Hide();entry.Current.Discard();}
                            entry.Current=entry.Pending;entry.CurrentAnchor=entry.PendingAnchor;entry.Pending=null;
                            this.NearRebuilds++;
                        }
                    }
                }
            }
            foreach(long key in this.m_NearRemove){
                if(this.m_Near2.TryGetValue(key,out NearEntry e)){this.ReleaseNear(e);this.m_Near2.Remove(key);}
            }
            foreach(NearEntry e in this.m_Near2.Values){
                if(e.Current!=null&&e.Current.IsShown){this.NearShown++;this.NearTriangles+=e.Current.TriangleCount;}
            }
        }

        private void ReleaseNear(NearEntry e){
            if(e.Pending!=null){e.Pending.Discard();e.Pending=null;}
            if(e.Current!=null){e.Current.Hide();e.Current.Discard();e.Current=null;}
        }

        /// <summary>
        /// キットの外装（段 0 描かない / 段 1 外装）を、基本の区画が作られている区画ごとに選ぶ。基本の区画が無い区画は持たない（外装だけが宙に浮かない）。
        /// 入口（ShellEnterPixels）の ShellWatchFactor 倍に近づいた区画から表現を持ち、入口から離れたら手放す。
        /// </summary>
        private void UpdateShells(){
            this.ShellShown=this.ShellTriangles=0;
            if(!this.ShellAvailable){return;}
            Camera camera=this.m_ViewerCamera;
            double ex=0,ey=0,ez=0;
            bool active=this.ShellEnabled&&camera!=null&&this.TryEyeOffset(out ex,out ey,out ez);
            if(!active){
                this.ReleaseShells();
                return;
            }
            double height=AsteriaViewScale.ScreenHeight(camera);
            float projection=VirtualObjectSelector.ProjectionScale(camera.fieldOfView*Mathf.Deg2Rad,(float)(height>0?height:1080));
            this.m_ShellKeys.Clear();
            foreach(long key in this.m_Tiles.Keys){this.m_ShellKeys.Add(key);}
            foreach(long key in this.m_ShellKeys){
                AsteriaCityModel.FromKey(key,out int ix,out int iy);
                AsteriaLocalFrame center=this.m_Model.TileFrame(ix,iy);
                double dx=ex-center.X,dy=ey-center.Y,dz=ez-center.Z;
                double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                double pixels=distance>0?VirtualObjectSelector.LinearScreenSize((float)AsteriaCityModel.TileSize,(float)distance,projection):0;
                if(!this.m_Shells.TryGetValue(key,out ShellEntry entry)){
                    if(pixels<ShellEnterPixels*ShellWatchFactor){continue;}
                    entry=this.CreateShell(ix,iy);
                    this.m_Shells.Add(key,entry);
                }
                entry.Controller.Tick(pixels);
            }
            this.m_ShellRemove.Clear();
            foreach(KeyValuePair<long,ShellEntry> pair in this.m_Shells){
                ShellEntry e=pair.Value;
                if(!this.m_Tiles.Contains(pair.Key)){this.m_ShellRemove.Add(pair.Key);continue;}
                if(e.Shell.IsShown){this.ShellShown++;this.ShellTriangles+=e.Shell.TriangleCount;}
                this.ShellLastBuildMilliseconds=e.Shell.LastBuildMilliseconds;
            }
            // 基本の区画が片付いた区画の外装を片付ける。入口からだいぶ離れた段 0 の区画も手放す（持ち続けない）。
            foreach(KeyValuePair<long,ShellEntry> pair in this.m_Shells){
                if(this.m_ShellRemove.Contains(pair.Key)){continue;}
                if(pair.Value.Controller.Level==0&&!pair.Value.Shell.IsReady){
                    AsteriaCityModel.FromKey(pair.Key,out int ix,out int iy);
                    AsteriaLocalFrame center=this.m_Model.TileFrame(ix,iy);
                    double dx=ex-center.X,dy=ey-center.Y,dz=ez-center.Z;
                    double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                    double pixels=distance>0?VirtualObjectSelector.LinearScreenSize((float)AsteriaCityModel.TileSize,(float)distance,projection):0;
                    if(pixels<ShellEnterPixels*ShellWatchFactor*0.5){this.m_ShellRemove.Add(pair.Key);}
                }
            }
            foreach(long key in this.m_ShellRemove){
                if(this.m_Shells.TryGetValue(key,out ShellEntry e)){e.Controller.ReleaseAll();e.Shell.Discard();this.m_Shells.Remove(key);}
            }
        }

        /// <summary>外装の区画ごとの診断（段・三角形・敷いた建物の数・描画の状態）。kitshell:diag が返す。</summary>
        public string ShellDiagnostics(){
            var b=new System.Text.StringBuilder();
            foreach(KeyValuePair<long,ShellEntry> pair in this.m_Shells){
                ShellEntry e=pair.Value;
                AsteriaCityModel.FromKey(pair.Key,out int ix,out int iy);
                b.Append(FormattableString.Invariant($"tile {ix},{iy} level={e.Controller.Level} desired={e.Controller.DesiredLevel} failure={(e.Controller.LastFailure==null?"none":e.Controller.LastFailure.Message)}"));
                AsteriaCityKitShell shell=e.Shell;
                int enabledChunks=0;
                for(int c=0;c<shell.ChunkCount;c++){
                    Transform child=this.transform.Find("CityShell_"+AsteriaCityKitShell.ChunkKey(pair.Key,c));
                    var renderer=child!=null?child.GetComponent<MeshRenderer>():null;
                    if(renderer!=null&&renderer.enabled&&renderer.sharedMaterial!=null){enabledChunks++;}
                }
                b.Append(FormattableString.Invariant($" | shown={shell.IsShown} ready={shell.IsReady} tri={shell.TriangleCount} chunks={shell.ChunkCount} renderers={enabledChunks} dressed={shell.Dressed} skipped={shell.Skipped} calls={shell.PrepareCalls} totalMs={shell.TotalBuildMilliseconds:0.0} maxCallMs={shell.MaxBuildMilliseconds:0.0}"));
                b.AppendLine();
            }
            return b.Length==0?"(外装の区画なし)":b.ToString();
        }

        /// <summary>カメラの、City（惑星の中心）からの位置（天体座標、m）。</summary>
        private bool TryEyeOffset(out double x,out double y,out double z){
            x=y=z=0;
            return AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)&&AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 origin)&&
                   AsteriaMath.TryDifference(eye,origin,out x,out y,out z);
        }

        private ShellEntry CreateShell(int ix,int iy){
            var entry=new ShellEntry{Shell=new AsteriaCityKitShell(this.m_Model,this.m_ShellTiles,this.m_Catalog,ix,iy)};
            entry.Controller=new VirtualObjectController(new VirtualObjectSelector(new[]{ShellEnterPixels},1.25),new IVirtualRepresentation[]{null,entry.Shell});
            return entry;
        }

        private void ReleaseShells(){
            foreach(NearEntry n in this.m_Near2.Values){this.ReleaseNear(n);}
            this.m_Near2.Clear();
            foreach(ShellEntry e in this.m_Shells.Values){e.Controller.ReleaseAll();e.Shell.Discard();}
            this.m_Shells.Clear();
        }

        /// <summary>詳細（Virtual Object の R2）の段を選ぶ。基本の区画が作られている間だけ上がる（基本の区画が無いとき、詳細だけが宙に浮かない）。</summary>
        private void UpdateDetail(){
            if(this.m_DetailController==null){return;}
            double pixels=0;
            Camera camera=this.m_ViewerCamera;
            if(this.DetailEnabled&&camera!=null&&this.m_Tiles.Contains(this.m_DetailKey)&&
               AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)&&AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 origin)&&
               AsteriaMath.TryDifference(eye,origin,out double ex,out double ey,out double ez)){
                this.m_Detail.GetCenter(out double cx,out double cy,out double cz);
                double distance=Math.Sqrt((ex-cx)*(ex-cx)+(ey-cy)*(ey-cy)+(ez-cz)*(ez-cz));
                double height=AsteriaViewScale.ScreenHeight(camera);
                float projection=VirtualObjectSelector.ProjectionScale(camera.fieldOfView*Mathf.Deg2Rad,(float)(height>0?height:1080));
                if(distance>0){pixels=VirtualObjectSelector.LinearScreenSize((float)AsteriaCityModel.TileSize,(float)distance,projection);}
            }
            this.DetailPixels=pixels;
            this.m_DetailController.Tick(pixels);
        }

        private static double Distance(long key,double x,double y){
            AsteriaCityModel.FromKey(key,out int ix,out int iy);
            AsteriaCityModel.TileCenter(ix,iy,out double cx,out double cy);
            return Math.Sqrt((cx-x)*(cx-x)+(cy-y)*(cy-y));
        }

        /// <summary>カメラの都市の平面座標と高さ（基準半径から）。</summary>
        private bool TryViewer(out double x,out double y,out double altitude){
            x=y=0;altitude=double.PositiveInfinity;
            if(!AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)||
               !AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 center)||
               !AsteriaMath.TryDifference(eye,center,out double bx,out double by,out double bz)){return false;}
            double r=Math.Sqrt(bx*bx+by*by+bz*bz);
            if(!(r>0)){return false;}
            altitude=r-this.m_Shading.Layout.Radius;
            return this.m_Model.TryPlane(bx/r,by/r,bz/r,out x,out y);
        }

        private void Create(long key){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            AsteriaCityModel.FromKey(key,out int ix,out int iy);
            AsteriaMeshKit kit=this.m_Model.BuildTile(ix,iy,out AsteriaLocalFrame frame);
            Mesh mesh=kit.Build("AsteriaCityTile"+ix+"_"+iy,0);
            this.m_Tiles.Add(key,frame.X,frame.Y,frame.Z,frame.Rotation,mesh);
            this.Mark(key,true);
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        private void OnDestroy(){
            this.ReleaseShells();
            this.m_NearTiles?.Clear();
            this.m_ShellTiles?.Clear();
            this.m_DetailController?.ReleaseAll();
            this.m_DetailTiles?.Clear();
            this.m_Tiles?.Clear();
            if(this.m_Plan!=null){
                // 窓を無効（幅 0）にして、地表を元の模様へ戻す
                Shader.SetGlobalVector(PlanRectId,Vector4.zero);
                Shader.SetGlobalVector(RegionRectId,Vector4.zero);
                Shader.SetGlobalVector(RegionDetailId,Vector4.zero);
                Shader.SetGlobalTexture(RegionPlanId,Texture2D.blackTexture);
                Shader.SetGlobalTexture(RegionLightsId,Texture2D.blackTexture);
                if(this.m_RegionPlan!=null){Destroy(this.m_RegionPlan);}
                if(this.m_RegionLights!=null){Destroy(this.m_RegionLights);}
                Shader.SetGlobalTexture(PlanId,Texture2D.blackTexture);
                Shader.SetGlobalTexture(LightsId,Texture2D.blackTexture);
                Shader.SetGlobalTexture(TilesId,Texture2D.blackTexture);
                Destroy(this.m_Plan);
                Destroy(this.m_Lights);
                Destroy(this.m_Mask);
            }
        }
    }
}
