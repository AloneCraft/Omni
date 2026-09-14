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
#if !defined(SCALESPACE_RADIAL_SHADERGRAPH_PROPERTIES) && \
    !defined(UNITY_DOTS_INSTANCING_ENABLED) && \
    !defined(OMNI_BRG_SIDECAR)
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
#elif !defined(SCALESPACE_RADIAL_SHADERGRAPH_PROPERTIES) && \
    !defined(UNITY_DOTS_INSTANCING_ENABLED) && \
    defined(OMNI_BRG_SIDECAR)
// Playerのshader strippingが検査する非DOTS variantをSRP Batcher互換のまま
// コンパイルするための定数です。BRG drawは正式なDOTS keyword variantを選択し、
// 実際のobject値は下のDOTS metadataから取得します。
static const float  _RadialGlobal_RadialScale = 1.0;
static const float  _RadialGlobal_Mode = 0.0;
static const float  _RadialGlobal_LinearRadius = 1.0;
static const float  _RadialGlobal_Log2ViewScale = 0.0;
static const float4 _RadialGlobal_EyeRelative = float4(0.0, 0.0, 0.0, 0.0);
static const float  _RadialGlobal_EyeRelativeExponent = 0.0;
static const float4 _RadialGlobal_ViewRow0 = float4(1.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_ViewRow1 = float4(0.0, 1.0, 0.0, 0.0);
static const float4 _RadialGlobal_ViewRow2 = float4(0.0, 0.0, 1.0, 0.0);
static const float  _RadialGlobal_UseRadialTransform = 0.0;
static const float4 _RadialGlobal_RadialTransformRelative = float4(0.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_RadialTransformExponents = float4(0.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_RadialTransformBasisRow0 = float4(1.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_RadialTransformBasisRow1 = float4(0.0, 1.0, 0.0, 0.0);
static const float4 _RadialGlobal_RadialTransformBasisRow2 = float4(0.0, 0.0, 1.0, 0.0);
static const float4 _RadialGlobal_RadialTransformNormalRow0 = float4(1.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_RadialTransformNormalRow1 = float4(0.0, 1.0, 0.0, 0.0);
static const float4 _RadialGlobal_RadialTransformNormalRow2 = float4(0.0, 0.0, 1.0, 0.0);
static const float  _RadialGlobal_UseRigidAnchor = 0.0;
static const float  _RadialGlobal_LabelVisible = 1.0;
#endif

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

// Scene Mesh BRGはobject固有値とcamera固有値の両方をDOTS instance dataから読みます。
// camera packetはcameraごとのBRG BatchIDが参照する固定buffer領域へ書き込みます。
// これにより、同じEditor frameでGame/Preview/Scene Viewが描画されても、後続Cameraの
// global packetでScene Viewの頂点変換が上書きされません。
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
UNITY_DOTS_INSTANCING_START(UserPropertyMetadata)
    UNITY_DOTS_INSTANCED_PROP(float, _RadialGlobal_UseRadialTransform)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformRelative)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformExponents)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow0)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow1)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow2)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow0)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow1)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow2)
    UNITY_DOTS_INSTANCED_PROP(float, _RadialGlobal_UseRigidAnchor)
    UNITY_DOTS_INSTANCED_PROP(float, _RadialGlobal_LabelVisible)
#if defined(OMNI_BRG_SIDECAR)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_State)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_Curve)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_EyeRelative)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_OriginRelative)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow0)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow1)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow2)
#endif
UNITY_DOTS_INSTANCING_END(UserPropertyMetadata)
#endif

float4 ScaleSpaceRadialCameraStateValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_State);
#else
    return _OmniRadialCamera_State;
#endif
}

float4 ScaleSpaceRadialCameraCurveValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_Curve);
#else
    return _OmniRadialCamera_Curve;
#endif
}

float4 ScaleSpaceRadialCameraEyeRelativeValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_EyeRelative);
#else
    return _OmniRadialCamera_EyeRelative;
#endif
}

float4 ScaleSpaceRadialCameraOriginRelativeValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_OriginRelative);
#else
    return _OmniRadialCamera_OriginRelative;
#endif
}

float4 ScaleSpaceRadialCameraViewRow0Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow0);
#else
    return _OmniRadialCamera_ViewRow0;
#endif
}

float4 ScaleSpaceRadialCameraViewRow1Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow1);
#else
    return _OmniRadialCamera_ViewRow1;
#endif
}

float4 ScaleSpaceRadialCameraViewRow2Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow2);
#else
    return _OmniRadialCamera_ViewRow2;
#endif
}

float ScaleSpaceRadialUseTransformValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float, _RadialGlobal_UseRadialTransform);
#else
    return _RadialGlobal_UseRadialTransform;
#endif
}

#if defined(UNITY_DOTS_INSTANCING_ENABLED) || defined(OMNI_BRG_SIDECAR) || defined(SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY)
float ScaleSpaceRadialLabelVisibleValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float, _RadialGlobal_LabelVisible) *
        ScaleSpaceRadialCameraStateValue().y;
#else
    return _RadialGlobal_LabelVisible;
