using System;
using System.Collections.Generic;

namespace Omni.Streaming{
    /// <summary>host の組み立て(必須は Catalog と Source。Store・Decoders・Options・Clock・Pool は省略できる)。</summary>
    public sealed class StreamingHostConfig{
        public ICatalog Catalog;
        public IByteSource Source;
        /// <summary>省略すると 64 MiB の <see cref="MemoryStore"/>。</summary>
        public IContentStore Store;
        public readonly List<IPayloadDecoder> Decoders=new List<IPayloadDecoder>();
        public StreamingOptions Options;
        public IClock Clock;
        public BufferPool Pool;
        public StreamingTraceContext Diagnostics;
    }

    /// <summary>利用者が展開済みの中身を使っている間、host に追い出されないための参照。使い終わったら Dispose する(2回呼んでも1回分)。</summary>
    public sealed class PayloadLease:IDisposable{
        private StreamingHost.RefPayload payload;

        internal PayloadLease(in StreamKey key,StreamingHost.RefPayload payload){this.Key=key;this.payload=payload;}

        public StreamKey Key{get;}
        /// <summary>Dispose の後は null。</summary>
        public IDecodedPayload Payload=>this.payload?.Payload;

        public void Dispose(){
            StreamingHost.RefPayload held=this.payload;
            this.payload=null;
            held?.Release();
        }
    }

    /// <summary>欲しいキーの集合を毎フレーム宣言する口(複数の利用者が別々に持てる。host は全員の宣言を優先度の最大値で合成する)。</summary>
    public interface IInterestWriter:IDisposable{
        /// <summary>宣言の組み立てを始める(前回 End した宣言は、End するまで有効なまま)。</summary>
        void Begin();
        void Want(in StreamKey key,float priority);
        /// <summary>組み立てた宣言を有効にする。以後、前の宣言は無効。</summary>
        void End();
    }

    /// <summary>メモリに余裕があるときの一括読み込み。Dispose するまで、キーを低い優先度で欲しがり続ける。</summary>
    public sealed class PreloadHandle:IDisposable{
        private readonly StreamingHost host;
        internal readonly StreamKey[] Keys;
        internal readonly float Priority;
        private bool disposed;

        internal PreloadHandle(StreamingHost host,StreamKey[] keys,float priority){this.host=host;this.Keys=keys;this.Priority=priority;}

        public int Count=>this.Keys.Length;
        /// <summary>Resident または Absent になったキーの割合(0〜1)。キーが無ければ 1。</summary>
        public float Progress=>this.host.PreloadProgress(this,out _);
        public bool IsComplete=>this.Progress>=1f;
        /// <summary>再試行を使い切って失敗したキーがあるか。</summary>
        public bool HasFailures{get{this.host.PreloadProgress(this,out bool failed);return failed;}}

        public void Dispose(){
            if(this.disposed){return;}
            this.disposed=true;this.host.RemovePreload(this);
        }
    }

    public readonly struct TransferInfo{
        public readonly ByteLocation Location;
        public readonly bool Success;
        public readonly long Bytes;
        public readonly double Seconds;
        public readonly int Contents;
        public readonly string Error;

        public TransferInfo(in ByteLocation location,bool success,long bytes,double seconds,int contents,string error){
            this.Location=location;this.Success=success;this.Bytes=bytes;this.Seconds=seconds;this.Contents=contents;this.Error=error;
        }
    }

    /// <summary>
    /// ストリーミングの調停役。利用者は <see cref="IInterestWriter"/> で欲しいキーを宣言し、<see cref="TryAcquire"/> で展開済みの中身を借りる。
    /// host は Tick ごとに、カタログで場所を引き、ストアに無ければ取得元から取り(隣り合う範囲は1回にまとめ、不要になった要求は取り消し)、
    /// 中身の ID を照合してストアへ入れ、frame の予算の範囲で展開し、メモリ予算を超えれば使われていない展開済みを古い順に追い出す。
    /// 単一 thread(Tick を呼ぶ thread)で使う。ワーカーや別の仕組みで完了する取得元は、<see cref="IByteRequest.IsDone"/> を安全に公開すること。
    /// </summary>
    /// <summary>診断用: 1 つのキーの詳しい状態(<see cref="StreamingHost.TryGetInfo"/>)。</summary>
    public readonly struct KeyInfo{
        public readonly PayloadState State;
        /// <summary>直近の Tick で、誰かに欲しがられている。</summary>
        public readonly bool Wanted;
        /// <summary>取得(転送)が進行中。</summary>
        public readonly bool InFlight;
        /// <summary>取得は済み、展開を待っている。</summary>
        public readonly bool Decoding;
        /// <summary>カタログから中身の場所を得ている。</summary>
        public readonly bool HasEntry;
        public readonly int Attempts;
        public readonly string Error;

        public KeyInfo(PayloadState state,bool wanted,bool inFlight,bool decoding,bool hasEntry,int attempts,string error){
            this.State=state;this.Wanted=wanted;this.InFlight=inFlight;this.Decoding=decoding;this.HasEntry=hasEntry;this.Attempts=attempts;this.Error=error;
        }
    }

