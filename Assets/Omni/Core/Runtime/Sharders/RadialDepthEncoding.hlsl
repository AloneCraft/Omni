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

// Self-centered perspective with w = -viewZ. Decode the depth that was
// written by the mapped projection without translating it into another
// projection's depth range.
float OmniRadialDecodePerspectiveEyeDepth(float rawDepth, float4 projectionDepthRow)
{
#if defined(UNITY_REVERSED_Z)
    precise float offset = -projectionDepthRow.z;
    precise float reciprocalScale = projectionDepthRow.w;
#else
    precise float clipRange = 1.0f - UNITY_NEAR_CLIP_VALUE;
    precise float offset = (-projectionDepthRow.z - UNITY_NEAR_CLIP_VALUE) / clipRange;
    precise float reciprocalScale = projectionDepthRow.w / clipRange;
#endif
    return reciprocalScale / (rawDepth - offset);
}

float3 OmniRadialReconstructPerspectiveView(
    float4x4 inversePhysicalProjection, float4 clipPosition, float eyeDepth)
{
    // X/Y and the perspective ray are shared by the two projections. The
    // ray's homogeneous W cancels when it is normalized by its view Z.
    float4 ray = mul(inversePhysicalProjection, float4(clipPosition.xy, 0.5f, 1.0f));
    return ray.xyz * (-eyeDepth / ray.z);
}

float OmniRadialNdcFromRawDepth(float rawDepth)
{
#if defined(UNITY_REVERSED_Z)
    return rawDepth;
#else
    return lerp(UNITY_NEAR_CLIP_VALUE, 1.0f, rawDepth);
#endif
}

float OmniRadialRawDepthFromNdc(float ndcDepth)
{
#if defined(UNITY_REVERSED_Z)
    return ndcDepth;
#else
    return (ndcDepth - UNITY_NEAR_CLIP_VALUE) / (1.0f - UNITY_NEAR_CLIP_VALUE);
#endif
}

float3 OmniRadialResolveMappedView(
    float4x4 inversePhysicalProjection, float4 clipPosition,
    float rawDepth, float4 mappedDepthRow, bool splitProjection)
{
    if (splitProjection)
    {
        float eyeDepth = OmniRadialDecodePerspectiveEyeDepth(rawDepth, mappedDepthRow);
        return OmniRadialReconstructPerspectiveView(inversePhysicalProjection, clipPosition, eyeDepth);
    }

    float4 view = mul(inversePhysicalProjection, clipPosition);
    return view.xyz / view.w;
}
#endif
