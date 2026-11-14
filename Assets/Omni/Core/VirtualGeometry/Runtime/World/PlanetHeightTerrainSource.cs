using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// 高さの正本(<see cref="IPlanetHeightProvider"/>、CPU の double)から惑星の地形を作る。既定はCPU生成(<see cref="PlanetCellMeshBuilder"/>)、
    /// 対応する入力と明示的なshader指定があれば非接地のN=8/16をGPU生成する。接地はCPU生成を維持し、描く頂点と接地の三角形のbit一致を保つ。
    /// CPU の時間は frame ごとの予算(<see cref="BuildMillisecondsPerFrame"/>)で区切り、間に合わない Cell は次の frame へ送る(親を描き続ける)。
    /// CPU生成のboundsはCPUで求め、GPU生成は非同期の結果と世代を検査してから公開する。
    /// Cell の選択・退避・配置は <see cref="PlanetLayerSource"/>。高さの供給元は <see cref="Configure"/> で渡す(Scene には保存しない)。
    /// </summary>
    [ExecuteAlways]
    public sealed partial class PlanetHeightTerrainSource:PlanetLayerSource{
        [SerializeField,Min(1)] private float radius=1737400;
        // 中心の方向の地表の高さの絶対値がこれ以上の Cell は、原点を地表の高さまで持ち上げる(頂点の高さ方向の成分を小さく保つ)。
        [SerializeField,Min(0)] private float heightShiftThreshold=1024f;
        [SerializeField,Min(0.1f)] private float buildMillisecondsPerFrame=4f;
        [SerializeField] private int gridQuads=CellQuads;

        protected override int GeometryGridQuads{
            get{
                if(this.cellHeights!=null&&!(this.cellHeights is IPlanetGridHeightSource)&&this.gridQuads!=CellQuads){throw new InvalidOperationException("CellHeights has no variable-grid contract; use 64 quads.");}
                if(this.packedTerrain&&(!this.IndexedTerrain||this.gridQuads==64)){throw new InvalidOperationException("Packed terrain requires indexed N=8/16.");}
                return this.gridQuads;
            }
        }
        /// <summary>1 slotの格子(8/16/64 quad)。keyのlevelは変えない。同じ間隔には64→8でlevel+3が必要。変更時はpoolと接地cacheを作り直す。</summary>
        public int GridQuads{
            get=>this.gridQuads;
            set{
                if(value!=8&&value!=16&&value!=64){throw new ArgumentOutOfRangeException(nameof(value));}
                if(value==this.gridQuads){return;}
                if(this.packedTerrain&&value==64){throw new InvalidOperationException("Disable packed terrain before selecting N=64.");}
                if(this.cellHeights!=null&&!(this.cellHeights is IPlanetGridHeightSource)&&value!=CellQuads){throw new InvalidOperationException("CellHeights has no variable-grid contract; use 64 quads.");}
                this.gridQuads=value;this.contactCache.Clear();this.Rebuild();
            }
        }

        private IPlanetHeightProvider heights=PlanetZeroHeightProvider.Instance;
        // 格子の高さを外から受け取る口(ストリーミングなど)。null なら従来どおり、すべて heights から作る。
        private IPlanetCellHeightSource cellHeights;
        // Cell の draw の MaterialPropertyBlock へ値を足す口(Cell ごとの色のタイルの番号など)。null なら標準の値だけ。
        private IPlanetCellPropertySource cellProperties;
        private double[] ringHeights,ringShading;
        private readonly List<int> providerSlots=new List<int>();
        private PlanetCellMeshBuilder builder;
        // slot ごとの CPU の頂点(送るまで持つ)と、作ったときの slot の世代。
        private VirtualGeometryPackedVertex[][] slotVertices;
        private Vector4[] slotBounds;
        private int[] builtVersion;
        private readonly Stack<VirtualGeometryPackedVertex[]> freeBuffers=new Stack<VirtualGeometryPackedVertex[]>();
        private readonly Dictionary<PlanetCellKey,VirtualGeometryPackedVertex[]> contactCache=new Dictionary<PlanetCellKey,VirtualGeometryPackedVertex[]>();
        private void RecycleVertexBuffer(VirtualGeometryPackedVertex[] vertices){if(vertices!=null&&!this.contactCache.ContainsValue(vertices))this.freeBuffers.Push(vertices);}
        // ワーカースレッドで Cell を作る（供給元がスレッドセーフで、スレッドを使える環境のとき）。結果は main thread が受け取って slot へ渡す。
        private sealed class BuildResult{public int Slot,Version,Generation;public VirtualGeometryPackedVertex[] Vertices;public Vector4 Bounds;public bool Ok,Cancelled;public PlanetNativeHeightInputs NativeInput;public bool Burst;}
        private readonly System.Collections.Concurrent.ConcurrentQueue<BuildResult> results=new System.Collections.Concurrent.ConcurrentQueue<BuildResult>();
        private readonly HashSet<long> inFlight=new HashSet<long>();
        private int running;
        private int generation;
        [SerializeField,Min(1)] private int workerCount=6;
        /// <summary>
        /// Cell の高さを同時に計算するワーカーの数。高さの計算(1 Cell で数十 ms のことがある)が生成の速さを決めるので、
        /// 視点が速く近づく場面では、この数が足りないと細かい Cell が遅れて、粗い地形のまま表示される。
        /// </summary>
        public int WorkerCount{get=>this.workerCount;set=>this.workerCount=Math.Max(1,value);}
        [ThreadStatic] private static PlanetCellMeshBuilder s_ThreadBuilder;
        // 同じworkerが別のLayer/格子を担当できるため、サイズもcacheのkeyにする。
        internal static PlanetCellMeshBuilder WorkerBuilderForGrid(int quads){
            if(s_ThreadBuilder==null||s_ThreadBuilder.CellQuads!=quads){s_ThreadBuilder=new PlanetCellMeshBuilder(quads);}
            return s_ThreadBuilder;
        }

        public override float Radius=>this.radius;
        protected override float SelectionAmplitude{get{
            double maximum=this.heights.MaximumAbsoluteHeightMeters;
            if(double.IsNaN(maximum)||maximum<0){maximum=0;}
            return (float)Math.Min(maximum,this.radius*0.5);
        }}
        public IPlanetHeightProvider Heights=>this.heights;
        public bool UseLocalHeightBounds{get;set;}
        protected override bool TryCellHeightRange(in PlanetCellFrame frame,out double minimum,out double maximum){
            minimum=maximum=0;if(!this.UseLocalHeightBounds)return false;
            if(this.cellHeights!=null){if(!(this.cellHeights is IPlanetCellHeightBoundsSource cells))return false;var status=cells.GetHeightRange(in frame.Key,this.GridQuads,out minimum,out maximum);if(status==PlanetCellHeightStatus.Ready)return true;if(status!=PlanetCellHeightStatus.NotProvided)return false;}
            return this.heights is IPlanetHeightBoundsSource provider&&provider.TryGetHeightRange(in frame,this.Selector.QuadArc(frame.Key.Level),out minimum,out maximum);
        }
        /// <summary>1 frame に Cell の頂点を CPU で作る時間の上限(ミリ秒)。少なくとも 1 Cell は作る。</summary>
        public float BuildMillisecondsPerFrame{get=>this.buildMillisecondsPerFrame;set=>this.buildMillisecondsPerFrame=Mathf.Max(0.1f,value);}
        /// <summary>CPU で作った Cell の累計と、直近の frame に作った数・かかった時間(診断用)。</summary>
        public int BuiltCells{get;private set;}
        public int LastFrameBuiltCells{get;private set;}
        public float LastFrameBuildMilliseconds{get;private set;}
        /// <summary>Cell の draw の MaterialPropertyBlock に、shader が使う値を足す口(<see cref="IPlanetCellPropertySource"/>)。標準の値(_PlanetCellUp など)の後に呼ばれる。null で解除。</summary>
        public IPlanetCellPropertySource CellProperties{get=>this.cellProperties;set=>this.cellProperties=value;}

        protected override bool SupportsIndexedTerrain=>this.cellProperties==null||this.cellProperties is IPlanetAnchorPropertySource;

        protected override void WriteCellProperties(MaterialPropertyBlock block,int slot,in PlanetCellFrame frame){
            base.WriteCellProperties(block,slot,in frame);
            this.cellProperties?.WriteProperties(frame.Key,1f,block);
        }

        /// <summary>入力を作れず(高さが有限でない)描けなかった Cell の累計(0 が正常)。</summary>
        public int FailedCells{get;private set;}
        /// <summary>格子の高さの供給元(<see cref="CellHeights"/>)が Unavailable を返し、作らなかった Cell の問い合わせの累計(frame ごとに数える)。</summary>
        public int UnavailableCells{get;private set;}
        /// <summary>格子の高さを供給元から受け取って作った Cell の累計(診断用)。</summary>
        public int CellsFromHeightSource{get;private set;}

        /// <summary>
        /// Cell の格子の高さを外から受け取る供給元。設定した Cell(<see cref="PlanetCellHeightStatus.Ready"/>)は <see cref="PlanetCellMeshBuilder.BuildFromHeights"/> で作り、
        /// <see cref="PlanetCellHeightStatus.NotProvided"/> の Cell は従来どおり <see cref="Heights"/> から作る。Pending・Unavailable の Cell は作らない
        /// (選択は親を描き続ける)。有効なまま変えた場合は作り直す。null で解除。
        /// </summary>
        public IPlanetCellHeightSource CellHeights{
            get=>this.cellHeights;
            set{
                if(this.cellHeights==value){return;}
                if(value!=null&&!(value is IPlanetGridHeightSource)&&this.gridQuads!=CellQuads){throw new InvalidOperationException("CellHeights has no variable-grid contract; use 64 quads.");}
                this.cellHeights=value;
                this.contactCache.Clear();
                this.Rebuild();
            }
        }

        /// <summary>
        /// 高さの供給元・半径・選択の設定を決める。有効なまま変えた場合は作り直す。heights が null なら高さ 0 の球。
        /// 供給元は同じ引数に常に同じ値を返すこと(作り直した Cell と接地の計算が一致する前提)。
        /// </summary>
        public void Configure(IPlanetHeightProvider heights,float radius,int maximumLevel,float targetPixels){
            if(!(radius>0)||float.IsInfinity(radius)){throw new ArgumentOutOfRangeException(nameof(radius));}
            this.heights=heights??PlanetZeroHeightProvider.Instance;
            this.radius=radius;
            this.contactCache.Clear();
            this.ConfigureSelection(maximumLevel,targetPixels);
            this.Rebuild();
        }

        /// <summary>
        /// 中心の方向の地表の高さの絶対値がこれ以上の Cell は、原点を地表の高さまで持ち上げる。0 なら全ての Cell を持ち上げる(地面すれすれ・mm 以下の精度が要るとき。
        /// 持ち上げない Cell は、頂点が数百 m の高さ成分を float で持つので、刻みが 0.03〜0.06 mm になる)。Cell を作る前に設定する。
        /// </summary>
        public float HeightShiftThreshold{get=>this.heightShiftThreshold;set=>this.heightShiftThreshold=Mathf.Max(0f,value);}

        protected override void OnEnable(){
            base.OnEnable();
            if(this.Layout==null){return;}
            int capacity=this.PoolCapacity;
            this.builder=new PlanetCellMeshBuilder(this.GridQuads);
            int ringCount=this.builder.RingSide*this.builder.RingSide;
            this.ringHeights=new double[ringCount];this.ringShading=new double[ringCount];
            this.slotVertices=new VirtualGeometryPackedVertex[capacity][];
            this.slotBounds=new Vector4[capacity];
            this.builtVersion=new int[capacity];
            for(int i=0;i<capacity;i++){this.builtVersion[i]=-1;}
            this.InitializeGpuGenerationState(capacity);
            if(this.cpuBuildBackend!=PlanetCpuBuildBackend.Legacy)PlanetCellNativeBuild.RegisterPump(this.PumpNativePipeline);
        }

        protected override void OnDisable(){
            this.CancelWorkerQueue();
            PlanetCellNativeBuild.UnregisterPump(this.PumpNativePipeline);this.CancelNativeBuilds();
            base.OnDisable();
            this.ClearGpuGenerationState();this.timingWaits.Clear();this.timingGeneratedKeys.Clear();
            Interlocked.Increment(ref this.generation);
            while(this.results.TryDequeue(out BuildResult _)){}
            this.inFlight.Clear();
            this.slotVertices=null;this.slotBounds=null;this.builtVersion=null;this.builder=null;
            this.freeBuffers.Clear();
        }

        // Cell の中心の地表の高さ(帯域制限あり)が大きいとき、その高さだけ原点を持ち上げる(float のまま。GPU と CPU が同じ値を使う)。
        protected override bool TryCellHeightShift(in PlanetCellFrame sphereFrame,out float shift){
            shift=0f;
            if(this.Selector==null){return true;}
            double height=PlanetCellMeshBuilder.CenterHeight(in sphereFrame,this.heights,this.Selector.QuadArc(sphereFrame.Key.Level));
            if(double.IsNaN(height)||double.IsInfinity(height)||Math.Abs(height)<this.heightShiftThreshold){return true;}
            shift=(float)height;
            return true;
        }

        /// <summary>Cell をワーカースレッドで作るか。</summary>
        public bool UsesWorkers{get{
            if(Application.platform==RuntimePlatform.WebGLPlayer||this.workerCount<=0){return false;}
            if(!(this.heights is IThreadSafePlanetHeightProvider)){return false;}
            return !(this.heights is PlanetAmplifiedHeightProvider amplified)||amplified.IsThreadSafe;
        }}
        /// <summary>ワーカーで作っている Cell の数（診断用）。</summary>
        public int CellsInFlight=>this.running+this.QueuedWorkerCells+this.nativeRequests.Count;

        public bool UsePreparedSampling{get;set;}=true;
        private void BuildOnWorker(PlanetCellFrame frame,int slot,int version,int generationAtStart,IPlanetHeightProvider provider,double radiusValue,double spacing,float skirt,Vector4 faceRange,int quadsAtStart,bool preparedSampling,long queuedAt=0,CancellationToken cancellation=default,bool countRunning=true,PlanetCpuBuildBackend backend=PlanetCpuBuildBackend.Legacy){
            using var measure=PlanetTerrainGenerationMarkers.Worker.Auto();
            long began=queuedAt!=0?Stopwatch.GetTimestamp():0;
            if(queuedAt!=0){Interlocked.Add(ref this.timingWorkerQueue,began-queuedAt);Interlocked.Increment(ref this.timingWorkerStarts);}
            try{
                cancellation.ThrowIfCancellationRequested();
                var workerBuilder=WorkerBuilderForGrid(quadsAtStart);workerBuilder.MeasureTimings=queuedAt!=0;
                workerBuilder.UsePreparedSampling=preparedSampling;
                if(preparedSampling&&backend!=PlanetCpuBuildBackend.Legacy){
                    var input=workerBuilder.PrepareNativeInputs(in frame,radiusValue,provider,spacing,cancellation);
                    if(input!=null){
                        cancellation.ThrowIfCancellationRequested();
                        if(queuedAt!=0){Interlocked.Add(ref this.timingWorkerSample,workerBuilder.LastSampleTicks);Interlocked.Add(ref this.timingWorkerMath,workerBuilder.LastGridTicks);}
                        if(generationAtStart==Volatile.Read(ref this.generation))this.results.Enqueue(new BuildResult{Slot=slot,Version=version,Generation=generationAtStart,NativeInput=input,Burst=backend==PlanetCpuBuildBackend.Jobs,Ok=true});
                        return;
                    }
                }
                var vertices=new VirtualGeometryPackedVertex[workerBuilder.SlotVertexCount];
                bool ok=workerBuilder.Build(in frame,radiusValue,provider,spacing,skirt,faceRange,vertices,0,out Vector4 bounds,out double _,out double _,cancellation);
                cancellation.ThrowIfCancellationRequested();
                if(queuedAt!=0){Interlocked.Add(ref this.timingWorkerSample,workerBuilder.LastSampleTicks);Interlocked.Add(ref this.timingWorkerMath,workerBuilder.LastGridTicks+workerBuilder.LastAssembleTicks);}
                if(generationAtStart==Volatile.Read(ref this.generation)){this.results.Enqueue(new BuildResult{Slot=slot,Version=version,Generation=generationAtStart,Vertices=vertices,Bounds=bounds,Ok=ok});}
            }catch(OperationCanceledException)when(cancellation.IsCancellationRequested){
                Interlocked.Increment(ref this.cancelledWorkerCells);this.results.Enqueue(new BuildResult{Slot=slot,Version=version,Generation=generationAtStart,Cancelled=true});
            }catch(Exception error){
                UnityEngine.Debug.LogException(error);
                this.results.Enqueue(new BuildResult{Slot=slot,Version=version,Generation=generationAtStart,Ok=false});
            }finally{
                if(countRunning){Interlocked.Decrement(ref this.running);Interlocked.Decrement(ref activeWorkerRequests);}
            }
        }

        private void DrainWorkerResults(){
            using var measure=PlanetTerrainGenerationMarkers.Collect.Auto();
            int count=this.results.Count;
            for(int i=0;i<count&&this.results.TryDequeue(out BuildResult result);i++){
                if(result.NativeInput!=null&&result.Generation==this.generation&&this.slotVertices!=null&&result.Slot<this.slotVertices.Length&&this.SlotVersion(result.Slot)==result.Version&&(!this.VisibleGenerationFirst||this.GenerationDemandRank(result.Slot)!=3)){
                    this.ObserveWait(result.Slot,3,true);
                    if(!PlanetCellNativeBuild.CanAllocate){this.results.Enqueue(result);continue;}
                    this.TryGetSlotFrame(result.Slot,out var frame);var key=frame.Key;PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);
                    var lease=new PlanetCellNativeBuild(in frame,this.GridQuads,this.radius,result.NativeInput.Heights,result.NativeInput.Shading,this.Selector.SkirtDepth(key.Level),new Vector4(s,t,size,0),result.Burst,result.NativeInput);
                    long id=((long)result.Slot<<32)|(uint)result.Version;
                    this.nativeRequests.Add(id,new NativeRequest{Slot=result.Slot,Version=result.Version,Generation=this.generation,Key=key,Pool=this.PoolVertices,Lease=lease,FromGrid=false});this.NativeSubmitted++;this.NativeProviderSubmitted++;this.ObserveWait(result.Slot,4);
                    continue;
                }
                this.inFlight.Remove(((long)result.Slot<<32)|(uint)result.Version);
                if(result.Generation!=this.generation)continue;
                if(this.VisibleGenerationFirst&&result.Slot>=0&&this.slotVertices!=null&&result.Slot<this.slotVertices.Length&&this.GenerationDemandRank(result.Slot)==3)continue;
                if(this.slotVertices!=null&&result.Slot>=0&&result.Slot<this.slotVertices.Length&&this.SlotVersion(result.Slot)==result.Version)this.ObserveWait(result.Slot,5);
                if(result.Cancelled)continue;
                if(!result.Ok){this.FailedCells++;continue;}
                if(result.Slot<0||this.slotVertices==null||result.Slot>=this.slotVertices.Length||this.SlotVersion(result.Slot)!=result.Version){continue;}
                this.slotVertices[result.Slot]=result.Vertices;this.slotBounds[result.Slot]=result.Bounds;this.builtVersion[result.Slot]=result.Version;
                this.BuiltCells++;this.LastFrameBuiltCells++;
            }
        }

        private readonly struct WorkerCandidate{
            public readonly int Slot,Touched,Position,Rank;
            public WorkerCandidate(int slot,int touched,int position,int rank=0){this.Slot=slot;this.Touched=touched;this.Position=position;this.Rank=rank;}
        }
        private readonly List<WorkerCandidate> workerOrder=new List<WorkerCandidate>();
        private static int CompareWorkerCandidates(WorkerCandidate a,WorkerCandidate b){
            int byRank=a.Rank.CompareTo(b.Rank);if(byRank!=0)return byRank;
            int byFrame=b.Touched.CompareTo(a.Touched);
            if(byFrame!=0){return byFrame;}
            return a.Position.CompareTo(b.Position);
        }

        private void PrepareOnWorkers(IReadOnlyList<int> pendingSlots){
            this.DrainWorkerResults();
            int limit=Math.Max(1,this.workerCount)-this.nativeRequests.Count;
            int held=0;if(this.VisibleGenerationFirst&&this.slotVertices!=null)foreach(var vertices in this.slotVertices)if(vertices!=null)held++;
            // 生成を待つ slot は要求した順に並ぶ。降下のように視点が速く動くと古い要求(もう要らない粗い階層の Cell)が先頭に残り、ワーカーが
            // それを先に作って、いま必要な細かい Cell が遅れる。最後に使った frame が新しい slot から作る(同じ frame の中は要求の順 = 優先度順)。
            this.workerOrder.Clear();
            for(int i=0;i<pendingSlots.Count;i++){this.workerOrder.Add(new WorkerCandidate(pendingSlots[i],this.SlotTouchedFrame(pendingSlots[i]),i,this.GenerationDemandRank(pendingSlots[i])));}
            this.workerOrder.Sort(CompareWorkerCandidates);
            for(int i=0;i<this.workerOrder.Count&&(this.VisibleGenerationFirst?this.inFlight.Count+held<32:this.running<limit);i++){
                int slot=this.workerOrder[i].Slot;
                if(this.IsGenerationInputReady(slot)){continue;}
                int version=this.SlotVersion(slot);
                if(!this.inFlight.Add(((long)slot<<32)|(uint)version)){continue;}
                if(!this.TryGetSlotFrame(slot,out PlanetCellFrame frame)){this.inFlight.Remove(((long)slot<<32)|(uint)version);continue;}
                PlanetCellKey key=frame.Key;
                // 接地の解で作った Cell（同じ値）があれば、そのまま使う。
                if(this.contactCache.TryGetValue(key,out VirtualGeometryPackedVertex[] cached)){
                    this.slotVertices[slot]=cached;
                    var bounds=Vector4.zero;
                    Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),high=new Vector3(float.MinValue,float.MinValue,float.MinValue);
                    for(int v=0;v<cached.Length;v++){low=Vector3.Min(low,cached[v].Position);high=Vector3.Max(high,cached[v].Position);}
                    Vector3 middle=(low+high)*0.5f;
                    this.slotBounds[slot]=new Vector4(middle.x,middle.y,middle.z,((high-low)*0.5f).magnitude);
                    this.builtVersion[slot]=version;this.inFlight.Remove(((long)slot<<32)|(uint)version);
                    this.BuiltCells++;this.LastFrameBuiltCells++;this.ObserveWait(slot,5);
                    continue;
                }
                float spacing=this.Selector.QuadArc(key.Level);
                float skirt=this.Selector.SkirtDepth(key.Level);
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                if(!this.VisibleGenerationFirst){Interlocked.Increment(ref this.running);Interlocked.Increment(ref activeWorkerRequests);}
                IPlanetHeightProvider provider=this.heights;double radiusValue=this.radius;int started=Volatile.Read(ref this.generation);
                var faceRange=new Vector4(s0,t0,size,0);
                this.ObserveWait(slot,4);int quadsAtStart=this.GridQuads;long queuedAt=this.GenerationDiagnosticsEnabled?Stopwatch.GetTimestamp():0;
                bool preparedSampling=this.UsePreparedSampling;
                var backend=PlanetCellNativeBuild.PlatformSupported?this.cpuBuildBackend:PlanetCpuBuildBackend.Legacy;
                if(this.VisibleGenerationFirst)this.EnqueueWorker(new WorkerWork{Frame=frame,Slot=slot,Version=version,Generation=started,Provider=provider,Radius=radiusValue,Spacing=spacing,Skirt=skirt,Range=faceRange,Quads=quadsAtStart,Prepared=preparedSampling,QueuedAt=queuedAt,Backend=backend});
                else ThreadPool.QueueUserWorkItem(_=>this.BuildOnWorker(frame,slot,version,started,provider,radiusValue,spacing,skirt,faceRange,quadsAtStart,preparedSampling,queuedAt,backend:backend));
            }
            if(this.VisibleGenerationFirst)this.StartWorkerConsumers();
        }

        protected override void PrepareGenerationInputs(IReadOnlyList<int> pendingSlots){
            this.LastFrameBuiltCells=0;this.LastFrameBuildMilliseconds=0;this.gpuReadyThisFrame.Clear();
            if(this.builder==null||this.Selector==null){return;}
            long start=Stopwatch.GetTimestamp();this.builder.MeasureTimings=this.GenerationDiagnosticsEnabled;this.builder.UsePreparedSampling=this.UsePreparedSampling;this.DrainNativeBuilds();
            if(this.cpuBuildBackend!=PlanetCpuBuildBackend.Legacy)this.DrainWorkerResults();
            this.BeginWaitFrame(pendingSlots);
            pendingSlots=this.OrderCurrentDemand(pendingSlots);
            // 格子の高さを外から受け取る Cell は、ここで作る。残り(供給元が持たない Cell)だけが、従来の heights からの生成に進む。
            IReadOnlyList<int> supplied=this.cellHeights!=null?this.PrepareFromHeightSource(pendingSlots,start):pendingSlots;
            IReadOnlyList<int> work=this.PrepareGpuGenerationInputs(supplied,start);
            if(this.UsesWorkers){
                this.PrepareOnWorkers(work);
                this.LastFrameBuildMilliseconds=(float)((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
                return;
            }
            long budget=(long)(this.buildMillisecondsPerFrame*0.001*Stopwatch.Frequency);
            for(int i=0;i<work.Count;i++){
                int slot=work[i];
                if(this.IsGenerationInputReady(slot)){continue;}
                if(this.LastFrameBuiltCells>0&&Stopwatch.GetTimestamp()-start>budget){break;}
                if(!this.TryGetSlotFrame(slot,out PlanetCellFrame frame)){continue;}
                VirtualGeometryPackedVertex[] vertices=this.freeBuffers.Count>0?this.freeBuffers.Pop():new VirtualGeometryPackedVertex[this.builder.SlotVertexCount];
                if(!this.BuildCell(in frame,vertices,out Vector4 bounds)){
                    this.RecycleVertexBuffer(vertices);
                    this.FailedCells++;
                    continue;
                }
                if(this.slotVertices[slot]!=null){this.RecycleVertexBuffer(this.slotVertices[slot]);}
                this.slotVertices[slot]=vertices;this.slotBounds[slot]=bounds;this.builtVersion[slot]=this.SlotVersion(slot);
                this.LastFrameBuiltCells++;this.BuiltCells++;
            }
            this.LastFrameBuildMilliseconds=(float)((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
        }

        // 生成を待つ slot を、要求の順(= 優先度の順)に供給元へ問い合わせる。Ready の Cell は frame の予算の範囲で作る(予算を超えた分は次の frame)。
        // NotProvided の slot だけを返す(heights から作る)。Pending・Unavailable の slot は作らず、次の frame にもう一度問い合わせる。
        private PlanetCellHeightStatus ReadCellHeightInput(in PlanetCellKey key,float priority,out bool hasShading)=>
            this.cellHeights is IPlanetGridHeightSource variable?variable.TryGetRingHeights(this.Selector.Frame(in key),this.GridQuads,priority,this.ringHeights,this.ringShading,out hasShading):
                this.cellHeights.TryGetRingHeights(in key,priority,this.ringHeights,this.ringShading,out hasShading);

        private List<int> PrepareFromHeightSource(IReadOnlyList<int> pendingSlots,long start){
            this.providerSlots.Clear();
            long budget=(long)(this.buildMillisecondsPerFrame*0.001*Stopwatch.Frequency);
            int built=0;
            for(int i=0;i<pendingSlots.Count;i++){
                int slot=pendingSlots[i];
                if(this.IsGenerationInputReady(slot)){continue;}
                if(!this.TryGetSlotFrame(slot,out PlanetCellFrame frame)){continue;}
                if(this.cpuBuildBackend!=PlanetCpuBuildBackend.Legacy&&this.inFlight.Contains(((long)slot<<32)|(uint)this.SlotVersion(slot)))continue;
                // 予算を使い切ったら、供給元の Cell は問い合わせずに待つ(問い合わせで Ready の高さを取り出して捨てない)。
                if(built>0&&Stopwatch.GetTimestamp()-start>budget){if(this.GenerationDiagnosticsEnabled)this.timingBudgetSkipped++;this.ObserveWait(slot,1);continue;}
                PlanetCellKey key=frame.Key;
                long readAt=this.GenerationDiagnosticsEnabled?Stopwatch.GetTimestamp():0;
                PlanetCellHeightStatus status;bool hasShading;
                using(PlanetTerrainGenerationMarkers.Input.Auto())status=this.ReadCellHeightInput(in key,this.IsPredictionOnly(in key)?.1f:pendingSlots.Count-i,out hasShading);
                if(this.GenerationDiagnosticsEnabled){this.timingRead+=Stopwatch.GetTimestamp()-readAt;this.timingReadCount++;if(status==PlanetCellHeightStatus.Ready)this.timingReady++;else if(status==PlanetCellHeightStatus.NotProvided)this.timingNotProvided++;else this.timingPending++;}
                if(status==PlanetCellHeightStatus.NotProvided){this.ObserveWait(slot,3);this.providerSlots.Add(slot);continue;}
                if(status==PlanetCellHeightStatus.Unavailable){this.ObserveWait(slot,5);this.UnavailableCells++;continue;}
                if(status!=PlanetCellHeightStatus.Ready){this.ObserveWait(slot,2);continue;}
                this.ObserveWait(slot,3);
                float skirt=this.Selector.SkirtDepth(key.Level);
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                if(this.cpuBuildBackend!=PlanetCpuBuildBackend.Legacy&&PlanetCellNativeBuild.PlatformSupported){
                    if(this.TryScheduleNative(in frame,slot,hasShading,skirt,new Vector4(s0,t0,size,0)))built++;
                    continue;
                }
                VirtualGeometryPackedVertex[] vertices=this.freeBuffers.Count>0?this.freeBuffers.Pop():new VirtualGeometryPackedVertex[this.builder.SlotVertexCount];
                this.ObserveWait(slot,4);
                bool ok=this.builder.BuildFromHeights(in frame,this.radius,this.ringHeights,hasShading?this.ringShading:default,skirt,new Vector4(s0,t0,size,0),vertices,0,out Vector4 bounds,out double _,out double _);
                if(this.GenerationDiagnosticsEnabled){this.timingMainMath+=this.builder.LastGridTicks+this.builder.LastAssembleTicks;this.timingMainValidate+=this.builder.LastSampleTicks;this.timingMainBuilds++;}
                if(!ok){this.RecycleVertexBuffer(vertices);this.FailedCells++;continue;}
                if(this.slotVertices[slot]!=null){this.RecycleVertexBuffer(this.slotVertices[slot]);}
                this.slotVertices[slot]=vertices;this.slotBounds[slot]=bounds;this.builtVersion[slot]=this.SlotVersion(slot);
                this.LastFrameBuiltCells++;this.BuiltCells++;this.CellsFromHeightSource++;built++;this.ObserveWait(slot,5);
            }
            return this.providerSlots;
        }

        protected override bool IsGenerationInputReady(int slot){
            if(this.IsGpuGenerationInputReady(slot)){return true;}
            return this.builtVersion!=null&&slot>=0&&slot<this.builtVersion.Length&&this.slotVertices[slot]!=null&&this.builtVersion[slot]==this.SlotVersion(slot);
        }

        // 生成した Cell の頂点を、描く Cell と同じ値(Cell の中心の値、帯域制限の間隔、skirt、UV)で作る。
        private bool BuildCell(in PlanetCellFrame frame,VirtualGeometryPackedVertex[] vertices,out Vector4 bounds){
            PlanetCellKey key=frame.Key;
            float spacing=this.Selector.QuadArc(key.Level);
            float skirt=this.Selector.SkirtDepth(key.Level);
            PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
            return this.builder.Build(in frame,this.radius,this.heights,spacing,skirt,new Vector4(s0,t0,size,0),vertices,0,out bounds,out double _,out double _);
        }

        protected override void GenerateSlots(IReadOnlyList<int> slots){
            this.gpuDispatchSlots.Clear();
            for(int i=0;i<slots.Count;i++){
                int slot=slots[i];
                if(this.IsGpuGenerationInputReady(slot)&&!this.HasCpuGenerationInput(slot)){this.gpuDispatchSlots.Add(slot);continue;}
                VirtualGeometryPackedVertex[] vertices=this.slotVertices[slot];
                if(vertices==null){continue;}
                // 頂点は CPU の配列をそのまま pool へ書き、cluster の bounds も CPU で求める(GPU で式を評価しない)。
                using(PlanetTerrainGenerationMarkers.Store.Auto())this.StoreSlot(slot,vertices);
                this.RecordGeneratedCell(slot);
                Vector4 actual=this.slotBounds[slot];actual.w+=this.TerrainQuantizationPadding(slot);this.SetSlotBounds(slot,actual);
                this.slotVertices[slot]=null;this.builtVersion[slot]=-1;
                this.RecycleVertexBuffer(vertices);
            }
            using(PlanetTerrainGenerationMarkers.Dispatch.Auto())this.DispatchGpuGenerationSlots();
        }

        /// <summary>
        /// 接地の計算に使う地形の三角形を作る。点 point(惑星のローカル座標、Logical)のまわり半径 footprint の円板に掛かる階層 level の Cell を、
        /// 描く Cell と同じ値で CPU で作り、三角形(skirt を除く。VirtualGeometryGridLayout と同じ分割)を terrain に足す。
        /// 頂点は point からの相対位置(m、double): Cell の原点 − point を Logical で引いてから double にし、描く float の頂点を足す。
        /// 描く三角形と同じにするには、同じ領域を <see cref="PlanetLayerSource.SetContactRegions"/> で登録しておくこと。
        /// </summary>
        public bool TryBuildContactTerrain(in LogicalVector3 point,float footprint,int level,PlanetTriangleSoup terrain){
            if(terrain==null){throw new ArgumentNullException(nameof(terrain));}
            if(this.Selector==null){return false;}
            int quads=this.GridQuads,side=quads+1;
            var keys=new List<PlanetCellKey>(PlanetCellLocator.KeysAround(in point,footprint,level,this.radius));
            var frames=new PlanetCellFrame[keys.Count];
            for(int i=0;i<keys.Count;i++){frames[i]=this.Selector.Frame(keys[i]);}
            // まだ作っていない Cell を作る（スレッドを使える環境では並列。同じ Cell は描く側とも共有する）。
            var missing=new List<int>();
            for(int i=0;i<keys.Count;i++){if(!this.contactCache.ContainsKey(keys[i])){missing.Add(i);}}
            var built=new VirtualGeometryPackedVertex[keys.Count][];
            bool failed=false;
            IPlanetHeightProvider provider=this.heights;double radiusValue=this.radius;
            // 格子の高さを外から受け取る Cell は、描く Cell と同じ高さで作る(供給元は main thread からだけ呼べるので、ここで先に取り出す)。
            // 届いていない・届かない Cell があれば、偽の高さで作らず接地を失敗にする。
            double[][] streamedHeights=null,streamedShading=null;
            if(this.cellHeights!=null){
                streamedHeights=new double[keys.Count][];streamedShading=new double[keys.Count][];
                foreach(int index in missing){
                    PlanetCellKey wanted=keys[index];
                    PlanetCellHeightStatus status=this.ReadCellHeightInput(in wanted,float.MaxValue*0.5f,out bool hasShading);
                    if(status==PlanetCellHeightStatus.NotProvided){continue;}
                    if(status!=PlanetCellHeightStatus.Ready){return false;}
                    streamedHeights[index]=(double[])this.ringHeights.Clone();
                    streamedShading[index]=hasShading?(double[])this.ringShading.Clone():null;
                }
            }
            void BuildOne(int index){
                PlanetCellKey key=keys[index];
                var cellBuilder=WorkerBuilderForGrid(quads);
                var vertices=new VirtualGeometryPackedVertex[cellBuilder.SlotVertexCount];
                float spacing=this.Selector.QuadArc(key.Level);
                float skirt=this.Selector.SkirtDepth(key.Level);
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                bool ok;
                if(streamedHeights!=null&&streamedHeights[index]!=null){
                    ok=cellBuilder.BuildFromHeights(in frames[index],radiusValue,streamedHeights[index],streamedShading[index],skirt,new Vector4(s0,t0,size,0),vertices,0,out Vector4 _,out double _,out double _);
                }else{
                    ok=cellBuilder.Build(in frames[index],radiusValue,provider,spacing,skirt,new Vector4(s0,t0,size,0),vertices,0,out Vector4 _,out double _,out double _);
                }
                if(!ok){failed=true;return;}
                built[index]=vertices;
            }
            if(this.UsesWorkers&&missing.Count>1){
                System.Threading.Tasks.Parallel.ForEach(missing,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,this.workerCount)},BuildOne);
            }else{
                foreach(int index in missing){BuildOne(index);}
            }
            if(failed){return false;}
            foreach(int index in missing){this.contactCache[keys[index]]=built[index];}
            for(int i=0;i<keys.Count;i++){
                PlanetCellFrame frame=frames[i];
                VirtualGeometryPackedVertex[] vertices=this.contactCache[keys[i]];
                if(!LogicalVector3.TrySubtract(frame.Origin,in point,out LogicalVector3 offset)||
                    !offset.X.TryToDouble(out double ox)||!offset.Y.TryToDouble(out double oy)||!offset.Z.TryToDouble(out double oz)){
                    return false;
                }
                int baseIndex=terrain.Vertices.Count;
                for(int v=0;v<side*side;v++){
                    Vector3 p=vertices[v].Position;
                    terrain.AddVertex(new PlanetDouble3(ox+p.x,oy+p.y,oz+p.z));
                }
                for(int y=0;y<quads;y++){
                    for(int x=0;x<quads;x++){
                        int a=baseIndex+y*side+x,b=a+1,c=a+side,d=c+1;
                        // VirtualGeometryGridLayout と同じ三角形(a, c, b)と(b, c, d)。
                        terrain.AddTriangle(a,c,b);terrain.AddTriangle(b,c,d);
                    }
                }
            }
            return terrain.TriangleCount>0;
        }

        /// <summary>
        /// 点 point(惑星のローカル座標、Logical)の真下(中心からの方向)の地表の高さ(帯域制限なし、R からの高さ、m)。
        /// 接地には使わない(描く三角形は帯域制限した高さで、三角形の内側は線形補間なので)。見積もり・検証用。
        /// </summary>
        public bool TrySampleHeight(in LogicalVector3 point,out double height){
            height=0;
            if(!point.X.TryToDouble(out double x)||!point.Y.TryToDouble(out double y)||!point.Z.TryToDouble(out double z)){return false;}
            double length=Math.Sqrt(x*x+y*y+z*z);
            if(!(length>0)){return false;}
            height=this.heights.SampleHeightMeters(x/length,y/length,z/length,0);
            return !double.IsNaN(height)&&!double.IsInfinity(height);
        }
    }
}
