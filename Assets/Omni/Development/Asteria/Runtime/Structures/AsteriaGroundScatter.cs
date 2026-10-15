using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.PlanetSurface;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の GroundScatter（惑星の中心の Logical Transform、回転なし）に付き、地面の岩と遺跡（AsteriaGroundScatterModel）を
    /// カメラの近くの区画（約 78 m）だけ実行時に作ります（Scene には保存しない）。遠くは作らない（岩は画素より小さく、地表のシェーダーの質感が受け持つ）。
    /// 立方体球の面の端（約 78 m の区画が面の外へ出る所）では、隣の面の区画は作らない（その帯の岩は欠ける。既知の制約）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaGroundScatter:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>
        /// 区画を作る範囲は距離（m）ではなく画素で決める（Virtual Object の不変条件 1）: 代表の岩（直径 RockDiameter m）が画面で RockPixels 画素以上に見える距離
        /// （VirtualObjectSelector.DistanceForPixels。視野角と解像度に従う）を、MinimumRange〜MaximumRange に収めた値。片付ける距離は ReleaseFactor 倍。
        /// </summary>
        public const double RockDiameter=0.8,RockPixels=6,MinimumRange=60,MaximumRange=240,ReleaseFactor=1.4;
        /// <summary>区画を作るカメラの地面からの高さの上限（m）。これより高いと岩は画素より小さい。</summary>
        public const double MaximumHeightAboveGround=400;
        /// <summary>1 フレームに作る区画の数。</summary>
        public const int TilesPerFrame=2;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;

        private AsteriaGroundScatterModel m_Model;
        private AsteriaHeightSource m_Height;
        private AsteriaTileSet m_Tiles;
        private Camera m_ViewerCamera;
        private readonly List<long> m_Wanted=new();
        private readonly List<long> m_Release=new();

        /// <summary>区画を作る範囲（m）。カメラの視野角と画面の高さから、代表の岩が RockPixels 画素に見える距離。</summary>
        public double BuildRange{get;private set;}=120;
        /// <summary>区画を片付ける距離（m）。</summary>
        public double ReleaseRange=>this.BuildRange*ReleaseFactor;

        /// <summary>作った区画の数。</summary>
        public int TileCount=>this.m_Tiles?.Count??0;
        /// <summary>まだ作っていない、カメラの近くの区画の数（撮影の待ちに使います）。</summary>
        public int PendingCount{get;private set;}
        /// <summary>作った区画の頂点の合計（診断用）。</summary>
        public int VertexCount=>this.m_Tiles?.VertexCount??0;
        /// <summary>最後に区画を 1 つ作るのにかかった時間（ミリ秒、診断用）。</summary>
        public double LastBuildMilliseconds{get;private set;}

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
                Debug.LogError("[Asteria] 地面の岩・遺跡の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Height=new AsteriaHeightSource(this.m_Shading.World,this.m_Shading.Layout);
            this.m_Model=new AsteriaGroundScatterModel(this.m_Shading.World,this.m_Shading.Layout,this.m_Height);
            this.m_Tiles=new AsteriaTileSet(this.transform,"ScatterTile",this.m_Material);
            this.m_ViewerCamera=this.m_Viewer.GetComponent<Camera>();
        }

        private double ComputeRange(){
            Camera camera=this.m_ViewerCamera;
            double height=AsteriaViewScale.ScreenHeight(camera);
            if(camera==null||!(height>0)){return this.BuildRange;}
            double distance=VirtualObject.VirtualObjectSelector.DistanceForPixels(RockDiameter,RockPixels,camera.fieldOfView*Math.PI/180,height);
            return double.IsFinite(distance)?Math.Clamp(distance,MinimumRange,MaximumRange):MaximumRange;
        }

        private void Update(){
            if(this.m_Model==null){return;}
            this.m_Tiles.Flush(false);
            this.m_Wanted.Clear();
            this.m_Release.Clear();
            this.BuildRange=this.ComputeRange();
            bool near=this.TryViewer(out double ex,out double ey,out double ez);
            double ux=0,uy=0,uz=0;
            if(near){
                double r=Math.Sqrt(ex*ex+ey*ey+ez*ez);
                ux=ex/r;uy=ey/r;uz=ez/r;
                double ground=this.m_Height.SampleHeightMeters(new SurfaceVector(ux,uy,uz),0);
                near=r-this.m_Shading.Layout.Radius-ground<=MaximumHeightAboveGround;
                if(near){this.CollectWanted(ux,uy,uz);}
            }
            foreach(long key in this.m_Tiles.Keys){
                if(!near||this.DistanceTo(key,ux,uy,uz)>ReleaseRange){this.m_Release.Add(key);}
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

        private void CollectWanted(double ux,double uy,double uz){
            long center=AsteriaGroundScatterModel.KeyAt(ux,uy,uz);
            AsteriaGroundScatterModel.FromKey(center,out int face,out int cx,out int cy);
            int reach=(int)Math.Ceiling(BuildRange/this.m_Model.TileSize)+1;
            for(int dx=-reach;dx<=reach;dx++){
                for(int dy=-reach;dy<=reach;dy++){
                    int ix=cx+dx,iy=cy+dy;
                    if(ix<0||iy<0||ix>=AsteriaGroundScatterModel.TilesPerFace||iy>=AsteriaGroundScatterModel.TilesPerFace){continue;}
                    long key=AsteriaGroundScatterModel.Key(face,ix,iy);
                    if(this.m_Tiles.Contains(key)||this.DistanceTo(key,ux,uy,uz)>BuildRange){continue;}
                    this.m_Wanted.Add(key);
                }
            }
            this.m_Wanted.Sort((a,b)=>this.DistanceTo(a,ux,uy,uz).CompareTo(this.DistanceTo(b,ux,uy,uz)));
        }

        /// <summary>カメラの惑星座標（天体座標、m）。</summary>
        private bool TryViewer(out double x,out double y,out double z){
            x=y=z=0;
            return AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)&&
                   AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 center)&&
                   AsteriaMath.TryDifference(eye,center,out x,out y,out z)&&Math.Sqrt(x*x+y*y+z*z)>0;
        }

        /// <summary>区画の中心までの、カメラの真下からの地表に沿った距離（m）。カメラの高さと地面の高さは含めない（弦の長さから求める）。</summary>
        private double DistanceTo(long key,double ux,double uy,double uz){
            AsteriaGroundScatterModel.Center(key,out double bx,out double by,out double bz);
            double chord=Math.Sqrt((bx-ux)*(bx-ux)+(by-uy)*(by-uy)+(bz-uz)*(bz-uz));
            return 2*this.m_Shading.Layout.Radius*Math.Asin(Math.Min(1,chord*0.5));
        }

        private void Create(long key){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            AsteriaMeshKit kit=this.m_Model.BuildTile(key,out AsteriaLocalFrame frame);
            Mesh mesh=kit.Build("AsteriaScatterTile"+key,0);
            this.m_Tiles.Add(key,frame.X,frame.Y,frame.Z,frame.Rotation,mesh);
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        private void OnDestroy(){
            this.m_Tiles?.Clear();
        }
    }
}