    public sealed class StreamingHost:IDisposable{
        // ---- 内部の型 ----
        internal sealed class RefPayload{
            private readonly StreamingHost host;
            public readonly IDecodedPayload Payload;
            public readonly long Size;
            private int references=1;
            public RefPayload(StreamingHost host,IDecodedPayload payload){this.host=host;this.Payload=payload;this.Size=payload.ByteSize;}
            public int References=>this.references;
            public void Retain(){this.references++;}
            public void Release(){
                if(--this.references>0){return;}
                this.host.decodedBytes-=this.Size;
                try{this.Payload.Dispose();}catch(Exception error){this.host.ReportDisposeError(error);}
            }
        }

        private sealed class Record{
            public StreamKey Key;
            public PayloadState State;
            public CatalogEntry Entry;
            public bool HasEntry;
            public float Priority;
            public long WantedTick=-1;
            public long TouchedTick;
            public int Attempts;
            public long RetryAtTicks;
            public long RecheckAtTicks;
            public string Error;
            public bool Terminal;
            public Transfer Transfer;
            public PooledBuffer Arrived;
            public IByteRequest StoreRead;
            public RefPayload Resident;
        }

        private sealed class Member{
            public ContentId Id;
            public long Offset;
            public int Length;
            public readonly List<Record> Waiters=new List<Record>();
        }

        private sealed class Transfer{
            public IByteRequest Request;
            public ByteLocation Location;
            public long StartedTicks;
            public readonly List<Member> Members=new List<Member>();
        }

        private sealed class InterestSet:IInterestWriter{
            private readonly StreamingHost host;
            public List<KeyValuePair<StreamKey,float>> Committed=new List<KeyValuePair<StreamKey,float>>();
            private List<KeyValuePair<StreamKey,float>> building=new List<KeyValuePair<StreamKey,float>>();
            private bool disposed;
            public InterestSet(StreamingHost host){this.host=host;}
            public void Begin(){this.building.Clear();}
            public void Want(in StreamKey key,float priority){
                if(float.IsNaN(priority)){priority=0f;}
                this.building.Add(new KeyValuePair<StreamKey,float>(key,priority));
            }
            public void End(){
                if(this.disposed){return;}
                List<KeyValuePair<StreamKey,float>> swap=this.Committed;this.Committed=this.building;this.building=swap;this.building.Clear();
            }
            public void Dispose(){
                if(this.disposed){return;}
                this.disposed=true;this.host.writers.Remove(this);
            }
        }

        // ---- 状態 ----
        private readonly StreamingTraceContext diagnostics;
        public StreamingTraceContext Diagnostics=>this.diagnostics;
        private readonly ICatalog catalog;
        private readonly IByteSource source;
        private readonly IContentStore store;
        private readonly Dictionary<ushort,IPayloadDecoder> decoders=new Dictionary<ushort,IPayloadDecoder>();
        private readonly StreamingOptions options;
        private readonly IClock clock;
        private readonly BufferPool pool;
        private readonly bool coalesce;
        private int concurrency;

        private readonly Dictionary<StreamKey,Record> records=new Dictionary<StreamKey,Record>();
        private readonly List<InterestSet> writers=new List<InterestSet>();
        private readonly List<PreloadHandle> preloads=new List<PreloadHandle>();
        private readonly List<Record> wanted=new List<Record>();
        private readonly List<Record> previousWanted=new List<Record>();
        private readonly List<Transfer> transfers=new List<Transfer>();
        private readonly Dictionary<ContentId,Transfer> inFlightById=new Dictionary<ContentId,Transfer>();
        private readonly List<Record> candidates=new List<Record>();
        private readonly List<Record> decodeQueue=new List<Record>();
        private readonly IInterestObserver observer;
        private readonly List<StreamKey> observerKeys=new List<StreamKey>();
        private bool wantedChanged;
        private long tick;
        private bool disposed;
        private long inFlightBytes;
        private long decodedBytes;
        private StreamingStats stats;

        public event Action<TransferInfo> TransferFinished;
        public event Action<StreamKey,string> KeyFailed;
        public event Action<Exception> InternalError;

        public StreamingHost(StreamingHostConfig config){
            if(config==null){throw new ArgumentNullException(nameof(config));}
            this.diagnostics=config.Diagnostics;
            this.catalog=config.Catalog??throw new ArgumentException("Catalog is required.",nameof(config));
            this.source=config.Source??throw new ArgumentException("Source is required.",nameof(config));
            this.options=(config.Options??StreamingOptions.Default).Clone();
            this.options.Validate();
            this.store=config.Store??new MemoryStore(64L*1024*1024);
            this.clock=config.Clock??SystemClock.Instance;
            this.pool=config.Pool??new ArrayBufferPool();
            foreach(IPayloadDecoder decoder in config.Decoders){
                if(decoder==null){throw new ArgumentException("A decoder is null.",nameof(config));}
                if(this.decoders.ContainsKey(decoder.Kind)){throw new ArgumentException("Two decoders have kind "+decoder.Kind+".",nameof(config));}
                this.decoders.Add(decoder.Kind,decoder);
            }
            ByteSourceInfo info=this.source.Info;
            this.coalesce=info.SupportsRange;
            this.concurrency=info.PreferredConcurrency>0?Math.Min(info.PreferredConcurrency,this.options.MaximumInFlightRequests):this.options.MaximumInFlightRequests;
            this.observer=this.source as IInterestObserver;
        }

