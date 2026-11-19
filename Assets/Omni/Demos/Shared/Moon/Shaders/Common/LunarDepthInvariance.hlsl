// Compatibility names for existing custom shaders. Depth math is owned by Core.
#ifndef E2_DEPTH_INVARIANCE_INCLUDED
#define E2_DEPTH_INVARIANCE_INCLUDED
float4 E2InvariantLogicalClip(float3 positionOS)
{
    return OmniRadialInvariantLogicalClip(positionOS);
}
float4 E2InvariantObjectClip(float3 positionOS)
{
    return OmniRadialInvariantObjectClip(positionOS);
}
float4 E2InvariantDepthPosition(float3 positionOS)
{
    return OmniRadialInvariantDepthPosition(positionOS);
}
float E2InvariantFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    return OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth);
}
#endif
