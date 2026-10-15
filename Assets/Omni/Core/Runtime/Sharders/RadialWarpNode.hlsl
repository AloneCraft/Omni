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
// cubeの深度は物理距離のままで、depth bufferは写像後の距離です。ZTest Greater（URP固定）が
// 両者の大小で落ちないよう、頂点のclip zをfar面へ固定します（下のOmniRadialDecalPackVaryings）。
// 目が写像中心から離れている間（客観の比較表示など）は、cubeを画面全体の四角形として描きます。
#if defined(SHADERPASS) && defined(SHADERPASS_DBUFFER_PROJECTOR) && \
    (SHADERPASS == SHADERPASS_DBUFFER_PROJECTOR || \
     SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_PROJECTOR || \
     SHADERPASS == SHADERPASS_DECAL_SCREEN_SPACE_PROJECTOR || \
     SHADERPASS == SHADERPASS_DECAL_GBUFFER_PROJECTOR)
    #define OMNI_RADIAL_DECAL_PROJECTOR 1
    #define OMNI_RADIAL_HOOKS_DISABLED
#endif

// Decal GraphのMesh Passは、Scene Viewの比較表示（Standard Shading）のProxyへ重ねる投影Decalにも使います。
// Projector Passの深度復元はRadial側の写像を前提にするため、Standard Proxyの深度では成り立ちません。
// そこでProxyのMeshを描くMesh Passで、頂点位置から投影UVを作ります（_OmniDecalMeshProjection=1のMPBのときだけ）。
#if defined(SHADERPASS) && defined(SHADERPASS_DBUFFER_MESH) && \
    (SHADERPASS == SHADERPASS_DBUFFER_MESH || \
     SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_MESH || \
     SHADERPASS == SHADERPASS_DECAL_SCREEN_SPACE_MESH || \
     SHADERPASS == SHADERPASS_DECAL_GBUFFER_MESH)
    #define OMNI_RADIAL_DECAL_MESH 1
#endif

// ShaderGraph は同名Blackboard propertyをUnityPerMaterialへ宣言済みです（Decal Graphも
// 注入器が宣言します）。RadialInjectの専用CBUFFERを作らず、全Passがその宣言を直接使います。
// Fullscreen Graph（霧など）は画面全体の三角形を描くので頂点は変換しません。深度バッファの
// 写像後の深度を物理へ戻すScene Depth置換だけを使います（下のOmniRadialGraphPhysicalSceneDepth）。
// Shader Graphのfullscreen passのtemplateが必ず定義するmacroで判定します。
#if defined(FULLSCREEN_SHADERGRAPH)
    #define OMNI_RADIAL_FULLSCREEN 1
    #define OMNI_RADIAL_HOOKS_DISABLED
#endif

// Scene BRG は Graph を元のまま参照するため、手書き shader の BRG 版が prologue で付ける OMNI_BRG_SIDECAR が付きません。
// Graph の DOTS variant を描くのは Scene BRG だけなので、同じ契約（camera packet と object 値を DOTS instance data から読む）を使います。
#if defined(DOTS_INSTANCING_ON) && !defined(OMNI_BRG_SIDECAR)
    #define OMNI_BRG_SIDECAR 1
#endif
#define OMNI_RADIAL_SHADERGRAPH_PROPERTIES 1
#include "RadialInject.hlsl"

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
    float3 positionWS = OmniRadialReconstructProjectorWorldPosition(mappedCameraRelative);
    // E≠Cでは画面全体を描くため、復元できない画素（空など）のNaNがclipをすり抜けて塗られないよう、
    // 有限でない値は体積の外の遠い点にします。
    return all(isfinite(positionWS)) ? positionWS : float3(1e20f, 1e20f, 1e20f);
}

// ShaderPassDecal.hlsl はこのCustom Function includeより後（Postgraph）に展開されます。
// URPパッケージを直接編集せず、Projectorの1箇所の復元呼出しだけを差し替えます。
#define ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection) \
    OmniRadialDecalComputeWorldSpacePosition(positionSS, depth, inverseViewProjection)

