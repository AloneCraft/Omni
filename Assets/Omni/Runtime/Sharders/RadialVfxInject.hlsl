// VFX Graphが生成したpresentation shaderをOmniのcamera-relative Radial写像へ接続します。
// Init/Update等のsimulation computeには注入せず、render/output-update/sort段階だけで使用します。
//
// 空間の約束（メッシュの Radial Lit と同じ）:
// - ラスタ（clip・view・前フレームの clip）は写像後のカメラ相対の位置で描きます。
// - TransformPositionVFXToWorld は照明用の物理 world 位置（URP が期待する絶対 world）を返します。VFX は
//   この値を VFX_VARYING_POSWS に入れ、URP の VFXLit.hlsl が照明・影座標・追加ライト・APV・反射に使うためです。
//   写像後の位置をここで返すと、照明が写像のずれと _WorldSpaceCameraPos 分の原点のずれを含む位置で計算されていました。
// - world 位置を受け取る VFXTransformPositionWorldToClip / VFXTransformPositionWorldToCameraRelative は、
//   物理 world 位置を写像してラスタへ移します（球・立方体の出力、出力更新の compute）。
#ifndef OMNI_RADIAL_VFX_INJECT_INCLUDED
#define OMNI_RADIAL_VFX_INJECT_INCLUDED

#include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

bool OmniVfxUsesPresentationWarp()
{
#if defined(OMNI_RADIAL_VFX_DECAL_OUTPUT)
    // URP decal output renders a physical projector volume and reconstructs the
    // receiver position with worldToDecal. Warping only the volume vertices
    // invalidates that matrix contract. The LogicalTransform owner already
    // supplies the finite presentation transform for the complete projector.
    return false;
#endif
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_GEOMETRY))
        return false;
#if defined(VFX_PASSDEPTH) && defined(VFX_PASSDEPTH_SHADOW)
    if (VFX_PASSDEPTH == VFX_PASSDEPTH_SHADOW) return false;
#endif
#if defined(SHADERPASS)
    // Shadow/Metaはlight viewであり、Camera依存warpの対象外です。
    #if defined(SHADERPASS_SHADOWS)
        if (SHADERPASS == SHADERPASS_SHADOWS) return false;
    #endif
    #if defined(SHADERPASS_SHADOWCASTER)
        if (SHADERPASS == SHADERPASS_SHADOWCASTER) return false;
    #endif
    #if defined(SHADERPASS_META)
        if (SHADERPASS == SHADERPASS_META) return false;
    #endif
#endif
    return _OmniRadialCamera_State.x > 0.5f;
}

// (対象 − 写像の中心) を仮数・指数で受け取り、現在の camera packet で camera-relative の写像後の位置へ移します。
float3 OmniVfxRelativeToCameraRelative(float3 relativeMantissa, float relativeExponent)
{
    // shared cameraの自己中心Orbit残差も、通常Meshと同じく写像前に適用します。
    bool presentationEye = _OmniRadialCamera_State.z > 0.5f;
    bool fixedComparisonEye = _OmniRadialCamera_State.z < -0.5f;
    if (presentationEye)
    {
        float3 corrected;
        float correctedExponent;
        RadialAddExponentVectors(relativeMantissa, relativeExponent,
            -_OmniRadialCamera_EyeRelative.xyz, _OmniRadialCamera_EyeRelative.w,
            corrected, correctedExponent);
        relativeMantissa = corrected;
        relativeExponent = correctedExponent;
    }
    RadialMapSample objectSample = RadialSampleRelativeExponent(
        relativeMantissa,
        relativeExponent,
        _OmniRadialCamera_Curve.x,
        _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        _OmniRadialCamera_Curve.w);
    RadialMapSample eyeSample = RadialSampleRelativeExponent(
        presentationEye ? float3(0, 0, 0) : _OmniRadialCamera_EyeRelative.xyz,
        _OmniRadialCamera_EyeRelative.w,
        fixedComparisonEye ? 1.0f : _OmniRadialCamera_Curve.x,
        fixedComparisonEye ? OMNI_RADIAL_MODE_IDENTITY : _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        fixedComparisonEye ? 0.0f : _OmniRadialCamera_Curve.w);
    return objectSample.mappedRelative - eyeSample.mappedRelative;
}

