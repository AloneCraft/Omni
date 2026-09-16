#ifndef OMNI_RENDERING_REGRESSION_ECS_BRG_INCLUDED
#define OMNI_RENDERING_REGRESSION_ECS_BRG_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/UnityInstancing.hlsl"
#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

#define OMNI_REGRESSION_ECS_RECORD_BYTES 128u
#define OMNI_BRG_PROJECTION_ADDRESS 128u
#define OMNI_BRG_VIEW_ROW0_ADDRESS 192u
#define OMNI_BRG_VIEW_ROW1_ADDRESS 208u
#define OMNI_BRG_VIEW_ROW2_ADDRESS 224u
#define OMNI_BRG_SETTINGS_ADDRESS 240u
#define OMNI_BRG_EYE_ADDRESS 256u
#define OMNI_BRG_RECORD_ADDRESS 336u

CBUFFER_START(UnityPerMaterial)
    float4 _BaseColor;
CBUFFER_END

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 tangentOS : TANGENT;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    half4 color : COLOR0;
    float valid : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
};

struct MotionVaryings
{
    float4 positionCS : SV_POSITION;
    float4 positionCSNoJitter : POSITION_CS_NO_JITTER;
    float4 previousPositionCSNoJitter : PREV_POSITION_CS_NO_JITTER;
    float valid : TEXCOORD0;
};

float4 _OmniRadialCamera_OriginRelative;
float4 _OmniRadialCamera_PreviousState;
float4 _OmniRadialCamera_PreviousCurve;
float4 _OmniRadialCamera_PreviousEyeRelative;
float4 _OmniRadialCamera_PreviousOriginRelative;

uint OmniEcsBaseAddress()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return OMNI_BRG_RECORD_ADDRESS;
#else
    return 0u;
#endif
}

float4 OmniEcsLoad4(uint offset)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    uint address = OmniEcsBaseAddress() +
        GetDOTSInstanceIndex() * OMNI_REGRESSION_ECS_RECORD_BYTES + offset;
    return asfloat(DOTSInstanceData_Load4(address));
#else
    return 0.0;
#endif
}

float4x4 OmniEcsProjection()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    float4 p0 = asfloat(DOTSInstanceData_Load4(OMNI_BRG_PROJECTION_ADDRESS));
    float4 p1 = asfloat(DOTSInstanceData_Load4(OMNI_BRG_PROJECTION_ADDRESS + 16u));
    float4 p2 = asfloat(DOTSInstanceData_Load4(OMNI_BRG_PROJECTION_ADDRESS + 32u));
    float4 p3 = asfloat(DOTSInstanceData_Load4(OMNI_BRG_PROJECTION_ADDRESS + 48u));
    return float4x4(
        p0.x, p1.x, p2.x, p3.x,
        p0.y, p1.y, p2.y, p3.y,
        p0.z, p1.z, p2.z, p3.z,
        p0.w, p1.w, p2.w, p3.w);
#else
    return UNITY_MATRIX_P;
#endif
}

float4 OmniEcsSettings()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return asfloat(DOTSInstanceData_Load4(OMNI_BRG_SETTINGS_ADDRESS));
#else
    return float4(1, -1, 1, 0);
#endif
}

float4 OmniEcsEye()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return asfloat(DOTSInstanceData_Load4(OMNI_BRG_EYE_ADDRESS));
#else
    return 0.0;
#endif
}

float3 OmniEcsToView(float3 cameraRelative)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return float3(
        dot(asfloat(DOTSInstanceData_Load4(OMNI_BRG_VIEW_ROW0_ADDRESS)).xyz, cameraRelative),
        dot(asfloat(DOTSInstanceData_Load4(OMNI_BRG_VIEW_ROW1_ADDRESS)).xyz, cameraRelative),
        dot(asfloat(DOTSInstanceData_Load4(OMNI_BRG_VIEW_ROW2_ADDRESS)).xyz, cameraRelative));
#else
    return cameraRelative;
#endif
}

float3 OmniEcsEvaluateRelativeWithState(
    float3 positionOS,
    uint recordOffset,
    float4 settings,
    float4 eye)
{
    float4 center = OmniEcsLoad4(recordOffset);
    float4 row0 = OmniEcsLoad4(recordOffset + 16u);
    float4 row1 = OmniEcsLoad4(recordOffset + 32u);
    float4 row2 = OmniEcsLoad4(recordOffset + 48u);
    float3 localMantissa = float3(
        dot(row0.xyz, positionOS),
        dot(row1.xyz, positionOS),
        dot(row2.xyz, positionOS));
    float3 relative;
    float exponent;
    RadialAddExponentVectors(
        center.xyz, center.w,
        localMantissa, row0.w,
        relative, exponent);
    float3 mapped = RadialMapRelativeExponent(
        relative, exponent, settings.x, settings.y, settings.z, settings.w);
    float3 mappedEye = RadialMapRelativeExponent(
        eye.xyz, eye.w, settings.x, settings.y, settings.z, settings.w);
    return mapped - mappedEye;
}

float3 OmniEcsEvaluateRelative(float3 positionOS)
{
    return OmniEcsEvaluateRelativeWithState(
        positionOS, 0u, OmniEcsSettings(), OmniEcsEye());
}