// Projectorのcubeは物理距離で描かれ、depth bufferは写像後の距離 log2(1 + d * M) です。
// Mが大きいと写像後のシーン深度がcubeの背面より遠くなり、URP固定のZTest Greater
// （背面がシーンより奥のときだけ通す）が全面で落ちて、Decalが消えます。
// 体積の内外はfragmentで復元位置からclipするため、深度テストを通しても結果は変わりません。
// xyとwは変えず、clip zだけをfar面へ固定します（reversed-Zでは0、そうでなければw）。
// 発動条件は復元側（上のOmniRadialDecalComputeWorldSpacePosition）と同じにします。
//
// 目Eが写像中心Cから離れているとき（客観の比較表示、E≠CのObserver）は、写像が視線方向を
// 保たず、物理のcubeの画面範囲が写像後の床と一致しません（cubeの直線で切れる）。その間だけ、
// cubeを画面全体の四角形にします。Object空間の±0.5のx・yの符号で(±1, ±1)へ置くと、
// ±z面が逆巻きの全画面の四角形になり、Cull Frontで必ず1枚だけ残ります（±x・±y面は面積0）。
// 体積の内外は上の復元位置でclipされるので、描かれる範囲は足跡そのものです。
PackedVaryings OmniRadialDecalPackVaryings(Varyings input, float3 positionOS)
{
    if (OmniRadialCameraStateValue().x > 0.5f &&
        OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_DECAL_PROJECTOR))
    {
        if (OmniRadialCameraEyeOffCenter())
        {
            input.positionCS = float4(
                positionOS.x > 0.0f ? 1.0f : -1.0f,
                positionOS.y > 0.0f ? 1.0f : -1.0f,
                UNITY_RAW_FAR_CLIP_VALUE,
                1.0f);
        }
        else
        {
            input.positionCS.z = UNITY_RAW_FAR_CLIP_VALUE * input.positionCS.w;
        }
    }
    return PackVaryings(input);
}

// Vert（ShaderPassDecal.hlsl）のPackVaryings呼出し1箇所だけを差し替えます。
// Object空間の頂点はVaryingsに無いため、Vertの引数inputMeshから渡します。
#define PackVaryings(input) OmniRadialDecalPackVaryings(input, inputMesh.positionOS)
#endif

#if defined(OMNI_RADIAL_DECAL_MESH)
float4x4 _OmniDecalMeshWorldToDecal;
float4 _OmniDecalMeshUvScaleBias;
float _OmniDecalMeshProjection;

Varyings OmniRadialDecalMeshUnpackVaryings(PackedVaryings packedInput)
{
    Varyings input = UnpackVaryings(packedInput);
    if (_OmniDecalMeshProjection > 0.5f)
    {
        float3 positionDS = mul(_OmniDecalMeshWorldToDecal,
            float4(GetAbsolutePositionWS(input.positionWS), 1.0f)).xyz;
        positionDS.y = -positionDS.y;
        clip(0.5f - Max3(abs(positionDS.x), abs(positionDS.y), abs(positionDS.z)));
        float2 texCoord = (positionDS.xz + 0.5f) * _OmniDecalMeshUvScaleBias.xy + _OmniDecalMeshUvScaleBias.zw;
#ifdef VARYINGS_NEED_TEXCOORD0
        input.texCoord0.xy = texCoord;
#endif
#ifdef VARYINGS_NEED_TEXCOORD1
        input.texCoord1.xy = texCoord;
#endif
#ifdef VARYINGS_NEED_TEXCOORD2
        input.texCoord2.xy = texCoord;
#endif
#ifdef VARYINGS_NEED_TEXCOORD3
        input.texCoord3.xy = texCoord;
#endif
    }
    return input;
}

// 重ね描きは床と同一面です。DBufferMeshはZTest LEqualで別Pass（別の頂点計算）の深度と比べるため、
// 丸め差で落ちないよう、投影有効のMPBのときだけclip zを手前へ僅かに寄せます。
PackedVaryings OmniRadialDecalMeshPackVaryings(Varyings input)
{
    if (_OmniDecalMeshProjection > 0.5f)
    {
#if UNITY_REVERSED_Z
        input.positionCS.z += 2.0e-2f * input.positionCS.w;
#else
        input.positionCS.z -= 2.0e-2f * input.positionCS.w;
#endif
    }
    return PackVaryings(input);
}

// Frag（ShaderPassDecal.hlsl）のUnpackVaryings呼出し1箇所だけを差し替えます。
#define UnpackVaryings(packedInput) OmniRadialDecalMeshUnpackVaryings(packedInput)
#define PackVaryings(input) OmniRadialDecalMeshPackVaryings(input)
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

