// Radial対応シェーダーへ配布する、camera-relative GPU パケットのアダプタです。
//
// 正規のデータフローは次だけです。
// Logical pose -> mantissa/exponent -> GPU radial map -> objectMapped-eyeMapped
// -> rotation-only view -> projection
//
// precise Logical経路では絶対float world座標を生成しません。ordinary float-safe Rendererだけは
// unity_ObjectToWorldのnative world位置を共有camera packetへ合成し、per-Renderer CPU packetを省きます。
#ifndef OMNI_RADIAL_INJECT_INCLUDED
#define OMNI_RADIAL_INJECT_INCLUDED

#include "RadialWarp.hlsl"
#include "RadialDepthEncoding.hlsl"

// Vertex hookと専用Pass sidecarが共有するinvocation-local値です。SpeedTreeのように
// Forward/ShadowCasterが同じHLSLを共有する場合も宣言自体は必要ですが、ShadowCasterでは
// フックが書き込まず、受け手用処理もSHADOW_CASTER分岐で参照しません。
static float3 _OmniRadialTrueWS;
static float3 _OmniRadialSampleDirection;
static float _OmniRadialSampleTangentialLog2;
static float _OmniRadialSampleRadialLog2;
static float _OmniRadialHasSample;
float _RadialGlobal_LogicalNearClip;
// 論理の Far Clip(m)。Radial でない Camera では 0(RadialScenePhysicalDepth.hlsl が使う)。
float _RadialGlobal_LogicalFarClip;

// RadialGlobalRenderSystem がカメラごとに MaterialPropertyBlock / global で配布します。
// EyeRelative は Logical eye - Logical warp center の mantissa/exponent です。Owner はゼロです。
// ViewRow は translation を含まない world->view 回転で、UnityのZ反転を既に含みます。
#if !defined(OMNI_RADIAL_SHADERGRAPH_PROPERTIES) && \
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
    float4 _RadialGlobal_FacePlaneEyeObjectHigh;
    float4 _RadialGlobal_FacePlaneEyeObjectLow;
    float4 _RadialGlobal_PreviousRadialTransformRelative;
    float4 _RadialGlobal_PreviousRadialTransformExponents;
    float4 _RadialGlobal_PreviousRadialTransformBasisRow0;
    float4 _RadialGlobal_PreviousRadialTransformBasisRow1;
    float4 _RadialGlobal_PreviousRadialTransformBasisRow2;
    float  _RadialGlobal_UseRigidAnchor;
CBUFFER_END
#elif !defined(OMNI_RADIAL_SHADERGRAPH_PROPERTIES) && \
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
static const float4 _RadialGlobal_PreviousRadialTransformRelative = float4(0.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_PreviousRadialTransformExponents = float4(0.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_PreviousRadialTransformBasisRow0 = float4(1.0, 0.0, 0.0, 0.0);
static const float4 _RadialGlobal_PreviousRadialTransformBasisRow1 = float4(0.0, 1.0, 0.0, 0.0);
static const float4 _RadialGlobal_PreviousRadialTransformBasisRow2 = float4(0.0, 0.0, 1.0, 0.0);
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
float4 _OmniRadialCamera_PreviousState;
float4 _OmniRadialCamera_PreviousCurve;
float4 _OmniRadialCamera_PreviousEyeRelative;
// PreviousCenterShift=(現在warp center - 前回warp center)の(mantissa.xyz, exponent)です（CPUがLogical精度で差を取る）。
float4 _OmniRadialCamera_PreviousCenterShift;
float4 _OmniRadialCamera_PreviousViewRow0;
float4 _OmniRadialCamera_PreviousViewRow1;
float4 _OmniRadialCamera_PreviousViewRow2;

// 統合回帰の診断用動的Maskです。keywordを使わないため組合せVariantを増やしません。
// Enabled=0は製品描画で、全機能を有効として扱います。bit値は
// RenderingRegressionFeature と一致させます。
int _OmniRadialDiagnosticEnabled;
int _OmniRadialDiagnosticMask;

#define OMNI_RADIAL_DIAGNOSTIC_GEOMETRY             (1 << 0)
#define OMNI_RADIAL_DIAGNOSTIC_DEPTH_WRITE          (1 << 1)
#define OMNI_RADIAL_DIAGNOSTIC_DEPTH_RECONSTRUCTION (1 << 2)
#define OMNI_RADIAL_DIAGNOSTIC_NORMALS              (1 << 3)
#define OMNI_RADIAL_DIAGNOSTIC_LIGHTING_POSITION    (1 << 4)
#define OMNI_RADIAL_DIAGNOSTIC_LIGHTING_DISTANCE    (1 << 5)
#define OMNI_RADIAL_DIAGNOSTIC_SHADOW_CASTER        (1 << 6)
#define OMNI_RADIAL_DIAGNOSTIC_SHADOW_RECEIVER      (1 << 7)
#define OMNI_RADIAL_DIAGNOSTIC_DECAL_PROJECTOR      (1 << 8)
#define OMNI_RADIAL_DIAGNOSTIC_DECAL_RECEIVER       (1 << 9)
#define OMNI_RADIAL_DIAGNOSTIC_MOTION_VECTORS       (1 << 10)
#define OMNI_RADIAL_DIAGNOSTIC_VFX_QUAD             (1 << 11)
#define OMNI_RADIAL_DIAGNOSTIC_VFX_MESH             (1 << 12)
#define OMNI_RADIAL_DIAGNOSTIC_VFX_STRIP            (1 << 13)
#define OMNI_RADIAL_DIAGNOSTIC_VFX_SHADOW           (1 << 14)
#define OMNI_RADIAL_DIAGNOSTIC_VFX_SOFT_PARTICLE    (1 << 15)
#define OMNI_RADIAL_DIAGNOSTIC_VFX_MOTION_VECTORS   (1 << 16)
#define OMNI_RADIAL_DIAGNOSTIC_VFX_DECAL            (1 << 17)

bool OmniRadialDiagnosticFeatureEnabled(int feature)
{
    return _OmniRadialDiagnosticEnabled == 0 ||
        (_OmniRadialDiagnosticMask & feature) != 0;
}

// Scene Mesh BRGはobject固有値とcamera固有値の両方をDOTS instance dataから読みます。
// camera packetはcameraごとのBRG BatchIDが参照する固定buffer領域へ書き込みます。
// これにより、同じEditor frameでGame/Preview/Scene Viewが描画されても、後続Cameraの
// global packetでScene Viewの頂点変換が上書きされません。
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
// Unity は独自名のブロックに BRG の MetadataValue を設定しない。
// SpeedTree の風がこの枠を使う Graph は準備時に DirectDraw へ振り分ける。
// その DOTS variant も Unity がコンパイルするため、重複宣言は避ける。
#if defined(OMNI_BRG_SIDECAR) && !defined(SPEEDTREE_WIND_8_INCLUDED) && !defined(SPEEDTREE_WIND_9_INCLUDED)
#define OMNI_BRG_USER_METADATA
UNITY_DOTS_INSTANCING_START(UserPropertyMetadata)
#else
UNITY_DOTS_INSTANCING_START(OmniPropertyMetadata)
#endif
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
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_FacePlaneEyeObjectHigh)
    UNITY_DOTS_INSTANCED_PROP(float4, _RadialGlobal_FacePlaneEyeObjectLow)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_State)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_Curve)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_EyeRelative)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_OriginRelative)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow0)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow1)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow2)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousState)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousCurve)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousEyeRelative)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousCenterShift)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousViewRow0)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousViewRow1)
    UNITY_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousViewRow2)
