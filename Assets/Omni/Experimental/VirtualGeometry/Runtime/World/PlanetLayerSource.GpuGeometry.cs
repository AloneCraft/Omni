using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>生成に使ったframe/boundsからGPU record用metadataを差分で供給する。描画leaseの取得ではない。</summary>
    public abstract partial class PlanetLayerSource{
        private readonly Dictionary<int,PlanetGpuGeometryJournal> gpuGeometryJournals=new Dictionary<int,PlanetGpuGeometryJournal>();
        private readonly HashSet<int> gpuGeometryDirty=new HashSet<int>();
        private readonly List<PlanetGpuGeometryPatchEntry> gpuGeometryScratch=new List<PlanetGpuGeometryPatchEntry>();
        private void MarkGpuGeometryDirty(int slot){
            if(gpuGeometryJournals.Count==0||keyBySlot==null||(uint)slot>=(uint)keyBySlot.Length){return;}
            gpuGeometryDirty.Add(slot);var key=keyBySlot[slot];
            if(key.Level>=GpuMaximumLevel){return;}
            for(int c=0;c<4;c++){if(slotByKey.TryGetValue(key.Child(c),out int child)){gpuGeometryDirty.Add(child);}}
        }
        private void MarkPinnedGpuGeometryDirty(){
            if(gpuGeometryJournals.Count==0){return;}
            foreach(var key in pinned){if(slotByKey.TryGetValue(key,out int slot)){MarkGpuGeometryDirty(slot);}}
        }
        private bool TryBuildGpuGeometry(int slot,out PlanetGpuGeometryPatchEntry entry,out string reason){
            entry=new PlanetGpuGeometryPatchEntry{Slot=(uint)slot};reason=null;
            if(!used[slot]){return true;}
            var key=keyBySlot[slot];var frame=cellFrames[slot];bool ready=IsReady(in key);float quad=selector.QuadArc(key.Level);
            if(!float.IsFinite(frame.HeightShift)||!float.IsFinite(quad)||quad<=0){reason="GPU geometry frame unavailable";return false;}
            var bounds=ready?actualBounds[slot]:Vector4.zero;
            if(ready&&(!actualValid[slot]||!float.IsFinite(bounds.x)||!float.IsFinite(bounds.y)||!float.IsFinite(bounds.z)||!float.IsFinite(bounds.w)||bounds.w<0)){
                reason="Ready GPU geometry has invalid bounds";return false;
            }
            uint generation=(uint)slotVersion[slot];bool exact=key.Level==0||pinned.Contains(key);
            var value=new PlanetGpuSlotGeometry{Bounds=bounds,Metrics=new Vector4(frame.HeightShift,quad,0,exact?3:0),Identity=new uint4(generation,DeferredGenerationLeases.PoolEpoch,0,0)};
            if(key.Level>0&&slotByKey.TryGetValue(key.Parent(),out int parent)){
                if(!LogicalVector3.TrySubtract(cellFrames[parent].Origin,frame.Origin,out var difference)||!difference.TryToFloat3(out float3 offset)||
                    !float.IsFinite(offset.x)||!float.IsFinite(offset.y)||!float.IsFinite(offset.z)){reason="GPU geometry parent origin unavailable";return false;}
                value.ParentOffset=new Vector4(offset.x,offset.y,offset.z,0);value.Identity.z=(uint)parent+1;value.Identity.w=(uint)slotVersion[parent];
            }
            entry.Geometry=value;entry.Ready=ready?generation:0;return true;
        }
        /// <summary>consumerごとの差分を取得する。初回は全slot、以後は変更slotだけ。失敗ではpacketを返さない。</summary>
        internal bool TryGetGpuGeometryPatch(int consumer,out PlanetGpuGeometryPatch patch,out string reason){
            patch=null;reason=null;
            if(selector==null||used==null||DeferredGenerationLeases==null||!isActiveAndEnabled){reason="Layer geometry pool unavailable";return false;}
            if(!gpuGeometryJournals.TryGetValue(consumer,out var journal)){
                var initial=new PlanetGpuGeometryJournal(PoolCapacity,DeferredGenerationLeases.PoolEpoch);
                foreach(var pair in slotByKey){if(!TryBuildGpuGeometry(pair.Value,out var entry,out reason)){return false;}initial.Update(pair.Value,in entry.Geometry,entry.Ready);}
                journal=initial;gpuGeometryJournals.Add(consumer,journal);
            }
            // 全dirtyの正本を先に検査する。途中の失敗で一部だけを転送可能にしない。
            gpuGeometryScratch.Clear();
            foreach(int slot in gpuGeometryDirty){if(!TryBuildGpuGeometry(slot,out var entry,out reason)){return false;}gpuGeometryScratch.Add(entry);}
            foreach(var entry in gpuGeometryScratch){foreach(var target in gpuGeometryJournals.Values){target.Update((int)entry.Slot,in entry.Geometry,entry.Ready);}}
            gpuGeometryDirty.Clear();gpuGeometryScratch.Clear();patch=journal.BuildPatch();return true;
        }
        internal bool AcknowledgeGpuGeometryPatch(int consumer,PlanetGpuGeometryPatch patch)=>gpuGeometryJournals.TryGetValue(consumer,out var journal)&&journal.Acknowledge(patch);
        private long nextOwnedGpuGeometryConsumer=int.MinValue;
        internal bool TryCreateGpuGeometryConsumer(out int consumer,out PlanetGpuGeometryPatch patch,out string reason){
            consumer=0;patch=null;reason=null;
            while(nextOwnedGpuGeometryConsumer<=int.MaxValue){
                int candidate=(int)nextOwnedGpuGeometryConsumer++;if(gpuGeometryJournals.ContainsKey(candidate)){continue;}
                if(!TryGetGpuGeometryPatch(candidate,out patch,out reason)){return false;}consumer=candidate;return true;
            }
            reason="GPU geometry consumer identity exhausted";return false;
        }
        internal void ReleaseGpuGeometryConsumer(int consumer){gpuGeometryJournals.Remove(consumer);if(gpuGeometryJournals.Count==0){gpuGeometryDirty.Clear();gpuGeometryScratch.Clear();}}
        private void ClearGpuGeometryJournals(){gpuGeometryJournals.Clear();gpuGeometryDirty.Clear();gpuGeometryScratch.Clear();}
        /// <summary>固定slotの現在viewでの原点差。pool slotで索引するexact bufferへ書く値を返す。</summary>
        internal bool TryGetGpuExactOrigin(in PlanetCellKey key,in LogicalVector3 drawOrigin,uint view,uint anchorRevision,out int slot,out PlanetGpuExactOrigin exact,out string reason){
            slot=-1;exact=default;reason=null;
            if(view==0||anchorRevision==0){reason="Invalid exact origin view stamp";return false;}
            if(selector==null||!slotByKey.TryGetValue(key,out slot)||!IsReady(in key)){reason="Exact origin slot not ready";return false;}
            if(key.Level!=0&&!pinned.Contains(key)){reason="Exact origin requires a fixed root/contact cell";return false;}
            if(!LogicalVector3.TrySubtract(cellFrames[slot].Origin,drawOrigin,out var delta)||!delta.TryToFloat3(out float3 value)||
                !float.IsFinite(value.x)||!float.IsFinite(value.y)||!float.IsFinite(value.z)){reason="Exact Logical origin difference unavailable";return false;}
            exact=new PlanetGpuExactOrigin{FromDraw=new Vector4(value.x,value.y,value.z,0),Identity=new uint4((uint)slotVersion[slot],DeferredGenerationLeases.PoolEpoch,view,anchorRevision)};
            return true;
        }
    }
}
