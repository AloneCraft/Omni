// Explicit per-material / per-renderer opt-in; default callers retain ordinary Radial clipping.
#ifndef OMNI_RADIAL_CONSERVATIVE_DEPTH_INCLUDED
#define OMNI_RADIAL_CONSERVATIVE_DEPTH_INCLUDED

bool OmniConservativeDepthActive(float optIn)
{
    if (!(optIn > 0.5f) || !OmniRadialUsesLogicalTransform() ||
        unity_OrthoParams.w > 0.5f || OmniRadialUseRigidAnchorValue() > 0.5f ||
        !OmniRadialDiagnosticFeatureEnabled(OMNI_RADIAL_DIAGNOSTIC_DEPTH_WRITE) ||
        OmniRadialCurveValue().y < -0.5f)
        return false;
    RadialMapSample eye = OmniRadialEyeSample();
    return dot(eye.mappedRelative, eye.mappedRelative) <= 1.0e-12f;
}

float4 OmniConservativeRasterClip(float4 originalClip, float optIn)
{
    if (OmniConservativeDepthActive(optIn)) originalClip.z = 0.5f * originalClip.w;
    return originalClip;
}

float OmniConservativeFragmentDepth(float4 depthPositionOS, float rasterDepth, float optIn)
{
    if (OmniConservativeDepthActive(optIn))
    {
        float3 positionOS = depthPositionOS.xyz / max(depthPositionOS.w, 1.0e-30f);
        float3 view = OmniRadialCameraRelativeToView(OmniRadialObjectToCameraRelative(positionOS));
        precise float4 projected = mul(OMNI_RADIAL_DEPTH_PROJECTION, float4(view, 1.0f));
        clip(-view.z);
        // clip(0) survives; explicitly reject the eye plane and non-finite w before depth division.
        if (!(projected.w > 0.0f)) clip(-1.0f);
#if defined(UNITY_REVERSED_Z)
        clip(projected.z);
#else
        clip(projected.z - UNITY_NEAR_CLIP_VALUE * projected.w);
#endif
        clip(projected.w - projected.z);
    }
    precise float resolved = OmniRadialResolveFragmentDepth(depthPositionOS, rasterDepth);
    return resolved;
}
#endif
