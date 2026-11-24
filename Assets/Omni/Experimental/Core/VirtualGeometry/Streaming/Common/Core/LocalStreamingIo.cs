using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Omni.Streaming{
    /// <summary>任意の非同期cache読込。完了までPendingを維持し、null結果だけをcache missとする。</summary>
    public interface IAsyncContentStore{
        int PendingReads{get;}
        void Pump();
        IByteRequest BeginRead(in ContentId id);
    }

    /// <summary>ローカルI/O専用。全session共通で最大1本、queueは最大64件。待機中はthreadを占有しない。</summary>
    public sealed class LocalIoDispatcher{
        public static readonly LocalIoDispatcher Shared=new LocalIoDispatcher();
        private readonly Queue<LocalIoRequest> reads=new Queue<LocalIoRequest>(),writes=new Queue<LocalIoRequest>();
        private readonly object gate=new object();private bool running;
        private static int workers;private static long reservedBytes,peakBytes,completed,failed,skipped;
        public static long PeakReservedBytes=>Interlocked.Read(ref peakBytes);
        public static long CompletedOperations=>Interlocked.Read(ref completed);
        public static long FailedOperations=>Interlocked.Read(ref failed);
        public static long SkippedCacheWrites=>Interlocked.Read(ref skipped);
        public static int ActiveWorkers=>Volatile.Read(ref workers);
        public static long ReservedBytes=>Interlocked.Read(ref reservedBytes);
        internal static void Reserve(long bytes){long value=Interlocked.Add(ref reservedBytes,bytes),old;while(value>(old=Interlocked.Read(ref peakBytes))&&Interlocked.CompareExchange(ref peakBytes,value,old)!=old){}}
        public static void ResetPeak(){if(ActiveWorkers==0&&ReservedBytes==0)Interlocked.Exchange(ref peakBytes,0);}
        internal static void Completed(bool failure){Interlocked.Increment(ref completed);if(failure)Interlocked.Increment(ref failed);}
        internal static void Skipped()=>Interlocked.Increment(ref skipped);
        internal bool Enqueue(LocalIoRequest request,bool write){
            lock(this.gate){
                if(this.reads.Count+this.writes.Count>=64)return false;
                (write?this.writes:this.reads).Enqueue(request);
                if(!this.running){this.running=true;Interlocked.Increment(ref workers);ThreadPool.QueueUserWorkItem(_=>this.Run());}
                return true;
            }
        }
        private void Run(){
            while(true){
                LocalIoRequest request;
                lock(this.gate){
                    if(this.reads.Count==0&&this.writes.Count==0){this.running=false;Interlocked.Decrement(ref workers);return;}
                    request=this.reads.Count>0?this.reads.Dequeue():this.writes.Dequeue();
                }
                request.Execute();
            }
        }
    }

    /// <summary>1HostのI/O予約。配列を作る前に予約し、引継ぎ後に通常の上限へ戻す。</summary>
    public sealed class LocalIoSession:IDisposable{
        private readonly LocalIoDispatcher dispatcher;
        private readonly HashSet<LocalIoRequest> requests=new HashSet<LocalIoRequest>();
        private readonly object gate=new object();private long limit,reserved;private bool disposed;
        private readonly LocalIoRequest[] snapshot=new LocalIoRequest[128];
        public readonly StreamingTraceContext Diagnostics;
        public long SkippedWrites{get;private set;}
        public long OutstandingBytes{get{lock(this.gate)return this.reserved;}}
        public LocalIoSession(long byteLimit,StreamingTraceContext diagnostics=null,LocalIoDispatcher dispatcher=null){
            if(byteLimit<1)throw new ArgumentOutOfRangeException(nameof(byteLimit));
            this.limit=byteLimit;this.Diagnostics=diagnostics;this.dispatcher=dispatcher??LocalIoDispatcher.Shared;
        }
        public void Pump(){
            int count;lock(this.gate){count=this.requests.Count;this.requests.CopyTo(this.snapshot);}
            for(int i=0;i<count;i++){var request=this.snapshot[i];this.snapshot[i]=null;request.Submit();}
        }
        public void SetLimit(long bytes){if(bytes<1)throw new ArgumentOutOfRangeException(nameof(bytes));lock(this.gate)this.limit=bytes;}
        internal LocalIoRequest Create(Func<PooledBuffer> work,long bytes,StreamingPhase phase,ContentId id=default,ByteLocation location=default,PooledBuffer input=null,Action released=null){
            var request=new LocalIoRequest(this,work,bytes,phase,id,location,input,released);
            lock(this.gate){
                if(this.disposed||this.requests.Count>=128){request.Cancel();return request;}
                if(bytes>this.limit&&input==null){request.Reject("local I/O range exceeds byte budget");return request;}
                this.requests.Add(request);
            }
            request.Submit();return request;
        }
        internal bool TrySubmit(LocalIoRequest request,long bytes,bool write){
            lock(this.gate){
                if(this.disposed||this.reserved+bytes>(write?this.limit/2:this.limit))return false;
                this.reserved+=bytes;LocalIoDispatcher.Reserve(bytes);
            }
            if(this.dispatcher.Enqueue(request,write))return true;
            this.ReleaseBytes(bytes);return false;
        }
        internal void ReleaseBytes(long bytes){lock(this.gate)this.reserved-=bytes;LocalIoDispatcher.Reserve(-bytes);}
        internal void Released(LocalIoRequest request){lock(this.gate)this.requests.Remove(request);}
        internal void SkipWrite(){lock(this.gate)this.SkippedWrites++;LocalIoDispatcher.Skipped();}
        public void Dispose(){
            LocalIoRequest[] pending;
            lock(this.gate){if(this.disposed)return;this.disposed=true;pending=new LocalIoRequest[this.requests.Count];this.requests.CopyTo(pending);}
            foreach(var request in pending)request.Cancel();
        }
    }

    /// <summary>結果を安全に公開するI/O要求。取消中の実I/Oは終了後に破棄し、mainを待たせない。</summary>
    internal sealed class LocalIoRequest:IByteRequest{
        private readonly LocalIoSession owner;private readonly Func<PooledBuffer> work;private readonly long bytes;
        private readonly StreamingTraceContext trace;private readonly StreamingPhase phase;private readonly ContentId id;private readonly ByteLocation location;
        private readonly object gate=new object();private readonly Action released;
        private readonly bool write;private PooledBuffer input,result;
        private readonly long requestedAt=System.Diagnostics.Stopwatch.GetTimestamp();private long queuedAt,completedAt;
        private bool submitted,started,done,cancelled,finished,reserved;private string error;
        internal LocalIoRequest(LocalIoSession owner,Func<PooledBuffer> work,long bytes,StreamingPhase phase,ContentId id,ByteLocation location,PooledBuffer input,Action released){
            this.owner=owner;this.work=work;this.bytes=bytes;this.phase=phase;this.id=id;this.location=location;this.input=input?.Retain();this.write=input!=null||phase==StreamingPhase.CacheWrite;this.released=released;this.trace=owner.Diagnostics?.Fork();
        }
        public bool IsDone{get{this.Submit();lock(this.gate)return this.done;}}
        public bool IsSuccess{get{lock(this.gate)return this.done&&!this.cancelled&&this.error==null;}}
        public string Error{get{lock(this.gate)return this.cancelled?"cancelled":this.error;}}
        public long ReceivedBytes{get{lock(this.gate)return this.result?.Length??0;}}
        internal void Submit(){
            lock(this.gate){
                if(this.done||this.submitted)return;
                if(this.owner.TrySubmit(this,this.bytes,this.input!=null)){this.reserved=true;this.submitted=true;this.queuedAt=System.Diagnostics.Stopwatch.GetTimestamp();}
                else if(this.input!=null){this.owner.SkipWrite();this.cancelled=true;this.done=true;this.Finish();}
            }
        }
        internal PooledBuffer RetainInput(){lock(this.gate)return this.input?.Retain();}
        internal void Execute(){
            lock(this.gate){if(this.cancelled){this.Finish();return;}this.started=true;}
            long began=System.Diagnostics.Stopwatch.GetTimestamp();
            this.trace?.RecordInterval(StreamingPhase.IoAdmissionWait,this.requestedAt,this.queuedAt,this.id,(int)this.bytes,this.location);
            this.trace?.RecordInterval(StreamingPhase.IoQueueWait,this.queuedAt,began,this.id,(int)this.bytes,this.location);
            PooledBuffer value=null;string failure=null;
            try{
                using var measure=this.trace?.Measure(this.phase,default,this.id,(int)Math.Min(int.MaxValue,this.bytes),this.location)??default;
                value=this.work();
            }catch(Exception error){failure=error.Message;}
            LocalIoDispatcher.Completed(failure!=null);
            lock(this.gate){
                if(this.cancelled){value?.Release();}else{this.result=value;this.error=failure;}
                this.completedAt=System.Diagnostics.Stopwatch.GetTimestamp();this.done=true;this.started=false;
                if(this.write||this.cancelled||failure!=null)this.Finish();
            }
        }
        internal void Reject(string reason){lock(this.gate){this.error=reason;this.done=true;this.Finish();}}
        public PooledBuffer TakeResult(){lock(this.gate){if(!this.done||this.cancelled||this.finished)return null;var value=this.result;this.result=null;this.trace?.RecordInterval(StreamingPhase.IoRecoveryWait,this.completedAt,System.Diagnostics.Stopwatch.GetTimestamp(),this.id,(int)this.bytes,this.location);this.Finish();return value;}}
        public void Cancel(){lock(this.gate){this.cancelled=true;this.done=true;if(!this.started)this.Finish();}}
        private void Finish(){
            if(this.finished)return;this.finished=true;
            this.result?.Release();this.result=null;this.input?.Release();this.input=null;
            if(this.reserved){this.reserved=false;this.owner.ReleaseBytes(this.bytes);}
            this.owner.Released(this);this.released?.Invoke();
        }
    }

    /// <summary>同期FileByteSourceを単独I/O workerで呼ぶ。Beginとpollではファイルへ触れない。</summary>
    public sealed class QueuedFileByteSource:IByteSource{
        private readonly IByteSource source;private readonly LocalIoSession session;
        public QueuedFileByteSource(IByteSource source,LocalIoSession session){this.source=source;this.session=session;}
        public ByteSourceInfo Info=>this.source.Info;
        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            var copy=location;
            return this.session.Create(()=>{
                var request=this.source.Begin(in copy,pool);
                if(!request.IsDone){request.Cancel();throw new InvalidOperationException("Local I/O requires a synchronous inner file source.");}
                if(!request.IsSuccess)throw new IOException(request.Error);
                return request.TakeResult();
            },copy.Length,StreamingPhase.LocalRead,location:copy);
        }
    }

    /// <summary>MemoryStoreはHost所有thread、diskはI/O workerだけが操作する。cacheの失敗はmissとして回復する。</summary>
    public sealed class AsyncLocalContentStore:IContentStore,IAsyncContentStore{
        private readonly MemoryStore memory;private readonly IContentStore disk;private readonly LocalIoSession session;
        private readonly ConcurrentDictionary<ContentId,long> known=new ConcurrentDictionary<ContentId,long>();
        private readonly ConcurrentDictionary<ContentId,LocalIoRequest> writes=new ConcurrentDictionary<ContentId,LocalIoRequest>();
        private int reads;private long diskBytes;
        private readonly ConcurrentDictionary<ContentId,long> versions=new ConcurrentDictionary<ContentId,long>();
        public AsyncLocalContentStore(MemoryStore memory,IContentStore disk,LocalIoSession session,IEnumerable<KeyValuePair<ContentId,long>> inventory=null){
            this.memory=memory;this.disk=disk;this.diskBytes=disk.UsedBytes;this.session=session;if(inventory!=null)foreach(var item in inventory)this.known[item.Key]=item.Value;
        }
        public int PendingReads=>Volatile.Read(ref this.reads);
        public void Pump(){this.session.Pump();foreach(var item in this.writes)if(item.Value.IsDone)this.writes.TryRemove(item.Key,out _);}
        public long UsedBytes=>this.memory.UsedBytes+Interlocked.Read(ref this.diskBytes);
        public bool RequiresVerification=>true;
        public bool Contains(in ContentId id)=>this.memory.Contains(in id)||this.known.ContainsKey(id)||this.writes.ContainsKey(id);
        public bool TryGet(in ContentId id,out PooledBuffer buffer){
            if(this.memory.TryGet(in id,out buffer))return true;
            if(this.writes.TryGetValue(id,out var write)){buffer=write.RetainInput();if(buffer!=null)return true;}
            buffer=null;return false;
        }
        public IByteRequest BeginRead(in ContentId id){
            if(this.TryGet(in id,out var buffer))return CompletedByteRequest.Success(buffer);
            if(!this.known.TryGetValue(id,out long length))return CompletedByteRequest.Failure("cache miss");
            var copy=id;Interlocked.Increment(ref this.reads);
            return new ReadResult(this,this.session.Create(()=>{this.disk.TryGet(in copy,out var value);Interlocked.Exchange(ref this.diskBytes,this.disk.UsedBytes);if(value==null)this.known.TryRemove(copy,out _);return value;},length,StreamingPhase.CacheRead,id,released:()=>Interlocked.Decrement(ref this.reads)),copy);
        }
        private sealed class ReadResult:IByteRequest{
            private readonly AsyncLocalContentStore owner;private readonly IByteRequest inner;private readonly ContentId id;
            public ReadResult(AsyncLocalContentStore owner,IByteRequest inner,ContentId id){this.owner=owner;this.inner=inner;this.id=id;}
            public bool IsDone=>this.inner.IsDone;public bool IsSuccess=>this.inner.IsSuccess;public string Error=>this.inner.Error;public long ReceivedBytes=>this.inner.ReceivedBytes;
            public void Cancel()=>this.inner.Cancel();
            public PooledBuffer TakeResult(){var result=this.inner.TakeResult();if(result!=null)this.owner.memory.Put(in this.id,result);return result;}
        }
        public void Put(in ContentId id,PooledBuffer buffer){
            this.memory.Put(in id,buffer);if(this.known.ContainsKey(id)||this.writes.ContainsKey(id))return;
            var copy=id;long version=this.versions.GetOrAdd(copy,0);LocalIoRequest write=null;
            write=this.session.Create(()=>{long before=(this.disk as FileStore)?.Failures??0;this.disk.Put(in copy,buffer);Interlocked.Exchange(ref this.diskBytes,this.disk.UsedBytes);if(((this.disk as FileStore)?.Failures??0)>before)throw new IOException("optional disk cache write failed");if(this.disk.Contains(in copy)&&this.versions.GetOrAdd(copy,0)==version)this.known[copy]=buffer.Length;return null;},buffer.Length,StreamingPhase.CacheWrite,id,input:buffer);
            if(!write.IsDone)this.writes[copy]=write;
            // 完了要求は次のPut/TryGetで除く。buffer参照は要求自身が完了時に解放する。
            foreach(var item in this.writes)if(item.Value.IsDone)this.writes.TryRemove(item.Key,out _);
        }
        public bool Remove(in ContentId id){
            this.versions.AddOrUpdate(id,1,(_,value)=>value+1);
            bool removed=this.memory.Remove(in id);removed|=this.known.TryRemove(id,out _);
            if(this.writes.TryRemove(id,out var write)){write.Cancel();removed=true;}
            var copy=id;
            var request=this.session.Create(()=>{this.disk.Remove(in copy);Interlocked.Exchange(ref this.diskBytes,this.disk.UsedBytes);return null;},0,StreamingPhase.CacheWrite);
            // 結果がnullのmetadata操作もworker終了時に返却する。
            return removed;
        }
    }
}
