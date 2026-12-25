// 対数用の VFX の写しに足す、公開の Custom HLSL ブロックの本体です。写しの出力ごとに 1 つ置きます。
// VFX Graph はこのファイルを VFXCommon.hlsl の直後に読み込みます。ここで投影、深度、Soft Particle をマクロで差し替えます。
// デカールの出力は OmniVfxCopyBlockDecal.hlsl を使います。
// 頼っているのは VFX Graph のひな型の関数名と呼ぶ順番です。Unity の版ごとに、描画のパスの数と絵を確かめます。
#ifndef OMNI_VFX_COPY_BLOCK_INCLUDED
#define OMNI_VFX_COPY_BLOCK_INCLUDED
#ifndef OMNI_RADIAL_SHADERGRAPH_PROPERTIES
#define OMNI_RADIAL_SHADERGRAPH_PROPERTIES 1
// 写しには材質の項目を足せないので、既定値（Radial の変換なし）を定数で置きます。値は OmniVfxCopyBlockContractTests が固定します。
static const float _RadialGlobal_Mode = 0.0;
static const float _RadialGlobal_Log2ViewScale = 0.0;
static const float4 _RadialGlobal_EyeRelative = float4(0,0,0,0);
static const float _RadialGlobal_EyeRelativeExponent = 0.0;
static const float4 _RadialGlobal_ViewRow0 = float4(1,0,0,0);
static const float4 _RadialGlobal_ViewRow1 = float4(0,1,0,0);
static const float4 _RadialGlobal_ViewRow2 = float4(0,0,1,0);
static const float _RadialGlobal_UseRadialTransform = -1.0;
static const float4 _RadialGlobal_RadialTransformRelative = float4(0,0,0,0);
static const float4 _RadialGlobal_RadialTransformExponents = float4(0,0,0,0);
static const float4 _RadialGlobal_RadialTransformBasisRow0 = float4(1,0,0,0);
static const float4 _RadialGlobal_RadialTransformBasisRow1 = float4(0,1,0,0);
static const float4 _RadialGlobal_RadialTransformBasisRow2 = float4(0,0,1,0);
static const float4 _RadialGlobal_RadialTransformNormalRow0 = float4(1,0,0,0);
static const float4 _RadialGlobal_RadialTransformNormalRow1 = float4(0,1,0,0);
static const float4 _RadialGlobal_RadialTransformNormalRow2 = float4(0,0,1,0);
static const float4 _RadialGlobal_FacePlaneEyeObjectHigh = float4(0,0,0,0);
static const float4 _RadialGlobal_FacePlaneEyeObjectLow = float4(0,0,0,0);
static const float4 _RadialGlobal_PreviousRadialTransformRelative = float4(0,0,0,0);
static const float4 _RadialGlobal_PreviousRadialTransformExponents = float4(0,0,0,0);
static const float4 _RadialGlobal_PreviousRadialTransformBasisRow0 = float4(1,0,0,0);
static const float4 _RadialGlobal_PreviousRadialTransformBasisRow1 = float4(0,1,0,0);
static const float4 _RadialGlobal_PreviousRadialTransformBasisRow2 = float4(0,0,1,0);
static const float _RadialGlobal_UseRigidAnchor = 0.0;
#endif
#include "RadialVfxInject.hlsl"
#if defined(HAVE_VFX_MODIFICATION)
// 画素では、Graph の Screen Position.w(粒子までの距離)を物理のまま使うので、頂点側だけ差し替える。
#if !defined(SHADER_STAGE_FRAGMENT)
#define TransformWorldToHClip(positionWS) OmniVfxGraphWorldToClip(positionWS)
#endif

// 動きの情報。URP の MotionVectorPass.hlsl は、今と前の位置を「mul(行列, 位置)」と直に書いて投影する。
// 行列の名前を「0 の掛け算を閉じて、下の関数を呼ぶ」形に替え、同じ位置を対数の投影へ回す。
// mul を増やす書き方は、シェーダーのコンパイラーが呼び先を決められず使えない。
#if defined(SHADERPASS_MOTION_VECTORS) && SHADERPASS == SHADERPASS_MOTION_VECTORS && !defined(SHADER_STAGE_FRAGMENT)
bool OmniVfxCopyMotionMapped()
{
    return OmniVfxUsesPresentationWarp() || OmniVfxAnchorSlot() >= 0;
}
float4 OmniVfxCopyCurrentClip(int unused, float4 positionWS)
{
    if (!OmniVfxCopyMotionMapped()) return mul(_NonJitteredViewProjMatrix, positionWS);
#if VFX_LOCAL_SPACE
    float4 clip = OmniVfxTransformPositionVFXToNonJitteredClip(mul(VFXGetWorldToObjectMatrix(), positionWS).xyz);
#else
    float4 clip = OmniVfxTransformPositionVFXToNonJitteredClip(positionWS.xyz);
#endif
#if defined(VFX_FEATURE_MOTION_VECTORS_VERTS)
    // この道では、VFX Graph が前の位置を W で割った後の値(W = 1)で渡す。補間をそろえるため、今の位置も割る。
    if (clip.w > 0.0f) clip /= clip.w;
#endif
    return clip;
}
float4 OmniVfxCopyPreviousClip(int unused, float4 previousPositionWS)
{
    if (!OmniVfxCopyMotionMapped()) return mul(_PrevViewProjMatrix, previousPositionWS);
#if VFX_LOCAL_SPACE
    return OmniVfxTransformPositionVFXToPreviousClip(mul(UNITY_PREV_MATRIX_I_M, previousPositionWS).xyz);
#else
    return OmniVfxTransformPositionVFXToPreviousClip(previousPositionWS.xyz);
#endif
}
#undef _NonJitteredViewProjMatrix
#undef _PrevViewProjMatrix
#define _NonJitteredViewProjMatrix (float4x4)0, (float4)0) + OmniVfxCopyCurrentClip(0
#define _PrevViewProjMatrix (float4x4)0, (float4)0) + OmniVfxCopyPreviousClip(0
#endif
#endif