#endif
#if defined(OMNI_BRG_USER_METADATA)
UNITY_DOTS_INSTANCING_END(UserPropertyMetadata)
#undef OMNI_BRG_USER_METADATA
#else
UNITY_DOTS_INSTANCING_END(OmniPropertyMetadata)
#endif
#endif

float4 OmniRadialCameraStateValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_State);
#else
    return _OmniRadialCamera_State;
#endif
}

float4 OmniRadialCameraCurveValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_Curve);
#else
    return _OmniRadialCamera_Curve;
#endif
}

float4 OmniRadialCameraEyeRelativeValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_EyeRelative);
#else
    return _OmniRadialCamera_EyeRelative;
#endif
}

float4 OmniRadialCameraOriginRelativeValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_OriginRelative);
#else
    return _OmniRadialCamera_OriginRelative;
#endif
}

float4 OmniRadialCameraViewRow0Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow0);
#else
    return _OmniRadialCamera_ViewRow0;
#endif
}

float4 OmniRadialCameraViewRow1Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow1);
#else
    return _OmniRadialCamera_ViewRow1;
#endif
}

float4 OmniRadialCameraViewRow2Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_ViewRow2);
#else
    return _OmniRadialCamera_ViewRow2;
#endif
}

// 交点方式(面と視線の交点)用: 描画の中心を物体座標で表した値の上位(xyz、w = 使える印)と下位(xyz)。
// Scene BRG と Near Patch 対象の Renderer は、描画中心を CPU の論理座標から物体座標へ変換して渡します。
void OmniRadialFacePlaneEyeObject(out float4 high, out float3 low)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    if (OmniRadialCameraStateValue().x > 0.5f && OmniRadialCameraStateValue().w > 0.5f)
    {
        high = UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_FacePlaneEyeObjectHigh);
        low = UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_FacePlaneEyeObjectLow).xyz;
        return;
    }
#endif
#if !defined(OMNI_RADIAL_SHADERGRAPH_PROPERTIES) && !defined(UNITY_DOTS_INSTANCING_ENABLED) && !defined(OMNI_BRG_SIDECAR)
    high = _RadialGlobal_FacePlaneEyeObjectHigh;
    low = _RadialGlobal_FacePlaneEyeObjectLow.xyz;
#else
    high = float4(0.0f, 0.0f, 0.0f, 0.0f);
    low = float3(0.0f, 0.0f, 0.0f);
#endif
}

float OmniRadialUseTransformValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float, _RadialGlobal_UseRadialTransform);
#else
    return _RadialGlobal_UseRadialTransform;
#endif
}

#if defined(UNITY_DOTS_INSTANCING_ENABLED) || defined(OMNI_BRG_SIDECAR) || defined(OMNI_RADIAL_TMP_LABEL_VISIBILITY)
float OmniRadialLabelVisibleValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float, _RadialGlobal_LabelVisible) *
        OmniRadialCameraStateValue().y;
#else
    return _RadialGlobal_LabelVisible;
#endif
}
#endif

float4 OmniRadialTransformRelativeValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformRelative);
#else
    return _RadialGlobal_RadialTransformRelative;
#endif
}

float4 OmniRadialTransformExponentsValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformExponents);
#else
    return _RadialGlobal_RadialTransformExponents;
#endif
}

float4 OmniRadialBasisRow0Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow0);
#else
    return _RadialGlobal_RadialTransformBasisRow0;
#endif
}

float4 OmniRadialBasisRow1Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow1);
#else
    return _RadialGlobal_RadialTransformBasisRow1;
#endif
}

float4 OmniRadialBasisRow2Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformBasisRow2);
#else
    return _RadialGlobal_RadialTransformBasisRow2;
#endif
}

float4 OmniRadialNormalRow0Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow0);
#else
    return _RadialGlobal_RadialTransformNormalRow0;
#endif
}

float4 OmniRadialNormalRow1Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow1);
#else
    return _RadialGlobal_RadialTransformNormalRow1;
#endif
}

float4 OmniRadialNormalRow2Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _RadialGlobal_RadialTransformNormalRow2);
#else
    return _RadialGlobal_RadialTransformNormalRow2;
#endif
}

float OmniRadialUseRigidAnchorValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float, _RadialGlobal_UseRigidAnchor);
#else
    return _RadialGlobal_UseRigidAnchor;
#endif
}

float4 OmniRadialCurveValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    return OmniRadialCameraCurveValue();
#else
    // ordinary Rendererの共有モードは頂点写像と同じCamera packetを使う。
    // 旧MPBのcurveで深度補間の重みを計算すると、大きな床の物理面が湾曲しSSAOが自己遮蔽する。
    // Camera無効時とprecise Logical経路では、従来のオブジェクトpacketを保持する。
    if (OmniRadialUseTransformValue() < -0.5f && OmniRadialCameraStateValue().x > 0.5f)
        return OmniRadialCameraCurveValue();
    return float4(_RadialGlobal_RadialScale, _RadialGlobal_Mode,
        _RadialGlobal_LinearRadius, _RadialGlobal_Log2ViewScale);
