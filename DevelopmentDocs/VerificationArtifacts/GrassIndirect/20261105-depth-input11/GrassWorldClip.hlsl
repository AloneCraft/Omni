// Isolated direct-HLSL experiment for ordinary native-world indirect draws.
// ShadowCaster remains the authored physical path. Not a product acceptance implementation.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl"
float4 OmniExperimentGrassWorldClip(float3 positionWS)
{
    if (OmniRadialCameraStateValue().x < 0.5f)
        return mul(UNITY_MATRIX_VP, float4(positionWS, 1.0f));
    float3 relative;
    float exponent;
    float4 origin = OmniRadialCameraOriginRelativeValue();
    RadialAddExponentVectors(origin.xyz, origin.w, positionWS, 0.0f, relative, exponent);
    float4 curve = OmniRadialCameraCurveValue();
    RadialMapSample sample = RadialSampleRelativeExponent(relative, exponent,
        curve.x, curve.y, curve.z, curve.w);
    return OmniRadialCameraRelativeToHClip(sample.mappedRelative - OmniRadialCameraEyeSample().mappedRelative);
}