#endif
}
#endif

float4 ScaleSpaceRadialTransformRelativeValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformRelative);
#else
    return _RadialGlobal_RadialTransformRelative;
#endif
}

float4 ScaleSpaceRadialTransformExponentsValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformExponents);
#else
    return _RadialGlobal_RadialTransformExponents;
#endif
}

float4 ScaleSpaceRadialBasisRow0Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow0);
#else
    return _RadialGlobal_RadialTransformBasisRow0;
#endif
}

float4 ScaleSpaceRadialBasisRow1Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow1);
#else
    return _RadialGlobal_RadialTransformBasisRow1;
#endif
}

float4 ScaleSpaceRadialBasisRow2Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow2);
#else
    return _RadialGlobal_RadialTransformBasisRow2;
#endif
}

float4 ScaleSpaceRadialNormalRow0Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow0);
#else
    return _RadialGlobal_RadialTransformNormalRow0;
#endif
}

float4 ScaleSpaceRadialNormalRow1Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow1);
#else
    return _RadialGlobal_RadialTransformNormalRow1;
#endif
}

float4 ScaleSpaceRadialNormalRow2Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow2);
#else
    return _RadialGlobal_RadialTransformNormalRow2;
#endif
}

float ScaleSpaceRadialUseRigidAnchorValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float, _RadialGlobal_UseRigidAnchor);
#else
    return _RadialGlobal_UseRigidAnchor;
#endif
}

float4 ScaleSpaceRadialCurveValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return ScaleSpaceRadialCameraCurveValue();
#else
    return float4(_RadialGlobal_RadialScale, _RadialGlobal_Mode,
        _RadialGlobal_LinearRadius, _RadialGlobal_Log2ViewScale);
#endif
}

void ScaleSpaceRadialCenterRelative(out float3 mantissa, out float exponent)
{
    float4 center = ScaleSpaceRadialTransformRelativeValue();
    float4 exponents = ScaleSpaceRadialTransformExponentsValue();
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    // Scene BRGのcamera別BatchIDは、CPUがLogical精度で
    // (対象位置 - 描画中心) を確定したinstance領域を参照します。巨大な絶対値を
    // GPU上で足して引くとfloat仮数が32m単位へ丸められるため、この経路では
    // CameraOriginRelativeを再加算しません。
    #if defined(OMNI_BRG_SIDECAR)
    if (ScaleSpaceRadialUseTransformValue() > 0.5f &&
        ScaleSpaceRadialCameraStateValue().x > 0.5f &&
        ScaleSpaceRadialCameraStateValue().w > 0.5f)
    {
        mantissa = center.xyz;
        exponent = exponents.x;
        return;
    }
    #endif
    RadialAddExponentVectors(
        ScaleSpaceRadialCameraOriginRelativeValue().xyz,
        ScaleSpaceRadialCameraOriginRelativeValue().w,
        center.xyz,
        exponents.x,
        mantissa,
        exponent);
#else
    mantissa = center.xyz;
    exponent = exponents.x;
#endif
}

bool ScaleSpaceRadialUsesPreciseLogicalTransform()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    // BRGの論理インスタンスはカメラ間で共有されます。標準Scene Viewでは
    // カメラpacketが無効なので、論理相対座標ではなくUnityの完全なView行列を使います。
    // instance側の1だけを見ると、非表示時に視点の平行移動が抜けます。
    return ScaleSpaceRadialUseTransformValue() > 0.5f &&
        ScaleSpaceRadialCameraStateValue().x > 0.5f;
#else
    return ScaleSpaceRadialUseTransformValue() > 0.5f;
#endif
}

// -1はCPUがdirty refresh時に一度だけ設定するordinary Unity Transform modeです。
// camera packetが無効なら必ずnativeへ戻るため、非Radial Cameraへ状態を漏らしません。
bool ScaleSpaceRadialUsesSharedUnityTransform()
{
    return ScaleSpaceRadialUseTransformValue() < -0.5f &&
        ScaleSpaceRadialCameraStateValue().x > 0.5f;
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
        ScaleSpaceRadialBasisRow0Value().xyz,
        ScaleSpaceRadialBasisRow1Value().xyz,
        ScaleSpaceRadialBasisRow2Value().xyz);
}

float3x3 ScaleSpaceRadialNormalBasis()
{
    return float3x3(
        ScaleSpaceRadialNormalRow0Value().xyz,
        ScaleSpaceRadialNormalRow1Value().xyz,
        ScaleSpaceRadialNormalRow2Value().xyz);
}

// 0=通常、1=既存の剛体アンカー、2=球面上のカメラ正対ラベル。
// mode 2はBRGだけが設定し、カメラ依存値をResident dataへ保存しません。
bool ScaleSpaceRadialUsesCameraFacingLabel()
{
    return ScaleSpaceRadialUseRigidAnchorValue() > 1.5f;
}

float3 ScaleSpaceRadialSafeNormalize(float3 value, float3 fallback)
{
    float lengthSquared = dot(value, value);
    return isfinite(lengthSquared) && lengthSquared > 1.0e-20f
        ? value * rsqrt(lengthSquared)
        : fallback;
}

