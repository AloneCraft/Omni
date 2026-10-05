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
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaCity:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>区画を作る範囲（平面上のカメラからの距離、m）と、片付ける距離。</summary>
        public const double BuildRange=14000,ReleaseRange=16000;
        /// <summary>区画を作るカメラの高さの上限（m）。</summary>
        public const double MaximumViewerAltitude=30000;
        /// <summary>1 フレームに作る区画の数。</summary>
        public const int TilesPerFrame=1;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;

        private AsteriaCityModel m_Model;
        private AsteriaTileSet m_Tiles;
        private HashSet<long> m_Planned;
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
            AsteriaWorld world=this.m_Shading.World;
            AsteriaNode demo=world.Node("city","plan","demo");
            double[] center=demo.Numbers("center");
            double size=demo.Number("size")+2*demo.Number("margin");
            this.m_Model=new AsteriaCityModel(world,new AsteriaHeightSource(world,this.m_Shading.Layout),new CityPoint(center[0],center[1]),size);
            this.m_Planned=new HashSet<long>(this.m_Model.TileKeys);
            this.m_Tiles=new AsteriaTileSet(this.transform,"CityTile",this.m_Material);
            Debug.Log(FormattableString.Invariant($"[Asteria] 都市の計画: 街区 {this.BlockCount}・建物 {this.BuildingCount}・区画 {this.m_Planned.Count}（{this.PlanMilliseconds:0} ms）"));
        }

        private void Update(){
            if(this.m_Model==null){return;}
            this.m_Tiles.Flush(false);
            bool near=this.TryViewer(out double vx,out double vy,out double altitude)&&altitude<=MaximumViewerAltitude;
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
            foreach(long key in this.m_Release){this.m_Tiles.Release(key);}
            int built=0;
            foreach(long key in this.m_Wanted){
                if(built>=TilesPerFrame){break;}
                this.Create(key);
                built++;
            }
            this.PendingCount=this.m_Wanted.Count-built;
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
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        private void OnDestroy(){
            this.m_Tiles?.Clear();
        }
    }
}
