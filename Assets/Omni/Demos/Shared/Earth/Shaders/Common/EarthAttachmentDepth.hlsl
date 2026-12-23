#ifndef OMNI_EARTH_ATTACHMENT_DEPTH_INCLUDED
#define OMNI_EARTH_ATTACHMENT_DEPTH_INCLUDED

#include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"

// These passes sample activeDepthTexture directly, not the perspective depth copy.
bool EarthIsSkyDepth(float rawDepth)
{
    #if UNITY_REVERSED_Z
    // Tiny positive H2 D32 codes are valid geometry. Only zero is reserved.
    return OmniH2Active(_RadialGlobal_LinearDepthRange) ? rawDepth == 0.0f : rawDepth <= 1e-7;
    #else
    return rawDepth >= 1 - 1e-7;
    #endif
}

float3 EarthPhysicalCameraRelative(float2 uv, float rawDepth)
{
    if (!OmniRadialScreenEnabled())
        return ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP) - _WorldSpaceCameraPos;

    bool split = OmniRadialSplitProjectionEnabled();
    float3 mappedView = OmniRadialResolveMappedViewFromAttachment(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(uv, split ? OmniRadialNdcFromRawDepth(rawDepth) : rawDepth),
        rawDepth, OmniRadialMappedProjectionDepthRow(), split);
    float3 mappedCameraRelative =
        _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
        _OmniRadialCamera_ViewRow1.xyz * mappedView.y +
        _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
    return OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative);
}

#endif