// 行優先object-to-logical基底の逆変換で、world方向を球のlocal方向へ戻します。
float3 ScaleSpaceRadialInverseDirection(float3x3 basis, float3 direction)
{
    float3 column0 = float3(basis[0][0], basis[1][0], basis[2][0]);
    float3 column1 = float3(basis[0][1], basis[1][1], basis[2][1]);
    float3 column2 = float3(basis[0][2], basis[1][2], basis[2][2]);
    float3 cofactor0 = cross(column1, column2);
    float determinant = dot(column0, cofactor0);
    if (!isfinite(determinant) || abs(determinant) <= 1.0e-20f)
    {
        return float3(0.0f, 0.0f, 1.0f);
    }

    return float3(
        dot(cofactor0, direction),
        dot(cross(column2, column0), direction),
        dot(cross(column0, column1), direction)) / determinant;
}

float3 ScaleSpaceRadialInverseTransposeDirection(float3x3 basis, float3 normal)
{
    float3 column0 = float3(basis[0][0], basis[1][0], basis[2][0]);
    float3 column1 = float3(basis[0][1], basis[1][1], basis[2][1]);
    float3 column2 = float3(basis[0][2], basis[1][2], basis[2][2]);
    float determinant = dot(column0, cross(column1, column2));
    if (!isfinite(determinant) || abs(determinant) <= 1.0e-20f)
    {
        return normal;
    }

    return (
        cross(column1, column2) * normal.x +
        cross(column2, column0) * normal.y +
        cross(column0, column1) * normal.z) / determinant;
}

// 親球の論理中心・基底とcamera packetだけから、表面アンカーとbillboard基底を作ります。
// 出力基底へ共通して掛かる指数はRadialTransformExponents.yです。
void ScaleSpaceRadialCameraFacingLabelFrame(
    out float3 anchorMantissa,
    out float anchorExponent,
    out float3x3 billboardBasis)
{
    float3 centerMantissa;
    float centerExponent;
    ScaleSpaceRadialCenterRelative(centerMantissa, centerExponent);

    float3 cameraDirectionMantissa;
    float cameraDirectionExponent;
    RadialAddExponentVectors(
        ScaleSpaceRadialCameraEyeRelativeValue().xyz,
        ScaleSpaceRadialCameraEyeRelativeValue().w,
        -centerMantissa,
        centerExponent,
        cameraDirectionMantissa,
        cameraDirectionExponent);
    float3 directionToCamera = ScaleSpaceRadialSafeNormalize(
        cameraDirectionMantissa,
        -ScaleSpaceRadialSafeNormalize(
            ScaleSpaceRadialCameraViewRow2Value().xyz,
            float3(0.0f, 0.0f, 1.0f)));

    float3x3 sphereBasis = ScaleSpaceRadialBasis();
    float3 localDirection = ScaleSpaceRadialSafeNormalize(
        ScaleSpaceRadialInverseDirection(sphereBasis, directionToCamera),
        float3(0.0f, 0.0f, 1.0f));
    float3 surfaceOffsetMantissa =
        mul(sphereBasis, localDirection * 0.5f);
    float4 exponents = ScaleSpaceRadialTransformExponentsValue();
    RadialAddExponentVectors(
        centerMantissa,
        centerExponent,
        surfaceOffsetMantissa,
        exponents.y,
        anchorMantissa,
        anchorExponent);

    float3 forward = -directionToCamera;
    float3 cameraUp = ScaleSpaceRadialSafeNormalize(
        ScaleSpaceRadialCameraViewRow1Value().xyz,
        float3(0.0f, 1.0f, 0.0f));
    float3 rejectedUp = cameraUp - forward * dot(cameraUp, forward);
    float3 fallbackUp = abs(forward.y) > 0.9f
        ? float3(1.0f, 0.0f, 0.0f)
        : float3(0.0f, 1.0f, 0.0f);
    float3 up = ScaleSpaceRadialSafeNormalize(
        rejectedUp,
        ScaleSpaceRadialSafeNormalize(
            fallbackUp - forward * dot(fallbackUp, forward),
            float3(0.0f, 1.0f, 0.0f)));
    float3 right = ScaleSpaceRadialSafeNormalize(
        cross(up, forward),
        float3(1.0f, 0.0f, 0.0f));
    up = ScaleSpaceRadialSafeNormalize(
        cross(forward, right),
        up);

    float3 sphereColumn0 =
        float3(sphereBasis[0][0], sphereBasis[1][0], sphereBasis[2][0]);
    float3 sphereColumn1 =
        float3(sphereBasis[0][1], sphereBasis[1][1], sphereBasis[2][1]);
    float3 sphereColumn2 =
        float3(sphereBasis[0][2], sphereBasis[1][2], sphereBasis[2][2]);
    float3 parentScale = float3(
        length(sphereColumn0),
        length(sphereColumn1),
        length(sphereColumn2));
    billboardBasis = float3x3(
        right.x * parentScale.x, up.x * parentScale.y, forward.x * parentScale.z,
        right.y * parentScale.x, up.y * parentScale.y, forward.y * parentScale.z,
        right.z * parentScale.x, up.z * parentScale.y, forward.z * parentScale.z);
}

