using System;
using System.Diagnostics;
using System.Threading;

namespace Omni.Streaming{
    /// <summary>Unity非依存のStreaming処理区間。値はCSVの対応表にも保存する。</summary>
    public enum StreamingPhase{Tick,Catalog,MergeInterests,NotifyInterest,EvaluateWanted,ScheduleFetches,BeginFetch,PollTransfers,Verify,StorePut,DecodeReady,StoreGet,Decode,Evict,Prune,LocalRead,CacheRead,CacheWrite,CacheTrim,CacheScan,IoAdmissionWait,IoQueueWait,IoRecoveryWait}
    /// <summary>区間は共通Stopwatch時刻。親子区間の時間は重複するため加算しない。</summary>
    public readonly struct StreamingTraceEvent{
        public readonly long Host,Generation,Tick,Start,End,Parent;
        public readonly int Thread,Owner,Depth,Bytes,Container;
        public readonly long Offset;
        public readonly StreamingPhase Phase;
        public readonly StreamKey Key;
        public readonly ContentId Content;
        public StreamingTraceEvent(long host,long generation,long tick,long start,long end,long parent,int thread,int owner,int depth,int bytes,StreamingPhase phase,StreamKey key,ContentId content,int container=0,long offset=0){
            this.Container=container;this.Offset=offset;this.Host=host;this.Generation=generation;this.Tick=tick;this.Start=start;this.End=end;this.Parent=parent;this.Thread=thread;this.Owner=owner;this.Depth=depth;this.Bytes=bytes;this.Phase=phase;this.Key=key;this.Content=content;
        }
    }
    /// <summary>任意の計測先。呼出しはHostを単独所有するthread上。実装は例外を投げず、I/Oしない。</summary>
    public interface IStreamingDiagnostics{
        void Begin(StreamingPhase phase);
        void End(in StreamingTraceEvent sample);
        void Record(in StreamingTraceEvent sample);
    }
    /// <summary>1Hostの診断識別子と入れ子。Hostと同じ所有threadだけが操作する。</summary>
    public sealed class StreamingTraceContext{
        private static long nextId;
        private readonly IStreamingDiagnostics sink;
        private long parent;
        private int depth;
        public readonly long HostId=Interlocked.Increment(ref nextId);
        public long Generation,Tick;
        /// <summary>0=先行準備、1=通常。引継ぎ完了後の所有threadで切り替える。</summary>
        public int Owner;
        public StreamingTraceContext(IStreamingDiagnostics sink){this.sink=sink??throw new ArgumentNullException(nameof(sink));}
        /// <summary>別thread用の診断context。Host識別子は同じで、入れ子の可変状態を共有しない。</summary>
        public StreamingTraceContext Fork(){var copy=new StreamingTraceContext(this.sink,this.HostId){Generation=this.Generation,Tick=this.Tick,Owner=this.Owner};return copy;}
        private StreamingTraceContext(IStreamingDiagnostics sink,long host){this.sink=sink;this.HostId=host;}
        /// <summary>非同期要求の待ち区間。Profiler実行時間へは加算せず、共通時刻のCSVへ記録する。</summary>
        public void RecordInterval(StreamingPhase phase,long start,long end,ContentId content,int bytes,ByteLocation location){
            if(start<=0||end<start)return;
            var item=new StreamingTraceEvent(this.HostId,this.Generation,this.Tick,start,end,0,Thread.CurrentThread.ManagedThreadId,this.Owner,0,bytes,phase,default,content,location.Container,location.Offset);this.sink.Record(in item);
        }
        public Scope Measure(StreamingPhase phase,StreamKey key=default,ContentId content=default,int bytes=0,ByteLocation location=default)=>new Scope(this,phase,key,content,bytes,location);
        /// <summary>usingで確実に閉じる。診断がなければdefaultのScopeは何もしない。</summary>
        public readonly struct Scope:IDisposable{
            private readonly StreamingTraceContext context;
            private readonly StreamingTraceEvent begin;
            internal Scope(StreamingTraceContext context,StreamingPhase phase,StreamKey key,ContentId content,int bytes,ByteLocation location){
                this.context=context;long start=Stopwatch.GetTimestamp();
                this.begin=new StreamingTraceEvent(context.HostId,context.Generation,context.Tick,start,0,context.parent,Thread.CurrentThread.ManagedThreadId,context.Owner,context.depth,bytes,phase,key,content,location.Container,location.Offset);
                context.parent=start;context.depth++;context.sink.Begin(phase);
            }
            public void Dispose(){
                if(this.context==null)return;
                var b=this.begin;this.context.depth--;this.context.parent=b.Parent;
                var item=new StreamingTraceEvent(b.Host,b.Generation,b.Tick,b.Start,Stopwatch.GetTimestamp(),b.Parent,b.Thread,b.Owner,b.Depth,b.Bytes,b.Phase,b.Key,b.Content,b.Container,b.Offset);
                this.context.sink.End(in item);
            }
        }
    }
}
