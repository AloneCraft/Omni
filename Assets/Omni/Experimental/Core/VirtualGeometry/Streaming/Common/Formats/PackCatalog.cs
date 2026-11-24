using System;
using System.Collections.Generic;

namespace Omni.Streaming.Formats{
    /// <summary>
    /// pack(.otp)を引くカタログ。目録は遅延して読む: 先頭(ヘッダー+根の目録+付随情報)を1回取得し、キーを引くときに必要な葉のページだけを取得する。
    /// 答えられない間は Pending を返し、<see cref="Pump"/> が取得を進める。ページの取得に失敗したら再試行し、使い切ると一定時間 Unavailable を返す。
    /// 面・層・階層の範囲が合わないキーは Absent(この pack に無い)。目録の項目が無いキーも Absent(= 平坦などで親から導けるマス)。
    /// </summary>
    public sealed class PackCatalog:ICatalog{
        public enum InitState{NotStarted,Header,Root,Metadata,Ready,Failed}

        private sealed class PageSlot{
            public byte[] Data;
            public IByteRequest Request;
            public int Attempts;
            public long RetryAtTicks;
            public long FailedUntilTicks;
            public long LastUsed;
            public bool Wanted;
        }

        private readonly IByteSource source;
        private readonly BufferPool pool;
        private readonly int container;
        private readonly long knownLength;
        private readonly IClock clock;
        private readonly int maximumCachedPages;
        private readonly int maximumConcurrentFetches;
        private readonly int maximumAttempts;
        private readonly double retrySeconds;
        private readonly double failedCooldownSeconds;

        private InitState state=InitState.NotStarted;
        private IByteRequest initRequest;
        private PackHeader header;
        private List<PackRootEntry> root;
        private byte[] firstBlock;
        private int attempts;
        private long retryAt;
        private long initRetryAt;
        private bool initRetryable;
        private readonly Dictionary<int,PageSlot> pages=new Dictionary<int,PageSlot>();
        private long useCounter;

        public PackCatalog(IByteSource source,BufferPool pool,int container,long knownLength=-1,IClock clock=null,int maximumCachedPages=64,
            int maximumConcurrentFetches=4,int maximumAttempts=4,double retrySeconds=0.5,double failedCooldownSeconds=10.0){
            this.source=source??throw new ArgumentNullException(nameof(source));
            this.pool=pool??throw new ArgumentNullException(nameof(pool));
            this.container=container;this.knownLength=knownLength;this.clock=clock??SystemClock.Instance;
            this.maximumCachedPages=Math.Max(1,maximumCachedPages);this.maximumConcurrentFetches=Math.Max(1,maximumConcurrentFetches);
            this.maximumAttempts=Math.Max(1,maximumAttempts);this.retrySeconds=retrySeconds;this.failedCooldownSeconds=failedCooldownSeconds;
        }

        public InitState State=>this.state;
        public string Error{get;private set;}
        /// <summary>State が Ready のときだけ有効。</summary>
        public PackHeader Header=>this.header;
        public IReadOnlyDictionary<string,string> Metadata{get;private set;}
        public int CachedPages{get{int n=0;foreach(PageSlot slot in this.pages.Values){if(slot.Data!=null){n++;}}return n;}}
        public int PageFetches{get;private set;}

        public CatalogLookup Lookup(in StreamKey key,out CatalogEntry entry){
            entry=default;
            if(this.state==InitState.NotStarted){this.StartInit();}
            // 通信の失敗は、冷却の後にやり直す(ネットワークが戻れば復帰する)。形式の誤りは直らないので、やり直さない。
            if(this.state==InitState.Failed&&this.initRetryable&&this.clock.Ticks>=this.initRetryAt){this.StartInit();}
            if(this.state==InitState.Failed){return CatalogLookup.Unavailable;}
            if(this.state!=InitState.Ready){return CatalogLookup.Pending;}
            PackHeader h=this.header;
            if(key.Layer!=h.Layer){return CatalogLookup.Absent;}
            if(h.Face!=PackHeader.AnyFace&&key.Face!=h.Face){return CatalogLookup.Absent;}
            if(key.Level<h.MinLevel||key.Level>h.MaxLevel){return CatalogLookup.Absent;}
            ulong id=TileId.ToId(key.Level,key.X,key.Y);
            int index=PackDirectory.FindPage(this.root,id);
            if(index<0){return CatalogLookup.Absent;}
            if(!this.pages.TryGetValue(index,out PageSlot slot)){slot=new PageSlot();this.pages.Add(index,slot);}
            slot.Wanted=true;slot.LastUsed=++this.useCounter;
            if(slot.Data==null){
                if(slot.Attempts>=this.maximumAttempts){
                    if(this.clock.Ticks<slot.FailedUntilTicks){return CatalogLookup.Unavailable;}
                    slot.Attempts=0;
                }
                return CatalogLookup.Pending;
            }
            if(!PackDirectory.FindEntry(slot.Data,id,out PackEntry found)){return CatalogLookup.Absent;}
            entry=new CatalogEntry(found.Content,new ByteLocation(this.container,(long)(h.DataOffset+found.Offset),checked((int)found.Length)),found.Kind,found.Flags);
            return CatalogLookup.Found;
        }

