#ifndef UNIVERSAL_SSAO_INCLUDED
#define UNIVERSAL_SSAO_INCLUDED

// Quality Constants
#if defined(_SAMPLE_COUNT_HIGH)
    static const int SAMPLE_COUNT               = 12;
    static const int GTAO_STEP_COUNT            = 6;
    static const int GTAO_DIRECTION_COUNT       = 4;
#elif defined(_SAMPLE_COUNT_MEDIUM)
    static const int SAMPLE_COUNT               = 8;
    static const int GTAO_STEP_COUNT            = 4;
    static const int GTAO_DIRECTION_COUNT       = 2;
#else
    static const int SAMPLE_COUNT               = 4;
    static const int GTAO_STEP_COUNT            = 2;
    static const int GTAO_DIRECTION_COUNT       = 1;
#endif

// Textures and Caller-defined macros for sampling (must be defined before SSAOCommon include)
TEXTURE2D_HALF(_BlueNoiseTexture);
SAMPLER(sampler_BlitTexture);
#define SSAO_COMMON_SAMPLE_BASEMAP(uv)                              half4(SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_BlitTexture, UnityStereoTransformScreenSpaceTex(uv)))
#define SSAO_COMMON_SAMPLE_BASEMAP_R(uv)                            half(SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_BlitTexture, UnityStereoTransformScreenSpaceTex(uv)).r)
#define SSAO_COMMON_SAMPLE_BLUE_NOISE(uv)                           SAMPLE_TEXTURE2D(_BlueNoiseTexture, sampler_PointRepeat, UnityStereoTransformScreenSpaceTex(uv)).a
#define SSAO_COMMON_FETCH_DEPTH(samplePos, screenSize, downsample)  SampleDepth(samplePos / screenSize, downsample)
#define SSAO_COMMON_DECLARE_UNIFORMS

// Includes
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderVariablesFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"

#if defined(_GTAO_DEPTH_PYRAMID)
// Prefiltered depth pyramid, every MIP packed into one surface with MIP 0 at the AO resolution.
TYPED_TEXTURE2D_X(float, _GTAODepthPyramid);
float4 _GTAODepthPyramidSize;               // xy = MIP 0 viewport size
float4 _GTAODepthPyramidParams;             // x = MIP sampling offset, y = highest usable MIP level, z = MIP footprint cap
float4 _GTAODepthPyramidMipLevelOffsets[4]; // xy = where each MIP sits in the packed pyramid

#define SSAO_COMMON_LOAD_PYRAMID_DEPTH(coord)  LOAD_TEXTURE2D_X(_GTAODepthPyramid, coord).r
#define SSAO_COMMON_PYRAMID_MIP_OFFSET(mip)    int2(_GTAODepthPyramidMipLevelOffsets[mip].xy)
#endif

// #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAOCommon.hlsl" // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#ifndef UNIVERSAL_SSAO_COMMON_INCLUDED // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#define UNIVERSAL_SSAO_COMMON_INCLUDED // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// Shared SSAO/GTAO library used by both the fragment path (SSAO.hlsl) and the compute path (GTAO.compute).
// Callers must define the following macros before including this file:
//   SSAO_COMMON_SAMPLE_BASEMAP(uv)                      - sample the AO accumulation texture (rgba)
//   SSAO_COMMON_SAMPLE_BASEMAP_R(uv)                    - sample the AO accumulation texture (r only)
//   SSAO_COMMON_SAMPLE_BLUE_NOISE(uv)                   - sample the blue noise texture
//   SSAO_COMMON_FETCH_DEPTH(samplePos, screenSize, ds)  - fetch scene depth at a sample position
//
// Under _GTAO_DEPTH_PYRAMID, callers also define:
//   SSAO_COMMON_LOAD_PYRAMID_DEPTH(coord)               - load the prefiltered depth pyramid at a packed coordinate
//   SSAO_COMMON_PYRAMID_MIP_OFFSET(mipLevel)            - where a MIP level sits in the packed pyramid (int2)
//
// The compute path (GTAO.compute) additionally defines:
//   GTAO_COMPUTE_PATH        - guards fragment-only code (SampleDepth, UNITY_UNROLL)
//   GTAO_STEP_COUNT          - runtime uniform (vs compile-time constant in fragment path)
//   GTAO_DIRECTION_COUNT     - runtime uniform (vs compile-time constant in fragment path)

#include "Packages/com.unity.render-pipelines.core/Runtime/Sampling/Common.hlsl" // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl" // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#define SCREEN_PARAMS               GetScaledScreenParams() // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// Shared uniform declarations — activated when SSAO_COMMON_DECLARE_UNIFORMS is defined by the caller.
// Functions in this file never read these globals directly; all inputs are passed as explicit parameters.
#ifdef SSAO_COMMON_DECLARE_UNIFORMS // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
half4 _SSAOParams; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
half4 _SSAOParams2; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
float4 _AODepthToViewParams; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
float4 _SourceSize; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#if defined(_TEMPORAL_FILTERING) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
half _SSAOTemporalRotation; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
uint _SSAOTemporalOffset;    // Valid range: [0,3] // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#define TemporalRotation            _SSAOTemporalRotation // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#define TemporalOffset              _SSAOTemporalOffset // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half TemporalRotation  = 0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const uint TemporalOffset    = 0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
half _SSAOHistoryLength; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
half _SSAOGhostingMitigation; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#if defined(_BLUE_NOISE) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
half4 _SSAOBlueNoiseParams; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#define BlueNoiseScale              _SSAOBlueNoiseParams.xy // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#define BlueNoiseOffset             _SSAOBlueNoiseParams.zw // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half2 BlueNoiseScale   = 0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half2 BlueNoiseOffset  = 0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#endif // SSAO_COMMON_DECLARE_UNIFORMS // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// Constants
static const half kContrast = half(0.6); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half kGeometryCoeff = half(0.8); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half kBeta = half(0.004); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half kEpsilon = half(0.0001); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const float kFalloffFadeStartScale = 0.75; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

static const float GOLDEN_RATIO = 1.6180339887; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const uint R1_ALPHA_UINT = 2654435769u;  // (golden_ratio - 1) * (1 << 32) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const float SKY_DEPTH_VALUE = 0.00001; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_POINT_ONE = half(0.1); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_MINUS_ONE = half(-1.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_ZERO = half(0.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_HALF = half(0.5); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_ONE = half(1.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half4 HALF4_ONE = half4(1.0, 1.0, 1.0, 1.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_TWO = half(2.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_TWO_PI = half(6.28318530717958647693); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_FOUR = half(4.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const half HALF_INV_NINE = half(0.11111111111111111111); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
static const float FLOAT_HUNDRED = 100.0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

struct GTAOConfig // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half intensity; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half radius; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half downsample; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half falloff; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float4 depthToViewParams; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half gtaoMinimumRadiusInPixels; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half gtaoFOVCorrection; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half2 screenSizeDownsampled; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half2 blueNoiseScale; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half2 blueNoiseOffset; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half temporalRotation; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    uint temporalOffset; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Depth pyramid, filled under _GTAO_DEPTH_PYRAMID and zero otherwise.
    int2 pyramidMip0Size; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float pyramidMipSamplingOffset; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    int pyramidHighestMipLevel; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float pyramidMaxMipFootprintFraction; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
}; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

