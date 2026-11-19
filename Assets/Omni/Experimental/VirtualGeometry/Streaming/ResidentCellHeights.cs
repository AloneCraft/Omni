using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Omni.Streaming;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming{
    /// <summary>格子(<see cref="CellHeightGrid"/>)を持つもの。補間(<see cref="StreamedPlanetHeightProvider.SampleGrids"/>)が引く。</summary>
    internal interface ICellGridLookup{
        bool TryGetGrid(in StreamKey key,out CellHeightGrid grid);
    }

    public sealed partial class StreamedCellHeightSource:ICellGridLookup{
        bool ICellGridLookup.TryGetGrid(in StreamKey key,out CellHeightGrid grid)=>this.TryGetPinned(in key,out grid);
    }

    /// <summary>
    /// 浅い階層(<see cref="Level"/>)の全ての Cell の格子を、最初に読み込んで手放さない「常駐する粗い層」。
    /// 細かい格子(<see cref="StreamedPlanetHeightProvider"/>)が届いていない場所の高さを、接地・岩などの問い合わせに答える予備に使う
    /// (<see cref="PlanetFallbackHeightProvider"/>)。VG の Cell を作る供給元には使わない。
    /// 揃うまでは、まだ持っていない方向に NaN を返す。<see cref="Tick"/> を main thread で毎 frame 呼ぶ(揃ったら何もしない)。
    /// 補間は <see cref="StreamedPlanetHeightProvider"/> と同じ双三次。格子は作られた後に変わらないので、別 thread から読んでよい。
    /// </summary>
    public sealed class ResidentCellHeights:IThreadSafePlanetHeightProvider,ICellGridLookup,IDisposable{
        private readonly StreamingHost host;
        private readonly IInterestWriter interest;
        private readonly List<StreamKey> missing=new List<StreamKey>();
        private readonly List<PayloadLease> leases=new List<PayloadLease>();
        private readonly ConcurrentDictionary<StreamKey,CellHeightGrid> grids=new ConcurrentDictionary<StreamKey,CellHeightGrid>();
        private readonly double maximumHeight;
        private bool disposed;

        public uint Layer{get;}
        public int Level{get;}
        /// <summary>この階層の Cell の数(6 × 4^Level)。</summary>
        public int TotalCount{get;}
        public int ResidentCount=>this.grids.Count;
        public bool IsComplete=>this.missing.Count==0;
        /// <summary>取得に失敗した・pack に無い Cell の数(0 でなければ、その場所は予備でも答えられない)。</summary>
        public int UnavailableCount{get;private set;}
        /// <summary>持っている格子のバイト数(復号後)。</summary>
        public long ByteCount{get;private set;}
        public double MaximumAbsoluteHeightMeters=>this.maximumHeight;
        /// <summary>取得の優先度(細かい格子の取得より低くする)。</summary>
        public float Priority=0.01f;

        public ResidentCellHeights(StreamingHost host,uint layer,int level,double maximumAbsoluteHeightMeters){
            this.host=host??throw new ArgumentNullException(nameof(host));
            if(level<0||level>8){throw new ArgumentOutOfRangeException(nameof(level),"常駐させる階層は 0〜8(Cell が 6×4^8 = 393,216 個まで)。");}
            if(!(maximumAbsoluteHeightMeters>=0)||double.IsInfinity(maximumAbsoluteHeightMeters)){throw new ArgumentOutOfRangeException(nameof(maximumAbsoluteHeightMeters));}
            this.Layer=layer;this.Level=level;this.maximumHeight=maximumAbsoluteHeightMeters;
            int side=1<<level;
            for(int face=0;face<CubeSphere.FaceCount;face++){
                for(int y=0;y<side;y++){for(int x=0;x<side;x++){this.missing.Add(new StreamKey(layer,face,level,(uint)x,(uint)y));}}
            }
            this.TotalCount=this.missing.Count;
            this.interest=host.CreateInterest();
        }

        /// <summary>届いた格子を受け取り、まだ届いていないものの取得を宣言する。main thread から毎 frame 呼ぶ。</summary>
        public void Tick(){
            if(this.disposed||this.missing.Count==0){return;}
            this.interest.Begin();
            for(int i=this.missing.Count-1;i>=0;i--){
                StreamKey key=this.missing[i];
                PayloadState state=this.host.GetState(key);
                if(state==PayloadState.Resident&&this.host.TryAcquire(key,out PayloadLease lease)){
                    if(lease.Payload is CellHeightGrid grid){
                        this.leases.Add(lease);this.grids[key]=grid;this.ByteCount+=grid.ByteSize;
                    }else{
                        lease.Dispose();this.UnavailableCount++;
                    }
                    this.missing.RemoveAt(i);
                    continue;
                }
                if(state==PayloadState.Absent||state==PayloadState.Failed||state==PayloadState.Unavailable){
                    this.UnavailableCount++;this.missing.RemoveAt(i);continue;
                }
                this.interest.Want(key,this.Priority);
            }
            this.interest.End();
        }

        bool ICellGridLookup.TryGetGrid(in StreamKey key,out CellHeightGrid grid)=>this.grids.TryGetValue(key,out grid);

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>
            StreamedPlanetHeightProvider.SampleGrids(this,this.Layer,this.Level,unitX,unitY,unitZ);

        public void Dispose(){
            if(this.disposed){return;}
            this.disposed=true;
            this.interest.Dispose();
            foreach(PayloadLease lease in this.leases){lease.Dispose();}
            this.leases.Clear();this.grids.Clear();this.missing.Clear();
        }
    }
}
