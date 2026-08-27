#ifndef OMNI_RADIAL_BRG_PARTICLE_INCLUDED
#define OMNI_RADIAL_BRG_PARTICLE_INCLUDED

// Saturn Meso BRG専用のDOTS Instancing契約です。
// Camera固有値はRadialBrgViewHeaderからだけを読み、Shader.SetGlobal*を正本にしません。

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/UnityInstancing.hlsl"
#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

#define RADIAL_BRG_PARTICLE_RECORD_BYTES 32u
#define RADIAL_BRG_Q32_UNIT_SCALE (1.0 / 4294967295.0)
#define RADIAL_BRG_Q31_UNIT_SCALE (1.0 / 2147483647.0)

CBUFFER_START(UnityPerMaterial)
    float4 _RadialBrgTint;
    float _RadialBrgInnerRadius;
    float _RadialBrgOuterRadius;
    float _RadialBrgVerticalHalfHeight;
    float _RadialBrgGravitationalParameter;
    float _RadialBrgSectorCount;
    float _RadialBrgParticleSizeScale;
    float _RadialBrgMissionTime;
CBUFFER_END

#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    UNITY_DOTS_INSTANCING_START(RadialBrgPropertyMetadata)
        UNITY_DOTS_INSTANCED_PROP(float4x4, _RadialBrgProjection)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow0)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow1)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow2)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgRadialSettings)
        UNITY_DOTS_INSTANCED_PROP(float4, _RadialBrgEyeRelative)
        UNITY_DOTS_INSTANCED_PROP(float4x4, _RadialBrgOrbitLocalToWorld)
        UNITY_DOTS_INSTANCED_PROP(uint, _RadialBrgParticleAddress)
    UNITY_DOTS_INSTANCING_END(RadialBrgPropertyMetadata)
#endif

struct RadialBrgParticleRecord
{
    uint radialFractionQ32;
    uint phaseWithinSectorQ32;
    int heightFractionQ31;
    uint packedOrbitKey;
    float sizeMeters;
    uint packedSpinAxis;
    float spinRate;
    uint spinPhaseQ32;
};

struct RadialBrgAttributes
{
    float4 positionOS : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct RadialBrgVaryings
{
    float4 positionCS : SV_POSITION;
    half4 color : COLOR0;
    float isValid : TEXCOORD0;
};

float4x4 RadialBrgProjection()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4x4, _RadialBrgProjection);
#else
    return UNITY_MATRIX_P;
#endif
}

float4 RadialBrgViewRow0()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow0);
#else
    return float4(1.0, 0.0, 0.0, 0.0);
#endif
}

float4 RadialBrgViewRow1()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow1);
#else
    return float4(0.0, 1.0, 0.0, 0.0);
#endif
}

float4 RadialBrgViewRow2()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgViewRow2);
#else
    return float4(0.0, 0.0, 1.0, 0.0);
#endif
}

float4 RadialBrgSettings()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgRadialSettings);
#else
    return float4(1.0, -1.0, 1.0, 0.0);
#endif
}

float4 RadialBrgEyeRelative()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialBrgEyeRelative);
#else
    return float4(0.0, 0.0, 0.0, 0.0);
#endif
}

float4x4 RadialBrgOrbitLocalToWorld()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4x4, _RadialBrgOrbitLocalToWorld);
#else
    return float4x4(
        1.0, 0.0, 0.0, 0.0,
        0.0, 1.0, 0.0, 0.0,
        0.0, 0.0, 1.0, 0.0,
        0.0, 0.0, 0.0, 1.0);
#endif
}


uint RadialBrgParticleBaseAddress()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    // ParticleAddressはper-instance metadataではなく、RawBuffer内の固定先頭offsetです。
    return UNITY_DOTS_INSTANCED_METADATA_NAME(uint, _RadialBrgParticleAddress) & 0x7fffffffu;
#else
    return 0u;
#endif
}

float RadialBrgQ32ToUnit(uint value)
{
    return (float)value * RADIAL_BRG_Q32_UNIT_SCALE;
}

float RadialBrgQ31ToSignedUnit(int value)
{
    return clamp((float)value * RADIAL_BRG_Q31_UNIT_SCALE, -1.0, 1.0);
}

RadialBrgParticleRecord RadialBrgLoadParticle()
{
    RadialBrgParticleRecord result = (RadialBrgParticleRecord)0;
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    uint instanceIndex = GetDOTSInstanceIndex();
    uint address = RadialBrgParticleBaseAddress() + (instanceIndex * RADIAL_BRG_PARTICLE_RECORD_BYTES);
    uint4 firstWords = DOTSInstanceData_Load4(address);
    uint4 secondWords = DOTSInstanceData_Load4(address + 16u);
    result.radialFractionQ32 = firstWords.x;
    result.phaseWithinSectorQ32 = firstWords.y;
    result.heightFractionQ31 = asint(firstWords.z);
    result.packedOrbitKey = firstWords.w;
    result.sizeMeters = asfloat(secondWords.x);
    result.packedSpinAxis = secondWords.y;
    result.spinRate = asfloat(secondWords.z);
    result.spinPhaseQ32 = secondWords.w;
#endif
    return result;
}