float3 OmniVfxSharedWorldToCameraRelative(float3 positionWS)
{
    float3 relativeMantissa;
    float relativeExponent;
    RadialAddExponentVectors(
        _OmniRadialCamera_OriginRelative.xyz,
        _OmniRadialCamera_OriginRelative.w,
        positionWS,
        0.0f,
        relativeMantissa,
        relativeExponent);
    return OmniVfxRelativeToCameraRelative(relativeMantissa, relativeExponent);
}

// 原点から遠い Logical の VFX（RadialVfxAnchorTable.cs）。代理の Transform の world 位置が表の番号の印
// ((番号 + 1) × 間隔, OMNI_VFX_ANCHOR_TAG_Y, OMNI_VFX_ANCHOR_TAG_Z)（原点の近く）のとき、CPU がカメラごとに
// Logical 精度で求めた (対象 − 写像の中心) と基底を表から引いて描きます。値は C# 側の定数と同じです。
#define OMNI_VFX_ANCHOR_CAPACITY 32
#define OMNI_VFX_ANCHOR_STRIDE 13
#define OMNI_VFX_ANCHOR_TAG_SPACING (1.0f / 64.0f)
#define OMNI_VFX_ANCHOR_TAG_Y (-3.0f / 256.0f)
#define OMNI_VFX_ANCHOR_TAG_Z (7.0f / 1024.0f)
#define OMNI_VFX_ANCHOR_TAG_TOLERANCE (0.002f)
float4 _OmniVfxAnchors[OMNI_VFX_ANCHOR_CAPACITY * OMNI_VFX_ANCHOR_STRIDE];

int OmniVfxAnchorSlot()
{
    float4x4 objectToWorld = VFXGetObjectToWorldMatrix();
    float3 translation = float3(objectToWorld._m03, objectToWorld._m13, objectToWorld._m23);
    if (abs(translation.y - OMNI_VFX_ANCHOR_TAG_Y) > OMNI_VFX_ANCHOR_TAG_TOLERANCE ||
        abs(translation.z - OMNI_VFX_ANCHOR_TAG_Z) > OMNI_VFX_ANCHOR_TAG_TOLERANCE)
        return -1;
    float index = round(translation.x / OMNI_VFX_ANCHOR_TAG_SPACING) - 1.0f;
    if (index < 0.0f || index >= OMNI_VFX_ANCHOR_CAPACITY ||
        abs(translation.x - (index + 1.0f) * OMNI_VFX_ANCHOR_TAG_SPACING) > OMNI_VFX_ANCHOR_TAG_TOLERANCE)
        return -1;
    return (int)index;
}

float4 OmniVfxAnchorField(int slot, int field)
{
    return _OmniVfxAnchors[slot * OMNI_VFX_ANCHOR_STRIDE + field];
}

// 表が有効で、このパスが Radial の写像で描くとき。それ以外（Radial でないカメラ、影、表の無いカメラ）は描きません。
bool OmniVfxAnchorDrawable(int slot)
{
    return OmniVfxUsesPresentationWarp() && OmniVfxAnchorField(slot, 1).y > 0.5f;
}

// 描かない頂点: カメラの真後ろの遠方（全ての頂点が近接面の手前で切られる）。
float3 OmniVfxAnchorHiddenCameraRelative()
{
    return OmniRadialCameraViewRow2Value().xyz * 1.0e6f;
}

float4 OmniVfxAnchorHiddenClip()
{
    return float4(2.0f, 2.0f, 2.0f, 1.0f);
}

