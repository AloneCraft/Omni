using System;
using System.Collections.Generic;

namespace Omni.Streaming{
    /// <summary>1回で完了する取得(同期的に作った結果を返す)。取得元の実装や、メモリ・ファイルの取得元が使う。</summary>
    public sealed class CompletedByteRequest:IByteRequest{
        private PooledBuffer result;
        private readonly string error;

        private CompletedByteRequest(PooledBuffer result,string error){this.result=result;this.error=error;}

        public static CompletedByteRequest Success(PooledBuffer result){
            if(result==null){throw new ArgumentNullException(nameof(result));}
            return new CompletedByteRequest(result,null);
        }

        public static CompletedByteRequest Failure(string error)=>new CompletedByteRequest(null,error??"failed");

        public bool IsDone=>true;
        public bool IsSuccess=>this.result!=null;
        public string Error=>this.error;
        public long ReceivedBytes=>this.result!=null?this.result.Length:0;

        public PooledBuffer TakeResult(){
            if(this.result==null){throw new InvalidOperationException("The request has no result.");}
            PooledBuffer taken=this.result;this.result=null;
            return taken;
        }

        public void Cancel(){
            this.result?.Release();this.result=null;
        }
    }

    /// <summary>メモリ上のコンテナ(Container は登録順の番号)から範囲を返す取得元。事前に読み込んだデータの一括利用(プリロード)・テスト・合成データ用。</summary>
    public sealed class MemoryByteSource:IByteSource{
        private readonly List<ReadOnlyMemory<byte>> containers=new List<ReadOnlyMemory<byte>>();

        public ByteSourceInfo Info=>new ByteSourceInfo("memory",true);

        /// <summary>コンテナを追加し、その番号を返す。</summary>
        public int Add(ReadOnlyMemory<byte> data){
            this.containers.Add(data);
            return this.containers.Count-1;
        }

        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            if(location.Container<0||location.Container>=this.containers.Count){return CompletedByteRequest.Failure("unknown container "+location.Container);}
            ReadOnlyMemory<byte> data=this.containers[location.Container];
            if(location.End>data.Length){return CompletedByteRequest.Failure("range "+location+" is outside the container ("+data.Length+" bytes)");}
            PooledBuffer buffer=pool.Rent(location.Length);
            data.Slice((int)location.Offset,location.Length).CopyTo(buffer.Memory);
            return CompletedByteRequest.Success(buffer);
        }
    }

    /// <summary>
    /// 取得元に、遅延・帯域・失敗率を加える(擬似回線)。時間は <see cref="IClock"/> で進むので、仮想時計で決定的に再現できる。
    /// 回線は1本として扱い、要求は到着順に帯域を分け合わず順に流れる(完了時刻 = max(開始+遅延, 回線が空く時刻) + 長さ/帯域)。
    /// 実際のデモの回線制限(遅い回線の再現)にも使える。
    /// </summary>
    public sealed class ImpairedByteSource:IByteSource{
        private readonly IByteSource inner;
        private readonly IClock clock;
        private readonly Random random;
        private long linkFreeAt;
        private int forcedFailures;

        /// <summary>要求から最初のバイトまでの遅延(秒)。</summary>
        public double LatencySeconds;
        /// <summary>帯域(byte/秒)。0 以下は無制限。</summary>
        public double BytesPerSecond;
        /// <summary>要求ごとの失敗の確率(0〜1)。擬似乱数は seed で決まる。</summary>
        public double FailureRate;
        public readonly List<ByteLocation> Log=new List<ByteLocation>();
        public int InFlight{get;private set;}
        public int MaximumInFlightSeen{get;private set;}
        public int CanceledCount{get;private set;}

        public ImpairedByteSource(IByteSource inner,IClock clock,int seed=1){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
            this.clock=clock??throw new ArgumentNullException(nameof(clock));
            this.random=new Random(seed);
        }

        public ByteSourceInfo Info=>this.inner.Info;

        /// <summary>次の n 回の要求を必ず失敗させる。</summary>
        public void FailNext(int count){this.forcedFailures=count;}

        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            this.Log.Add(location);
            IByteRequest request=this.inner.Begin(in location,pool);
            long now=this.clock.Ticks;
            long perSecond=this.clock.TicksPerSecond;
            long start=Math.Max(now+(long)(this.LatencySeconds*perSecond),this.linkFreeAt);
            long transfer=this.BytesPerSecond>0?(long)(location.Length/this.BytesPerSecond*perSecond):0;
            long completeAt=start+transfer;
            this.linkFreeAt=completeAt;
            bool fail=false;
            if(this.forcedFailures>0){this.forcedFailures--;fail=true;}
            else if(this.FailureRate>0&&this.random.NextDouble()<this.FailureRate){fail=true;}
            this.InFlight++;if(this.InFlight>this.MaximumInFlightSeen){this.MaximumInFlightSeen=this.InFlight;}
            return new DelayedRequest(this,request,completeAt,fail);
        }

        private sealed class DelayedRequest:IByteRequest{
            private readonly ImpairedByteSource owner;
            private readonly IByteRequest inner;
            private readonly long completeAt;
            private readonly bool fail;
            private bool canceled;
            private bool finished;

            public DelayedRequest(ImpairedByteSource owner,IByteRequest inner,long completeAt,bool fail){
                this.owner=owner;this.inner=inner;this.completeAt=completeAt;this.fail=fail;
            }

            private void Finish(){if(!this.finished){this.finished=true;this.owner.InFlight--;}}

            // 遅延・帯域の時間が過ぎ、かつ(注入した失敗でなければ)元の取得も終わっていること。元の取得が非同期(HTTP など)のとき、
            // 時間だけで完了にすると、未完了のまま「失敗」になる(遅延 0 で露見する)。注入した失敗は元の取得を待たない(元は取り消す)。
            public bool IsDone{get{
                if(this.canceled){return true;}
                if(this.owner.clock.Ticks<this.completeAt){return false;}
                if(!this.fail&&!this.inner.IsDone){return false;}
                if(!this.finished&&this.fail&&!this.inner.IsDone){this.inner.Cancel();}
                this.Finish();
                return true;
            }}
            public bool IsSuccess=>this.IsDone&&!this.canceled&&!this.fail&&this.inner.IsSuccess;
            public string Error=>this.canceled?"canceled":this.fail?"injected failure":this.inner.Error;
            public long ReceivedBytes{get{
                if(this.canceled||this.fail){return 0;}
                return this.IsDone?this.inner.ReceivedBytes:0;
            }}

            public PooledBuffer TakeResult(){
                if(!this.IsSuccess){throw new InvalidOperationException("The request has no result.");}
                return this.inner.TakeResult();
            }

            public void Cancel(){
                if(this.canceled){return;}
                bool wasDone=this.finished||(this.owner.clock.Ticks>=this.completeAt&&(this.fail||this.inner.IsDone));
                this.canceled=true;this.Finish();
                if(!wasDone){this.owner.CanceledCount++;}
                this.inner.Cancel();
            }
        }
    }
}