        public void Pump(){
            if(this.state==InitState.NotStarted||this.state==InitState.Ready||this.state==InitState.Failed){
                if(this.state==InitState.Ready){this.PumpPages();}
                return;
            }
            this.PumpInit();
        }

        // ---- 初期化(ヘッダー → 根の目録 → 付随情報) ----
        private void StartInit(){
            this.state=InitState.Header;this.attempts=0;this.initRetryable=false;this.Error=null;
            this.BeginRange(0,this.knownLength>0?(int)Math.Min(this.knownLength,PackHeader.FirstBlockSize):PackHeader.Size);
        }

        private void BeginRange(long offset,int length){
            try{
                this.initRequest=this.source.Begin(new ByteLocation(this.container,offset,length),this.pool);
            }catch(Exception error){
                this.initRequest=CompletedByteRequest.Failure(error.Message);
            }
        }

        private void PumpInit(){
            if(this.initRequest==null){
                if(this.clock.Ticks<this.retryAt){return;}
                this.RestartCurrentStep();
                return;
            }
            if(!this.initRequest.IsDone){return;}
            IByteRequest request=this.initRequest;this.initRequest=null;
            if(!request.IsSuccess){this.FailInit(request.Error??"failed");return;}
            PooledBuffer buffer=request.TakeResult();
            try{
                this.Advance(buffer.ReadOnlyMemory.Span);
            }catch(PackFormatException error){
                this.state=InitState.Failed;this.Error=error.Message;this.initRetryable=false;
            }finally{
                buffer.Release();
            }
        }

        private void Advance(ReadOnlySpan<byte> data){
            switch(this.state){
                case InitState.Header:{
                    this.header=PackHeader.Parse(data);
                    long wantEnd=(long)(this.header.MetadataOffset+this.header.MetadataLength);
                    if(data.Length>=wantEnd&&wantEnd>=PackHeader.Size){
                        // 先頭の1回で、根の目録と付随情報まで届いた。
                        this.firstBlock=data.Slice(0,(int)wantEnd).ToArray();
                        this.Complete();
                    }else{
                        this.state=InitState.Root;this.attempts=0;
                        this.BeginRange((long)this.header.RootOffset,checked((int)this.header.RootLength));
                    }
                    break;
                }
                case InitState.Root:{
                    this.root=PackDirectory.ParseRoot(data,this.header.RootLength/PackRootEntry.Size);
                    this.state=InitState.Metadata;this.attempts=0;
                    if(this.header.MetadataLength==0){this.Metadata=new Dictionary<string,string>();this.state=InitState.Ready;}
                    else{this.BeginRange((long)this.header.MetadataOffset,checked((int)this.header.MetadataLength));}
                    break;
                }
                case InitState.Metadata:{
                    this.Metadata=PackDirectory.ParseMetadata(data);
                    this.state=InitState.Ready;
                    break;
                }
            }
        }

        private void Complete(){
            ReadOnlySpan<byte> block=this.firstBlock;
            this.root=PackDirectory.ParseRoot(block.Slice((int)this.header.RootOffset,(int)this.header.RootLength),this.header.RootLength/PackRootEntry.Size);
            this.Metadata=PackDirectory.ParseMetadata(block.Slice((int)this.header.MetadataOffset,(int)this.header.MetadataLength));
            this.firstBlock=null;
            this.state=InitState.Ready;
        }

        private void RestartCurrentStep(){
            switch(this.state){
                case InitState.Header:this.BeginRange(0,this.knownLength>0?(int)Math.Min(this.knownLength,PackHeader.FirstBlockSize):PackHeader.Size);break;
                case InitState.Root:this.BeginRange((long)this.header.RootOffset,checked((int)this.header.RootLength));break;
                case InitState.Metadata:this.BeginRange((long)this.header.MetadataOffset,checked((int)this.header.MetadataLength));break;
            }
        }

        private void FailInit(string error){
            this.attempts++;
            if(this.attempts>=this.maximumAttempts){
                this.state=InitState.Failed;this.Error=error;
                this.initRetryable=true;this.initRetryAt=this.clock.Ticks+(long)(this.failedCooldownSeconds*this.clock.TicksPerSecond);
                return;
            }
            this.retryAt=this.clock.Ticks+(long)(this.retrySeconds*Math.Pow(2.0,this.attempts-1)*this.clock.TicksPerSecond);
        }