float3 OmniVfxAnchoredToCameraRelative(int slot, float3 positionOS)
{
    if (!OmniVfxAnchorDrawable(slot))
        return OmniVfxAnchorHiddenCameraRelative();
    float4 center = OmniVfxAnchorField(slot, 0);
    float4 info = OmniVfxAnchorField(slot, 1);
    float3 localMantissa = float3(
        dot(OmniVfxAnchorField(slot, 2).xyz, positionOS),
        dot(OmniVfxAnchorField(slot, 3).xyz, positionOS),
        dot(OmniVfxAnchorField(slot, 4).xyz, positionOS));
    float3 relativeMantissa;
    float relativeExponent;
    RadialAddExponentVectors(center.xyz, center.w, localMantissa, info.x, relativeMantissa, relativeExponent);
    return OmniVfxRelativeToCameraRelative(relativeMantissa, relativeExponent);
}

float3 OmniVfxPreviousWorldToCameraRelative(float3 previousPositionWS)
{
    float4 previousState = OmniRadialCameraPreviousStateValue();
    float4 previousCurve = OmniRadialCameraPreviousCurveValue();
    float4 previousEye = OmniRadialCameraPreviousEyeRelativeValue();
    float4 previousOrigin = OmniRadialCameraPreviousOriginRelativeValue();
    float3 relativeMantissa;
    float relativeExponent;
    RadialAddExponentVectors(
        previousOrigin.xyz,
        previousOrigin.w,
        previousPositionWS,
        0.0f,
        relativeMantissa,
        relativeExponent);

    bool presentationEye = previousState.z > 0.5f;
    bool fixedComparisonEye = previousState.z < -0.5f;
    if (presentationEye)
    {
        float3 shifted;
        float shiftedExponent;
        RadialAddExponentVectors(
            relativeMantissa,
            relativeExponent,
            -previousEye.xyz,
            previousEye.w,
            shifted,
            shiftedExponent);
        relativeMantissa = shifted;
        relativeExponent = shiftedExponent;
    }

    float3 mapped = RadialMapRelativeExponent(
        relativeMantissa,
        relativeExponent,
        previousCurve.x,
        previousCurve.y,
        previousCurve.z,
        previousCurve.w);
    if (presentationEye)
    {
        return mapped;
    }

    float3 mappedEye = RadialMapRelativeExponent(
        previousEye.xyz,
        previousEye.w,
        fixedComparisonEye ? 1.0f : previousCurve.x,
        fixedComparisonEye ? OMNI_RADIAL_MODE_IDENTITY : previousCurve.y,
        previousCurve.z,
        fixedComparisonEye ? 0.0f : previousCurve.w);
    return mapped - mappedEye;
}

float3 OmniVfxPreviousPreciseToCameraRelative(float3 previousPositionOS)
{
    float4 previousCenter = _RadialGlobal_PreviousRadialTransformRelative;
    float4 previousExponents = _RadialGlobal_PreviousRadialTransformExponents;
    float3 localMantissa = float3(
        dot(_RadialGlobal_PreviousRadialTransformBasisRow0.xyz, previousPositionOS),
        dot(_RadialGlobal_PreviousRadialTransformBasisRow1.xyz, previousPositionOS),
        dot(_RadialGlobal_PreviousRadialTransformBasisRow2.xyz, previousPositionOS));
    float3 relative;
    float exponent;
    RadialAddExponentVectors(
        previousCenter.xyz, previousExponents.x,
        localMantissa, previousExponents.y,
        relative, exponent);
    float4 previousCurve = OmniRadialCameraPreviousCurveValue();
    float4 previousEye = OmniRadialCameraPreviousEyeRelativeValue();
    float3 mapped = RadialMapRelativeExponent(
        relative, exponent,
        previousCurve.x, previousCurve.y, previousCurve.z, previousCurve.w);
    if (OmniRadialCameraPreviousStateValue().z > 0.5f)
        return mapped;
    bool fixedComparisonEye = OmniRadialCameraPreviousStateValue().z < -0.5f;
    float3 mappedEye = RadialMapRelativeExponent(
        previousEye.xyz, previousEye.w,
        fixedComparisonEye ? 1.0f : previousCurve.x,
        fixedComparisonEye ? OMNI_RADIAL_MODE_IDENTITY : previousCurve.y,
        previousCurve.z,
        fixedComparisonEye ? 0.0f : previousCurve.w);
    return mapped - mappedEye;
}