RadialMapSample ScaleSpaceRadialEyeSample()
{
    // 自己中心Orbitの残差は頂点へ写像前に適用するため、写像後のEyeは原点です。
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    bool presentationEye = ScaleSpaceRadialCameraStateValue().z > 0.5f;
#else
    bool presentationEye = ScaleSpaceRadialUsesSharedUnityTransform()
        ? ScaleSpaceRadialCameraStateValue().z > 0.5f : _RadialGlobal_EyeRelative.w > 0.5f;
#endif
    if (presentationEye)
        return RadialSampleRelativeExponent(float3(0, 0, 0), 0, 1, 2, 10, 0);
    if (ScaleSpaceRadialUsesSharedUnityTransform())
    {
        return RadialSampleRelativeExponent(
            ScaleSpaceRadialCameraEyeRelativeValue().xyz,
            ScaleSpaceRadialCameraEyeRelativeValue().w,
            ScaleSpaceRadialCameraCurveValue().x,
            ScaleSpaceRadialCameraCurveValue().y,
            ScaleSpaceRadialCameraCurveValue().z,
            ScaleSpaceRadialCameraCurveValue().w);
    }

    float4 curve = ScaleSpaceRadialCurveValue();
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return RadialSampleRelativeExponent(
        ScaleSpaceRadialCameraEyeRelativeValue().xyz,
        ScaleSpaceRadialCameraEyeRelativeValue().w,
        curve.x, curve.y, curve.z, curve.w);
#else
    return RadialSampleRelativeExponent(
        _RadialGlobal_EyeRelative.xyz,
        _RadialGlobal_EyeRelativeExponent,
        curve.x, curve.y, curve.z, curve.w);
#endif
}

// URP Decal Projector が scene depth から得る位置は、Radial 描画時には
// 「native camera world + camera-relative mapped」の擬似 world 座標です。
// Projector の unity_WorldToObject は native world を前提にするため、clip 判定の前に
// camera packet と Radial の逆関数から元の float-safe world へ戻します。
//
// DecalProjector 自体は Unity Transform を使うため、巨大 Logical world の任意位置を
// floatへ復元する入口にはしません。指数差分で world-origin を除去し、native worldへ
// 戻せない桁では有限値へ縮退します。
float3 ScaleSpaceRadialReconstructProjectorWorldPosition(
    float3 mappedWorldPosition)
{
    if (ScaleSpaceRadialCameraStateValue().x <= 0.5f)
    {
        return mappedWorldPosition;
    }

    float3 mappedCameraRelative =
        mappedWorldPosition - GetCurrentViewPosition();
    float4 curve = ScaleSpaceRadialCameraCurveValue();
    float4 eyeValue = ScaleSpaceRadialCameraEyeRelativeValue();
    bool presentationEye = ScaleSpaceRadialCameraStateValue().z > 0.5f;
    RadialMapSample eyeSample;
    if (presentationEye)
    {
        eyeSample = RadialSampleRelativeExponent(
            float3(0.0f, 0.0f, 0.0f), 0.0f,
            curve.x, curve.y, curve.z, curve.w);
    }
    else
    {
        eyeSample = RadialSampleRelativeExponent(
            eyeValue.xyz, eyeValue.w,
            curve.x, curve.y, curve.z, curve.w);
    }

    float3 logicalMantissa;
    float logicalExponent;
    RadialUnmapRelativeExponent(
        mappedCameraRelative + eyeSample.mappedRelative,
        curve.x, curve.y, curve.z, curve.w,
        logicalMantissa, logicalExponent);

    if (presentationEye)
    {
        float3 restoredMantissa;
        float restoredExponent;
        RadialAddExponentVectors(
            logicalMantissa, logicalExponent,
            eyeValue.xyz, eyeValue.w,
            restoredMantissa, restoredExponent);
        logicalMantissa = restoredMantissa;
        logicalExponent = restoredExponent;
    }

    float4 origin = ScaleSpaceRadialCameraOriginRelativeValue();
    float3 worldMantissa;
    float worldExponent;
    RadialAddExponentVectors(
        logicalMantissa, logicalExponent,
        -origin.xyz, origin.w,
        worldMantissa, worldExponent);
    return worldMantissa * exp2(clamp(worldExponent, -80.0f, 80.0f));
}

// Q95.32のEyeを中心に組み立てた連続頂点を、表示Eye中心へ写像前に移します。
void ScaleSpaceRadialApplyPresentationEye(inout float3 mantissa, inout float exponent)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    bool enabled = ScaleSpaceRadialCameraStateValue().z > 0.5f;
    float4 eye = ScaleSpaceRadialCameraEyeRelativeValue();
#else
    bool usesSharedTransform = ScaleSpaceRadialUsesSharedUnityTransform();
    bool enabled = usesSharedTransform ? ScaleSpaceRadialCameraStateValue().z > 0.5f : _RadialGlobal_EyeRelative.w > 0.5f;
    float4 eye = usesSharedTransform ? ScaleSpaceRadialCameraEyeRelativeValue()
        : float4(_RadialGlobal_EyeRelative.xyz, _RadialGlobal_EyeRelativeExponent);
