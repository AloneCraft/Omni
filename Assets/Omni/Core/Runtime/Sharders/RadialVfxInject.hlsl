// VFX Graphが生成したpresentation shaderをOmniのcamera-relative Radial写像へ接続します。
// Init/Update等のsimulation computeには注入せず、render/output-update/sort段階だけで使用します。
//
// 空間の約束（メッシュの Radial Lit と同じ）:
// - ラスタ（clip・view・前フレームの clip）は写像後のカメラ相対の位置で描きます。
// - Flipbook のフレーム間補間と重ねたカットアウトでは物理投影の W を使い、写像後の XY/W と Z/W を保ちます。
// - TransformPositionVFXToWorld は照明用の物理 world 位置（URP が期待する絶対 world）を返します。VFX は
//   この値を VFX_VARYING_POSWS に入れ、URP の VFXLit.hlsl が照明・影座標・追加ライト・APV・反射に使うためです。
//   写像後の位置をここで返すと、照明が写像のずれと _WorldSpaceCameraPos 分の原点のずれを含む位置で計算されていました。
// - world 位置を受け取る VFXTransformPositionWorldToClip / VFXTransformPositionWorldToCameraRelative は、
//   物理 world 位置を写像してラスタへ移します（球・立方体の出力、出力更新の compute）。
#ifndef OMNI_RADIAL_VFX_INJECT_INCLUDED
#define OMNI_RADIAL_VFX_INJECT_INCLUDED

#include "RadialInject.hlsl"

bool OmniVfxUsesPresentationWarp()
{
    // Decal 出力も写像します。URP の Decal は、シーン深度（Radial では写像後の空間）から受け面の位置を復元し、
    // worldToDecal（物理）で体積の内外を判定します。体積の頂点を写像して画面の範囲を受け面に合わせ、
    // 受け面の復元は下の OmniVfxDecalComputeWorldSpacePosition で物理へ戻します（メッシュの Decal と同じ約束）。
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_GEOMETRY))
        return false;
#if defined(VFX_PASSDEPTH) && defined(VFX_PASSDEPTH_SHADOW)
    #if VFX_PASSDEPTH == VFX_PASSDEPTH_SHADOW
    return false;
    #endif
#endif
#if defined(SHADERPASS)
    // URPのVFXはSHADERPASSを未定義の記号（SHADERPASS_SHADOWS等）として渡す場合があります。
    // HLSLの式へ展開せず、プリプロセッサで確定します。Shadow/Metaはcamera依存warpの対象外です。
    #if defined(SHADERPASS_SHADOWS)
        #if SHADERPASS == SHADERPASS_SHADOWS
        return false;
        #endif
    #endif
    #if defined(SHADERPASS_SHADOWCASTER)
        #if SHADERPASS == SHADERPASS_SHADOWCASTER
        return false;
        #endif
    #endif
    #if defined(SHADERPASS_META)
        #if SHADERPASS == SHADERPASS_META
        return false;
        #endif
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
// ((番号 + 1) × 間隔, OMNI_VFX_ANCHOR_TAG_Y, OMNI_VFX_ANCHOR_TAG_Z) をカメラごとの原点・倍率で復号し、CPU が
// Logical 精度で求めた (対象 − 写像の中心) と基底を表から引いて描きます。値は C# 側の定数と同じです。
#define OMNI_VFX_ANCHOR_CAPACITY 32
#define OMNI_VFX_ANCHOR_STRIDE 13
#define OMNI_VFX_ANCHOR_TAG_SPACING (1.0f / 64.0f)
#define OMNI_VFX_ANCHOR_TAG_Y (-3.0f / 256.0f)
#define OMNI_VFX_ANCHOR_TAG_Z (7.0f / 1024.0f)
#define OMNI_VFX_ANCHOR_TAG_TOLERANCE (0.002f)
float4 _OmniVfxAnchors[OMNI_VFX_ANCHOR_CAPACITY * OMNI_VFX_ANCHOR_STRIDE];
float4 _OmniVfxAnchorTagFrame;