        public StreamingOptions Options=>this.options;
        public long CurrentTick=>this.tick;
        public IContentStore Store=>this.store;

        // ---- 利用者向けの API ----
        public IInterestWriter CreateInterest(){
            var set=new InterestSet(this);
            this.writers.Add(set);
            return set;
        }

        public PreloadHandle Preload(IEnumerable<StreamKey> keys,float priority=0f){
            if(keys==null){throw new ArgumentNullException(nameof(keys));}
            if(float.IsNaN(priority)){priority=0f;}
            var handle=new PreloadHandle(this,new List<StreamKey>(keys).ToArray(),priority);
            this.preloads.Add(handle);
            return handle;
        }

        internal void RemovePreload(PreloadHandle handle){this.preloads.Remove(handle);}

        internal float PreloadProgress(PreloadHandle handle,out bool failed){
            failed=false;
            if(handle.Keys.Length==0){return 1f;}
            int done=0;
            for(int i=0;i<handle.Keys.Length;i++){
                if(!this.records.TryGetValue(handle.Keys[i],out Record record)){continue;}
                if(record.State==PayloadState.Resident||record.State==PayloadState.Absent){done++;}
                else if(record.State==PayloadState.Failed&&this.IsFinalFailure(record)){failed=true;}
            }
            return (float)done/handle.Keys.Length;
        }

        /// <summary>
        /// 診断用: キーの詳しい状態。記録が無ければ false(Unknown)。
        /// </summary>
        public bool TryGetInfo(in StreamKey key,out KeyInfo info){
            if(!this.records.TryGetValue(key,out Record record)){info=default;return false;}
            info=new KeyInfo(record.State,record.WantedTick>=this.tick-1,record.Transfer!=null,record.Arrived!=null&&record.Transfer==null,record.HasEntry,record.Attempts,record.Error);
            return true;
        }

        /// <summary>
        /// 同時に進める取得の数を、実行中に変える(取得元の希望と <see cref="StreamingOptions.MaximumInFlightRequests"/> の小さい方)。
        /// 進行中の取得は止めない(減らしたときは、減るまで新しく始めない)。
        /// </summary>
        public void SetConcurrency(int maximumInFlightRequests){
            if(maximumInFlightRequests<1){throw new ArgumentOutOfRangeException(nameof(maximumInFlightRequests));}
            this.options.MaximumInFlightRequests=maximumInFlightRequests;
            ByteSourceInfo info=this.source.Info;
            this.concurrency=info.PreferredConcurrency>0?Math.Min(info.PreferredConcurrency,maximumInFlightRequests):maximumInFlightRequests;
        }

        /// <summary>Hostを単独所有するthreadで資源上限を変更する。進行中の取得とleaseは保持する。</summary>
        public void SetResourceLimits(long decodedBytes,long inFlightBytes,int requests){
            if(decodedBytes<0)throw new ArgumentOutOfRangeException(nameof(decodedBytes));
            if(inFlightBytes<0)throw new ArgumentOutOfRangeException(nameof(inFlightBytes));
            if(requests<1)throw new ArgumentOutOfRangeException(nameof(requests));
            this.options.DecodedMemoryBudget=decodedBytes;this.options.MaximumInFlightBytes=inFlightBytes;this.SetConcurrency(requests);
        }

        public PayloadState GetState(in StreamKey key)=>this.records.TryGetValue(key,out Record record)?record.State:PayloadState.Unknown;

        /// <summary>失敗の理由(Failed のキー)。無ければ null。</summary>
        public string GetError(in StreamKey key)=>this.records.TryGetValue(key,out Record record)?record.Error:null;

        /// <summary>展開済み(Resident)なら lease を返す。lease を持つ間、その中身は追い出されない。</summary>
        public bool TryAcquire(in StreamKey key,out PayloadLease lease){
            lease=null;
            if(!this.records.TryGetValue(key,out Record record)||record.State!=PayloadState.Resident||record.Resident==null){return false;}
            record.TouchedTick=this.tick;
            record.Resident.Retain();
            lease=new PayloadLease(in key,record.Resident);
            return true;
        }

        /// <summary>
        /// キーの状態を捨てて、次に欲しがられたときに最初からやり直す(データの更新、再試行の上限に達した失敗のやり直し)。
        /// 借りている lease の中身は、返されるまで生きる。取得中の要求は、結果が来ても採用しない。
        /// </summary>
        public void Invalidate(in StreamKey key){
            if(this.diagnostics!=null)this.diagnostics.Generation++;
            if(this.records.TryGetValue(key,out Record record)){this.Reset(record);}
        }

        public void InvalidateAll(){
            if(this.diagnostics!=null)this.diagnostics.Generation++;
            foreach(Record record in this.records.Values){this.Reset(record);}
        }

        /// <summary>
        /// 取得元が、host を介さずに中身を送り込んだとき(サーバーが送り込む型)に渡す。ID を照合してストアへ入れる。
        /// buffer の参照は呼び手のもの(ストアが必要なら Retain する)。照合に失敗したら false。
        /// </summary>
        public bool DeliverContent(in ContentId id,PooledBuffer buffer){
            if(buffer==null){throw new ArgumentNullException(nameof(buffer));}
            if(this.options.VerifyIntegrity&&this.ComputeId(buffer,id)!=id){this.stats.IntegrityFailures++;return false;}
            this.store.Put(in id,buffer);
            this.stats.Delivered++;
            return true;
        }