#endif
}

void OmniRadialCenterRelative(out float3 mantissa, out float exponent)
{
    float4 center = OmniRadialTransformRelativeValue();
    float4 exponents = OmniRadialTransformExponentsValue();
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    // Scene BRGのcamera別BatchIDは、CPUがLogical精度で
    // (対象位置 - 描画中心) を確定したinstance領域を参照します。巨大な絶対値を
    // GPU上で足して引くとfloat仮数が32m単位へ丸められるため、この経路では
    // CameraOriginRelativeを再加算しません。
    #if defined(OMNI_BRG_SIDECAR)
    if (OmniRadialUseTransformValue() > 0.5f &&
        OmniRadialCameraStateValue().x > 0.5f &&
        OmniRadialCameraStateValue().w > 0.5f)
    {
        mantissa = center.xyz;
        exponent = exponents.x;
        return;
    }
    #endif
    RadialAddExponentVectors(
        OmniRadialCameraOriginRelativeValue().xyz,
        OmniRadialCameraOriginRelativeValue().w,
        center.xyz,
        exponents.x,
        mantissa,
        exponent);
#else
    mantissa = center.xyz;
    exponent = exponents.x;
#endif
}

bool OmniRadialUsesPreciseLogicalTransform()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    // DOTSの論理インスタンスはカメラ間で共有されます。標準Scene Viewでは
    // カメラpacketが無効なので、論理相対座標ではなくDOTSのLocalToWorldと
    // Unityの完全なView行列を使います。instance側の1だけを見ると、
    // 非表示時に視点の平行移動が抜けます。これはBRG sidecar以外の
    // Entities Graphicsでも同じです。
    return OmniRadialUseTransformValue() > 0.5f &&
        OmniRadialCameraStateValue().x > 0.5f;
#else
    return OmniRadialUseTransformValue() > 0.5f;
#endif
}

// -1はCPUがdirty refresh時に一度だけ設定するordinary Unity Transform modeです。
// camera packetが無効なら必ずnativeへ戻るため、非Radial Cameraへ状態を漏らしません。
bool OmniRadialUsesSharedUnityTransform()
{
    return OmniRadialUseTransformValue() < -0.5f &&
        OmniRadialCameraStateValue().x > 0.5f;
}

// 既存の手書きForward/Depth/Picking passはこの名前を頂点warpのgateとして使います。
// 互換性を保つため、precise Logicalだけでなくshared Unity Transformもtrueにします。
bool OmniRadialUsesLogicalTransform()
{
#if !defined(UNITY_DOTS_INSTANCING_ENABLED)
    // RenderSingleCamera の平面反射では主カメラ用の Renderer 設定が残る。
    // 鏡映で座標系の向きが逆なら、頂点の投影と画素深度の両方に実描画カメラを使う。
    bool useCameraPacket = OmniRadialUsesSharedUnityTransform();
    float3 row0 = useCameraPacket ? _OmniRadialCamera_ViewRow0.xyz : _RadialGlobal_ViewRow0.xyz;
    float3 row1 = useCameraPacket ? _OmniRadialCamera_ViewRow1.xyz : _RadialGlobal_ViewRow1.xyz;
    float3 row2 = useCameraPacket ? _OmniRadialCamera_ViewRow2.xyz : _RadialGlobal_ViewRow2.xyz;
    if (determinant((float3x3)UNITY_MATRIX_V) * dot(cross(row0, row1), row2) < 0.0f)
        return false;
#endif
    return OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_GEOMETRY) &&
        (OmniRadialUsesPreciseLogicalTransform() ||
         OmniRadialUsesSharedUnityTransform());
}

bool OmniRadialUsesAnyTransform()
{
    return OmniRadialUsesLogicalTransform();
}

float3x3 OmniRadialBasis()
{
    return float3x3(
        OmniRadialBasisRow0Value().xyz,
        OmniRadialBasisRow1Value().xyz,
        OmniRadialBasisRow2Value().xyz);
}

float3x3 OmniRadialNormalBasis()
{
    return float3x3(
        OmniRadialNormalRow0Value().xyz,
        OmniRadialNormalRow1Value().xyz,
        OmniRadialNormalRow2Value().xyz);
}

// 0=通常、1=既存の剛体アンカー、2=球面上のカメラ正対ラベル。
// mode 2はBRGだけが設定し、カメラ依存値をResident dataへ保存しません。
bool OmniRadialUsesCameraFacingLabel()
{
    return OmniRadialUseRigidAnchorValue() > 1.5f;
}

float3 OmniRadialSafeNormalize(float3 value, float3 fallback)
{
    float lengthSquared = dot(value, value);
    return isfinite(lengthSquared) && lengthSquared > 1.0e-20f
        ? value * rsqrt(lengthSquared)
        : fallback;
}

// 行優先object-to-logical基底の逆変換で、world方向を球のlocal方向へ戻します。
float3 OmniRadialInverseDirection(float3x3 basis, float3 direction)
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

