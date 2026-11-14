#ifndef PLANET_TERRAIN_STORAGE_INCLUDED
#define PLANET_TERRAIN_STORAGE_INCLUDED
#include "PlanetPackedTerrainVertex.hlsl"
struct PlanetTerrainStorageRecord{float4 minimum,extent,faceRange;uint4 control;};
StructuredBuffer<uint> _VGTerrainWords;
StructuredBuffer<PlanetTerrainStorageRecord> _VGTerrainStorage;
uint _VGTerrainStorageMode;
uint _VGTerrainStorageQuads;
#define PLANET_TERRAIN_VERTEX_LOADER 1
// 自分・親・skirt上端を同じloaderで読む。接地はfloatの元のbitを復元する。
VGPackedVertex PlanetTerrainVertex(uint index)
{
    if(_VGTerrainStorageMode==0){return _VGVertices[index];}
    uint n=_VGTerrainStorageQuads,side=n+1,vertices=side*(n+5),slot=index/vertices,local=index%vertices;
    PlanetTerrainStorageRecord record=_VGTerrainStorage[slot];
    uint words=record.control.y==2?8:3,at=record.control.x+local*words;
    VGPackedVertex vertex;
    if(record.control.y==2){
        vertex.position=asfloat(uint3(_VGTerrainWords[at],_VGTerrainWords[at+1],_VGTerrainWords[at+2]));
        vertex.normal=asfloat(uint3(_VGTerrainWords[at+3],_VGTerrainWords[at+4],_VGTerrainWords[at+5]));
        vertex.uv=asfloat(uint2(_VGTerrainWords[at+6],_VGTerrainWords[at+7]));return vertex;
    }
    PlanetPackedTerrainVertex packed;packed.a=_VGTerrainWords[at];packed.b=_VGTerrainWords[at+1];packed.c=_VGTerrainWords[at+2];
    PlanetPackedTerrainBounds bounds;bounds.minimum=record.minimum;bounds.extent=record.extent;
    bool valid=PlanetUnpackTerrain(packed,bounds,vertex.position,vertex.normal);
    if(!valid){vertex.position=0;vertex.normal=float3(0,1,0);}
    uint i,j;
    if(local<side*side){i=local%side;j=local/side;}else{uint edge=(local-side*side)/side,t=(local-side*side)%side;i=edge==1?n:edge==3?0:t;j=edge==0?0:edge==2?n:t;}
    vertex.uv=record.faceRange.xy+float2(i,j)*(record.faceRange.z/n);return vertex;
}
#endif