#endif
    if (enabled)
    {
        float3 corrected;
        float correctedExponent;
        RadialAddExponentVectors(mantissa, exponent, -eye.xyz, eye.w, corrected, correctedExponent);
        mantissa = corrected;
        exponent = correctedExponent;
    }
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
            ScaleSpaceRadialCameraOriginRelativeValue().xyz,
            ScaleSpaceRadialCameraOriginRelativeValue().w,
            objectWorld,
            0.0f,
            relativeMantissa,
            relativeExponent);
        ScaleSpaceRadialApplyPresentationEye(relativeMantissa, relativeExponent);
        return RadialSampleRelativeExponent(
            relativeMantissa,
            relativeExponent,
            ScaleSpaceRadialCameraCurveValue().x,
            ScaleSpaceRadialCameraCurveValue().y,
            ScaleSpaceRadialCameraCurveValue().z,
            ScaleSpaceRadialCameraCurveValue().w);
    }

    float3 localMantissa = mul(ScaleSpaceRadialBasis(), positionOS);
    float4 exponents = ScaleSpaceRadialTransformExponentsValue();
    float3 centerMantissa;
    float centerExponent;
    ScaleSpaceRadialCenterRelative(centerMantissa, centerExponent);
    RadialAddExponentVectors(
        centerMantissa,
        centerExponent,
        localMantissa,
        exponents.y,
        relativeMantissa,
        relativeExponent);
    float4 curve = ScaleSpaceRadialCurveValue();
    ScaleSpaceRadialApplyPresentationEye(relativeMantissa, relativeExponent);
    return RadialSampleRelativeExponent(
        relativeMantissa,
        relativeExponent,
        curve.x, curve.y, curve.z, curve.w);
}

// 剛体アンカーは、中心をGPUで写像し、中心での接線倍率だけを局所基底へ掛けます。
// CPUで絶対座標を復元せず、label/gizmoの可読性を保ちます。
float3 ScaleSpaceRadialRigidObjectMappedRelative(float3 positionOS)
{
    float3 centerMantissa;
    float centerExponent;
    float3x3 rigidBasis = ScaleSpaceRadialBasis();
    if (ScaleSpaceRadialUsesCameraFacingLabel())
    {
        ScaleSpaceRadialCameraFacingLabelFrame(
            centerMantissa, centerExponent, rigidBasis);
    }
    else
    {
        ScaleSpaceRadialCenterRelative(centerMantissa, centerExponent);
    }
    float4 curve = ScaleSpaceRadialCurveValue();
    float4 exponents = ScaleSpaceRadialTransformExponentsValue();
    ScaleSpaceRadialApplyPresentationEye(centerMantissa, centerExponent);
    RadialMapSample center = RadialSampleRelativeExponent(
        centerMantissa, centerExponent, curve.x, curve.y, curve.z, curve.w);
    float3 localMantissa = mul(rigidBasis, positionOS);
    float localExponent = clamp(
        exponents.y +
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
    return ScaleSpaceRadialUseRigidAnchorValue() > 0.5f
        ? ScaleSpaceRadialRigidObjectMappedRelative(positionOS)
        : sample.mappedRelative;
}
float3 ScaleSpaceRadialObjectMappedRelative(float3 positionOS)
{
    return ScaleSpaceRadialUseRigidAnchorValue() > 0.5f
        ? ScaleSpaceRadialRigidObjectMappedRelative(positionOS)
        : ScaleSpaceRadialObjectSample(positionOS).mappedRelative;
}

// camera-relative mapped 空間。絶対worldへ戻さないこと。
float3 ScaleSpaceRadialObjectToCameraRelative(float3 positionOS)
{
    RadialMapSample eye = ScaleSpaceRadialEyeSample();
    return ScaleSpaceRadialObjectMappedRelative(positionOS) - eye.mappedRelative;
}

// Logical object位置とeyeを同じ指数へ揃え、object-eyeの線形差分を返します。
// Radial写像済み位置をShadow/PBRへ混入させないための共有正本です。
void ScaleSpaceRadialObjectToLogicalCameraRelativeExponent(
    float3 positionOS,
    out float3 differenceMantissa,
    out float differenceExponent)
{
    float3 objectMantissa;
    float objectExponent;
    if (ScaleSpaceRadialUsesSharedUnityTransform())
    {
        // Shared Unity Transform は native float-safe な対象だけが通ります。
        // OriginRelative と object world を指数整列して、Logical中心基準へ揃えます。
        float3 objectWorld = TransformObjectToWorld(positionOS);
        RadialAddExponentVectors(
            ScaleSpaceRadialCameraOriginRelativeValue().xyz,
            ScaleSpaceRadialCameraOriginRelativeValue().w,
            objectWorld,
            0.0f,
            objectMantissa,
            objectExponent);
    }
    else
    {
        // BRG/DOTS と通常のprecise packetは、Transform相対位置とbasisを正本にします。
        float3 localMantissa = mul(ScaleSpaceRadialBasis(), positionOS);
        float4 exponents = ScaleSpaceRadialTransformExponentsValue();
        float3 centerMantissa;
        float centerExponent;
        ScaleSpaceRadialCenterRelative(centerMantissa, centerExponent);
        RadialAddExponentVectors(
            centerMantissa,
            centerExponent,
            localMantissa,
            exponents.y,
            objectMantissa,
            objectExponent);
    }

    float3 eyeMantissa;
    float eyeExponent;
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    eyeMantissa = ScaleSpaceRadialCameraEyeRelativeValue().xyz;
    eyeExponent = ScaleSpaceRadialCameraEyeRelativeValue().w;
#else
    // Shared modeはcamera packet、precise modeはMaterialPropertyBlock packetを使用します。
    if (ScaleSpaceRadialUsesSharedUnityTransform())
    {
        eyeMantissa = ScaleSpaceRadialCameraEyeRelativeValue().xyz;
        eyeExponent = ScaleSpaceRadialCameraEyeRelativeValue().w;
    }
    else
    {
        eyeMantissa = _RadialGlobal_EyeRelative.xyz;
        eyeExponent = _RadialGlobal_EyeRelativeExponent;
    }
#endif

    RadialAddExponentVectors(
        objectMantissa,
        objectExponent,
        -eyeMantissa,
        eyeExponent,
        differenceMantissa,
        differenceExponent);
}

// URPのshadow matrixはnative Camera周辺の線形world空間を前提にします。
// Logical Cameraが安全域外でnative Cameraを原点proxyへ置く場合だけ、object-eyeを
// floatへ復元して同じ原点へ移します。遠方residentはshadow錐台外なので、指数を有限域へ
// clampしてfail-open cullingでもInfをShadowCasterへ渡しません。
float3 ScaleSpaceRadialObjectToLogicalCameraRelative(float3 positionOS)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        return TransformObjectToWorld(positionOS);
    }

    float3 differenceMantissa;
    float differenceExponent;
    ScaleSpaceRadialObjectToLogicalCameraRelativeExponent(
        positionOS, differenceMantissa, differenceExponent);
    return differenceMantissa * exp2(clamp(differenceExponent, -80.0f, 80.0f));
}

