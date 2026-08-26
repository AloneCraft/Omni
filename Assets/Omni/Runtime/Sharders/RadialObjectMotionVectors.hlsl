// Radial対象のMotionVectors用。絶対ViewProjを使わず、共通camera-relative投影を使う。
// 前フレームpacketが未配布の間は current=previous として安全にゼロmotionへ倒す。
#ifndef OMNI_RADIAL_OBJECT_MOTION_VECTORS_INCLUDED
#define OMNI_RADIAL_OBJECT_MOTION_VECTORS_INCLUDED

#pragma target 3.5
#pragma vertex vert
#pragma fragment frag

#pragma multi_compile_instancing
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl"
#if defined(LOD_FADE_CROSSFADE)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"

struct Attributes
{
    float4 position             : POSITION;
#if _ALPHATEST_ON || APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
    float2 uv                   : TEXCOORD0;
#endif
    float3 positionOld          : TEXCOORD4;
#if _ADD_PRECOMPUTED_VELOCITY
    float3 alembicMotionVector  : TEXCOORD5;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS                 : SV_POSITION;
    float4 positionCSNoJitter         : POSITION_CS_NO_JITTER;
    float4 previousPositionCSNoJitter : PREV_POSITION_CS_NO_JITTER;
#if _ALPHATEST_ON || APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
    float2 uv                         : TEXCOORD0;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings vert(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    const VertexPositionInputs vertexInput =
        GetVertexPositionInputs(input.position.xyz);
#if defined(_ALPHATEST_ON) || APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
    output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
#endif

    // current=previous のfail-open。Radial投影とDepth/Forwardのscreen位置を必ず一致させる。
    output.positionCS = vertexInput.positionCS;
    output.positionCSNoJitter = vertexInput.positionCS;
    output.previousPositionCSNoJitter = vertexInput.positionCS;
    return output;
}

float4 frag(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
#if defined(_ALPHATEST_ON)
    Alpha(SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).a,
        _BaseColor, _Cutoff);
#endif
#if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
#endif
#if defined(APPLICATION_SPACE_WARP_MOTION)
    #if APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
        clip((SampleAlbedoAlpha(input.uv,
            TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).a * _BaseColor.a) - 0.001);
    #endif
    return float4(CalcAswNdcMotionVectorFromCsPositions(
        input.positionCSNoJitter, input.previousPositionCSNoJitter), 1);
#else
    return float4(CalcNdcMotionVectorFromCsPositions(
        input.positionCSNoJitter, input.previousPositionCSNoJitter), 0, 0);
#endif
}

#endif // OMNI_RADIAL_OBJECT_MOTION_VECTORS_INCLUDED