// 画素ごとの深度。頂点の W を物理の奥行きへ直し、画素で深度に直して書きます。
#if defined(VFX_VARYING_PS_INPUTS) && defined(VFX_VARYING_POSCS) && !defined(HAVE_VFX_MODIFICATION) && !defined(OMNI_RADIAL_VFX_DECAL_OUTPUT)
// 深度を物理の奥行きから作れるカメラか(今の方法の OmniVfxPhysicalDepthVarying と同じ条件)。
bool OmniVfxCopyDepthActive()
{
    return OmniVfxUsesPresentationWarp() && unity_OrthoParams.w <= 0.5f &&
        UNITY_MATRIX_P[3].w == 0.0f && !OmniRadialCameraEyeOffCenter();
}
// 頂点の W を物理の奥行きへ直す。クリップ成分全体を同じ正の比で変えるので、描く位置と z/w は変わらない。
float4 OmniVfxCopyPhysicalW(float4 clip, float3 physicalRelative)
{
    float physicalW = dot(UNITY_MATRIX_P[3].xyz, OmniRadialCameraRelativeToView(physicalRelative));
    float ratio = clip.w != 0.0f ? physicalW / clip.w : 0.0f;
    float4 corrected = clip * ratio;
    return ratio > 0.0f && all(isfinite(corrected)) && corrected.w != 0.0f ? corrected : clip;
}
float3 OmniVfxCopyWorldRelative(float3 positionWS)
{
    float3 delta; float exponent;
    OmniVfxWorldToPhysicalCameraRelativeExponent(positionWS, delta, exponent);
    return delta * exp2(clamp(exponent, -80.0f, 80.0f));
}
float4 OmniVfxCopyVfxToClip(float3 p)
{
    float4 clip = OmniVfxTransformPositionVFXToClip(p);
    if (!OmniVfxCopyDepthActive()) return clip;
    int slot = OmniVfxAnchorSlot();
    if (slot >= 0)
        return OmniVfxAnchorDrawable(slot)
            ? OmniVfxCopyPhysicalW(clip, OmniVfxAnchoredToPhysicalCameraRelative(slot, OmniVfxPositionToObject(p))) : clip;
    return OmniVfxCopyPhysicalW(clip, OmniVfxCopyWorldRelative(TransformPositionVFXToWorld(p)));
}
float4 OmniVfxCopyWorldToClip(float3 p)
{
    float4 clip = OmniVfxTransformPositionWorldToClip(p);
    return OmniVfxCopyDepthActive() ? OmniVfxCopyPhysicalW(clip, OmniVfxCopyWorldRelative(p)) : clip;
}
#undef TransformPositionVFXToClip
#define TransformPositionVFXToClip(positionVFX) OmniVfxCopyVfxToClip(positionVFX)
#undef VFXTransformPositionWorldToClip
#define VFXTransformPositionWorldToClip(positionWS) OmniVfxCopyWorldToClip(positionWS)

// 画素の位置と物理の奥行きから、面の上の点を戻し、その点の深度を求める。
float OmniVfxCopyDepth(float4 pos)
{
    if (!OmniVfxCopyDepthActive() || !(pos.w > 0.0f)) return pos.z;
    if (OmniH2Active(_RadialGlobal_LinearDepthRange)) return OmniH2EncodeEye(pos.w, 0, _RadialGlobal_LinearDepthRange);
    // Scene View など、H2 を使わないカメラ。今の方法と同じく、写像後の位置から深度を作る。
    float4 clip = ComputeClipSpacePosition(pos.xy * _ScreenSize.zw, 0.5f);
    float3 view = OmniRadialReconstructPerspectiveView(UNITY_MATRIX_I_P, clip, pos.w);
    precise float3 relative = OmniRadialCameraViewRow0Value().xyz * view.x +
        OmniRadialCameraViewRow1Value().xyz * view.y + OmniRadialCameraViewRow2Value().xyz * view.z;
    float magnitude = max(abs(relative.x), max(abs(relative.y), abs(relative.z)));
    if (!(magnitude > 0.0f) || !isfinite(magnitude)) return pos.z;
    float4 curve = OmniRadialCameraCurveValue();
    precise float3 mapped = RadialMapRelativeExponent(relative / magnitude, log2(magnitude), curve.y, curve.w);
    return OmniVfxEncodeMappedDepth(mapped, pos.z);
}

