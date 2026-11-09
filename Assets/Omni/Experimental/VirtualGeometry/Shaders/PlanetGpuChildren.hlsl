#ifndef PLANET_GPU_CHILDREN_INCLUDED
#define PLANET_GPU_CHILDREN_INCLUDED
#include "PlanetGpuResidency.hlsl"
struct PlanetGpuChildren {uint4 slots;uint missing;uint invalid;uint requests;};
PlanetGpuChildren PlanetInspectChildren(PlanetGpuKey parent)
{
    PlanetGpuChildren result;result.slots=uint4(0xffffffffu,0xffffffffu,0xffffffffu,0xffffffffu);result.missing=0u;result.invalid=0u;result.requests=0u;
    if(!PlanetKeyCanonical(parent)||PlanetKeyLevel(parent)>=96u){result.missing=15u;result.invalid=15u;return result;}
    [unroll]for(uint child=0u;child<4u;child++)
    {
        PlanetGpuKey key;PlanetKeyChild(parent,child,key);
        PlanetGpuResidentEntry entry;uint probes;uint state=PlanetLookup(key,entry,probes),bit=1u<<child;
        if(state!=2u)
        {
            result.missing|=bit;
            if(state==4u){result.invalid|=bit;}
            if(state==0u||state==3u){result.requests|=bit;}
        }
        else{result.slots[child]=entry.slot;}
    }
    return result;
}
uint PlanetDecideSplit(uint parentState,uint level,uint maximumLevel,bool budgetAllows,bool seamsAllow,PlanetGpuChildren children)
{
    if(parentState!=2u){return 0u;}
    if(level>=maximumLevel||!budgetAllows||!seamsAllow||children.missing!=0u||children.invalid!=0u){return 1u;}
    return 2u;
}
#endif
