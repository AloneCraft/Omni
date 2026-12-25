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
#include "RadialScenePhysicalDepth.hlsl"

// TerrainLit Graph のパッチでは、高さは Mesh に含まれ、ピクセル法線だけを URP の経路で読む。
#if defined(UNIVERSAL_TERRAIN_LIT_INPUT_INCLUDED) && defined(ENABLE_TERRAIN_PERPIXEL_NORMAL) && !defined(UNITY_INSTANCING_ENABLED)
TEXTURE2D(_TerrainNormalmapTexture);
SAMPLER(sampler_TerrainNormalmapTexture);
float4 _TerrainHeightmapRecipSize;
#endif

// Graph の ShadowCaster は Radial 写像を掛けませんが、caster 位置は影受けと同じ
// OmniRadialShadowPhysicalPosition に揃えます。Shader Graph の Varyings.hlsl（Postgraph）は
// GetVertexPositionInputs().positionWS から shadow clip 位置を作るため、このCustom Function
// includeより後の呼出しだけを差し替えます。Graph 内の World 位置ノードは変えません。
#if defined(SHADERPASS) && (SHADERPASS == SHADERPASS_SHADOWCASTER) && defined(UNIVERSAL_PIPELINE_CORE_INCLUDED)
VertexPositionInputs OmniRadialShadowVertexPositionInputs(float3 positionOS)
{
    VertexPositionInputs inputs = GetVertexPositionInputs(positionOS);
    inputs.positionWS = OmniRadialShadowPhysicalPosition(positionOS);
    inputs.positionVS = TransformWorldToView(inputs.positionWS);
    inputs.positionCS = TransformWorldToHClip(inputs.positionWS);
    float4 ndc = inputs.positionCS * 0.5f;
    inputs.positionNDC.xy = float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
    inputs.positionNDC.zw = inputs.positionCS.zw;
    return inputs;
}
#define GetVertexPositionInputs(positionOS) OmniRadialShadowVertexPositionInputs(positionOS)
#endif

#if defined(OMNI_RADIAL_DECAL_PROJECTOR)
bool OmniRadialDecalProjectorActive()
{
    if (OmniRadialCameraStateValue().x <= 0.5f ||
        unity_OrthoParams.w > 0.5f ||
        !OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_DECAL_PROJECTOR))
        return false;

    float3 row0 = OmniRadialCameraViewRow0Value().xyz;
    float3 row1 = OmniRadialCameraViewRow1Value().xyz;
    float3 row2 = OmniRadialCameraViewRow2Value().xyz;
    if (determinant((float3x3)UNITY_MATRIX_V) * dot(cross(row0, row1), row2) < 0.0f)
        return false;

    return true;
}

float3 OmniRadialDecalComputeWorldSpacePosition(
    float2 positionSS,
    float depth,
    float4x4 inverseViewProjection)
{
    if (!OmniRadialDecalProjectorActive())
        return ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection);

    // 小さいmapped距離を絶対Camera位置へ足してから引くと、失われた仮数が
    // 逆カーブで増幅され、OctaveStepに応じてcheckerが滑ります。
    // inverse projectionとCamera packetの回転だけで相対位置を復元します。
    float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(positionSS, depth),
        OmniRadialRawDepthFromNdc(depth), OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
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

// ScreenSpace / GBuffer Decal は NormalReconstruction.hlsl で深度の勾配から受け面法線を再構築します。
// 対数圧縮された深度のまま微分すると遠距離ほど法線がカメラ向きに傾き、ライティングと AngleFade が壊れます。
// 先に NormalReconstruction.hlsl を取り込み（include guard により後続の重複取込みは無効化）、
// 対数有効時だけ物理空間のカメラ相対位置へ逆写像してから法線を再構築します。
#if (SHADERPASS == SHADERPASS_DECAL_SCREEN_SPACE_PROJECTOR) || \
    (SHADERPASS == SHADERPASS_DECAL_GBUFFER_PROJECTOR) || \
    defined(DECAL_ANGLE_FADE)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/NormalReconstruction.hlsl"

float3 OmniRadialDecalPhysicalViewPosAtScreenUV(float2 uv, float rawDepth)
{
    float3 viewSpaceRay = mul(_NormalReconstructionMatrix[unity_eyeIndex],
        float4(uv * 2.0f - 1.0f, 1.0f, 1.0f) * _ProjectionParams.z).xyz;
    float linear01 = OmniRadialSplitProjectionEnabled()
        ? (max(OmniRadialDecodePerspectiveEyeDepth(rawDepth, OmniRadialMappedProjectionDepthRow()), 1.0e-6f) /
           max(_ProjectionParams.z, 1.0e-6f))
        : Linear01Depth(rawDepth, _ZBufferParams);

    float3 mappedCameraRelative = viewSpaceRay * linear01;
    float4 curve = OmniRadialCameraCurveValue();
    float4 state = OmniRadialCameraStateValue();
    float4 eye = OmniRadialCameraEyeRelativeValue();
    RadialMapSample eyeSample = OmniRadialCameraEyeSample();

    float3 physicalMantissa;
    float physicalExponent;
    RadialUnmapRelativeExponent(
        mappedCameraRelative + eyeSample.mappedRelative, curve.y, curve.w,
        physicalMantissa, physicalExponent);
    if (state.z <= 0.5f)
    {
        float3 diffMantissa;
        float diffExponent;
        RadialAddExponentVectors(
            physicalMantissa, physicalExponent,
            -eye.xyz, eye.w,
            diffMantissa, diffExponent);
        physicalMantissa = diffMantissa;
        physicalExponent = diffExponent;
    }

    float3 pos = physicalMantissa * exp2(clamp(physicalExponent, -80.0f, 80.0f));
    return all(isfinite(pos)) ? pos : mappedCameraRelative;
}

float3 OmniRadialDecalPhysicalViewPosAtPixel(float2 positionSS, float rawDepth)
{
    return OmniRadialDecalPhysicalViewPosAtScreenUV(positionSS * _ScreenSize.zw, rawDepth);
}

float3 OmniRadialDecalPhysicalViewPosAtPixel(float2 positionSS)
{
    float2 uv = positionSS * _ScreenSize.zw;
    return OmniRadialDecalPhysicalViewPosAtScreenUV(uv, GetRawDepth(uv));
}

