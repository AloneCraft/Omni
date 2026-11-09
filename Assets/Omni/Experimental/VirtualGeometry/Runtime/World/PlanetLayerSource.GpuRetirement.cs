using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.World{
    public abstract partial class PlanetLayerSource{
        private GpuRetirementTracker gpuRetirementTracker;
        private uint gpuRetirementSerial;
        /// <summary>全view共通の追跡所有者。終了はGPU作業の完了後だけ行う。buffer保持とslot解放の許可を区別する。</summary>
        internal sealed class GpuRetirementTracker{
            internal readonly PlanetLayerSource Source;internal readonly uint Epoch;
            private IDisposable retention;internal int Cursor;internal GpuRetirementBatch Pending;
            internal bool Invalidated,Closed;
            internal GpuRetirementTracker(PlanetLayerSource source,uint epoch,IDisposable retention){Source=source;Epoch=epoch;this.retention=retention;}
            internal bool Current=>!Closed&&!Invalidated&&Source!=null&&Source.isActiveAndEnabled&&ReferenceEquals(Source.gpuRetirementTracker,this)&&Source.DeferredGenerationLeases!=null&&Source.DeferredGenerationLeases.PoolEpoch==Epoch;
            /// <summary>callerが全draw/query/取消のqueue完了を確認した後にだけ呼ぶ。</summary>
            internal void DiscardTablesAndCloseAfterGpuFence(){Pending=null;CloseAfterGpuFence();}
            internal void CloseAfterGpuFence(){
                if(Closed){return;}if(Current&&Pending!=null){throw new InvalidOperationException("GPU retirement batch or cancellation is pending");}
                Closed=true;Pending=null;if(Source!=null&&ReferenceEquals(Source.gpuRetirementTracker,this)){Source.gpuRetirementTracker=null;}
                var held=retention;retention=null;held?.Dispose();
            }
        }
        internal readonly struct GpuRetirementEntry{
            internal readonly int Slot,Version,Touched;internal readonly PlanetCellKey Key;
            internal GpuRetirementEntry(int slot,int version,int touched,in PlanetCellKey key){Slot=slot;Version=version;Touched=touched;Key=key;}
        }
        internal sealed class GpuRetirementBatch{
            internal readonly GpuRetirementTracker Owner;internal readonly uint Serial;internal readonly GpuRetirementEntry[] Entries;
            internal uint4[] Cancellations;internal int Stage;
            internal int Count=>Entries.Length;internal uint Epoch=>Owner.Epoch;
            internal GpuRetirementBatch(GpuRetirementTracker owner,uint serial,GpuRetirementEntry[] entries){Owner=owner;Serial=serial;Entries=entries;}
            internal uint4[] BuildOffers(){var result=new uint4[Count];for(int i=0;i<Count;i++){result[i]=new uint4((uint)Entries[i].Slot,(uint)Entries[i].Version,0,0);}return result;}
        }
        internal bool TryBeginGpuRetirementTracking(out GpuRetirementTracker tracker,out string reason){
            tracker=null;reason=null;
            if(gpuRetirementTracker!=null||selector==null||DeferredGenerationLeases==null||!isActiveAndEnabled||GpuResidencyReaders!=0){reason="Layer GPU retirement owner unavailable";return false;}
            if(!TryRetainPoolBuffers(out var retention)){reason="Layer pool buffer retention unavailable";return false;}
            tracker=new GpuRetirementTracker(this,DeferredGenerationLeases.PoolEpoch,retention);gpuRetirementTracker=tracker;return true;
        }
        private void ClearGpuRetirementTracking(){if(gpuRetirementTracker!=null){gpuRetirementTracker.Invalidated=true;gpuRetirementTracker=null;}gpuRetirementSerial=0;}
        private bool CanOfferGpuRetirement(int slot){
            if(used==null||(uint)slot>=(uint)used.Length||!used[slot]||touchedFrame[slot]>=Time.frameCount||IsSlotGenerationPending(slot)){return false;}
            var key=keyBySlot[slot];return key.Level!=0&&!requiredWanted.Contains(key)&&!pinned.Contains(key)&&!pinnedPath.Contains(key)&&!HasAllocatedChild(in key)&&IsReady(in key);
        }
        /// <summary>1回に有限の窓だけを進める。候補はslot順で一意。全cutを読み戻さない。</summary>
        internal bool TryCreateGpuRetirementBatch(GpuRetirementTracker tracker,int offerLimit,int scanLimit,out GpuRetirementBatch batch,out string reason){
            batch=null;reason=null;
            if(tracker==null||!ReferenceEquals(tracker.Source,this)||!tracker.Current||tracker.Pending!=null||GpuResidencyReaders!=0){reason="GPU retirement owner stale or busy";return false;}
            if(offerLimit<1||offerLimit>4096||scanLimit<1||scanLimit>4096){throw new ArgumentOutOfRangeException();}
            if(gpuRetirementSerial==uint.MaxValue){reason="GPU retirement serial exhausted; rebuild required";return false;}
            var entries=new List<GpuRetirementEntry>(Math.Min(offerLimit,PoolCapacity));int scan=Math.Min(scanLimit,PoolCapacity);
            for(int i=0;i<scan&&entries.Count<offerLimit;i++){
                int slot=tracker.Cursor;tracker.Cursor=(slot+1)%PoolCapacity;
                if(CanOfferGpuRetirement(slot)){entries.Add(new GpuRetirementEntry(slot,slotVersion[slot],touchedFrame[slot],in keyBySlot[slot]));}
            }
            if(entries.Count==0){reason="No eligible GPU retirement candidates in scanned window";return false;}
            entries.Sort((a,b)=>a.Slot.CompareTo(b.Slot));batch=new GpuRetirementBatch(tracker,++gpuRetirementSerial,entries.ToArray());tracker.Pending=batch;return true;
        }
        private static bool QueryPacketValid(GpuRetirementBatch batch,uint[] words){
            if(words==null||words.Length!=4+4*batch.Count||words[0]!=0||words[2]!=batch.Epoch||words[3]!=batch.Serial){return false;}
            uint accepted=0;for(int i=0;i<batch.Count;i++){
                int b=4+i*4;var e=batch.Entries[i];uint result=words[b+3];
                if(words[b]!=(uint)e.Slot||words[b+1]!=(uint)e.Version||words[b+2]!=batch.Serial||result<1||result>6){return false;}if(result==1){accepted++;}
            }
            return accepted==words[1];
        }
        private uint4 Cancellation(in GpuRetirementEntry entry){
            bool same=used!=null&&(uint)entry.Slot<(uint)used.Length&&used[entry.Slot]&&slotVersion[entry.Slot]==entry.Version;
            uint ready=same&&IsReady(in keyBySlot[entry.Slot])?(uint)entry.Version:0;
            return new uint4((uint)entry.Slot,(uint)entry.Version,ready,0);
        }
        /// <summary>全camera後の同一queue readbackの完了からだけ呼ぶ。packet全体を検査してからCPU状態を再検査する。</summary>
        internal bool CompleteGpuRetirementAfterFence(GpuRetirementBatch batch,uint[] words,bool readbackError,out int released,out uint4[] cancellations,out string reason){
            released=0;cancellations=Array.Empty<uint4>();reason=null;
            if(batch==null||!ReferenceEquals(batch.Owner.Source,this)||!ReferenceEquals(batch.Owner.Pending,batch)||batch.Stage!=0){reason="GPU retirement batch already consumed or foreign";return false;}
            if(!batch.Owner.Current){batch.Owner.Pending=null;batch.Stage=2;reason="GPU retirement pool retired";return false;}
            bool packetValid=!readbackError&&QueryPacketValid(batch,words);var cancel=new List<uint4>();
            for(int i=0;i<batch.Count;i++){
                var entry=batch.Entries[i];bool accepted=packetValid&&words[7+i*4]==1;
                if(!packetValid){cancel.Add(Cancellation(in entry));continue;}
                if(!accepted){continue;}
                bool safe=GpuResidencyReaders==0&&CanOfferGpuRetirement(entry.Slot)&&slotVersion[entry.Slot]==entry.Version&&touchedFrame[entry.Slot]==entry.Touched&&keyBySlot[entry.Slot].Equals(entry.Key);
                if(!safe){cancel.Add(Cancellation(in entry));continue;}
                slotByKey.Remove(entry.Key);used[entry.Slot]=false;ReleaseSlot(entry.Slot);Evictions++;released++;
            }
            cancellations=cancel.ToArray();batch.Cancellations=cancellations;batch.Stage=cancellations.Length==0?2:1;
            if(batch.Stage==2){batch.Owner.Pending=null;}if(!packetValid){reason="Invalid GPU retirement readback; no slots released";}
            return packetValid;
        }
        /// <summary>CPUで保護した予約の取消も、GPUが完了したことを確認してから次batchを許可する。</summary>
        internal bool CompleteGpuRetirementCancellationAfterFence(GpuRetirementBatch batch,uint[] words,out string reason){
            reason=null;if(batch==null||!ReferenceEquals(batch.Owner.Source,this)||!ReferenceEquals(batch.Owner.Pending,batch)||batch.Stage!=1){reason="GPU cancellation batch unavailable";return false;}
            if(!batch.Owner.Current){batch.Owner.Pending=null;batch.Stage=2;reason="GPU cancellation pool retired";return false;}
            int count=batch.Cancellations.Length;
            if(words==null||words.Length!=4+4*count||words[0]!=0||words[2]!=batch.Epoch||words[3]!=batch.Serial){reason="Invalid GPU cancellation header";return false;}
            uint cancelled=0;for(int i=0;i<count;i++){
                int b=4+i*4;var offer=batch.Cancellations[i];uint result=words[b+3];
                if(words[b]!=offer.x||words[b+1]!=offer.y||words[b+2]!=batch.Serial||(result!=7&&result!=8&&result!=4)){reason="Invalid GPU cancellation entry";return false;}if(result==7){cancelled++;}
            }
            if(words[1]!=cancelled){reason="Invalid GPU cancellation count";return false;}
            batch.Owner.Pending=null;batch.Stage=2;return true;
        }
    }
}