        // ---- 葉のページ ----
        private void PumpPages(){
            int active=0;
            foreach(KeyValuePair<int,PageSlot> pair in this.pages){
                PageSlot slot=pair.Value;
                if(slot.Request==null){continue;}
                active++;
                if(!slot.Request.IsDone){continue;}
                IByteRequest request=slot.Request;slot.Request=null;active--;
                if(request.IsSuccess){
                    PooledBuffer buffer=request.TakeResult();
                    try{
                        PackRootEntry entry=this.root[pair.Key];
                        slot.Data=PackDirectory.DecodePage(buffer.ReadOnlyMemory.Span,in entry,this.header.DirectoriesDeflated);
                        slot.Attempts=0;
                    }catch(PackFormatException error){
                        this.PageFailed(slot,error.Message);
                    }finally{
                        buffer.Release();
                    }
                }else{
                    this.PageFailed(slot,request.Error??"failed");
                }
            }
            // 欲しいページの取得を、同時数の上限まで始める(最近引かれた順)。
            if(active<this.maximumConcurrentFetches){
                var needed=new List<KeyValuePair<int,PageSlot>>();
                foreach(KeyValuePair<int,PageSlot> pair in this.pages){
                    PageSlot slot=pair.Value;
                    if(slot.Wanted&&slot.Data==null&&slot.Request==null&&slot.Attempts<this.maximumAttempts&&this.clock.Ticks>=slot.RetryAtTicks){needed.Add(pair);}
                }
                needed.Sort((a,b)=>b.Value.LastUsed.CompareTo(a.Value.LastUsed));
                for(int i=0;i<needed.Count&&active<this.maximumConcurrentFetches;i++,active++){this.BeginPage(needed[i].Key,needed[i].Value);}
            }
            foreach(PageSlot slot in this.pages.Values){slot.Wanted=false;}
            this.TrimPages();
        }

        private void BeginPage(int index,PageSlot slot){
            PackRootEntry entry=this.root[index];
            var location=new ByteLocation(this.container,(long)(this.header.LeavesOffset+entry.PageOffset),checked((int)entry.PageLength));
            this.PageFetches++;
            try{slot.Request=this.source.Begin(in location,this.pool);}
            catch(Exception error){slot.Request=CompletedByteRequest.Failure(error.Message);}
        }

        private void PageFailed(PageSlot slot,string error){
            slot.Attempts++;
            slot.RetryAtTicks=this.clock.Ticks+(long)(this.retrySeconds*Math.Pow(2.0,slot.Attempts-1)*this.clock.TicksPerSecond);
            if(slot.Attempts>=this.maximumAttempts){slot.FailedUntilTicks=this.clock.Ticks+(long)(this.failedCooldownSeconds*this.clock.TicksPerSecond);}
            this.Error=error;
        }

        private void TrimPages(){
            int loaded=0;
            foreach(PageSlot slot in this.pages.Values){if(slot.Data!=null){loaded++;}}
            if(loaded<=this.maximumCachedPages){return;}
            var victims=new List<KeyValuePair<int,PageSlot>>();
            foreach(KeyValuePair<int,PageSlot> pair in this.pages){if(pair.Value.Data!=null){victims.Add(pair);}}
            victims.Sort((a,b)=>a.Value.LastUsed.CompareTo(b.Value.LastUsed));
            for(int i=0;i<victims.Count&&loaded>this.maximumCachedPages;i++,loaded--){victims[i].Value.Data=null;}
        }
    }

    /// <summary>
    /// 面ごとに分けた pack(層×面で1ファイル)を、キーの層と面で引き分ける。登録の無い(層, 面)は Unavailable(取得手段が無い)。
    /// 面を指定しない pack(<see cref="PackHeader.AnyFace"/>)は、face に −1 で登録する。
    /// </summary>
    public sealed class PackSetCatalog:ICatalog{
        private readonly Dictionary<(uint layer,int face),ICatalog> catalogs=new Dictionary<(uint,int),ICatalog>();

        public void Add(uint layer,int face,ICatalog catalog){
            if(catalog==null){throw new ArgumentNullException(nameof(catalog));}
            this.catalogs[(layer,face)]=catalog;
        }

        public CatalogLookup Lookup(in StreamKey key,out CatalogEntry entry){
            if(this.catalogs.TryGetValue((key.Layer,key.Face),out ICatalog catalog)||this.catalogs.TryGetValue((key.Layer,-1),out catalog)){
                return catalog.Lookup(in key,out entry);
            }
            entry=default;
            return CatalogLookup.Unavailable;
        }

        public void Pump(){
            foreach(ICatalog catalog in this.catalogs.Values){catalog.Pump();}
        }
    }
}
