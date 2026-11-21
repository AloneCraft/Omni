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

bool OmniRadialTryPreviousObjectRelative(float3 positionOS, out float3 mantissa, out float exponent)
{
    mantissa = 0.0f;
    exponent = 0.0f;
#if !defined(OMNI_RADIAL_SHADERGRAPH_PROPERTIES) && !defined(UNITY_DOTS_INSTANCING_ENABLED) && !defined(OMNI_BRG_SIDECAR)
    float4 exponents = _RadialGlobal_PreviousRadialTransformExponents;
    if (exponents.z > 0.5f && exponents.w > 0.5f)
    {
        float3 local = float3(
            dot(_RadialGlobal_PreviousRadialTransformBasisRow0.xyz, positionOS),
            dot(_RadialGlobal_PreviousRadialTransformBasisRow1.xyz, positionOS),
            dot(_RadialGlobal_PreviousRadialTransformBasisRow2.xyz, positionOS));
        // 前フレームの基準点で符号化済みのため、基準点の移動差を重ねない。
        RadialAddExponentVectors(_RadialGlobal_PreviousRadialTransformRelative.xyz, exponents.x,
            local, exponents.y, mantissa, exponent);
        return true;
    }
#endif
    return false;
}

float3 OmniRadialPreviousCameraRelative(float3 previousPositionOS)
{
    float4 previousState = OmniRadialCameraPreviousStateValue();
    float4 previousCurve = OmniRadialCameraPreviousCurveValue();
    float4 previousEye = OmniRadialCameraPreviousEyeRelativeValue();
    float3 objectMantissa;
    float objectExponent;

    if (OmniRadialUsesSharedUnityTransform())
    {
        float3 previousWorld = mul(
            UNITY_PREV_MATRIX_M, float4(previousPositionOS, 1.0f)).xyz;
        // Unity Transformの位置はworld origin基準のfloatなので、前回originを経由します。
        float3 previousOriginMantissa;
        float previousOriginExponent;
        OmniRadialCameraPreviousOrigin(previousOriginMantissa, previousOriginExponent);
        RadialAddExponentVectors(
            previousOriginMantissa, previousOriginExponent,
            previousWorld, 0.0f,
            objectMantissa, objectExponent);
    }
    else if (!OmniRadialTryPreviousObjectRelative(previousPositionOS, objectMantissa, objectExponent))
    {
        // 前フレームの物体履歴を持たない経路のobject centerは現在のwarp center基準です。
        // centerの移動量（現在center - 前回center）を1回足すと、world originを
        // 中継せず（原点から遠いと近い位置がfloat仮数から消える）前回warp center基準へ移せます。
        float3 centerMantissa;
        float centerExponent;
        OmniRadialCenterRelative(centerMantissa, centerExponent);

        float4 centerShift = OmniRadialCameraPreviousCenterShiftValue();
        float3 shiftedCenterMantissa;
        float shiftedCenterExponent;
        RadialAddExponentVectors(
            centerMantissa, centerExponent,
            centerShift.xyz, centerShift.w,
            shiftedCenterMantissa, shiftedCenterExponent);
        centerMantissa = shiftedCenterMantissa;
        centerExponent = shiftedCenterExponent;

        float4 exponents = OmniRadialTransformExponentsValue();
        float3 localMantissa = mul(OmniRadialBasis(), previousPositionOS);
        RadialAddExponentVectors(
            centerMantissa, centerExponent,
            localMantissa, exponents.y,
            objectMantissa, objectExponent);
    }

    bool presentationEye = previousState.z > 0.5f;
    bool fixedComparisonEye = previousState.z < -0.5f;
    if (presentationEye)
    {
        float3 shiftedMantissa;
        float shiftedExponent;
        RadialAddExponentVectors(
            objectMantissa, objectExponent,
            -previousEye.xyz, previousEye.w,
            shiftedMantissa, shiftedExponent);
        objectMantissa = shiftedMantissa;
        objectExponent = shiftedExponent;
    }

    RadialMapSample objectSample = RadialSampleRelativeExponent(
        objectMantissa, objectExponent,
        previousCurve.x, previousCurve.y,
        previousCurve.z, previousCurve.w);
    if (presentationEye)
    {
        return objectSample.mappedRelative;
    }

    RadialMapSample eyeSample = RadialSampleRelativeExponent(
        previousEye.xyz, previousEye.w,
        fixedComparisonEye ? 1.0f : previousCurve.x,
        fixedComparisonEye ? OMNI_RADIAL_MODE_IDENTITY : previousCurve.y,
        previousCurve.z,
        fixedComparisonEye ? 0.0f : previousCurve.w);
    return objectSample.mappedRelative - eyeSample.mappedRelative;
}

float3 OmniRadialPreviousCameraRelativeToView(float3 cameraRelative)
{
    float3 row0 = OmniRadialCameraPreviousViewRow0Value().xyz;
    float3 row1 = OmniRadialCameraPreviousViewRow1Value().xyz;
    float3 row2 = OmniRadialCameraPreviousViewRow2Value().xyz;
    return float3(
        dot(row0, cameraRelative),
        dot(row1, cameraRelative),
        dot(row2, cameraRelative));
}

float4 OmniRadialCurrentMotionClip(
    float3 cameraRelative,
    float4 rasterPositionCS)
{
    if (unity_OrthoParams.w > 0.5f)
    {
        return mul(UNITY_MATRIX_P, float4(
            OmniRadialCameraRelativeToView(cameraRelative), 1.0f));
    }

    // cameraRelativeなのでVPの平行移動列をw=0で除きます。NDC motionが使う
    // xy/wはこれで正しく、zだけはラスタ位置から保持してASWの深度を壊しません。
    float4 clipPosition = mul(
        _NonJitteredViewProjMatrix, float4(cameraRelative, 0.0f));
    clipPosition.z = rasterPositionCS.z;
    return clipPosition;
}

float4 OmniRadialPreviousMotionClip(float3 cameraRelative)
{
    if (unity_OrthoParams.w > 0.5f)
    {
        return mul(UNITY_MATRIX_P, float4(
            OmniRadialPreviousCameraRelativeToView(cameraRelative), 1.0f));
    }

    return mul(_PrevViewProjMatrix, float4(cameraRelative, 0.0f));
}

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

    // 初回、非Radialからの遷移、または剛体billboardは履歴の意味が確定しないため
    // 巨大な誤velocityを出さず、そのフレームだけゼロへ縮退します。
    if (OmniRadialCameraPreviousStateValue().x <= 0.5f ||
        OmniRadialUseRigidAnchorValue() > 0.5f)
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
    Alpha(SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).a,
        _BaseColor, _Cutoff);
#endif
#if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
#endif
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_MOTION_VECTORS))
        return float4(0, 0, 0, 0);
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
