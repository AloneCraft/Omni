using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace VirtualGeometry.World{
    public enum PlanetGpuResidency:uint{Absent=0,Pending=1,Ready=2,Stale=3,Invalid=4}
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuResidentEntry{
        public const int Stride=48;
        public PlanetGpuKey Key;
        public uint Slot,Generation,Epoch,Occupied;
    }
    /// <summary>GPU常駐確認用のimmutable snapshotのCPU参照。毎frameの全再構築には使わない。</summary>
    public sealed class PlanetGpuResidencyTable{
        private readonly PlanetGpuResidentEntry[] entries;
        public ReadOnlySpan<PlanetGpuResidentEntry> Entries=>entries;
        public int MaximumProbeLength{get;private set;}
        public int Count{get;private set;}
        public PlanetGpuResidencyTable(IReadOnlyList<PlanetGpuResidentEntry> residents,int capacity,long maximumBindingBytes=128L*1024*1024){
            if(residents==null){throw new ArgumentNullException(nameof(residents));}
            if(capacity<2||(capacity&(capacity-1))!=0||residents.Count>=capacity||(long)capacity*48>maximumBindingBytes){throw new ArgumentOutOfRangeException(nameof(capacity));}
            entries=new PlanetGpuResidentEntry[capacity];var unique=new HashSet<PlanetGpuKey>();
            for(int i=0;i<residents.Count;i++){
                var entry=residents[i];
                if(!entry.Key.IsCanonical||entry.Occupied!=1||entry.Generation==0||entry.Epoch==0||!unique.Add(entry.Key)){throw new ArgumentException("Invalid or duplicate resident entry.",nameof(residents));}
                int home=(int)(entry.Key.Hash32()&(uint)(capacity-1));
                for(int probe=0;probe<capacity;probe++){
                    int index=(home+probe)&(capacity-1);
                    if(entries[index].Occupied!=0){continue;}
                    entries[index]=entry;MaximumProbeLength=Math.Max(MaximumProbeLength,probe+1);Count++;break;
                }
            }
        }
        public PlanetGpuResidency Lookup(PlanetGpuKey key,uint epoch,ReadOnlySpan<uint> readyGenerations,out PlanetGpuResidentEntry entry,out int probes){
            entry=default;probes=0;
            if(!key.IsCanonical||epoch==0){return PlanetGpuResidency.Invalid;}
            int mask=entries.Length-1,home=(int)(key.Hash32()&(uint)mask);
            for(int probe=0;probe<MaximumProbeLength;probe++){
                probes++;var candidate=entries[(home+probe)&mask];
                if(candidate.Occupied==0){return PlanetGpuResidency.Absent;}
                if(candidate.Occupied!=1){return PlanetGpuResidency.Invalid;}
                if(!candidate.Key.Equals(key)){continue;}
                entry=candidate;
                if(candidate.Epoch!=epoch){return PlanetGpuResidency.Stale;}
                if(candidate.Slot>=(uint)readyGenerations.Length||candidate.Generation==0){return PlanetGpuResidency.Invalid;}
                return readyGenerations[(int)candidate.Slot]==candidate.Generation?PlanetGpuResidency.Ready:PlanetGpuResidency.Pending;
            }
            return PlanetGpuResidency.Absent;
        }
    }
}
