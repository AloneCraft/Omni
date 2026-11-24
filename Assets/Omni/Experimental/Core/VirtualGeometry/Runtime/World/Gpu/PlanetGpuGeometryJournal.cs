using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>geometryとreadyを同じ世代で適用する、slot順の差分packet。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PlanetGpuGeometryPatchEntry{
        internal const int Stride=72;
        internal uint Slot,Ready;
        internal PlanetGpuSlotGeometry Geometry;
    }
    /// <summary>1 consumerの差分。取得後の更新を旧ackで消さず、別consumerのackも受理しない。</summary>
    internal sealed class PlanetGpuGeometryPatch{
        internal readonly object Owner;
        internal readonly long Revision;
        internal readonly uint Epoch;
        internal readonly PlanetGpuGeometryPatchEntry[] Entries;
        internal PlanetGpuGeometryPatch(object owner,long revision,uint epoch,PlanetGpuGeometryPatchEntry[] entries){Owner=owner;Revision=revision;Epoch=epoch;Entries=entries;}
    }
    /// <summary>生成されたslotの正本と未転送の変更を保持する。初回だけ未使用slotもゼロで埋める。</summary>
    internal sealed class PlanetGpuGeometryJournal{
        private readonly object owner=new object();
        private readonly PlanetGpuSlotGeometry[] geometry;
        private readonly uint[] ready;
        private readonly long[] revisions;
        private readonly HashSet<int> dirty=new HashSet<int>();
        private long revision;
        private PlanetGpuGeometryPatch emptyPatch;
        internal uint Epoch{get;}
        internal int Capacity=>geometry.Length;
        internal int DirtyCount=>dirty.Count;
        internal PlanetGpuGeometryJournal(int capacity,uint epoch){
            if(capacity<1||capacity*64L>128L*1024*1024||epoch==0){throw new ArgumentOutOfRangeException();}
            Epoch=epoch;geometry=new PlanetGpuSlotGeometry[capacity];ready=new uint[capacity];revisions=new long[capacity];
            for(int i=0;i<capacity;i++){dirty.Add(i);}
        }
        private static bool Finite(Vector4 value)=>float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z)&&float.IsFinite(value.w);
        private static bool Same(in PlanetGpuSlotGeometry a,in PlanetGpuSlotGeometry b)=>a.Bounds.Equals(b.Bounds)&&a.Metrics.Equals(b.Metrics)&&a.ParentOffset.Equals(b.ParentOffset)&&a.Identity.Equals(b.Identity);
        /// <summary>未割当は完全なゼロ。割当済みのreadyは0または自分の世代で、epochと親の索引も照合する。</summary>
        internal void Update(int slot,in PlanetGpuSlotGeometry value,uint readyGeneration){
            if((uint)slot>=(uint)Capacity){throw new ArgumentOutOfRangeException(nameof(slot));}
            bool valid;
            if(value.Identity.x==0){valid=readyGeneration==0&&Same(in value,default);}
            else{
                valid=value.Identity.y==Epoch&&(readyGeneration==0||readyGeneration==value.Identity.x)&&
                    Finite(value.Bounds)&&value.Bounds.w>=0&&Finite(value.Metrics)&&value.Metrics.y>0&&value.Metrics.z==0&&
                    value.Metrics.w>=0&&value.Metrics.w<=3&&value.Metrics.w==(uint)value.Metrics.w&&Finite(value.ParentOffset)&&value.ParentOffset.w==0;
                if(value.Identity.z==0){valid&=value.Identity.w==0&&value.ParentOffset.Equals(Vector4.zero);}
                else{valid&=value.Identity.z<=Capacity&&value.Identity.z!=(uint)slot+1&&value.Identity.w!=0;}
            }
            if(!valid){throw new ArgumentException("Invalid geometry journal identity/ready/bounds");}
            if(ready[slot]==readyGeneration&&Same(in geometry[slot],in value)){return;}
            if(revision==long.MaxValue){throw new InvalidOperationException("Geometry journal revision exhausted");}
            geometry[slot]=value;ready[slot]=readyGeneration;revisions[slot]=++revision;dirty.Add(slot);
        }
        internal PlanetGpuGeometryPatch BuildPatch(){
            if(dirty.Count==0){
                if(emptyPatch==null||emptyPatch.Revision!=revision){emptyPatch=new PlanetGpuGeometryPatch(owner,revision,Epoch,Array.Empty<PlanetGpuGeometryPatchEntry>());}
                return emptyPatch;
            }
            var slots=new int[dirty.Count];dirty.CopyTo(slots);Array.Sort(slots);var entries=new PlanetGpuGeometryPatchEntry[slots.Length];
            for(int i=0;i<slots.Length;i++){int slot=slots[i];entries[i]=new PlanetGpuGeometryPatchEntry{Slot=(uint)slot,Ready=ready[slot],Geometry=geometry[slot]};}
            return new PlanetGpuGeometryPatch(owner,revision,Epoch,entries);
        }
        /// <summary>GPUで適用を確認したpacketだけをackする。slotの更新版が新しければdirtyを残す。</summary>
        internal bool Acknowledge(PlanetGpuGeometryPatch patch){
            if(patch==null||!ReferenceEquals(owner,patch.Owner)||patch.Epoch!=Epoch||patch.Revision>revision){return false;}
            foreach(var item in patch.Entries){if(item.Slot>=Capacity){return false;}}
            foreach(var item in patch.Entries){if(revisions[item.Slot]<=patch.Revision){dirty.Remove((int)item.Slot);}}
            return true;
        }
    }
}