// 前の camera packet と表の前の値で、印の付いた VFX の前フレームの camera-relative 位置を求めます。
float3 OmniVfxAnchoredPreviousToCameraRelative(int slot, float3 previousPositionOS)
{
    float4 info = OmniVfxAnchorField(slot, 1);
    float3 localMantissa = float3(
        dot(OmniVfxAnchorField(slot, 9).xyz, previousPositionOS),
        dot(OmniVfxAnchorField(slot, 10).xyz, previousPositionOS),
        dot(OmniVfxAnchorField(slot, 11).xyz, previousPositionOS));
    float3 relative;
    float exponent;
    RadialAddExponentVectors(
        OmniVfxAnchorField(slot, 8).xyz, info.z,
        localMantissa, info.w,
        relative, exponent);
    float4 previousState = OmniRadialCameraPreviousStateValue();
    float4 previousCurve = OmniRadialCameraPreviousCurveValue();
    float4 previousEye = OmniRadialCameraPreviousEyeRelativeValue();
    bool presentationEye = previousState.z > 0.5f;
    bool fixedComparisonEye = previousState.z < -0.5f;
    if (presentationEye)
    {
        float3 shifted;
        float shiftedExponent;
        RadialAddExponentVectors(relative, exponent, -previousEye.xyz, previousEye.w, shifted, shiftedExponent);
        return RadialMapRelativeExponent(
            shifted, shiftedExponent, previousCurve.x, previousCurve.y, previousCurve.z, previousCurve.w);
    }
    float3 mapped = RadialMapRelativeExponent(
        relative, exponent, previousCurve.x, previousCurve.y, previousCurve.z, previousCurve.w);
    float3 mappedEye = RadialMapRelativeExponent(
        previousEye.xyz, previousEye.w,
        fixedComparisonEye ? 1.0f : previousCurve.x,
        fixedComparisonEye ? OMNI_RADIAL_MODE_IDENTITY : previousCurve.y,
        previousCurve.z,
        fixedComparisonEye ? 0.0f : previousCurve.w);
    return mapped - mappedEye;
}

float3 OmniVfxPreviousCameraRelativeToView(float3 cameraRelative)
{
    return float3(
        dot(OmniRadialCameraPreviousViewRow0Value().xyz, cameraRelative),
        dot(OmniRadialCameraPreviousViewRow1Value().xyz, cameraRelative),
        dot(OmniRadialCameraPreviousViewRow2Value().xyz, cameraRelative));
}

float3 OmniVfxPositionToObject(float3 positionVFX)
{
#if VFX_WORLD_SPACE
    return mul(VFXGetWorldToObjectMatrix(), float4(positionVFX, 1.0f)).xyz;
#else
    return positionVFX;
#endif
}

// ラスタ専用: 写像後のカメラ相対の位置（写像の無いパスでは native world）。
// 戻り値は1か所にまとめます（分岐の中の早い return は、FXC が「初期化されていない可能性」の警告を出すため）。
float3 OmniVfxTransformPositionVFXToMappedCameraRelative(float3 positionVFX)
{
    int anchorSlot = OmniVfxAnchorSlot();
    float3 result = TransformPositionVFXToWorld(positionVFX);
    if (anchorSlot >= 0)
    {
        result = OmniVfxAnchoredToCameraRelative(anchorSlot, OmniVfxPositionToObject(positionVFX));
    }
    else if (OmniVfxUsesPresentationWarp())
    {
        result = OmniRadialUsesPreciseLogicalTransform()
            ? OmniRadialObjectToCameraRelative(OmniVfxPositionToObject(positionVFX))
            : OmniVfxSharedWorldToCameraRelative(result);
    }
    return result;
}

