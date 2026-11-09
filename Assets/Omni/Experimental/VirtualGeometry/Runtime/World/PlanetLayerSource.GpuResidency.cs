using System;
using System.Collections.Generic;

namespace VirtualGeometry.World{
    /// <summary>選択用のresident mirrorを実Layerのslotへ接続する。誤差選択の切替はまだ行わない。</summary>
    public abstract partial class PlanetLayerSource{
        private sealed class GpuResidencyReadOwner{public int Readers;}
        private GpuResidencyReadOwner gpuResidencyReadOwner=new GpuResidencyReadOwner();
        private readonly Dictionary<int,PlanetGpuResidencyMirror> gpuResidencyMirrors=new Dictionary<int,PlanetGpuResidencyMirror>();
        private readonly HashSet<int> gpuResidencyDirty=new HashSet<int>();
        public int GpuResidencyReaders=>gpuResidencyReadOwner.Readers;
        public int GpuResidencyConsumerCount=>gpuResidencyMirrors.Count;
        public string GpuResidencyReason{get;private set;}
        public int LastGpuResidencyTablePatchEntries{get;private set;}
        public int LastGpuResidencyReadyPatchEntries{get;private set;}
        public long GpuResidencyStorageBytes{get{long bytes=0;foreach(var mirror in gpuResidencyMirrors.Values){bytes+=mirror.GpuBytes;}return bytes;}}
        protected override void OnSlotReadinessChanged(int slot){MarkGpuGeometryDirty(slot);if(gpuResidencyMirrors.Count>0){gpuResidencyDirty.Add(slot);}}
        private void MarkPinnedGpuResidencyDirty(){
            MarkPinnedGpuGeometryDirty();
            if(gpuResidencyMirrors.Count==0){return;}
            this.gpuSelectionContactToken=new object();
            foreach(var key in pinned){if(slotByKey.TryGetValue(key,out int slot)){gpuResidencyDirty.Add(slot);}}
        }
        private void SyncGpuResidencySlot(PlanetGpuResidencyMirror mirror,int slot){
            bool assigned=used!=null&&(uint)slot<(uint)used.Length&&used[slot];
            var key=assigned?PlanetGpuKey.FromKey(keyBySlot[slot]):default;
            mirror.Update(slot,key,assigned?(uint)slotVersion[slot]:0,assigned&&IsReady(in keyBySlot[slot]),assigned);
        }
        private void SyncGpuResidencyDirty(){
            foreach(int slot in gpuResidencyDirty){foreach(var mirror in gpuResidencyMirrors.Values){SyncGpuResidencySlot(mirror,slot);}}
            gpuResidencyDirty.Clear();
        }
        private bool TryPrepareGpuResidencyMirror(int consumer,out PlanetGpuResidencyMirror mirror,out string reason){
            reason=null;
            if(!gpuResidencyMirrors.TryGetValue(consumer,out mirror)){
                try{
                    mirror=new PlanetGpuResidencyMirror(PoolCapacity,DeferredGenerationLeases.PoolEpoch);
                    foreach(var pair in slotByKey){SyncGpuResidencySlot(mirror,pair.Value);}
                    gpuResidencyMirrors.Add(consumer,mirror);
                }catch(Exception error){mirror?.Dispose();reason=error.Message;GpuResidencyReason=reason;return false;}
            }
            SyncGpuResidencyDirty();
            return true;
        }
        /// <summary>
        /// consumer別のsnapshotでkey/slot/readyを実GPUへ照合する。callbackはsnapshot時点の結果であり、描画cutの公開ではない。
        /// 戻り値falseではcallbackを呼ばない。trueでは読取り後に1度呼ぶ。Rebuild/無効化後は結果を取消理由付きで返す。
        /// </summary>
        public bool TryProbeGpuResidency(int consumer,IReadOnlyList<PlanetCellKey> queries,Action<PlanetGpuResidentProbeResult[],string> complete,out string reason){
            reason=null;
            if(queries==null||queries.Count<1||queries.Count>4096||complete==null){throw new ArgumentException("Invalid Layer GPU residency query");}
            if(selector==null||DeferredGenerationLeases==null||!isActiveAndEnabled){reason="Layer pool unavailable";GpuResidencyReason=reason;return false;}
            var input=new PlanetGpuKey[queries.Count];for(int i=0;i<input.Length;i++){input[i]=PlanetGpuKey.FromKey(queries[i]);}
            if(!TryPrepareGpuResidencyMirror(consumer,out var mirror,out reason)){return false;}
            var owner=gpuResidencyReadOwner;owner.Readers++;
            try{
                bool accepted=mirror.TryProbe(input,(data,error)=>{
                    try{
                        if(!ReferenceEquals(owner,gpuResidencyReadOwner)||this==null||!isActiveAndEnabled){error="Layer GPU residency snapshot retired";}
                        complete(data,error);
                    }finally{owner.Readers--;}
                },out reason);
                if(!accepted){owner.Readers--;}
                else{LastGpuResidencyTablePatchEntries=mirror.LastTablePatchEntries;LastGpuResidencyReadyPatchEntries=mirror.LastReadyPatchEntries;}
                GpuResidencyReason=reason;return accepted;
            }catch(Exception error){owner.Readers--;reason=error.Message;GpuResidencyReason=reason;return false;}
        }
        /// <summary>使わなくなったCamera等のconsumerを外す。読取り中の資源はcallbackまで保持する。</summary>
        public void ReleaseGpuResidencyConsumer(int consumer){
            if(gpuResidencyMirrors.TryGetValue(consumer,out var mirror)){gpuResidencyMirrors.Remove(consumer);mirror.Dispose();}
        }
        private void ClearGpuResidencyMirrors(){
            foreach(var mirror in gpuResidencyMirrors.Values){mirror.Dispose();}gpuResidencyMirrors.Clear();gpuResidencyDirty.Clear();
            gpuResidencyReadOwner=new GpuResidencyReadOwner();GpuResidencyReason=null;
            LastGpuResidencyTablePatchEntries=0;LastGpuResidencyReadyPatchEntries=0;
        }
        private bool DeferRequestsForGpuResidency(int first){
            if(GpuResidencyReaders==0&&gpuRetirementTracker==null){return false;}
            for(int i=first;i<requestOrder.Count;i++){var request=requestOrder[i];var key=request.Key;Request(in key,request.Value);}
            GpuResidencyReason=gpuRetirementTracker!=null?"waiting for GPU draw retirement approval":"waiting for GPU resident snapshot readers";return true;
        }
    }
}