half3 OmniRadialDecalReconstructNormalDerivative(float2 positionSS, float deviceDepth)
{
    if (!OmniRadialDecalProjectorActive())
        return ReconstructNormalDerivative(positionSS, deviceDepth);

    float3 pos = OmniRadialDecalPhysicalViewPosAtPixel(positionSS, deviceDepth);
    float3 hDeriv = ddy(pos);
    float3 vDeriv = ddx(pos);
    return half3(SafeNormalize(cross(hDeriv, vDeriv)));
}

half3 OmniRadialDecalReconstructNormalDerivative(float2 positionSS)
{
    if (!OmniRadialDecalProjectorActive())
        return ReconstructNormalDerivative(positionSS);

    float3 pos = OmniRadialDecalPhysicalViewPosAtPixel(positionSS);
    float3 hDeriv = ddy(pos);
    float3 vDeriv = ddx(pos);
    return half3(SafeNormalize(cross(hDeriv, vDeriv)));
}

half3 OmniRadialDecalReconstructNormalTap5(float2 positionSS)
{
    if (!OmniRadialDecalProjectorActive())
        return ReconstructNormalTap5(positionSS);

    float3 posC = OmniRadialDecalPhysicalViewPosAtPixel(positionSS);
    float3 posL = OmniRadialDecalPhysicalViewPosAtPixel(positionSS + float2(-1.0f, 0.0f));
    float3 posR = OmniRadialDecalPhysicalViewPosAtPixel(positionSS + float2(1.0f, 0.0f));
    float3 posD = OmniRadialDecalPhysicalViewPosAtPixel(positionSS + float2(0.0f, -1.0f));
    float3 posU = OmniRadialDecalPhysicalViewPosAtPixel(positionSS + float2(0.0f, 1.0f));

    float3 l = posC - posL;
    float3 r = posR - posC;
    float3 d = posC - posD;
    float3 u = posU - posC;

    float3 hDeriv = abs(l.z) < abs(r.z) ? l : r;
    float3 vDeriv = abs(d.z) < abs(u.z) ? d : u;
    return half3(SafeNormalize(cross(vDeriv, hDeriv)));
}

half3 OmniRadialDecalReconstructNormalTap9(float2 positionSS)
{
    if (!OmniRadialDecalProjectorActive())
        return ReconstructNormalTap9(positionSS);

    float2 uv = positionSS * _ScreenSize.zw;
    float c = GetRawDepth(uv);
    float3 posC = OmniRadialDecalPhysicalViewPosAtScreenUV(uv, c);
    float2 uvL = uv + float2(-1.0f, 0.0f) * _ScreenSize.zw;
    float2 uvR = uv + float2(1.0f, 0.0f) * _ScreenSize.zw;
    float2 uvD = uv + float2(0.0f, -1.0f) * _ScreenSize.zw;
    float2 uvU = uv + float2(0.0f, 1.0f) * _ScreenSize.zw;

    float dL = GetRawDepth(uvL);
    float dR = GetRawDepth(uvR);
    float dD = GetRawDepth(uvD);
    float dU = GetRawDepth(uvU);

    float3 posL = OmniRadialDecalPhysicalViewPosAtScreenUV(uvL, dL);
    float3 posR = OmniRadialDecalPhysicalViewPosAtScreenUV(uvR, dR);
    float3 posD = OmniRadialDecalPhysicalViewPosAtScreenUV(uvD, dD);
    float3 posU = OmniRadialDecalPhysicalViewPosAtScreenUV(uvU, dU);

    float3 l = posC - posL;
    float3 r = posR - posC;
    float3 d = posC - posD;
    float3 u = posU - posC;

    half4 H = half4(
        dL, dR,
        GetRawDepth(uv + float2(-2.0f, 0.0f) * _ScreenSize.zw),
        GetRawDepth(uv + float2(2.0f, 0.0f) * _ScreenSize.zw));
    half4 V = half4(
        dD, dU,
        GetRawDepth(uv + float2(0.0f, -2.0f) * _ScreenSize.zw),
        GetRawDepth(uv + float2(0.0f, 2.0f) * _ScreenSize.zw));

    half2 he = abs((2.0h * H.xy - H.zw) - (half)c);
    half2 ve = abs((2.0h * V.xy - V.zw) - (half)c);

    float3 hDeriv = he.x < he.y ? l : r;
    float3 vDeriv = ve.x < ve.y ? d : u;
    return half3(SafeNormalize(cross(vDeriv, hDeriv)));
}

#define ReconstructNormalDerivative OmniRadialDecalReconstructNormalDerivative
#define ReconstructNormalTap5 OmniRadialDecalReconstructNormalTap5
#define ReconstructNormalTap9 OmniRadialDecalReconstructNormalTap9
#endif

