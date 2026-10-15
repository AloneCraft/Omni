using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の City（惑星の中心の Logical Transform、回転なし）に付き、中央都市区の都市（設計書 Docs/Plans/AsteriaCityGeneration.md）の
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
        /// <summary>1 フレームに作る区画の数。</summary>
        public const int TilesPerFrame=1;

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

        private Camera m_ViewerCamera;
        private AsteriaCityModel m_Model;
        private AsteriaTileSet m_Tiles;
        private HashSet<long> m_Planned;
        private Texture2D m_Plan,m_Lights,m_Mask,m_RegionPlan,m_RegionLights;
        private AsteriaCityRegion m_Region;
        private System.Diagnostics.Stopwatch m_RegionWatch;
        private int m_TileX0,m_TileY0,m_TileCount;
        private bool m_MaskDirty;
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
        /// <summary>名所の塔の足元の地面の高さ（m、基準半径から。撮影の高さの目安）。</summary>
        public double HeroGround=>this.m_Model==null?double.NaN:this.m_Model.Ground(this.m_Model.Environment.Hero.X,this.m_Model.Environment.Hero.Y);

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,Material material,L.Transform viewer){
            this.m_Shading=shading;
            this.m_Material=material;
            this.m_Viewer=viewer;
        }

        /// <summary>実行時に作る区画の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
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
            double scale=AsteriaViewScale.Factor(this.m_ViewerCamera);
            double BuildRange=ReferenceBuildRange*scale,ReleaseRange=ReferenceReleaseRange*scale;
            bool near=this.TryViewer(out double vx,out double vy,out double altitude)&&altitude<=ReferenceMaximumViewerAltitude*scale;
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