int OmniVfxDecodeAnchorSlot(float3 translation)
{
    if (abs(translation.y - OMNI_VFX_ANCHOR_TAG_Y) > OMNI_VFX_ANCHOR_TAG_TOLERANCE ||
        abs(translation.z - OMNI_VFX_ANCHOR_TAG_Z) > OMNI_VFX_ANCHOR_TAG_TOLERANCE)
        return -1;
    float index = round(translation.x / OMNI_VFX_ANCHOR_TAG_SPACING) - 1.0f;
    if (index < 0.0f || index >= OMNI_VFX_ANCHOR_CAPACITY ||
        abs(translation.x - (index + 1.0f) * OMNI_VFX_ANCHOR_TAG_SPACING) > OMNI_VFX_ANCHOR_TAG_TOLERANCE)
        return -1;
    return (int)index;
}

int OmniVfxAnchorSlot()
{
    float4x4 objectToWorld = VFXGetObjectToWorldMatrix();
    float3 translation = float3(objectToWorld._m03, objectToWorld._m13, objectToWorld._m23);
    // 表に登録できなかった VFX も原点側の印を保ち、標準経路へ漏れないようにします。
    // 復号結果を初期化してからカメラの表で上書きし、WebGPU の頂点コンパイルでも出口を1か所にします。
    int result = OmniVfxDecodeAnchorSlot(translation);
    if (_OmniVfxAnchorTagFrame.w > 0.0f)
    {
        int cameraSlot = OmniVfxDecodeAnchorSlot((translation - _OmniVfxAnchorTagFrame.xyz) / _OmniVfxAnchorTagFrame.w);
        if (cameraSlot >= 0 && _OmniVfxAnchors[cameraSlot * OMNI_VFX_ANCHOR_STRIDE + 1].y > 0.5f)
            result = cameraSlot;
    }
    return result;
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
    float3 previousOriginMantissa;
    float previousOriginExponent;
    OmniRadialCameraPreviousOrigin(previousOriginMantissa, previousOriginExponent);
    float3 relativeMantissa;
    float relativeExponent;
    RadialAddExponentVectors(
        previousOriginMantissa,
        previousOriginExponent,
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
void OmniVfxAnchoredToPhysicalCameraRelativeExponent(int slot, float3 positionOS,
    out float3 differenceMantissa, out float differenceExponent)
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
    RadialAddExponentVectors(relativeMantissa, relativeExponent,
        -_OmniRadialCamera_EyeRelative.xyz, _OmniRadialCamera_EyeRelative.w,
        differenceMantissa, differenceExponent);
}

float3 OmniVfxAnchoredToPhysicalCameraRelative(int slot, float3 positionOS)
{
    float3 differenceMantissa;
    float differenceExponent;
    OmniVfxAnchoredToPhysicalCameraRelativeExponent(slot, positionOS, differenceMantissa, differenceExponent);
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

bool OmniVfxUseCutoutProjection()
{
    return OmniVfxUsesPresentationWarp() && OmniVfxAnchorSlot() < 0 &&
        !OmniRadialUsesPreciseLogicalTransform() && unity_OrthoParams.w < 0.5f;
}

float OmniVfxEncodeMappedDepth(float3 relative, float rasterDepth)
{
    precise float4 projected = OmniRadialCameraRelativeToHClip(relative);
    if (!(projected.w > 0.0f) || !all(isfinite(projected)))
        return rasterDepth;

    precise float eyeDepth = -OmniRadialCameraRelativeToView(relative).z;
    precise float raw = OmniRadialProjectedRawDepth(projected);
    return OmniRadialEncodeCameraDepth(eyeDepth, raw, _RadialGlobal_LinearDepthRange);
}

#if USE_ALPHA_TEST && USE_FLIPBOOK && !USE_FLIPBOOK_INTERPOLATION && VFX_PRIMITIVE_QUAD
// 透視補間で割られる写像後の W を相殺し、物理投影の 1/W で面上の位置を復元する。
float4 OmniVfxPhysicalInterpolator(float3 positionVFX, float mappedW)
{
    if (!OmniVfxUseCutoutProjection())
        return 0;

    float3 physicalWS = TransformPositionVFXToWorld(positionVFX);
    float nativeW = TransformWorldToHClip(physicalWS).w;
    if (!(nativeW > 0.0f && mappedW > 0.0f) || !all(isfinite(physicalWS)))
        return 0;
    return float4(physicalWS, 1.0f) * (mappedW / nativeW);
}

float OmniVfxFragmentDepth(float4 physical, float rasterDepth)
{
    if (!(physical.w > 0.0f) || !all(isfinite(physical)))
        return rasterDepth;

    precise float3 physicalWS = physical.xyz / physical.w;
    return OmniVfxEncodeMappedDepth(OmniVfxSharedWorldToCameraRelative(physicalWS), rasterDepth);
}
#endif

void OmniVfxWorldToPhysicalCameraRelativeExponent(float3 worldPosition, out float3 delta, out float deltaExponent)
{
    float3 relative;
    float relativeExponent;
    RadialAddExponentVectors(_OmniRadialCamera_OriginRelative.xyz, _OmniRadialCamera_OriginRelative.w,
        worldPosition, 0.0f, relative, relativeExponent);
    RadialAddExponentVectors(relative, relativeExponent, -_OmniRadialCamera_EyeRelative.xyz,
        _OmniRadialCamera_EyeRelative.w, delta, deltaExponent);
}

float OmniVfxDepthReferenceExponent(float3 origin, float originExponent, float unitExponent)
{
    float magnitude = max(abs(origin.x), max(abs(origin.y), abs(origin.z)));
    return magnitude > 0.0f ? max(originExponent + floor(log2(magnitude)), unitExponent) : unitExponent;
}

float4 OmniVfxPhysicalDepthVarying(float3 positionVFX, float rasterW, out float depthExponent)
{
    depthExponent = 0.0f;
    // 投影方向を保つ、視点中心の透視写像で面上の位置を復元する。
    if (!OmniVfxUsesPresentationWarp() || unity_OrthoParams.w > 0.5f ||
        UNITY_MATRIX_P[3].w != 0.0f || OmniRadialCameraEyeOffCenter())
        return 0.0f;

    int anchorSlot = OmniVfxAnchorSlot();
    float3 relative;
    float relativeExponent;
    float3 origin;
    float originExponent;
    float unitExponent;
    if (anchorSlot >= 0)
    {
        if (!OmniVfxAnchorDrawable(anchorSlot))
            return 0.0f;
        OmniVfxAnchoredToPhysicalCameraRelativeExponent(anchorSlot,
            OmniVfxPositionToObject(positionVFX), relative, relativeExponent);
        OmniVfxAnchoredToPhysicalCameraRelativeExponent(anchorSlot, 0.0f, origin, originExponent);
        unitExponent = OmniVfxAnchorField(anchorSlot, 1).x;
    }
    else if (OmniRadialUsesPreciseLogicalTransform())
    {
        if (OmniRadialUseRigidAnchorValue() > 0.5f)
            return 0.0f;
        OmniRadialObjectToLogicalCameraRelativeExponent(OmniVfxPositionToObject(positionVFX), relative, relativeExponent);
        OmniRadialObjectToLogicalCameraRelativeExponent(0.0f, origin, originExponent);
        unitExponent = OmniRadialTransformExponentsValue().y;
    }
    else
    {
        OmniVfxWorldToPhysicalCameraRelativeExponent(TransformPositionVFXToWorld(positionVFX), relative, relativeExponent);
        OmniVfxWorldToPhysicalCameraRelativeExponent(TransformPositionVFXToWorld(0.0f), origin, originExponent);
        unitExponent = 0.0f;
    }

    // 同じ描画の頂点で指数をそろえ、物理距離が float の範囲を超えても指数を保持する。
    depthExponent = OmniVfxDepthReferenceExponent(origin, originExponent, unitExponent);
    float3 scaledPosition = relative * exp2(relativeExponent - depthExponent);
    float3 scaledView = OmniRadialCameraRelativeToView(scaledPosition);
    float scaledW = dot(UNITY_MATRIX_P[3].xyz, scaledView);
    if (!isfinite(scaledW) || !isfinite(rasterW) || !all(isfinite(scaledPosition)))
        return 0.0f;

    // 共通指数は同次除算で消えるので、ラスタの W と正規化した物理 W の比で補間できる。
    float weight = scaledW != 0.0f ? rasterW / scaledW : 0.0f;
    if (scaledW == 0.0f && rasterW == 0.0f)
    {
        // 視点面上では両方の W が 0 になる。放射写像の倍率を使い、近クリップ面をまたぐ面の補間を保つ。
        float magnitude = max(abs(scaledPosition.x), max(abs(scaledPosition.y), abs(scaledPosition.z)));
        if (magnitude > 0.0f)
        {
            float4 curve = OmniRadialCameraCurveValue();
            float3 normalized = scaledPosition / magnitude;
            RadialMapSample sample = RadialSampleRelativeExponent(normalized, depthExponent + log2(magnitude),
                curve.x, curve.y, curve.z, curve.w);
            weight = (length(sample.mappedRelative) / length(normalized)) / magnitude;
        }
    }
    float4 payload = float4(scaledPosition, 1.0f) * weight;
    return all(isfinite(payload)) ? payload : 0.0f;
}

float OmniVfxResolveFragmentDepth(float4 physical, float depthExponent, float rasterDepth)
{
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_DEPTH_WRITE) ||
        !(physical.w > 0.0f) || !all(isfinite(physical)))
        return rasterDepth;

    precise float3 relative = physical.xyz / physical.w;
    float magnitude = max(abs(relative.x), max(abs(relative.y), abs(relative.z)));
    if (!(magnitude > 0.0f) || !isfinite(magnitude))
        return rasterDepth;
    float4 curve = OmniRadialCameraCurveValue();
    precise float3 mapped = RadialMapRelativeExponent(relative / magnitude, depthExponent + log2(magnitude),
        curve.x, curve.y, curve.z, curve.w);
    return OmniVfxEncodeMappedDepth(mapped, rasterDepth);
}

