// VFX Graphが生成したpresentation shaderをOmniのcamera-relative Radial写像へ接続します。
// Init/Update等のsimulation computeには注入せず、render/output-update/sort段階だけで使用します。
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

float3 OmniVfxTransformPositionVFXToWorld(float3 positionVFX)
{
    float3 nativeWorld = TransformPositionVFXToWorld(positionVFX);
    if (!OmniVfxUsesPresentationWarp())
    {
        return nativeWorld;
    }

    return OmniRadialUsesPreciseLogicalTransform()
        ? OmniRadialObjectToCameraRelative(OmniVfxPositionToObject(positionVFX))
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
        ? OmniRadialCameraRelativeToHClip(OmniVfxTransformPositionVFXToWorld(positionVFX))
        : TransformPositionVFXToClip(positionVFX);
}

float4 OmniVfxTransformPositionWorldToClip(float3 positionWS)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniRadialCameraRelativeToHClip(OmniVfxSharedWorldToCameraRelative(positionWS))
        : VFXTransformPositionWorldToClip(positionWS);
}

float3 OmniVfxTransformPositionVFXToView(float3 positionVFX)
{
    return OmniVfxUsesPresentationWarp()
        ? OmniRadialCameraRelativeToView(OmniVfxTransformPositionVFXToWorld(positionVFX))
        : TransformPositionVFXToView(positionVFX);
}

// VFX template が展開済みの現在／前 element position を渡します。simulationを二度進めず、
// camera packet と VFX previous object matrix を組み合わせて各 frame を別々に投影します。
float4 OmniVfxTransformPositionVFXToNonJitteredClip(float3 positionVFX)
{
    if (!OmniVfxUsesPresentationWarp())
        return TransformPositionVFXToNonJitteredClip(positionVFX);

    float3 current = OmniVfxTransformPositionVFXToWorld(positionVFX);
    return mul(_NonJitteredViewProjMatrix, float4(current, 0.0f));
}

float4 OmniVfxTransformPositionVFXToPreviousClip(float3 positionVFX)
{
    if (!OmniVfxUsesPresentationWarp())
        return TransformPositionVFXToPreviousClip(positionVFX);

    float4 current = OmniVfxTransformPositionVFXToNonJitteredClip(positionVFX);
    if (!OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_VFX_MOTION_VECTORS) ||
        OmniRadialCameraPreviousStateValue().x <= 0.5f)
    {
        return current;
    }

    float3 previousCameraRelative;
    if (OmniRadialUsesPreciseLogicalTransform())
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
