#ifndef VIRTUAL_GEOMETRY_VERTEX_INPUT_INCLUDED
#define VIRTUAL_GEOMETRY_VERTEX_INPUT_INCLUDED
// Virtual Geometry Shader(.vgshader)が生成するVG passの頂点入力。
// 元shaderのvertex関数へ渡すAttributesを、Mesh頂点bufferの代わりにVGの可視index/頂点bufferから組み立てる。
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/VirtualGeometryIndirect.hlsl"

struct VGPackedVertex
{
    float3 position;
    float3 normal;
    float2 uv;
};
StructuredBuffer<VGPackedVertex> _VGVertices;
// Shared positions and corner attributes use scalar words, avoiding platform-specific float3 struct padding.
StructuredBuffer<uint> _VGSharedPositionWords;
StructuredBuffer<uint> _VGSharedAttributeWords;
StructuredBuffer<uint> _VGCanonicalPositionWords;
float4 _VGSharedFrameOffsetHigh;
float4 _VGSharedFrameOffsetLow;
#if defined(VG_TERRAIN_INDEXED)
#include "PlanetTerrainStorage.hlsl"
#endif
#include "PlanetMorph.hlsl"
// ビルド済みmeshの圧縮した頂点(VirtualGeometryCompressedVertex)。1 word ずつの配列で、1 頂点は 4 または 5 word:
//   word 0,1 = 位置(_VGPositionMin から _VGPositionExtent の範囲の中で 21 bit ずつ)、word 2 = 法線(八面体 16 bit ずつ)、
//   _VGUvRange.w が 1 なら word 3 = UV(_VGUvRange.xy から幅 _VGUvRange.z の範囲の中で 16 bit ずつ、x が下位)で 4 word、0 なら word 3,4 = UV の float で 5 word。
// _VGVertexFormat が 0 なら _VGVertices(地形の Cell の頂点の pool、圧縮しない 32 byte)、1 なら _VGVerticesPacked を読む。使わない方には、描画側が 1 要素の buffer を結ぶ。
StructuredBuffer<uint> _VGVerticesPacked;
// _VGVertexFormat が 2 のとき、_VGVerticesPacked は streaming archive(版 6)の page を符号化したまま置いた pool(VirtualGeometryPackedDecode.hlsl)。
// _VGIndices の値は (cluster の番号 << 9) | cluster 内の頂点番号。cluster の page と page 内の番号は _VGClusters、page の先頭の語は _VGPageTable から引く。
#define VG_PACKED_WORD(i) _VGVerticesPacked[i]
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/VirtualGeometryPackedDecode.hlsl"
struct VGPackedCluster
{
    float3 BoundsCenter;
    float BoundsRadius;
    uint FirstIndex;
    uint IndexCount;
    uint MaterialSlot;
    uint PageId;
    float GeometricError;
    int Parent;
    uint ChildStart;
    uint ChildCount;
};
StructuredBuffer<VGPackedCluster> _VGClusters;
StructuredBuffer<uint4> _VGPageTable;
float4 _VGPositionMin;
float4 _VGPositionExtent;
float4 _VGUvRange;
uint _VGVertexFormat;
StructuredBuffer<uint> _VGIndices;

struct VGVertexData
{
    float3 positionOS;
    float3 normalOS;
    float4 tangentOS;
    float2 uv0;
    uint vertexId;
};

#if defined(VG_TERRAIN_INDEXED)
#include "PlanetIndexedVertex.hlsl"
VGVertexData VGLoadTerrainVertexData(uint vertexId,uint instanceId)
{
    return PlanetLoadIndexedVertex(vertexId,instanceId);
}
#endif

float3 VGOctahedralToNormal(float2 e)
{
    float3 n=float3(e.x,e.y,1.0-abs(e.x)-abs(e.y));
    if(n.z<0.0)
    {
        n.xy=(1.0-abs(n.yx))*float2(n.x>=0.0 ? 1.0 : -1.0,n.y>=0.0 ? 1.0 : -1.0);
    }
    return normalize(n);
}

float3 VGDecodeOctahedral(uint packed)
{
    return VGOctahedralToNormal(float2(max((int)(packed<<16)>>16,-32767),max((int)packed>>16,-32767))/32767.0);
}