// Soft Particle の関数はこのファイルより先に読み込まれるので、呼ぶ側の名前を替える。
// 今の方法と同じ計算になるよう、W を写像後の奥行きへ戻してから使う。
float4 OmniVfxCopyFragmentColor(VFX_VARYING_PS_INPUTS i)
{
    float4 color = VFXGetParticleColor(i);
#if USE_SOFT_PARTICLE && defined(VFX_VARYING_INVSOFTPARTICLEFADEDISTANCE)
    if (OmniVfxCopyDepthActive())
    {
        i.VFX_VARYING_POSCS.w = OmniRadialSplitProjectionEnabled()
            ? OmniRadialDecodePerspectiveEyeDepth(i.VFX_VARYING_POSCS.z, OmniRadialMappedProjectionDepthRow())
            : LinearEyeDepth(i.VFX_VARYING_POSCS.z, _ZBufferParams);
        float sceneZ = VFXLinearEyeDepth(VFXSampleDepth(i.VFX_VARYING_POSCS));
        float fade = saturate(i.VFX_VARYING_INVSOFTPARTICLEFADEDISTANCE * (sceneZ - i.VFX_VARYING_POSCS.w));
        fade = fade * fade * (3.0 - (2.0 * fade));
#if VFX_BLENDMODE_PREMULTIPLY
        color *= fade;
#else
        color.a *= fade;
#endif
    }
    else
#endif
    {
        color = VFXApplySoftParticleFade(i, color);
    }
    return color;
}
#define VFXGetFragmentColor(i) OmniVfxCopyFragmentColor(i)

// 出力の引数か項目があればそちらが使われ、無いパスではこの使われない変数に入る。
static float omniDepth;
#if defined(URP_WORKFLOW_MODE_METALLIC) || defined(URP_WORKFLOW_MODE_SPECULAR)
#define OMNI_VFX_COPY_LIT 1
#endif

#if !defined(VFX_PASSDEPTH) && !defined(OMNI_VFX_COPY_LIT)
// 照明なしの描画: 出力の入れ物を、深度つきのものへ置き換える。
struct OmniVfxCopyOutput
{
    float4 color : SV_Target0;
#if VFX_FEATURE_MOTION_VECTORS_FORWARD
    float4 outMotionVector : SV_Target1;
#elif VFX_WRITE_RENDERING_LAYERS
    uint outRenderingLayers : SV_Target1;
#endif
    float omniDepth : SV_Depth;
};
#define ps_output OmniVfxCopyOutput
#define VFXApplyFog(color, i) VFXApplyFog(color, i); o.omniDepth = OmniVfxCopyDepth(i.VFX_VARYING_POSCS)
#elif !defined(VFX_PASSDEPTH) || VFX_PASSDEPTH != VFX_PASSDEPTH_SHADOW
#if defined(OMNI_VFX_COPY_LIT)
// 後で読み込まれる構造体の SV_Target を書き換えないよう、先に読み込んでおく。
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"
#endif
#if defined(VFX_PASSDEPTH)
#define VFXTransformPSInputs(i) VFXTransformPSInputs(i); omniDepth = OmniVfxCopyDepth(i.VFX_VARYING_POSCS); i.VFX_VARYING_POSCS.z = omniDepth
#else
#define VFXTransformPSInputs(i) VFXTransformPSInputs(i); omniDepth = OmniVfxCopyDepth(i.VFX_VARYING_POSCS)
#endif
#if defined(OMNI_VFX_COPY_LIT) && defined(VFX_PASSDEPTH) && VFX_PASSDEPTH == VFX_PASSDEPTH_ACTUAL && !defined(WRITE_NORMAL_BUFFER)
// 照明つきの深度だけのパスには色の出力がないので、描画レイヤーの欄を借りる。
#if !defined(_WRITE_RENDERING_LAYERS)
#define _WRITE_RENDERING_LAYERS 1
#endif
#define SV_Target1 SV_Target1, out float omniDepth : SV_Depth
#else
#define SV_Target0 SV_Target0, out float omniDepth : SV_Depth
#endif
#endif
#endif

// VFX Graph がブロックとして呼ぶ入口。粒子の値は変えません。このファイルを読み込ませるために置きます。
void OmniRadialVfx(inout VFXAttributes attributes)
{
}
#endif
