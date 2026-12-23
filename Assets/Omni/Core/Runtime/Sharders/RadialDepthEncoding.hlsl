// GPU投影済みの値を、APIのraw depthへ符号化する共通入口。
#ifndef OMNI_RADIAL_DEPTH_ENCODING_INCLUDED
#define OMNI_RADIAL_DEPTH_ENCODING_INCLUDED
#include "RadialWarp.hlsl"

// H2: camera-relative eye distance. The caller clips before encoding.
// The exponent and mantissa table entries are split into integer and fractional
// indices. A D32 index never passes through a float.
int OmniH2Index(float mantissa, float tail, int bin, int baseIndex,
    float baseFraction, float density)
{
    precise float origin = 1.0f + bin * (1.0f / 256.0f);
    precise float t = ((mantissa - origin) + tail) / origin;
    precise float ln = t * (1.0f + t * (-0.5f + t * (1.0f / 3.0f - t * 0.25f)));
    precise float fraction = baseFraction + density * ln;
    return baseIndex + (int)floor(fraction + 0.5f);
}

float OmniH2StoreFormat(int index, float encoding)
{
    if (encoding == -2.0f)
        return asfloat(0x3f800000u - (uint)clamp(index, 0, 1056964608));

    int maximum = encoding == -3.0f ? 65535 : 16777215;
    int code = maximum - clamp(index, 0, maximum - 1);
    if (encoding == -3.0f) return code * (1.0f / 65535.0f);
    // The exact quotient rounds one ULP above code / 2^24, including at 1.
    return asfloat(asuint(code * (1.0f / 16777216.0f)) + 1u);
}

// Return a negative index for the background. Decode before filtering.
int OmniH2LoadFormat(float raw, float encoding)
{
    if (raw == 0.0f) return -1;
    if (encoding == -2.0f) return (int)(0x3f800000u - asuint(raw));
    int maximum = encoding == -3.0f ? 65535 : 16777215;
    return maximum - (int)round(raw * maximum);
}

float OmniH2Store(int index, bool d24) { return OmniH2StoreFormat(index, d24 ? -1.0f : -2.0f); }
int OmniH2Load(float raw, bool d24) { return OmniH2LoadFormat(raw, d24 ? -1.0f : -2.0f); }

// params = log2(N), log2(L/N)/K, log2(view scale), unused.
// For sampling copies only. Keep the original index for depth comparisons.
float OmniH2LogScaledDistance(int index, float rayLength, float4 paramsH2)
{
    float hi = (float)(index >> 16) * (65536.0f * paramsH2.y);
    float lo = (float)(index & 65535) * paramsH2.y;
    float scaled = (hi + (paramsH2.x + paramsH2.z)) + lo + log2(rayLength);
    return scaled;
}

// Negative Z tags the H2 range. xy = log2(N*M), log2(L/N)/K.
// w remains positive for the attachment/copy contract.
bool OmniH2Active(float4 range) { return range.z < 0.0f && range.w > 0.0f; }
cbuffer OmniH2CameraTable
{
    float4 _OmniH2Table[512];
};

float OmniH2EncodeEye(float eye, float low, float4 range)
{
    if (!(eye >= asfloat(0x00800000u))) return 1.0f;
    uint bits = asuint(eye);
    int exponent = (int)(bits >> 23);
    int bin = (int)((bits >> 15) & 255u);
    float m = asfloat(0x3f800000u | (bits & 0x007fffffu));
    float4 power = _OmniH2Table[exponent];
    float4 segment = _OmniH2Table[256+bin];
    int anchor = ((int)(power.x + segment.x) * 65536) + (int)(power.y + segment.y);
    int index = OmniH2Index(m,low / asfloat(bits & 0x7f800000u),bin,anchor,
        power.z+segment.z,power.w);
    return OmniH2StoreFormat(index,range.z);
}

float OmniH2DecodeMapped(float raw, float4 range, float rayLength)
{
    int index = OmniH2LoadFormat(raw,range.z);
    float scaled = OmniH2LogScaledDistance(index,rayLength,float4(range.xy,0,0));
    return RadialMapLog2ScaledDistance(scaled) / rayLength;
}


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
    if (OmniH2Active(_RadialGlobal_LinearDepthRange) && rawDepth != 0.0f)
    {
        float3 ray = OmniRadialReconstructPerspectiveView(inverseProjection,clipPosition,1.0f);
        return ray * OmniH2DecodeMapped(rawDepth,_RadialGlobal_LinearDepthRange,length(ray));
    }
    if (_RadialGlobal_LinearDepthRange.w > 0.0f && !OmniH2Active(_RadialGlobal_LinearDepthRange))
    {
        float eyeDepth = OmniRadialDecodeLinearEyeDepth(rawDepth, _RadialGlobal_LinearDepthRange);
        return OmniRadialReconstructPerspectiveView(inverseProjection, clipPosition, eyeDepth);
    }

    return OmniRadialResolveMappedView(inverseProjection, clipPosition, rawDepth, mappedDepthRow, splitProjection);
}
#endif