// 印の付いた VFX の物理の「対象 − 視点」（写像しない）。表の (対象 − 写像の中心) から、
// camera packet の (視点 − 写像の中心) を引きます（自己中心・比較の目でも、視点 = 中心 + EyeRelative）。
float3 OmniVfxAnchoredToPhysicalCameraRelative(int slot, float3 positionOS)
{
    float4 center = OmniVfxAnchorField(slot, 0);
    float4 info = OmniVfxAnchorField(slot, 1);
    float3 localMantissa = float3(
        dot(OmniVfxAnchorField(slot, 2).xyz, positionOS),
        dot(OmniVfxAnchorField(slot, 3).xyz, positionOS),
        dot(OmniVfxAnchorField(slot, 4).xyz, positionOS));
    float3 relativeMantissa;
    float relativeExponent;
    RadialAddExponentVectors(center.xyz, center.w, localMantissa, info.x, relativeMantissa, relativeExponent);
    float3 differenceMantissa;
    float differenceExponent;
    RadialAddExponentVectors(relativeMantissa, relativeExponent,
        -_OmniRadialCamera_EyeRelative.xyz, _OmniRadialCamera_EyeRelative.w,
        differenceMantissa, differenceExponent);
    // 影の行列と同じく有限域へ clamp します（遠方の対象は光源の範囲外で、Inf を照明へ渡さない）。
    return differenceMantissa * exp2(clamp(differenceExponent, -80.0f, 80.0f));
}

// 照明用の物理 world 位置（URP が期待する絶対 world）。メッシュの Radial Lit が照明に使う
// TransformObjectToWorld と同じ意味です。印の付いた VFX は Unity の Transform が番号の印なので、
// 表から求めた物理の「対象 − 視点」に native カメラの位置を足します（安全域外では native カメラは原点の代理）。
float3 OmniVfxTransformPositionVFXToLightingWorld(float3 positionVFX)
{
    int anchorSlot = OmniVfxAnchorSlot();
    float3 result = TransformPositionVFXToWorld(positionVFX);
    if (anchorSlot >= 0)
    {
        result = (OmniVfxAnchorDrawable(anchorSlot)
            ? OmniVfxAnchoredToPhysicalCameraRelative(anchorSlot, OmniVfxPositionToObject(positionVFX))
            : OmniVfxAnchorHiddenCameraRelative()) + _WorldSpaceCameraPos.xyz;
    }
    return result;
}

float3 OmniVfxWorldToCameraRelative(float3 positionWS)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniVfxSharedWorldToCameraRelative(positionWS)
        : VFXTransformPositionWorldToCameraRelative(positionWS);
}

float4 OmniVfxTransformPositionVFXToClip(float3 positionVFX)
{
    int anchorSlot = OmniVfxAnchorSlot();
    bool mapped = anchorSlot >= 0 ? OmniVfxAnchorDrawable(anchorSlot) : OmniVfxUsesPresentationWarp();
    float4 result = anchorSlot >= 0 ? OmniVfxAnchorHiddenClip() : TransformPositionVFXToClip(positionVFX);
    if (mapped)
    {
        result = OmniRadialCameraRelativeToHClip(OmniVfxTransformPositionVFXToMappedCameraRelative(positionVFX));
    }
    return result;
}

float4 OmniVfxTransformPositionWorldToClip(float3 positionWS)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniRadialCameraRelativeToHClip(OmniVfxSharedWorldToCameraRelative(positionWS))
        : VFXTransformPositionWorldToClip(positionWS);
}

float3 OmniVfxTransformPositionVFXToView(float3 positionVFX)
{
    if (OmniVfxAnchorSlot() >= 0)
    {
        return OmniRadialCameraRelativeToView(OmniVfxTransformPositionVFXToMappedCameraRelative(positionVFX));
    }

    return OmniVfxUsesPresentationWarp()
        ? OmniRadialCameraRelativeToView(OmniVfxTransformPositionVFXToMappedCameraRelative(positionVFX))
        : TransformPositionVFXToView(positionVFX);
}

// VFX template が展開済みの現在／前 element position を渡します。simulationを二度進めず、
// camera packet と VFX previous object matrix を組み合わせて各 frame を別々に投影します。
float4 OmniVfxTransformPositionVFXToNonJitteredClip(float3 positionVFX)
{
    int anchorSlot = OmniVfxAnchorSlot();
    if (anchorSlot >= 0 && !OmniVfxAnchorDrawable(anchorSlot))
        return OmniVfxAnchorHiddenClip();
    if (anchorSlot < 0 && !OmniVfxUsesPresentationWarp())
        return TransformPositionVFXToNonJitteredClip(positionVFX);

    float3 current = OmniVfxTransformPositionVFXToMappedCameraRelative(positionVFX);
    return mul(_NonJitteredViewProjMatrix, float4(current, 0.0f));
}

