// URP SSAO is evaluated after Radial geometry has written its compressed raster depth.
// Keep that depth for visibility, but expose physical eye depth to SSAO when the active
// camera is self-centred (or uses the presentation-eye residual, which is self-centred
// in presentation space). Unsupported off-centre views fail closed by returning sky.
#ifndef OMNI_RADIAL_SCREEN_SPACE_AMBIENT_OCCLUSION_INCLUDED
#define OMNI_RADIAL_SCREEN_SPACE_AMBIENT_OCCLUSION_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

float4 _OmniRadialCamera_State;
float4 _OmniRadialCamera_Curve;
float4 _OmniRadialCamera_EyeRelative;

float OmniRadialSsaoEncodePerspectiveEyeDepth(float linearEyeDepth)
{
    return (rcp(max(linearEyeDepth, 1.0e-20f)) - _ZBufferParams.w) /
        _ZBufferParams.z;
}

float OmniRadialSsaoSampleSceneDepth(float2 uv)
{
    float rawDepth = SampleSceneDepth(uv);
    if (_OmniRadialCamera_State.x <= 0.5f ||
        rawDepth == UNITY_RAW_FAR_CLIP_VALUE)
    {
        return rawDepth;
    }

    // The current inverse is exact for a warp centred on the eye. A presentation-eye
    // packet has already subtracted the eye before mapping and therefore satisfies the
    // same contract. Do not emit plausible-but-wrong AO for an off-centre warp.
    bool usesPresentationEye = _OmniRadialCamera_State.z > 0.5f;
    bool eyeAtWarpCenter =
        dot(_OmniRadialCamera_EyeRelative.xyz,
            _OmniRadialCamera_EyeRelative.xyz) <= 1.0e-20f;
    if (!usesPresentationEye && !eyeAtWarpCenter)
    {
        return UNITY_RAW_FAR_CLIP_VALUE;
    }

#if defined(_ORTHOGRAPHIC)
    // Orthographic Radial SSAO needs a per-pixel origin as well as a direction. Until
    // that contract exists, skip AO instead of treating compressed depth as physical.
    return UNITY_RAW_FAR_CLIP_VALUE;
#else
    float3 mappedWorldPosition = ComputeWorldSpacePosition(
        uv, rawDepth, UNITY_MATRIX_I_VP);
    float3 mappedCameraRelative = mappedWorldPosition - _WorldSpaceCameraPos;
    float mappedDistance = length(mappedCameraRelative);
    if (!isfinite(mappedDistance) || mappedDistance <= 1.0e-20f)
    {
        return rawDepth;
    }

    float logicalLog2Distance = RadialUnmapLog2Distance(
        mappedDistance,
        _OmniRadialCamera_Curve.x,
        _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        _OmniRadialCamera_Curve.w);
    float log2Scale = logicalLog2Distance - log2(mappedDistance);
    float mappedLinearEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
    float physicalLinearEyeDepth =
        mappedLinearEyeDepth * exp2(clamp(log2Scale, -100.0f, 100.0f));

    if (!isfinite(physicalLinearEyeDepth) || physicalLinearEyeDepth <= 0.0f)
    {
        return UNITY_RAW_FAR_CLIP_VALUE;
    }

    return OmniRadialSsaoEncodePerspectiveEyeDepth(physicalLinearEyeDepth);
#endif
}

// DeclareDepthTexture was included before this macro, so its original sampler remains
// available to the adapter above. SSAOCommon's SampleDepth calls this macro and all
// remaining URP SSAO code stays version-identical to the installed package.
#define SampleSceneDepth(uv) OmniRadialSsaoSampleSceneDepth(uv)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAO.hlsl"
#undef SampleSceneDepth

#endif
