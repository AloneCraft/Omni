using System;
using Omni.VirtualObject;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 都市の区画 1 つの詳細（<see cref="AsteriaCityModel.BuildTileDetail"/>。屋根のパラペット・庇・屋上設備・マスト）を、Virtual Object の表現（段 1）として出し入れする。
    /// Prepare でメッシュを作り、Show で区画の集まり（AsteriaTileSet）へ渡す（メッシュの破棄は区画の集まりが Hide のあとに行うので、Hide のあとはもう一度 Prepare が要る）。
    /// </summary>
    public sealed class AsteriaCityTileDetail:IVirtualRepresentation{
        private readonly AsteriaCityModel model;
        private readonly AsteriaTileSet tiles;
        private readonly int ix,iy;
        private readonly long key;
        private Mesh mesh;
        private AsteriaLocalFrame frame;
        private int triangles;
        private long bytes;

        public AsteriaCityTileDetail(AsteriaCityModel model,AsteriaTileSet tiles,int ix,int iy){
            this.model=model;this.tiles=tiles;this.ix=ix;this.iy=iy;
            this.key=AsteriaCityModel.Key(ix,iy);
        }

        public bool IsShown=>this.tiles.Contains(this.key);
        public bool IsReady=>this.mesh!=null||this.IsShown;
        public int TriangleCount=>this.triangles;
        public long ByteCount=>this.bytes;
        /// <summary>Prepare の 1 回の呼び出しで建物を進める時間の予算（ミリ秒）。区画の詳細は何十回かに分けて作る（1 フレームの停止を短くする）。</summary>
        public const double PrepareMilliseconds=3;
        private AsteriaCityModel.TileDetailBuilder builder;

        /// <summary>直近の Prepare の呼び出しにかかった時間（ミリ秒。1 フレームの停止の目安）と、区画を作り終えるまでの合計（診断用）。</summary>
        public double LastBuildMilliseconds{get;private set;}
        public double TotalBuildMilliseconds{get;private set;}
        /// <summary>作り終えるまでに Prepare を呼んだ回数（診断用）。</summary>
        public int PrepareCalls{get;private set;}

        public void Prepare(){
            if(this.mesh!=null||this.IsShown){return;}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            if(this.builder==null){this.builder=this.model.BeginTileDetail(this.ix,this.iy);this.TotalBuildMilliseconds=0;this.PrepareCalls=0;}
            this.builder.Step(PrepareMilliseconds);
            if(this.builder.Done){
                this.frame=this.builder.Frame;
                this.mesh=this.builder.Kit.Build("AsteriaCityDetail"+this.ix+"_"+this.iy,0);
                this.triangles=(int)(this.mesh.GetIndexCount(0)/3);
                this.bytes=(long)this.mesh.vertexCount*(12+12+8+8+16)+(long)this.mesh.GetIndexCount(0)*4;
                this.builder=null;
            }
            this.PrepareCalls++;
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
            this.TotalBuildMilliseconds+=this.LastBuildMilliseconds;
        }

        public void Show(){
            if(this.IsShown){return;}
            if(this.mesh==null){throw new InvalidOperationException("都市の区画の詳細のメッシュを作っていません: "+this.ix+","+this.iy);}
            this.tiles.Add(this.key,this.frame.X,this.frame.Y,this.frame.Z,this.frame.Rotation,this.mesh);
            this.mesh=null;
        }

        public void Hide(){
            if(!this.IsShown){return;}
            this.tiles.Release(this.key);
            this.triangles=0;
            this.bytes=0;
        }

        /// <summary>区画の中心の地面の位置（惑星の中心からの天体座標、m）。</summary>
        public void GetCenter(out double x,out double y,out double z){
            AsteriaLocalFrame f=this.model.TileFrame(this.ix,this.iy);
            x=f.X;y=f.Y;z=f.Z;
        }
    }
}
