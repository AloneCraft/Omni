#ifndef PLANET_INDEXED_VERTEX_INCLUDED
#define PLANET_INDEXED_VERTEX_INCLUDED
#include "PlanetClusterTopology.hlsl"
#include "PlanetClusterRecord.hlsl"
// VGPackedVertex、VGVertexData、_VGVertices、PlanetMorphVertexDataの後にincludeする。
StructuredBuffer<PlanetClusterRecord> _VGTerrainCells;
StructuredBuffer<uint> _VGTerrainVisible;
StructuredBuffer<uint> _VGTerrainSlots;
uint _VGTerrainQuads;
uint _VGTerrainVisibleBase;

VGVertexData PlanetLoadIndexedVertex(uint localVertex,uint instance)
{
    uint n=_VGTerrainQuads,perSide=n/8u;
    uint clusterCount=perSide*perSide+4u*perSide;
    uint encoded=_VGTerrainVisible[_VGTerrainVisibleBase+instance];
    uint ordinal=encoded/clusterCount,slot=_VGTerrainSlots[ordinal];
    PlanetClusterRecord record=_VGTerrainCells[ordinal];
    uint index=PlanetClusterSelectedPoolVertex(n,encoded,localVertex,slot);
    VGPackedVertex vertex=PlanetMorphVertexData(PlanetTerrainVertex(index),index,record.morph,record.morphInfo,record.morphOffsetFace.xyz);
    VGVertexData result;
    result.normalOS=normalize(vertex.normal);
    // 格子u軸を法線へ射影した接線。三角形の隣接頂点を追加で読まない。
    uint face=(uint)(record.morphOffsetFace.w+0.5);
    float3 u=face==0u?float3(0,0,1):(face==1u?float3(0,0,-1):(face==4u?float3(-1,0,0):float3(1,0,0)));
    float3 v=face==2u?float3(0,0,1):(face==3u?float3(0,0,-1):float3(0,1,0));
    float3 tangent=u-result.normalOS*dot(u,result.normalOS);
    if(dot(tangent,tangent)<1e-12)
    {
        tangent=abs(result.normalOS.y)<0.99?cross(float3(0,1,0),result.normalOS):cross(float3(1,0,0),result.normalOS);
    }
    tangent=normalize(tangent);
    float sign=dot(cross(result.normalOS,tangent),v)<0.0?-1.0:1.0;
    result.tangentOS=float4(tangent,sign);
    // morph・接線計算はCell局所空間。最後にアンカーからの相対原点を加える。
    result.positionOS=vertex.position+record.originPadding.xyz;
    result.uv0=vertex.uv;
    result.vertexId=index;
    return result;
}
#endif
