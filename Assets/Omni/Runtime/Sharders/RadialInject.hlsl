// Radial対応シェーダーへ配布する、camera-relative GPU パケットのアダプタです。
//
// 正規のデータフローは次だけです。
// Logical pose -> mantissa/exponent -> GPU radial map -> objectMapped-eyeMapped
// -> rotation-only view -> projection
//
// precise Logical経路では絶対float world座標を生成しません。ordinary float-safe Rendererだけは
// unity_ObjectToWorldのnative world位置を共有camera packetへ合成し、per-Renderer CPU packetを省きます。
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

// ordinary Unity Transform fast-path専用のcamera-scoped packetです。既存の
// _RadialGlobal_* はMaterial CBUFFERにshadowされるため、Propertiesと衝突しない名前を使います。
// State.xは有効フラグ、Curve=(scale,mode,linearRadius,log2ViewScale)、
// EyeRelative=(mantissa.xyz, exponent)です。SRPではCamera command列へ順序付きで書かれます。
float4 _OmniRadialCamera_State;
float4 _OmniRadialCamera_Curve;
float4 _OmniRadialCamera_EyeRelative;
float4 _OmniRadialCamera_OriginRelative;
float4 _OmniRadialCamera_ViewRow0;
float4 _OmniRadialCamera_ViewRow1;
float4 _OmniRadialCamera_ViewRow2;

bool ScaleSpaceRadialUsesPreciseLogicalTransform()
{
    return _RadialGlobal_UseRadialTransform > 0.5f;
}

// -1はCPUがdirty refresh時に一度だけ設定するordinary Unity Transform modeです。
// camera packetが無効なら必ずnativeへ戻るため、非Radial Cameraへ状態を漏らしません。
bool ScaleSpaceRadialUsesSharedUnityTransform()
{
    return _RadialGlobal_UseRadialTransform < -0.5f &&
        _OmniRadialCamera_State.x > 0.5f;
}

// 既存の手書きForward/Depth/Picking passはこの名前を頂点warpのgateとして使います。
// 互換性を保つため、precise Logicalだけでなくshared Unity Transformもtrueにします。
bool ScaleSpaceRadialUsesLogicalTransform()
{
    return ScaleSpaceRadialUsesPreciseLogicalTransform() ||
        ScaleSpaceRadialUsesSharedUnityTransform();
}

bool ScaleSpaceRadialUsesAnyTransform()
{
    return ScaleSpaceRadialUsesLogicalTransform();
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
    if (ScaleSpaceRadialUsesSharedUnityTransform())
    {
        return RadialSampleRelativeExponent(
            _OmniRadialCamera_EyeRelative.xyz,
            _OmniRadialCamera_EyeRelative.w,
            _OmniRadialCamera_Curve.x,
            _OmniRadialCamera_Curve.y,
            _OmniRadialCamera_Curve.z,
            _OmniRadialCamera_Curve.w);
    }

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
    float3 relativeMantissa;
    float relativeExponent;
    if (ScaleSpaceRadialUsesSharedUnityTransform())
    {
        // ordinary float-safe objectだけがこの分岐へ来ます。native Unity Transformの
        // world位置にLogical world-origin - warp-centerを指数整列加算します。
        // これにより論理Scene Viewでもcamera physical pivotに依存せずobject-centerを得ます。
        float3 objectWorld = TransformObjectToWorld(positionOS);
        RadialAddExponentVectors(
            _OmniRadialCamera_OriginRelative.xyz,
            _OmniRadialCamera_OriginRelative.w,
            objectWorld,
            0.0f,
            relativeMantissa,
            relativeExponent);
        return RadialSampleRelativeExponent(
            relativeMantissa,
            relativeExponent,
            _OmniRadialCamera_Curve.x,
            _OmniRadialCamera_Curve.y,
            _OmniRadialCamera_Curve.z,
            _OmniRadialCamera_Curve.w);
    }

    float3 localMantissa = mul(ScaleSpaceRadialBasis(), positionOS);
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

// vertex hookが直前に保存したsampleを再利用し、指数加算とRadial写像の二重評価を避けます。
// rigid anchorだけは中心写像＋接線倍率という別契約なので従来の専用経路を保ちます。
float3 ScaleSpaceRadialObjectMappedRelativeFromSample(
    float3 positionOS,
    RadialMapSample sample)
{
    return _RadialGlobal_UseRigidAnchor > 0.5f
        ? ScaleSpaceRadialRigidObjectMappedRelative(positionOS)
        : sample.mappedRelative;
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
    float3 row0 = ScaleSpaceRadialUsesSharedUnityTransform()
        ? _OmniRadialCamera_ViewRow0.xyz : _RadialGlobal_ViewRow0.xyz;
    float3 row1 = ScaleSpaceRadialUsesSharedUnityTransform()
        ? _OmniRadialCamera_ViewRow1.xyz : _RadialGlobal_ViewRow1.xyz;
    float3 row2 = ScaleSpaceRadialUsesSharedUnityTransform()
        ? _OmniRadialCamera_ViewRow2.xyz : _RadialGlobal_ViewRow2.xyz;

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
    return ScaleSpaceRadialUsesSharedUnityTransform()
        ? TransformObjectToWorldNormal(normalOS)
        : normalize(mul(ScaleSpaceRadialNormalBasis(), normalOS));
}

float3 ScaleSpaceRadialObjectToLogicalDirection(float3 directionOS)
{
    return ScaleSpaceRadialUsesSharedUnityTransform()
        ? normalize(TransformObjectToWorldDir(directionOS))
        : normalize(mul(ScaleSpaceRadialBasis(), directionOS));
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