// 物理ライティング用の object -> eye 方向です。ラスタ用の mapped 相対値を
// 再利用せず、LogicalTransform の仮数・指数と camera packet を同じ指数へ揃えて
// 差分を取ります。これにより、対数写像で圧縮された画面位置が PBR の視線方向へ
// 混入しません。TMP/ShaderGraph を含む全 Lit 経路でこの関数を正本とします。
float3 ScaleSpaceRadialObjectToLogicalViewDirection(float3 positionOS)
{
    if (!ScaleSpaceRadialUsesAnyTransform())
    {
        // Radial無効時は、Radial用packetを参照せずURP本来のworld視線へ戻します。
        return GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(positionOS));
    }

    float3 differenceMantissa;
    float differenceExponent;
    ScaleSpaceRadialObjectToLogicalCameraRelativeExponent(
        positionOS, differenceMantissa, differenceExponent);

    float3 viewRow2;
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    viewRow2 = ScaleSpaceRadialCameraViewRow2Value().xyz;
#else
    viewRow2 = ScaleSpaceRadialUsesSharedUnityTransform()
        ? ScaleSpaceRadialCameraViewRow2Value().xyz
        : _RadialGlobal_ViewRow2.xyz;
#endif
    // URPのViewDirectionWSは「表面からカメラへ」向きです。
    // differenceMantissaはobject - eye（カメラから表面へ）なので、必ず反転します。
    // 正投影時のfallbackも、world-to-view row2（= -camera forward）をそのまま使います。
    float3 fallback = ScaleSpaceRadialSafeNormalize(viewRow2, float3(0.0f, 0.0f, -1.0f));
    return ScaleSpaceRadialSafeNormalize(-differenceMantissa, fallback);
}
float3 ScaleSpaceRadialCameraRelativeToView(float3 cameraRelative)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    float3 row0 = ScaleSpaceRadialCameraViewRow0Value().xyz;
    float3 row1 = ScaleSpaceRadialCameraViewRow1Value().xyz;
    float3 row2 = ScaleSpaceRadialCameraViewRow2Value().xyz;
#else
    bool useCameraPacket = ScaleSpaceRadialUsesSharedUnityTransform();
    float3 row0 = useCameraPacket
        ? ScaleSpaceRadialCameraViewRow0Value().xyz : _RadialGlobal_ViewRow0.xyz;
    float3 row1 = useCameraPacket
        ? ScaleSpaceRadialCameraViewRow1Value().xyz : _RadialGlobal_ViewRow1.xyz;
    float3 row2 = useCameraPacket
        ? ScaleSpaceRadialCameraViewRow2Value().xyz : _RadialGlobal_ViewRow2.xyz;
#endif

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

