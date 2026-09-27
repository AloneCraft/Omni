// ShaderGraph 経路の入口です。Blackboardが宣言した新Radial packetを使い、
// RadialVertexHooksと同じcamera-relative投影へ接続します。
#ifndef OMNI_RADIAL_WARP_NODE_INCLUDED
#define OMNI_RADIAL_WARP_NODE_INCLUDED

// ShadowCaster / Meta は非warpです。Graph include は全passへ出るため先に止めます。
#if defined(SHADERPASS) && \
    (SHADERPASS == SHADERPASS_SHADOWCASTER || SHADERPASS == SHADERPASS_META)
    #define OMNI_RADIAL_HOOKS_DISABLED
#endif

// Decal Projector のcubeはURPが描画範囲を決める保守ボリュームです。通常Mesh用の
// per-object頂点warpは適用せず、scene depthから復元した位置だけをRadial逆変換します。
#if defined(SHADERPASS) && defined(SHADERPASS_DBUFFER_PROJECTOR) && \
    (SHADERPASS == SHADERPASS_DBUFFER_PROJECTOR || \
     SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_PROJECTOR || \
     SHADERPASS == SHADERPASS_DECAL_SCREEN_SPACE_PROJECTOR || \
     SHADERPASS == SHADERPASS_DECAL_GBUFFER_PROJECTOR)
    #define OMNI_RADIAL_DECAL_PROJECTOR 1
    #define OMNI_RADIAL_HOOKS_DISABLED
#endif

// ShaderGraph は同名Blackboard propertyをUnityPerMaterialへ宣言済みです。
// RadialInjectの専用CBUFFERを作らず、その宣言を直接使います。
#if !defined(OMNI_RADIAL_DECAL_PROJECTOR)
    #define OMNI_RADIAL_SHADERGRAPH_PROPERTIES 1
#endif
#include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

#if defined(OMNI_RADIAL_DECAL_PROJECTOR)
float3 OmniRadialDecalComputeWorldSpacePosition(
    float2 positionSS,
    float depth,
    float4x4 inverseViewProjection)
{
    if (OmniRadialCameraStateValue().x <= 0.5f ||
        !OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_DECAL_PROJECTOR))
        return ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection);

    // 小さいmapped距離を絶対Camera位置へ足してから引くと、失われた仮数が
    // 逆カーブで増幅され、OctaveStepに応じてcheckerが滑ります。
    // inverse projectionとCamera packetの回転だけで相対位置を復元します。
    float4 mappedViewH = mul(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(positionSS, depth));
    float3 mappedView = mappedViewH.xyz / mappedViewH.w;
    float3 mappedCameraRelative =
        OmniRadialCameraViewRow0Value().xyz * mappedView.x +
        OmniRadialCameraViewRow1Value().xyz * mappedView.y +
        OmniRadialCameraViewRow2Value().xyz * mappedView.z;
    return OmniRadialReconstructProjectorWorldPosition(mappedCameraRelative);
}

// ShaderPassDecal.hlsl はこのCustom Function includeより後（Postgraph）に展開されます。
// URPパッケージを直接編集せず、Projectorの1箇所の復元呼出しだけを差し替えます。
#define ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection) \
    OmniRadialDecalComputeWorldSpacePosition(positionSS, depth, inverseViewProjection)
#endif

// VertexDescription.Position用の互換Custom Functionです。実際のRadial変換は
// RadialVertexHooksがpositionWS/VS/CSを一括で作るため、Object空間の頂点をそのまま保持します。
// Absolute World floatを経由してOSへ戻すと巨大Logical座標で頂点精度が壊れるため、座標変換はしません。
// 11スロットはBlackboard propertyの宣言を維持するために残します。
void RadialKeepObjectPosition_float(
    float3 PositionOS,
    float3 EyeRelative,
    float EyeRelativeExponent,
    float S,
    float Mode,
    float LinearR,
    float Log2ViewScale,
    float3 ViewRow0,
    float3 ViewRow1,
    float3 ViewRow2,
    out float3 Out)
{
    // Blackboard propertyはCustom Functionの入力接続によってGraphへ保持されます。
    // 値をゼロ倍してPositionへ混ぜると、未初期化値やNaNがPassによって頂点へ伝播するため、
    // Object空間の入力を無条件に保持します。
    Out = PositionOS;
}

void RadialKeepObjectPosition_half(
    half3 PositionOS,
    half3 EyeRelative,
    half EyeRelativeExponent,
    half S,
    half Mode,
    half LinearR,
    half Log2ViewScale,
    half3 ViewRow0,
    half3 ViewRow1,
    half3 ViewRow2,
    out half3 Out)
{
    Out = PositionOS;
}