float4 OmniVfxTransformPositionVFXToPreviousClip(float3 positionVFX)
{
    int anchorSlot = OmniVfxAnchorSlot();
    if (anchorSlot >= 0 && !OmniVfxAnchorDrawable(anchorSlot))
        return OmniVfxAnchorHiddenClip();
    if (anchorSlot < 0 && !OmniVfxUsesPresentationWarp())
        return TransformPositionVFXToPreviousClip(positionVFX);

    float4 current = OmniVfxTransformPositionVFXToNonJitteredClip(positionVFX);
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_VFX_MOTION_VECTORS) ||
        OmniRadialCameraPreviousStateValue().x <= 0.5f)
    {
        return current;
    }

    float3 previousCameraRelative;
    if (anchorSlot >= 0)
    {
        previousCameraRelative = OmniVfxAnchoredPreviousToCameraRelative(
            anchorSlot, OmniVfxPositionToObject(positionVFX));
    }
    else if (OmniRadialUsesPreciseLogicalTransform())
    {
        previousCameraRelative = OmniVfxPreviousPreciseToCameraRelative(
            OmniVfxPositionToObject(positionVFX));
    }
    else
    {
        float3 previousWorld = TransformPreviousVFXPositionToWorld(positionVFX);
        previousCameraRelative = OmniVfxPreviousWorldToCameraRelative(previousWorld);
    }
    return mul(_PrevViewProjMatrix, float4(previousCameraRelative, 0.0f));
}

// World 空間の距離ソートの位置（VFXParticleCommon の VFXFeedSortingKeys で、続けて GetCurrentViewPosition() が引かれます）。
// 写像するパスでは、写像後のカメラ相対の位置にカメラの位置を足して返し、引いた結果が写像後の「対象 − 視点」になるようにします。
float3 OmniVfxSortPositionRWS(float3 positionWS)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniVfxSharedWorldToCameraRelative(positionWS) + GetCurrentViewPosition()
        : GetCameraRelativePositionWS(positionWS);
}

// VFX の局所空間でのカメラの位置（カメラ正対の向き）。印の付いた VFX は、表の値（Logical の眼を基底の逆で写した位置）を使います。
float3 OmniVfxGetViewVFXPosition()
{
    int anchorSlot = OmniVfxAnchorSlot();
    if (anchorSlot >= 0 && OmniVfxAnchorDrawable(anchorSlot))
        return OmniVfxAnchorField(anchorSlot, 12).xyz;
    return GetViewVFXPosition();
}

// このincludeより後に展開されるVFX presentation templateだけを差し替えます。
// 照明の約束の目印（RadialVfxShaderPatcher と契約テストが確認します）。
#define OMNI_RADIAL_VFX_PHYSICAL_LIGHTING 1
#define TransformPositionVFXToWorld(positionVFX) OmniVfxTransformPositionVFXToLightingWorld(positionVFX)
#define TransformPositionVFXToView(positionVFX) OmniVfxTransformPositionVFXToView(positionVFX)
#define TransformPositionVFXToClip(positionVFX) OmniVfxTransformPositionVFXToClip(positionVFX)
#define TransformPositionVFXToNonJitteredClip(positionVFX) OmniVfxTransformPositionVFXToNonJitteredClip(positionVFX)
#define TransformPositionVFXToPreviousClip(positionVFX) OmniVfxTransformPositionVFXToPreviousClip(positionVFX)
#define VFXTransformPositionWorldToClip(positionWS) OmniVfxTransformPositionWorldToClip(positionWS)
#define VFXTransformPositionWorldToCameraRelative(positionWS) OmniVfxWorldToCameraRelative(positionWS)
#define GetViewVFXPosition() OmniVfxGetViewVFXPosition()

#endif // OMNI_RADIAL_VFX_INJECT_INCLUDED