// Projectorのcubeは物理距離で描かれ、depth bufferは写像後の距離 log2(1 + d * M) です。
// Mが大きいと写像後のシーン深度がcubeの背面より遠くなり、URP固定のZTest Greater
// （背面がシーンより奥のときだけ通す）が全面で落ちて、Decalが消えます。
// 体積の内外はfragmentで復元位置からclipするため、深度テストを通しても結果は変わりません。
// xyとwは変えず、clip zだけをfar面へ固定します（reversed-Zでは0、そうでなければwの僅か内側）。
// 発動条件は復元側（上のOmniRadialDecalProjectorActive）と同じにします。
//
// 目Eが写像中心Cから離れているとき（客観の比較表示、E≠CのObserver）は、写像が視線方向を
// 保たず、物理のcubeの画面範囲が写像後の床と一致しません（cubeの直線で切れる）。その間だけ、
// cubeを画面全体の四角形にします。Object空間の±0.5のx・yの符号で(±1, ±1)へ置くと、
// ±z面が逆巻きの全画面の四角形になり、Cull Frontで必ず1枚だけ残ります（±x・±y面は面積0）。
// 体積の内外は上の復元位置でclipされるので、描かれる範囲は足跡そのものです。
PackedVaryings OmniRadialDecalPackVaryings(Varyings input, float3 positionOS)
{
    if (OmniRadialDecalProjectorActive())
    {
#if UNITY_REVERSED_Z
        const float decalFarZ = UNITY_RAW_FAR_CLIP_VALUE;
#else
        const float decalFarZ = 0.999999f;
#endif
        if (OmniRadialCameraEyeOffCenter())
        {
            input.positionCS = float4(
                positionOS.x > 0.0f ? 1.0f : -1.0f,
                positionOS.y > 0.0f ? 1.0f : -1.0f,
                decalFarZ,
                1.0f);
        }
        else
        {
            input.positionCS.z = decalFarZ * input.positionCS.w;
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
// 9スロットはBlackboard propertyの宣言を維持するために残します。
void RadialKeepObjectPosition_float(
    float3 PositionOS,
    float3 EyeRelative,
    float EyeRelativeExponent,
    float Mode,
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
    half Mode,
    half Log2ViewScale,
    half3 ViewRow0,
    half3 ViewRow1,
    half3 ViewRow2,
    out half3 Out)
{
    Out = PositionOS;
}

// 旧生成 Graph の再取り込み用です。現行の Graph は短いシグネチャを使います。
void RadialKeepObjectPosition_float(
    float3 PositionOS, float3 EyeRelative, float EyeRelativeExponent,
    float unusedScale, float Mode, float unusedRadius, float Log2ViewScale,
    float3 ViewRow0, float3 ViewRow1, float3 ViewRow2, out float3 Out)
{
    RadialKeepObjectPosition_float(
        PositionOS, EyeRelative, EyeRelativeExponent, Mode, Log2ViewScale,
        ViewRow0, ViewRow1, ViewRow2, Out);
}

void RadialKeepObjectPosition_half(
    half3 PositionOS, half3 EyeRelative, half EyeRelativeExponent,
    half unusedScale, half Mode, half unusedRadius, half Log2ViewScale,
    half3 ViewRow0, half3 ViewRow1, half3 ViewRow2, out half3 Out)
{
    RadialKeepObjectPosition_half(
        PositionOS, EyeRelative, EyeRelativeExponent, Mode, Log2ViewScale,
        ViewRow0, ViewRow1, ViewRow2, Out);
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

// Decal Graphへこのincludeを保持させる意味保存ノードです。Alpha・MAOSAlpha・Normal値は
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

// NormalBlendを使わないNormal専用Graphでも、元の接空間法線の値と接続を保ちます。
void RadialPreserveDecalNormal_float(float3 OriginalNormal, out float3 Out)
{
    Out = OriginalNormal;
}

void RadialPreserveDecalNormal_half(half3 OriginalNormal, out half3 Out)
{
    Out = OriginalNormal;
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
    static float4 _OmniRadialFragmentDepthPositionOS;
    static float3 _OmniGraphSurfacePositionOS;
#elif defined(UNIVERSAL_PIPELINE_CORE_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED) && \
    !defined(HAVE_VFX_MODIFICATION) && defined(OMNI_RADIAL_DECAL_MESH)
    // Mesh Decal（DBufferMesh / ScreenSpaceMesh / GBufferMesh / ForwardEmissiveMesh）は ZTest LEqual で
    // 受け側メッシュの画素深度（SV_Depth）と比較されます。頂点補間深度のままでは大きな床・壁の対数カーブで
    // 受け側の裏へ潜って欠けるため、同じ画素深度を SV_Depth で出力します。
    #define OMNI_RADIAL_DECAL_MESH_FRAGMENT_DEPTH 1
    static float4 _OmniRadialGraphDepthPositionOS;
#endif
#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED) && \
    !defined(HAVE_VFX_MODIFICATION) && defined(SHADERPASS) && defined(SHADERPASS_MOTION_VECTORS) && \
    (SHADERPASS == SHADERPASS_MOTION_VECTORS || SHADERPASS == SHADERPASS_XR_MOTION_VECTORS)
    #define OMNI_RADIAL_GRAPH_MOTION_VECTORS 1
    // GetVertexPositionInputsのフックが、Graphの頂点変形後のObject位置を書きます（RadialVertexHooks）。
    static float3 _OmniRadialGraphMotionPositionOS;
#endif
#include "RadialVertexHooks.hlsl"
#undef OMNI_RADIAL_SHADERGRAPH_PATH
#undef OMNI_RADIAL_SHADERGRAPH_PROPERTIES

#if defined(OMNI_RADIAL_GRAPH_MOTION_VECTORS)
#if !defined(UNITY_DOTS_INSTANCING_ENABLED) && !defined(OMNI_BRG_SIDECAR)
// 前のコマの物体の位置です。Graph の Blackboard には無いので、ここで宣言し、Renderer の MaterialPropertyBlock から受け取ります。
float4 _RadialGlobal_PreviousRadialTransformRelative;
float4 _RadialGlobal_PreviousRadialTransformExponents;
float4 _RadialGlobal_PreviousRadialTransformBasisRow0;
float4 _RadialGlobal_PreviousRadialTransformBasisRow1;
float4 _RadialGlobal_PreviousRadialTransformBasisRow2;
#endif
#include "RadialMotionSpace.hlsl"

static float4 _OmniRadialGraphCurrentMotionClip;

float4 OmniRadialGraphCurrentMotionClip(int unused, float4 positionWS)
{
    if (!OmniRadialUsesAnyTransform())
        return mul(_NonJitteredViewProjMatrix, positionWS);
    _OmniRadialGraphCurrentMotionClip = OmniRadialCurrentMotionClip(
        OmniRadialObjectToCameraRelative(_OmniRadialGraphMotionPositionOS), _OmniRadialGraphMappedPositionCS);
    return _OmniRadialGraphCurrentMotionClip;
}

float4 OmniRadialGraphPreviousMotionClip(int unused, float4 previousPositionOS)
{
    if (!OmniRadialUsesAnyTransform())
        return mul(_PrevViewProjMatrix, mul(UNITY_PREV_MATRIX_M, previousPositionOS));
    if (!OmniRadialHasMotionHistory() || !OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_MOTION_VECTORS))
        return _OmniRadialGraphCurrentMotionClip;
    return OmniRadialPreviousMotionClip(OmniRadialPreviousCameraRelative(previousPositionOS.xyz));
}

// URP の MotionVectorPass.hlsl(このファイルより後に展開される)は、
//   今:   mul(_NonJitteredViewProjMatrix, float4(positionWS, 1))
//   前回: mul(_PrevViewProjMatrix, mul(UNITY_PREV_MATRIX_M, float4(previousPositionOS, 1)))
// と直に書きます。行列の名前を「0 の掛け算を閉じて、上の関数を呼ぶ」形に替えます(OmniVfxCopyBlock.hlsl と同じ方法)。
// 前回の Object 行列は上の関数の中で掛けるので、ここでは何も変えない行列にします。
static const float4x4 _OmniRadialGraphIdentity = float4x4(1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1);
#undef UNITY_PREV_MATRIX_M
#define UNITY_PREV_MATRIX_M _OmniRadialGraphIdentity
#undef _NonJitteredViewProjMatrix
#undef _PrevViewProjMatrix
#define _NonJitteredViewProjMatrix (float4x4)0, (float4)0) + OmniRadialGraphCurrentMotionClip(0
#define _PrevViewProjMatrix (float4x4)0, (float4)0) + OmniRadialGraphPreviousMotionClip(0
#endif

#if defined(OMNI_RADIAL_GRAPH_FRAGMENT_DEPTH)
// 物理surface属性だけを深度と同じ同次重みで運びます。ラスタ位置、Screen Position、
// instance/stereo ID、意味が任意のCustom Interpolatorには触れません。
// 客観表示・正投影・rigid・StandardではOmniRadialDepthPositionがw=1を返すため恒等です。
Varyings OmniRadialGraphScaleSurfaceVaryings(Varyings input, float weight)
{
    if (weight == 1.0f)
        return input;
#if defined(VARYINGS_NEED_SIX_WAY_DIFFUSE_GI_DATA)
    // Six-Way の物理 GI も、position・normal と同じ同次重みで往復させます。
    input.diffuseGIData0 *= weight;
    input.diffuseGIData1 *= weight;
    input.diffuseGIData2 *= weight;
#endif
#if defined(TERRAIN_DEFAULT_TEXTURE) && defined(_NORMALMAP) && !defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
    // URP TerrainPassDefine の専用構造体。xyzは物理法線、wは既存頂点フックが渡すLogical視線。
    input.normalViewDir *= weight;
    input.tangentViewDir *= weight;
    input.bitangentViewDir *= weight;
#endif
#if defined(VARYINGS_NEED_POSITION_WS)
    input.positionWS *= weight;
#endif
#if defined(VARYINGS_NEED_NORMAL_WS)
    input.normalWS *= weight;
#endif
#if defined(VARYINGS_NEED_TANGENT_WS)
    input.tangentWS *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD0)
    input.texCoord0 *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD1)
    input.texCoord1 *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD2)
    input.texCoord2 *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD3)
    input.texCoord3 *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD4)
    input.texCoord4 *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD5)
    input.texCoord5 *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD6)
    input.texCoord6 *= weight;
