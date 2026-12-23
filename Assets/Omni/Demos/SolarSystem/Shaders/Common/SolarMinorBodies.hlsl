// SolarSystem の小天体の層（全衛星・準惑星・小惑星・TNO）の共通部分。点（SolarMinorBodyPoints）と軌道線（SolarOrbitLines）が使います。
// 天体ごとの楕円（Unity 軸・メートル・親の中心から、SolarMinorBodySystem が毎フレーム書く）と平均近点角から位置を求め、
// 太陽中心の位置（float）に共有カメラの packet の OriginRelative（world 原点 − 写像の中心）を指数表現で足して、Radial の写像へ通します。
// 遠景の点・軌道線用の float 経路で、選択天体の近景位置精度は保証しません。
// 選択した手続き小天体の近景は SolarSelectedMinorRenderer が Logical 位置から別に描きます。
#ifndef OMNI_SOLAR_MINOR_BODIES_INCLUDED
#define OMNI_SOLAR_MINOR_BODIES_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"

struct SolarMinorBodyGpu
{
    float3 center;      // 楕円の中心（親の中心から）
    float eccentricity;
    float3 axisA;       // 近点方向 × 長半径
    float radius;       // 半径（メートル）
    float3 axisB;       // 軌道面内で 90° 進んだ向き × 短半径
    float parentSlot;   // 親の位置の添字（_SolarMinorParents）
    float4 look;        // x = 種類、y = 絶対等級 H（衛星は 99）、z = アルベド、w = 1 なら描かない（詳しく描く天体と重なる行）
};

StructuredBuffer<SolarMinorBodyGpu> _SolarMinorBodies;
StructuredBuffer<float> _SolarMinorMeanAnomaly;
// 親の太陽中心の位置（Unity 軸・メートル）。0 = 太陽、1..9 = 惑星（SolarBody の値）、10 = 冥王星。
StructuredBuffer<float4> _SolarMinorParents;
// x = 縦の視野の tan(半分)、y = 画面の高さ（画素）、z = 点の最小の大きさ（画素）、w = 明るさの倍率
float4 _SolarMinorView;
// 種類ごとの色（rgb）と、軌道線の濃さ（a）。添字は SolarMinorBodyKind。
float4 _SolarMinorKindColor[8];

float SolarMinorEccentricAnomaly(float meanAnomaly, float e)
{
    float E = e < 0.8f ? meanAnomaly : PI;
    [unroll] for (int i = 0; i < 12; i++)
    {
        E -= (E - e * sin(E) - meanAnomaly) / (1.0f - e * cos(E));
    }
    return E;
}

// 楕円上の離心近点角 E の点の、太陽中心の位置（Unity 軸・メートル）。
float3 SolarMinorWorldAt(SolarMinorBodyGpu body, float anomaly)
{
    float3 parent = _SolarMinorParents[(uint)body.parentSlot].xyz;
    return parent + body.center + body.axisA * cos(anomaly) + body.axisB * sin(anomaly);
}

// 太陽中心の位置を、Radial の写像後の camera-relative の位置へ（共有カメラの packet、OmniVfxRelativeToCameraRelative と同じ式）。
// packet が無効（Radial を使っていないカメラ）なら、Unity のカメラ位置からの差を返します。
float3 SolarMinorCameraRelative(float3 world, out float distanceMeters, out float2 depthPair)
{
    depthPair = float2(0, 0);
    float4 state = OmniRadialCameraStateValue();
    if (state.x <= 0.5f)
    {
        float3 relative = world - _WorldSpaceCameraPos;
        distanceMeters = length(relative);
        return relative;
    }
    float4 origin = OmniRadialCameraOriginRelativeValue();
    float3 mantissa;
    float exponent;
    RadialAddExponentVectors(world, 0.0f, origin.xyz, origin.w, mantissa, exponent);
    float4 curve = OmniRadialCameraCurveValue();
    float4 eye = OmniRadialCameraEyeRelativeValue();
    bool presentationEye = state.z > 0.5f;
    bool fixedComparisonEye = state.z < -0.5f;
    if (presentationEye)
    {
        float3 corrected;
        float correctedExponent;
        RadialAddExponentVectors(mantissa, exponent, -eye.xyz, eye.w, corrected, correctedExponent);
        mantissa = corrected;
        exponent = correctedExponent;
    }
    distanceMeters = length(mantissa) * exp2(exponent);
    RadialMapSample objectSample = RadialSampleRelativeExponent(mantissa, exponent, curve.y, curve.w);
    RadialMapSample eyeSample = RadialSampleRelativeExponent(
        presentationEye ? float3(0, 0, 0) : eye.xyz, eye.w,
        fixedComparisonEye ? OMNI_RADIAL_MODE_IDENTITY : curve.y,
        fixedComparisonEye ? 0.0f : curve.w);
    float3 mapped = objectSample.mappedRelative - eyeSample.mappedRelative;
    if (OmniH2Active(_RadialGlobal_LinearDepthRange))
    {
        float3 relative = mantissa;
        float e = exponent;
        if (!presentationEye)
            RadialAddExponentVectors(mantissa, exponent, -eye.xyz, eye.w, relative, e);
        float eyeDepth = -dot(OmniRadialCameraViewRow2Value().xyz, relative) * RadialExp2Finite(e);
        // Undo radial scaling in perspective interpolation before encoding the line's depth.
        float weight = length(mapped) / max(length(relative) * RadialExp2Finite(e), 1e-30f);
        depthPair = float2(eyeDepth * weight, weight);
    }
    return mapped;
}

float SolarMinorAttachmentDepth(float2 depthPair, float rasterDepth)
{
    if (!OmniH2Active(_RadialGlobal_LinearDepthRange) || OmniRadialCameraStateValue().x <= 0.5f)
        return rasterDepth;
    float eye = depthPair.x / max(depthPair.y, 1e-30f);
    clip(eye - _RadialGlobal_LogicalNearClip);
    clip(_RadialGlobal_LogicalFarClip - eye);
    return OmniH2EncodeEye(eye, 0, _RadialGlobal_LinearDepthRange);
}

float4 SolarMinorClip(float3 cameraRelative)
{
    if (OmniRadialCameraStateValue().x <= 0.5f)
    {
        return mul(UNITY_MATRIX_VP, float4(cameraRelative + _WorldSpaceCameraPos, 1.0f));
    }
    // 共有カメラの packet の視線の行列（材質ごとの _RadialGlobal_* ではなく）で view へ回します。
    float3 view = float3(
        dot(OmniRadialCameraViewRow0Value().xyz, cameraRelative),
        dot(OmniRadialCameraViewRow1Value().xyz, cameraRelative),
        dot(OmniRadialCameraViewRow2Value().xyz, cameraRelative));
    return mul(UNITY_MATRIX_P, float4(view, 1.0f));
}

#endif
