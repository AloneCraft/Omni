// GPU投影済みの値を、APIのraw depthへ符号化する共通入口。
#ifndef OMNI_RADIAL_DEPTH_ENCODING_INCLUDED
#define OMNI_RADIAL_DEPTH_ENCODING_INCLUDED

float OmniRadialProjectedRawDepth(float4 projected)
{
    precise float raw = projected.z / projected.w;
#if !defined(UNITY_REVERSED_Z)
    raw = (raw - UNITY_NEAR_CLIP_VALUE) / (1.0f - UNITY_NEAR_CLIP_VALUE);
#endif
    return raw;
}

float OmniRadialEncodeProjectedDepth(float4 projected)
{
    return saturate(OmniRadialProjectedRawDepth(projected));
}
#endif
