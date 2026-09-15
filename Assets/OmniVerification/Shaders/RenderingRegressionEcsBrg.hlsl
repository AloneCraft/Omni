#ifndef OMNI_RENDERING_REGRESSION_ECS_BRG_INCLUDED
#define OMNI_RENDERING_REGRESSION_ECS_BRG_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/UnityInstancing.hlsl"
#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

#define OMNI_REGRESSION_ECS_RECORD_BYTES 128u

CBUFFER_START(UnityPerMaterial)
    float4 _BaseColor;
CBUFFER_END

#if defined(UNITY_DOTS_INSTANCING_ENABLED)
UNITY_DOTS_INSTANCING_START(OmniRegressionEcsMetadata)
    UNITY_DOTS_INSTANCED_PROP(float4x4, _RadialBrgProjection)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow0)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow1)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow2)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgRadialSettings)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgEyeRelative)
    UNITY_DOTS_INSTANCED_PROP(float4x4, _RadialBrgOrbitLocalToWorld)
    UNITY_DOTS_INSTANCED_PROP(uint, _RadialBrgParticleAddress)
UNITY_DOTS_INSTANCING_END(OmniRegressionEcsMetadata)
#endif

struct Attributes
{
    float4 positionOS : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    half4 color : COLOR0;
    float valid : TEXCOORD0;
};

uint OmniEcsBaseAddress()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_DOTS_INSTANCED_METADATA_NAME(uint, _RadialBrgParticleAddress) & 0x7fffffffu;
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
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4x4, _RadialBrgProjection);
#else
    return UNITY_MATRIX_P;
#endif
}

float4 OmniEcsSettings()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgRadialSettings);
#else
    return float4(1, -1, 1, 0);
#endif
}

float4 OmniEcsEye()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgEyeRelative);
#else
    return 0.0;
#endif
}

float3 OmniEcsToView(float3 cameraRelative)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return float3(
        dot(UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow0).xyz, cameraRelative),
        dot(UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow1).xyz, cameraRelative),
        dot(UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow2).xyz, cameraRelative));
#else
    return cameraRelative;
#endif
}

float3 OmniEcsEvaluateRelative(float3 positionOS)
{
    float4 center = OmniEcsLoad4(0u);
    float4 row0 = OmniEcsLoad4(16u);
    float4 row1 = OmniEcsLoad4(32u);
    float4 row2 = OmniEcsLoad4(48u);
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
    float4 settings = OmniEcsSettings();
    float3 mapped = RadialMapRelativeExponent(
        relative, exponent, settings.x, settings.y, settings.z, settings.w);
    float4 eye = OmniEcsEye();
    float3 mappedEye = RadialMapRelativeExponent(
        eye.xyz, eye.w, settings.x, settings.y, settings.z, settings.w);
    return mapped - mappedEye;
}

Varyings OmniEcsVertex(Attributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    Varyings output = (Varyings)0;
    float3 cameraRelative = OmniEcsEvaluateRelative(input.positionOS.xyz);
    output.positionCS = mul(OmniEcsProjection(), float4(OmniEcsToView(cameraRelative), 1));
    output.color = _BaseColor;
    output.valid = all(isfinite(output.positionCS)) ? 1.0 : 0.0;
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

#endif
