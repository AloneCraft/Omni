#ifndef PLANET_CLUSTER_TOPOLOGY_INCLUDED
#define PLANET_CLUSTER_TOPOLOGY_INCLUDED
// PlanetClusterTopology.cs と同じ順。格子81頂点、skirtは上9＋下9頂点。
// 呼び出し側が、可視一覧と index buffer の範囲を保証する。
uint PlanetClusterSlotVertex(uint n,uint cluster,uint localVertex)
{
    uint side=n+1u,perSide=n/8u,gridClusters=perSide*perSide;
    if(cluster<gridClusters)
    {
        uint x=(cluster%perSide)*8u+localVertex%9u;
        uint y=(cluster/perSide)*8u+localVertex/9u;
        return y*side+x;
    }
    uint skirtCluster=cluster-gridClusters,edge=skirtCluster/perSide;
    uint t=(skirtCluster%perSide)*8u+localVertex%9u;
    if(localVertex>=9u){return side*side+edge*side+t;}
    if(edge==0u){return t;}
    if(edge==1u){return t*side+n;}
    if(edge==2u){return n*side+t;}
    return t*side;
}

uint PlanetClusterPoolVertex(uint n,uint encodedCluster,uint localVertex)
{
    uint perSide=n/8u,clusters=perSide*perSide+4u*perSide;
    uint side=n+1u,slotVertices=side*side+4u*side;
    return (encodedCluster/clusters)*slotVertices+PlanetClusterSlotVertex(n,encodedCluster%clusters,localVertex);
}
uint PlanetClusterSelectedPoolVertex(uint n,uint selectedEncodedCluster,uint localVertex,uint slot)
{
    uint perSide=n/8u,clusters=perSide*perSide+4u*perSide;
    return PlanetClusterPoolVertex(n,slot*clusters+selectedEncodedCluster%clusters,localVertex);
}
#endif
