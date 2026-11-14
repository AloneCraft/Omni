#ifndef PLANET_GPU_RESIDENCY_INCLUDED
#define PLANET_GPU_RESIDENCY_INCLUDED
#include "PlanetGpuResidencyTypes.hlsl"
StructuredBuffer<PlanetGpuResidentEntry> _PlanetResidentTable;
StructuredBuffer<uint> _PlanetReadyGenerations;
uint _PlanetTableCapacity;
uint _PlanetMaximumProbe;
uint _PlanetReadyCapacity;
uint _PlanetPoolEpoch;
// Absent=0, Pending=1, Ready=2, Stale=3, Invalid=4 (CPU enumと同じ)。
uint PlanetLookup(PlanetGpuKey key,out PlanetGpuResidentEntry entry,out uint probes)
{
    entry=(PlanetGpuResidentEntry)0;probes=0u;
    if(!PlanetKeyCanonical(key)||_PlanetPoolEpoch==0u||_PlanetTableCapacity<2u||(_PlanetTableCapacity&(_PlanetTableCapacity-1u))!=0u||_PlanetMaximumProbe>_PlanetTableCapacity){return 4u;}
    uint mask=_PlanetTableCapacity-1u,home=PlanetKeyHash(key)&mask;
    [loop]for(uint p=0u;p<_PlanetMaximumProbe;p++)
    {
        probes++;PlanetGpuResidentEntry candidate=_PlanetResidentTable[(home+p)&mask];
        if(candidate.occupied==0u){return 0u;}
        if(candidate.occupied!=1u){return 4u;}
        if(!PlanetKeyEqual(candidate.key,key)){continue;}
        entry=candidate;
        if(candidate.epoch!=_PlanetPoolEpoch){return 3u;}
        if(candidate.slot>=_PlanetReadyCapacity||candidate.generation==0u){return 4u;}
        return _PlanetReadyGenerations[candidate.slot]==candidate.generation?2u:1u;
    }
    return 0u;
}
#endif