// 版 6 の page から cluster の頂点 1 つを復号する(参照は (cluster の番号 << 9) | cluster 内の頂点番号)。
VGPackedVertex VGLoadSegmentVertex(uint reference)
{
    uint clusterIndex=reference >> VG_PACKED_LOCAL_BITS;
    uint local=reference & VG_PACKED_LOCAL_MASK;
    VGPackedCluster cluster=_VGClusters[clusterIndex];
    uint pageWord=_VGPageTable[cluster.PageId].x;
    VGPackedSegment segment=VGPackedLoadSegment(pageWord,cluster.FirstIndex);
    uint baseWord=pageWord+segment.dataWord;
    uint bit=local*segment.bitsPerVertex;
    uint x=segment.low.x+VGPackedRead(baseWord,bit,segment.bitsX);bit+=segment.bitsX;
    uint y=segment.low.y+VGPackedRead(baseWord,bit,segment.bitsY);bit+=segment.bitsY;
    uint z=segment.low.z+VGPackedRead(baseWord,bit,segment.bitsZ);bit+=segment.bitsZ;
    uint nx=VGPackedRead(baseWord,bit,VG_PACKED_NORMAL_BITS);bit+=VG_PACKED_NORMAL_BITS;
    uint ny=VGPackedRead(baseWord,bit,VG_PACKED_NORMAL_BITS);bit+=VG_PACKED_NORMAL_BITS;
    VGPackedVertex result;
    result.position=_VGPositionMin.xyz+_VGPositionExtent.xyz*(float3(x,y,z)/2097151.0);
    result.normal=VGOctahedralToNormal(max(float2((int)nx-512,(int)ny-512)/511.0,-1.0));
    if(_VGUvRange.w > 0.5)
    {
        uint u=segment.uvLow.x+VGPackedRead(baseWord,bit,segment.bitsU);bit+=segment.bitsU;
        uint v=segment.uvLow.y+VGPackedRead(baseWord,bit,segment.bitsV);
        result.uv=_VGUvRange.xy+_VGUvRange.z*(float2(u,v)/65535.0);
    }
    else
    {
        result.uv=float2(asfloat(VGPackedRead(baseWord,bit,32u)),asfloat(VGPackedRead(baseWord,bit+32u,32u)));
    }
    return result;
}