float3 OmniEcsEvaluatePreviousRelative(float3 positionOS)
{
    float4 center = OmniEcsLoad4(64u);
    float3 shiftedMantissa;
    float shiftedExponent;
    RadialAddExponentVectors(
        center.xyz, center.w,
        -_OmniRadialCamera_OriginRelative.xyz,
        _OmniRadialCamera_OriginRelative.w,
        shiftedMantissa, shiftedExponent);
    float3 previousMantissa;
    float previousExponent;
    RadialAddExponentVectors(
        shiftedMantissa, shiftedExponent,
        _OmniRadialCamera_PreviousOriginRelative.xyz,
        _OmniRadialCamera_PreviousOriginRelative.w,
        previousMantissa, previousExponent);
    center = float4(previousMantissa, previousExponent);

    float4 row0 = OmniEcsLoad4(80u);
    float4 row1 = OmniEcsLoad4(96u);
    float4 row2 = OmniEcsLoad4(112u);
    float3 localMantissa = float3(
        dot(row0.xyz, positionOS),
        dot(row1.xyz, positionOS),
        dot(row2.xyz, positionOS));
    float3 relative;
    float exponent;
    RadialAddExponentVectors(
        center.xyz, center.w,
        localMantissa, row0.w,
        relative, exponent);
    float4 settings = _OmniRadialCamera_PreviousCurve;
    float4 eye = _OmniRadialCamera_PreviousEyeRelative;
    float3 mapped = RadialMapRelativeExponent(
        relative, exponent, settings.x, settings.y, settings.z, settings.w);
    float3 mappedEye = RadialMapRelativeExponent(
        eye.xyz, eye.w, settings.x, settings.y, settings.z, settings.w);
    return mapped - mappedEye;
}

float3 OmniEcsEvaluateNormal(float3 positionOS, float3 normalOS, float4 tangentOS)
{
    float3 tangent = normalize(tangentOS.xyz);
    float3 bitangent = normalize(cross(normalOS, tangent) * tangentOS.w);
    float3 center = OmniEcsEvaluateRelative(positionOS);
    float3 mappedTangent = OmniEcsEvaluateRelative(positionOS + tangent) - center;
    float3 mappedBitangent = OmniEcsEvaluateRelative(positionOS + bitangent) - center;
    float3 mappedNormal = cross(mappedTangent, mappedBitangent);
    return dot(mappedNormal, mappedNormal) > 1e-20
        ? normalize(mappedNormal)
        : normalize(normalOS);
}

Varyings OmniEcsVertex(Attributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    Varyings output = (Varyings)0;
    float3 cameraRelative = OmniEcsEvaluateRelative(input.positionOS.xyz);
    output.positionCS = mul(
        OmniEcsProjection(), float4(OmniEcsToView(cameraRelative), 1));
    output.color = _BaseColor;
    output.valid = all(isfinite(output.positionCS)) ? 1.0 : 0.0;
    output.normalWS = OmniEcsEvaluateNormal(
        input.positionOS.xyz, input.normalOS, input.tangentOS);
    return output;
}


MotionVaryings OmniEcsMotionVertex(Attributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    MotionVaryings output = (MotionVaryings)0;
    float3 currentRelative = OmniEcsEvaluateRelative(input.positionOS.xyz);
    float3 currentView = OmniEcsToView(currentRelative);
    output.positionCS = mul(OmniEcsProjection(), float4(currentView, 1));
    output.positionCSNoJitter = mul(
        _NonJitteredViewProjMatrix, float4(currentRelative, 0));

    if (_OmniRadialCamera_PreviousState.x <= 0.5)
    {
        output.previousPositionCSNoJitter = output.positionCSNoJitter;
    }
    else
    {
        float3 previousRelative = OmniEcsEvaluatePreviousRelative(input.positionOS.xyz);
        output.previousPositionCSNoJitter = mul(
            _PrevViewProjMatrix, float4(previousRelative, 0));
    }
    output.valid = all(isfinite(output.positionCS)) &&
        all(isfinite(output.positionCSNoJitter)) &&
        all(isfinite(output.previousPositionCSNoJitter)) ? 1.0 : 0.0;
    return output;
}

half4 OmniEcsFragment(Varyings input) : SV_Target
{
    clip(input.valid - 0.5);
    return input.color;
}

half4 OmniEcsDepthFragment(Varyings input) : SV_Target
{
    clip(input.valid - 0.5);
    return 0;
}

void OmniEcsDepthNormalsFragment(Varyings input, out half4 outNormalWS : SV_Target0)
{
    clip(input.valid - 0.5);
    float3 normalWS = normalize(input.normalWS);
#if defined(_GBUFFER_NORMALS_OCT)
    float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
    float2 remappedOctNormalWS = saturate(octNormalWS * 0.5 + 0.5);
    outNormalWS = half4(PackFloat2To888(remappedOctNormalWS), 0.0);
#else
    outNormalWS = half4(normalWS, 0.0);
#endif
}

float4 OmniEcsMotionFragment(MotionVaryings input) : SV_Target
{
    clip(input.valid - 0.5);
    return float4(CalcNdcMotionVectorFromCsPositions(
        input.positionCSNoJitter, input.previousPositionCSNoJitter), 0, 0);
}

#endif