        /// <summary>
        /// 終了処理: 進行中の取得を取り消し、展開済みの中身を手放し、宣言を捨てる。借りている lease の中身は、返されるまで生きる。
        /// 呼んだ後の Tick・CreateInterest は何もしない/例外にはしない(二重 Dispose も安全)。
        /// </summary>
        public void Dispose(){
            if(this.disposed){return;}
            this.disposed=true;
            for(int i=this.transfers.Count-1;i>=0;i--){
                try{this.transfers[i].Request.Cancel();}catch(Exception error){this.ReportInternalError(error);}
            }
            this.transfers.Clear();this.inFlightById.Clear();this.inFlightBytes=0;
            foreach(Record record in this.records.Values){this.Reset(record);}
            this.records.Clear();this.wanted.Clear();this.previousWanted.Clear();this.candidates.Clear();this.decodeQueue.Clear();
            this.writers.Clear();this.preloads.Clear();
        }

        /// <summary>
        /// 診断用: Pending のキーを(最大 limit 件)説明する。取得中か、展開待ちか、目録の答え待ちか、いつまで欲しがられているか。
        /// </summary>
        public System.Collections.Generic.List<string> DescribePending(int limit){
            var lines=new System.Collections.Generic.List<string>();
            foreach(Record record in this.records.Values){
                if(record.State!=PayloadState.Pending){continue;}
                if(lines.Count>=limit){break;}
                lines.Add(record.Key+"  entry="+record.HasEntry+"  transfer="+(record.Transfer!=null)+"  arrived="+(record.Arrived!=null)+"  wantedTick="+record.WantedTick+" (now "+this.tick+")  attempts="+record.Attempts+
                    (record.HasEntry?"  id="+record.Entry.Id.ToString().Substring(0,8)+" loc="+record.Entry.Location:""));
            }
            return lines;
        }

        public StreamingStats GetStats(){
            StreamingStats result=this.stats;
            result.Tick=this.tick;result.Wanted=this.wanted.Count;
            result.InFlightRequests=this.transfers.Count;result.InFlightBytes=this.inFlightBytes;result.DecodedBytes=this.decodedBytes;
            foreach(Record record in this.records.Values){
                switch(record.State){
                    case PayloadState.Resident:result.Resident++;break;
                    case PayloadState.Pending:result.Pending++;break;
                    case PayloadState.Failed:result.Failed++;break;
                    case PayloadState.Absent:result.Absent++;break;
                    case PayloadState.Unavailable:result.Unavailable++;break;
                }
            }
            return result;
        }

        // ---- Tick ----
        public void Tick(FrameBudget budget){
            if(this.disposed){return;}
            this.tick++;
            if(this.diagnostics!=null)this.diagnostics.Tick=this.tick;
            using var trace=this.diagnostics?.Measure(StreamingPhase.Tick)??default;
            long now=this.clock.Ticks;
            if(this.store is IAsyncContentStore asyncStore)asyncStore.Pump();
            using(this.diagnostics?.Measure(StreamingPhase.Catalog)??default)this.catalog.Pump();
            this.MergeInterests();
            if(this.observer!=null&&this.wantedChanged){this.NotifyObserver();}
            this.EvaluateWanted(now);
            this.PollTransfers(now);
            this.ScheduleFetches(now);
            this.PollTransfers(now);
            this.DecodeReady(budget,now);
            this.Evict();
            if((this.tick&63)==0){this.Prune();}
        }

        private void MergeInterests(){
            using var trace=this.diagnostics?.Measure(StreamingPhase.MergeInterests)??default;
            this.previousWanted.Clear();this.previousWanted.AddRange(this.wanted);
            this.wanted.Clear();this.wantedChanged=false;
            long current=this.tick;
            for(int w=0;w<this.writers.Count;w++){
                List<KeyValuePair<StreamKey,float>> list=this.writers[w].Committed;
                for(int i=0;i<list.Count;i++){this.Want(list[i].Key,list[i].Value,current);}
            }
            for(int p=0;p<this.preloads.Count;p++){
                PreloadHandle handle=this.preloads[p];
                for(int i=0;i<handle.Keys.Length;i++){this.Want(handle.Keys[i],handle.Priority,current);}
            }
            for(int i=0;i<this.previousWanted.Count;i++){
                Record dropped=this.previousWanted[i];
                if(dropped.WantedTick==current){continue;}
                this.wantedChanged=true;
                // cache読込の枠は全キー共通の少数(取得の同時数)。外れたキーの結果は受け取られないので、ここで返さないと
                // 記録の保持期間(RecordRetentionTicks)のあいだ他のキーの読込が止まる。再び欲しがられたら読み直す。
                if(dropped.StoreRead!=null){dropped.StoreRead.Cancel();dropped.StoreRead=null;}
            }
            // 優先度の高い順、同じなら鍵の順(決定的)。
            this.wanted.Sort(CompareByPriority);
        }

