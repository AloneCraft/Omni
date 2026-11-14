using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace VirtualGeometry.World{
    public enum PlanetGpuTableUpdate{Added,Updated,Unchanged,Full,SlotInUse}
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuResidentPatchEntry{
        public const int Stride=52;
        public PlanetGpuResidentEntry Entry;
        public uint Index;
    }
    /// <summary>確定したrevisionの転送データ。作成後にproducerが更新しても内容は変わらない。</summary>
    public sealed class PlanetGpuTablePatch{
        private readonly int[] indices;
        private readonly PlanetGpuResidentEntry[] entries;
        public ReadOnlySpan<int> Indices=>indices;
        public ReadOnlySpan<PlanetGpuResidentEntry> Entries=>entries;
        public readonly long Revision;
        public readonly int Count,MaximumProbeLength;
        public readonly bool FullUpload;
        internal readonly object Owner;
        internal PlanetGpuTablePatch(object owner,long revision,int count,int probe,bool full,int[] indices,PlanetGpuResidentEntry[] entries){
            Owner=owner;Revision=revision;Count=count;MaximumProbeLength=probe;FullUpload=full;this.indices=indices;this.entries=entries;
        }
        /// <summary>1回の転送とGPU scatterに使うpacket。実運用のarray再利用とfenceはcontroller側で扱う。</summary>
        public PlanetGpuResidentPatchEntry[] CreateScatterEntries(){
            var result=new PlanetGpuResidentPatchEntry[entries.Length];
            for(int i=0;i<result.Length;i++){result[i]=new PlanetGpuResidentPatchEntry{Entry=entries[i],Index=(uint)indices[i]};}
            return result;
        }
    }
    /// <summary>1つのGPU表向けのCPU差分producer。pool回収やfenceの所有者ではない。複数GPU複製には別のack/journalが必要。</summary>
    public sealed class PlanetGpuResidencyBuilder{
        private readonly PlanetGpuResidentEntry[] entries;
        private readonly Dictionary<uint,PlanetGpuKey> slots=new Dictionary<uint,PlanetGpuKey>();
        private readonly HashSet<int> dirty=new HashSet<int>();
        private readonly uint epoch;
        private readonly int poolCapacity,maximumCount;
        private long revision;
        private bool initialUploadAcknowledged;
        public int Count=>slots.Count;
        public int Capacity=>entries.Length;
        public int MaximumProbeLength{get;private set;}
        public PlanetGpuResidencyBuilder(int capacity,int poolCapacity,uint epoch){
            if(capacity<2||(capacity&(capacity-1))!=0||(long)capacity*48>128L*1024*1024||poolCapacity<=0||epoch==0){throw new ArgumentOutOfRangeException();}
            entries=new PlanetGpuResidentEntry[capacity];this.poolCapacity=poolCapacity;this.epoch=epoch;
            maximumCount=(int)Math.Min(poolCapacity,(long)capacity*7/10); // probeが長くなる前にproducer側で停止する。
        }
        private int Find(PlanetGpuKey key){
            if(!key.IsCanonical){throw new ArgumentException("Noncanonical resident key.",nameof(key));}
            int home=(int)(key.Hash32()&(uint)(entries.Length-1));
            for(int p=0;p<MaximumProbeLength;p++){
                int index=(home+p)&(entries.Length-1);var e=entries[index];if(e.Occupied==0){return -1;}if(e.Key.Equals(key)){return index;}
            }
            return -1;
        }
        public bool TryGet(PlanetGpuKey key,out PlanetGpuResidentEntry entry){int index=Find(key);entry=index>=0?entries[index]:default;return index>=0;}
        public PlanetGpuTableUpdate Upsert(PlanetGpuResidentEntry value){
            if(!value.Key.IsCanonical||value.Occupied!=1||value.Generation==0||value.Epoch!=epoch||value.Slot>=(uint)poolCapacity){throw new ArgumentException("Invalid resident entry.",nameof(value));}
            int existing=Find(value.Key);
            if(slots.TryGetValue(value.Slot,out var occupying)&&!occupying.Equals(value.Key)){return PlanetGpuTableUpdate.SlotInUse;}
            if(existing>=0){
                var old=entries[existing];
                if(old.Slot==value.Slot&&old.Generation==value.Generation){return PlanetGpuTableUpdate.Unchanged;}
                slots.Remove(old.Slot);slots[value.Slot]=value.Key;entries[existing]=value;dirty.Add(existing);revision++;return PlanetGpuTableUpdate.Updated;
            }
            if(Count>=maximumCount){return PlanetGpuTableUpdate.Full;}
            int home=(int)(value.Key.Hash32()&(uint)(entries.Length-1));
            for(int p=0;p<entries.Length;p++){
                int index=(home+p)&(entries.Length-1);if(entries[index].Occupied!=0){continue;}
                entries[index]=value;slots.Add(value.Slot,value.Key);dirty.Add(index);MaximumProbeLength=Math.Max(MaximumProbeLength,p+1);revision++;return PlanetGpuTableUpdate.Added;
            }
            throw new InvalidOperationException("Resident-table occupancy invariant failed.");
        }
        public bool Remove(PlanetGpuKey key){
            int hole=Find(key);if(hole<0){return false;}slots.Remove(entries[hole].Slot);int mask=entries.Length-1,scan=(hole+1)&mask;
            while(entries[scan].Occupied!=0){
                var candidate=entries[scan];int home=(int)(candidate.Key.Hash32()&(uint)mask);
                if(((hole-home)&mask)<((scan-home)&mask)){entries[hole]=candidate;dirty.Add(hole);hole=scan;}
                scan=(scan+1)&mask;
            }
            entries[hole]=default;dirty.Add(hole);revision++;return true;
        }
        public PlanetGpuTablePatch BuildPatch(){
            bool full=!initialUploadAcknowledged;var indices=new int[full?entries.Length:dirty.Count];
            if(full){for(int i=0;i<indices.Length;i++){indices[i]=i;}}
            else{dirty.CopyTo(indices);Array.Sort(indices);}
            var values=new PlanetGpuResidentEntry[indices.Length];for(int i=0;i<indices.Length;i++){values[i]=entries[indices[i]];}
            return new PlanetGpuTablePatch(this,revision,Count,MaximumProbeLength,full,indices,values);
        }
        /// <summary>転送先への適用が確定した同じrevisionだけをackする。古いackは未転送の変更を消さない。</summary>
        public bool Acknowledge(PlanetGpuTablePatch patch){
            if(patch==null){throw new ArgumentNullException(nameof(patch));}
            if(!ReferenceEquals(patch.Owner,this)){throw new ArgumentException("Patch belongs to another resident table.",nameof(patch));}
            if(patch.Revision!=revision){return false;}initialUploadAcknowledged=true;dirty.Clear();return true;
        }
    }
}
