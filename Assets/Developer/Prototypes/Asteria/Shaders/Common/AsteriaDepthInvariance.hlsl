// Compatibility names for existing custom shaders. Depth math is owned by Core.
#ifndef ASTERIA_DEPTH_INVARIANCE_INCLUDED
#define ASTERIA_DEPTH_INVARIANCE_INCLUDED
float4 AsteriaInvariantLogicalClip(float3 positionOS)
{
    return OmniRadialInvariantLogicalClip(positionOS);
}
float4 AsteriaInvariantObjectClip(float3 positionOS)
{
    return OmniRadialInvariantObjectClip(positionOS);
}
float4 AsteriaInvariantDepthPosition(float3 positionOS)
{
    return OmniRadialInvariantDepthPosition(positionOS);
}
float AsteriaInvariantFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    return OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth);
}
#endif
