// Radial対応シェーダーへ配布する、camera-relative GPU パケットのアダプタです。
//
// 正規のデータフローは次だけです。
// Logical pose -> mantissa/exponent -> GPU radial map -> objectMapped-eyeMapped
// -> rotation-only view -> projection
//
// ここでは絶対float world座標、CameraPos、Unity view/VP の平行移動を生成しません。
#ifndef SCALESPACE_RADIAL_INJECT_INCLUDED
#define SCALESPACE_RADIAL_INJECT_INCLUDED

#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

// RadialGlobalRenderSystem がカメラごとに MaterialPropertyBlock / global で配布します。
// EyeRelative は Logical eye - Logical warp center の mantissa/exponent です。Owner はゼロです。
// ViewRow は translation を含まない world->view 回転で、UnityのZ反転を既に含みます。
#if !defined(SCALESPACE_RADIAL_SHADERGRAPH_PROPERTIES)
CBUFFER_START(RadialGlobalPerMaterial)
    float  _RadialGlobal_RadialScale;
    float  _RadialGlobal_Mode;
    float  _RadialGlobal_LinearRadius;
    float  _RadialGlobal_Log2ViewScale;
    float4 _RadialGlobal_EyeRelative;
    float  _RadialGlobal_EyeRelativeExponent;
    float4 _RadialGlobal_ViewRow0;
    float4 _RadialGlobal_ViewRow1;
    float4 _RadialGlobal_ViewRow2;
    float  _RadialGlobal_UseRadialTransform;
    float4 _RadialGlobal_RadialTransformRelative;
    float4 _RadialGlobal_RadialTransformExponents;
    float4 _RadialGlobal_RadialTransformBasisRow0;
    float4 _RadialGlobal_RadialTransformBasisRow1;
    float4 _RadialGlobal_RadialTransformBasisRow2;
    float4 _RadialGlobal_RadialTransformNormalRow0;
    float4 _RadialGlobal_RadialTransformNormalRow1;
    float4 _RadialGlobal_RadialTransformNormalRow2;
    float  _RadialGlobal_UseRigidAnchor;
CBUFFER_END
#endif // !SCALESPACE_RADIAL_SHADERGRAPH_PROPERTIES

bool ScaleSpaceRadialUsesLogicalTransform()
{
    return _RadialGlobal_UseRadialTransform > 0.5f;
}

float3x3 ScaleSpaceRadialBasis()
{
    return float3x3(
        _RadialGlobal_RadialTransformBasisRow0.xyz,
        _RadialGlobal_RadialTransformBasisRow1.xyz,
        _RadialGlobal_RadialTransformBasisRow2.xyz);
}

float3x3 ScaleSpaceRadialNormalBasis()
{
    return float3x3(
        _RadialGlobal_RadialTransformNormalRow0.xyz,
        _RadialGlobal_RadialTransformNormalRow1.xyz,
        _RadialGlobal_RadialTransformNormalRow2.xyz);
}

RadialMapSample ScaleSpaceRadialEyeSample()
{
    return RadialSampleRelativeExponent(
        _RadialGlobal_EyeRelative.xyz,
        _RadialGlobal_EyeRelativeExponent,
        _RadialGlobal_RadialScale,
        _RadialGlobal_Mode,
        _RadialGlobal_LinearRadius,
        _RadialGlobal_Log2ViewScale);
}

RadialMapSample ScaleSpaceRadialObjectSample(float3 positionOS)
{
    float3 localMantissa = mul(ScaleSpaceRadialBasis(), positionOS);
    float3 relativeMantissa;
    float relativeExponent;
    RadialAddExponentVectors(
        _RadialGlobal_RadialTransformRelative.xyz,
        _RadialGlobal_RadialTransformExponents.x,
        localMantissa,
        _RadialGlobal_RadialTransformExponents.y,
        relativeMantissa,
        relativeExponent);
    return RadialSampleRelativeExponent(
        relativeMantissa,
        relativeExponent,
        _RadialGlobal_RadialScale,
        _RadialGlobal_Mode,
        _RadialGlobal_LinearRadius,
        _RadialGlobal_Log2ViewScale);
}