        private void Want(in StreamKey key,float priority,long current){
            if(!this.records.TryGetValue(key,out Record record)){
                record=new Record{Key=key,State=PayloadState.Unknown};
                this.records.Add(key,record);
            }
            if(record.WantedTick==current){
                if(priority>record.Priority){record.Priority=priority;}
                return;
            }
            if(record.WantedTick!=current-1){this.wantedChanged=true;}
            record.WantedTick=current;record.Priority=priority;
            this.wanted.Add(record);
        }

        private static int CompareByPriority(Record a,Record b){
            int c=b.Priority.CompareTo(a.Priority);
            return c!=0?c:a.Key.CompareTo(b.Key);
        }

        private void NotifyObserver(){
            using var trace=this.diagnostics?.Measure(StreamingPhase.NotifyInterest)??default;
            this.observerKeys.Clear();
            for(int i=0;i<this.wanted.Count;i++){this.observerKeys.Add(this.wanted[i].Key);}
            try{this.observer.InterestChanged(this.observerKeys);}catch(Exception error){this.ReportInternalError(error);}
        }

        private void EvaluateWanted(long now){
            using var trace=this.diagnostics?.Measure(StreamingPhase.EvaluateWanted)??default;
            this.candidates.Clear();this.decodeQueue.Clear();
            for(int i=0;i<this.wanted.Count;i++){
                Record record=this.wanted[i];
                record.TouchedTick=this.tick;
                switch(record.State){
                    case PayloadState.Resident:
                    case PayloadState.Absent:
                        continue;
                    case PayloadState.Failed:
                        if(record.Terminal||this.IsFinalFailure(record)||now<record.RetryAtTicks){continue;}
                        record.State=PayloadState.Unknown;
                        break;
                    case PayloadState.Unavailable:
                        if(now<record.RecheckAtTicks){continue;}
                        record.State=PayloadState.Unknown;
                        break;
                }
                if(record.Transfer!=null){continue;}
                if(record.StoreRead!=null){this.decodeQueue.Add(record);continue;}
                if(record.Arrived!=null){record.State=PayloadState.Pending;this.decodeQueue.Add(record);continue;}
                if(!record.HasEntry){
                    CatalogLookup result=this.catalog.Lookup(in record.Key,out CatalogEntry entry);
                    if(result==CatalogLookup.Pending){record.State=PayloadState.Pending;continue;}
                    if(result==CatalogLookup.Absent){record.State=PayloadState.Absent;record.Error=null;continue;}
                    if(result==CatalogLookup.Unavailable){
                        record.State=PayloadState.Unavailable;
                        record.RecheckAtTicks=now+this.Seconds(this.options.UnavailableRecheckSeconds);
                        continue;
                    }
                    record.Entry=entry;record.HasEntry=true;
                }
                record.State=PayloadState.Pending;
                if(this.store.Contains(in record.Entry.Id)){
                    this.stats.StoreHits++;
                    this.decodeQueue.Add(record);
                }else if(this.candidates.Count<this.options.MaximumCandidatesPerTick){
                    this.candidates.Add(record);
                }
            }
        }

        private bool IsFinalFailure(Record record)=>record.Attempts>this.options.MaximumRetries;

        private long Seconds(double seconds)=>(long)(seconds*this.clock.TicksPerSecond);

        // ---- 取得 ----
        private void ScheduleFetches(long now){
            using var trace=this.diagnostics?.Measure(StreamingPhase.ScheduleFetches)??default;
            if(this.candidates.Count==0){return;}
            var used=new HashSet<Record>();
            for(int i=0;i<this.candidates.Count&&this.transfers.Count<this.concurrency;i++){
                Record seed=this.candidates[i];
                if(used.Contains(seed)||seed.Transfer!=null){continue;}
                ContentId id=seed.Entry.Id;
                if(this.inFlightById.TryGetValue(id,out Transfer existing)){
                    this.Attach(existing,seed);used.Add(seed);
                    continue;
                }
                ByteLocation seedLocation=seed.Entry.Location;
                if(this.options.MaximumInFlightBytes>0&&this.transfers.Count>0&&this.inFlightBytes+seedLocation.Length>this.options.MaximumInFlightBytes){continue;}

                var transfer=new Transfer();
                long start=seedLocation.Offset,end=seedLocation.End;
                this.AddMember(transfer,seed,used);
                if(this.coalesce){
                    bool grew=true;
                    while(grew){
                        grew=false;
                        for(int j=i+1;j<this.candidates.Count;j++){
                            Record other=this.candidates[j];
                            if(used.Contains(other)||other.Transfer!=null){continue;}
                            ByteLocation location=other.Entry.Location;
                            if(location.Container!=seedLocation.Container){continue;}
                            if(this.inFlightById.ContainsKey(other.Entry.Id)){continue;}
                            if(location.Offset>end+this.options.MaximumCoalesceGap||location.End<start-this.options.MaximumCoalesceGap){continue;}
                            long newStart=Math.Min(start,location.Offset),newEnd=Math.Max(end,location.End);
                            if(newEnd-newStart>this.options.MaximumCoalescedBytes){continue;}
                            if(this.options.MaximumInFlightBytes>0&&this.transfers.Count>0&&this.inFlightBytes+(newEnd-newStart)>this.options.MaximumInFlightBytes){continue;}
                            start=newStart;end=newEnd;
                            this.AddMember(transfer,other,used);
                            grew=true;
                        }
                    }
                }
                long length=end-start;
                if(length>int.MaxValue){this.AbortUnstarted(transfer,"range too large");continue;}
                transfer.Location=new ByteLocation(seedLocation.Container,start,(int)length);
                // 範囲の外側から数えた各中身の位置に直す。
                foreach(Member member in transfer.Members){member.Offset-=start;}
                transfer.StartedTicks=now;
                try{
                    using var fetchTrace=this.diagnostics?.Measure(StreamingPhase.BeginFetch,seed.Key,seed.Entry.Id,(int)length,transfer.Location)??default;
                    transfer.Request=this.source.Begin(in transfer.Location,this.pool);
                    if(transfer.Request==null){throw new InvalidOperationException("The source returned no request.");}
                }catch(Exception error){
                    transfer.Request=CompletedByteRequest.Failure(error.Message);
                }
                this.transfers.Add(transfer);this.inFlightBytes+=transfer.Location.Length;
                foreach(Member member in transfer.Members){this.inFlightById[member.Id]=transfer;}
                this.stats.RequestsStarted++;
                if(transfer.Members.Count>1){this.stats.Coalesced+=transfer.Members.Count-1;}
            }
        }

