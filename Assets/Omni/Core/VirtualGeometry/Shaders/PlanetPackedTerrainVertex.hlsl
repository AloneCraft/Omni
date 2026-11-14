#ifndef PLANET_PACKED_TERRAIN_VERTEX_INCLUDED
#define PLANET_PACKED_TERRAIN_VERTEX_INCLUDED
#include "PlanetGpuFinite.hlsl"
// scalar3つでstructured stride 12 B。vec3のalignmentへ依存しない。
struct PlanetPackedTerrainVertex {uint a;uint b;uint c;};
struct PlanetPackedTerrainBounds {float4 minimum;float4 extent;};
bool PlanetPackedBoundsValid(PlanetPackedTerrainBounds bounds)
{
    return PlanetGpuFinite(bounds.minimum)&&PlanetGpuFinite(bounds.extent)&&all(bounds.extent.xyz>=0)&&bounds.minimum.w==0&&bounds.extent.w==0&&PlanetGpuFinite(bounds.minimum.xyz+bounds.extent.xyz);
}
uint PlanetPackedQuantize(float value){return uint(floor(saturate(value)*65535.0f+.5f));}
float2 PlanetPackedSign(float2 value){return float2(value.x<0?-1:1,value.y<0?-1:1);}
bool PlanetPackTerrain(float3 position,float3 normal,PlanetPackedTerrainBounds bounds,uint flags,out PlanetPackedTerrainVertex vertex)
{
    vertex=(PlanetPackedTerrainVertex)0;
    if(!PlanetPackedBoundsValid(bounds)||!PlanetGpuFinite(position)||!PlanetGpuFinite(normal)||flags>65535u){return false;}
    if(any(position<bounds.minimum.xyz)||any(position>bounds.minimum.xyz+bounds.extent.xyz)){return false;}
    float largest=max(abs(normal.x),max(abs(normal.y),abs(normal.z)));if(!(largest>0)){return false;}
    normal/=largest;float2 oct=normal.xy/(abs(normal.x)+abs(normal.y)+abs(normal.z));
    if(normal.z<0){oct=(1-abs(oct.yx))*PlanetPackedSign(oct);}
    float3 q=float3(bounds.extent.x==0?0:(position.x-bounds.minimum.x)/bounds.extent.x,
        bounds.extent.y==0?0:(position.y-bounds.minimum.y)/bounds.extent.y,bounds.extent.z==0?0:(position.z-bounds.minimum.z)/bounds.extent.z);
    uint3 p=uint3(PlanetPackedQuantize(q.x),PlanetPackedQuantize(q.y),PlanetPackedQuantize(q.z));
    uint2 n=uint2(PlanetPackedQuantize(oct.x*.5f+.5f),PlanetPackedQuantize(oct.y*.5f+.5f));
    vertex.a=p.x|(p.y<<16);vertex.b=p.z|(n.x<<16);vertex.c=n.y|(flags<<16);return true;
}
bool PlanetUnpackTerrain(PlanetPackedTerrainVertex vertex,PlanetPackedTerrainBounds bounds,out float3 position,out float3 normal)
{
    position=0;normal=0;if(!PlanetPackedBoundsValid(bounds)){return false;}
    const float inverse=1.0f/65535.0f;
    position=bounds.minimum.xyz+bounds.extent.xyz*float3(vertex.a&65535u,vertex.a>>16,vertex.b&65535u)*inverse;
    float2 oct=float2(vertex.b>>16,vertex.c&65535u)*inverse*2-1;
    normal=float3(oct,1-abs(oct.x)-abs(oct.y));if(normal.z<0){normal.xy=(1-abs(oct.yx))*PlanetPackedSign(oct);}
    normal=normalize(normal);return PlanetGpuFinite(position)&&PlanetGpuFinite(normal);
}
#endif
