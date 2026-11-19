#ifndef PLANET_GPU_FINITE_INCLUDED
#define PLANET_GPU_FINITE_INCLUDED
// fast-mathがisfiniteを除去しても、IEEE 754の指数が全て1ならNaN/無限大として拒否する。
bool PlanetGpuFinite(float value){return (asuint(value)&0x7f800000u)!=0x7f800000u;}
bool PlanetGpuFinite(float2 value){return all((asuint(value)&0x7f800000u)!=0x7f800000u);}
bool PlanetGpuFinite(float3 value){return all((asuint(value)&0x7f800000u)!=0x7f800000u);}
bool PlanetGpuFinite(float4 value){return all((asuint(value)&0x7f800000u)!=0x7f800000u);}
#endif
