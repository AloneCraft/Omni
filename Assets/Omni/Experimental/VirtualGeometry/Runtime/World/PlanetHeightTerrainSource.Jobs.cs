using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using LogicalScalar=global::Omni.Logical.Scalar;
namespace VirtualGeometry.World{
    public enum PlanetCpuBuildBackend{Legacy,Jobs,JobsManaged}
    public sealed partial class PlanetHeightTerrainSource{
        private sealed class NativeRequest{public int Slot,Version,Generation;public PlanetCellKey Key;public GraphicsBuffer Pool;public PlanetCellNativeBuild Lease;public bool FromGrid;}
        private readonly Dictionary<long,NativeRequest> nativeRequests=new Dictionary<long,NativeRequest>();
        private PlanetCpuBuildBackend cpuBuildBackend;
        public static bool CanUseBurstJobs=>PlanetCellNativeBuild.PlatformSupported&&Unity.Burst.BurstCompiler.IsEnabled;
        private readonly PlanetSphereFramePreparer framePreparer=new PlanetSphereFramePreparer();
        public bool UseAsyncFramePreparation{get;set;}=true;
        public int FramePreparationCompleted{get;private set;}public int FramePreparationFailures{get;private set;}
        private bool UsesAsyncFrames=>this.UseAsyncFramePreparation&&this.VisibleGenerationFirst&&this.cpuBuildBackend!=PlanetCpuBuildBackend.Legacy&&this.UsesWorkers&&PlanetCellNativeBuild.PlatformSupported;
        protected override void BeginRequestFramePreparation(IReadOnlyList<KeyValuePair<PlanetCellKey,float>> requests,int limit){
            if(this.UsesAsyncFrames)this.framePreparer.Retain(requests,limit,this.generation,this.Selector.LogicalRadius);
            else this.framePreparer.Reset();
        }
        protected override bool TryGetRequestFrame(in PlanetCellKey key,out PlanetCellFrame frame){
            if(!this.UsesAsyncFrames)return base.TryGetRequestFrame(in key,out frame);
            if(this.Selector.TryGetCachedFrame(in key,out frame))return true;
            if(!this.framePreparer.TryTake(in key,this.generation,out var sphere,out var error)){this.framePreparer.Request(in key,this.generation,this.Selector.LogicalRadius);return false;}
            if(error!=null){this.FramePreparationFailures++;UnityEngine.Debug.LogWarning("[VG] Logical frame worker failed; using normal frame construction: "+error.Message,this);return base.TryGetRequestFrame(in key,out frame);}
            frame=this.Selector.AdoptSphereFrame(in sphere);this.FramePreparationCompleted++;return true;
        }
        /// <summary>配列の組立と既知の増幅noiseのbackend。managed基底の取得はworkerに残す。</summary>
        public PlanetCpuBuildBackend CpuBuildBackend{get=>this.cpuBuildBackend;set{if(this.cpuBuildBackend==value)return;this.CancelWorkerQueue();System.Threading.Interlocked.Increment(ref this.generation);while(this.results.TryDequeue(out _)){}this.inFlight.Clear();this.CancelNativeBuilds();PlanetCellNativeBuild.UnregisterPump(this.PumpNativePipeline);this.cpuBuildBackend=value;if(value!=PlanetCpuBuildBackend.Legacy&&this.isActiveAndEnabled)PlanetCellNativeBuild.RegisterPump(this.PumpNativePipeline);}}
        public int NativeSubmitted{get;private set;}public int NativeCompleted{get;private set;}public int NativeDiscarded{get;private set;}public int NativeBurstCompleted{get;private set;}public int NativeAdmissionWaits{get;private set;}
        public double NativeRecoveryMilliseconds{get;private set;}
        public int NativeProviderSubmitted{get;private set;}
        private void PumpNativePipeline(){if(!this.isActiveAndEnabled)return;this.DrainWorkerResults();this.DrainNativeBuilds();}
        private bool TryScheduleNative(in PlanetCellFrame frame,int slot,bool shading,float skirt,Vector4 range){
            if(!PlanetCellNativeBuild.CanAllocate||this.inFlight.Count>=(this.VisibleGenerationFirst?24:Math.Max(1,this.workerCount))){this.NativeAdmissionWaits++;return false;}
            int version=this.SlotVersion(slot);long id=((long)slot<<32)|(uint)version;
            if(this.inFlight.Contains(id))return true;
            var lease=new PlanetCellNativeBuild(in frame,this.GridQuads,this.radius,this.ringHeights,shading?this.ringShading:ReadOnlySpan<double>.Empty,skirt,range,this.cpuBuildBackend==PlanetCpuBuildBackend.Jobs);
            this.nativeRequests.Add(id,new NativeRequest{Slot=slot,Version=version,Generation=this.generation,Key=frame.Key,Pool=this.PoolVertices,Lease=lease,FromGrid=true});this.inFlight.Add(id);this.NativeSubmitted++;this.ObserveWait(slot,4);
            return true;
        }
        private void DrainNativeBuilds(){
            foreach(var pair in new List<KeyValuePair<long,NativeRequest>>(this.nativeRequests)){
                var request=pair.Value;if(!request.Lease.IsCompleted&&!request.Lease.IsDisposed)continue;
                bool valid=request.Generation==this.generation&&this.slotVertices!=null&&request.Slot<this.slotVertices.Length&&ReferenceEquals(request.Pool,this.PoolVertices)&&this.SlotVersion(request.Slot)==request.Version;
                long start=Stopwatch.GetTimestamp();
                try{
                    if(!valid||request.Lease.IsDisposed){this.NativeDiscarded++;continue;}
                    var reuse=this.freeBuffers.Count>0?this.freeBuffers.Pop():null;
                    if(request.Lease.TryCollect(out var vertices,out var result,reuse)&&result.Ok!=0){
                        if(this.slotVertices[request.Slot]!=null)this.RecycleVertexBuffer(this.slotVertices[request.Slot]);
                        this.slotVertices[request.Slot]=vertices;this.slotBounds[request.Slot]=result.Bounds;this.builtVersion[request.Slot]=request.Version;
                        this.BuiltCells++;if(request.FromGrid)this.CellsFromHeightSource++;this.LastFrameBuiltCells++;this.NativeCompleted++;this.ObserveWait(request.Slot,5);if(result.IsBurst!=0)this.NativeBurstCompleted++;
                    }else{if(reuse!=null)this.RecycleVertexBuffer(reuse);this.FailedCells++;}
                }finally{request.Lease.Dispose();this.inFlight.Remove(pair.Key);this.nativeRequests.Remove(pair.Key);this.NativeRecoveryMilliseconds+=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;}
            }
        }
        private void CancelNativeBuilds(){foreach(var pair in this.nativeRequests){pair.Value.Lease.Retire();this.inFlight.Remove(pair.Key);this.NativeDiscarded++;}this.nativeRequests.Clear();}
    }

