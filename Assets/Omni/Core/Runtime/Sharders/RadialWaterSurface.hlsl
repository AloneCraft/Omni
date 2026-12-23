#ifndef OMNI_RADIAL_WATER_SURFACE_INCLUDED
#define OMNI_RADIAL_WATER_SURFACE_INCLUDED

#include "RadialScreenSpace.hlsl"

float4 _OmniRadialCamera_AuthoredClipRange;

bool OmniWaterPerspective()
{
    return OmniRadialScreenEnabled() && unity_OrthoParams.w == 0.0 &&
        _OmniRadialCamera_AuthoredClipRange.x > 0.0 &&
        _OmniRadialCamera_AuthoredClipRange.y > _OmniRadialCamera_AuthoredClipRange.x;
}

float OmniWaterEyeDepth(float2 uv, float rawDepth)
{
    if (!OmniWaterPerspective()) return LinearEyeDepth(rawDepth, _ZBufferParams);
    float far = _OmniRadialCamera_AuthoredClipRange.y;
    if (rawDepth == UNITY_RAW_FAR_CLIP_VALUE)
    {
        float ratio = far / _OmniRadialCamera_AuthoredClipRange.x;
#if UNITY_REVERSED_Z
        float2 z = float2(ratio - 1.0, 1.0);
#else
        float2 z = float2(1.0 - ratio, ratio);
#endif
        return LinearEyeDepth(rawDepth, float4(z, z / far));
    }
    float3 view = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(uv, OmniRadialNdcFromRawDepth(rawDepth)), rawDepth,
        OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    float3 mapped = _OmniRadialCamera_ViewRow0.xyz * view.x +
        _OmniRadialCamera_ViewRow1.xyz * view.y + _OmniRadialCamera_ViewRow2.xyz * view.z;
    return OmniRadialScreenPhysicalLinearEyeDepth(OmniRadialScreenToPhysicalCameraRelative(mapped), 0.0);
}

float4 OmniWaterRasterPosition(float3 positionWS)
{
    if (!OmniWaterPerspective()) return TransformWorldToHClip(positionWS);
    float3 view = TransformWorldToView(positionWS);
    float4 clip = mul(UNITY_MATRIX_P, float4(view, 1.0));
    float n = _OmniRadialCamera_AuthoredClipRange.x;
    float f = _OmniRadialCamera_AuthoredClipRange.y;
    float reversedZ = n * (f + view.z) / (f - n);
#if UNITY_REVERSED_Z
    clip.z = reversedZ;
#else
    clip.z = clip.w - (1.0 - UNITY_NEAR_CLIP_VALUE) * reversedZ;
#endif
    return clip;
}

float OmniWaterAttachmentDepth(float3 positionWS, float rasterDepth)
{
    if (!OmniWaterPerspective()) return rasterDepth;
    float3 mapped = OmniRadialScreenToMappedCameraRelative(positionWS - GetCameraPositionWS());
    float3 view = OmniRadialScreenPositionVS(0, mapped);
    float4 clip = mul(OmniRadialRasterProjection(UNITY_MATRIX_P), float4(view, 1));
    if (!(clip.w > 0.0)) discard;
    if (OmniH2Active(_RadialGlobal_LinearDepthRange))
        return OmniH2EncodeEye(OmniRadialScreenPhysicalLinearEyeDepth(
            OmniRadialScreenToPhysicalCameraRelative(mapped),0),0,_RadialGlobal_LinearDepthRange);
    return OmniRadialEncodeCameraDepth(-view.z, OmniRadialProjectedRawDepth(clip), _RadialGlobal_LinearDepthRange);
}
#endif
