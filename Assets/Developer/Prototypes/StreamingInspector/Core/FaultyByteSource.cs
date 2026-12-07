using System;
using System.Collections.Generic;
using Omni.Streaming;

namespace Omni.StreamingInspector{
    /// <summary>
    /// 取得元に故障を足す: 次の N 回の取得の先頭 1 byte を壊す(<see cref="CorruptNext"/>。内容 ID の照合に失敗するはず)、
    /// 指定のコンテナへの取得を常に失敗させる(<see cref="KillContainer"/>。その pack の目録が読めず Unavailable になる)。
    /// 壊すのは範囲の先頭の 1 byte: 結合された範囲の先頭は、欲しい中身の先頭なので、ちょうど 1 つの中身が壊れる。
    /// </summary>
    public sealed class FaultyByteSource:IByteSource{
        private readonly IByteSource inner;
        private readonly HashSet<int> dead=new HashSet<int>();
        private int pendingCorruptions;

        public FaultyByteSource(IByteSource inner){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
        }

        /// <summary>壊して届けた回数(取得が成功して結果を渡した時点で数える)。</summary>
        public long Injected{get;private set;}
        public int PendingCorruptions=>this.pendingCorruptions;
        public long FailedByDeadContainer{get;private set;}

        public ByteSourceInfo Info=>this.inner.Info;

        public void CorruptNext(int count){
            if(count<0){throw new ArgumentOutOfRangeException(nameof(count));}
            this.pendingCorruptions=count;
        }

        public void KillContainer(int container)=>this.dead.Add(container);
        public void ReviveContainer(int container)=>this.dead.Remove(container);
        public bool IsDead(int container)=>this.dead.Contains(container);

        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            if(this.dead.Contains(location.Container)){
                this.FailedByDeadContainer++;
                return CompletedByteRequest.Failure("container "+location.Container+" is unreachable (injected)");
            }
            IByteRequest request=this.inner.Begin(in location,pool);
            if(this.pendingCorruptions>0){
                this.pendingCorruptions--;
                return new CorruptingRequest(this,request);
            }
            return request;
        }

        private sealed class CorruptingRequest:IByteRequest{
            private readonly FaultyByteSource owner;
            private readonly IByteRequest inner;

            public CorruptingRequest(FaultyByteSource owner,IByteRequest inner){this.owner=owner;this.inner=inner;}

            public bool IsDone=>this.inner.IsDone;
            public bool IsSuccess=>this.inner.IsSuccess;
            public string Error=>this.inner.Error;
            public long ReceivedBytes=>this.inner.ReceivedBytes;

            public PooledBuffer TakeResult(){
                PooledBuffer buffer=this.inner.TakeResult();
                if(buffer!=null&&buffer.Length>0){
                    buffer.Memory.Span[0]^=0x5A;
                    this.owner.Injected++;
                }
                return buffer;
            }

            public void Cancel()=>this.inner.Cancel();
        }
    }

    /// <summary>カタログの差し替え口(版を更新した pack へ、host を作り直さずに切り替える)。</summary>
    public sealed class SwappableCatalog:ICatalog{
        private ICatalog current;

        public SwappableCatalog(ICatalog initial){this.current=initial??throw new ArgumentNullException(nameof(initial));}

        public ICatalog Current=>this.current;
        public void Set(ICatalog catalog){this.current=catalog??throw new ArgumentNullException(nameof(catalog));}

        public CatalogLookup Lookup(in StreamKey key,out CatalogEntry entry)=>this.current.Lookup(in key,out entry);
        public void Pump()=>this.current.Pump();
    }
}