#endif
#if defined(VARYINGS_NEED_TEXCOORD7)
    input.texCoord7 *= weight;
#endif
#if defined(VARYINGS_NEED_COLOR)
    input.color *= weight;
#endif
// URPのLit Forwardが生成する照明varying。キーワードだけではDepth/Unlitにfieldが存在しない。
#if (SHADERPASS == SHADERPASS_FORWARD)
    #if defined(LIGHTMAP_ON)
        input.staticLightmapUV *= weight;
    #else
        input.sh *= weight;
    #endif
    #if defined(DYNAMICLIGHTMAP_ON)
        input.dynamicLightmapUV *= weight;
    #endif
    #if defined(USE_APV_PROBE_OCCLUSION)
        input.probeOcclusion *= weight;
    #endif
#endif
#if defined(VARYINGS_NEED_FOG_AND_VERTEX_LIGHT)
    // fogはfragmentの物理positionWSで評価する。頂点照明だけを物理補間する。
    input.fogFactorAndVertexLight.yzw *= weight;
#endif
#if (defined(VARYINGS_NEED_SHADOWCOORD) || defined(VARYINGS_NEED_SHADOW_COORD)) && \
    defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR) && \
    !(defined(_MAIN_LIGHT_SHADOWS_SCREEN) && !defined(_SURFACE_TYPE_TRANSPARENT))
    input.shadowCoord *= weight;
#endif
    return input;
}

// 各fragment invocationでwrapperが設定します。深度用varyingは既に同次化されており、
// 二重に掛けません。法線・接線も復元後にURPが通常どおり正規化します。
static float _OmniRadialGraphFragmentSurfaceWeight = 1.0f;

PackedVaryings OmniRadialGraphPackVaryings(Varyings input)
{
    return PackVaryings(OmniRadialGraphScaleSurfaceVaryings(
        input, _OmniRadialGraphDepthPositionOS.w));
}

Varyings OmniRadialGraphUnpackVaryings(PackedVaryings input)
{
    return OmniRadialGraphScaleSurfaceVaryings(UnpackVaryings(input),
        rcp(max(_OmniRadialGraphFragmentSurfaceWeight, 1.0e-30f)));
}

// このincludeはGraph Includesとして、Varyings・PackedVaryingsの宣言の後、URPのpass include
// （PBRForwardPass、UnlitPass、DepthOnlyPass、DepthNormalsOnlyPass、SelectionPickingPass）より前に展開されます。
// `#pragma vertex vert` / `#pragma fragment frag` が指す入口をここで定義し、後から展開されるURPの
// vert/fragは#defineで別名にして中から呼びます。深度の元になるObject位置は、PackedVaryingsの外の
// 1つのvaryingで運びます（Custom Interpolatorはfragmentで使うパスにしか生成されず、DepthOnlyへ届かない）。
// 深度を書く全パスが同じ式をpreciseで評価し、Depth Priming（ZTest Equal）で画素が欠けないようにします。
// Scene Color を読む Unlit の再描画では、元の Lit と同じ三角形から深度を求める。
#if defined(REQUIRE_OPAQUE_TEXTURE) && SHADERPASS == SHADERPASS_UNLIT && !defined(_SURFACE_TYPE_TRANSPARENT)
    #pragma multi_compile _ OMNI_GRAPH_FACE_PLANE
    #pragma require barycentrics : OMNI_GRAPH_FACE_PLANE
    #if defined(OMNI_GRAPH_FACE_PLANE)
        #define OMNI_GRAPH_READ_FACE 1
        #include "RadialFacePlane.hlsl"
    #endif