float4 OmniVfxPreservePhysicalInterpolation(float4 mappedClip, float physicalClipW)
{
    // クリップ成分全体を同じ正の比で変えると、ラスタ位置と深度を保ったまま補間の 1/W を物理投影に戻せます。
    if (mappedClip.w > 0.0f && physicalClipW > 0.0f)
    {
        float4 correctedClip = mappedClip * (physicalClipW / mappedClip.w);
        if (correctedClip.w > 0.0f && all(isfinite(correctedClip)))
            return correctedClip;
    }
    return mappedClip;
}

#if USE_FLIPBOOK && USE_FLIPBOOK_INTERPOLATION
float OmniVfxFlipbookPhysicalClipW(float3 positionVFX, int anchorSlot, float nativeClipW)
{
    float3 physicalRelative;
    if (anchorSlot >= 0)
    {
        physicalRelative = OmniVfxAnchoredToPhysicalCameraRelative(anchorSlot, OmniVfxPositionToObject(positionVFX));
    }
    else if (OmniRadialUsesPreciseLogicalTransform())
    {
        float3 differenceMantissa;
        float differenceExponent;
        OmniRadialObjectToLogicalCameraRelativeExponent(
            OmniVfxPositionToObject(positionVFX), differenceMantissa, differenceExponent);
        physicalRelative = differenceMantissa * RadialExp2Finite(differenceExponent);
    }
    else
    {
        return nativeClipW;
    }
    float3 physicalView = OmniRadialCameraRelativeToView(physicalRelative);
    return dot(UNITY_MATRIX_P[3], float4(physicalView, 1.0f));
}
#endif