// Fullscreen Graphへこのincludeを保持させるための意味保存ノードです。色は一切変えず、
// 展開されたScene Depth置換（OMNI_RADIAL_FULLSCREEN）を有効にすることだけが目的です。
void RadialPreserveFullscreenColor_float(float3 OriginalColor, out float3 Out)
{
    Out = OriginalColor;
}

void RadialPreserveFullscreenColor_half(half3 OriginalColor, out half3 Out)
{
    Out = OriginalColor;
}

// Decal Graphへこのincludeを保持させるための意味保存ノードです。Alpha値自体は
// 一切変更せず、Projector passで上のdepth逆変換macroと、頂点clip zをfar面へ固定するmacroを
// 有効にすることだけが目的です。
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
static float _OmniRadialGraphLogicalViewDirectionValid;
static float3 _OmniRadialGraphFragmentLogicalViewDirection;
static float _OmniRadialGraphFragmentLogicalViewDirectionValid;
// 物体のGraphで深度を書くパス（色、DepthOnly、DepthNormals、Scene選択・Picking）は、手書きShaderの変換と同じく
// 画素ごとに写像した深度（SV_Depth）を書きます。頂点の深度を三角形の中で補間するだけでは、対数写像が曲げた
// 大きな面の深度がずれ、交差や前後関係を誤ります。URPのGraphにはfragmentの深度を出すブロックが無いので、
// 下でURPのvert/fragを包み直します（ShadowCaster、Meta、MotionVectors、GBuffer、2Dは包みません）。
// ForwardOnlyパスのSHADERPASS_FORWARDONLYはURPが定義しないため、#ifでは0（SHADERPASS_FORWARD）として扱われます。
#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED) && \
    !defined(HAVE_VFX_MODIFICATION) && defined(SHADERPASS) && \
    (SHADERPASS == SHADERPASS_FORWARD || SHADERPASS == SHADERPASS_UNLIT || \
     SHADERPASS == SHADERPASS_DEPTHONLY || SHADERPASS == SHADERPASS_DEPTHNORMALS || \
     SHADERPASS == SHADERPASS_DEPTHNORMALSONLY)
    #define OMNI_RADIAL_GRAPH_FRAGMENT_DEPTH 1
    // GetVertexPositionInputsのフックが、Graphの頂点変形後のObject位置から書きます（RadialVertexHooks）。
    static float4 _OmniRadialGraphDepthPositionOS;
#endif
#include "RadialVertexHooks.hlsl"
#undef OMNI_RADIAL_SHADERGRAPH_PATH
#undef OMNI_RADIAL_SHADERGRAPH_PROPERTIES

#if defined(OMNI_RADIAL_GRAPH_FRAGMENT_DEPTH)
// このincludeはGraph Includesとして、Varyings・PackedVaryingsの宣言の後、URPのpass include
// （PBRForwardPass、UnlitPass、DepthOnlyPass、DepthNormalsOnlyPass、SelectionPickingPass）より前に展開されます。
// `#pragma vertex vert` / `#pragma fragment frag` が指す入口をここで定義し、後から展開されるURPの
// vert/fragは#defineで別名にして中から呼びます。深度の元になるObject位置は、PackedVaryingsの外の
// 1つのvaryingで運びます（Custom Interpolatorはfragmentで使うパスにしか生成されず、DepthOnlyへ届かない）。
// 深度を書く全パスが同じ式をpreciseで評価し、Depth Priming（ZTest Equal）で画素が欠けないようにします。
struct OmniRadialGraphDepthVaryings
{
    // SV_IsFrontFaceなどのシステム生成値はPackedVaryingsの末尾に入るので、追加のvaryingは先頭に置きます。
    float4 depthPositionOS : OMNI_RADIAL_DEPTH_POSITION;
    PackedVaryings packed;
};

PackedVaryings OmniRadialGraphVert(Attributes input);

OmniRadialGraphDepthVaryings vert(Attributes input)
{
    _OmniRadialGraphDepthPositionOS = float4(0.0f, 0.0f, 0.0f, 0.0f);
    OmniRadialGraphDepthVaryings output;
    output.packed = OmniRadialGraphVert(input);
    output.depthPositionOS = _OmniRadialGraphDepthPositionOS;
    return output;
}

