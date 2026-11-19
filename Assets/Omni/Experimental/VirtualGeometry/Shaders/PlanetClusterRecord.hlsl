#ifndef PLANET_CLUSTER_RECORD_INCLUDED
#define PLANET_CLUSTER_RECORD_INCLUDED
// PlanetClusterRecord.cs と同じ64 byte。Camera間でbufferを共有して上書きしない。
struct PlanetClusterRecord
{
    float4 originPadding;
    float4 morph;
    float4 morphInfo;
    float4 morphOffsetFace;
};
#endif
