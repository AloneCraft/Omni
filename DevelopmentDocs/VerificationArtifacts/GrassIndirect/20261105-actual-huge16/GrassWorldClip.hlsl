// Isolated direct-HLSL experiment for ordinary native-world indirect draws.
// ShadowCaster remains the authored physical path. Not a product acceptance implementation.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl"
float _OmniGrass_AnchorEnabled;
float4x4 _OmniGrass_NativeWorldToOwner;
float4 _OmniGrass_AnchorRelative, _OmniGrass_AnchorExponents;
float4 _OmniGrass_AnchorBasis0, _OmniGrass_AnchorBasis1, _OmniGrass_AnchorBasis2;
float4 OmniExperimentGrassWorldClip(float3 positionWS)
{
    if (OmniRadialCameraStateValue().x < 0.5f)
        return mul(UNITY_MATRIX_VP, float4(positionWS, 1.0f));
    float3 relative;
    float exponent;
    float4 origin = OmniRadialCameraOriginRelativeValue();
    if (_OmniGrass_AnchorEnabled > 0.5f)
    {
        float3 local = mul(_OmniGrass_NativeWorldToOwner, float4(positionWS,1)).xyz;
        float3 basis = float3(dot(_OmniGrass_AnchorBasis0.xyz,local),dot(_OmniGrass_AnchorBasis1.xyz,local),dot(_OmniGrass_AnchorBasis2.xyz,local));
        RadialAddExponentVectors(_OmniGrass_AnchorRelative.xyz,_OmniGrass_AnchorRelative.w,
            basis,_OmniGrass_AnchorExponents.x,relative,exponent);
    }
    else
        RadialAddExponentVectors(origin.xyz, origin.w, positionWS, 0.0f, relative, exponent);
    float4 curve = OmniRadialCameraCurveValue();
    RadialMapSample sample = RadialSampleRelativeExponent(relative, exponent,
        curve.x, curve.y, curve.z, curve.w);
    return OmniRadialCameraRelativeToHClip(sample.mappedRelative - OmniRadialCameraEyeSample().mappedRelative);
}