#endif

struct OmniRadialGraphDepthVaryings
{
    // SV_IsFrontFaceなどのシステム生成値はPackedVaryingsの末尾に入るので、追加のvaryingは先頭に置きます。
    float4 depthPositionOS : OMNI_RADIAL_DEPTH_POSITION;
#if defined(OMNI_GRAPH_READ_FACE)
    nointerpolation float4 facePosition : OMNI_FACE_POS;
    nointerpolation float4 faceRelative : OMNI_FACE_REL;
#endif
    PackedVaryings packed;
};

PackedVaryings OmniRadialGraphVert(Attributes input);

OmniRadialGraphDepthVaryings vert(Attributes input)
{
    _OmniRadialGraphDepthPositionOS = float4(0.0f, 0.0f, 0.0f, 0.0f);
    OmniRadialGraphDepthVaryings output;
    output.packed = OmniRadialGraphVert(input);
    output.depthPositionOS = _OmniRadialGraphDepthPositionOS;
#if defined(OMNI_GRAPH_READ_FACE)
    OmniFacePlaneVertex face = OmniFacePlaneVertexValues(_OmniGraphSurfacePositionOS);
    output.facePosition = face.positionOS;
    output.faceRelative = face.relative;
#endif
    return output;
}

float OmniRadialGraphFragmentDepth(OmniRadialGraphDepthVaryings input)
{
    Varyings unpacked = UnpackVaryings(input.packed);
    UNITY_SETUP_INSTANCE_ID(unpacked);
    precise float depth = OmniRadialResolveFragmentDepth(
        input.depthPositionOS, input.packed.positionCS.z);
#if defined(OMNI_GRAPH_READ_FACE)
    if (OmniFacePlaneActive())
    {
        OmniFacePlaneHit hit = OmniFacePlaneReadHit(
            GetAttributeAtVertex(input.facePosition, 0), GetAttributeAtVertex(input.facePosition, 1),
            GetAttributeAtVertex(input.facePosition, 2), GetAttributeAtVertex(input.faceRelative, 0),
            GetAttributeAtVertex(input.faceRelative, 1), GetAttributeAtVertex(input.faceRelative, 2),
            input.packed.positionCS);
        if (!hit.valid) clip(-1.0f);
        depth = OmniFacePlaneDepth(hit);
    }
#endif
    return depth;
}

#if SHADERPASS == SHADERPASS_DEPTHONLY
half4 OmniRadialGraphFrag(PackedVaryings packedInput) : SV_TARGET;

half4 frag(OmniRadialGraphDepthVaryings input, out float outputDepth : SV_Depth) : SV_TARGET
{
    _OmniRadialFragmentDepthPositionOS = input.depthPositionOS;
    _OmniRadialGraphFragmentSurfaceWeight = input.depthPositionOS.w;
    half4 color = OmniRadialGraphFrag(input.packed);
    outputDepth = OmniRadialGraphFragmentDepth(input);
    return color;
}
#else
// 色パス（ForwardLit、Unlit）とDepthNormalsは、出力が1枚目のSV_Target（とRendering Layers）で同じ形です。
void OmniRadialGraphFrag(
    PackedVaryings packedInput
    , out half4 outColor : SV_Target0
#if defined(VARYINGS_NEED_SIX_WAY_DIFFUSE_GI_DATA)
    , bool frontFace : FRONT_FACE_SEMANTIC
#endif
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
);

void frag(
    OmniRadialGraphDepthVaryings input
    , out half4 outColor : SV_Target0
#if defined(VARYINGS_NEED_SIX_WAY_DIFFUSE_GI_DATA)
    , bool frontFace : FRONT_FACE_SEMANTIC
#endif
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
    , out float outputDepth : SV_Depth)
{
    _OmniRadialFragmentDepthPositionOS = input.depthPositionOS;
    _OmniRadialGraphFragmentSurfaceWeight = input.depthPositionOS.w;
    OmniRadialGraphFrag(
        input.packed
        , outColor
#if defined(VARYINGS_NEED_SIX_WAY_DIFFUSE_GI_DATA)
        , frontFace
#endif
#ifdef _WRITE_RENDERING_LAYERS
        , outRenderingLayers
#endif
    );
    outputDepth = OmniRadialGraphFragmentDepth(input);
}
#endif

#define vert OmniRadialGraphVert
#define frag OmniRadialGraphFrag
// helper本体と深度wrapper内のUnpackは元の関数を使い、後続URP passの入口だけを包みます。
// この条件はShadow/Meta/Fullscreen/Decal（Mesh/Projector）には成立しません。
#define PackVaryings(input) OmniRadialGraphPackVaryings(input)
#define UnpackVaryings(input) OmniRadialGraphUnpackVaryings(input)
#endif

#if defined(OMNI_RADIAL_DECAL_MESH_FRAGMENT_DEPTH)
struct OmniRadialDecalMeshDepthVaryings
{
    float4 depthPositionOS : OMNI_RADIAL_DEPTH_POSITION;
    PackedVaryings packed;
};

PackedVaryings OmniRadialDecalMeshVert(Attributes inputMesh);

OmniRadialDecalMeshDepthVaryings Vert(Attributes inputMesh)
{
    _OmniRadialGraphDepthPositionOS = float4(0.0f, 0.0f, 0.0f, 0.0f);
    OmniRadialDecalMeshDepthVaryings output;
    output.packed = OmniRadialDecalMeshVert(inputMesh);
    output.depthPositionOS = _OmniRadialGraphDepthPositionOS;
    return output;
}