float3 OmniRadialInverseTransposeDirection(float3x3 basis, float3 normal)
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
void OmniRadialCameraFacingLabelFrame(
    out float3 anchorMantissa,
    out float anchorExponent,
    out float3x3 billboardBasis)
{
    float3 centerMantissa;
    float centerExponent;
    OmniRadialCenterRelative(centerMantissa, centerExponent);

    float3 cameraDirectionMantissa;
    float cameraDirectionExponent;
    RadialAddExponentVectors(
        OmniRadialCameraEyeRelativeValue().xyz,
        OmniRadialCameraEyeRelativeValue().w,
        -centerMantissa,
        centerExponent,
        cameraDirectionMantissa,
        cameraDirectionExponent);
    float3 directionToCamera = OmniRadialSafeNormalize(
        cameraDirectionMantissa,
        -OmniRadialSafeNormalize(
            OmniRadialCameraViewRow2Value().xyz,
            float3(0.0f, 0.0f, 1.0f)));

    float3x3 sphereBasis = OmniRadialBasis();
    float3 localDirection = OmniRadialSafeNormalize(
        OmniRadialInverseDirection(sphereBasis, directionToCamera),
        float3(0.0f, 0.0f, 1.0f));
    float3 surfaceOffsetMantissa =
        mul(sphereBasis, localDirection * 0.5f);
    float4 exponents = OmniRadialTransformExponentsValue();
    RadialAddExponentVectors(
        centerMantissa,
        centerExponent,
        surfaceOffsetMantissa,
        exponents.y,
        anchorMantissa,
        anchorExponent);

    float3 forward = -directionToCamera;
    float3 cameraUp = OmniRadialSafeNormalize(
        OmniRadialCameraViewRow1Value().xyz,
        float3(0.0f, 1.0f, 0.0f));
    float3 rejectedUp = cameraUp - forward * dot(cameraUp, forward);
    float3 fallbackUp = abs(forward.y) > 0.9f
        ? float3(1.0f, 0.0f, 0.0f)
        : float3(0.0f, 1.0f, 0.0f);
    float3 up = OmniRadialSafeNormalize(
        rejectedUp,
        OmniRadialSafeNormalize(
            fallbackUp - forward * dot(fallbackUp, forward),
            float3(0.0f, 1.0f, 0.0f)));
    float3 right = OmniRadialSafeNormalize(
        cross(up, forward),
        float3(1.0f, 0.0f, 0.0f));
    up = OmniRadialSafeNormalize(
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

RadialMapSample OmniRadialEyeSample()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    float eyeMode = OmniRadialCameraStateValue().z;
    float3 eyeMantissa = OmniRadialCameraEyeRelativeValue().xyz;
    float eyeExponent = OmniRadialCameraEyeRelativeValue().w;
#else
    bool usesSharedTransform = OmniRadialUsesSharedUnityTransform();
    float eyeMode = usesSharedTransform
        ? OmniRadialCameraStateValue().z : _RadialGlobal_EyeRelative.w;
    float3 eyeMantissa = usesSharedTransform
        ? OmniRadialCameraEyeRelativeValue().xyz : _RadialGlobal_EyeRelative.xyz;
    float eyeExponent = usesSharedTransform
        ? OmniRadialCameraEyeRelativeValue().w : _RadialGlobal_EyeRelativeExponent;
#endif

    // +1は自己中心Orbit残差、-1は設定元Camera基準の比較表示です。
    // 比較では対象だけをF(P-C)へ圧縮し、Scene ViewのEye差分E-Cは線形のまま引きます。
    RadialMapSample result = (RadialMapSample)0;
    result.log2Distance = -126.0f;
    if (eyeMode < -0.5f)
    {
        result = RadialSampleRelativeExponent(
            eyeMantissa, eyeExponent, 1, OMNI_RADIAL_MODE_IDENTITY, 10, 0);
    }
    else if (!(eyeMode > 0.5f))
    {
        float4 curve = OmniRadialCurveValue();
        result = RadialSampleRelativeExponent(
            eyeMantissa, eyeExponent, curve.x, curve.y, curve.z, curve.w);
    }
    return result;
}

// OmniRadialEyeSampleと同じ分岐を、camera packetの値だけで作ります。
// Decal ProjectorはRendererではないためMPBが届かず、Materialの_RadialGlobal_UseRadialTransformは
// 既定の0のままです。OmniRadialEyeSampleはその場合Materialの目（既定0）を読むので、
// 客観（-1）のE-CやObserver（0）のF(E-C)が抜け、復元位置が誤ります。
// VFX（UseRadialTransform=-1）はもともとpacketを読むため、同じ値になります。
RadialMapSample OmniRadialCameraEyeSample()
{
    float eyeMode = OmniRadialCameraStateValue().z;
    float4 eye = OmniRadialCameraEyeRelativeValue();
    if (eyeMode > 0.5f)
    {
        // The centered eye has the exact zero sample. Returning it explicitly also keeps
        // FXC definite-assignment analysis from warning on the constant-zero helper call.
        RadialMapSample center = (RadialMapSample)0;
        center.log2Distance = -126.0f;
        return center;
    }
    if (eyeMode < -0.5f)
        return RadialSampleRelativeExponent(
            eye.xyz, eye.w, 1, OMNI_RADIAL_MODE_IDENTITY, 10, 0);

    float4 curve = OmniRadialCameraCurveValue();
    return RadialSampleRelativeExponent(
        eye.xyz, eye.w, curve.x, curve.y, curve.z, curve.w);
}

// 目Eが写像中心Cから離れているか（客観の比較表示、またはE≠CのObserver）をpacketだけで判定します。
// 主観（+1）と自己中心（E=C）は写像が視線方向を保つため、ここではfalseです。
bool OmniRadialCameraEyeOffCenter()
{
    float eyeMode = OmniRadialCameraStateValue().z;
    if (eyeMode > 0.5f)
        return false;
    if (eyeMode < -0.5f)
        return true;
    return any(OmniRadialCameraEyeRelativeValue().xyz != 0.0f);
}

float4 OmniRadialCameraPreviousStateValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousState);
#else
    return _OmniRadialCamera_PreviousState;
#endif
}

float4 OmniRadialCameraPreviousCurveValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousCurve);
#else
    return _OmniRadialCamera_PreviousCurve;
#endif
}

float4 OmniRadialCameraPreviousEyeRelativeValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousEyeRelative);
#else
    return _OmniRadialCamera_PreviousEyeRelative;
#endif
}

float4 OmniRadialCameraPreviousCenterShiftValue()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousCenterShift);
#else
    return _OmniRadialCamera_PreviousCenterShift;
#endif
}

// 前回のOriginRelative（world origin - 前回warp center）です。現在のOriginRelativeと同じ精度で、
// 原点から遠いと近い位置を表せません。現在center基準の位置を前回center基準へ移すときは、
// これを経由せずPreviousCenterShiftを1回足してください。
void OmniRadialCameraPreviousOrigin(out float3 mantissa, out float exponent)
{
    float4 currentOrigin = OmniRadialCameraOriginRelativeValue();
    float4 shift = OmniRadialCameraPreviousCenterShiftValue();
    RadialAddExponentVectors(
        currentOrigin.xyz, currentOrigin.w,
        shift.xyz, shift.w,
        mantissa, exponent);
}

float4 OmniRadialCameraPreviousViewRow0Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousViewRow0);
#else
    return _OmniRadialCamera_PreviousViewRow0;