bool RadialBrgTryEvaluateParticle(
    RadialBrgParticleRecord particle,
    out float3 logicalPosition,
    inout float3 logicalOffset)
{
    float3 quadOffset = logicalOffset;
    logicalPosition = 0.0;
    logicalOffset = 0.0;
    float sectorCount = max(round(_RadialBrgSectorCount), 1.0);
    float innerRadius = max(_RadialBrgInnerRadius, 0.0);
    float outerRadius = max(_RadialBrgOuterRadius, innerRadius);
    float radius = lerp(innerRadius, outerRadius, RadialBrgQ32ToUnit(particle.radialFractionQ32));
    float size = particle.sizeMeters * _RadialBrgParticleSizeScale;
    float mu = max(_RadialBrgGravitationalParameter, 0.0);
    if (!isfinite(radius) || !isfinite(size) || !isfinite(mu) || radius <= 0.0 || size <= 0.0)
    {
        return false;
    }

    float sector = (float)(particle.packedOrbitKey & 0xffffu);
    if (sector >= sectorCount)
    {
        return false;
    }

    float sectorWidth = TWO_PI / sectorCount;
    float orbitClass = (float)(particle.packedOrbitKey >> 16u) / 65535.0;
    float angularVelocity = sqrt(mu / max(radius * radius * radius, 1.0e-18)) * (0.9 + (0.1 * orbitClass));
    float phase = (sector * sectorWidth) +
        (RadialBrgQ32ToUnit(particle.phaseWithinSectorQ32) * sectorWidth) +
        (angularVelocity * _RadialBrgMissionTime);
    float sine;
    float cosine;
    sincos(phase, sine, cosine);
    float3 radial = float3(cosine, 0.0, sine);
    float3 tangent = float3(-sine, 0.0, cosine);
    float height = RadialBrgQ31ToSignedUnit(particle.heightFractionQ31) * _RadialBrgVerticalHalfHeight;

    float spinPhase = RadialBrgQ32ToUnit(particle.spinPhaseQ32) * TWO_PI +
        (particle.spinRate * _RadialBrgMissionTime);
    float spinSine;
    float spinCosine;
    sincos(spinPhase, spinSine, spinCosine);
    float2 sourceOffset = float2(spinCosine * quadOffset.x - spinSine * quadOffset.y,
        spinSine * quadOffset.x + spinCosine * quadOffset.y);

    logicalPosition = (radial * radius) + float3(0.0, height, 0.0);
    logicalOffset = (tangent * sourceOffset.x) + (radial * sourceOffset.y);
    return all(isfinite(logicalPosition)) && all(isfinite(logicalOffset));
}

RadialBrgVaryings RadialBrgParticleVertex(RadialBrgAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    RadialBrgVaryings output = (RadialBrgVaryings)0;
    RadialBrgParticleRecord particle = RadialBrgLoadParticle();
    float size = max(particle.sizeMeters * _RadialBrgParticleSizeScale, 0.0);
    float3 logicalPosition;
    float3 logicalOffset = float3(input.positionOS.xy * size, 0.0);
    bool isValid = RadialBrgTryEvaluateParticle(particle, logicalPosition, logicalOffset);
    if (!isValid)
    {
        output.positionCS = float4(0.0, 0.0, 2.0, 1.0);
        output.color = 0.0;
        output.isValid = 0.0;
        return output;
    }

    float4x4 orbitLocalToWorld = RadialBrgOrbitLocalToWorld();
    float3 worldLogicalPosition = mul(orbitLocalToWorld, float4(logicalPosition, 1.0)).xyz;
    float3 worldLogicalOffset = mul((float3x3)orbitLocalToWorld, logicalOffset);
    if (!all(isfinite(worldLogicalPosition)) || !all(isfinite(worldLogicalOffset)))
    {
        output.positionCS = float4(0.0, 0.0, 2.0, 1.0);
        output.color = 0.0;
        output.isValid = 0.0;
        return output;
    }

    float4 settings = RadialBrgSettings();
    RadialMapSample sample = RadialSampleRelativeExponent(
        worldLogicalPosition,
        0.0,
        settings.x,
        settings.y,
        settings.z,
        settings.w);
    float4 eyeRelative = RadialBrgEyeRelative();
    float3 mappedEye = RadialMapRelativeExponent(
        eyeRelative.xyz,
        eyeRelative.w,
        settings.x,
        settings.y,
        settings.z,
        settings.w);
    float3 cameraRelative = sample.mappedRelative - mappedEye +
        RadialApplyJacobianForward(worldLogicalOffset, sample);
    float3 viewPosition = float3(
        dot(RadialBrgViewRow0().xyz, cameraRelative),
        dot(RadialBrgViewRow1().xyz, cameraRelative),
        dot(RadialBrgViewRow2().xyz, cameraRelative));
    output.positionCS = mul(RadialBrgProjection(), float4(viewPosition, 1.0));
    output.color = _RadialBrgTint;
    output.isValid = 1.0;
    return output;
}

half4 RadialBrgParticleFragment(RadialBrgVaryings input) : SV_Target
{
    clip(input.isValid - 0.5);
    return input.color;
}

half4 RadialBrgParticleDepthFragment(RadialBrgVaryings input) : SV_Target
{
    clip(input.isValid - 0.5);
    return 0.0;
}

#endif // OMNI_RADIAL_BRG_PARTICLE_INCLUDED
