// Core/RadialObjectMotionVectors.hlslの座標変換を使う土星専用の表面velocity。
#ifndef SATURN_RING_MOTION_INCLUDED
#define SATURN_RING_MOTION_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"
float4x4 _RingPreviousLocal;float _RingHistoryValid,_RingPreviousSeconds;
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
    else
    {
        // Precise/BRG packetのobject centerは現在のwarp center基準です。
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


float4 SaturnSurfaceVelocity(float3 p,float3 previous){
    if(_RingHistoryValid<.5)return 0;
    float4 currentClip=OmniRadialUsesLogicalTransform()?OmniRadialCurrentMotionClip(OmniRadialObjectToCameraRelative(p),OmniRadialInvariantLogicalClip(p)):mul(_NonJitteredViewProjMatrix,mul(UNITY_MATRIX_M,float4(p,1)));
    float3 old=mul(_RingPreviousLocal,float4(previous,1)).xyz;
    float4 previousClip=OmniRadialUsesLogicalTransform()?OmniRadialPreviousMotionClip(OmniRadialPreviousCameraRelative(old)):mul(_PrevViewProjMatrix,mul(UNITY_MATRIX_M,float4(old,1)));
    if(currentClip.w<=0||previousClip.w<=0)return 0;
    // procedural粒にはRenderer所有のunity_MotionVectorsParamsがない。
    // URP helperのforceNoMotion既定値を使わず、明示した粒履歴で有効性を決める。
    float2 velocity=(currentClip.xy/currentClip.w-previousClip.xy/previousClip.w)*.5;
    #if UNITY_UV_STARTS_AT_TOP
        velocity.y=-velocity.y;
    #endif
    return float4(velocity,0,0);
}
#endif