float4 OmniVfxTransformPositionVFXToClip(float3 positionVFX)
{
    int anchorSlot = OmniVfxAnchorSlot();
    bool mapped = anchorSlot >= 0 ? OmniVfxAnchorDrawable(anchorSlot) : OmniVfxUsesPresentationWarp();
    float4 result = anchorSlot >= 0 ? OmniVfxAnchorHiddenClip() : TransformPositionVFXToClip(positionVFX);
    if (mapped)
    {
        float4 mappedClip = OmniRadialCameraRelativeToHClip(OmniVfxTransformPositionVFXToMappedCameraRelative(positionVFX));
#if USE_FLIPBOOK && USE_FLIPBOOK_INTERPOLATION
        mappedClip = OmniVfxPreservePhysicalInterpolation(mappedClip,
            OmniVfxFlipbookPhysicalClipW(positionVFX, anchorSlot, result.w));
#endif
        result = mappedClip;
    }
#if defined(OMNI_RADIAL_VFX_DECAL_OUTPUT)
    // URP の VFX Decal は Cull Front + ZTest Greater で投影体積の背面を描きます。
    // 対数写像の曲線により背面ポリゴンの補間深度が受け面より手前へ出て欠けないよう、
    // 投影が有効な間は clip z を far 面へ固定します（体積内外は fragment で物理復元位置から clip）。
    if (mapped && OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_VFX_DECAL) &&
        unity_OrthoParams.w <= 0.5f)
    {
#if UNITY_REVERSED_Z
        result.z = UNITY_RAW_FAR_CLIP_VALUE * result.w;
#else
        result.z = 0.999999f * result.w;
#endif
    }
