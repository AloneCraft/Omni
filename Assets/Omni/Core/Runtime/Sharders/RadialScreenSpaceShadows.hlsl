// URP の ScreenSpaceShadows (Hidden/Universal Render Pipeline/ScreenSpaceShadows) を Radial 対応にします。
// 元の Shader は、深度バッファからワールド位置を復元し、その位置でシャドウマップを引きます。シャドウマップは
// 物理座標で作られます（ShadowCaster は歪めません）が、Radial の深度バッファには歪めた（mapped）位置の深度が入っています。
// 標準の unity_MatrixInvVP で復元すると、歪めた位置で物理座標のシャドウマップを引くため、影が引けず消えます。
// ここでは DecalProjector と同じく、逆射影と Camera packet の回転だけで mapped の camera-relative 位置を復元し、
// Radial の逆関数で元の float の world へ戻します。絶対 world を中継しません（小さい mapped 距離を絶対 Camera 位置へ
// 足してから引くと、失われた仮数を逆カーブが増幅するため）。
// 対数を使わない Camera（State.x が 0.5 以下）では、元の ComputeWorldSpacePosition をそのまま呼びます。
// 生成 Shader（Hidden/Omni/Radial Screen Space Shadows）が include します。URP の Common.hlsl の後に置くこと。
#ifndef OMNI_RADIAL_SCREEN_SPACE_SHADOWS_INCLUDED
#define OMNI_RADIAL_SCREEN_SPACE_SHADOWS_INCLUDED

#include "RadialScreenSpace.hlsl"

float4 _OmniRadialCamera_OriginRelative;

// RadialInject.hlsl の OmniRadialReconstructProjectorWorldPosition と同じ式です（RadialInject.hlsl は
// 同じ Camera packet の変数を宣言し直すため、この軽い Header からは include できません）。
float3 OmniRadialScreenShadowsReconstructWorldPosition(float3 mappedCameraRelative)
{
    RadialMapSample eye = OmniRadialScreenEyeSample();
    float3 logicalMantissa;
    float logicalExponent;
    RadialUnmapRelativeExponent(
        mappedCameraRelative + eye.mappedRelative,
        _OmniRadialCamera_Curve.x,
        _OmniRadialCamera_Curve.y,
        _OmniRadialCamera_Curve.z,
        _OmniRadialCamera_Curve.w,
        logicalMantissa,
        logicalExponent);

    // Presentation-eye mode は P-E を直接写像するので、Eye を足して戻す。
    if (_OmniRadialCamera_State.z > 0.5f)
    {
        float3 restoredMantissa;
        float restoredExponent;
        RadialAddExponentVectors(
            logicalMantissa,
            logicalExponent,
            _OmniRadialCamera_EyeRelative.xyz,
            _OmniRadialCamera_EyeRelative.w,
            restoredMantissa,
            restoredExponent);
        logicalMantissa = restoredMantissa;
        logicalExponent = restoredExponent;
    }

    float3 worldMantissa;
    float worldExponent;
    RadialAddExponentVectors(
        logicalMantissa,
        logicalExponent,
        -_OmniRadialCamera_OriginRelative.xyz,
        _OmniRadialCamera_OriginRelative.w,
        worldMantissa,
        worldExponent);
    return worldMantissa * exp2(clamp(worldExponent, -80.0f, 80.0f));
}

// ScreenSpaceShadows.shader の ComputeWorldSpacePosition(uv, deviceDepth, unity_MatrixInvVP) の置き換えです。
float3 OmniRadialScreenShadowsWorldPosition(
    float2 positionSS,
    float depth,
    float4x4 inverseViewProjection)
{
    if (!OmniRadialScreenEnabled())
        return ComputeWorldSpacePosition(positionSS, depth, inverseViewProjection);

    float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(positionSS, depth),
        OmniRadialRawDepthFromNdc(depth), OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    float3 mappedCameraRelative =
        _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
        _OmniRadialCamera_ViewRow1.xyz * mappedView.y +
        _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
    return OmniRadialScreenShadowsReconstructWorldPosition(mappedCameraRelative);
}

#endif
