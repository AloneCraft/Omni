#ifndef PLANET_MORPH_INCLUDED
#define PLANET_MORPH_INCLUDED
// geomorph: 階層の境目で細かさが跳ばないよう、Cell の頂点を親(1 つ粗い階層)の面へ連続的に寄せる(C# 側: PlanetCellMorph / PlanetLayerSource.Morph)。
// VirtualGeometryVertexInput.hlsl が、実行時生成 Cell の頂点(_VGVertexFormat が 0)を読むところで呼ぶ。_PlanetMorphInfo.w が 0 なら何もしない(材質・Layer が書かなければ 0)。
//   _PlanetMorph       : 4 隅の寄せる割合(x = (0,0)、y = (N,0)、z = (0,N)、w = (N,N)。格子の x が右、y が上)
//   _PlanetMorphInfo   : x = 親の slot、y = 格子の quad 数 N、z = 1 slot の頂点数、w = 親の中の位置(0 = 寄せない、1〜4 = 子の番号 + 1。bit0 が x、bit1 が y)
//   _PlanetMorphOffset : xyz = 親の原点 − 自分の原点(object 空間)
// 頂点の並びは VirtualGeometryGridLayout: grid は v = y*(N+1)+x、その後に 4 辺の skirt(辺 0:y=0、1:x=N、2:y=N、3:x=0、辺に沿って増える)。
// 親の面は、親の格子の四角を b=(x+1,y)–c=(x,y+1) の対角線で 2 分割した三角形(描く三角形と同じ)。偶数×偶数は親の頂点 1 つ、辺の中点は 2 つの平均、四角の中心は b・c の平均。
#ifndef PLANET_TERRAIN_VERTEX_LOADER
#define PLANET_TERRAIN_VERTEX_LOADER 1
VGPackedVertex PlanetTerrainVertex(uint index){return _VGVertices[index];}
#endif
float4 _PlanetMorph;
float4 _PlanetMorphInfo;
float4 _PlanetMorphOffset;

VGPackedVertex PlanetMorphVertexData(VGPackedVertex vertex,uint vertexIndex,float4 morph,float4 morphInfo,float3 morphOffset)
{
    if(morphInfo.w<0.5){return vertex;}
    uint n=(uint)(morphInfo.y+0.5);
    uint slotVertices=(uint)(morphInfo.z+0.5);
    uint side=n+1u;
    uint grid=side*side;
    uint local=vertexIndex%slotVertices;
    uint slotBase=vertexIndex-local;
    // 格子の点 (gi, gj)。skirt の頂点は、その真上の grid の頂点。
    uint gi,gj;
    bool skirt=local>=grid;
    if(skirt)
    {
        uint s=local-grid;
        uint edge=s/side;
        uint t=s%side;
        gi=edge==1u?n:(edge==3u?0u:t);
        gj=edge==0u?0u:(edge==2u?n:t);
    }
    else
    {
        gi=local%side;
        gj=local/side;
    }
    float fx=(float)gi/(float)n,fy=(float)gj/(float)n;
    float m=lerp(lerp(morph.x,morph.y,fx),lerp(morph.z,morph.w,fx),fy);
    if(m<=0.0){return vertex;}
    uint quadrant=(uint)(morphInfo.w+0.5)-1u;
    uint halfQuads=n>>1;
    uint pi=(quadrant&1u)*halfQuads+(gi>>1);
    uint pj=((quadrant>>1)&1u)*halfQuads+(gj>>1);
    bool oddI=(gi&1u)!=0u,oddJ=(gj&1u)!=0u;
    uint parentBase=(uint)(morphInfo.x+0.5)*slotVertices;
    uint ai=pi,aj=pj,bi=pi,bj=pj;
    if(oddI&&!oddJ){bi=pi+1u;}
    else if(!oddI&&oddJ){bj=pj+1u;}
    else if(oddI&&oddJ){ai=pi+1u;aj=pj;bi=pi;bj=pj+1u;}
    VGPackedVertex a=PlanetTerrainVertex(parentBase+aj*side+ai);
    VGPackedVertex b=a;
    if(ai!=bi||aj!=bj){b=PlanetTerrainVertex(parentBase+bj*side+bi);}
    float3 targetPosition=(a.position+b.position)*0.5+morphOffset;
    float3 targetNormal=a.normal+b.normal;
    // 自分の grid の頂点(skirt なら真上の頂点)の位置から、親の面までの差。skirt の頂点は同じ差だけ動かす(壁の長さを保つ)。
    float3 ownTop=skirt?PlanetTerrainVertex(slotBase+gj*side+gi).position:vertex.position;
    vertex.position+=m*(targetPosition-ownTop);
    float3 normal=lerp(vertex.normal,targetNormal*(1.0/max(length(targetNormal),1e-6)),m);
    float normalLength=length(normal);
    vertex.normal=normalLength>1e-6?normal/normalLength:vertex.normal;
    return vertex;
}

VGPackedVertex PlanetMorphVertex(VGPackedVertex vertex,uint vertexIndex)
{
    // 旧経路の無効時は、追加の割合・原点差を読む前に戻す。
    if(_PlanetMorphInfo.w<0.5){return vertex;}
    return PlanetMorphVertexData(vertex,vertexIndex,_PlanetMorph,_PlanetMorphInfo,_PlanetMorphOffset.xyz);
}
#endif