#endif
    return result;
}

float4 OmniVfxCutoutToClip(float3 positionVFX)
{
    float4 clip = OmniVfxTransformPositionVFXToClip(positionVFX);
    if (!OmniVfxUseCutoutProjection()) return clip;
    return OmniVfxPreservePhysicalInterpolation(clip, TransformPositionVFXToClip(positionVFX).w);
}

float4 OmniVfxTransformPositionWorldToClip(float3 positionWS)
{
    if (!OmniVfxUsesPresentationWarp())
        return VFXTransformPositionWorldToClip(positionWS);

    float4 mappedClip = OmniRadialCameraRelativeToHClip(OmniVfxSharedWorldToCameraRelative(positionWS));
#if USE_FLIPBOOK && USE_FLIPBOOK_INTERPOLATION
    mappedClip = OmniVfxPreservePhysicalInterpolation(mappedClip, VFXTransformPositionWorldToClip(positionWS).w);
#endif
    return mappedClip;
}

#if defined(HAVE_VFX_MODIFICATION)
// Shader Graph の Varyings は粒子のワールド位置を受け取ります。Local 空間の VFX では
// 粒子ごとの行列ではなく VFX 全体の逆行列で戻してから、通常の VFX の投影を使います。
float4 OmniVfxGraphWorldToClip(float3 positionWS)
{
    if (!OmniVfxUsesPresentationWarp() && OmniVfxAnchorSlot() < 0)
        return TransformWorldToHClip(positionWS);
#if VFX_LOCAL_SPACE
    float3 positionVFX = mul(VFXGetWorldToObjectMatrix(), float4(positionWS, 1.0f)).xyz;
#else
    float3 positionVFX = positionWS;
#endif
    return OmniVfxTransformPositionVFXToClip(positionVFX);
}

// 透視補間の変化でアルファクリップの通過側が入れ替わらないよう、物理投影の W を使う。
float4 OmniVfxGraphCutoutToClip(float3 positionWS)
{
    float4 clip = OmniVfxGraphWorldToClip(positionWS);
    if (!OmniVfxUseCutoutProjection()) return clip;
    return OmniVfxPreservePhysicalInterpolation(clip, TransformWorldToHClip(positionWS).w);
}
#endif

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

// ───── シーン深度から作る処理（Soft Particle の薄め、Decal の受け面の復元）─────
// Radial のシーン深度は写像後の空間です。物理の距離（薄める距離、worldToDecal）と比べるには、先に物理へ戻します。
// 写像は視線の向きを保つので、同じ画素の「シーン」と「この粒子」は同じ視線の上にあり、視線方向の距離だけを逆写像すれば足ります。
// 目が写像の中心にない描画（観察者・比較の目・Scene View の表示残差）は、ここでは扱わず元の値を返します。

