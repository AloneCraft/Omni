// Radial対象のMotionVectors用。Radial写像後のcamera-relative位置を現在/前回で
// 個別に再構成し、URPの非ジッター行列へ渡します。巨大な絶対Logical座標は生成しません。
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

#include "RadialMotionSpace.hlsl"

#if defined(_ALPHATEST_ON) || APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
// 切り抜きの補助関数の名前と置き場所は URP の版と入力ファイルで違うため、どの入力ファイルにもある _BaseMap を直接読みます。
half OmniRadialMotionBaseMapAlpha(float2 uv)
{
    return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a;
}
#endif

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

    if (!OmniRadialUsesAnyTransform())
    {
#if defined(APPLICATION_SPACE_WARP_MOTION)
        output.positionCSNoJitter = mul(
            _NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.position));
        output.positionCS = output.positionCSNoJitter;
#else
        output.positionCS = vertexInput.positionCS;
        output.positionCSNoJitter = mul(
            _NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.position));
#endif
        float4 nativePreviousPosition =
            (unity_MotionVectorsParams.x == 1)
                ? float4(input.positionOld, 1.0f)
                : input.position;
#if _ADD_PRECOMPUTED_VELOCITY
        nativePreviousPosition -= float4(input.alembicMotionVector, 0.0f);
#endif
        output.previousPositionCSNoJitter = mul(
            _PrevViewProjMatrix,
            mul(UNITY_PREV_MATRIX_M, nativePreviousPosition));
        return output;
    }

    float3 currentCameraRelative =
        OmniRadialObjectToCameraRelative(input.position.xyz);
    float4 currentNoJitter = OmniRadialCurrentMotionClip(
        currentCameraRelative, vertexInput.positionCS);
#if defined(APPLICATION_SPACE_WARP_MOTION)
    output.positionCS = currentNoJitter;
#else
    output.positionCS = vertexInput.positionCS;
#endif
    output.positionCSNoJitter = currentNoJitter;

    float4 previousPosition =
        (unity_MotionVectorsParams.x == 1)
            ? float4(input.positionOld, 1.0f)
            : input.position;
#if _ADD_PRECOMPUTED_VELOCITY
    previousPosition -= float4(input.alembicMotionVector, 0.0f);
#endif

    if (!OmniRadialHasMotionHistory())
    {
        output.previousPositionCSNoJitter = currentNoJitter;
        return output;
    }

    float3 previousCameraRelative =
        OmniRadialPreviousCameraRelative(previousPosition.xyz);
    output.previousPositionCSNoJitter =
        OmniRadialPreviousMotionClip(previousCameraRelative);
    return output;
}

float4 frag(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
#if defined(_ALPHATEST_ON)
    #if defined(_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A) || defined(_GLOSSINESS_FROM_BASE_ALPHA)
        // アルファを滑らかさに使う設定では、画像のアルファを切り抜きに使いません。
        AlphaDiscard(_BaseColor.a, _Cutoff);
    #else
        AlphaDiscard(OmniRadialMotionBaseMapAlpha(input.uv) * _BaseColor.a, _Cutoff);
    #endif
#endif
#if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
#endif
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_MOTION_VECTORS))
        return float4(0, 0, 0, 0);
#if defined(APPLICATION_SPACE_WARP_MOTION)
    #if APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
        clip((OmniRadialMotionBaseMapAlpha(input.uv) * _BaseColor.a) - 0.001);
    #endif
    return float4(CalcAswNdcMotionVectorFromCsPositions(
        input.positionCSNoJitter, input.previousPositionCSNoJitter), 1);
#else
    return float4(CalcNdcMotionVectorFromCsPositions(
        input.positionCSNoJitter, input.previousPositionCSNoJitter), 0, 0);
#endif
}

#endif // OMNI_RADIAL_OBJECT_MOTION_VECTORS_INCLUDED
