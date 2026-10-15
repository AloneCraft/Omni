using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の LayeredCity（惑星の中心の Logical Transform、回転なし）に付き、レイヤードシティ（AsteriaLayeredCityModel）の板・柱・建物を
    /// カメラの近くの区画だけ実行時に作ります（Scene には保存しない）。遠くの区画は地表のシェーダーが最上層の板の模様を地面に塗ります。
    /// 作った区画は小さなテクスチャ（_AsteriaLayeredTiles、区画ごとに 1 画素）でシェーダーへ知らせ、作った所の地面は板ではなく地面（板の下）として塗ります。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaLayeredCity:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>区画を作る範囲（平面上のカメラからの距離、m）と、片付ける距離（作り直しを繰り返さないよう広くする）の基準の値。視野角 70°・画面の高さ 1080 画素の値で、実際の範囲は AsteriaViewScale の倍率を掛ける。</summary>
        public const double ReferenceBuildRange=10000,ReferenceReleaseRange=12000;
        /// <summary>区画を作るカメラの高さの上限（m）。これより高いと板の高さ（500 m）の視差は小さく、地表のシェーダーの模様に任せます。</summary>
        public const double ReferenceMaximumViewerAltitude=20000;
        /// <summary>1 フレームに作る区画の数。</summary>
        public const int TilesPerFrame=1;

        private static readonly int TilesId=Shader.PropertyToID("_AsteriaLayeredTiles");
        private static readonly int TileInfoId=Shader.PropertyToID("_AsteriaLayeredTileInfo");

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;

        private Camera m_ViewerCamera;
        private AsteriaLayeredCityModel m_Model;
        private AsteriaTileSet m_Tiles;
        private Texture2D m_Mask;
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
                Debug.LogError("[Asteria] レイヤードシティの参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Model=new AsteriaLayeredCityModel(this.m_Shading.World,new AsteriaHeightSource(this.m_Shading.World,this.m_Shading.Layout));
            this.m_Tiles=new AsteriaTileSet(this.transform,"LayeredTile",this.m_Material);
            this.m_ViewerCamera=this.m_Viewer.GetComponent<Camera>();
            int n=2*this.m_Model.TileRange;
            this.m_Mask=new Texture2D(n,n,TextureFormat.R8,false,true){name="AsteriaLayeredTiles",hideFlags=HideFlags.DontSave,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            this.m_Mask.SetPixelData(new byte[n*n],0);
            this.m_Mask.Apply(false,false);
            Shader.SetGlobalTexture(TilesId,this.m_Mask);
            Shader.SetGlobalVector(TileInfoId,new Vector4((float)AsteriaLayeredCityModel.TileSize,this.m_Model.TileRange,0,0));
        }

        private void Update(){
            if(this.m_Model==null){return;}
            this.m_Tiles.Flush(false);
            double scale=AsteriaViewScale.Factor(this.m_ViewerCamera);
            double BuildRange=ReferenceBuildRange*scale,ReleaseRange=ReferenceReleaseRange*scale;
            bool near=this.TryViewer(out double vx,out double vy,out double altitude)&&altitude<=ReferenceMaximumViewerAltitude*scale;
            this.m_Wanted.Clear();
            this.m_Release.Clear();
            int range=this.m_Model.TileRange;
            if(near){
                int x0=Math.Max(-range,(int)Math.Floor((vx-BuildRange)/AsteriaLayeredCityModel.TileSize));
                int x1=Math.Min(range-1,(int)Math.Floor((vx+BuildRange)/AsteriaLayeredCityModel.TileSize));
                int y0=Math.Max(-range,(int)Math.Floor((vy-BuildRange)/AsteriaLayeredCityModel.TileSize));
                int y1=Math.Min(range-1,(int)Math.Floor((vy+BuildRange)/AsteriaLayeredCityModel.TileSize));
                for(int ix=x0;ix<=x1;ix++){
                    for(int iy=y0;iy<=y1;iy++){
                        long key=AsteriaLayeredCityModel.Key(ix,iy);
                        if(this.m_Tiles.Contains(key)||!this.m_Model.TileTouchesCity(ix,iy)||Distance(ix,iy,vx,vy)>BuildRange){continue;}
                        this.m_Wanted.Add(key);
                    }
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

        private static double Distance(int ix,int iy,double x,double y){
            AsteriaLayeredCityModel.TileCenter(ix,iy,out double cx,out double cy);
            return Math.Sqrt((cx-x)*(cx-x)+(cy-y)*(cy-y));
        }

        private static double Distance(long key,double x,double y){
            AsteriaLayeredCityModel.FromKey(key,out int ix,out int iy);
            return Distance(ix,iy,x,y);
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
            AsteriaLayeredCityModel.FromKey(key,out int ix,out int iy);
            this.m_Model.TilePose(ix,iy,out double x,out double y,out double z,out Quaternion rotation,out _);
            Mesh mesh=this.m_Model.BuildTile(ix,iy).Build("AsteriaLayeredTile"+ix+"_"+iy,this.m_Shading.Layout.Radius);
            this.m_Tiles.Add(key,x,y,z,rotation,mesh);
            this.Mark(key,true);
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>シェーダーへ知らせる、作った区画の印。</summary>
        private void Mark(long key,bool built){
            AsteriaLayeredCityModel.FromKey(key,out int ix,out int iy);
            int range=this.m_Model.TileRange;
            this.m_Mask.SetPixel(ix+range,iy+range,new Color(built?1:0,0,0,0));
            this.m_MaskDirty=true;
        }

        private void OnDestroy(){
            this.m_Tiles?.Clear();
            if(this.m_Mask!=null){
                Shader.SetGlobalTexture(TilesId,Texture2D.blackTexture);
                Destroy(this.m_Mask);
            }
        }
    }
}
