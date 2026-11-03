// Compatibility entry points. Canonical implementation lives in RadialInject.hlsl.
#ifndef OMNI_RADIAL_CONSERVATIVE_DEPTH_INCLUDED
#define OMNI_RADIAL_CONSERVATIVE_DEPTH_INCLUDED

bool OmniConservativeDepthActive(float optIn)
{
    return OmniRadialConservativeDepthActive(optIn);
}

float4 OmniConservativeRasterClip(float4 originalClip, float optIn)
{
    return OmniRadialRasterClip(originalClip, optIn);
}

float OmniConservativeFragmentDepth(float4 depthPositionOS, float rasterDepth, float optIn)
{
    precise float resolved = OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth, optIn);
    return resolved;
}
#endif
