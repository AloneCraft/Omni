// GPU投影済みの値を、APIのraw depthへ符号化する共通入口。
#ifndef OMNI_RADIAL_DEPTH_ENCODING_INCLUDED
#define OMNI_RADIAL_DEPTH_ENCODING_INCLUDED

float4 _RadialGlobal_LinearDepthRange;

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

// x: near, y: far, z: far - near, w: reciprocal range (0 for perspective depth).
float OmniRadialEncodeLinearEyeDepth(float eyeDepth, float4 range)
{
#if defined(UNITY_REVERSED_Z)
    return saturate((range.y - eyeDepth) * range.w);
#else
    return saturate((eyeDepth - range.x) * range.w);
#endif
}

float OmniRadialDecodeLinearEyeDepth(float rawDepth, float4 range)
{
#if defined(UNITY_REVERSED_Z)
    return range.x + (1.0f - rawDepth) * range.z;
#else
    return range.x + rawDepth * range.z;
#endif
}

// Convert a sample for consumers using the camera's conventional perspective projection.
// Retain the clear value exactly so sky/background checks still work.
float OmniRadialLinearToPerspectiveDepth(float rawDepth, float4 range, float4 projectionDepthRow)
{
#if defined(UNITY_REVERSED_Z)
    if (rawDepth == 0.0f) return rawDepth;
#else
    if (rawDepth == 1.0f) return rawDepth;
#endif
    float eyeDepth = OmniRadialDecodeLinearEyeDepth(rawDepth, range);
    float clipZ = projectionDepthRow.w - projectionDepthRow.z * eyeDepth;
    return OmniRadialEncodeProjectedDepth(float4(0.0f, 0.0f, clipZ, eyeDepth));
}

float OmniRadialEncodeCameraDepth(float eyeDepth, float rawProjectedDepth, float4 linearRange)
{
    if (linearRange.w > 0.0f)
        return OmniRadialEncodeLinearEyeDepth(eyeDepth, linearRange);

    return saturate(rawProjectedDepth);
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

// Use this only for an attachment that participates in the camera's depth tests.
// A perspective sampling copy continues to use OmniRadialResolveMappedView.
float3 OmniRadialResolveMappedViewFromAttachment(
    float4x4 inverseProjection, float4 clipPosition,
    float rawDepth, float4 mappedDepthRow, bool splitProjection)
{
    if (_RadialGlobal_LinearDepthRange.w > 0.0f)
    {
        float eyeDepth = OmniRadialDecodeLinearEyeDepth(rawDepth, _RadialGlobal_LinearDepthRange);
        return OmniRadialReconstructPerspectiveView(inverseProjection, clipPosition, eyeDepth);
    }

    return OmniRadialResolveMappedView(inverseProjection, clipPosition, rawDepth, mappedDepthRow, splitProjection);
}
#endif