float OmniRadialGraphFragmentDepth(OmniRadialGraphDepthVaryings input)
{
    Varyings unpacked = UnpackVaryings(input.packed);
    UNITY_SETUP_INSTANCE_ID(unpacked);
    precise float depth = OmniRadialResolveFragmentDepth(
        input.depthPositionOS, input.packed.positionCS.z);
    return depth;
}

#if SHADERPASS == SHADERPASS_DEPTHONLY
half4 OmniRadialGraphFrag(PackedVaryings packedInput) : SV_TARGET;

half4 frag(OmniRadialGraphDepthVaryings input, out float outputDepth : SV_Depth) : SV_TARGET
{
    half4 color = OmniRadialGraphFrag(input.packed);
    outputDepth = OmniRadialGraphFragmentDepth(input);
    return color;
}
#else
// 色パス（ForwardLit、Unlit）とDepthNormalsは、出力が1枚目のSV_Target（とRendering Layers）で同じ形です。
void OmniRadialGraphFrag(
    PackedVaryings packedInput
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
);

void frag(
    OmniRadialGraphDepthVaryings input
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
    , out float outputDepth : SV_Depth)
{
    OmniRadialGraphFrag(
        input.packed
        , outColor
#ifdef _WRITE_RENDERING_LAYERS
        , outRenderingLayers
#endif
    );
    outputDepth = OmniRadialGraphFragmentDepth(input);
}
#endif

#define vert OmniRadialGraphVert
#define frag OmniRadialGraphFrag
#endif

// Graphのfragmentが見る位置（Position、Screen Position）は物理（Logical）値ですが、
// 深度バッファにはRadialで写像した位置の深度が入っています。Scene Depthノードや
// Custom FunctionのSampleSceneDepth（水面の深度フェード、画面空間反射など）がそのまま
// 比べると、写像で縮んだ深度と物理深度の差になり、水が透明になる・反射が消えるなどの
// 誤った結果になります。深度を「同じ画素の物理位置の深度」へ戻して返します。
// 写像は視線方向を保つ（Eye中心）ため、同じUVのまま物理の深度へ置き換えられます。
// REQUIRE_DEPTH_TEXTUREのときだけShaderGraphFunctionsがDeclareDepthTextureを先に読み込みます。
// それ以外でSampleSceneDepthを置き換えると、後から読まれるDeclareDepthTextureの関数定義まで
// 置換されて二重定義になります（Decal GraphのMesh pass）。
#if defined(SHADERGRAPH_SAMPLE_SCENE_DEPTH) && defined(REQUIRE_DEPTH_TEXTURE) && \
    !defined(OMNI_RADIAL_DECAL_PROJECTOR) && \
    (!defined(OMNI_RADIAL_HOOKS_DISABLED) || defined(OMNI_RADIAL_FULLSCREEN))
float3 OmniRadialGraphPhysicalCameraRelative(float3 mappedCameraRelative)
{
    float4 state = OmniRadialCameraStateValue();
    float4 curve = OmniRadialCameraCurveValue();
    float4 eye = OmniRadialCameraEyeRelativeValue();
    RadialMapSample eyeSample;
    if (state.z > 0.5f)
        eyeSample = RadialSampleRelativeExponent(float3(0, 0, 0), 0, 1, 2, 10, 0);
    else if (state.z < -0.5f)
        eyeSample = RadialSampleRelativeExponent(eye.xyz, eye.w, 1, OMNI_RADIAL_MODE_IDENTITY, 10, 0);
    else
        eyeSample = RadialSampleRelativeExponent(eye.xyz, eye.w, curve.x, curve.y, curve.z, curve.w);

    float3 mantissa;
    float exponent;
    RadialUnmapRelativeExponent(
        mappedCameraRelative + eyeSample.mappedRelative,
        curve.x, curve.y, curve.z, curve.w,
        mantissa, exponent);
    // 表示Eyeの写像はP-Eを直接写すので、Eyeを引く必要はありません（RadialScreenSpaceと同じ規則）。
    if (state.z <= 0.5f)
    {
        float3 differenceMantissa;
        float differenceExponent;
        RadialAddExponentVectors(
            mantissa, exponent, -eye.xyz, eye.w,
            differenceMantissa, differenceExponent);
        mantissa = differenceMantissa;
        exponent = differenceExponent;
    }

    return mantissa * exp2(clamp(exponent, -80.0f, 80.0f));
}