// Decal Graphへこのincludeを保持させるための意味保存ノードです。Alpha値自体は
// 一切変更せず、Projector passで上のdepth逆変換macroを有効にすることだけが目的です。
void RadialPreserveDecalAlpha_float(float OriginalAlpha, out float Out)
{
    Out = OriginalAlpha;
}

void RadialPreserveDecalAlpha_half(half OriginalAlpha, out half Out)
{
    Out = OriginalAlpha;
}

// camera-relative Radial投影はUnity標準のworld->clip経路と比べ、rigid anchorの
// rasterizer facingを反転させます。TMPのURP Graphは両面描画でもVFACEをSDF法線へ使うため、
// ここで意味上のfront/backを元のObject描画と一致させます。
// 非rigid頂点とShadow/Metaには影響させません。
#if defined(IS_FRONT_VFACE) && !defined(OMNI_RADIAL_HOOKS_DISABLED)
    #undef IS_FRONT_VFACE
    #define IS_FRONT_VFACE(value, frontValue, backValue) \
        (OmniRadialUseRigidAnchorValue() > 0.5f \
            ? ((value) ? (backValue) : (frontValue)) \
            : ((value) ? (frontValue) : (backValue)))
#endif

#define OMNI_RADIAL_SHADERGRAPH_PATH 1
// Graphのfragment PBRへ、頂点で計算したLogical視線をCustomInterpolator経由で
// 届けるためのpersistent compile-time契約です。RadialVertexHooksはこの値を
// Graph経路だけで参照し、Legacy/通常Shaderへ漏らしません。
#define OMNI_RADIAL_GRAPH_FRAGMENT_VIEW 1
// CustomInterpolatorと同じShader include内でのみ有効なstorageです。
// Shadow/Metaを含むGraph全passで宣言を共有し、未使用経路の未定義参照を防ぎます。
static float4 _OmniRadialGraphMappedPositionCS;
static float3 _OmniRadialGraphLogicalViewDirection;
static float3 _OmniRadialGraphFragmentLogicalViewDirection;
static float _OmniRadialGraphFragmentLogicalViewDirectionValid;
#include "Assets/Omni/Runtime/Sharders/RadialVertexHooks.hlsl"
#undef OMNI_RADIAL_SHADERGRAPH_PATH
#undef OMNI_RADIAL_SHADERGRAPH_PROPERTIES

// ShaderGraphのCustomInterpolatorノードから呼び出されます。Emissionを恒等通過
// させながら、PBR初期化より前にfragment invocation固有のLogical視線を保存します。
// static値は頂点間・pixel間で共有されず、同一fragment invocationだけで有効です。
void RadialPreserveEmission_float(
    float3 LogicalViewDirection,
    float3 OriginalEmission,
    out float3 Out)
{
#if !defined(OMNI_RADIAL_HOOKS_DISABLED)
    _OmniRadialGraphFragmentLogicalViewDirection = LogicalViewDirection;
    _OmniRadialGraphFragmentLogicalViewDirectionValid = 1.0f;
#endif
    Out = OriginalEmission;
}

void RadialPreserveEmission_half(
    half3 LogicalViewDirection,
    half3 OriginalEmission,
    out half3 Out)
{
#if !defined(OMNI_RADIAL_HOOKS_DISABLED)
    _OmniRadialGraphFragmentLogicalViewDirection = LogicalViewDirection;
    _OmniRadialGraphFragmentLogicalViewDirectionValid = 1.0f;
#endif
    Out = OriginalEmission;
}

#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED)
void RadialGetLogicalViewDirection_float(float3 PositionOS, out float3 Out)
{
    Out = OmniGetLogicalViewDirection(PositionOS);
}

void RadialGetLogicalViewDirection_half(half3 PositionOS, out half3 Out)
{
    Out = (half3)OmniGetLogicalViewDirection((float3)PositionOS);
}
#else
// ShaderGraphの補助コンパイル（Shadow/Metaを含む）ではURP Coreのフックが
// まだ展開されない場合があります。そのpassではこのCIを実際に使用しないため、
// 未定義シンボルを残さず安全なゼロ値へ縮退します。
void RadialGetLogicalViewDirection_float(float3 PositionOS, out float3 Out)
{
    Out = float3(0.0f, 0.0f, 1.0f);
}

void RadialGetLogicalViewDirection_half(half3 PositionOS, out half3 Out)
{
    Out = half3(0.0h, 0.0h, 1.0h);
}
#endif

#endif // OMNI_RADIAL_WARP_NODE_INCLUDED