bool OmniVfxSceneDepthIsEyeCentered()
{
    float4 state = OmniRadialCameraStateValue();
    float3 eye = OmniRadialCameraEyeRelativeValue().xyz;
    return state.x > 0.5f && state.z == 0.0f && dot(eye, eye) == 0.0f;
}

// VFXGetSoftParticleFade は fade = saturate(invFadeDistance * (sceneZ - selfZ)) を、写像後の空間の深度で計算します。
// 写像後の差は圧縮されて小さいので、VFXSampleDepth（シーン深度を返す）を「この粒子の深度 + 物理の距離での差」に当たる深度へ置き換えて、
// 薄める距離（物理）との比が標準と同じになるようにします。
float OmniVfxSampleDepthForSoftParticle(float4 posSS)
{
    float depth = VFXSampleDepth(posSS);
    if (!OmniVfxSceneDepthIsEyeCentered())
        return depth;
    float4 curve = OmniRadialCameraCurveValue();
    float2 screenUV = GetNormalizedScreenSpaceUV(posSS.xy);
    float3 view = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(screenUV, OmniRadialSplitProjectionEnabled() ? OmniRadialNdcFromRawDepth(depth) : depth),
        depth, OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    float sceneDistance = length(view);
    float sceneDepth = abs(view.z);
    float selfDepth = OmniRadialSplitProjectionEnabled()
        ? OmniRadialDecodePerspectiveEyeDepth(posSS.z, OmniRadialMappedProjectionDepthRow())
        : LinearEyeDepth(posSS.z, _ZBufferParams);
    if (!(sceneDistance > 0.0f) || !(sceneDepth > 0.0f) || !(selfDepth > 0.0f))
        return depth;
    float cosine = sceneDepth / sceneDistance;
    float selfDistance = selfDepth / cosine;
    float physicalDelta =
        (RadialUnmapDistance(sceneDistance, curve.x, curve.y, curve.z, curve.w) -
         RadialUnmapDistance(selfDistance, curve.x, curve.y, curve.z, curve.w)) * cosine;
    // VFXGetSoftParticleFade は selfZ に posSS.w を使うので、同じ値に差を足します。
    float adjustedEyeDepth = max(posSS.w + physicalDelta, 1.0e-6f);
    // LinearEyeDepth(depth) = 1 / (zBufferParams.z * depth + zBufferParams.w) の逆。
    return (rcp(adjustedEyeDepth) - _ZBufferParams.w) / _ZBufferParams.z;
}
// Forward Decal Output（ParticleDecals/Pass.template）は深度バッファの復元で VFXSampleDepth を呼ぶため、
// Soft Particle 用の距離変換へ誤置換しません。
#if !defined(OMNI_RADIAL_VFX_DECAL_OUTPUT)
#define VFXSampleDepth(posSS) OmniVfxSampleDepthForSoftParticle(posSS)
#endif