#endif
}

float4 OmniRadialCameraPreviousViewRow1Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousViewRow1);
#else
    return _OmniRadialCamera_PreviousViewRow1;
#endif
}

float4 OmniRadialCameraPreviousViewRow2Value()
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
    return UNITY_ACCESS_DOTS_INSTANCED_PROP(float4, _OmniRadialCamera_PreviousViewRow2);
#else
    return _OmniRadialCamera_PreviousViewRow2;
#endif
}

// URP Decal Projector のscene depthはRadial mapped空間です。inverse projectionと
// 回転だけで復元したcamera-relative mapped座標を受け、Projectorのclip判定前に
// Radialの逆関数から元のfloat-safe worldへ戻します。逆変換前は絶対worldを中継しません。
//
// DecalProjector 自体は Unity Transform を使うため、巨大 Logical world の任意位置を
// floatへ復元する入口にはしません。指数差分で world-origin を除去し、native worldへ
// 戻せない桁では有限値へ縮退します。
float3 OmniRadialReconstructProjectorWorldPosition(
    float3 mappedCameraRelative)
{
    float4 curve = OmniRadialCameraCurveValue();
    bool presentationEye = OmniRadialCameraStateValue().z > 0.5f;
    float4 eyeValue = OmniRadialCameraEyeRelativeValue();
    // 目の項もpacketから読みます（Decal ProjectorのMaterialはshared transformではないため）。
    RadialMapSample eyeSample = OmniRadialCameraEyeSample();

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

    float4 origin = OmniRadialCameraOriginRelativeValue();
    float3 worldMantissa;
    float worldExponent;
    RadialAddExponentVectors(
        logicalMantissa, logicalExponent,
        -origin.xyz, origin.w,
        worldMantissa, worldExponent);
    return worldMantissa * exp2(clamp(worldExponent, -80.0f, 80.0f));
}

// Q95.32のEyeを中心に組み立てた連続頂点を、表示Eye中心へ写像前に移します。
void OmniRadialApplyPresentationEye(inout float3 mantissa, inout float exponent)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    bool enabled = OmniRadialCameraStateValue().z > 0.5f;
    float4 eye = OmniRadialCameraEyeRelativeValue();
#else
    bool usesSharedTransform = OmniRadialUsesSharedUnityTransform();
    bool enabled = usesSharedTransform ? OmniRadialCameraStateValue().z > 0.5f : _RadialGlobal_EyeRelative.w > 0.5f;
    float4 eye = usesSharedTransform ? OmniRadialCameraEyeRelativeValue()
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

RadialMapSample OmniRadialObjectSample(float3 positionOS)
{
    float3 relativeMantissa;
    float relativeExponent;
    float4 curve;
    if (OmniRadialUsesSharedUnityTransform())
    {
        // ordinary float-safe objectだけがこの分岐へ来ます。native Unity Transformの
        // world位置にLogical world-origin - warp-centerを指数整列加算します。
        // これにより論理Scene Viewでもcamera physical pivotに依存せずobject-centerを得ます。
        float3 objectWorld = TransformObjectToWorld(positionOS);
        RadialAddExponentVectors(
            OmniRadialCameraOriginRelativeValue().xyz,
            OmniRadialCameraOriginRelativeValue().w,
            objectWorld,
            0.0f,
            relativeMantissa,
            relativeExponent);
        curve = OmniRadialCameraCurveValue();
    }
    else
    {
        float3 localMantissa = mul(OmniRadialBasis(), positionOS);
        float4 exponents = OmniRadialTransformExponentsValue();
        float3 centerMantissa;
        float centerExponent;
        OmniRadialCenterRelative(centerMantissa, centerExponent);
        RadialAddExponentVectors(
            centerMantissa,
            centerExponent,
            localMantissa,
            exponents.y,
            relativeMantissa,
            relativeExponent);
        curve = OmniRadialCurveValue();
    }
    OmniRadialApplyPresentationEye(relativeMantissa, relativeExponent);
    return RadialSampleRelativeExponent(
        relativeMantissa,
        relativeExponent,
        curve.x, curve.y, curve.z, curve.w);
}

