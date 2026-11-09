// Compatibility names for existing custom shaders. Depth math is owned by Core.
#ifndef COSMIC_DEPTH_INVARIANCE_INCLUDED
#define COSMIC_DEPTH_INVARIANCE_INCLUDED
float4 CosmicInvariantLogicalClip(float3 positionOS)
{
    return OmniRadialInvariantLogicalClip(positionOS);
}
float4 CosmicInvariantObjectClip(float3 positionOS)
{
    return OmniRadialInvariantObjectClip(positionOS);
}
float4 CosmicInvariantDepthPosition(float3 positionOS)
{
    return OmniRadialInvariantDepthPosition(positionOS);
}
float CosmicInvariantFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    return OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth);
}
#endif
