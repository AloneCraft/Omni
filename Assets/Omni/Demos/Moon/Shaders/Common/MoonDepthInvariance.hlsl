// Compatibility names for existing custom shaders. Depth math is owned by Core.
#ifndef MOON_DEPTH_INVARIANCE_INCLUDED
#define MOON_DEPTH_INVARIANCE_INCLUDED
float4 MoonInvariantLogicalClip(float3 positionOS)
{
    return OmniRadialInvariantLogicalClip(positionOS);
}
float4 MoonInvariantObjectClip(float3 positionOS)
{
    return OmniRadialInvariantObjectClip(positionOS);
}
float4 MoonInvariantDepthPosition(float3 positionOS)
{
    return OmniRadialInvariantDepthPosition(positionOS);
}
float MoonInvariantFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    return OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth);
}
#endif