#if defined(HAVE_VFX_MODIFICATION) && defined(REQUIRE_DEPTH_TEXTURE) && defined(SHADERGRAPH_SAMPLE_SCENE_DEPTH)
#include "RadialScenePhysicalDepth.hlsl"
// Graph の Scene Depth (Eye) を、同じ Graph の物理 Screen Position.w と比較できるメートル値で返します。
float OmniVfxGraphSceneEyeDepth(float2 uv)
{
    float raw = SHADERGRAPH_SAMPLE_SCENE_DEPTH(uv);
    if (!OmniVfxUsesPresentationWarp())
        return LinearEyeDepth(raw, _ZBufferParams);
#if UNITY_REVERSED_Z
    if (raw <= 0.0f)
#else
    if (raw >= 1.0f)
#endif
        return _RadialGlobal_LogicalFarClip > 0.0f ? _RadialGlobal_LogicalFarClip : OMNI_RADIAL_PHYSICAL_FAR;

    float3 mappedView = OmniRadialResolveMappedView(
        UNITY_MATRIX_I_P, ComputeClipSpacePosition(uv, OmniRadialNdcFromRawDepth(raw)),
        raw, OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    float3 row0 = OmniRadialCameraViewRow0Value().xyz;
    float3 row1 = OmniRadialCameraViewRow1Value().xyz;
    float3 row2 = OmniRadialCameraViewRow2Value().xyz;
    float3 mappedRelative = row0 * mappedView.x + row1 * mappedView.y + row2 * mappedView.z;

    float4 curve = OmniRadialCameraCurveValue();
    float3 physicalMantissa;
    float physicalExponent;
    RadialUnmapRelativeExponent(mappedRelative + OmniRadialCameraEyeSample().mappedRelative,
        curve.x, curve.y, curve.z, curve.w, physicalMantissa, physicalExponent);
    if (OmniRadialCameraStateValue().z <= 0.5f)
    {
        float4 eye = OmniRadialCameraEyeRelativeValue();
        float3 relativeMantissa;
        float relativeExponent;
        RadialAddExponentVectors(physicalMantissa, physicalExponent, -eye.xyz, eye.w,
            relativeMantissa, relativeExponent);
        physicalMantissa = relativeMantissa;
        physicalExponent = relativeExponent;
    }
    return max(-dot(row2, physicalMantissa) * RadialExp2Finite(physicalExponent), 0.0f);
}
#endif

#if defined(OMNI_RADIAL_VFX_DECAL_OUTPUT)
bool OmniVfxDecalProjectorActive()
{
    if (OmniRadialCameraStateValue().x <= 0.5f ||
        unity_OrthoParams.w > 0.5f ||
        !OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_VFX_DECAL))
        return false;

    float3 row0 = OmniRadialCameraViewRow0Value().xyz;
    float3 row1 = OmniRadialCameraViewRow1Value().xyz;
    float3 row2 = OmniRadialCameraViewRow2Value().xyz;
    if (determinant((float3x3)UNITY_MATRIX_V) * dot(cross(row0, row1), row2) < 0.0f)
        return false;

    return true;
}

// URP の VFX Decal は ComputeWorldSpacePosition(positionSS, depth, UNITY_MATRIX_I_VP) で受け面の位置を復元し、
// worldToDecal（物理）で判定します。VFXDecal.template は非 Reversed-Z で既に NDC 化した depth を渡すため、
// RadialWarpNode.hlsl と同じく ComputeClipSpacePosition(positionSS, depth) と OmniRadialRawDepthFromNdc(depth) を使います。
float3 OmniVfxDecalComputeWorldSpacePosition(float2 positionSS, float depth, float4x4 inverseViewProjection)
{
    if (!OmniVfxDecalProjectorActive())
        return ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection);

    float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(positionSS, depth),
        OmniRadialRawDepthFromNdc(depth), OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    float3 mappedCameraRelative =
        OmniRadialCameraViewRow0Value().xyz * mappedView.x +
        OmniRadialCameraViewRow1Value().xyz * mappedView.y +
        OmniRadialCameraViewRow2Value().xyz * mappedView.z;
    float3 positionWS = OmniRadialReconstructProjectorWorldPosition(mappedCameraRelative);
    return all(isfinite(positionWS)) ? positionWS : float3(1e20f, 1e20f, 1e20f);
}
#define ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection) \
    OmniVfxDecalComputeWorldSpacePosition(positionSS, depth, inverseViewProjection)

// VFX ScreenSpace Decal が後続で使う NormalReconstruction.hlsl を先に読み込み、
// 対数圧縮された深度ではなく物理位置へ逆写像してから受け面法線を再構築します。
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/NormalReconstruction.hlsl"

float3 OmniVfxDecalPhysicalViewPosAtScreenUV(float2 uv, float rawDepth)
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
        mappedCameraRelative + eyeSample.mappedRelative,
        curve.x, curve.y, curve.z, curve.w,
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

float3 OmniVfxDecalPhysicalViewPosAtPixel(float2 positionSS, float rawDepth)
{
    return OmniVfxDecalPhysicalViewPosAtScreenUV(positionSS * _ScreenSize.zw, rawDepth);
}