// 元の三角形の透視補間を復元するため、論理eye相対位置を仮数・指数で保持します。
void ScaleSpaceRadialLogicalEyePosition(float3 positionOS, out float3 mantissa, out float exponent)
{
    float3 objectMantissa;
    float objectExponent;
    if (ScaleSpaceRadialUsesSharedUnityTransform())
    {
        // Shared Unity Transform は native float-safe な対象だけが通ります。
        // OriginRelative と object world を指数整列して、Logical中心基準へ揃えます。
        float3 objectWorld = TransformObjectToWorld(positionOS);
        RadialAddExponentVectors(
            ScaleSpaceRadialCameraOriginRelativeValue().xyz,
            ScaleSpaceRadialCameraOriginRelativeValue().w,
            objectWorld,
            0.0f,
            objectMantissa,
            objectExponent);
    }
    else
    {
        // BRG/DOTS と通常のprecise packetは、Transform相対位置とbasisを正本にします。
        float3 localMantissa = mul(ScaleSpaceRadialBasis(), positionOS);
        float4 exponents = ScaleSpaceRadialTransformExponentsValue();
        float3 centerMantissa;
        float centerExponent;
        ScaleSpaceRadialCenterRelative(centerMantissa, centerExponent);
        RadialAddExponentVectors(
            centerMantissa,
            centerExponent,
            localMantissa,
            exponents.y,
            objectMantissa,
            objectExponent);
    }

    float3 eyeMantissa;
    float eyeExponent;
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    eyeMantissa = ScaleSpaceRadialCameraEyeRelativeValue().xyz;
    eyeExponent = ScaleSpaceRadialCameraEyeRelativeValue().w;
#else
    // Shared modeはcamera packet、precise modeはMaterialPropertyBlock packetを使用します。
    if (ScaleSpaceRadialUsesSharedUnityTransform())
    {
        eyeMantissa = ScaleSpaceRadialCameraEyeRelativeValue().xyz;
        eyeExponent = ScaleSpaceRadialCameraEyeRelativeValue().w;
    }
    else
    {
        eyeMantissa = _RadialGlobal_EyeRelative.xyz;
        eyeExponent = _RadialGlobal_EyeRelativeExponent;
    }
#endif

    float3 differenceMantissa;
    float differenceExponent;
    RadialAddExponentVectors(
        objectMantissa,
        objectExponent,
        -eyeMantissa,
        eyeExponent,
        differenceMantissa,
        differenceExponent);

    mantissa = differenceMantissa;
    exponent = differenceExponent;
}

// 自己中心の透視投影では、warp後wを補間重みに使うと元三角形上の別の点になります。
// 放射写像はeye-relativeベクトルへ等方に掛かるため、視線zの符号ではなく接線倍率を
// varyingへ掛け、fragmentで同次除算して元の面上の点を復元します。
float ScaleSpaceRadialDepthInterpolationLog2Scale(
    float3 logicalEyeRelativeMantissa,
    float logicalEyeRelativeExponent)
{
    float logicalLengthSquared = dot(
        logicalEyeRelativeMantissa,
        logicalEyeRelativeMantissa);
    float4 curve = ScaleSpaceRadialCurveValue();
    float log2Scale;
    if (logicalLengthSquared > 1.0e-40f)
    {
        RadialMapSample sample = RadialSampleRelativeExponent(
            logicalEyeRelativeMantissa,
            logicalEyeRelativeExponent,
            curve.x,
            curve.y,
            curve.z,
            curve.w);
        log2Scale = sample.log2TangentialScale;
    }
    else if (curve.y < -0.5f)
    {
        // Radial無効時は論理空間とラスタ空間が同一です。
        log2Scale = 0.0f;
    }
    else if (curve.x <= 0.001f || curve.y > 1.5f)
    {
        // Identity相当とThresholdLinearLogの原点は、入力View Scaleがそのまま倍率です。
        log2Scale = curve.w;
    }
    else
    {
        // SmoothLinearLogの原点微分: M / ln(2)。視点と完全に重なる頂点でも有限に保ちます。
        log2Scale = curve.w - log2(0.69314718055994530942f);
    }

    // 個別頂点で丸めず、同じオブジェクト原点との差を取ってから最終weightをclampする。
    return log2Scale;
}

// mappedW / logicalWを正の放射倍率でvaryingへ掛け、fragmentで同次除算して
// 元の面上の点を復元します。前方だけでなく、視点面上・後方の頂点にも同じ規約を適用します。
float4 ScaleSpaceRadialDepthPosition(float3 positionOS)
{
    if (!ScaleSpaceRadialUsesLogicalTransform() || unity_OrthoParams.w > 0.5f ||
        ScaleSpaceRadialUseRigidAnchorValue() > 0.5f)
        return float4(positionOS, 1.0f);
    RadialMapSample eye = ScaleSpaceRadialEyeSample();
    if (dot(eye.mappedRelative, eye.mappedRelative) > 1.0e-12f)
        return float4(positionOS, 1.0f);
    float3 raw, origin;
    float exponent, originExponent;
    ScaleSpaceRadialLogicalEyePosition(positionOS, raw, exponent);
    ScaleSpaceRadialLogicalEyePosition(float3(0,0,0), origin, originExponent);
    // 原点の放射倍率で正規化する。共通倍率は同次除算で必ず消える一方、巨大な
    // Log2ViewScaleをvaryingへそのまま渡すと、パス間の丸め差でEqualが不成立になる。
    // 仮数・指数はRadialSampleRelativeExponent内で実距離へ反映されるため、ここで
    // 指数を別途加減算しない。
    float log2OriginScale = ScaleSpaceRadialDepthInterpolationLog2Scale(
        origin,
        originExponent);
    float log2Weight = clamp(
        ScaleSpaceRadialDepthInterpolationLog2Scale(raw, exponent) - log2OriginScale,
        -100.0f,
        100.0f);
    float weight = exp2(log2Weight);
    return float4(positionOS * weight, weight);
}

