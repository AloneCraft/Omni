using System;
using System.Collections.Generic;
using Omni.VirtualObject;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 都市の区画 1 つのキットの外装（<see cref="AsteriaCityModel.BeginTileShell"/>。トリムシートを実寸に敷いた壁と屋根）を、Virtual Object の表現として
    /// Prepare でメッシュ（チャンク）を作り、Show で区画の集まり（AsteriaTileSet。キットの材質）へ渡す。基本の区画の箱の上に重ねて描き、基本の区画は残る（Fail Closed）。
    /// 区画は 15 万三角形・約 46 万頂点になるので、建物の切れ目で複数のメッシュ（チャンク）に分けて作る（1 つにすると生成・転送で 1 フレームが数百 ms 止まる）。
    /// </summary>
    public sealed class AsteriaCityKitShell:IVirtualRepresentation{
        /// <summary>Prepare の 1 回の呼び出しで建物（の箱）を進める時間の予算（ミリ秒）。</summary>
        public const double PrepareMilliseconds=3;
        /// <summary>チャンクの鍵は 区画の鍵 × ChunkKeySpan + チャンクの番号（区画の集まりは鍵ごとに 1 つのメッシュを持つ）。チャンクの数の上限もこれ。</summary>
        public const int ChunkKeySpan=256;

        private readonly AsteriaCityModel model;
        private readonly AsteriaTileSet tiles;
        private readonly AsteriaKitCatalog catalog;
        private readonly int ix,iy;
        private readonly long key;
        private readonly AsteriaCityModel.NearView? near;
        private readonly List<Mesh> chunks=new();
        private AsteriaLocalFrame frame;
        private int triangles;
        private long bytes;
        private bool ready,shown;
        private int shownChunks;
        private AsteriaCityModel.TileShellBuilder builder;

        /// <param name="near">null なら外装（壁と屋根）。指定すると、視点の近くの建物の近景の細部（出っ張りとフィン）。世代 generation（0/1）で鍵を分け、新旧を同時に持てる。</param>
        public AsteriaCityKitShell(AsteriaCityModel model,AsteriaTileSet tiles,AsteriaKitCatalog catalog,int ix,int iy,AsteriaCityModel.NearView? near=null,int generation=0){
            this.model=model;this.tiles=tiles;this.catalog=catalog;this.ix=ix;this.iy=iy;this.near=near;
            this.key=near.HasValue?AsteriaCityModel.Key(ix,iy)*2+(generation&1):AsteriaCityModel.Key(ix,iy);
        }

        public bool IsShown=>this.shown;
        public bool IsReady=>this.ready||this.shown;
        public int TriangleCount=>this.triangles;
        public long ByteCount=>this.bytes;
        /// <summary>メッシュのチャンクの数（作り終えた後。建物が無い区画は 0）。</summary>
        public int ChunkCount=>this.shown?this.shownChunks:this.chunks.Count;
        /// <summary>外装を敷いた建物の数と、カタログに無くて敷かなかった建物の数（作り終えた後）。</summary>
        public int Dressed{get;private set;}
        public int Skipped{get;private set;}
        /// <summary>直近の Prepare の呼び出しにかかった時間（ミリ秒）と、作り終えるまでの合計、呼んだ回数（診断用）。</summary>
        public double LastBuildMilliseconds{get;private set;}
        public double TotalBuildMilliseconds{get;private set;}
        public int PrepareCalls{get;private set;}
        /// <summary>Prepare の 1 回の呼び出しの最長（ミリ秒）。1 フレームの停止の上限の目安（予算 PrepareMilliseconds に、箱 1 つかチャンク 1 つの生成が加わる）。</summary>
        public double MaxBuildMilliseconds{get;private set;}

        /// <summary>チャンクの鍵。</summary>
        public static long ChunkKey(long tileKey,int chunk)=>tileKey*ChunkKeySpan+chunk;

        public void Prepare(){
            if(this.ready||this.shown){return;}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            if(this.builder==null){
                this.builder=this.near.HasValue?this.model.BeginTileNear(this.ix,this.iy,this.catalog,this.near.Value.Eye,this.near.Value.Radius,this.near.Value.HalfWindow):this.model.BeginTileShell(this.ix,this.iy,this.catalog);
                this.TotalBuildMilliseconds=0;this.PrepareCalls=0;this.MaxBuildMilliseconds=0;
            }
            // 出来たチャンクのメッシュ化は 1 回の呼び出しに 1 つまで（生成・転送の時間を 1 フレームに集めない）。残りは次の呼び出しで。
            if(this.builder.HasChunk){this.TakeOneChunk();}
            else{
                this.builder.Step(PrepareMilliseconds);
            }
            if(this.builder!=null&&this.builder.Done&&!this.builder.HasChunk){this.Finish();}
            this.PrepareCalls++;
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
            this.TotalBuildMilliseconds+=this.LastBuildMilliseconds;
            if(this.LastBuildMilliseconds>this.MaxBuildMilliseconds){this.MaxBuildMilliseconds=this.LastBuildMilliseconds;}
        }

        private void TakeOneChunk(){
            if(!this.builder.TryTakeChunk(out AsteriaMeshKit kit)){return;}
            if(this.chunks.Count>=ChunkKeySpan){throw new InvalidOperationException("チャンクの数が上限を超えました: "+this.ix+","+this.iy);}
            Mesh mesh=kit.Build((this.near.HasValue?"AsteriaCityNear":"AsteriaCityShell")+this.ix+"_"+this.iy+"_"+this.chunks.Count,0);
            this.chunks.Add(mesh);
            this.triangles+=(int)(mesh.GetIndexCount(0)/3);
            this.bytes+=(long)mesh.vertexCount*(12+12+8+8+16+16)+(long)mesh.GetIndexCount(0)*4;
        }

        private void Finish(){
            this.frame=this.builder.Frame;
            this.Dressed=this.builder.Dressed;this.Skipped=this.builder.Skipped;
            this.builder=null;
            this.ready=true;
        }

        public void Show(){
            if(this.shown){return;}
            if(!this.ready){throw new InvalidOperationException("都市の区画の外装のメッシュを作っていません: "+this.ix+","+this.iy);}
            for(int i=0;i<this.chunks.Count;i++){
                this.tiles.Add(ChunkKey(this.key,i),this.frame.X,this.frame.Y,this.frame.Z,this.frame.Rotation,this.chunks[i]);
            }
            this.shownChunks=this.chunks.Count;
            this.chunks.Clear();      // メッシュの破棄は区画の集まりが Hide のあとに行う
            this.shown=true;
        }

        public void Hide(){
            if(!this.shown){return;}
            for(int i=0;i<this.shownChunks;i++){this.tiles.Release(ChunkKey(this.key,i));}
            this.shownChunks=0;
            this.shown=false;
            this.ready=false;
            this.triangles=0;
            this.bytes=0;
        }

        /// <summary>
        /// 作ったが描かなかったチャンクのメッシュを破棄し、作りかけを捨てる（外装の区画を手放すとき。描いたチャンクの破棄は区画の集まりが行う）。
        /// </summary>
        public void Discard(){
            foreach(Mesh mesh in this.chunks){if(mesh!=null){UnityEngine.Object.Destroy(mesh);}}
            this.chunks.Clear();
            this.builder=null;
            if(!this.shown){this.ready=false;this.triangles=0;this.bytes=0;}
        }

        /// <summary>区画の中心の地面の位置（惑星の中心からの天体座標、m）。</summary>
        public void GetCenter(out double x,out double y,out double z){
            AsteriaLocalFrame f=this.model.TileFrame(this.ix,this.iy);
            x=f.X;y=f.Y;z=f.Z;
        }
    }
}
