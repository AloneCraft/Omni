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
    /// 高さの正本(<see cref="IPlanetHeightProvider"/>、CPU の double)で頂点を作る惑星の地形の Layer。Cell の頂点は CPU で作り(<see cref="PlanetCellMeshBuilder"/>)、
    /// GPU の pool へそのまま送る。描く頂点と、接地の問い合わせ(<see cref="TryBuildContactTerrain"/>)の三角形は同じ配列から作るので bit 単位で一致する。
    /// CPU の時間は frame ごとの予算(<see cref="BuildMillisecondsPerFrame"/>)で区切り、間に合わない Cell は次の frame へ送る(親を描き続ける)。
    /// bounds は CPU が作った頂点から求めるので、GPU からの読み戻しを使わない。
    /// Cell の選択・退避・配置は <see cref="PlanetLayerSource"/>。高さの供給元は <see cref="Configure"/> で渡す(Scene には保存しない)。
    /// </summary>
    [ExecuteAlways]
    public sealed class PlanetHeightTerrainSource:PlanetLayerSource{
        [SerializeField,Min(1)] private float radius=1737400;
        // 中心の方向の地表の高さの絶対値がこれ以上の Cell は、原点を地表の高さまで持ち上げる(頂点の高さ方向の成分を小さく保つ)。
        [SerializeField,Min(0)] private float heightShiftThreshold=1024f;
        [SerializeField,Min(0.1f)] private float buildMillisecondsPerFrame=4f;

        private IPlanetHeightProvider heights=PlanetZeroHeightProvider.Instance;
        private PlanetCellMeshBuilder builder;
        // slot ごとの CPU の頂点(送るまで持つ)と、作ったときの slot の世代。
        private VirtualGeometryPackedVertex[][] slotVertices;
        private Vector4[] slotBounds;
        private int[] builtVersion;
        private readonly Stack<VirtualGeometryPackedVertex[]> freeBuffers=new Stack<VirtualGeometryPackedVertex[]>();
        private readonly Dictionary<PlanetCellKey,VirtualGeometryPackedVertex[]> contactCache=new Dictionary<PlanetCellKey,VirtualGeometryPackedVertex[]>();
        // ワーカースレッドで Cell を作る（供給元がスレッドセーフで、スレッドを使える環境のとき）。結果は main thread が受け取って slot へ渡す。
        private sealed class BuildResult{public int Slot,Version;public VirtualGeometryPackedVertex[] Vertices;public Vector4 Bounds;public bool Ok;}
        private readonly System.Collections.Concurrent.ConcurrentQueue<BuildResult> results=new System.Collections.Concurrent.ConcurrentQueue<BuildResult>();
        private readonly HashSet<long> inFlight=new HashSet<long>();
        private int running;
        private int generation;
        [SerializeField,Min(1)] private int workerCount=6;
        [ThreadStatic] private static PlanetCellMeshBuilder s_ThreadBuilder;

        public override float Radius=>this.radius;
        protected override float SelectionAmplitude{get{
            double maximum=this.heights.MaximumAbsoluteHeightMeters;
            if(double.IsNaN(maximum)||maximum<0){maximum=0;}
            return (float)Math.Min(maximum,this.radius*0.5);
        }}
        protected override string GeneratorResource=>null;
        public IPlanetHeightProvider Heights=>this.heights;
        /// <summary>1 frame に Cell の頂点を CPU で作る時間の上限(ミリ秒)。少なくとも 1 Cell は作る。</summary>
        public float BuildMillisecondsPerFrame{get=>this.buildMillisecondsPerFrame;set=>this.buildMillisecondsPerFrame=Mathf.Max(0.1f,value);}
        /// <summary>CPU で作った Cell の累計と、直近の frame に作った数・かかった時間(診断用)。</summary>
        public int BuiltCells{get;private set;}
        public int LastFrameBuiltCells{get;private set;}
        public float LastFrameBuildMilliseconds{get;private set;}
        /// <summary>入力を作れず(高さが有限でない)描けなかった Cell の累計(0 が正常)。</summary>
        public int FailedCells{get;private set;}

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

        public float HeightShiftThreshold=>this.heightShiftThreshold;

        protected override void OnEnable(){
            base.OnEnable();
            int capacity=this.PoolCapacity;
            this.builder=new PlanetCellMeshBuilder(CellQuads);
            this.slotVertices=new VirtualGeometryPackedVertex[capacity][];
            this.slotBounds=new Vector4[capacity];
            this.builtVersion=new int[capacity];
            for(int i=0;i<capacity;i++){this.builtVersion[i]=-1;}
        }

        protected override void OnDisable(){
            base.OnDisable();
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
        public int CellsInFlight=>this.running;

        private void BuildOnWorker(PlanetCellFrame frame,int slot,int version,int generationAtStart,IPlanetHeightProvider provider,double radiusValue,double spacing,float skirt,Vector4 faceRange){
            try{
                if(s_ThreadBuilder==null){s_ThreadBuilder=new PlanetCellMeshBuilder(CellQuads);}
                var vertices=new VirtualGeometryPackedVertex[s_ThreadBuilder.SlotVertexCount];
                bool ok=s_ThreadBuilder.Build(in frame,radiusValue,provider,spacing,skirt,faceRange,vertices,0,out Vector4 bounds,out double _,out double _);
                if(generationAtStart==Volatile.Read(ref this.generation)){this.results.Enqueue(new BuildResult{Slot=slot,Version=version,Vertices=vertices,Bounds=bounds,Ok=ok});}
            }catch(Exception error){
                UnityEngine.Debug.LogException(error);
                this.results.Enqueue(new BuildResult{Slot=slot,Version=version,Ok=false});
            }finally{
                Interlocked.Decrement(ref this.running);
            }
        }

        private void DrainWorkerResults(){
            while(this.results.TryDequeue(out BuildResult result)){
                this.inFlight.Remove(((long)result.Slot<<32)|(uint)result.Version);
                if(!result.Ok){this.FailedCells++;continue;}
                if(result.Slot<0||this.slotVertices==null||result.Slot>=this.slotVertices.Length||this.SlotVersion(result.Slot)!=result.Version){continue;}
                this.slotVertices[result.Slot]=result.Vertices;this.slotBounds[result.Slot]=result.Bounds;this.builtVersion[result.Slot]=result.Version;
                this.BuiltCells++;this.LastFrameBuiltCells++;
            }
        }

        private readonly struct WorkerCandidate{
            public readonly int Slot,Touched,Position;
            public WorkerCandidate(int slot,int touched,int position){this.Slot=slot;this.Touched=touched;this.Position=position;}
        }
        private readonly List<WorkerCandidate> workerOrder=new List<WorkerCandidate>();
        private static int CompareWorkerCandidates(WorkerCandidate a,WorkerCandidate b){
            int byFrame=b.Touched.CompareTo(a.Touched);
            if(byFrame!=0){return byFrame;}
            return a.Position.CompareTo(b.Position);
        }

        private void PrepareOnWorkers(IReadOnlyList<int> pendingSlots){
            this.DrainWorkerResults();
            int limit=Math.Max(1,this.workerCount);
            // 生成を待つ slot は要求した順に並ぶ。降下のように視点が速く動くと古い要求(もう要らない粗い階層の Cell)が先頭に残り、ワーカーが
            // それを先に作って、いま必要な細かい Cell が遅れる。最後に使った frame が新しい slot から作る(同じ frame の中は要求の順 = 優先度順)。
            this.workerOrder.Clear();
            for(int i=0;i<pendingSlots.Count;i++){this.workerOrder.Add(new WorkerCandidate(pendingSlots[i],this.SlotTouchedFrame(pendingSlots[i]),i));}
            this.workerOrder.Sort(CompareWorkerCandidates);
            for(int i=0;i<this.workerOrder.Count&&this.running<limit;i++){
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
                    this.BuiltCells++;this.LastFrameBuiltCells++;
                    continue;
                }
                float spacing=this.Selector.QuadArc(key.Level);
                float skirt=this.Selector.SkirtDepth(key.Level);
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                Interlocked.Increment(ref this.running);
                IPlanetHeightProvider provider=this.heights;double radiusValue=this.radius;int started=Volatile.Read(ref this.generation);
                var faceRange=new Vector4(s0,t0,size,0);
                ThreadPool.QueueUserWorkItem(_=>this.BuildOnWorker(frame,slot,version,started,provider,radiusValue,spacing,skirt,faceRange));
            }
        }

        protected override void PrepareGenerationInputs(IReadOnlyList<int> pendingSlots){
            this.LastFrameBuiltCells=0;this.LastFrameBuildMilliseconds=0;
            if(this.builder==null||this.Selector==null){return;}
            long start=Stopwatch.GetTimestamp();
            if(this.UsesWorkers){
                this.PrepareOnWorkers(pendingSlots);
                this.LastFrameBuildMilliseconds=(float)((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
                return;
            }
            long budget=(long)(this.buildMillisecondsPerFrame*0.001*Stopwatch.Frequency);
            for(int i=0;i<pendingSlots.Count;i++){
                int slot=pendingSlots[i];
                if(this.IsGenerationInputReady(slot)){continue;}
                if(this.LastFrameBuiltCells>0&&Stopwatch.GetTimestamp()-start>budget){break;}
                if(!this.TryGetSlotFrame(slot,out PlanetCellFrame frame)){continue;}
                VirtualGeometryPackedVertex[] vertices=this.freeBuffers.Count>0?this.freeBuffers.Pop():new VirtualGeometryPackedVertex[this.builder.SlotVertexCount];
                if(!this.BuildCell(in frame,vertices,out Vector4 bounds)){
                    this.freeBuffers.Push(vertices);
                    this.FailedCells++;
                    continue;
                }
                if(this.slotVertices[slot]!=null){this.freeBuffers.Push(this.slotVertices[slot]);}
                this.slotVertices[slot]=vertices;this.slotBounds[slot]=bounds;this.builtVersion[slot]=this.SlotVersion(slot);
                this.LastFrameBuiltCells++;this.BuiltCells++;
            }
            this.LastFrameBuildMilliseconds=(float)((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
        }

        protected override bool IsGenerationInputReady(int slot){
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

        protected override void RecordGeneration(CommandBuffer commands,GraphicsBuffer poolVertices,IReadOnlyList<int> slots){
            int count=this.builder.SlotVertexCount;
            for(int i=0;i<slots.Count;i++){
                int slot=slots[i];
                VirtualGeometryPackedVertex[] vertices=this.slotVertices[slot];
                if(vertices==null){continue;}
                // 頂点は CPU の配列をそのまま送る(GPU で式を評価しない)。送る順は、この後の cluster の bounds の compute と描画より前。
                poolVertices.SetData(vertices,0,slot*count,count);
                this.SetSlotBounds(slot,this.slotBounds[slot]);
                this.slotVertices[slot]=null;this.builtVersion[slot]=-1;
                this.freeBuffers.Push(vertices);
            }
        }

        // bounds は CPU が設定したので、GPU からの読み戻しをしない。
        protected override void OnSlotsGenerated(IReadOnlyList<int> slots){
        }

        protected override void BindGeneration(CommandBuffer commands,ComputeShader shader,int kernel){
        }

        protected override void BindCell(CommandBuffer commands,ComputeShader shader,int slot,in PlanetCellFrame frame){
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
            int side=CellQuads+1;
            var keys=new List<PlanetCellKey>(PlanetCellLocator.KeysAround(in point,footprint,level,this.radius));
            var frames=new PlanetCellFrame[keys.Count];
            for(int i=0;i<keys.Count;i++){frames[i]=this.Selector.Frame(keys[i]);}
            // まだ作っていない Cell を作る（スレッドを使える環境では並列。同じ Cell は描く側とも共有する）。
            var missing=new List<int>();
            for(int i=0;i<keys.Count;i++){if(!this.contactCache.ContainsKey(keys[i])){missing.Add(i);}}
            var built=new VirtualGeometryPackedVertex[keys.Count][];
            bool failed=false;
            IPlanetHeightProvider provider=this.heights;double radiusValue=this.radius;
            void BuildOne(int index){
                PlanetCellKey key=keys[index];
                var cellBuilder=s_ThreadBuilder??=new PlanetCellMeshBuilder(CellQuads);
                var vertices=new VirtualGeometryPackedVertex[cellBuilder.SlotVertexCount];
                float spacing=this.Selector.QuadArc(key.Level);
                float skirt=this.Selector.SkirtDepth(key.Level);
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                if(!cellBuilder.Build(in frames[index],radiusValue,provider,spacing,skirt,new Vector4(s0,t0,size,0),vertices,0,out Vector4 _,out double _,out double _)){failed=true;return;}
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
                for(int y=0;y<CellQuads;y++){
                    for(int x=0;x<CellQuads;x++){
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