// 剛体アンカーは、中心をGPUで写像し、中心での接線倍率だけを局所基底へ掛けます。
// CPUで絶対座標を復元せず、label/gizmoの可読性を保ちます。
float3 ScaleSpaceRadialRigidObjectMappedRelative(float3 positionOS)
{
    RadialMapSample center = RadialSampleRelativeExponent(
        _RadialGlobal_RadialTransformRelative.xyz,
        _RadialGlobal_RadialTransformExponents.x,
        _RadialGlobal_RadialScale,
        _RadialGlobal_Mode,
        _RadialGlobal_LinearRadius,
        _RadialGlobal_Log2ViewScale);
    float3 localMantissa = mul(ScaleSpaceRadialBasis(), positionOS);
    float localExponent = clamp(
        _RadialGlobal_RadialTransformExponents.y +
        center.log2TangentialScale,
        -126.0f,
        126.0f);
    return center.mappedRelative + localMantissa * exp2(localExponent);
}

float3 ScaleSpaceRadialObjectMappedRelative(float3 positionOS)
{
    return _RadialGlobal_UseRigidAnchor > 0.5f
        ? ScaleSpaceRadialRigidObjectMappedRelative(positionOS)
        : ScaleSpaceRadialObjectSample(positionOS).mappedRelative;
}

// camera-relative mapped 空間。絶対worldへ戻さないこと。
float3 ScaleSpaceRadialObjectToCameraRelative(float3 positionOS)
{
    RadialMapSample eye = ScaleSpaceRadialEyeSample();
    return ScaleSpaceRadialObjectMappedRelative(positionOS) - eye.mappedRelative;
}

float3 ScaleSpaceRadialCameraRelativeToView(float3 cameraRelative)
{
    float3 row0 = _RadialGlobal_ViewRow0.xyz;
    float3 row1 = _RadialGlobal_ViewRow1.xyz;
    float3 row2 = _RadialGlobal_ViewRow2.xyz;

    // C#配布前や古いマテリアルでは、translationを捨てたUnity viewの3x3だけへ安全に縮退します。
    // この分岐でも巨大な平行移動は読まれません。
    if (dot(row0, row0) + dot(row1, row1) + dot(row2, row2) <= 0.0f)
    {
        return mul((float3x3)UNITY_MATRIX_V, cameraRelative);
    }

    return float3(
        dot(row0, cameraRelative),
        dot(row1, cameraRelative),
        dot(row2, cameraRelative));
}

float4 ScaleSpaceRadialCameraRelativeToHClip(float3 cameraRelative)
{
    return mul(UNITY_MATRIX_P,
        float4(ScaleSpaceRadialCameraRelativeToView(cameraRelative), 1.0f));
}

float3 ScaleSpaceRadialObjectToLogicalNormal(float3 normalOS)
{
    return normalize(mul(ScaleSpaceRadialNormalBasis(), normalOS));
}

float3 ScaleSpaceRadialObjectToLogicalDirection(float3 directionOS)
{
    return normalize(mul(ScaleSpaceRadialBasis(), directionOS));
}

float3 ScaleSpaceRadialObjectToMappedNormal(
    float3 positionOS,
    float3 normalOS,
    RadialMapSample sample)
{
    float3 logicalNormal = ScaleSpaceRadialObjectToLogicalNormal(normalOS);
    // 剛体アンカーは中心倍率を等方適用するので、Jacobianを局所形状へ二重適用しません。
    return _RadialGlobal_UseRigidAnchor > 0.5f
        ? logicalNormal
        : RadialApplyJacobianInverseTranspose(logicalNormal, sample);
}

float3 ScaleSpaceRadialObjectToMappedDirection(
    float3 directionOS,
    RadialMapSample sample)
{
    float3 logicalDirection = ScaleSpaceRadialObjectToLogicalDirection(directionOS);
    if (_RadialGlobal_UseRigidAnchor > 0.5f)
    {
        return logicalDirection;
    }

    float3 mappedDirection = RadialApplyJacobianForward(logicalDirection, sample);
    float mappedLengthSquared = dot(mappedDirection, mappedDirection);
    return mappedLengthSquared > 0.0f
        ? mappedDirection * rsqrt(mappedLengthSquared)
        : logicalDirection;
}

// 剛体アンカーが局所形状へ掛ける等方倍率。TMPのSDF尺度補正用です。
float ScaleSpaceRadialLocalScale()
{
    if (_RadialGlobal_UseRigidAnchor <= 0.5f)
    {
        return 1.0f;
    }

    RadialMapSample center = RadialSampleRelativeExponent(
        _RadialGlobal_RadialTransformRelative.xyz,
        _RadialGlobal_RadialTransformExponents.x,
        _RadialGlobal_RadialScale,
        _RadialGlobal_Mode,
        _RadialGlobal_LinearRadius,
        _RadialGlobal_Log2ViewScale);
    return RadialDifferentialScale(center.log2TangentialScale);
}

#endif // SCALESPACE_RADIAL_INJECT_INCLUDED