        private void AddMember(Transfer transfer,Record record,HashSet<Record> used){
            used.Add(record);
            ContentId id=record.Entry.Id;
            Member member=null;
            for(int m=0;m<transfer.Members.Count;m++){if(transfer.Members[m].Id==id){member=transfer.Members[m];break;}}
            if(member==null){
                member=new Member{Id=id,Offset=record.Entry.Location.Offset,Length=record.Entry.Location.Length};
                transfer.Members.Add(member);
            }
            member.Waiters.Add(record);
            record.Transfer=transfer;record.State=PayloadState.Pending;
        }

        private void Attach(Transfer transfer,Record record){
            ContentId id=record.Entry.Id;
            for(int m=0;m<transfer.Members.Count;m++){
                if(transfer.Members[m].Id!=id){continue;}
                transfer.Members[m].Waiters.Add(record);
                record.Transfer=transfer;record.State=PayloadState.Pending;
                return;
            }
        }

        private void AbortUnstarted(Transfer transfer,string reason){
            foreach(Member member in transfer.Members){
                foreach(Record record in member.Waiters){
                    if(record.Transfer!=transfer){continue;}
                    record.Transfer=null;this.MarkFailure(record,reason,this.clock.Ticks);
                }
            }
        }

        private void PollTransfers(long now){
            using var trace=this.diagnostics?.Measure(StreamingPhase.PollTransfers)??default;
            for(int t=this.transfers.Count-1;t>=0;t--){
                Transfer transfer=this.transfers[t];
                IByteRequest request=transfer.Request;
                if(!request.IsDone){
                    if(this.AllUnwanted(transfer)){
                        request.Cancel();
                        this.Remove(transfer,t);
                        this.stats.RequestsCanceled++;
                        this.ReleaseWaiters(transfer);
                    }
                    continue;
                }
                this.Remove(transfer,t);
                double seconds=(double)(now-transfer.StartedTicks)/this.clock.TicksPerSecond;
                if(!request.IsSuccess){
                    this.stats.RequestsFailed++;
                    string error=request.Error??"failed";
                    this.FailWaiters(transfer,error,now);
                    this.RaiseTransfer(new TransferInfo(transfer.Location,false,0,seconds,transfer.Members.Count,error));
                    continue;
                }
                PooledBuffer buffer=request.TakeResult();
                try{
                    if(buffer.Length!=transfer.Location.Length){
                        this.stats.RequestsFailed++;
                        string error="short read: "+buffer.Length+" of "+transfer.Location.Length+" bytes";
                        this.FailWaiters(transfer,error,now);
                        this.RaiseTransfer(new TransferInfo(transfer.Location,false,buffer.Length,seconds,transfer.Members.Count,error));
                        continue;
                    }
                    this.stats.RequestsCompleted++;this.stats.BytesReceived+=buffer.Length;
                    this.AcceptMembers(transfer,buffer,now);
                    this.RaiseTransfer(new TransferInfo(transfer.Location,true,buffer.Length,seconds,transfer.Members.Count,null));
                }finally{
                    buffer.Release();
                }
            }
        }

        private void Remove(Transfer transfer,int index){
            this.transfers.RemoveAt(index);
            this.inFlightBytes-=transfer.Location.Length;
            foreach(Member member in transfer.Members){
                if(this.inFlightById.TryGetValue(member.Id,out Transfer mapped)&&mapped==transfer){this.inFlightById.Remove(member.Id);}
            }
        }

        private bool AllUnwanted(Transfer transfer){
            long limit=this.tick-this.options.CancelGraceTicks;
            foreach(Member member in transfer.Members){
                foreach(Record record in member.Waiters){
                    if(record.Transfer==transfer&&record.WantedTick>=limit){return false;}
                }
            }
            return true;
        }

        private void ReleaseWaiters(Transfer transfer){
            foreach(Member member in transfer.Members){
                foreach(Record record in member.Waiters){
                    if(record.Transfer!=transfer){continue;}
                    record.Transfer=null;record.State=PayloadState.Unknown;
                }
            }
        }

