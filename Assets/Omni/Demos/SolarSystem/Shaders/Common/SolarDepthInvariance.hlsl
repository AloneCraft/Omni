// Compatibility names for existing custom shaders. Depth math is owned by Core.
#ifndef SOLAR_DEPTH_INVARIANCE_INCLUDED
#define SOLAR_DEPTH_INVARIANCE_INCLUDED
float4 SolarInvariantLogicalClip(float3 positionOS)
{
    return OmniRadialInvariantLogicalClip(positionOS);
}
float4 SolarInvariantObjectClip(float3 positionOS)
{
    return OmniRadialInvariantObjectClip(positionOS);
}
float4 SolarInvariantDepthPosition(float3 positionOS)
{
    return OmniRadialInvariantDepthPosition(positionOS);
}
float SolarInvariantFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    return OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth);
}
#endif