GTAOConfig CreateGTAOConfig(half4 ssaoParams, half4 ssaoParams2, float4 depthToViewParams, half2 blueNoiseScale, half2 blueNoiseOffset, half temporalRotation, uint temporalOffset) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    GTAOConfig config = (GTAOConfig)0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.intensity = ssaoParams.x; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.radius = ssaoParams.y; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.downsample = ssaoParams.z; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.falloff = ssaoParams.w; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.depthToViewParams = depthToViewParams; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.gtaoMinimumRadiusInPixels = ssaoParams2.x; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.gtaoFOVCorrection = ssaoParams2.y; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.screenSizeDownsampled = ssaoParams2.zw; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.blueNoiseScale = blueNoiseScale; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.blueNoiseOffset = blueNoiseOffset; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.temporalRotation = temporalRotation; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.temporalOffset = temporalOffset; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return config; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

void SetGTAODepthPyramidConfig(inout GTAOConfig config, float4 pyramidSize, float4 pyramidParams) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.pyramidMip0Size = (int2)pyramidSize.xy; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.pyramidMipSamplingOffset = pyramidParams.x; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.pyramidHighestMipLevel = (int)pyramidParams.y; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    config.pyramidMaxMipFootprintFraction = pyramidParams.z; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#ifndef GTAO_COMPUTE_PATH // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
// For Downsampled SSAO we need to adjust the UV coordinates
// so it hits the center of the pixel inside the depth texture.
// The texelSize multiplier is 1.0 when DOWNSAMPLE is enabled, otherwise 0.0
#define ADJUSTED_DEPTH_UV(uv, downsample) uv.xy + ((_CameraDepthTexture_TexelSize.xy * 0.5) * (1.0 - (downsample - 0.5) * 2.0)) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
float SampleDepth(float2 uv, half downsample) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return SampleSceneDepth(ADJUSTED_DEPTH_UV(uv.xy, downsample)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// ------------------------------------------------------------------
// Shared Helper Functions
// ------------------------------------------------------------------
half4 PackAOAndNormal(half ao, half3 n) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    n *= HALF_HALF; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    n += HALF_HALF; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return half4(ao, n); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half3 GetPackedNormal(half4 p) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return p.gba * HALF_TWO - HALF_ONE; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half GetPackedAO(half4 p) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return p.r; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half CompareNormal(half3 d1, half3 d2) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return smoothstep(kGeometryCoeff, HALF_ONE, dot(d1, d2)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float2 GetScreenSpacePosition(float2 uv, half downsample) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return float2(uv * SCREEN_PARAMS.xy * downsample); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialScreenSpace.hlsl" // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float GetLinearEyeDepth(float rawDepth) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_ORTHOGRAPHIC) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return LinearDepthToEyeDepth(rawDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    if (OmniRadialSplitProjectionEnabled()) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        return OmniRadialDecodePerspectiveEyeDepth(rawDepth, OmniRadialMappedProjectionDepthRow()); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return LinearEyeDepth(rawDepth, _ZBufferParams); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float3 OmniGtaoPhysicalPosition(float3 mappedPosition) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    if (!OmniRadialScreenEnabled()) return mappedPosition; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // URP GTAO stores positive eye depth as view Z.
    float3 mappedCameraRelative = _OmniRadialCamera_ViewRow0.xyz * mappedPosition.x + // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        _OmniRadialCamera_ViewRow1.xyz * mappedPosition.y - // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        _OmniRadialCamera_ViewRow2.xyz * mappedPosition.z; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float3 physicalCameraRelative = OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float3 physicalPosition = OmniRadialScreenPositionVS(mappedPosition, physicalCameraRelative); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return float3(physicalPosition.xy, -physicalPosition.z); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float3 GetPositionVSFromEyeDepth(float2 positionSS, float eyeDepth, float4 depthToViewParams) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(SUPPORTS_FOVEATED_RENDERING_NON_UNIFORM_RASTER) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    UNITY_BRANCH if (_FOVEATED_RENDERING_NON_UNIFORM_RASTER) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    { // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        positionSS = RemapFoveatedRenderingNonUniformToLinear(positionSS); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    } // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#if defined(_ORTHOGRAPHIC) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return OmniGtaoPhysicalPosition(float3(positionSS * depthToViewParams.xy - depthToViewParams.zw, eyeDepth)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return OmniGtaoPhysicalPosition(float3((positionSS * depthToViewParams.xy - depthToViewParams.zw) * eyeDepth, eyeDepth)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float3 GetPositionVS(float2 positionSS, float depth, float4 depthToViewParams) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return GetPositionVSFromEyeDepth(positionSS, GetLinearEyeDepth(depth), depthToViewParams); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// View vector in view space. Orthographic cameras have a constant view direction along -Z.
half3 GetViewVectorVS(float3 positionVS) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_ORTHOGRAPHIC) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return half3(0, 0, -1); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return half3(normalize(-positionVS)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// Checks if the fragment should skip AO (sky or beyond falloff).
inline bool ShouldSkipAO(float rawDepth, half halfEyeDepth, half falloff) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return rawDepth == UNITY_RAW_FAR_CLIP_VALUE || rawDepth < SKY_DEPTH_VALUE || halfEyeDepth > falloff; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// Packing.hlsl uses `real`, which can resolve to min16float in this compute path.
// Use float math for history depth packing to avoid precision/overflow issues near 1.0.
float2 PackFloatToR8G8Safe(float value) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    uint packedBits = (uint)round(saturate(value) * 65535.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return float2((packedBits & 0xFFu) / 255.0, ((packedBits >> 8) & 0xFFu) / 255.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float UnpackFloatFromR8G8Safe(float2 value) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    uint lo = (uint)round(saturate(value.x) * 255.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    uint hi = (uint)round(saturate(value.y) * 255.0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return ((hi << 8) | lo) / 65535.0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float4 CreateHistoryData(float ao, float depth, float reciprocalHistoryFrameCount) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float4 historyData; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    historyData.xy = PackFloatToR8G8Safe(depth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    historyData.z = saturate(ao); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    historyData.w = saturate(reciprocalHistoryFrameCount); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return historyData; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// ------------------------------------------------------------------
// Shared GTAO Functions
// ------------------------------------------------------------------

float2 FastAcosGTAO(float2 x) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float2 outVal = -0.156583 * abs(x) + HALF_PI; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    outVal *= sqrt(saturate(1.0 - abs(x))); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return lerp(PI - outVal, outVal, step(0.0, x)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float2 GetDirectionGTAO_BlueNoise(float2 uv, int dirIdx, float rcpDirectionCount, float2 blueNoiseOffset, float2 blueNoiseScale, float temporalRotation) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    const float lerpVal = float(dirIdx) * rcpDirectionCount; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float noise = SSAO_COMMON_SAMPLE_BLUE_NOISE((uv + blueNoiseOffset) * blueNoiseScale + lerpVal); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_TEMPORAL_FILTERING) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    noise = frac(noise + temporalRotation); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    const float sliceAngle = (float(dirIdx) + noise) * PI * rcpDirectionCount; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float sinAngle, cosAngle; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    sincos(sliceAngle, sinAngle, cosAngle); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return float2(cosAngle, sinAngle); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float2 GetDirectionGTAO_IGN(float2 positionSS, int dirIdx, float temporalRotation, half rcpDirectionCount) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float noise = InterleavedGradientNoise(positionSS, 0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_TEMPORAL_FILTERING) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    static const float rotations[6] = { 60.0, 300.0, 180.0, 240.0, 120.0, 0.0 }; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    noise = frac(noise + temporalRotation + (rotations[(uint)dirIdx % 6] / 360.0)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    const float sliceAngle = (float(dirIdx) + noise) * PI * rcpDirectionCount; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float sinAngle, cosAngle; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    sincos(sliceAngle, sinAngle, cosAngle); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return float2(cosAngle, sinAngle); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half GetOffsetGTAO_BlueNoise(float2 uv, half2 blueNoiseOffset, half2 blueNoiseScale, uint temporalOffset) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    const half blueNoise = SSAO_COMMON_SAMPLE_BLUE_NOISE((uv + blueNoiseOffset) * blueNoiseScale); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Low-discrepancy step offset via golden ratio
    float offset = blueNoise * GOLDEN_RATIO; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_TEMPORAL_FILTERING) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    static const float offsets[4] = { 0.0, 0.5, 0.25, 0.75 }; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    offset += offsets[temporalOffset]; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return frac(offset); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half GetOffsetGTAO_IGN(uint2 positionSS, uint temporalOffset) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_TEMPORAL_FILTERING) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Use a stable 4-phase pattern for temporal accumulation.
    float offset = 0.25 * ((positionSS.y - positionSS.x) & 0x3); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    static const float offsets[4] = { 0.0, 0.5, 0.25, 0.75 }; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    offset = frac(offset + offsets[temporalOffset]); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Different seed than slice angle's IGN to decorrelate X/Y noise.
    float offset = InterleavedGradientNoise(float2(positionSS), 1); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return offset; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float GetHorizonAngle(float maxH, float candidateH, float distSq, half invRadiusSq) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Quadratic falloff to zero at radius boundary
    half falloff = saturate(1.0 - (distSq * invRadiusSq)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Raise horizon blended by falloff
    return max(maxH, lerp(maxH, candidateH, falloff)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float LoadGTAODepthPyramid(GTAOConfig config, float2 positionSS, int mipLevel) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_GTAO_DEPTH_PYRAMID) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Clamped to the level's own rectangle, otherwise an out of range tap reads a neighbouring level.
    int2 mipSize = max(1, config.pyramidMip0Size >> mipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    int2 loadCoord = clamp(int2(floor(positionSS)) >> mipLevel, int2(0, 0), mipSize - 1); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    int2 mipOffset = SSAO_COMMON_PYRAMID_MIP_OFFSET(mipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    return SSAO_COMMON_LOAD_PYRAMID_DEPTH(mipOffset + loadCoord); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return 0.0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

int SelectGTAODepthPyramidMip(GTAOConfig config, float offsetLength, int highestMipLevel) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_GTAO_DEPTH_PYRAMID) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float mipLevel = log2(max(offsetLength, 1.0)) - config.pyramidMipSamplingOffset; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return (int)clamp(floor(mipLevel + 0.5), 0.0, (float)highestMipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return 0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

int SelectGTAODepthPyramidMipCeiling(GTAOConfig config, float unclampedRadiusSS) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_GTAO_DEPTH_PYRAMID) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float ceilingLevel = log2(max(config.pyramidMaxMipFootprintFraction * unclampedRadiusSS, 1.0)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return (int)clamp(floor(ceilingLevel), 0.0, (float)config.pyramidHighestMipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return 0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float FetchSampleEyeDepth(GTAOConfig config, float2 samplePos, int mipLevel) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_GTAO_DEPTH_PYRAMID) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return LoadGTAODepthPyramid(config, samplePos, mipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return GetLinearEyeDepth(SSAO_COMMON_FETCH_DEPTH(samplePos, config.screenSizeDownsampled, config.downsample)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float GetGTAOCenterEyeDepth(GTAOConfig config, float2 positionSS, float centerRawDepth) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_GTAO_DEPTH_PYRAMID) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Same source as the taps, or every horizon is biased against a point no tap can see.
    return LoadGTAODepthPyramid(config, positionSS, 0); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return GetLinearEyeDepth(centerRawDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

void UpdateHorizon(inout float maxHorizon, float2 samplePos, float3 V, float3 positionVS, float sampleEyeDepth, float4 depthToViewParams, half invRadiusSq) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float3 samplePosVS = GetPositionVSFromEyeDepth(samplePos, sampleEyeDepth, depthToViewParams); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float3 deltaPos = samplePosVS - positionVS; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float deltaLenSq = dot(deltaPos, deltaPos); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float currHorizon = dot(deltaPos, V) * rsqrt(deltaLenSq); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    maxHorizon = GetHorizonAngle(maxHorizon, currHorizon, deltaLenSq, invRadiusSq); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half IntegrateArcCosWeighted(float2 horizonAngles, float n, float sinN, float cosN) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Double the horizon angles for the double-angle cosine terms
    float doubledHorizon0 = horizonAngles.x * 2.0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float doubledHorizon1 = horizonAngles.y * 2.0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Analytical cosine-weighted arc integral (GTAO paper)
    return 0.25 * ((-cos(doubledHorizon0 - n) + cosN + doubledHorizon0 * sinN) + (-cos(doubledHorizon1 - n) + cosN + doubledHorizon1 * sinN)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

float2 EstimateSliceVisibility(GTAOConfig config, int dirIdx, float2 uv, float2 positionSS, float3 positionVS, half3 V, float3 normalVS, float fovCorrectedRadiusSS, half invRadiusSq, half rayOffset, half rcpDirectionCount, int highestMipLevel) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#if defined(_BLUE_NOISE) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float2 dir = GetDirectionGTAO_BlueNoise(uv, dirIdx, rcpDirectionCount, config.blueNoiseOffset, config.blueNoiseScale, config.temporalRotation); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float2 dir = GetDirectionGTAO_IGN(positionSS, dirIdx, config.temporalRotation, rcpDirectionCount); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    float3 sliceN = normalize(cross(float3(dir.xy, 0.0), V)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float3 projN = normalVS - sliceN * dot(normalVS, sliceN); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float projNLen = length(projN); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float cosN = saturate(dot(projN / projNLen, V)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    float3 T = cross(V, sliceN); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float N = -sign(dot(projN, T)) * acos(cosN); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Per-slice horizon accumulator: x = positive direction, y = negative direction.
    float sinN = sin(N); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float2 maxHorizons = float2(sinN, -sinN); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    const float pixelTooCloseThreshold  = 1.3; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    const float minStepFraction         = pixelTooCloseThreshold / fovCorrectedRadiusSS; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    const float rcpStepCount            = rcp(GTAO_STEP_COUNT); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Single step loop driving both directions. Step stride/noise computed once and reused.
    // Unroll for performance on the fragment path. On the compute path, keep the loop dynamic to support runtime quality settings.
#ifndef GTAO_COMPUTE_PATH // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    UNITY_UNROLL // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    for (int stepIdx = 0; stepIdx < GTAO_STEP_COUNT; stepIdx++) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    { // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        // R1 sequence using integer arithmetic for bit-exact frac()
        uint  stepSeed  = uint(dirIdx + stepIdx * GTAO_STEP_COUNT) * R1_ALPHA_UINT; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        float stepNoise = frac(rayOffset + UintToFloat01(stepSeed)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        float rayStep   = (float(stepIdx) + stepNoise) * rcpStepCount; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        rayStep         = rayStep * rayStep + minStepFraction; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        float offsetLength = rayStep * fovCorrectedRadiusSS; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        float2 stepVec  = round(offsetLength * dir); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

        int mipLevel = SelectGTAODepthPyramidMip(config, offsetLength, highestMipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

        // positive direction
        float2 samplePos = positionSS + stepVec; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        float sampleEyeDepth = FetchSampleEyeDepth(config, samplePos, mipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        UpdateHorizon(maxHorizons.x, samplePos, V, positionVS, sampleEyeDepth, config.depthToViewParams, invRadiusSq); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

        // negative direction
        samplePos = positionSS - stepVec; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        sampleEyeDepth = FetchSampleEyeDepth(config, samplePos, mipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        UpdateHorizon(maxHorizons.y, samplePos, V, positionVS, sampleEyeDepth, config.depthToViewParams, invRadiusSq); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    } // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Convert horizon cosines to signed angles relative to slice normal N.
    float2 horizonAcos = FastAcosGTAO(maxHorizons); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    maxHorizons.x = N + max(-horizonAcos.x - N, -HALF_PI); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    maxHorizons.y = N + min( horizonAcos.y - N,  HALF_PI); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // (visibility, maxVisibility) summed across slices and divided once by the caller.
    // maxVisibility = the integral with horizons fully open, normalizing visibility into [0, 1].
    return float2(projNLen * IntegrateArcCosWeighted(maxHorizons, N, sinN, cosN), projNLen * (N * sinN + cosN)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half EvaluateGTAOValue(GTAOConfig config, float2 uv, float2 positionSS, float3 positionVS, half3 V, half3 normal, float eyeDepth) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float3 normalVS = TransformWorldToViewNormal(normal); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    normalVS = float3(normalVS.xy, -normalVS.z); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Shrink origin toward camera at grazing angles to avoid the surface itself being a horizon.
    positionVS *= lerp(0.997, 1.0, abs(dot(normalVS, V))); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // The world space radius projected to screen, before gtaoMinimumRadiusInPixels raises it.
#if defined(_ORTHOGRAPHIC) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float unclampedRadiusSS    = config.radius * config.gtaoFOVCorrection; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float fovCorrectedRadiusSS = max(unclampedRadiusSS, config.gtaoMinimumRadiusInPixels); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float invEffectiveRadius   = config.gtaoFOVCorrection / fovCorrectedRadiusSS; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float unclampedRadiusSS    = config.radius * config.gtaoFOVCorrection * rcp(eyeDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float fovCorrectedRadiusSS = max(unclampedRadiusSS, config.gtaoMinimumRadiusInPixels); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float invEffectiveRadius   = config.gtaoFOVCorrection / (fovCorrectedRadiusSS * eyeDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half invRadiusSq = invEffectiveRadius * invEffectiveRadius; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    int highestMipLevel = SelectGTAODepthPyramidMipCeiling(config, unclampedRadiusSS); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#if defined(_BLUE_NOISE) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        half rayOffset = GetOffsetGTAO_BlueNoise(uv, config.blueNoiseOffset, config.blueNoiseScale, config.temporalOffset); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#else // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        half rayOffset = GetOffsetGTAO_IGN((uint2)positionSS, config.temporalOffset); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    const half rcpDirectionCount = half(rcp(GTAO_DIRECTION_COUNT)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float2 acc = 0; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Unroll for performance on the fragment path. On the compute path, keep the loop dynamic to support runtime quality settings.
#if !defined(GTAO_COMPUTE_PATH) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    UNITY_UNROLL // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
#endif // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    for (int dirIdx = 0; dirIdx < GTAO_DIRECTION_COUNT; dirIdx++) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    { // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        acc += EstimateSliceVisibility(config, dirIdx, uv, positionSS, positionVS, V, normalVS, fovCorrectedRadiusSS, invRadiusSq, rayOffset, rcpDirectionCount, highestMipLevel); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    } // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    half integral = acc.y > half(1e-5) ? saturate(acc.x / acc.y) : HALF_ONE; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half ao = HALF_ONE - PositivePow(integral, config.intensity); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    half fadeFactor = smoothstep(config.falloff * kFalloffFadeStartScale, config.falloff, eyeDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    ao *= (HALF_ONE - fadeFactor); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    return ao; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

half4 EvaluateGTAO(GTAOConfig config, float2 uv, float2 positionSS, float3 positionVS, half3 V, half3 normal, float eyeDepth) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half ao = EvaluateGTAOValue(config, uv, positionSS, positionVS, V, normal, eyeDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Return the packed ao + normals
    return PackAOAndNormal(ao, normal); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.


// ------------------------------------------------------------------
// Shared Temporal Filter
// ------------------------------------------------------------------

void ResolverAABB(half aabbScale, half2 uv, half2 screenSize, // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    inout half minColor, inout half maxColor, inout half filterColor) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half2 texelSize = rcp(screenSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    half s00 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2(-1, -1) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s10 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2( 0, -1) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s20 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2( 1, -1) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s01 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2(-1,  0) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s11 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2( 0,  0) * texelSize); // center // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s21 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2( 1,  0) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s02 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2(-1,  1) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s12 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2( 0,  1) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half s22 = SSAO_COMMON_SAMPLE_BASEMAP_R(uv + half2( 1,  1) * texelSize); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Gaussian weighted filtering (3x3 kernel)
    static const half cornerWeight = 0.0625h;  // 1.0h / 16.0h // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    static const half edgeWeight   = 0.125h;   // 2.0h / 16.0h // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    static const half centerWeight = 0.25h;    // 4.0h / 16.0h // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    half filtered = s00 * cornerWeight + s10 * edgeWeight + s20 * cornerWeight // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
                  + s01 * edgeWeight   + s11 * centerWeight + s21 * edgeWeight // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
                  + s02 * cornerWeight + s12 * edgeWeight + s22 * cornerWeight; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Variance-based AABB
    half m1 = s00 + s10 + s20 + s01 + s11 + s21 + s02 + s12 + s22; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half m2 = s00*s00 + s10*s10 + s20*s20 + s01*s01 + s11*s11 + s21*s21 + s02*s02 + s12*s12 + s22*s22; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    half mean = m1 * HALF_INV_NINE; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half stddev = sqrt(max(0, m2 * HALF_INV_NINE - mean * mean)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    minColor = mean - aabbScale * stddev; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    maxColor = mean + aabbScale * stddev; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    filterColor = filtered; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    minColor = min(minColor, filtered); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    maxColor = max(maxColor, filtered); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

#endif //UNIVERSAL_SSAO_COMMON_INCLUDED // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.


// Fragment-specific uniform params
float4 _CameraViewTopLeftCorner[2];
float4x4 _CameraViewProjections[2]; // Platform-agnostic projection matrix. Handle both non-XR and XR modes.
float4 _ProjectionParams2;
float4 _CameraViewXExtent[2];
float4 _CameraViewYExtent[2];
float4 _CameraViewZExtent[2];

#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialScreenSpace.hlsl" // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
float OmniExperimentSsaoEyeDepth(float rawDepth) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
{ // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    if (OmniRadialSplitProjectionEnabled()) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        return OmniRadialDecodePerspectiveEyeDepth(rawDepth, OmniRadialMappedProjectionDepthRow()); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return GetLinearEyeDepth(rawDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
} // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
float3 ReconstructViewPos(float2 uv, float eyeDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

// Textures
TEXTURE2D_X_HALF(_ScreenSpaceOcclusionTexture);
TEXTURE2D_X_HALF(_SSAOHistoryTexture);
TEXTURE2D_X(_MotionVectorTexture);

// Local convenience aliases for entry point functions
#define INTENSITY               _SSAOParams.x
#define RADIUS                  _SSAOParams.y
#define DOWNSAMPLE              _SSAOParams.z
#define FALLOFF                 _SSAOParams.w

#if defined(USING_STEREO_MATRICES)
    #define unity_eyeIndex unity_StereoEyeIndex
#else
    #define unity_eyeIndex 0
#endif

// Hardcoded random UV values that improves performance.
// The values were taken from this function:
// r = frac(43758.5453 * sin( dot(float2(12.9898, 78.233), uv)) ));
// Indices  0 to 19 are for u = 0.0
// Indices 20 to 39 are for u = 1.0
static half SSAORandomUV[40] =
{
    0.00000000,  // 00
    0.33984375,  // 01
    0.75390625,  // 02
    0.56640625,  // 03
    0.98437500,  // 04
    0.07421875,  // 05
    0.23828125,  // 06
    0.64062500,  // 07
    0.35937500,  // 08
    0.50781250,  // 09
    0.38281250,  // 10
    0.98437500,  // 11
    0.17578125,  // 12
    0.53906250,  // 13
    0.28515625,  // 14
    0.23137260,  // 15
    0.45882360,  // 16
    0.54117650,  // 17
    0.12941180,  // 18
    0.64313730,  // 19

    0.92968750,  // 20
    0.76171875,  // 21
    0.13333330,  // 22
    0.01562500,  // 23
    0.00000000,  // 24
    0.10546875,  // 25
    0.64062500,  // 26
    0.74609375,  // 27
    0.67968750,  // 28
    0.35156250,  // 29
    0.49218750,  // 30
    0.12500000,  // 31
    0.26562500,  // 32
    0.62500000,  // 33
    0.44531250,  // 34
    0.17647060,  // 35
    0.44705890,  // 36
    0.93333340,  // 37
    0.87058830,  // 38
    0.56862750,  // 39
};

// ------------------------------------------------------------------
// Fragment-Specific Functions
// ------------------------------------------------------------------

half EncodeAO(half x)
{
    #if UNITY_COLORSPACE_GAMMA
        return half(1.0 - max(LinearToSRGB(1.0 - saturate(x)), 0.0));
    #else
        return x;
    #endif
}

// Pseudo random number generator
half GetRandomVal(half u, half sampleIndex)
{
    return SSAORandomUV[u * 20 + sampleIndex];
}

// Sample point picker
half3 PickSamplePoint(float2 uv, int sampleIndex, half sampleIndexHalf, half rcpSampleCount, half3 centerNormal, float2 pixelDensity)
{
    half3 v;
#if defined(_BLUE_NOISE)
    const half lerpVal = sampleIndexHalf * rcpSampleCount;
    const half noise = SSAO_COMMON_SAMPLE_BLUE_NOISE(((uv + BlueNoiseOffset) * BlueNoiseScale) + lerpVal);
    const half u = frac(GetRandomVal(HALF_ZERO, sampleIndexHalf).x + noise) * HALF_TWO - HALF_ONE;
    // Wrap theta to [0, TWO_PI) in float first: sincos range-reduces large arguments differently per GPU.
    const float theta = (GetRandomVal(HALF_ONE, sampleIndexHalf).x + noise) * (TWO_PI * FLOAT_HUNDRED);
    const half wrappedTheta = half(frac(theta * INV_TWO_PI) * TWO_PI);
    const half u2 = half(sqrt(HALF_ONE - u * u));
    half sinTheta, cosTheta;
    sincos(wrappedTheta, sinTheta, cosTheta);

    v = half3(u2 * cosTheta, u2 * sinTheta, u);
    v *= (dot(centerNormal, v) >= HALF_ZERO) * HALF_TWO - HALF_ONE;
    v *= lerp(0.1, 1.0, lerpVal * lerpVal);
#else
    const float2 positionSS = GetScreenSpacePosition(uv, DOWNSAMPLE);
    const half noise = half(InterleavedGradientNoise(positionSS, sampleIndex));
    const half u = frac(GetRandomVal(HALF_ZERO, sampleIndex) + noise) * HALF_TWO - HALF_ONE;
    const half theta = (GetRandomVal(HALF_ONE, sampleIndex) + noise) * HALF_TWO_PI;
    const half u2 = half(sqrt(HALF_ONE - u * u));
    half sinTheta, cosTheta;
    sincos(theta, sinTheta, cosTheta);

    v = half3(u2 * cosTheta, u2 * sinTheta, u);
    v *= sqrt((sampleIndexHalf + HALF_ONE) * rcpSampleCount);
    v = faceforward(v, -centerNormal, v);
#endif

    v *= RADIUS;
    v.xy *= pixelDensity;
    return v;
}

float SampleAndGetLinearEyeDepth(float2 uv)
{
    const float rawDepth = SampleDepth(uv, DOWNSAMPLE);
    // return GetLinearEyeDepth(rawDepth); // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float standardLinearDepth = OmniExperimentSsaoEyeDepth(rawDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return OmniRadialScreenPhysicalLinearEyeDepth( // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        ReconstructViewPos(uv, standardLinearDepth), // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        standardLinearDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
}

// This returns a vector in world unit (not a position), from camera to the given point described by uv screen coordinate and depth (in absolute world unit).
float3 ReconstructViewPos(float2 uv, float eyeDepth)
{
    float2 omniRasterUV = uv; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    #if defined(SUPPORTS_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
    UNITY_BRANCH if (_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
    {
        uv = RemapFoveatedRenderingNonUniformToLinear(uv);
    }
    #endif

    if (OmniRadialScreenEnabled()) // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        eyeDepth = OmniExperimentSsaoEyeDepth(SampleDepth(omniRasterUV, DOWNSAMPLE)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    // Screen is y-inverted.
    uv.y = 1.0 - uv.y;

    // view pos in world space
    float3 viewPos;
#if defined(_ORTHOGRAPHIC)
    float zScale = eyeDepth * _ProjectionParams.w; // divide by far plane
    viewPos = _CameraViewTopLeftCorner[unity_eyeIndex].xyz
                        + _CameraViewXExtent[unity_eyeIndex].xyz * uv.x
                        + _CameraViewYExtent[unity_eyeIndex].xyz * uv.y
                        + _CameraViewZExtent[unity_eyeIndex].xyz * zScale;
#else
    float zScale = eyeDepth * _ProjectionParams2.x; // divide by near plane
    viewPos = _CameraViewTopLeftCorner[unity_eyeIndex].xyz
                        + _CameraViewXExtent[unity_eyeIndex].xyz * uv.x
                        + _CameraViewYExtent[unity_eyeIndex].xyz * uv.y;
    viewPos *= zScale;
#endif

    // return viewPos; // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    return OmniRadialScreenToPhysicalCameraRelative(viewPos); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
}

// Try reconstructing normal accurately from depth buffer.
// Low:    DDX/DDY on the current pixel
// Medium: 3 taps on each direction | x | * | y |
// High:   5 taps on each direction: | z | x | * | y | w |
// https://atyuwen.github.io/posts/normal-reconstruction/
// https://wickedengine.net/2019/09/22/improved-normal-reconstruction-from-depth/
half3 ReconstructNormal(float2 uv, float eyeDepth, float3 vpos, float2 pixelDensity)
{
    #if defined(_SOURCE_DEPTH_LOW)
        return half3(normalize(cross(ddy(vpos), ddx(vpos))));
    #else
        float2 delta = float2(_SourceSize.zw * 2.0) * rcp(pixelDensity);

        // Sample the neighbour fragments
        float2 lUV = float2(-delta.x, 0.0);
        float2 rUV = float2(delta.x, 0.0);
        float2 uUV = float2(0.0, delta.y);
        float2 dUV = float2(0.0, -delta.y);

        float3 l1 = float3(uv + lUV, 0.0); l1.z = SampleAndGetLinearEyeDepth(l1.xy); // Left1
        float3 r1 = float3(uv + rUV, 0.0); r1.z = SampleAndGetLinearEyeDepth(r1.xy); // Right1
        float3 u1 = float3(uv + uUV, 0.0); u1.z = SampleAndGetLinearEyeDepth(u1.xy); // Up1
        float3 d1 = float3(uv + dUV, 0.0); d1.z = SampleAndGetLinearEyeDepth(d1.xy); // Down1

        // Determine the closest horizontal and vertical pixels...
        // horizontal: left = 0.0 right = 1.0
        // vertical  : down = 0.0    up = 1.0
        #if defined(_SOURCE_DEPTH_MEDIUM)
             uint closest_horizontal = l1.z > r1.z ? 0 : 1;
             uint closest_vertical   = d1.z > u1.z ? 0 : 1;
        #else
            float3 l2 = float3(uv + lUV * 2.0, 0.0); l2.z = SampleAndGetLinearEyeDepth(l2.xy); // Left2
            float3 r2 = float3(uv + rUV * 2.0, 0.0); r2.z = SampleAndGetLinearEyeDepth(r2.xy); // Right2
            float3 u2 = float3(uv + uUV * 2.0, 0.0); u2.z = SampleAndGetLinearEyeDepth(u2.xy); // Up2
            float3 d2 = float3(uv + dUV * 2.0, 0.0); d2.z = SampleAndGetLinearEyeDepth(d2.xy); // Down2

            const uint closest_horizontal = abs( (2.0 * l1.z - l2.z) - eyeDepth) < abs( (2.0 * r1.z - r2.z) - eyeDepth) ? 0 : 1;
            const uint closest_vertical   = abs( (2.0 * d1.z - d2.z) - eyeDepth) < abs( (2.0 * u1.z - u2.z) - eyeDepth) ? 0 : 1;
        #endif

        // Calculate the triangle, in a counter-clockwize order, to
        // use based on the closest horizontal and vertical depths.
        // h == 0.0 && v == 0.0: p1 = left,  p2 = down
        // h == 1.0 && v == 0.0: p1 = down,  p2 = right
        // h == 1.0 && v == 1.0: p1 = right, p2 = up
        // h == 0.0 && v == 1.0: p1 = up,    p2 = left
        // Calculate the view space positions for the three points...
        float3 P1;
        float3 P2;
        if (closest_vertical == 0)
        {
            P1 = closest_horizontal == 0 ? l1 : d1;
            P2 = closest_horizontal == 0 ? d1 : r1;
        }
        else
        {
            P1 = closest_horizontal == 0 ? u1 : r1;
            P2 = closest_horizontal == 0 ? l1 : u1;
        }

        // Use the cross product to calculate the normal...
        return half3(normalize(cross(ReconstructViewPos(P2.xy, P2.z) - vpos, ReconstructViewPos(P1.xy, P1.z) - vpos)));
    #endif
}

half3 SampleNormal(float2 uv, float eyeDepth, float2 pixelDensity)
{
    #if defined(_SOURCE_DEPTH_NORMALS)
        return half3(SampleSceneNormals(uv));
    #else
        float3 vpos = ReconstructViewPos(uv, eyeDepth);
        return ReconstructNormal(uv, eyeDepth, vpos, pixelDensity);
    #endif
}

// Distance-based AO estimator based on Morgan 2011
// "Alchemy screen-space ambient obscurance algorithm"
// http://graphics.cs.williams.edu/papers/AlchemyHPG11/
half4 FragSSAO(Varyings input)
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    float2 uv = input.texcoord;

    float centerRawDepth = SampleDepth(uv, DOWNSAMPLE);
    // float centerEyeDepth = GetLinearEyeDepth(centerRawDepth); // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float centerStandardLinearDepth = OmniExperimentSsaoEyeDepth(centerRawDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float centerEyeDepth = OmniRadialScreenPhysicalLinearEyeDepth( // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        ReconstructViewPos(uv, centerStandardLinearDepth), // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        centerStandardLinearDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half centerHalfEyeDepth = half(centerEyeDepth);
    if (ShouldSkipAO(centerRawDepth, centerHalfEyeDepth, FALLOFF))
        return PackAOAndNormal(HALF_ZERO, HALF_ZERO);

    float2 pixelDensity;
    #if defined(SUPPORTS_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
    UNITY_BRANCH if (_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
    {
        pixelDensity = RemapFoveatedRenderingDensity(RemapFoveatedRenderingNonUniformToLinear(uv));
    }
    else
    #endif
    {
        pixelDensity = float2(1.0f, 1.0f);
    }

    // Normal for this fragment
    half3 centerNormal = SampleNormal(uv, centerEyeDepth, pixelDensity);

    // View position for this fragment
    float3 centerViewPos = ReconstructViewPos(uv, centerEyeDepth);

    // Parameters used in coordinate conversion
    half3 camTransform000102 = half3(_CameraViewProjections[unity_eyeIndex]._m00, _CameraViewProjections[unity_eyeIndex]._m01, _CameraViewProjections[unity_eyeIndex]._m02);
    half3 camTransform101112 = half3(_CameraViewProjections[unity_eyeIndex]._m10, _CameraViewProjections[unity_eyeIndex]._m11, _CameraViewProjections[unity_eyeIndex]._m12);

    const half rcpSampleCount = half(rcp(SAMPLE_COUNT));
    half ao = HALF_ZERO;
    half sHalf = HALF_MINUS_ONE;
    UNITY_UNROLL
    for (int s = 0; s < SAMPLE_COUNT; s++)
    {
        sHalf += HALF_ONE;

        // Sample point
        half3 v_s1 = PickSamplePoint(uv, s, sHalf, rcpSampleCount, centerNormal, pixelDensity);
        half3 vpos_s1 = half3(centerViewPos + v_s1);
        half3 omniMappedVpos_s1 = half3( // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            OmniRadialScreenToMappedCameraRelative(vpos_s1)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        half2 spos_s1 = half2(
            // camTransform000102.x * vpos_s1.x + camTransform000102.y * vpos_s1.y + camTransform000102.z * vpos_s1.z, // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            // camTransform101112.x * vpos_s1.x + camTransform101112.y * vpos_s1.y + camTransform101112.z * vpos_s1.z // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            camTransform000102.x * omniMappedVpos_s1.x + camTransform000102.y * omniMappedVpos_s1.y + camTransform000102.z * omniMappedVpos_s1.z, // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            camTransform101112.x * omniMappedVpos_s1.x + camTransform101112.y * omniMappedVpos_s1.y + camTransform101112.z * omniMappedVpos_s1.z // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        );

        half zDist;
        half2 uv_s1_01;
        #if defined(_ORTHOGRAPHIC)
            zDist = centerHalfEyeDepth;
            uv_s1_01 = saturate((spos_s1 + HALF_ONE) * HALF_HALF);
        #else
            zDist = half(-dot(UNITY_MATRIX_V[2].xyz, vpos_s1));
            // uv_s1_01 = saturate(half2(spos_s1 * rcp(zDist) + HALF_ONE) * HALF_HALF); // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            half omniMappedZDist = half(-dot( // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
                UNITY_MATRIX_V[2].xyz, omniMappedVpos_s1)); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            uv_s1_01 = saturate(half2( // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
                spos_s1 * rcp(omniMappedZDist) + HALF_ONE) * HALF_HALF); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        #endif

        #if defined(SUPPORTS_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
        UNITY_BRANCH if (_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
        {
            uv_s1_01 = RemapFoveatedRenderingLinearToNonUniform(uv_s1_01);
        }
        #endif

        // Relative depth of the sample point
        float rawDepth_s = SampleDepth(uv_s1_01, DOWNSAMPLE);
        // float eyeDepth_s = GetLinearEyeDepth(rawDepth_s); // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        float standardLinearDepth_s = OmniExperimentSsaoEyeDepth(rawDepth_s); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        float eyeDepth_s = OmniRadialScreenPhysicalLinearEyeDepth( // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            ReconstructViewPos(uv_s1_01, standardLinearDepth_s), // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
            standardLinearDepth_s); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

        // We need to make sure we not use the AO value if the sample point it's outside the radius or if it's the sky...
        half halfEyeDepth_s = half(eyeDepth_s);
        half isInsideRadius = abs(zDist - halfEyeDepth_s) < RADIUS ? 1.0 : 0.0;
        isInsideRadius *= rawDepth_s > SKY_DEPTH_VALUE ? 1.0 : 0.0;

        // Relative postition of the sample point
        half3 v_s2 = half3(ReconstructViewPos(uv_s1_01, eyeDepth_s) - centerViewPos);

        // Estimate the obscurance value
        half dotVal = dot(v_s2, centerNormal) - kBeta * centerHalfEyeDepth;
        half a1 = max(dotVal, HALF_ZERO);
        half a2 = dot(v_s2, v_s2) + kEpsilon;
        ao += a1 * rcp(a2) * isInsideRadius;
    }

    // Intensity normalization
    ao *= RADIUS;

    // Calculate falloff...
    half falloff = HALF_ONE - centerHalfEyeDepth * half(rcp(FALLOFF));
    falloff = falloff*falloff;

    // Apply contrast + intensity + falloff^2
    ao = PositivePow(saturate(ao * INTENSITY * falloff * rcpSampleCount), kContrast);

    // Return the packed ao + normals
    return PackAOAndNormal(ao, centerNormal);
}


// ------------------------------------------------------------------
// GTAO (Ground Truth Ambient Occlusion)
// ------------------------------------------------------------------

half4 FragGTAO(Varyings input)
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    float2 uv = input.texcoord;

    GTAOConfig config = CreateGTAOConfig(_SSAOParams, _SSAOParams2, _AODepthToViewParams, BlueNoiseScale, BlueNoiseOffset, TemporalRotation, TemporalOffset);
#if defined(_GTAO_DEPTH_PYRAMID)
    SetGTAODepthPyramidConfig(config, _GTAODepthPyramidSize, _GTAODepthPyramidParams);
#endif

    float2 positionSS = input.positionCS.xy;

    float centerRawDepth = SampleDepth(uv, config.downsample);
    // float centerEyeDepth = GetGTAOCenterEyeDepth(config, positionSS, centerRawDepth); // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float centerMappedEyeDepth = GetGTAOCenterEyeDepth(config, positionSS, centerRawDepth); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float3 positionVS = GetPositionVSFromEyeDepth(positionSS, centerMappedEyeDepth, config.depthToViewParams); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    float centerEyeDepth = positionVS.z; // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    // Skip on this pixel's own depth, not the far-biased pyramid MIP 0.
    // half centerRawEyeDepth = half(GetLinearEyeDepth(centerRawDepth)); // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half centerRawEyeDepth = half(GetPositionVSFromEyeDepth( // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
        positionSS, OmniExperimentSsaoEyeDepth(centerRawDepth), config.depthToViewParams).z); // Added in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.

    float2 pixelDensity;
    #if defined(SUPPORTS_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
    UNITY_BRANCH if (_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
    {
        pixelDensity = RemapFoveatedRenderingDensity(RemapFoveatedRenderingNonUniformToLinear(uv));
    }
    else
    #endif
    {
        pixelDensity = float2(1.0f, 1.0f);
    }
    half3 centerNormal = SampleNormal(uv, centerEyeDepth, pixelDensity);

    if (ShouldSkipAO(centerRawDepth, centerRawEyeDepth, config.falloff))
        return PackAOAndNormal(HALF_ZERO, centerNormal);

    // float3 positionVS = GetPositionVSFromEyeDepth(positionSS, centerEyeDepth, config.depthToViewParams); // Removed in Omni Unreleased: Reconstruct physical scene positions for screen-space ambient occlusion.
    half3 V = GetViewVectorVS(positionVS);

    return EvaluateGTAO(config, uv, positionSS, positionVS, V, centerNormal, centerEyeDepth);
}

// ------------------------------------------------------------------
// Unified SSAO Fragment Shader Entry Point
// ------------------------------------------------------------------
half4 SSAO(Varyings input) : SV_Target
{
#if defined(_GTAO_MODE) || defined(_GTAO_DEPTH_PYRAMID)
    return FragGTAO(input);
#else
    return FragSSAO(input);
#endif
}


// ------------------------------------------------------------------
// Bilateral Blur
// ------------------------------------------------------------------

// Geometry-aware separable bilateral filter
half4 Blur(const float2 uv, const float2 delta) : SV_Target
{
    half4 p0 =  SSAO_COMMON_SAMPLE_BASEMAP(uv                       );
    half4 p1a = SSAO_COMMON_SAMPLE_BASEMAP(uv - delta * 1.3846153846);
    half4 p1b = SSAO_COMMON_SAMPLE_BASEMAP(uv + delta * 1.3846153846);
    half4 p2a = SSAO_COMMON_SAMPLE_BASEMAP(uv - delta * 3.2307692308);
    half4 p2b = SSAO_COMMON_SAMPLE_BASEMAP(uv + delta * 3.2307692308);

    half3 n0 = GetPackedNormal(p0);

    half w0  =                                           half(0.2270270270);
    half w1a = CompareNormal(n0, GetPackedNormal(p1a)) * half(0.3162162162);
    half w1b = CompareNormal(n0, GetPackedNormal(p1b)) * half(0.3162162162);
    half w2a = CompareNormal(n0, GetPackedNormal(p2a)) * half(0.0702702703);
    half w2b = CompareNormal(n0, GetPackedNormal(p2b)) * half(0.0702702703);

    half s = half(0.0);
    s += GetPackedAO(p0)  * w0;
    s += GetPackedAO(p1a) * w1a;
    s += GetPackedAO(p1b) * w1b;
    s += GetPackedAO(p2a) * w2a;
    s += GetPackedAO(p2b) * w2b;
    s *= rcp(w0 + w1a + w1b + w2a + w2b);

    return PackAOAndNormal(s, n0);
}

// Geometry-aware bilateral filter (single pass/small kernel)
half BlurSmall(const float2 uv, const float2 delta)
{
    half4 p0 = SSAO_COMMON_SAMPLE_BASEMAP(uv                            );
    half4 p1 = SSAO_COMMON_SAMPLE_BASEMAP(uv + float2(-delta.x, -delta.y));
    half4 p2 = SSAO_COMMON_SAMPLE_BASEMAP(uv + float2( delta.x, -delta.y));
    half4 p3 = SSAO_COMMON_SAMPLE_BASEMAP(uv + float2(-delta.x,  delta.y));
    half4 p4 = SSAO_COMMON_SAMPLE_BASEMAP(uv + float2( delta.x,  delta.y));

    half3 n0 = GetPackedNormal(p0);

    half w0 = HALF_ONE;
    half w1 = CompareNormal(n0, GetPackedNormal(p1));
    half w2 = CompareNormal(n0, GetPackedNormal(p2));
    half w3 = CompareNormal(n0, GetPackedNormal(p3));
    half w4 = CompareNormal(n0, GetPackedNormal(p4));

    half s = HALF_ZERO;
    s += GetPackedAO(p0) * w0;
    s += GetPackedAO(p1) * w1;
    s += GetPackedAO(p2) * w2;
    s += GetPackedAO(p3) * w3;
    s += GetPackedAO(p4) * w4;

    return s *= rcp(w0 + w1 + w2 + w3 + w4);
}

half4 HorizontalBlur(Varyings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    const float2 uv = input.texcoord;
    const float2 delta = float2(_SourceSize.z * rcp(DOWNSAMPLE), 0.0);
    return Blur(uv, delta);
}

half4 VerticalBlur(Varyings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    const float2 uv = input.texcoord;
    const float2 delta = float2(0.0, _SourceSize.w * rcp(DOWNSAMPLE));
    return Blur(uv, delta);
}

half4 FinalBlur(Varyings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    const float2 uv = input.texcoord;
    const float2 delta = _SourceSize.zw * rcp(DOWNSAMPLE);
    return HALF_ONE - BlurSmall(uv, delta );
}


// ------------------------------------------------------------------
// Gaussian Blur
// ------------------------------------------------------------------

// https://software.intel.com/content/www/us/en/develop/blogs/an-investigation-of-fast-real-time-gpu-based-image-blur-algorithms.html
half GaussianBlur(half2 uv, half2 pixelOffset)
{
    half colOut = 0;

    // Kernel width 7 x 7
    const int stepCount = 2;

    const half gWeights[stepCount] ={
       0.44908,
       0.05092
    };
    const half gOffsets[stepCount] ={
       0.53805,
       2.06278
    };

    UNITY_UNROLL
    for( int i = 0; i < stepCount; i++ )
    {
        half2 texCoordOffset = gOffsets[i] * pixelOffset;
        half4 p1 = SSAO_COMMON_SAMPLE_BASEMAP(uv + texCoordOffset);
        half4 p2 = SSAO_COMMON_SAMPLE_BASEMAP(uv - texCoordOffset);
        half col = p1.r + p2.r;
        colOut += gWeights[i] * col;
    }

    return colOut;
}

half4 HorizontalGaussianBlur(Varyings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    half2 uv = input.texcoord;
    half2 delta = half2(_SourceSize.z * rcp(DOWNSAMPLE), HALF_ZERO);

    half g = GaussianBlur(uv, delta);
    return half4(g, g, g, 1);
}

half4 VerticalGaussianBlur(Varyings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    half2 uv = input.texcoord;
    half2 delta = half2(HALF_ZERO, _SourceSize.w * rcp(DOWNSAMPLE));

    half g = HALF_ONE - GaussianBlur(uv, delta);
    return half4(g, g, g, 1);
}


// ------------------------------------------------------------------
// Kawase Blur
// ------------------------------------------------------------------

///////////////////////////////////////////////////////////////////////////////////////////////////////////////
// Developed by Masaki Kawase, Bunkasha Games
// Used in DOUBLE-S.T.E.A.L. (aka Wreckless)
// From his GDC2003 Presentation: Frame Buffer Postprocessing Effects in  DOUBLE-S.T.E.A.L (Wreckless)
///////////////////////////////////////////////////////////////////////////////////////////////////////////////
half KawaseBlurFilter( half2 texCoord, half2 pixelSize, half iteration )
{
    half2 texCoordSample;
    half2 halfPixelSize = pixelSize * HALF_HALF;
    half2 dUV = ( pixelSize.xy * half2( iteration, iteration ) ) + halfPixelSize.xy;

    half cOut;

    // Sample top left pixel
    texCoordSample.x = texCoord.x - dUV.x;
    texCoordSample.y = texCoord.y + dUV.y;

    cOut = SSAO_COMMON_SAMPLE_BASEMAP_R(texCoordSample);

    // Sample top right pixel
    texCoordSample.x = texCoord.x + dUV.x;
    texCoordSample.y = texCoord.y + dUV.y;

    cOut += SSAO_COMMON_SAMPLE_BASEMAP_R(texCoordSample);

    // Sample bottom right pixel
    texCoordSample.x = texCoord.x + dUV.x;
    texCoordSample.y = texCoord.y - dUV.y;
    cOut += SSAO_COMMON_SAMPLE_BASEMAP_R(texCoordSample);

    // Sample bottom left pixel
    texCoordSample.x = texCoord.x - dUV.x;
    texCoordSample.y = texCoord.y - dUV.y;

    cOut += SSAO_COMMON_SAMPLE_BASEMAP_R(texCoordSample);

    // Average
    cOut *= half(0.25);

    return cOut;
}

half4 KawaseBlur(Varyings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    half2 uv = input.texcoord;
    half2 texelSize = _SourceSize.zw * rcp(DOWNSAMPLE);

    half col = KawaseBlurFilter(uv, texelSize, 0);
    col = HALF_ONE - col;

    return half4(col, col, col, 1);
}


#endif //UNIVERSAL_SSAO_INCLUDED