        private void FailWaiters(Transfer transfer,string error,long now){
            foreach(Member member in transfer.Members){
                foreach(Record record in member.Waiters){
                    if(record.Transfer!=transfer){continue;}
                    record.Transfer=null;
                    this.MarkFailure(record,error,now);
                }
            }
        }

        private void MarkFailure(Record record,string error,long now){
            record.Attempts++;record.Error=error;record.State=PayloadState.Failed;
            double seconds=Math.Min(this.options.RetryMaximumSeconds,this.options.RetryInitialSeconds*Math.Pow(2.0,Math.Max(0,record.Attempts-1)));
            record.RetryAtTicks=now+this.Seconds(seconds);
            this.RaiseKeyFailed(record.Key,error);
        }

        private void AcceptMembers(Transfer transfer,PooledBuffer buffer,long now){
            foreach(Member member in transfer.Members){
                PooledBuffer slice=buffer.Slice((int)member.Offset,member.Length);
                try{
                    if(this.options.VerifyIntegrity&&this.ComputeId(slice,member.Id)!=member.Id){
                        this.stats.IntegrityFailures++;
                        foreach(Record record in member.Waiters){
                            if(record.Transfer!=transfer){continue;}
                            record.Transfer=null;this.MarkFailure(record,"content id mismatch",now);
                        }
                        continue;
                    }
                    using(this.diagnostics?.Measure(StreamingPhase.StorePut,default,member.Id,slice.Length)??default)this.store.Put(in member.Id,slice);
                    foreach(Record record in member.Waiters){
                        if(record.Transfer!=transfer){continue;}
                        record.Transfer=null;
                        if(record.WantedTick>=this.tick-this.options.CancelGraceTicks){
                            // ストアが受け取らなくても展開できるように、このレコードも参照を持つ。
                            record.Arrived?.Release();
                            record.Arrived=slice.Retain();
                            record.State=PayloadState.Pending;
                        }else{
                            record.State=PayloadState.Unknown;
                        }
                    }
                }finally{
                    slice.Release();
                }
            }
        }

        // ---- 展開 ----
        private void DecodeReady(FrameBudget budget,long now){
            using var trace=this.diagnostics?.Measure(StreamingPhase.DecodeReady)??default;
            // 取得が終わったばかりの(Arrived を持つ)レコードも、展開の対象にする。
            for(int i=0;i<this.wanted.Count;i++){
                Record record=this.wanted[i];
                if(record.Arrived!=null&&record.Transfer==null&&record.State==PayloadState.Pending&&!this.decodeQueue.Contains(record)){this.decodeQueue.Add(record);}
            }
            if(this.decodeQueue.Count==0){return;}
            this.decodeQueue.Sort(CompareByPriority);
            long start=this.clock.Ticks;
            double limitTicks=budget.CpuMilliseconds*this.clock.TicksPerSecond/1000.0;
            int decoded=0;
            for(int i=0;i<this.decodeQueue.Count;i++){
                Record record=this.decodeQueue[i];
                if(record.State!=PayloadState.Pending||record.Transfer!=null){continue;}
                if(decoded>0&&(decoded>=budget.MaximumDecodes||this.clock.Ticks-start>=limitTicks)){break;}
                PooledBuffer buffer=record.Arrived;
                bool owned=false;
                if(buffer==null){
                    int stored=this.TryGetStored(record,out buffer);
                    if(stored==0)continue;
                    if(stored==1){
                        // ストアから消えた: 最初から取り直す。
                        record.HasEntry=true;record.State=PayloadState.Unknown;
                        continue;
                    }
                    if(this.options.VerifyIntegrity&&this.store.RequiresVerification&&this.ComputeId(buffer,record.Entry.Id,record.Key)!=record.Entry.Id){
                        // 保存先で壊れた中身: 渡さずに捨て、取り直す(ネットワークから取った中身は新しく検証してから入る)。
                        this.stats.IntegrityFailures++;
                        buffer.Release();
                        this.store.Remove(in record.Entry.Id);
                        record.State=PayloadState.Unknown;
                        continue;
                    }
                    owned=true;
                }
                try{
                    if(!this.decoders.TryGetValue(record.Entry.Kind,out IPayloadDecoder decoder)){
                        this.FailTerminal(record,"no decoder for kind "+record.Entry.Kind);
                        continue;
                    }
                    long estimate=decoder.EstimateDecodedSize(buffer.Length);
                    if(this.options.DecodedMemoryBudget>0&&this.decodedBytes+estimate>this.options.DecodedMemoryBudget){
                        this.Evict(estimate);
                        if(this.decodedBytes+estimate>this.options.DecodedMemoryBudget){continue;}
                    }
                    IDecodedPayload payload;
                    try{
                        using var decodeTrace=this.diagnostics?.Measure(StreamingPhase.Decode,record.Key,record.Entry.Id,buffer.Length)??default;
                        payload=decoder.Decode(buffer.ReadOnlyMemory,in record.Key);
                    }catch(Exception error){
                        this.stats.DecodeFailures++;
                        this.FailTerminal(record,"decode failed: "+error.Message);
                        continue;
                    }
                    if(payload==null){
                        this.stats.DecodeFailures++;
                        this.FailTerminal(record,"decoder returned no payload");
                        continue;
                    }
                    var held=new RefPayload(this,payload);
                    this.decodedBytes+=held.Size;
                    record.Resident=held;record.State=PayloadState.Resident;record.Error=null;record.Attempts=0;
                    record.Arrived?.Release();record.Arrived=null;
                    decoded++;
                }finally{
                    if(owned){buffer.Release();}
                }
            }
        }

