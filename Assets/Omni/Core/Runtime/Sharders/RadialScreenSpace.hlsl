// Fullscreen effects such as URP SSAO cannot read object MaterialPropertyBlocks.
// This file therefore uses only the camera-scoped Radial packet and the shared
// mantissa/exponent mapping math. It converts between the mapped depth-buffer
// space and the physical camera-relative space used for lighting.
#ifndef OMNI_RADIAL_SCREEN_SPACE_INCLUDED
#define OMNI_RADIAL_SCREEN_SPACE_INCLUDED

#include "RadialWarp.hlsl"
#include "RadialDepthEncoding.hlsl"

float4 _OmniRadialCamera_State;
float4 _OmniRadialCamera_Curve;
float4 _OmniRadialCamera_EyeRelative;
float4 _OmniRadialCamera_ViewRow0;
float4 _OmniRadialCamera_ViewRow1;
float4 _OmniRadialCamera_ViewRow2;

bool OmniRadialScreenEnabled()
{
    return _OmniRadialCamera_State.x > 0.5f;
}

RadialMapSample OmniRadialScreenEyeSample()
{
    float eyeMode = _OmniRadialCamera_State.z;
    if (eyeMode > 0.5f)
        return RadialSampleRelativeExponent(float3(0, 0, 0), 0, 1, 2, 10, 0);
    if (eyeMode < -0.5f)
        return RadialSampleRelativeExponent(
            _OmniRadialCamera_EyeRelative.xyz,
            _OmniRadialCamera_EyeRelative.w,
            1, OMNI_RADIAL_MODE_IDENTITY, 10, 0);

    return RadialSampleRelativeExponent(
        _OmniRadialCamera_EyeRelative.xyz,
        _OmniRadialCamera_EyeRelative.w,
        _OmniRadialCamera_Curve.x,
        _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        _OmniRadialCamera_Curve.w);
}

float3 OmniRadialScreenToPhysicalCameraRelative(float3 mappedCameraRelative)
{
    if (!OmniRadialScreenEnabled())
        return mappedCameraRelative;

    RadialMapSample eye = OmniRadialScreenEyeSample();
    float3 objectMantissa;
    float objectExponent;
    RadialUnmapRelativeExponent(
        mappedCameraRelative + eye.mappedRelative,
        _OmniRadialCamera_Curve.x,
        _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        _OmniRadialCamera_Curve.w,
        objectMantissa,
        objectExponent);

    // Presentation-eye mode maps P-E directly and has a zero mapped eye.
    if (_OmniRadialCamera_State.z <= 0.5f)
    {
        float3 differenceMantissa;
        float differenceExponent;
        RadialAddExponentVectors(
            objectMantissa,
            objectExponent,
            -_OmniRadialCamera_EyeRelative.xyz,
            _OmniRadialCamera_EyeRelative.w,
            differenceMantissa,
            differenceExponent);
        objectMantissa = differenceMantissa;
        objectExponent = differenceExponent;
    }

    return objectMantissa * RadialExp2Finite(objectExponent);
}

float3 OmniRadialScreenToMappedCameraRelative(float3 physicalCameraRelative)
{
    if (!OmniRadialScreenEnabled())
        return physicalCameraRelative;

    float3 objectMantissa = physicalCameraRelative;
    float objectExponent = 0.0f;
    if (_OmniRadialCamera_State.z <= 0.5f)
    {
        float3 centeredMantissa;
        float centeredExponent;
        RadialAddExponentVectors(
            physicalCameraRelative,
            0.0f,
            _OmniRadialCamera_EyeRelative.xyz,
            _OmniRadialCamera_EyeRelative.w,
            centeredMantissa,
            centeredExponent);
        objectMantissa = centeredMantissa;
        objectExponent = centeredExponent;
    }

    float3 mappedObject = RadialMapRelativeExponent(
        objectMantissa,
        objectExponent,
        _OmniRadialCamera_Curve.x,
        _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        _OmniRadialCamera_Curve.w);
    return mappedObject - OmniRadialScreenEyeSample().mappedRelative;
}

float OmniRadialScreenPhysicalLinearEyeDepth(
    float3 physicalCameraRelative,
    float standardLinearEyeDepth)
{
    if (!OmniRadialScreenEnabled())
        return standardLinearEyeDepth;
    return max(-dot(_OmniRadialCamera_ViewRow2.xyz, physicalCameraRelative), 0.0f);
}

float3 OmniRadialScreenPositionVS(
    float3 standardPositionVS,
    float3 physicalCameraRelative)
{
    if (!OmniRadialScreenEnabled())
        return standardPositionVS;
    return float3(
        dot(_OmniRadialCamera_ViewRow0.xyz, physicalCameraRelative),
        dot(_OmniRadialCamera_ViewRow1.xyz, physicalCameraRelative),
        dot(_OmniRadialCamera_ViewRow2.xyz, physicalCameraRelative));
}

#endif
