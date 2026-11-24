using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>M4の独立予算。上限を実行時に自動拡大しない。</summary>
    [Serializable]
    public sealed class VirtualGeometryStreamingSettings{
        [Tooltip("GPUに置くgeometryの上限(byte)。同じassetを使うinstance間で共有します。")] public long GpuGeometryBudgetBytes=64L*1024*1024;
        [Tooltip("読み込んだpageをCPU側に保持する上限(byte)。")] public long CpuCacheBudgetBytes=64L*1024*1024;
        [Tooltip("同時に読み込むpage数。")] public int IoConcurrency=2;
        [Tooltip("1 frameにGPUへ転送する量の上限(byte)。")] public int TransferBytesPerFrame=1024*1024;
        [Tooltip("読み込み待ちの要求の上限。")] public int RequestQueueCapacity=256;
        [Tooltip("要求されなくなったpageの読み込みを取り消すまでのframe数。")] public int RequestTimeoutFrames=120;
        public int IoDelayMilliseconds;
        public VirtualGeometryStreamingSettings Clone(){return (VirtualGeometryStreamingSettings)this.MemberwiseClone();}
    }

    public enum VirtualGeometryPageState{Missing,Queued,Loading,Cached,Uploading,Resident,Retiring,Failed,Cancelled}

    /// <summary>geometry予算とmetadataを区別したM4実測値。</summary>
    public sealed class VirtualGeometryStreamingStatistics{
        public long GpuAllocatedBytes;public long GpuResidentBytes;public long PeakGpuResidentBytes;public long GpuMetadataBytes;
        public long CpuBytes;public long PeakCpuBytes;public long CpuMetadataBytes;public long IoBytes;
        public long Requests;public long ReRequests;public long Deduplicated;public long Misses;public long QueueOverflow;public long Evictions;public long Cancellations;
        public long QualityTargetMisses;public long UnsafeSlotReuses;public long CompletedSubmission;public long LastRetirementSubmission;public long LastReuseRetirementSubmission;public long LastReuseCompletedSubmission;public int LastReuseGeneration;
        public int Queued;public int Loading;public int Uploading;public int Resident;public int Failed;
        /// <summary>読み込み済みで GPU の置き場を待つ page の数と、GPU が使い終わるのを待って退避中の page の数(どこで詰まっているかを見る、診断用)。</summary>
        public int Cached;public int Retiring;
        public int TransferBytesThisFrame;public int PeakTransferBytesPerFrame;public int PeakIoConcurrency;
        public string LastError;
    }

    public interface IVirtualGeometryPageStore{
        Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken token);
    }

    /// <summary>
    /// ストアが、payload の頂点配列を持ち主の数で数え、全員が手放したら使い回す(任意)。
    /// 持ち主は、streaming controller の控え(<see cref="VirtualGeometryPagePayload"/>)と、GPU pool の CPU 側の控え。
    /// <see cref="Retain"/> / <see cref="Release"/> は持ち主ごとに 1 回ずつ。ストアが知らない配列は無視する。main thread から呼ぶ。
    /// </summary>
    public interface IVirtualGeometryVertexRecycler{
        void Retain(VirtualGeometryPackedVertex[] vertices);
        void Release(VirtualGeometryPackedVertex[] vertices);
    }

    /// <summary>
    /// 実GPU転送とstate-machine試験の境界。公開前のpartial slotは描画対象にしない。
    /// slotはpageが使う連続slotの先頭。offsetはそこからの頂点・添字の位置で、pageの全体が連続した範囲に入る。
    /// </summary>
    public interface IVirtualGeometryPageUploader{
        void UploadVertices(int slot,int offset,VirtualGeometryPackedVertex[] vertices,int sourceOffset,int count);
        void UploadIndices(int slot,int offset,uint[] indices,int sourceOffset,int count);
        /// <summary>GPU に置く index の 1 つの大きさ(byte)。16 bit に詰めるなら 2。転送の予算の数え方に使う。</summary>
        int IndexBytes=>4;
        /// <summary>index を分けて転送するときの、1 回の個数の単位。16 bit に詰めるなら 2(最後の 1 回を除く)。</summary>
        int IndexUploadAlignment=>1;
        /// <summary>符号化した page(<see cref="VirtualGeometryPagePayload.Words"/>)の語を、slot の先頭からの語の位置 offset へ置く。符号化したまま持つ pool だけ。</summary>
        void UploadWords(int slot,int offset,uint[] words,int sourceOffset,int count)=>throw new NotSupportedException();
        void Publish(int page,int slot,int generation);
        void Invalidate(int page);
    }

    /// <summary>指定offset/sizeだけを非同期FileStreamで読む。遅延注入は検証用。</summary>
    public sealed class VirtualGeometryFilePageStore:IVirtualGeometryPageStore{
        private readonly string path;private readonly VirtualGeometryStreamMetadata metadata;private readonly int delayMilliseconds;
        private long bytesRead;
        public long BytesRead=>Interlocked.Read(ref this.bytesRead);
        public VirtualGeometryFilePageStore(string path,VirtualGeometryStreamMetadata metadata,int delayMilliseconds=0){
            this.path=path;this.metadata=metadata;this.delayMilliseconds=Math.Max(0,delayMilliseconds);
        }
        public async Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken token){
            if(page<0||page>=this.metadata.Pages.Length){throw new InvalidDataException("Requested page is outside metadata.");}
            var descriptor=this.metadata.Pages[page];
            if(this.delayMilliseconds>0){await Task.Delay(this.delayMilliseconds,token).ConfigureAwait(false);}
            byte[] bytes=new byte[descriptor.ByteCount];
            using(var stream=new FileStream(this.path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.Asynchronous|FileOptions.SequentialScan)){
                if(descriptor.Offset<0||descriptor.Offset>stream.Length-descriptor.ByteCount){throw new EndOfStreamException("Requested page range is missing.");}
                stream.Seek(descriptor.Offset,SeekOrigin.Begin);int read=0;
                while(read<bytes.Length){
                    int count=await stream.ReadAsync(bytes,read,bytes.Length-read,token).ConfigureAwait(false);
                    if(count==0){throw new EndOfStreamException("Requested geometry page is truncated.");}
                    read+=count;Interlocked.Add(ref this.bytesRead,count);
                }
            }
            token.ThrowIfCancellationRequested();
            return VirtualGeometryStreamCodec.DecodePayload(bytes,descriptor,this.metadata);
        }
    }

    /// <summary>
    /// 小容量要求queue、実async I/O、CPU cache、chunk転送、GPU完了後のslot再利用を管理する。
    /// GPU poolはslot(metadataの割り当て単位)に区切り、pageは自分の大きさに要る数だけ連続したslotを使う。root(page 0)は先頭のslotに置く。
    /// </summary>
    public sealed class VirtualGeometryStreamingController:IDisposable{
        /// <summary>page を CPU で読む間に持つ byte 数の見積り(読んだ bytes と、復号した頂点・index)。</summary>
        internal static long ReservationBytes(VirtualGeometryPageDescriptor descriptor)=>descriptor.ByteCount+descriptor.DecodedBytes;
        private sealed class Entry{
            // 状態の変更は controller の索引(状態ごとの件数と集合)へ反映する。pageごとの全走査をなくし、毎frameの費用を、作業のあるpageの数に比例させる。
            public VirtualGeometryStreamingController Owner;public int Index;
            private VirtualGeometryPageState state;
            public VirtualGeometryPageState State{
                get=>this.state;
                set{if(this.state==value){return;}VirtualGeometryPageState previous=this.state;this.state=value;this.Owner?.OnStateChanged(this,previous,value);}
            }
            public float Priority;public long LastRequested;public int Slot=-1;public int SlotCount;
            public bool Retiring;public long RetireAfter;public int Generation;
            public long PriorityWindow=-1;public float CurrentPriority;public float PreviousPriority;
            public VirtualGeometryPagePayload Payload;public Task<VirtualGeometryPagePayload> Task;public CancellationTokenSource Cancellation;
            public int VerticesUploaded;public int IndicesUploaded;public bool CancellationRequested;public bool Wanted;public bool EverResident;
        }
        private readonly VirtualGeometryStreamMetadata metadata;private readonly VirtualGeometryStreamingSettings settings;
        // 最初から常駐させて退避しないpage。root(page 0)と、rootからProxyと同じ段までの単一子の段のpage。
        // 読込直後の専用描画をProxyと同じ形にし、Proxy→より粗いrootへの切替による見た目の後退を防ぐ。
        private readonly bool[] pinned;
        private readonly IVirtualGeometryPageStore store;private readonly Entry[] entries;
        // 状態ごとの件数と、作業のあるpageの集合(Tickが進める対象)。OnStateChanged が保つ。
        private readonly int[] stateCounts=new int[Enum.GetValues(typeof(VirtualGeometryPageState)).Length];
        private readonly HashSet<int> queuedPages=new HashSet<int>();
        // 列が満杯のときの「一番優先度の低い待ち」の控え(要求のたびに列の全部を見ないため。止まった地上で 1 フレーム約 340 回、
        // 1 回 1,024 件を見ていた。2026-11-22)。同じ frame の中では、待ちの優先度は上がるだけ(ObservePriority は窓の最大値)なので、
        // 控えた page が待ちのままで優先度も変わらず、列に新しく入った page も無ければ、一番低いままである。
        private int cachedWorst=-1;private long cachedWorstFrame=-1;private float cachedWorstPriority;private int cachedWorstVersion;private int queueVersion;
        private readonly HashSet<int> loadingPages=new HashSet<int>();
        private readonly HashSet<int> uploadCandidatePages=new HashSet<int>();
        private readonly HashSet<int> retiringPages=new HashSet<int>();
        private readonly HashSet<int> payloadPages=new HashSet<int>();
        private readonly HashSet<int> pinnedActionablePages=new HashSet<int>();
        private int pinnedNotResident;private long residentBytes;
        private int[] pinnedPageList=Array.Empty<int>();
        private readonly List<int> scratch=new List<int>();
        // slotごとに使っているpage(-1は空き)と、最後に退避したpageのGPU完了待ちsubmission(再利用の安全確認に使う)。
        private int[] slotPages;private long[] slotRetireAfter;
        private readonly int[] pageSlots;private readonly int rootSlots;private int generation;
        private long transferFrame=-1;private bool disposed;
        public VirtualGeometryStreamingStatistics Statistics{get;}=new VirtualGeometryStreamingStatistics();
        // Tick の中の内訳(2026-11-21、降りる区間で描画器の Update の自分の時間が約 9 ms あり、どこが重いかを分けるため)
        private static readonly Unity.Profiling.ProfilerMarker PollMarker=new Unity.Profiling.ProfilerMarker("VG.Stream.PollIo");
        private static readonly Unity.Profiling.ProfilerMarker StartIoMarker=new Unity.Profiling.ProfilerMarker("VG.Stream.StartIo");
        private static readonly Unity.Profiling.ProfilerMarker EvictMarker=new Unity.Profiling.ProfilerMarker("VG.Stream.Evict");
        private static readonly Unity.Profiling.ProfilerMarker UploadMarker=new Unity.Profiling.ProfilerMarker("VG.Stream.Upload");
        private static readonly Unity.Profiling.ProfilerMarker PublishMarker=new Unity.Profiling.ProfilerMarker("VG.Stream.Publish");
        public int SlotCount=>this.slotPages.Length;
        /// <summary>縮小の途中は、縮小の後に残る slot の数。新しい page は、この範囲だけに置く。</summary>
        public int UsableSlotCount=>this.shrinkTarget>=0?this.shrinkTarget:this.slotPages.Length;
        private int shrinkTarget=-1;
        /// <summary>縮小が終わって slot が減った frame の通知(pool の buffer を小さくする側が使う)。減った後の slot の数。</summary>
        public event Action<int> Shrunk;
        /// <summary>読み込み済みで要求されているのに、置く slot を得られず待っている page の数(pool が足りない、または連続した空きが無い)。</summary>
        public int PagesWaitingForSlots{
            get{
                int waiting=0;
                foreach(int page in this.uploadCandidatePages){
                    Entry entry=this.entries[page];
                    if(entry.State==VirtualGeometryPageState.Cached&&entry.Wanted&&entry.Slot<0&&entry.Payload!=null){waiting++;}
                }
                return waiting;
            }
        }
        /// <summary>この asset の全 page を同時に置くのに要る slot 数(これ以上には増やさない)。</summary>
        public int MaximumSlotCount=>(int)Math.Min(int.MaxValue,this.metadata.TotalPageSlots);
        /// <summary>縮小の途中か。</summary>
        public bool IsShrinking=>this.shrinkTarget>=0;
        /// <summary>空いている slot の数(退避中の slot は含めない)。</summary>
        public int FreeSlotCount{get{int free=0;for(int s=0;s<this.slotPages.Length;s++){if(this.slotPages[s]<0){free++;}}return free;}}
        /// <summary>root と固定 page を置いたまま、これ以上小さくできない slot の数(固定 page の最も後ろの slot の次)。</summary>
        public int MinimumSlotCount{
            get{
                int end=this.rootSlots;
                for(int page=0;page<this.entries.Length;page++){
                    Entry entry=this.entries[page];
                    if(this.pinned[page]&&entry.Slot>=0){end=Math.Max(end,entry.Slot+entry.SlotCount);}
                }
                return end;
            }
        }

        /// <summary>
        /// slot を extra 個増やす(pool の buffer を大きくした後に呼ぶ。増えた slot は空き)。pool が全 page を同時に置ける数(<see cref="VirtualGeometryStreamMetadata.TotalPageSlots"/>)以上には増やさず、増えた数を返す。
        /// 縮小の途中は増やさない(0)。
        /// </summary>
        public int Grow(int extra){
            if(this.disposed||extra<=0||this.shrinkTarget>=0){return 0;}
            long limit=this.metadata.TotalPageSlots;
            int added=(int)Math.Max(0,Math.Min(extra,limit-this.slotPages.Length));
            if(added==0){return 0;}
            int count=this.slotPages.Length+added;
            Array.Resize(ref this.slotPages,count);Array.Resize(ref this.slotRetireAfter,count);
            for(int s=count-added;s<count;s++){this.slotPages[s]=-1;this.slotRetireAfter[s]=0;}
            this.Statistics.GpuAllocatedBytes=(long)count*this.metadata.SlotGeometryBytes;
            this.needsTick=true;
            return added;
        }

        /// <summary>
        /// slot を target 個まで減らし始める。target の後ろの slot にある page は退避(常駐のもの)または返却(転送前のもの)し、全部空いて GPU が使い終えたら <see cref="Shrunk"/> を呼んで減らす。
        /// 固定 page が target の後ろにあるときは始めない(false)。
        /// </summary>
        public bool BeginShrink(int target){
            if(this.disposed||this.shrinkTarget>=0||target>=this.slotPages.Length||target<this.MinimumSlotCount){return false;}
            this.shrinkTarget=target;this.needsTick=true;
            return true;
        }

        // 縮小の途中に、target の後ろの slot の page を空ける。空いて GPU が使い終えたら減らす。
        private void ContinueShrink(long lastSubmitted,long completedSubmission,IVirtualGeometryPageUploader uploader){
            int target=this.shrinkTarget;
            if(target<0){return;}
            bool empty=true;
            for(int s=target;s<this.slotPages.Length;s++){
                int occupant=this.slotPages[s];
                if(occupant<0){
                    if(this.slotRetireAfter[s]>completedSubmission){empty=false;}
                    continue;
                }
                empty=false;
                Entry entry=this.entries[occupant];
                if(entry.Retiring){continue;}
                if(entry.State==VirtualGeometryPageState.Resident){
                    uploader.Invalidate(occupant);
                    entry.State=VirtualGeometryPageState.Retiring;entry.Wanted=false;entry.Retiring=true;entry.RetireAfter=lastSubmitted+1;
                    this.Statistics.LastRetirementSubmission=entry.RetireAfter;this.Statistics.Evictions++;
                }else if(entry.State==VirtualGeometryPageState.Uploading||entry.State==VirtualGeometryPageState.Cached){
                    // 公開前の slot はどの draw も参照しないので、すぐ返せる。payload は残し、別の slot へ置き直す。
                    if(entry.Slot>=0){this.FreeSlots(entry);}
                    entry.VerticesUploaded=0;entry.IndicesUploaded=0;
                    if(entry.State==VirtualGeometryPageState.Uploading){entry.State=VirtualGeometryPageState.Cached;}
                }
            }
            if(!empty){return;}
            Array.Resize(ref this.slotPages,target);Array.Resize(ref this.slotRetireAfter,target);
            this.shrinkTarget=-1;
            this.Statistics.GpuAllocatedBytes=(long)target*this.metadata.SlotGeometryBytes;
            this.Shrunk?.Invoke(target);
        }
        /// <summary>root と、Proxyと同じ段までの常駐pageがすべてGPUへ公開済みか。専用描画への切替条件。</summary>
        // 全部品×cameraで毎frame何度も読まれるため、状態が変わるとき(RefreshStatistics)に求めた値を返す。
        public bool RootReady=>this.rootReady;
        private bool rootReady;
        // 読込・転送・退避・要求し直しなど、Tickで進める作業が残っているか。無ければTickは何もしないので、全pageの走査を省く。RefreshStatisticsが更新する。
        private bool needsTick=true;
        /// <summary>
        /// 全pageがGPUへ公開済みか。そうなると新しい要求も退避も起きないため、GPU feedbackのreadbackを描画ごとに発行する必要がない。
        /// 予算がpage全体より小さい間は常にfalse。値はTickごとに更新される統計から取る。
        /// </summary>
        public bool IsFullyResident=>this.entries.Length>0&&this.Statistics.Resident==this.entries.Length;
        public bool IsPinned(int page)=>page>=0&&page<this.pinned.Length&&this.pinned[page];
        public VirtualGeometryPageState GetState(int page)=>this.entries[page].State;

        public VirtualGeometryStreamingController(VirtualGeometryStreamMetadata metadata,VirtualGeometryStreamingSettings settings,IVirtualGeometryPageStore store){
            this.metadata=metadata??throw new ArgumentNullException(nameof(metadata));
            this.settings=settings?.Clone()??throw new ArgumentNullException(nameof(settings));this.store=store??throw new ArgumentNullException(nameof(store));
            if(settings.GpuGeometryBudgetBytes<(long)metadata.PageSlots(0)*metadata.SlotGeometryBytes||settings.CpuCacheBudgetBytes<ReservationBytes(metadata.Pages[0])||
                settings.IoConcurrency<1||settings.TransferBytesPerFrame<32||settings.RequestQueueCapacity<1||settings.RequestTimeoutFrames<1){
                throw new InvalidOperationException("Streaming budgets cannot hold the pinned root, minimum slot, or transfer element.");
            }
            int slotCount=SlotCountFor(metadata,settings);
            this.slotPages=new int[slotCount];this.slotRetireAfter=new long[slotCount];
            for(int i=0;i<slotCount;i++){this.slotPages[i]=-1;}
            this.pageSlots=new int[metadata.Pages.Length];
            for(int page=0;page<this.pageSlots.Length;page++){this.pageSlots[page]=metadata.PageSlots(page);}
            this.rootSlots=this.pageSlots[0];
            this.entries=new Entry[metadata.Pages.Length];for(int i=0;i<this.entries.Length;i++){this.entries[i]=new Entry{Owner=this,Index=i};}
            this.stateCounts[(int)VirtualGeometryPageState.Missing]=this.entries.Length;
            this.Statistics.GpuAllocatedBytes=(long)slotCount*metadata.SlotGeometryBytes;
            this.Statistics.CpuMetadataBytes=metadata.MetadataBytes;
            this.pinned=SelectPinnedPages(metadata,slotCount);
            var pinnedList=new List<int>();
            for(int page=0;page<this.entries.Length;page++){
                if(this.pinned[page]){pinnedList.Add(page);this.pinnedActionablePages.Add(page);this.pinnedNotResident++;}
            }
            this.pinnedPageList=pinnedList.ToArray();
            foreach(int page in this.pinnedPageList){this.Request(page,float.MaxValue,0);}
        }

        private void OnStateChanged(Entry entry,VirtualGeometryPageState from,VirtualGeometryPageState to){
            int page=entry.Index;
            this.stateCounts[(int)from]--;this.stateCounts[(int)to]++;
            switch(from){
                case VirtualGeometryPageState.Queued:this.queuedPages.Remove(page);break;
                case VirtualGeometryPageState.Loading:this.loadingPages.Remove(page);break;
                case VirtualGeometryPageState.Cached:
                case VirtualGeometryPageState.Uploading:this.uploadCandidatePages.Remove(page);break;
                case VirtualGeometryPageState.Retiring:this.retiringPages.Remove(page);break;
                case VirtualGeometryPageState.Resident:this.residentBytes-=this.metadata.Pages[page].DecodedBytes;break;
            }
            switch(to){
                case VirtualGeometryPageState.Queued:this.queuedPages.Add(page);this.queueVersion++;break;
                case VirtualGeometryPageState.Loading:this.loadingPages.Add(page);break;
                case VirtualGeometryPageState.Cached:
                case VirtualGeometryPageState.Uploading:this.uploadCandidatePages.Add(page);break;
                case VirtualGeometryPageState.Retiring:this.retiringPages.Add(page);break;
                case VirtualGeometryPageState.Resident:this.residentBytes+=this.metadata.Pages[page].DecodedBytes;break;
            }
            if(this.pinned!=null&&this.pinned[page]){
                if(from==VirtualGeometryPageState.Resident){this.pinnedNotResident++;}
                if(to==VirtualGeometryPageState.Resident){this.pinnedNotResident--;}
                if(to==VirtualGeometryPageState.Missing||to==VirtualGeometryPageState.Cancelled){this.pinnedActionablePages.Add(page);}else{this.pinnedActionablePages.Remove(page);}
            }
        }

        /// <summary>予算から確保するslot数。全pageを同時に置ける数より多くは確保しない。</summary>
        public static int SlotCountFor(VirtualGeometryStreamMetadata metadata,VirtualGeometryStreamingSettings settings){
            if(metadata==null){throw new ArgumentNullException(nameof(metadata));}
            if(settings==null){throw new ArgumentNullException(nameof(settings));}
            return (int)Math.Min(metadata.TotalPageSlots,settings.GpuGeometryBudgetBytes/metadata.SlotGeometryBytes);
        }

        /// <summary>1 nodeを細分化するのに要るslot数の最大。細分化には全ての子のpageが要るため、子のpageのslot数の和で数える。</summary>
        public static int RefinementReserveSlots(VirtualGeometryStreamMetadata metadata){
            if(metadata==null){throw new ArgumentNullException(nameof(metadata));}
            int reserve=1;
            foreach(VirtualGeometryHierarchyNode node in metadata.Nodes){
                int slots=0;
                for(uint child=0;child<node.ChildCount;child++){slots+=metadata.PageSlots((int)metadata.Nodes[metadata.GroupLinks[node.FirstChild+child]].PageId);}
                reserve=Math.Max(reserve,slots);
            }
            return reserve;
        }

        /// <summary>
        /// 起動時から常駐させ退避しないpage。rootのpageと、rootの入力を出力するgroup(1段下)のpage。
        /// 固定pageだけで予算を埋めると詳細を読めず粗いまま止まるため、1 nodeを細分化するのに要るslotを空け、入る分だけrootに近い段から固定する。
        /// </summary>
        public static bool[] SelectPinnedPages(VirtualGeometryStreamMetadata metadata,int slotCount){
            if(metadata==null){throw new ArgumentNullException(nameof(metadata));}
            var pinned=new bool[metadata.Pages.Length];pinned[0]=true;
            int available=Math.Max(0,slotCount-metadata.PageSlots(0)-RefinementReserveSlots(metadata));
            foreach(uint root in metadata.Roots){
                if(root==uint.MaxValue){continue;}
                VirtualGeometryHierarchyNode top=metadata.Nodes[root];
                for(uint i=0;i<top.ChildCount;i++){
                    int page=(int)metadata.Nodes[metadata.GroupLinks[top.FirstChild+i]].PageId;
                    if(pinned[page]){continue;}
                    int cost=metadata.PageSlots(page);
                    if(cost>available){break;}
                    pinned[page]=true;available-=cost;
                }
            }
            return pinned;
        }

        public void Request(int page,float priority,long frame){
            if(this.disposed||page<0||page>=this.entries.Length){return;}
            this.Statistics.Requests++;Entry entry=this.entries[page];
            if(entry.EverResident&&!entry.Wanted){this.Statistics.ReRequests++;}
            entry.Wanted=true;
            // 読み込み済みで未要求だったpage(Cached)が要求されると転送が始まる。状態が変わらないまま戻る経路もあるため、次のTickを必ず走らせる。
            this.needsTick=true;
            if(!float.IsFinite(priority)||priority<0){priority=0;}
            if(this.pinned[page]){priority=float.MaxValue;}
            ObservePriority(entry,priority,frame);
            if(entry.State!=VirtualGeometryPageState.Missing&&entry.State!=VirtualGeometryPageState.Cancelled){
                this.Statistics.Deduplicated++;return;
            }
            this.Statistics.Misses++;
            int queued=this.queuedPages.Count;int worst=-1;
            if(queued>=this.settings.RequestQueueCapacity){
                if(this.cachedWorst>=0&&this.cachedWorstFrame==frame&&this.cachedWorstVersion==this.queueVersion&&
                   this.entries[this.cachedWorst].State==VirtualGeometryPageState.Queued&&this.entries[this.cachedWorst].Priority==this.cachedWorstPriority){
                    worst=this.cachedWorst;
                }else{
                    foreach(int i in this.queuedPages){
                        if(this.pinned[i]){continue;}
                        if(worst<0||this.entries[i].Priority<this.entries[worst].Priority||(this.entries[i].Priority==this.entries[worst].Priority&&i<worst)){worst=i;}
                    }
                    this.cachedWorst=worst;this.cachedWorstFrame=frame;this.cachedWorstVersion=this.queueVersion;
                    this.cachedWorstPriority=worst>=0?this.entries[worst].Priority:0;
                }
            }
            if(queued>=this.settings.RequestQueueCapacity){
                this.Statistics.QueueOverflow++;
                if(worst<0||this.entries[worst].Priority>=priority){return;}
                this.entries[worst].State=VirtualGeometryPageState.Missing;
            }
            entry.State=VirtualGeometryPageState.Queued;this.RefreshStatistics();
        }

        public void Touch(int page,float priority,long frame){
            if(this.disposed||page<0||page>=this.entries.Length){return;}
            Entry entry=this.entries[page];
            if(!float.IsFinite(priority)||priority<0){priority=0;}
            if(this.pinned[page]){priority=float.MaxValue;}
            ObservePriority(entry,priority,frame);
        }

        // feedbackはinstance×cameraごとに別のframeで非同期に届く。
        // 1件ごとに上書きすると、同じpageを使う別cameraの高い優先度が消え、利用中pageの退避と再要求が振動する。
        // InUseFrames幅の窓ごとに最大値を取り、直前の窓も含めた最大値を優先度とする。
        private static void ObservePriority(Entry entry,float priority,long frame){
            long window=frame/InUseFrames;
            if(window>entry.PriorityWindow){
                if(window==entry.PriorityWindow+1){entry.PreviousPriority=entry.CurrentPriority;}else{entry.PreviousPriority=0;}
                entry.CurrentPriority=priority;entry.PriorityWindow=window;
            }else if(window==entry.PriorityWindow){
                entry.CurrentPriority=Math.Max(entry.CurrentPriority,priority);
            }else if(window==entry.PriorityWindow-1){
                entry.PreviousPriority=Math.Max(entry.PreviousPriority,priority);
            }
            entry.Priority=Math.Max(entry.CurrentPriority,entry.PreviousPriority);
            entry.LastRequested=Math.Max(entry.LastRequested,frame);
        }

        public void Cancel(int page){
            if(this.disposed||page<0||page>=this.entries.Length||this.pinned[page]){return;}
            Entry entry=this.entries[page];entry.Wanted=false;
            if(entry.State==VirtualGeometryPageState.Loading&&!entry.CancellationRequested){
                entry.CancellationRequested=true;entry.Cancellation.Cancel();this.Statistics.Cancellations++;
            }else if(entry.State==VirtualGeometryPageState.Queued||entry.State==VirtualGeometryPageState.Cached||entry.State==VirtualGeometryPageState.Uploading){
                // 未公開slotはどのdrawも参照しないため、取消時に直ちに返却できる。
                if(entry.Slot>=0){this.FreeSlots(entry);}
                if(entry.Payload!=null){this.Statistics.CpuBytes-=entry.Payload.ByteCount;this.DropPayload(entry);this.payloadPages.Remove(entry.Index);}
                entry.State=VirtualGeometryPageState.Cancelled;this.Statistics.Cancellations++;
            }
            this.RefreshStatistics();
        }

        public void RetryFailures(){
            if(this.stateCounts[(int)VirtualGeometryPageState.Failed]>0){
                foreach(Entry entry in this.entries){if(entry.State==VirtualGeometryPageState.Failed){entry.State=VirtualGeometryPageState.Missing;}}
            }
            this.RefreshStatistics();
        }

        public void Tick(long frame,long lastSubmitted,long completedSubmission,IVirtualGeometryPageUploader uploader){
            if(this.disposed){return;}
            if(this.transferFrame!=frame){this.transferFrame=frame;this.Statistics.TransferBytesThisFrame=0;}            this.Statistics.CompletedSubmission=completedSubmission;
            if(!this.needsTick){return;}
            // 固定pageはGPU feedbackを待たずに要求し直す。専用描画はそれらの常駐後に始まるため、feedbackだけに頼ると要求queueが溢れたときに永久にProxyのままになる。
            if(this.pinnedActionablePages.Count>0){
                this.scratch.Clear();this.scratch.AddRange(this.pinnedActionablePages);
                foreach(int page in this.scratch){
                    VirtualGeometryPageState state=this.entries[page].State;
                    if(state==VirtualGeometryPageState.Missing||state==VirtualGeometryPageState.Cancelled){this.Request(page,float.MaxValue,frame);}
                }
            }
            this.scratch.Clear();this.scratch.AddRange(this.queuedPages);this.scratch.AddRange(this.uploadCandidatePages);
            foreach(int page in this.scratch){
                if(page==0){continue;}
                Entry entry=this.entries[page];
                if(entry.Wanted&&frame-entry.LastRequested>this.settings.RequestTimeoutFrames&&
                    (entry.State==VirtualGeometryPageState.Queued||entry.State==VirtualGeometryPageState.Cached||entry.State==VirtualGeometryPageState.Uploading)){this.Cancel(page);}
            }
            using(PollMarker.Auto()){this.PollIo(frame);}
            if(this.retiringPages.Count>0){
                this.scratch.Clear();this.scratch.AddRange(this.retiringPages);
                foreach(int page in this.scratch){
                    if(page==0){continue;}
                    Entry old=this.entries[page];
                    if(!old.Retiring||completedSubmission<old.RetireAfter){continue;}
                    for(int s=old.Slot;s<old.Slot+old.SlotCount;s++){this.slotRetireAfter[s]=old.RetireAfter;}
                    this.FreeSlots(old);old.Retiring=false;
                    if(old.Payload!=null){old.State=VirtualGeometryPageState.Cached;}else{old.State=VirtualGeometryPageState.Missing;}
                }
            }
            this.ContinueShrink(lastSubmitted,completedSubmission,uploader);
            using(StartIoMarker.Auto()){this.StartIo(frame);}
            for(int iteration=0;iteration<this.entries.Length;iteration++){
                int page=this.FindUploadCandidate(frame);
                if(page<0){break;}
                Entry entry=this.entries[page];
                if(entry.Slot<0){
                    // 予算の全slotを使っても置けないpageは読めない。CPU予算を超えるpageと同じく失敗として報告する。
                    if(page!=0&&this.pageSlots[page]>this.slotPages.Length-this.rootSlots){
                        this.Statistics.CpuBytes-=entry.Payload.ByteCount;this.DropPayload(entry);this.payloadPages.Remove(page);entry.State=VirtualGeometryPageState.Failed;
                        this.Statistics.LastError="Page requires more GPU geometry slots than configured.";continue;
                    }
                    int slot=this.FindFreeSlots(page);
                    if(slot<0){using(EvictMarker.Auto()){this.BeginEviction(page,this.EvictionDemand(page,frame),frame,lastSubmitted,uploader);}break;}
                    long retired=0;
                    for(int s=slot;s<slot+this.pageSlots[page];s++){retired=Math.Max(retired,this.slotRetireAfter[s]);}
                    if(retired>0){
                        this.Statistics.LastReuseRetirementSubmission=retired;this.Statistics.LastReuseCompletedSubmission=completedSubmission;
                        if(completedSubmission<retired){this.Statistics.UnsafeSlotReuses++;throw new InvalidOperationException("GPU completion has not reached slot retirement.");}
                    }
                    for(int s=slot;s<slot+this.pageSlots[page];s++){this.slotPages[s]=page;}
                    entry.Slot=slot;entry.SlotCount=this.pageSlots[page];entry.Generation=++this.generation;this.Statistics.LastReuseGeneration=entry.Generation;
                    entry.VerticesUploaded=0;entry.IndicesUploaded=0;entry.State=VirtualGeometryPageState.Uploading;
                }
                int remaining=this.settings.TransferBytesPerFrame-this.Statistics.TransferBytesThisFrame;
                if(entry.Payload.Words!=null){
                    // 符号化したまま置く page。頂点の数の代わりに語の数(VerticesUploaded)を進める。
                    int wordCount=Math.Min(entry.Payload.Words.Length-entry.VerticesUploaded,remaining/4);
                    if(wordCount>0){
                        uploader.UploadWords(entry.Slot,entry.VerticesUploaded,entry.Payload.Words,entry.VerticesUploaded,wordCount);
                        entry.VerticesUploaded+=wordCount;this.Statistics.TransferBytesThisFrame+=wordCount*4;
                    }
                    if(entry.VerticesUploaded<entry.Payload.Words.Length){break;}
                }else{
                    int vertexCount=Math.Min(entry.Payload.Vertices.Length-entry.VerticesUploaded,remaining/32);
                    if(vertexCount>0){
                        using(UploadMarker.Auto()){uploader.UploadVertices(entry.Slot,entry.VerticesUploaded,entry.Payload.Vertices,entry.VerticesUploaded,vertexCount);}
                        entry.VerticesUploaded+=vertexCount;this.Statistics.TransferBytesThisFrame+=vertexCount*32;remaining-=vertexCount*32;
                    }
                    if(entry.VerticesUploaded<entry.Payload.Vertices.Length){break;}
                    int indexBytes=uploader.IndexBytes;int indexAlignment=uploader.IndexUploadAlignment;
                    int indexCount=Math.Min(entry.Payload.Indices.Length-entry.IndicesUploaded,remaining/indexBytes);
                    if(indexAlignment>1&&entry.IndicesUploaded+indexCount<entry.Payload.Indices.Length){indexCount-=indexCount%indexAlignment;}
                    if(indexCount>0){
                        uploader.UploadIndices(entry.Slot,entry.IndicesUploaded,entry.Payload.Indices,entry.IndicesUploaded,indexCount);
                        entry.IndicesUploaded+=indexCount;this.Statistics.TransferBytesThisFrame+=indexCount*indexBytes;
                    }
                    if(entry.IndicesUploaded<entry.Payload.Indices.Length){break;}
                }
                using(PublishMarker.Auto()){uploader.Publish(page,entry.Slot,entry.Generation);}entry.State=VirtualGeometryPageState.Resident;entry.EverResident=true;
                if(this.Statistics.TransferBytesThisFrame>=this.settings.TransferBytesPerFrame){break;}
            }
            this.Statistics.PeakTransferBytesPerFrame=Math.Max(this.Statistics.PeakTransferBytesPerFrame,this.Statistics.TransferBytesThisFrame);
            if(this.store is VirtualGeometryFilePageStore fileStore){this.Statistics.IoBytes=fileStore.BytesRead;}
            this.RefreshStatistics();
        }

        private void PollIo(long frame){
            if(this.loadingPages.Count==0){return;}
            this.scratch.Clear();this.scratch.AddRange(this.loadingPages);
            foreach(int page in this.scratch){
                Entry entry=this.entries[page];if(entry.State!=VirtualGeometryPageState.Loading){continue;}
                if(!this.pinned[page]&&frame-entry.LastRequested>this.settings.RequestTimeoutFrames&&!entry.CancellationRequested){this.Cancel(page);}
                if(!entry.Task.IsCompleted){continue;}
                this.Statistics.CpuBytes-=ReservationBytes(this.metadata.Pages[page]);
                try{
                    VirtualGeometryPagePayload payload=entry.Task.GetAwaiter().GetResult();
                    var descriptor=this.metadata.Pages[page];
                    if(payload.Words!=null?payload.Words.Length*4!=descriptor.ByteCount:payload.Vertices.Length!=descriptor.VertexCount||payload.Indices.Length!=descriptor.IndexCount){throw new InvalidDataException("Loaded page size differs from metadata.");}
                    if(entry.CancellationRequested){entry.State=VirtualGeometryPageState.Cancelled;this.ReleasePayload(payload);}
                    else{entry.Payload=payload;this.payloadPages.Add(page);this.Statistics.CpuBytes+=payload.ByteCount;entry.State=VirtualGeometryPageState.Cached;}
                    if(!(this.store is VirtualGeometryFilePageStore)){this.Statistics.IoBytes+=payload.ByteCount;}
                }catch(OperationCanceledException){entry.State=VirtualGeometryPageState.Cancelled;}
                catch(Exception error){entry.State=VirtualGeometryPageState.Failed;this.Statistics.LastError=error.GetType().Name+": "+error.Message;}
                entry.Task=null;entry.Cancellation.Dispose();entry.Cancellation=null;entry.CancellationRequested=false;
            }
        }

        // 同時に読み込む数の、設定の代わりに使う値(0 なら設定のまま)。描画器が、カメラが止まっている間だけ増やす(VirtualGeometryGeometryPool.SetStillCamera)。
        private int ioConcurrencyOverride;
        internal int IoConcurrencyLimit{get=>this.ioConcurrencyOverride>0?this.ioConcurrencyOverride:this.settings.IoConcurrency;set=>this.ioConcurrencyOverride=Math.Max(0,value);}
        private void StartIo(long frame){
            int loading=this.stateCounts[(int)VirtualGeometryPageState.Loading];
            while(loading<this.IoConcurrencyLimit){
                int next=-1;
                if(this.queuedPages.Count==0){break;}
                this.scratch.Clear();this.scratch.AddRange(this.queuedPages);
                foreach(int page in this.scratch){
                    Entry entry=this.entries[page];if(entry.State!=VirtualGeometryPageState.Queued){continue;}
                    if(!this.pinned[page]&&frame-entry.LastRequested>this.settings.RequestTimeoutFrames){this.Cancel(page);continue;}
                    if(next<0||entry.Priority>this.entries[next].Priority||(entry.Priority==this.entries[next].Priority&&page<next)){next=page;}
                }
                if(next<0){break;}
                Entry candidate=this.entries[next];long reservation=ReservationBytes(this.metadata.Pages[next]);
                if(reservation>this.settings.CpuCacheBudgetBytes){
                    candidate.State=VirtualGeometryPageState.Failed;this.Statistics.LastError="Page requires more CPU decode/cache bytes than configured.";continue;
                }
                this.TrimCache(reservation);
                if(this.Statistics.CpuBytes+reservation>this.settings.CpuCacheBudgetBytes){break;}
                candidate.Cancellation=new CancellationTokenSource();candidate.CancellationRequested=false;candidate.State=VirtualGeometryPageState.Loading;
                this.Statistics.CpuBytes+=reservation;this.Statistics.PeakCpuBytes=Math.Max(this.Statistics.PeakCpuBytes,this.Statistics.CpuBytes);
                try{candidate.Task=this.store.ReadAsync(next,candidate.Cancellation.Token);}
                catch(Exception error){candidate.Task=Task.FromException<VirtualGeometryPagePayload>(error);}
                loading++;this.Statistics.PeakIoConcurrency=Math.Max(this.Statistics.PeakIoConcurrency,loading);
            }
        }

        // controller の控え(entry.Payload)を手放す。頂点配列を数えるストアには、持ち主が 1 人減ったことを伝える(全員が手放すと使い回される)。
        private void DropPayload(Entry entry){var payload=entry.Payload;entry.Payload=null;this.ReleasePayload(payload);}
        private void ReleasePayload(VirtualGeometryPagePayload payload){if(payload!=null&&this.store is IVirtualGeometryVertexRecycler recycler){recycler.Release(payload.Vertices);}}
        private void TrimCache(long required){
            while(this.Statistics.CpuBytes+required>this.settings.CpuCacheBudgetBytes){
                int oldest=-1;
                foreach(int page in this.payloadPages){
                    Entry entry=this.entries[page];
                    if(entry.Payload==null||entry.State==VirtualGeometryPageState.Uploading||
                        (entry.State==VirtualGeometryPageState.Cached&&entry.Wanted)){continue;}
                    if(oldest<0||entry.LastRequested<this.entries[oldest].LastRequested||(entry.LastRequested==this.entries[oldest].LastRequested&&page<oldest)){oldest=page;}
                }
                if(oldest<0){return;}
                Entry victim=this.entries[oldest];this.Statistics.CpuBytes-=victim.Payload.ByteCount;this.DropPayload(victim);this.payloadPages.Remove(oldest);if(victim.State==VirtualGeometryPageState.Cached){victim.State=VirtualGeometryPageState.Missing;}
            }
        }

        private int FindUploadCandidate(long frame){
            int next=-1;
            foreach(int page in this.uploadCandidatePages){
                Entry entry=this.entries[page];
                if(entry.State!=VirtualGeometryPageState.Cached&&entry.State!=VirtualGeometryPageState.Uploading){continue;}
                if(entry.Payload==null||!entry.Wanted||(!this.pinned[page]&&frame-entry.LastRequested>this.settings.RequestTimeoutFrames)){continue;}
                if(entry.State==VirtualGeometryPageState.Uploading){return page;}
                if(next<0||entry.Priority>this.entries[next].Priority||(entry.Priority==this.entries[next].Priority&&page<next)){next=page;}
            }
            return next;
        }

        // pageが要る数の連続した空きslotの先頭。rootは先頭のslotに置き、他のpageはその後ろから探す。
        private int FindFreeSlots(int page){
            int count=this.pageSlots[page];
            if(page==0){
                for(int s=0;s<count;s++){if(this.slotPages[s]>=0){return -1;}}
                return 0;
            }
            int run=0;
            for(int s=this.rootSlots;s<this.UsableSlotCount;s++){
                if(this.slotPages[s]>=0){run=0;continue;}
                run++;
                if(run==count){return s-count+1;}
            }
            return -1;
        }

        private void FreeSlots(Entry entry){
            for(int s=entry.Slot;s<entry.Slot+entry.SlotCount;s++){this.slotPages[s]=-1;}
            entry.Slot=-1;entry.SlotCount=0;
        }

        // GPU feedbackは描画frameで刻印され、非同期readback完了まで数frame遅れて届く。
        // 直前1 frameだけで利用中を判定すると、現在のcutが使うpageまで古く見えて退避対象になる。
        private const int InUseFrames=8;

        // wantedが要る数の連続slotを空ける。区間の中のpageがすべて退避してよい(固定でなく、常駐済みで、使用中でない)区間のうち、
        // 区間で最も最近使われたpageが最も古い区間を選び、その中のpageをすべて退避する。
        // 空きと退避中のslotだけで足りる区間があれば、退避の完了を待つ(余計に退避しない)。
        private void BeginEviction(int wanted,int demand,long frame,long lastSubmitted,IVirtualGeometryPageUploader uploader){
            int count=this.pageSlots[wanted];Entry desire=this.entries[wanted];
            if(count==1&&demand>1){this.BeginBatchEviction(wanted,demand,frame,lastSubmitted,uploader);return;}
            int best=-1;long bestNewest=long.MaxValue;float bestPriority=float.MaxValue;
            for(int start=this.rootSlots;start+count<=this.UsableSlotCount;start++){
                bool usable=true;bool hasVictim=false;long newest=long.MinValue;float priority=0;
                for(int s=start;s<start+count;s++){
                    int occupant=this.slotPages[s];
                    if(occupant<0){continue;}
                    Entry entry=this.entries[occupant];
                    if(entry.Retiring){continue;}
                    if(this.pinned[occupant]||entry.State!=VirtualGeometryPageState.Resident||
                        (entry.LastRequested>=frame-InUseFrames&&entry.Priority>=desire.Priority)){usable=false;break;}
                    hasVictim=true;newest=Math.Max(newest,entry.LastRequested);priority=Math.Max(priority,entry.Priority);
                }
                if(!usable){continue;}
                if(!hasVictim){return;}
                if(best<0||newest<bestNewest||(newest==bestNewest&&priority<bestPriority)){best=start;bestNewest=newest;bestPriority=priority;}
            }
            if(best<0){return;}
            var victims=new List<int>();
            for(int s=best;s<best+count;s++){
                int occupant=this.slotPages[s];
                if(occupant>=0&&!this.entries[occupant].Retiring&&!victims.Contains(occupant)){victims.Add(occupant);}
            }
            foreach(int victim in victims){this.Evict(victim,lastSubmitted,uploader);}
        }

        // 置く場所を待つ 1 slot の page の数(wanted を含む)。上限は 1 frame の転送の上限で置ける数。
        // 待つ page が多いのに 1 個ずつ空けると、「追い出す → GPU が使い終わるのを待つ → 置く」に毎回 2 frame かかり、止まったカメラでも常駐の出入りが何百 frame も続く。
        // 退避した slot は GPU が使い終わるまで(数 frame)空かない。1 frame に置ける数だけを退避中に保つと、空く速さは「置ける数 ÷ 待ちの frame 数」に落ちる
        // (Earth の止まった地上で 21 個 ÷ 約 3 frame = 1 frame 約 7 個になり、作り終えた 900 個以上が置き場を待って、仕上がりに 20 秒近くかかった。2026-11-22)。
        // 待ちの frame 数ぶん先に空けて、毎 frame 置ける数を置き続けられるようにする。
        private const int EvictionPipelineFrames=4;
        private int EvictionDemand(int wanted,long frame){
            if(this.pageSlots[wanted]!=1){return 1;}
            int limit=Math.Max(1,this.settings.TransferBytesPerFrame/Math.Max(1,this.metadata.SlotGeometryBytes))*EvictionPipelineFrames;
            int demand=0;
            foreach(int page in this.uploadCandidatePages){
                Entry entry=this.entries[page];
                if(entry.State!=VirtualGeometryPageState.Cached||entry.Slot>=0||entry.Payload==null||!entry.Wanted||this.pageSlots[page]!=1){continue;}
                if(!this.pinned[page]&&frame-entry.LastRequested>this.settings.RequestTimeoutFrames){continue;}
                if(++demand>=limit){break;}
            }
            return Math.Max(1,demand);
        }

        // 1 slot の page がいくつも待つとき、その数だけ slot を空ける。退避中の slot はもう空く予定なので数に入れる(余計に退避しない)。
        // 1 つ目は BeginEviction と同じ規則(使用中でも、待つ page より優先度が低ければ退避してよい)で選ぶ。残りは最近使われていない page だけから選び、使用中の page をまとめて追い出さない。
        // どれも、最も長く使われていない page から(同じなら優先度の低い方、さらに同じなら前の slot から)。
        private void BeginBatchEviction(int wanted,int demand,long frame,long lastSubmitted,IVirtualGeometryPageUploader uploader){
            Entry desire=this.entries[wanted];
            int retiring=0;
            for(int s=this.rootSlots;s<this.UsableSlotCount;s++){int occupant=this.slotPages[s];if(occupant<0||this.entries[occupant].Retiring){retiring++;}}
            int evicted=0;
            for(int need=demand-retiring;need>0;need--){
                bool allowInUse=retiring==0&&evicted==0;
                int best=-1;
                for(int s=this.rootSlots;s<this.UsableSlotCount;s++){
                    int occupant=this.slotPages[s];
                    if(occupant<0){continue;}
                    Entry entry=this.entries[occupant];
                    if(entry.Retiring||this.pinned[occupant]||entry.State!=VirtualGeometryPageState.Resident){continue;}
                    if(entry.LastRequested>=frame-InUseFrames&&(!allowInUse||entry.Priority>=desire.Priority)){continue;}
                    if(best<0){best=occupant;continue;}
                    Entry current=this.entries[best];
                    if(entry.LastRequested<current.LastRequested||(entry.LastRequested==current.LastRequested&&entry.Priority<current.Priority)){best=occupant;}
                }
                if(best<0){break;}
                this.Evict(best,lastSubmitted,uploader);evicted++;
            }
        }

        private void Evict(int victim,long lastSubmitted,IVirtualGeometryPageUploader uploader){
            Entry entry=this.entries[victim];uploader.Invalidate(victim);
            entry.State=VirtualGeometryPageState.Retiring;entry.Wanted=false;entry.Retiring=true;entry.RetireAfter=lastSubmitted+1;
            this.Statistics.LastRetirementSubmission=entry.RetireAfter;this.Statistics.Evictions++;
        }

        private void RefreshStatistics(){
            // 件数は OnStateChanged が保つ。全pageを走査せず、作業のある小さな集合だけを見る。
            this.Statistics.Queued=this.stateCounts[(int)VirtualGeometryPageState.Queued];this.Statistics.Loading=this.stateCounts[(int)VirtualGeometryPageState.Loading];
            this.Statistics.Uploading=this.stateCounts[(int)VirtualGeometryPageState.Uploading];this.Statistics.Resident=this.stateCounts[(int)VirtualGeometryPageState.Resident];
            this.Statistics.Failed=this.stateCounts[(int)VirtualGeometryPageState.Failed];this.Statistics.GpuResidentBytes=this.residentBytes;
            this.Statistics.Cached=this.stateCounts[(int)VirtualGeometryPageState.Cached];this.Statistics.Retiring=this.stateCounts[(int)VirtualGeometryPageState.Retiring];
            bool ready=this.pinnedNotResident==0;
            // Tickが進める作業: 読込待ち・読込中・転送中・退避中、要求されて読み込み済みの転送待ち、固定pageの要求し直し。
            bool pending=this.queuedPages.Count>0||this.loadingPages.Count>0||this.retiringPages.Count>0||this.pinnedActionablePages.Count>0||
                this.stateCounts[(int)VirtualGeometryPageState.Uploading]>0||this.shrinkTarget>=0;
            if(!pending&&this.stateCounts[(int)VirtualGeometryPageState.Cached]>0){
                foreach(int page in this.uploadCandidatePages){if(this.entries[page].State==VirtualGeometryPageState.Cached&&this.entries[page].Wanted){pending=true;break;}}
            }
            this.rootReady=ready;this.needsTick=pending;
            this.Statistics.PeakGpuResidentBytes=Math.Max(this.Statistics.PeakGpuResidentBytes,this.Statistics.GpuResidentBytes);
            this.Statistics.PeakCpuBytes=Math.Max(this.Statistics.PeakCpuBytes,this.Statistics.CpuBytes);
        }

        public void Dispose(){
            if(this.disposed){return;}this.disposed=true;
            for(int page=0;page<this.entries.Length;page++){
                Entry entry=this.entries[page];
                if(entry.Payload!=null){this.Statistics.CpuBytes-=entry.Payload.ByteCount;this.DropPayload(entry);}
                if(entry.Task!=null){
                    if(!entry.Task.IsCompleted&&!entry.CancellationRequested){entry.Cancellation.Cancel();this.Statistics.Cancellations++;}
                    long reservation=ReservationBytes(this.metadata.Pages[page]);
                    // I/Oの取消が完了するまで予約bytesを保持し、遅延faultも必ず観測する。
                    entry.Task.ContinueWith(task=>{
                        if(task.IsFaulted){var observed=task.Exception;}
                        entry.Task=null;entry.Cancellation.Dispose();entry.Cancellation=null;
                        Interlocked.Add(ref this.Statistics.CpuBytes,-reservation);
                        Interlocked.Decrement(ref this.Statistics.Loading);
                    },CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
                }else if(entry.State==VirtualGeometryPageState.Queued||entry.State==VirtualGeometryPageState.Uploading||entry.State==VirtualGeometryPageState.Cached){
                    this.Statistics.Cancellations++;
                }
                entry.State=VirtualGeometryPageState.Cancelled;entry.Wanted=false;
            }
            this.Statistics.Queued=0;this.Statistics.Uploading=0;this.Statistics.Resident=0;
            this.Statistics.GpuAllocatedBytes=0;this.Statistics.GpuResidentBytes=0;
        }
    }
}
