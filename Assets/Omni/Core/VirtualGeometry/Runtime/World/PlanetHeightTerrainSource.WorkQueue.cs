using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
namespace VirtualGeometry.World{
    public sealed partial class PlanetHeightTerrainSource{
        private sealed class WorkerWork{
            public PlanetCellFrame Frame;public int Slot,Version,Generation,Quads;public IPlanetHeightProvider Provider;public double Radius,Spacing;public float Skirt;public Vector4 Range;public bool Prepared;public long QueuedAt;public PlanetCpuBuildBackend Backend;
            public CancellationTokenSource Cancellation=new CancellationTokenSource();public long Id=>((long)this.Slot<<32)|(uint)this.Version;
        }
        private readonly object workerQueueGate=new object();
        private readonly Queue<WorkerWork> workerQueue=new Queue<WorkerWork>();
        private readonly Dictionary<long,WorkerWork> queuedAndRunning=new Dictionary<long,WorkerWork>();
        private readonly List<int> demandSlots=new List<int>();
        private int workerConsumers;
        public int QueuedWorkerCells{get{lock(this.workerQueueGate)return this.workerQueue.Count;}}
        public long CancelledWorkerCells=>Interlocked.Read(ref this.cancelledWorkerCells);
        private long cancelledWorkerCells;
        private static long activeWorkerRequests;
        public static long ActiveWorkerRequests=>Interlocked.Read(ref activeWorkerRequests)+PlanetSphereFramePreparer.ActiveWorkers;
        private IReadOnlyList<int> OrderCurrentDemand(IReadOnlyList<int> pending){
            if(!this.VisibleGenerationFirst)return pending;
            this.demandSlots.Clear();int best=3;
            foreach(int slot in pending){int rank=this.GenerationDemandRank(slot);if(rank==3){if(this.slotVertices!=null&&this.slotVertices[slot]!=null){this.slotVertices[slot]=null;this.builtVersion[slot]=-1;}continue;}if(this.IsGenerationInputReady(slot))continue;this.demandSlots.Add(slot);best=Math.Min(best,rank);}
            // 描画の細分化が残る間は、任意の遠方計算へ先にworkerを使わない。
            if(best<=1)this.demandSlots.RemoveAll(slot=>this.GenerationDemandRank(slot)>1);
            this.demandSlots.Sort((a,b)=>{int rank=this.GenerationDemandRank(a).CompareTo(this.GenerationDemandRank(b));return rank!=0?rank:this.SlotTouchedFrame(b).CompareTo(this.SlotTouchedFrame(a));});
            lock(this.workerQueueGate)foreach(var work in this.queuedAndRunning.Values)if(work.Generation!=this.generation||this.SlotVersion(work.Slot)!=work.Version||this.GenerationDemandRank(work.Slot)==3)work.Cancellation.Cancel();
            foreach(var pair in new List<KeyValuePair<long,NativeRequest>>(this.nativeRequests))if(this.GenerationDemandRank(pair.Value.Slot)==3){pair.Value.Lease.Retire();this.nativeRequests.Remove(pair.Key);this.inFlight.Remove(pair.Key);this.NativeDiscarded++;}
            return this.demandSlots;
        }
        private void EnqueueWorker(WorkerWork work){
            Interlocked.Increment(ref activeWorkerRequests);
            lock(this.workerQueueGate){this.queuedAndRunning.Add(work.Id,work);this.workerQueue.Enqueue(work);}
            this.StartWorkerConsumers();
        }
        private void StartWorkerConsumers(){
            lock(this.workerQueueGate){
                // Nativeは別の有界段階。完了未回収のleaseで入力workerまで停止させない。
                int limit=Math.Max(0,this.workerCount-Math.Max(0,Volatile.Read(ref this.running)-this.workerConsumers));
                while(this.workerQueue.Count>0&&this.workerConsumers<limit){this.workerConsumers++;Interlocked.Increment(ref this.running);ThreadPool.QueueUserWorkItem(_=>this.ConsumeWorkers());}
            }
        }
        private void ConsumeWorkers(){
            while(true){
                WorkerWork work;
                lock(this.workerQueueGate){if(this.workerQueue.Count==0){this.workerConsumers--;Interlocked.Decrement(ref this.running);return;}work=this.workerQueue.Dequeue();}
                try{this.BuildOnWorker(work.Frame,work.Slot,work.Version,work.Generation,work.Provider,work.Radius,work.Spacing,work.Skirt,work.Range,work.Quads,work.Prepared,work.QueuedAt,work.Cancellation.Token,false,work.Backend);}
                finally{lock(this.workerQueueGate){this.queuedAndRunning.Remove(work.Id);work.Cancellation.Dispose();Interlocked.Decrement(ref activeWorkerRequests);}}
            }
        }
        private void CancelWorkerQueue(){
            this.framePreparer.Reset();
            lock(this.workerQueueGate){
                foreach(var work in this.queuedAndRunning.Values)work.Cancellation.Cancel();
                while(this.workerQueue.Count>0){var work=this.workerQueue.Dequeue();this.queuedAndRunning.Remove(work.Id);work.Cancellation.Dispose();Interlocked.Decrement(ref activeWorkerRequests);}
            }
        }
    }
}