float OmniRadialDecalMeshFragmentDepth(OmniRadialDecalMeshDepthVaryings input)
{
    UNITY_SETUP_INSTANCE_ID(input.packed);
    precise float depth = OmniRadialResolveFragmentDepth(
        input.depthPositionOS, input.packed.positionCS.z);
    if (OmniRadialUsesAnyTransform())
    {
        if (_OmniDecalMeshProjection > 0.5f)
        {
#if UNITY_REVERSED_Z
            depth = saturate(depth + 2.0e-2f);
#else
            depth = saturate(depth - 2.0e-2f);
#endif
        }
        else if (_DecalMeshBiasType < 0.5f && _DecalMeshDepthBias != 0.0f)
        {
            // ShaderPassDecal の MeshDecalsPositionZBias と同符号の深度バイアスを画素深度へ反映します。
            float ndcBias = _DecalMeshDepthBias * input.packed.positionCS.w;
#if UNITY_REVERSED_Z
            depth = saturate(depth - ndcBias);
#else
            depth = saturate(depth + ndcBias);
#endif
        }
    }
    return depth;
}

void OmniRadialDecalMeshFrag(
    PackedVaryings packedInput,
#if SHADERPASS == SHADERPASS_DBUFFER_MESH
    OUTPUT_DBUFFER(outDBuffer)
#elif SHADERPASS == SHADERPASS_DECAL_SCREEN_SPACE_MESH
    out half4 outColor : SV_Target0
#elif SHADERPASS == SHADERPASS_DECAL_GBUFFER_MESH
    out GBufferFragOutput fragmentOutput
#elif SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_MESH
    out half4 outEmissive : SV_Target0
#endif
);

void Frag(
    OmniRadialDecalMeshDepthVaryings input,
#if SHADERPASS == SHADERPASS_DBUFFER_MESH
    OUTPUT_DBUFFER(outDBuffer),
#elif SHADERPASS == SHADERPASS_DECAL_SCREEN_SPACE_MESH
    out half4 outColor : SV_Target0,
#elif SHADERPASS == SHADERPASS_DECAL_GBUFFER_MESH
    out GBufferFragOutput fragmentOutput,
#elif SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_MESH
    out half4 outEmissive : SV_Target0,
#endif
    out float outputDepth : SV_Depth)
{
    OmniRadialDecalMeshFrag(
        input.packed,
#if SHADERPASS == SHADERPASS_DBUFFER_MESH
#if defined(_DBUFFER_MRT3)
        outDBuffer0, outDBuffer1, outDBuffer2
#elif defined(_DBUFFER_MRT2)
        outDBuffer0, outDBuffer1
#else
        outDBuffer0
#endif
#elif SHADERPASS == SHADERPASS_DECAL_SCREEN_SPACE_MESH
        outColor
#elif SHADERPASS == SHADERPASS_DECAL_GBUFFER_MESH
        fragmentOutput
#elif SHADERPASS == SHADERPASS_FORWARD_EMISSIVE_MESH
        outEmissive
#endif
    );
    outputDepth = OmniRadialDecalMeshFragmentDepth(input);
}

#define Vert OmniRadialDecalMeshVert
#define Frag OmniRadialDecalMeshFrag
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
#if (defined(SHADERGRAPH_SAMPLE_SCENE_DEPTH) && defined(REQUIRE_DEPTH_TEXTURE) && \
    !defined(OMNI_RADIAL_DECAL_PROJECTOR) && \
    (!defined(OMNI_RADIAL_HOOKS_DISABLED) || defined(OMNI_RADIAL_FULLSCREEN))) || defined(OMNI_RADIAL_FULLSCREEN)
// URP の Fetch Scene Depth はタイルの深度を直接読むため、メッシュの入力アタッチメント
// variant では従来の深度パラメーターを維持します。
#if defined(OMNI_RADIAL_FULLSCREEN) || (!defined(_DEPTH_AS_INPUT_ATTACHMENT) && !defined(_DEPTH_AS_INPUT_ATTACHMENT_MSAA))
    #define OMNI_RADIAL_GRAPH_PHYSICAL_SCENE_DEPTH 1
#endif

float4 OmniRadialGraphZBufferParams()
{
#if defined(OMNI_RADIAL_GRAPH_PHYSICAL_SCENE_DEPTH)
    if (OmniRadialCameraStateValue().x > 0.5f && unity_OrthoParams.w <= 0.5f && _RadialGlobal_LogicalNearClip > 0.0f)
        return OmniRadialPhysicalZBufferParams(_RadialGlobal_LogicalNearClip, _RadialGlobal_LogicalFarClip);
#endif
    return _ZBufferParams;
}

// Eye の写像後の位置(Camera 相対)。表示 Eye(state.z > 0.5)は原点なので 0。
// 原点のときは写像を呼ばない。長さ 0 の向き(normalize)は関数の中の分岐で避けているが、定数 0 を渡すと
// コンパイラーが畳み込みの途中でその割り算を見て「0 での割り算」の警告を出す(SolarMotionBlur の Graph、2026-11-12)。
float3 OmniRadialGraphEyeMappedRelative(float4 state, float4 curve, float4 eye)
{
    if (state.z > 0.5f)
        return float3(0.0f, 0.0f, 0.0f);
    if (state.z < -0.5f)
        return RadialSampleRelativeExponent(eye.xyz, eye.w, OMNI_RADIAL_MODE_IDENTITY, 0).mappedRelative;
    return RadialSampleRelativeExponent(eye.xyz, eye.w, curve.y, curve.w).mappedRelative;
}
#endif

#if defined(SHADERGRAPH_SAMPLE_SCENE_DEPTH) && defined(REQUIRE_DEPTH_TEXTURE) && \
    !defined(OMNI_RADIAL_DECAL_PROJECTOR) && \
    (!defined(OMNI_RADIAL_HOOKS_DISABLED) || defined(OMNI_RADIAL_FULLSCREEN))
