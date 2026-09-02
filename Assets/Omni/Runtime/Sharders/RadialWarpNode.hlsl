// ShaderGraph 経路の入口です。Blackboardが宣言した新Radial packetを使い、
// RadialVertexHooksと同じcamera-relative投影へ接続します。
#ifndef SCALESPACE_RADIAL_WARP_NODE_INCLUDED
#define SCALESPACE_RADIAL_WARP_NODE_INCLUDED

// ShadowCaster / Meta は非warpです。Graph include は全passへ出るため先に止めます。
#if defined(SHADERPASS) && \
    (SHADERPASS == SHADERPASS_SHADOWCASTER || SHADERPASS == SHADERPASS_META)
    #define OMNI_RADIAL_HOOKS_DISABLED
#endif

// ShaderGraph は同名Blackboard propertyをUnityPerMaterialへ宣言済みです。
// RadialInjectの専用CBUFFERを作らず、その宣言を直接使います。
#define SCALESPACE_RADIAL_SHADERGRAPH_PROPERTIES 1
#include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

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

// camera-relative Radial投影はUnity標準のworld->clip経路と比べ、rigid anchorの
// rasterizer facingを反転させます。TMPのURP Graphは両面描画でもVFACEをSDF法線へ使うため、
// ここで意味上のfront/backを元のObject描画と一致させます。
// 非rigid頂点とShadow/Metaには影響させません。
#if defined(IS_FRONT_VFACE) && !defined(OMNI_RADIAL_HOOKS_DISABLED)
    #undef IS_FRONT_VFACE
    #define IS_FRONT_VFACE(value, frontValue, backValue) \
        (ScaleSpaceRadialUseRigidAnchorValue() > 0.5f \
            ? ((value) ? (backValue) : (frontValue)) \
            : ((value) ? (frontValue) : (backValue)))
#endif

#define OMNI_RADIAL_SHADERGRAPH_PATH 1
#include "Assets/Omni/Runtime/Sharders/RadialVertexHooks.hlsl"
#undef OMNI_RADIAL_SHADERGRAPH_PATH
#undef SCALESPACE_RADIAL_SHADERGRAPH_PROPERTIES

#endif // SCALESPACE_RADIAL_WARP_NODE_INCLUDED
