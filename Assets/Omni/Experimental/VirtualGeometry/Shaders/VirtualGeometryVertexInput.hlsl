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
// ビルド済みmeshの圧縮した頂点(VirtualGeometryCompressedVertex)。1 word ずつの配列で、1 頂点は 4 または 5 word:
//   word 0,1 = 位置(_VGPositionMin から _VGPositionExtent の範囲の中で 21 bit ずつ)、word 2 = 法線(八面体 16 bit ずつ)、
//   _VGUvRange.w が 1 なら word 3 = UV(_VGUvRange.xy から幅 _VGUvRange.z の範囲の中で 16 bit ずつ、x が下位)で 4 word、0 なら word 3,4 = UV の float で 5 word。
// _VGVertexFormat が 0 なら _VGVertices(実行時生成 cluster、32 byte)、1 なら _VGVerticesPacked を読む。使わない方には、描画側が 1 要素の buffer を結ぶ。
StructuredBuffer<uint> _VGVerticesPacked;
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

float3 VGDecodeOctahedral(uint packed)
{
    float2 e=float2(max((int)(packed<<16)>>16,-32767),max((int)packed>>16,-32767))/32767.0;
    float3 n=float3(e.x,e.y,1.0-abs(e.x)-abs(e.y));
    if(n.z<0.0)
    {
        n.xy=(1.0-abs(n.yx))*float2(n.x>=0.0 ? 1.0 : -1.0,n.y>=0.0 ? 1.0 : -1.0);
    }
    return normalize(n);
}

VGPackedVertex VGLoadPackedVertex(uint drawIndex)
{
    uint vertexIndex=_VGIndices[drawIndex];
    if(_VGVertexFormat==0)
    {
        return _VGVertices[vertexIndex];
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