float OmniRadialGraphPhysicalSceneDepth(float2 uv)
{
    float rawDepth = shadergraph_LWSampleSceneDepth(uv);
    if (OmniRadialCameraStateValue().x <= 0.5f || unity_OrthoParams.w > 0.5f)
        return rawDepth;
#if UNITY_REVERSED_Z
    if (rawDepth <= 0.0f)
        return rawDepth;
#else
    if (rawDepth >= 1.0f)
        return rawDepth;
#endif

    float4 mappedViewH = mul(UNITY_MATRIX_I_P, ComputeClipSpacePosition(uv, rawDepth));
    float3 mappedView = mappedViewH.xyz / mappedViewH.w;
    float3 mappedCameraRelative =
        OmniRadialCameraViewRow0Value().xyz * mappedView.x +
        OmniRadialCameraViewRow1Value().xyz * mappedView.y +
        OmniRadialCameraViewRow2Value().xyz * mappedView.z;
    float3 physicalCameraRelative = OmniRadialGraphPhysicalCameraRelative(mappedCameraRelative);
    float physicalEyeDepth = max(
        -dot(OmniRadialCameraViewRow2Value().xyz, physicalCameraRelative), 1.0e-4f);
    // LinearEyeDepth(raw) = 1 / (_ZBufferParams.z * raw + _ZBufferParams.w) の逆です。
    return (rcp(physicalEyeDepth) - _ZBufferParams.w) / _ZBufferParams.z;
}

#undef SHADERGRAPH_SAMPLE_SCENE_DEPTH
#define SHADERGRAPH_SAMPLE_SCENE_DEPTH(uv) OmniRadialGraphPhysicalSceneDepth(uv)
// このincludeより後に展開されるCustom FunctionのHLSL（SampleSceneDepthを直接呼ぶもの）にも同じ規約を渡します。
#define SampleSceneDepth(uv) OmniRadialGraphPhysicalSceneDepth(uv)
#endif

// Fullscreen Graph の Depth Write（Eye／Linear01／Raw）が書く深度を、深度バッファと同じ写像後の深度へ直します
// （OmniShaderGraphInjector が深度のブロックの手前に挟みます）。Graph は物理の位置で光線追跡などを行い、物理の深度を
// 出しますが、Radial の深度バッファには写像後の深度が入っているので、そのまま書くと普通のメッシュと前後が合いません。
// 写像は視線の向きを保つ（Eye中心）ので、同じ画素の視線の上で、物理の点を写像した点の深度へ置き換えます
// （上の OmniRadialGraphPhysicalSceneDepth の逆）。Mode: 0 = Eye、1 = Linear01、2 = Raw（FullscreenDepthWriteMode の順）。
#if defined(OMNI_RADIAL_FULLSCREEN)
float3 OmniRadialGraphMappedCameraRelative(float3 physicalCameraRelative)
{
    float4 state = OmniRadialCameraStateValue();
    float4 curve = OmniRadialCameraCurveValue();
    float4 eye = OmniRadialCameraEyeRelativeValue();
    RadialMapSample eyeSample;
    if (state.z > 0.5f)
        eyeSample = RadialSampleRelativeExponent(float3(0, 0, 0), 0, 1, 2, 10, 0);
    else if (state.z < -0.5f)
        eyeSample = RadialSampleRelativeExponent(eye.xyz, eye.w, 1, OMNI_RADIAL_MODE_IDENTITY, 10, 0);
    else
        eyeSample = RadialSampleRelativeExponent(eye.xyz, eye.w, curve.x, curve.y, curve.z, curve.w);

    float3 mantissa = physicalCameraRelative;
    float exponent = 0.0f;
    // 表示Eyeの写像はP-Eを直接写すので、Eyeを足す必要はありません（物理への戻しと同じ規則）。
    if (state.z <= 0.5f)
        RadialAddExponentVectors(physicalCameraRelative, 0.0f, eye.xyz, eye.w, mantissa, exponent);
    RadialMapSample sample = RadialSampleRelativeExponent(mantissa, exponent, curve.x, curve.y, curve.z, curve.w);
    return sample.mappedRelative - eyeSample.mappedRelative;
}
#endif

