// VFX Graphが生成したpresentation shaderをOmniのcamera-relative Radial写像へ接続します。
// Init/Update等のsimulation computeには注入せず、render/output-update/sort段階だけで使用します。
#ifndef OMNI_RADIAL_VFX_INJECT_INCLUDED
#define OMNI_RADIAL_VFX_INJECT_INCLUDED

#include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

bool OmniVfxUsesPresentationWarp()
{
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

    // shared cameraの自己中心Orbit残差も、通常Meshと同じく写像前に適用します。
    bool presentationEye = _OmniRadialCamera_State.z > 0.5f;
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
        _OmniRadialCamera_Curve.x,
        _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        _OmniRadialCamera_Curve.w);
    return objectSample.mappedRelative - eyeSample.mappedRelative;
}

float3 OmniVfxPositionToObject(float3 positionVFX)
{
#if VFX_WORLD_SPACE
    return mul(VFXGetWorldToObjectMatrix(), float4(positionVFX, 1.0f)).xyz;
#else
    return positionVFX;
#endif
}

float3 OmniVfxTransformPositionVFXToWorld(float3 positionVFX)
{
    float3 nativeWorld = TransformPositionVFXToWorld(positionVFX);
    if (!OmniVfxUsesPresentationWarp())
    {
        return nativeWorld;
    }

    return ScaleSpaceRadialUsesPreciseLogicalTransform()
        ? ScaleSpaceRadialObjectToCameraRelative(OmniVfxPositionToObject(positionVFX))
        : OmniVfxSharedWorldToCameraRelative(nativeWorld);
}

float3 OmniVfxWorldToCameraRelative(float3 positionWS)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniVfxSharedWorldToCameraRelative(positionWS)
        : VFXTransformPositionWorldToCameraRelative(positionWS);
}

float4 OmniVfxTransformPositionVFXToClip(float3 positionVFX)
{
    return OmniVfxUsesPresentationWarp()
        ? ScaleSpaceRadialCameraRelativeToHClip(OmniVfxTransformPositionVFXToWorld(positionVFX))
        : TransformPositionVFXToClip(positionVFX);
}

float4 OmniVfxTransformPositionWorldToClip(float3 positionWS)
{
    return OmniVfxUsesPresentationWarp()
        ? ScaleSpaceRadialCameraRelativeToHClip(OmniVfxSharedWorldToCameraRelative(positionWS))
        : VFXTransformPositionWorldToClip(positionWS);
}

float3 OmniVfxTransformPositionVFXToView(float3 positionVFX)
{
    return OmniVfxUsesPresentationWarp()
        ? ScaleSpaceRadialCameraRelativeToView(OmniVfxTransformPositionVFXToWorld(positionVFX))
        : TransformPositionVFXToView(positionVFX);
}

// Radial中はcamera packetと同じ非ジッター投影を使います。前frameのRadial packetを
// VFX simulationへ持ち込まず、履歴不整合時はゼロmotion側へ倒します。
float4 OmniVfxTransformPositionVFXToNonJitteredClip(float3 positionVFX)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniVfxTransformPositionVFXToClip(positionVFX)
        : TransformPositionVFXToNonJitteredClip(positionVFX);
}

float4 OmniVfxTransformPositionVFXToPreviousClip(float3 positionVFX)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniVfxTransformPositionVFXToClip(positionVFX)
        : TransformPositionVFXToPreviousClip(positionVFX);
}

float3 OmniVfxGetWorldSpaceNormalizeViewDir(float3 positionWS)
{
    if (!OmniVfxUsesPresentationWarp())
    {
        return GetWorldSpaceNormalizeViewDir(positionWS);
    }

    float lengthSquared = dot(positionWS, positionWS);
    return lengthSquared > 0.0f
        ? -positionWS * rsqrt(lengthSquared)
        : float3(0.0f, 0.0f, 1.0f);
}

// このincludeより後に展開されるVFX presentation templateだけを差し替えます。
#define TransformPositionVFXToWorld(positionVFX) OmniVfxTransformPositionVFXToWorld(positionVFX)
#define TransformPositionVFXToView(positionVFX) OmniVfxTransformPositionVFXToView(positionVFX)
#define TransformPositionVFXToClip(positionVFX) OmniVfxTransformPositionVFXToClip(positionVFX)
#define TransformPositionVFXToNonJitteredClip(positionVFX) OmniVfxTransformPositionVFXToNonJitteredClip(positionVFX)
#define TransformPositionVFXToPreviousClip(positionVFX) OmniVfxTransformPositionVFXToPreviousClip(positionVFX)
#define VFXTransformPositionWorldToClip(positionWS) OmniVfxTransformPositionWorldToClip(positionWS)
#define VFXTransformPositionWorldToCameraRelative(positionWS) OmniVfxWorldToCameraRelative(positionWS)
#define GetWorldSpaceNormalizeViewDir(positionWS) OmniVfxGetWorldSpaceNormalizeViewDir(positionWS)

#endif // OMNI_RADIAL_VFX_INJECT_INCLUDED