// 剛体アンカーは、中心をGPUで写像し、中心での接線倍率だけを局所基底へ掛けます。
// CPUで絶対座標を復元せず、label/gizmoの可読性を保ちます。
float3 OmniRadialRigidObjectMappedRelative(float3 positionOS)
{
    float3 centerMantissa;
    float centerExponent;
    float3x3 rigidBasis = OmniRadialBasis();
    if (OmniRadialUsesCameraFacingLabel())
    {
        OmniRadialCameraFacingLabelFrame(
            centerMantissa, centerExponent, rigidBasis);
    }
    else
    {
        OmniRadialCenterRelative(centerMantissa, centerExponent);
    }
    float4 curve = OmniRadialCurveValue();
    float4 exponents = OmniRadialTransformExponentsValue();
    OmniRadialApplyPresentationEye(centerMantissa, centerExponent);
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
float3 OmniRadialObjectMappedRelativeFromSample(
    float3 positionOS,
    RadialMapSample sample)
{
    return OmniRadialUseRigidAnchorValue() > 0.5f
        ? OmniRadialRigidObjectMappedRelative(positionOS)
        : sample.mappedRelative;
}
float3 OmniRadialObjectMappedRelative(float3 positionOS)
{
    return OmniRadialUseRigidAnchorValue() > 0.5f
        ? OmniRadialRigidObjectMappedRelative(positionOS)
        : OmniRadialObjectSample(positionOS).mappedRelative;
}

// camera-relative mapped 空間。絶対worldへ戻さないこと。
float3 OmniRadialObjectToCameraRelative(float3 positionOS)
{
    RadialMapSample eye = OmniRadialEyeSample();
    return OmniRadialObjectMappedRelative(positionOS) - eye.mappedRelative;
}

// Logical object位置とeyeを同じ指数へ揃え、object-eyeの線形差分を返します。
// Radial写像済み位置をShadow/PBRへ混入させないための共有正本です。
void OmniRadialObjectToLogicalCameraRelativeExponent(
    float3 positionOS,
    out float3 differenceMantissa,
    out float differenceExponent)
{
    float3 objectMantissa;
    float objectExponent;
    if (OmniRadialUsesSharedUnityTransform())
    {
        // Shared Unity Transform は native float-safe な対象だけが通ります。
        // OriginRelative と object world を指数整列して、Logical中心基準へ揃えます。
        float3 objectWorld = TransformObjectToWorld(positionOS);
        RadialAddExponentVectors(
            OmniRadialCameraOriginRelativeValue().xyz,
            OmniRadialCameraOriginRelativeValue().w,
            objectWorld,
            0.0f,
            objectMantissa,
            objectExponent);
    }
    else
    {
        // BRG/DOTS と通常のprecise packetは、Transform相対位置とbasisを正本にします。
        float3 localMantissa = mul(OmniRadialBasis(), positionOS);
        float4 exponents = OmniRadialTransformExponentsValue();
        float3 centerMantissa;
        float centerExponent;
        OmniRadialCenterRelative(centerMantissa, centerExponent);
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
    eyeMantissa = OmniRadialCameraEyeRelativeValue().xyz;
    eyeExponent = OmniRadialCameraEyeRelativeValue().w;
#else
    // Shared modeはcamera packet、precise modeはMaterialPropertyBlock packetを使用します。
    if (OmniRadialUsesSharedUnityTransform())
    {
        eyeMantissa = OmniRadialCameraEyeRelativeValue().xyz;
        eyeExponent = OmniRadialCameraEyeRelativeValue().w;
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
float3 OmniRadialObjectToLogicalCameraRelative(float3 positionOS)
{
    if (!OmniRadialUsesAnyTransform())
    {
        return TransformObjectToWorld(positionOS);
    }

    float3 differenceMantissa;
    float differenceExponent;
    OmniRadialObjectToLogicalCameraRelativeExponent(
        positionOS, differenceMantissa, differenceExponent);
    return differenceMantissa * exp2(clamp(differenceExponent, -80.0f, 80.0f));
}

// ShadowCaster・影受け・PBRが共有する物理world位置の正本です。URPのshadow行列と
// _WorldSpaceCameraPosはnative Camera基準の線形空間なので、Logicalのobject-eye差分へ
// native Camera位置を足します。安全域内では従来のTransformObjectToWorldと同じ点、
// 安全域外（native Cameraは原点proxy、ObjectのUnity Transformは代理値）では
// camera-relative位置になり、caster・receiver・shadow行列が同じ空間を共有します。
// Radial写像（対数圧縮）は掛けません。
float3 OmniRadialShadowPhysicalPosition(float3 positionOS)
{
    if (!OmniRadialUsesAnyTransform())
    {
        return TransformObjectToWorld(positionOS);
    }

    return OmniRadialObjectToLogicalCameraRelative(positionOS) + _WorldSpaceCameraPos;
}

// 物理ライティング用の object -> eye 方向です。ラスタ用の mapped 相対値を
// 再利用せず、LogicalTransform の仮数・指数と camera packet を同じ指数へ揃えて
// 差分を取ります。これにより、対数写像で圧縮された画面位置が PBR の視線方向へ
// 混入しません。TMP/ShaderGraph を含む全 Lit 経路でこの関数を正本とします。
float3 OmniRadialObjectToLogicalViewDirection(float3 positionOS)
{
    if (!OmniRadialUsesAnyTransform())
    {
        // Radial無効時は、Radial用packetを参照せずURP本来のworld視線へ戻します。
        return GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(positionOS));
    }

    float3 differenceMantissa;
    float differenceExponent;
    OmniRadialObjectToLogicalCameraRelativeExponent(
        positionOS, differenceMantissa, differenceExponent);

    float3 viewRow2;
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    viewRow2 = OmniRadialCameraViewRow2Value().xyz;
#else
    viewRow2 = OmniRadialUsesSharedUnityTransform()
        ? OmniRadialCameraViewRow2Value().xyz
        : _RadialGlobal_ViewRow2.xyz;
#endif
    // URPのViewDirectionWSは「表面からカメラへ」向きです。
    // differenceMantissaはobject - eye（カメラから表面へ）なので、必ず反転します。
    // 正投影時のfallbackも、world-to-view row2（= -camera forward）をそのまま使います。
    float3 fallback = OmniRadialSafeNormalize(viewRow2, float3(0.0f, 0.0f, -1.0f));
    return OmniRadialSafeNormalize(-differenceMantissa, fallback);
}
float3 OmniRadialCameraRelativeToView(float3 cameraRelative)
{
#if defined(UNITY_DOTS_INSTANCING_ENABLED)
    float3 row0 = OmniRadialCameraViewRow0Value().xyz;
    float3 row1 = OmniRadialCameraViewRow1Value().xyz;
    float3 row2 = OmniRadialCameraViewRow2Value().xyz;
#else
    bool useCameraPacket = OmniRadialUsesSharedUnityTransform();
    float3 row0 = useCameraPacket
        ? OmniRadialCameraViewRow0Value().xyz : _RadialGlobal_ViewRow0.xyz;
    float3 row1 = useCameraPacket
        ? OmniRadialCameraViewRow1Value().xyz : _RadialGlobal_ViewRow1.xyz;
    float3 row2 = useCameraPacket
        ? OmniRadialCameraViewRow2Value().xyz : _RadialGlobal_ViewRow2.xyz;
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

float4 OmniRadialCameraRelativeToHClip(float3 cameraRelative)
{
    precise float4 positionCS = mul(OmniRadialRasterProjection(UNITY_MATRIX_P),
        float4(OmniRadialCameraRelativeToView(cameraRelative), 1.0f));
    return positionCS;
}

// 全depth passで同じ演算順を保持する。native clipは頂点フック定義前のUnity関数を使う。
float4 OmniRadialInvariantLogicalClip(float3 positionOS)
{
    precise float4 positionCS = OmniRadialCameraRelativeToHClip(
        OmniRadialObjectToCameraRelative(positionOS));
    return positionCS;
}

float4 OmniRadialInvariantObjectClip(float3 positionOS)
{
    precise float4 positionCS = TransformObjectToHClip(positionOS);
    return positionCS;
}

// 元の三角形の透視補間を復元するため、論理eye相対位置を仮数・指数で保持します。
void OmniRadialLogicalEyePosition(float3 positionOS, out float3 mantissa, out float exponent)
{
    float3 objectMantissa;
    float objectExponent;
    if (OmniRadialUsesSharedUnityTransform())
    {
        // Shared Unity Transform は native float-safe な対象だけが通ります。
        // OriginRelative と object world を指数整列して、Logical中心基準へ揃えます。
        float3 objectWorld = TransformObjectToWorld(positionOS);
        RadialAddExponentVectors(
            OmniRadialCameraOriginRelativeValue().xyz,
            OmniRadialCameraOriginRelativeValue().w,
            objectWorld,
            0.0f,
            objectMantissa,
            objectExponent);
    }
    else
    {
        // BRG/DOTS と通常のprecise packetは、Transform相対位置とbasisを正本にします。
        float3 localMantissa = mul(OmniRadialBasis(), positionOS);
        float4 exponents = OmniRadialTransformExponentsValue();
        float3 centerMantissa;
        float centerExponent;
        OmniRadialCenterRelative(centerMantissa, centerExponent);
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
    eyeMantissa = OmniRadialCameraEyeRelativeValue().xyz;
    eyeExponent = OmniRadialCameraEyeRelativeValue().w;
#else
    // Shared modeはcamera packet、precise modeはMaterialPropertyBlock packetを使用します。
    if (OmniRadialUsesSharedUnityTransform())
    {
        eyeMantissa = OmniRadialCameraEyeRelativeValue().xyz;
        eyeExponent = OmniRadialCameraEyeRelativeValue().w;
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
float OmniRadialDepthInterpolationLog2Scale(
    float3 logicalEyeRelativeMantissa,
    float logicalEyeRelativeExponent)
{
    float logicalLengthSquared = dot(
        logicalEyeRelativeMantissa,
        logicalEyeRelativeMantissa);
    float4 curve = OmniRadialCurveValue();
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
float4 OmniRadialDepthPosition(float3 positionOS)
{
    if (!OmniRadialUsesLogicalTransform() || unity_OrthoParams.w > 0.5f ||
        OmniRadialUseRigidAnchorValue() > 0.5f)
        return float4(positionOS, 1.0f);
    RadialMapSample eye = OmniRadialEyeSample();
    if (dot(eye.mappedRelative, eye.mappedRelative) > 1.0e-12f)
        return float4(positionOS, 1.0f);
    float3 raw, origin;
    float exponent, originExponent;
    OmniRadialLogicalEyePosition(positionOS, raw, exponent);
    OmniRadialLogicalEyePosition(float3(0,0,0), origin, originExponent);
    // 原点の放射倍率で正規化する。共通倍率は同次除算で必ず消える一方、巨大な
    // Log2ViewScaleをvaryingへそのまま渡すと、パス間の丸め差でEqualが不成立になる。
    // 仮数・指数はRadialSampleRelativeExponent内で実距離へ反映されるため、ここで
    // 指数を別途加減算しない。
    float log2OriginScale = OmniRadialDepthInterpolationLog2Scale(
        origin,
        originExponent);
    float log2Weight = clamp(
        OmniRadialDepthInterpolationLog2Scale(raw, exponent) - log2OriginScale,
        -100.0f,
        100.0f);
    float weight = exp2(log2Weight);
    return float4(positionOS * weight, weight);
}

// Radial変換後の三角形へ通常のvaryingとしてworld位置を渡すと、ラスタライザは
// warp後clip座標に対して線形補間するため、巨大な面ほど元の面上の別地点を指します。
// SV_Depth用と同じ同次object座標は元の透視補間を保存しているため、fragmentで除算し、
// PBR・Probe・Shadowが参照する物理world位置を画素ごとに復元します。
float3 OmniRadialReconstructPhysicalWorldPosition(
    float4 homogeneousPositionOS)
{
    float3 positionOS = homogeneousPositionOS.xyz /
        max(homogeneousPositionOS.w, 1.0e-30f);
    return OmniRadialShadowPhysicalPosition(positionOS);
}

// warp後のclip座標に対して、頂点で正規化したview方向を補間すると、曲面上では
// ベクトル長と方向の両方が変化します。金属反射とAPVのview biasは元の物理面上の
// object位置を画素ごとに復元し、Logical camera-relative差分から再計算します。
float3 OmniRadialReconstructLogicalViewDirection(
    float4 homogeneousPositionOS)
{
    float3 positionOS = homogeneousPositionOS.xyz /
        max(homogeneousPositionOS.w, 1.0e-30f);
    return OmniRadialObjectToLogicalViewDirection(positionOS);
}

#ifndef OMNI_RADIAL_DEPTH_PROJECTION
#define OMNI_RADIAL_DEPTH_PROJECTION OmniRadialRasterProjection(UNITY_MATRIX_P)
#endif

float4 OmniRadialInvariantDepthPosition(float3 positionOS)
{
    precise float4 depthPosition = OmniRadialDepthPosition(positionOS);
    return depthPosition;
}

// 明示的opt-inだけを保守化する。observer/ortho/rigid/深度診断無効時は既存clipを使う。
bool OmniRadialConservativeDepthActive(float optIn)
{
    if (!(optIn > 0.5f) || !OmniRadialUsesLogicalTransform() ||
        unity_OrthoParams.w > 0.5f || OmniRadialUseRigidAnchorValue() > 0.5f ||
        !OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_DEPTH_WRITE) ||
        OmniRadialCurveValue().y < -0.5f)
        return false;
    RadialMapSample eye = OmniRadialEyeSample();
    return dot(eye.mappedRelative, eye.mappedRelative) <= 1.0e-12f;
}

// ResolveFragmentDepthの同じopt-inと対にする。視線を保持するx/y/wは変更しない。
float4 OmniRadialRasterClip(float4 originalClip, float optIn)
{
    if (OmniRadialConservativeDepthActive(optIn))
        originalClip.z = 0.5f * originalClip.w;
    return originalClip;
}

// SV_POSITION.zへ比率を掛けず、現在のGPU投影からraw depthを直接符号化します。
// 投影範囲の判定と最終深度は同じ値を共有し、論理nearの経路だけは元の面でnearを判定する。
float OmniRadialResolveFragmentDepth(
    float4 depthPositionOS, float rasterDepth, float optIn, bool logicalNear, float4 linearDepthRange)
{
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_DEPTH_WRITE))
        return rasterDepth;
    if (!OmniRadialUsesLogicalTransform())
    {
        if (!(linearDepthRange.w > 0.0f))
            return rasterDepth;

        // 変換済みパスで位置の写像を無効にした物も、カメラの深度比較では同じ符号化を使います。
        float eyeDepth = OmniRadialDecodePerspectiveEyeDepth(rasterDepth, UNITY_MATRIX_P[2]);
        return OmniRadialEncodeLinearEyeDepth(eyeDepth, linearDepthRange);
    }
    bool conservative = OmniRadialConservativeDepthActive(optIn) &&
        (!logicalNear || _RadialGlobal_LogicalNearClip > 0.0f);
    if (conservative && (!(depthPositionOS.w > 0.0f) || !all(isfinite(depthPositionOS))))
        clip(-1.0f);
    precise float3 positionOS = depthPositionOS.xyz / max(depthPositionOS.w, 1.0e-30f);
    if (conservative && logicalNear)
    {
        // 元の面を論理空間で切る。照明用の指数制限では極小の深度が押し上げられる。
        float3 differenceMantissa;
        float differenceExponent;
        OmniRadialObjectToLogicalCameraRelativeExponent(
            positionOS, differenceMantissa, differenceExponent);
        precise float logicalViewDepth = -OmniRadialCameraRelativeToView(differenceMantissa).z *
            RadialExp2Finite(differenceExponent);
        clip(logicalViewDepth - _RadialGlobal_LogicalNearClip);
    }
    precise float3 view = OmniRadialCameraRelativeToView(OmniRadialObjectToCameraRelative(positionOS));
    clip(-view.z);
    precise float4 projected = mul(OMNI_RADIAL_DEPTH_PROJECTION, float4(view, 1.0f));
    if (conservative)
    {
        // clip(0)は残るため、eye plane/NaN/Infinityは除算の前に明示的に拒否する。
        if (!(projected.w > 0.0f) || !all(isfinite(projected))) clip(-1.0f);
#if defined(UNITY_REVERSED_Z)
        clip(projected.z);
        if (!logicalNear) clip(projected.w - projected.z);
#else
        if (!logicalNear) clip(projected.z - UNITY_NEAR_CLIP_VALUE * projected.w);
        clip(projected.w - projected.z);
#endif
    }
    precise float raw = OmniRadialProjectedRawDepth(projected);
    precise float depth = OmniRadialEncodeCameraDepth(-view.z, raw, linearDepthRange);
    return depth;
}

float OmniRadialResolveFragmentDepth(
    float4 depthPositionOS, float rasterDepth, float optIn, bool logicalNear)
{
    return OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth, optIn, logicalNear, _RadialGlobal_LinearDepthRange);
}

float OmniRadialResolveFragmentDepth(float4 depthPositionOS, float rasterDepth, float optIn)
{
    return OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth, optIn, false);
}

float4 OmniRadialLogicalNearRasterClip(float4 positionCS)
{
    return OmniRadialRasterClip(positionCS, _RadialGlobal_LogicalNearClip > 0.0f ? 1.0f : 0.0f);
}

// 公開済みの2引数APIは通常clipを維持する。
float OmniRadialResolveFragmentDepth(float4 depthPositionOS, float rasterDepth)
{
    precise float depth = OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth, 0.0f);
    return depth;
}

float3 OmniRadialObjectToLogicalNormal(float3 normalOS)
{
    float3 result;
    if (OmniRadialUsesCameraFacingLabel())
    {
        float3 anchorMantissa;
        float anchorExponent;
        float3x3 billboardBasis;
        OmniRadialCameraFacingLabelFrame(
            anchorMantissa, anchorExponent, billboardBasis);
        result = OmniRadialSafeNormalize(
            OmniRadialInverseTransposeDirection(billboardBasis, normalOS),
            normalOS);
    }

    else
    {
        result = OmniRadialUsesSharedUnityTransform()
            ? TransformObjectToWorldNormal(normalOS)
            : normalize(mul(OmniRadialNormalBasis(), normalOS));
    }
    return result;
}

float3 OmniRadialObjectToLogicalDirection(float3 directionOS)
{
    if (OmniRadialUsesCameraFacingLabel())
    {
        float3 anchorMantissa;
        float anchorExponent;
        float3x3 billboardBasis;
        OmniRadialCameraFacingLabelFrame(
            anchorMantissa, anchorExponent, billboardBasis);
        return OmniRadialSafeNormalize(
            mul(billboardBasis, directionOS),
            directionOS);
    }

    return OmniRadialUsesSharedUnityTransform()
        ? normalize(TransformObjectToWorldDir(directionOS))
        : normalize(mul(OmniRadialBasis(), directionOS));
}

float3 OmniRadialObjectToMappedNormal(
    float3 positionOS,
    float3 normalOS,
    RadialMapSample sample)
{
    float3 logicalNormal = OmniRadialObjectToLogicalNormal(normalOS);
    // 剛体アンカーは中心倍率を等方適用するので、Jacobianを局所形状へ二重適用しません。
    return OmniRadialUseRigidAnchorValue() > 0.5f
        ? logicalNormal
        : RadialApplyJacobianInverseTranspose(logicalNormal, sample);
}

float3 OmniRadialObjectToMappedDirection(
    float3 directionOS,
    RadialMapSample sample)
{
    float3 logicalDirection = OmniRadialObjectToLogicalDirection(directionOS);
    if (OmniRadialUseRigidAnchorValue() > 0.5f)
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
float OmniRadialLocalScale()
{
    if (OmniRadialUseRigidAnchorValue() <= 0.5f)
    {
        return 1.0f;
    }

    float3 centerMantissa;
    float centerExponent;
    if (OmniRadialUsesCameraFacingLabel())
    {
        float3x3 billboardBasis;
        OmniRadialCameraFacingLabelFrame(
            centerMantissa, centerExponent, billboardBasis);
    }
    else
    {
        OmniRadialCenterRelative(centerMantissa, centerExponent);
    }
    float4 curve = OmniRadialCurveValue();
    RadialMapSample center = RadialSampleRelativeExponent(
        centerMantissa, centerExponent, curve.x, curve.y, curve.z, curve.w);
    return RadialDifferentialScale(center.log2TangentialScale);
}

#endif // OMNI_RADIAL_INJECT_INCLUDED