void RadialFullscreenDepth_float(float4 ScreenPosition, float Depth, float Mode, out float Out)
{
    Out = Depth;
#if defined(OMNI_RADIAL_FULLSCREEN)
    if (OmniRadialCameraStateValue().x <= 0.5f || unity_OrthoParams.w > 0.5f)
        return;
    // 当たらない画素の「遠方」の印はそのまま書きます: Eye は 1e20 m 以上（無限大を含む。深度へ直すと far の外になり far に丸められる）、
    // Linear01 は 1 以上、Raw は far の値そのもの。Eye の far（Camera の far と同じ値）は、写像後の far と区別できないので印にしません。
#if UNITY_REVERSED_Z
    bool rawFar = Depth <= UNITY_RAW_FAR_CLIP_VALUE;
#else
    bool rawFar = Depth >= UNITY_RAW_FAR_CLIP_VALUE;
#endif
    if (Mode < 0.5f ? !(Depth < 1.0e20f) : Mode < 1.5f ? Depth >= 1.0f : rawFar)
        return;
    float physicalEyeDepth = Mode < 0.5f ? Depth
        : Mode < 1.5f ? Depth * _ProjectionParams.z
        : LinearEyeDepth(Depth, _ZBufferParams);
    // この画素の視線の、カメラ空間の向き（far の面の点）。
    float4 farViewH = mul(UNITY_MATRIX_I_P, ComputeClipSpacePosition(ScreenPosition.xy, UNITY_RAW_FAR_CLIP_VALUE));
    float3 farView = farViewH.xyz / farViewH.w;
    float3 physicalView = farView * (max(physicalEyeDepth, 1.0e-4f) / max(-farView.z, 1.0e-6f));
    float3 physicalCameraRelative =
        OmniRadialCameraViewRow0Value().xyz * physicalView.x +
        OmniRadialCameraViewRow1Value().xyz * physicalView.y +
        OmniRadialCameraViewRow2Value().xyz * physicalView.z;
    float3 mappedCameraRelative = OmniRadialGraphMappedCameraRelative(physicalCameraRelative);
    float mappedEyeDepth = max(-dot(OmniRadialCameraViewRow2Value().xyz, mappedCameraRelative), 1.0e-4f);
    Out = Mode < 0.5f ? mappedEyeDepth
        : Mode < 1.5f ? mappedEyeDepth / _ProjectionParams.z
        : (rcp(mappedEyeDepth) - _ZBufferParams.w) / _ZBufferParams.z;
#endif
}

void RadialFullscreenDepth_half(half4 ScreenPosition, half Depth, half Mode, out half Out)
{
    float result;
    RadialFullscreenDepth_float(ScreenPosition, Depth, Mode, result);
    Out = result;
}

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

// 変換器（OmniShaderGraphInjector）が、写しの Graph の View Direction ノードをこの関数の Custom Function に差し替えます。
// Radial では URP の視線（IN.*ViewDirection）が論理視線にならないため（BuildSurfaceDescriptionInputs がフックより先に展開される）、
// ノードの値を論理視線にします。Fresnel Effect などの視線の入力が未接続のときも、この関数をつなぎます。
// 値はノードと同じく正規化します。Radial を使わない描画（標準・フック無効）では URP 標準の視線と同じです。
float3 RadialLogicalViewDirectionWorld(float3 PositionOS)
{
#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED)
    return OmniRadialSafeNormalize(OmniGetLogicalViewDirection(PositionOS), float3(0.0f, 0.0f, 1.0f));
#elif defined(UNIVERSAL_PIPELINE_CORE_INCLUDED)
    return GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(PositionOS));
#else
    return float3(0.0f, 0.0f, 1.0f);
#endif
}

void RadialLogicalViewDirectionWS_float(float3 PositionOS, out float3 Out)
{
    Out = RadialLogicalViewDirectionWorld(PositionOS);
}

void RadialLogicalViewDirectionOS_float(float3 PositionOS, out float3 Out)
{
#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED)
    Out = TransformWorldToObjectDir(RadialLogicalViewDirectionWorld(PositionOS), true);
#else
    Out = float3(0.0f, 0.0f, 1.0f);
#endif
}

void RadialLogicalViewDirectionVS_float(float3 PositionOS, out float3 Out)
{
#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED)
    Out = TransformWorldToViewDir(RadialLogicalViewDirectionWorld(PositionOS), true);
#else
    Out = float3(0.0f, 0.0f, 1.0f);
#endif
}

#endif // OMNI_RADIAL_WARP_NODE_INCLUDED