        private ContentId ComputeId(PooledBuffer buffer,ContentId expected,StreamKey key=default){
            using var trace=this.diagnostics?.Measure(StreamingPhase.Verify,key,expected,buffer.Length)??default;
            return ContentId.Compute(buffer.ReadOnlyMemory.Span);
        }
        private int TryGetStored(Record record,out PooledBuffer buffer){
            using var trace=this.diagnostics?.Measure(StreamingPhase.StoreGet,record.Key,record.Entry.Id)??default;
            if(this.store is IAsyncContentStore asyncStore){
                buffer=null;
                if(record.StoreRead==null){
                    if(asyncStore.PendingReads+this.transfers.Count>=this.concurrency)return 0;
                    record.StoreRead=asyncStore.BeginRead(in record.Entry.Id);
                }
                if(!record.StoreRead.IsDone)return 0;
                var request=record.StoreRead;record.StoreRead=null;
                if(request.IsSuccess)buffer=request.TakeResult();else request.Cancel();
                return buffer==null?1:2;
            }
            return this.store.TryGet(in record.Entry.Id,out buffer)?2:1;
        }

        private void FailTerminal(Record record,string error){
            record.Terminal=true;record.Error=error;record.State=PayloadState.Failed;
            record.Arrived?.Release();record.Arrived=null;
            this.RaiseKeyFailed(record.Key,error);
        }

        // ---- 追い出し・整理 ----
        private void Evict(){this.Evict(0);}

        /// <summary>展開済みの合計が予算(と、これから足す extra)を超えるあいだ、今フレーム欲しがられておらず lease も無いものを、触れたのが古い順に外す。</summary>
        private void Evict(long extra){
            using var trace=this.diagnostics?.Measure(StreamingPhase.Evict)??default;
            long budget=this.options.DecodedMemoryBudget;
            if(budget<=0||this.decodedBytes+extra<=budget){return;}
            var victims=new List<Record>();
            foreach(Record record in this.records.Values){
                if(record.State==PayloadState.Resident&&record.Resident!=null&&record.Resident.References==1&&record.WantedTick!=this.tick){victims.Add(record);}
            }
            victims.Sort((a,b)=>a.TouchedTick.CompareTo(b.TouchedTick));
            for(int i=0;i<victims.Count&&this.decodedBytes+extra>budget;i++){
                Record record=victims[i];
                RefPayload payload=record.Resident;record.Resident=null;
                record.State=PayloadState.Unknown;
                payload.Release();
                this.stats.Evictions++;
            }
        }

        private void Prune(){
            using var trace=this.diagnostics?.Measure(StreamingPhase.Prune)??default;
            long limit=this.tick-this.options.RecordRetentionTicks;
            List<StreamKey> remove=null;
            foreach(KeyValuePair<StreamKey,Record> pair in this.records){
                Record record=pair.Value;
                if(record.WantedTick>=limit||record.Resident!=null||record.Arrived!=null||record.Transfer!=null){continue;}
                // Pending でも、取得も展開も始まっていない(目録の答え待ちのまま関心から外れた)記録は消す。取得中・展開待ちは別の経路(取り消し・展開)が片付ける。
                if(record.State==PayloadState.Resident){continue;}
                (remove??=new List<StreamKey>()).Add(pair.Key);
            }
            if(remove==null){return;}
            for(int i=0;i<remove.Count;i++){
                // cache読込は結果の受取か取消でしか枠と予約を返さない。記録と一緒に捨てると枠が戻らず、全キーのcache読込が止まる。
                if(this.records.TryGetValue(remove[i],out Record record)){record.StoreRead?.Cancel();record.StoreRead=null;}
                this.records.Remove(remove[i]);
            }
        }

        private void Reset(Record record){
            record.Transfer=null;
            record.StoreRead?.Cancel();record.StoreRead=null;
            record.Arrived?.Release();record.Arrived=null;
            RefPayload payload=record.Resident;record.Resident=null;
            payload?.Release();
            record.State=PayloadState.Unknown;record.HasEntry=false;record.Attempts=0;record.Terminal=false;record.Error=null;
        }

        // ---- 通知 ----
        private void RaiseTransfer(in TransferInfo info){
            try{this.TransferFinished?.Invoke(info);}catch(Exception error){this.ReportInternalError(error);}
        }

        private void RaiseKeyFailed(in StreamKey key,string error){
            try{this.KeyFailed?.Invoke(key,error);}catch(Exception exception){this.ReportInternalError(exception);}
        }

        private void ReportDisposeError(Exception error){this.ReportInternalError(error);}

        private void ReportInternalError(Exception error){
            Action<Exception> handler=this.InternalError;
            if(handler==null){return;}
            try{handler(error);}catch{}
        }
    }
}