    /// <summary>純粋なLogical球面座標の有界準備。高さ、selector、poolへworkerから触れない。</summary>
    internal sealed class PlanetSphereFramePreparer{
        internal const int Capacity=128;
        private sealed class Entry{public PlanetCellKey Key;public LogicalScalar Radius;public int Generation;public PlanetCellFrame Frame;public Exception Error;public bool Ready;}
        private readonly object gate=new object();
        private readonly Dictionary<PlanetCellKey,Entry> entries=new Dictionary<PlanetCellKey,Entry>();
        private readonly Queue<Entry> queue=new Queue<Entry>();
        private readonly HashSet<PlanetCellKey> interest=new HashSet<PlanetCellKey>();
        private readonly Func<PlanetCellKey,LogicalScalar,PlanetCellFrame> build;
        private bool running;
        private static long activeWorkers;
        internal static long ActiveWorkers=>System.Threading.Interlocked.Read(ref activeWorkers);
        internal int PendingCount{get{lock(this.gate)return this.entries.Count;}}
        internal bool IsRunning{get{lock(this.gate)return this.running;}}
        private static readonly Unity.Profiling.ProfilerMarker WorkerMarker=new Unity.Profiling.ProfilerMarker("Omni.Terrain.Frame.Worker");
        internal PlanetSphereFramePreparer(Func<PlanetCellKey,LogicalScalar,PlanetCellFrame> build=null){this.build=build??Create;}
        private static PlanetCellFrame Create(PlanetCellKey key,LogicalScalar radius){
            if(!PlanetCellFrame.TryCreate(in key,in radius,out var frame))throw new InvalidOperationException("Cannot construct Logical sphere frame: "+key);
            return frame;
        }
        internal void Retain(IReadOnlyList<KeyValuePair<PlanetCellKey,float>> requests,int limit,int generation,LogicalScalar radius){
            lock(this.gate){
                this.interest.Clear();for(int i=0;i<requests.Count&&i<limit;i++)this.interest.Add(requests[i].Key);
                var remove=new List<PlanetCellKey>();foreach(var pair in this.entries)if(pair.Value.Generation!=generation||!pair.Value.Radius.Equals(radius)||!this.interest.Contains(pair.Key))remove.Add(pair.Key);
                foreach(var key in remove)this.entries.Remove(key);
                int count=this.queue.Count;for(int i=0;i<count;i++){var entry=this.queue.Dequeue();if(this.IsCurrent(entry))this.queue.Enqueue(entry);}
            }
        }
        internal void Request(in PlanetCellKey key,int generation,LogicalScalar radius){
            lock(this.gate){
                if(this.entries.ContainsKey(key)||this.entries.Count>=Capacity)return;
                var entry=new Entry{Key=key,Radius=radius,Generation=generation};this.entries.Add(key,entry);this.queue.Enqueue(entry);
                if(this.running)return;
                this.running=true;System.Threading.Interlocked.Increment(ref activeWorkers);
                System.Threading.ThreadPool.QueueUserWorkItem(_=>this.Run());
            }
        }
        internal bool TryTake(in PlanetCellKey key,int generation,out PlanetCellFrame frame,out Exception error){
            lock(this.gate){
                frame=default;error=null;
                if(!this.entries.TryGetValue(key,out var entry)||entry.Generation!=generation||!entry.Ready)return false;
                this.entries.Remove(key);frame=entry.Frame;error=entry.Error;return true;
            }
        }
        internal void Reset(){lock(this.gate){this.entries.Clear();this.queue.Clear();this.interest.Clear();}}
        private bool IsCurrent(Entry entry)=>this.entries.TryGetValue(entry.Key,out var current)&&ReferenceEquals(current,entry);
        private void Run(){
            try{
                while(true){
                    Entry entry;
                    lock(this.gate){if(this.queue.Count==0){this.running=false;return;}entry=this.queue.Dequeue();if(!this.IsCurrent(entry))continue;}
                    PlanetCellFrame frame=default;Exception error=null;
                    try{using(WorkerMarker.Auto())frame=this.build(entry.Key,entry.Radius);}catch(Exception failure){error=failure;}
                    lock(this.gate){if(this.IsCurrent(entry)){entry.Frame=frame;entry.Error=error;entry.Ready=true;}}
                }
            }finally{System.Threading.Interlocked.Decrement(ref activeWorkers);}
        }
    }
}