VGPackedVertex VGLoadPackedVertex(uint drawIndex)
{
    uint vertexIndex=_VGIndices[drawIndex];
    if(_VGVertexFormat==4)
    {
        uint at=vertexIndex*4u;
        uint reference=_VGSharedAttributeWords[at+3u];
        uint position=(reference&0x7FFFFFFFu)*3u;
        VGPackedVertex anchored;
        if((reference&0x80000000u)!=0u)
        {
            anchored.position=asfloat(uint3(_VGCanonicalPositionWords[position],_VGCanonicalPositionWords[position+1u],_VGCanonicalPositionWords[position+2u]));
        }
        else
        {
            precise float3 local=asfloat(uint3(_VGSharedPositionWords[position],_VGSharedPositionWords[position+1u],_VGSharedPositionWords[position+2u]));
            precise float3 low=local+_VGSharedFrameOffsetLow.xyz;
            precise float3 common=low+_VGSharedFrameOffsetHigh.xyz;
            anchored.position=common;
        }
        anchored.normal=VGDecodeOctahedral(_VGSharedAttributeWords[at]);
        anchored.uv=asfloat(uint2(_VGSharedAttributeWords[at+1u],_VGSharedAttributeWords[at+2u]));
        return anchored;
    }
    if(_VGVertexFormat==3)
    {
        bool packedUv=_VGUvRange.w>0.5;
        uint stride=packedUv?3u:4u;
        uint at=vertexIndex*stride;
        uint position=_VGSharedAttributeWords[at+stride-1u]*3u;
        VGPackedVertex sharedVertex;
        sharedVertex.position=asfloat(uint3(_VGSharedPositionWords[position],_VGSharedPositionWords[position+1u],_VGSharedPositionWords[position+2u]));
        sharedVertex.normal=VGDecodeOctahedral(_VGSharedAttributeWords[at]);
        uint uv=_VGSharedAttributeWords[at+1u];
        sharedVertex.uv=packedUv?_VGUvRange.xy+_VGUvRange.z*(float2(uv&0xFFFFu,uv>>16)/65535.0):asfloat(uint2(uv,_VGSharedAttributeWords[at+2u]));
        return sharedVertex;
    }
    if(_VGVertexFormat==0)
    {
        return PlanetMorphVertex(_VGVertices[vertexIndex],vertexIndex);
    }
    if(_VGVertexFormat==2)
    {
        return VGLoadSegmentVertex(vertexIndex);
    }
    bool uvPacked=_VGUvRange.w > 0.5;
    uint at=vertexIndex*(uvPacked ? 4u : 5u);
    uint positionLow=_VGVerticesPacked[at];
    uint positionHigh=_VGVerticesPacked[at+1u];
    const uint mask=(1u<<21)-1u;
    uint x=positionLow & mask;
    uint y=((positionLow>>21)|(positionHigh<<11)) & mask;
    uint z=(positionHigh>>10) & mask;
    VGPackedVertex result;
    result.position=_VGPositionMin.xyz+_VGPositionExtent.xyz*(float3(x,y,z)/2097151.0);
    result.normal=VGDecodeOctahedral(_VGVerticesPacked[at+2u]);
    if(uvPacked)
    {
        uint uv=_VGVerticesPacked[at+3u];
        result.uv=_VGUvRange.xy+_VGUvRange.z*(float2(uv & 0xFFFFu,uv>>16)/65535.0);
    }
    else
    {
        result.uv=float2(asfloat(_VGVerticesPacked[at+3u]),asfloat(_VGVerticesPacked[at+4u]));
    }
    return result;
}

// 頂点形式はtangentを持たない。同じ三角形の3頂点の位置とUVから面tangentを作り、頂点法線へ直交化する。
// UVが縮退した三角形では法線に直交する任意の向きを使う。
float4 VGFaceTangent(VGPackedVertex a,VGPackedVertex b,VGPackedVertex c,float3 normal)
{
    float3 edge1=b.position-a.position;
    float3 edge2=c.position-a.position;
    float2 uv1=b.uv-a.uv;
    float2 uv2=c.uv-a.uv;
    float determinant=uv1.x*uv2.y-uv1.y*uv2.x;
    float3 tangent;
    float3 bitangent;
    if(abs(determinant)>1e-12)
    {
        tangent=(edge1*uv2.y-edge2*uv1.y)/determinant;
        bitangent=(edge2*uv1.x-edge1*uv2.x)/determinant;
    }
    else
    {
        tangent=abs(normal.y)<0.99?cross(float3(0,1,0),normal):cross(float3(1,0,0),normal);
        bitangent=cross(normal,tangent);
    }
    tangent=tangent-normal*dot(normal,tangent);
    if(dot(tangent,tangent)<1e-20)
    {
        tangent=abs(normal.y)<0.99?cross(float3(0,1,0),normal):cross(float3(1,0,0),normal);
    }
    tangent=normalize(tangent);
    float handedness=dot(cross(normal,tangent),bitangent)<0?-1.0:1.0;
    return float4(tangent,handedness);
}

VGVertexData VGLoadVertexData(uint vertexId)
{
    uint drawIndex=VGDrawVertexId(vertexId);
    // material範囲の開始位置と各clusterのindex数は3の倍数なので、三角形の先頭は3の倍数に揃う。
    uint first=drawIndex-drawIndex%3;
    VGPackedVertex a=VGLoadPackedVertex(first);
    VGPackedVertex b=VGLoadPackedVertex(first+1);
    VGPackedVertex c=VGLoadPackedVertex(first+2);
    VGPackedVertex self=VGLoadPackedVertex(drawIndex);
    VGVertexData result;
    result.positionOS=self.position;
    result.normalOS=normalize(self.normal);
    result.tangentOS=VGFaceTangent(a,b,c,result.normalOS);
    result.uv0=self.uv;
    result.vertexId=drawIndex;
    return result;
}
#endif
