// Motion Vectors の位置の計算です。Radial 写像後の camera-relative 位置を現在/前回で個別に再構成し、
// URP の非ジッター行列へ渡します。手書き Shader(RadialObjectMotionVectors.hlsl)と Shader Graph(RadialWarpNode.hlsl)が共有します。
#ifndef OMNI_RADIAL_MOTION_SPACE_INCLUDED
#define OMNI_RADIAL_MOTION_SPACE_INCLUDED

#if !defined(OMNI_RADIAL_INJECT_INCLUDED)
    #error "RadialMotionSpace.hlsl requires RadialInject.hlsl before inclusion."
#endif

bool OmniRadialTryPreviousObjectRelative(float3 positionOS, out float3 mantissa, out float exponent)
{
    mantissa = 0.0f;
    exponent = 0.0f;
#if !defined(UNITY_DOTS_INSTANCING_ENABLED) && !defined(OMNI_BRG_SIDECAR)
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
        objectMantissa, objectExponent, previousCurve.y, previousCurve.w);
    if (presentationEye)
    {
        return objectSample.mappedRelative;
    }

    RadialMapSample eyeSample = RadialSampleRelativeExponent(
        previousEye.xyz, previousEye.w,
        fixedComparisonEye ? OMNI_RADIAL_MODE_IDENTITY : previousCurve.y,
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

// 初回、非Radialからの遷移、または剛体billboardは履歴の意味が確定しないため、速度をゼロにします。
bool OmniRadialHasMotionHistory()
{
    return OmniRadialCameraPreviousStateValue().x > 0.5f && OmniRadialUseRigidAnchorValue() <= 0.5f;
}

#endif // OMNI_RADIAL_MOTION_SPACE_INCLUDED