float3 OmniRadialGraphPhysicalCameraRelative(float3 mappedCameraRelative)
{
    float4 state = OmniRadialCameraStateValue();
    float4 curve = OmniRadialCameraCurveValue();
    float4 eye = OmniRadialCameraEyeRelativeValue();
    float3 eyeMapped = OmniRadialGraphEyeMappedRelative(state, curve, eye);

    float3 mantissa;
    float exponent;
    RadialUnmapRelativeExponent(
        mappedCameraRelative + eyeMapped, curve.y, curve.w,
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

// Call with the camera projection that produced the sampled depth. A clear pixel has no surface.
bool OmniRadialTryResolveGraphPhysicalScenePosition(float2 uv, float rawDepth, out float3 physicalCameraRelative)
{
    physicalCameraRelative = 0.0f;
    if (OmniRadialCameraStateValue().x <= 0.5f || unity_OrthoParams.w > 0.5f)
        return false;
#if UNITY_REVERSED_Z
    if (rawDepth <= 0.0f)
#else
    if (rawDepth >= 1.0f)
#endif
        return false;

    float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(uv, OmniRadialSplitProjectionEnabled() ? OmniRadialNdcFromRawDepth(rawDepth) : rawDepth),
        rawDepth, OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    float3 mappedCameraRelative =
        OmniRadialCameraViewRow0Value().xyz * mappedView.x +
        OmniRadialCameraViewRow1Value().xyz * mappedView.y +
        OmniRadialCameraViewRow2Value().xyz * mappedView.z;
    physicalCameraRelative = OmniRadialGraphPhysicalCameraRelative(mappedCameraRelative);
    return true;
}

float OmniRadialGraphPhysicalSceneDepth(float2 uv)
{
    float rawDepth = shadergraph_LWSampleSceneDepth(uv);
    float3 physicalCameraRelative;
    // A clear pixel stays at the far end of the physical depth range.
    if (!OmniRadialTryResolveGraphPhysicalScenePosition(uv, rawDepth, physicalCameraRelative))
        return rawDepth;
    float physicalEyeDepth = max(
        -dot(OmniRadialCameraViewRow2Value().xyz, physicalCameraRelative), 1.0e-4f);
    return OmniRadialEncodePhysicalRawDepth(physicalEyeDepth, OmniRadialGraphZBufferParams());
}

// Preserve the source shader's unprojection contract: an empty sample yields
// the authored far plane, while a visible surface yields its physical eye depth.
float4 _OmniRadialCamera_AuthoredClipRange;
float OmniRadialGraphProjectionSceneDepth(float2 uv)
{
    float rawDepth = shadergraph_LWSampleSceneDepth(uv);
    if (OmniRadialCameraStateValue().x <= 0.5f || unity_OrthoParams.w > 0.5f)
        return rawDepth;

    float2 authoredClip = _OmniRadialCamera_AuthoredClipRange.xy;
    if (authoredClip.y <= authoredClip.x || authoredClip.x <= 0.0f)
        return rawDepth;

    float eyeDepth = authoredClip.y;
    float3 relative;
    if (OmniRadialTryResolveGraphPhysicalScenePosition(uv, rawDepth, relative))
    {
        float physicalEyeDepth = -dot(OmniRadialCameraViewRow2Value().xyz, relative);
        if (physicalEyeDepth >= authoredClip.x && physicalEyeDepth <= authoredClip.y)
            eyeDepth = physicalEyeDepth;
    }

    float4 ray = mul(UNITY_MATRIX_I_P, ComputeClipSpacePosition(uv, UNITY_NEAR_CLIP_VALUE));
    float4 clip = mul(UNITY_MATRIX_P, float4(ray.xyz * (-eyeDepth / ray.z), 1.0f));
    return clip.z / clip.w;
}

#undef SHADERGRAPH_SAMPLE_SCENE_DEPTH
#define SHADERGRAPH_SAMPLE_SCENE_DEPTH(uv) OmniRadialGraphPhysicalSceneDepth(uv)
// このincludeより後に展開されるCustom FunctionのHLSL（SampleSceneDepthを直接呼ぶもの）にも同じ規約を渡します。
#define SampleSceneDepth(uv) OmniRadialGraphPhysicalSceneDepth(uv)
#endif

// Fullscreen effects with depth writes disabled use the distance fraction authored for the original Camera.
// The input node samples against the logical Far; the Camera's render projection can use a third Far value.
void RadialFullscreenLinearSceneDepth_float(float NormalizedDepth, out float Out)
{
    Out = NormalizedDepth;
#if defined(OMNI_RADIAL_FULLSCREEN) && defined(REQUIRE_DEPTH_TEXTURE)
    float authoredFar = _OmniRadialCamera_AuthoredClipRange.y;
    float logicalFar = _RadialGlobal_LogicalFarClip;
    if (OmniRadialCameraStateValue().x > 0.5f && unity_OrthoParams.w <= 0.5f &&
        _RadialGlobal_LogicalNearClip > 0.0f && logicalFar > _RadialGlobal_LogicalNearClip && authoredFar > 0.0f)
        Out = saturate((NormalizedDepth * logicalFar) / authoredFar);
#endif
}

void RadialFullscreenLinearSceneDepth_half(half NormalizedDepth, out half Out)
{
    float depth;
    RadialFullscreenLinearSceneDepth_float(NormalizedDepth, depth);
    Out = (half)depth;
}

void RadialFullscreenWorldPosition_float(
    float3 OriginalPosition, float4 ScreenUv, float4 ViewRay, float AbsoluteWorld, out float3 Out)
{
    Out = OriginalPosition;
#if defined(OMNI_RADIAL_FULLSCREEN) && defined(SHADERGRAPH_SAMPLE_SCENE_DEPTH) && defined(REQUIRE_DEPTH_TEXTURE)
    float authoredFar = _OmniRadialCamera_AuthoredClipRange.y;
    if (OmniRadialCameraStateValue().x <= 0.5f || unity_OrthoParams.w > 0.5f || authoredFar <= 0.0f ||
        shadergraph_LWSampleSceneDepth(ScreenUv.xy) != UNITY_RAW_FAR_CLIP_VALUE)
        return;

    // 背景に面が無いときは、標準の Fullscreen と同じく保存済みの Camera Far 上の位置を返します。
    // 深度バッファと Scene Depth ノードの論理遠端、実際に深度を書いた面の位置はそのままです。
    float3 viewDirection = normalize(ViewRay.xyz);
    float viewDepth = dot(viewDirection, -UNITY_MATRIX_V[2].xyz);
    // URP が渡す視線は面から Eye を向くことがあり、標準テンプレートと同じ符号で割ります。
    if (abs(viewDepth) <= 1.0e-6f)
        return;
    float3 position = viewDirection * (authoredFar / viewDepth) + GetCameraPositionWS();
    Out = AbsoluteWorld > 0.5f ? GetAbsolutePositionWS(position) : position;
#endif
}

void RadialFullscreenWorldPosition_half(
    half3 OriginalPosition, half4 ScreenUv, half4 ViewRay, half AbsoluteWorld, out half3 Out)
{
    float3 position;
    RadialFullscreenWorldPosition_float(OriginalPosition, ScreenUv, ViewRay, AbsoluteWorld, position);
    Out = (half3)position;
}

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
    float3 eyeMapped = OmniRadialGraphEyeMappedRelative(state, curve, eye);

    float3 mantissa = physicalCameraRelative;
    float exponent = 0.0f;
    // 表示Eyeの写像はP-Eを直接写すので、Eyeを足す必要はありません（物理への戻しと同じ規則）。
    if (state.z <= 0.5f)
        RadialAddExponentVectors(physicalCameraRelative, 0.0f, eye.xyz, eye.w, mantissa, exponent);
    RadialMapSample sample = RadialSampleRelativeExponent(mantissa, exponent, curve.y, curve.w);
    return sample.mappedRelative - eyeMapped;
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
        // Graph が書く Raw は、差し替えた _ZBufferParams(物理の基準)で作られます。深度バッファへは Camera の値で書き戻します。
        : LinearEyeDepth(Depth, OmniRadialGraphZBufferParams());
    // この画素の視線の、カメラ空間の向き（far の面の点）。
    float4 farViewH = mul(UNITY_MATRIX_I_P, ComputeClipSpacePosition(ScreenPosition.xy, UNITY_RAW_FAR_CLIP_VALUE));
    float3 farView = farViewH.xyz / farViewH.w;
    float3 physicalView = farView * (max(physicalEyeDepth, 1.0e-4f) / max(-farView.z, 1.0e-6f));
    float3 physicalCameraRelative =
        OmniRadialCameraViewRow0Value().xyz * physicalView.x +
        OmniRadialCameraViewRow1Value().xyz * physicalView.y +
        OmniRadialCameraViewRow2Value().xyz * physicalView.z;
    float3 mappedCameraRelative = OmniRadialGraphMappedCameraRelative(physicalCameraRelative);
    float3 mappedView = float3(dot(OmniRadialCameraViewRow0Value().xyz, mappedCameraRelative),
        dot(OmniRadialCameraViewRow1Value().xyz, mappedCameraRelative),
        min(dot(OmniRadialCameraViewRow2Value().xyz, mappedCameraRelative), -1.0e-4f));
    float4 mappedClip = mul(OmniRadialRasterProjection(UNITY_MATRIX_P), float4(mappedView, 1.0f));
    float rawDepth = OmniRadialProjectedRawDepth(mappedClip);
    if (OmniH2Active(_RadialGlobal_LinearDepthRange))
        rawDepth = OmniH2EncodeEye(physicalEyeDepth,0,_RadialGlobal_LinearDepthRange);
    else if (_RadialGlobal_LinearDepthRange.w > 0.0f)
        rawDepth = OmniRadialEncodeLinearEyeDepth(-mappedView.z, _RadialGlobal_LinearDepthRange);
    // FullscreenCommon.hlsl encodes Eye and Linear01 using the Graph's physical ZBufferParams.
    // Supply the value that round-trips to the raster depth already used by scene geometry.
    float4 graphZBufferParams = OmniRadialGraphZBufferParams();
    Out = Mode < 0.5f ? LinearEyeDepth(rawDepth, graphZBufferParams)
        : Mode < 1.5f ? Linear01Depth(rawDepth, graphZBufferParams)
        : rawDepth;
#endif
}

void RadialFullscreenDepth_half(half4 ScreenPosition, half Depth, half Mode, out half Out)
{
    float result;
    RadialFullscreenDepth_float(ScreenPosition, Depth, Mode, result);
    Out = result;
}

void OmniRadialSetFragmentViewDirection(float3 LogicalViewDirection)
{
#if !defined(OMNI_RADIAL_HOOKS_DISABLED)
#if defined(OMNI_RADIAL_GRAPH_FRAGMENT_DEPTH)
    // 深度と同じ同次補間で得た面上の点から視線を求める。頂点で正規化した視線の補間は大きな面でずれる。
    if (_OmniRadialFragmentDepthPositionOS.w > 0.0f && OmniRadialUsesLogicalTransform() &&
        unity_OrthoParams.w < 0.5f && OmniRadialUseRigidAnchorValue() < 0.5f &&
        dot(OmniRadialEyeSample().mappedRelative, OmniRadialEyeSample().mappedRelative) <= 1.0e-12f)
        _OmniRadialGraphFragmentLogicalViewDirection =
            OmniRadialReconstructLogicalViewDirection(_OmniRadialFragmentDepthPositionOS);
    else
#endif
        _OmniRadialGraphFragmentLogicalViewDirection = LogicalViewDirection;
    _OmniRadialGraphFragmentLogicalViewDirectionValid = 1.0f;
#endif
}

// ShaderGraphのCustomInterpolatorノードから呼び出されます。Emissionを恒等通過
// させながら、PBR初期化より前にfragment invocation固有のLogical視線を保存します。
// static値は頂点間・pixel間で共有されず、同一fragment invocationだけで有効です。
void RadialPreserveEmission_float(
    float3 LogicalViewDirection,
    float3 OriginalEmission,
    out float3 Out)
{
    OmniRadialSetFragmentViewDirection(LogicalViewDirection);
    Out = OriginalEmission;
}

void RadialPreserveEmission_half(
    half3 LogicalViewDirection,
    half3 OriginalEmission,
    out half3 Out)
{
    OmniRadialSetFragmentViewDirection(LogicalViewDirection);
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

#if defined(OMNI_RADIAL_GRAPH_PHYSICAL_SCENE_DEPTH)
// これより後の Scene Depth ノードと Custom Function が物理の基準で深度を読めるようにします。
// SampleSceneDepth の置き換えが物理の基準で書いた深度を、LinearEyeDepth(raw, _ZBufferParams) が物理の距離として読めるように。
// 変換器は Custom Function の HLSL をこのファイルの後で読み込ませます(OmniShaderGraphInjector の包む複製)。
#define _ZBufferParams OmniRadialGraphZBufferParams()
#endif

#endif // OMNI_RADIAL_WARP_NODE_INCLUDED