// Radial変換後の三角形へ通常のvaryingとしてworld位置を渡すと、ラスタライザは
// warp後clip座標に対して線形補間するため、巨大な面ほど元の面上の別地点を指します。
// SV_Depth用と同じ同次object座標は元の透視補間を保存しているため、fragmentで除算し、
// PBR・Probe・Shadowが参照する物理world位置を画素ごとに復元します。
float3 ScaleSpaceRadialReconstructPhysicalWorldPosition(
    float4 homogeneousPositionOS)
{
    float3 positionOS = homogeneousPositionOS.xyz /
        max(homogeneousPositionOS.w, 1.0e-30f);
    return TransformObjectToWorld(positionOS);
}

#ifndef OMNI_RADIAL_DEPTH_PROJECTION
#define OMNI_RADIAL_DEPTH_PROJECTION UNITY_MATRIX_P
#endif

// SV_POSITION.zへ比率を掛けず、現在のGPU投影からraw depthを直接符号化します。
float ScaleSpaceRadialResolveFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    if (!ScaleSpaceRadialUsesLogicalTransform()) return rasterDepth;
    float3 positionOS = depthPositionOS.xyz / max(depthPositionOS.w, 1.0e-30f);
    float3 view = ScaleSpaceRadialCameraRelativeToView(ScaleSpaceRadialObjectToCameraRelative(positionOS));
    clip(-view.z);
    float4 projected = mul(OMNI_RADIAL_DEPTH_PROJECTION, float4(view, 1.0f));
    float depth = projected.z / projected.w;
#if !defined(UNITY_REVERSED_Z)
    depth = (depth - UNITY_NEAR_CLIP_VALUE) / (1.0f - UNITY_NEAR_CLIP_VALUE);
#endif
    return saturate(depth);
}

float3 ScaleSpaceRadialObjectToLogicalNormal(float3 normalOS)
{
    if (ScaleSpaceRadialUsesCameraFacingLabel())
    {
        float3 anchorMantissa;
        float anchorExponent;
        float3x3 billboardBasis;
        ScaleSpaceRadialCameraFacingLabelFrame(
            anchorMantissa, anchorExponent, billboardBasis);
        return ScaleSpaceRadialSafeNormalize(
            ScaleSpaceRadialInverseTransposeDirection(billboardBasis, normalOS),
            normalOS);
    }

    return ScaleSpaceRadialUsesSharedUnityTransform()
        ? TransformObjectToWorldNormal(normalOS)
        : normalize(mul(ScaleSpaceRadialNormalBasis(), normalOS));
}

float3 ScaleSpaceRadialObjectToLogicalDirection(float3 directionOS)
{
    if (ScaleSpaceRadialUsesCameraFacingLabel())
    {
        float3 anchorMantissa;
        float anchorExponent;
        float3x3 billboardBasis;
        ScaleSpaceRadialCameraFacingLabelFrame(
            anchorMantissa, anchorExponent, billboardBasis);
        return ScaleSpaceRadialSafeNormalize(
            mul(billboardBasis, directionOS),
            directionOS);
    }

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
    return ScaleSpaceRadialUseRigidAnchorValue() > 0.5f
        ? logicalNormal
        : RadialApplyJacobianInverseTranspose(logicalNormal, sample);
}

float3 ScaleSpaceRadialObjectToMappedDirection(
    float3 directionOS,
    RadialMapSample sample)
{
    float3 logicalDirection = ScaleSpaceRadialObjectToLogicalDirection(directionOS);
    if (ScaleSpaceRadialUseRigidAnchorValue() > 0.5f)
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
    if (ScaleSpaceRadialUseRigidAnchorValue() <= 0.5f)
    {
        return 1.0f;
    }

    float3 centerMantissa;
    float centerExponent;
    if (ScaleSpaceRadialUsesCameraFacingLabel())
    {
        float3x3 billboardBasis;
        ScaleSpaceRadialCameraFacingLabelFrame(
            centerMantissa, centerExponent, billboardBasis);
    }
    else
    {
        ScaleSpaceRadialCenterRelative(centerMantissa, centerExponent);
    }
    float4 curve = ScaleSpaceRadialCurveValue();
    RadialMapSample center = RadialSampleRelativeExponent(
        centerMantissa, centerExponent, curve.x, curve.y, curve.z, curve.w);
    return RadialDifferentialScale(center.log2TangentialScale);
}

#endif // SCALESPACE_RADIAL_INJECT_INCLUDED