float3 OmniVfxDecalPhysicalViewPosAtPixel(float2 positionSS)
{
    float2 uv = positionSS * _ScreenSize.zw;
    return OmniVfxDecalPhysicalViewPosAtScreenUV(uv, GetRawDepth(uv));
}

half3 OmniVfxDecalReconstructNormalDerivative(float2 positionSS, float deviceDepth)
{
    if (!OmniVfxDecalProjectorActive())
        return ReconstructNormalDerivative(positionSS, deviceDepth);

    float3 pos = OmniVfxDecalPhysicalViewPosAtPixel(positionSS, deviceDepth);
    float3 hDeriv = ddy(pos);
    float3 vDeriv = ddx(pos);
    return half3(SafeNormalize(cross(hDeriv, vDeriv)));
}

half3 OmniVfxDecalReconstructNormalDerivative(float2 positionSS)
{
    if (!OmniVfxDecalProjectorActive())
        return ReconstructNormalDerivative(positionSS);

    float3 pos = OmniVfxDecalPhysicalViewPosAtPixel(positionSS);
    float3 hDeriv = ddy(pos);
    float3 vDeriv = ddx(pos);
    return half3(SafeNormalize(cross(hDeriv, vDeriv)));
}

half3 OmniVfxDecalReconstructNormalTap5(float2 positionSS)
{
    if (!OmniVfxDecalProjectorActive())
        return ReconstructNormalTap5(positionSS);

    float3 posC = OmniVfxDecalPhysicalViewPosAtPixel(positionSS);
    float3 posL = OmniVfxDecalPhysicalViewPosAtPixel(positionSS + float2(-1.0f, 0.0f));
    float3 posR = OmniVfxDecalPhysicalViewPosAtPixel(positionSS + float2(1.0f, 0.0f));
    float3 posD = OmniVfxDecalPhysicalViewPosAtPixel(positionSS + float2(0.0f, -1.0f));
    float3 posU = OmniVfxDecalPhysicalViewPosAtPixel(positionSS + float2(0.0f, 1.0f));

    float3 l = posC - posL;
    float3 r = posR - posC;
    float3 d = posC - posD;
    float3 u = posU - posC;

    float3 hDeriv = abs(l.z) < abs(r.z) ? l : r;
    float3 vDeriv = abs(d.z) < abs(u.z) ? d : u;
    return half3(SafeNormalize(cross(vDeriv, hDeriv)));
}

half3 OmniVfxDecalReconstructNormalTap9(float2 positionSS)
{
    if (!OmniVfxDecalProjectorActive())
        return ReconstructNormalTap9(positionSS);

    float2 uv = positionSS * _ScreenSize.zw;
    float c = GetRawDepth(uv);
    float3 posC = OmniVfxDecalPhysicalViewPosAtScreenUV(uv, c);
    float2 uvL = uv + float2(-1.0f, 0.0f) * _ScreenSize.zw;
    float2 uvR = uv + float2(1.0f, 0.0f) * _ScreenSize.zw;
    float2 uvD = uv + float2(0.0f, -1.0f) * _ScreenSize.zw;
    float2 uvU = uv + float2(0.0f, 1.0f) * _ScreenSize.zw;

    float dL = GetRawDepth(uvL);
    float dR = GetRawDepth(uvR);
    float dD = GetRawDepth(uvD);
    float dU = GetRawDepth(uvU);

    float3 posL = OmniVfxDecalPhysicalViewPosAtScreenUV(uvL, dL);
    float3 posR = OmniVfxDecalPhysicalViewPosAtScreenUV(uvR, dR);
    float3 posD = OmniVfxDecalPhysicalViewPosAtScreenUV(uvD, dD);
    float3 posU = OmniVfxDecalPhysicalViewPosAtScreenUV(uvU, dU);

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

#define ReconstructNormalDerivative OmniVfxDecalReconstructNormalDerivative
#define ReconstructNormalTap5 OmniVfxDecalReconstructNormalTap5
#define ReconstructNormalTap9 OmniVfxDecalReconstructNormalTap9
#endif

#endif // OMNI_RADIAL_VFX_INJECT_INCLUDED
