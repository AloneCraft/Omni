// Asteria の地表と構造物の照明（ForwardLit だけ）。影は作らず、主星の直射・空の光・地面の照り返し・夜の灯りで表します。
// 惑星は実行時に手続き生成し、Radial は頂点の位置だけを変えるので、ライトマップや APV は使えません。照明の値は物理の座標（天体座標）で決めます。
// 単位は地表のシェーダーと同じ放射輝度の約束（反射率 × 照度、大気の外の主星が白い面に真上から当たると 1）。
// 大気の LUT（AsteriaAtmosphere.hlsl。太陽の放射照度倍率 π を掛ける前の値）とは、主星の照度 1 ↔ 大気の倍率 π で対応します。
// 使う側は AsteriaCommon.hlsl の後に読みます。
#ifndef ASTERIA_LIGHTING_INCLUDED
#define ASTERIA_LIGHTING_INCLUDED

#include "Assets/Omni/Demo/Asteria/Shaders/Common/AsteriaAtmosphere.hlsl"

// 名所の灯り（x = 金の縁の灯り、y = 窓の灯り。AsteriaShading が書く。エンディングで物語が変える）。都市の窓（近景と遠景）も y を掛けます。
float4 _AsteriaLandmarkGlow;

// 地面の平均の反射率（砂と舗装と屋根。照り返しに使う）
static const float AsteriaGroundAlbedo = 0.25;
// 夜の環境光の色（星明かりと衛星の光。_AsteriaParams.z の倍率で掛ける）
static const float3 AsteriaNightTint = float3(0.70, 0.80, 1.00);

// 大気の LUT（透過率・多重散乱・天空照度）ができているか。Edit Mode や大気の無い Scene では近似へ戻ります。
bool AsteriaAtmLightingReady()
{
    return _AsteriaAtmLighting.x > 0.5;
}

// 主星の直射の放射照度（反射率を掛ける前）。planet は惑星の中心からの位置（m、天体座標）、l は主星の向き。
// 大気を通る分だけ弱まり、地平線の近くでは長い道のりで橙になり、地面に遮られると 0（衛星は惑星の影で 0）。
float3 AsteriaSunIrradiance(float3 planet, float3 l)
{
    float3 sun = _AsteriaSunColor.rgb * _AsteriaSunDirection.w;
    if (AsteriaAtmLightingReady())
    {
        sun *= AsteriaAtmSunTransmittance(planet * 0.001, l);
    }
    return sun;
}

// 主星の直射の外で受ける光（反射率を掛ける前）。n は面の法線、up は天体の中心から外向き、l は主星の向き、
// planet は惑星の中心からの位置（m）、sunIrradiance は AsteriaSunIrradiance の値、atmosphere は空の光の倍率（惑星 1、大気の無い衛星 0）。
// 空の光は上向きの面ほど（天空照度 LUT。昼は青、夕暮れと薄明は弱い青紫）、地面の照り返しは下向きの面ほど受けます（半球の近似）。
// 定数の環境光だけだと、日の当たらない壁が直射の 1/25 になり、大気の色が乗って紺の板に見えました。
float3 AsteriaAmbientIrradiance(float3 n, float3 up, float3 l, float3 planet, float3 sunIrradiance, float atmosphere)
{
    float nu = dot(n, up);
    float3 sky;
    if (AsteriaAtmLightingReady())
    {
        sky = AsteriaAtmSampleSkyIrradiance(planet * 0.001, l) * _AsteriaSunDirection.w;
    }
    else
    {
        sky = _AsteriaSunColor.rgb * _AsteriaSunDirection.w * float3(0.15, 0.17, 0.20) * saturate(dot(up, l) + 0.1);
    }
    float3 bounce = AsteriaGroundAlbedo * (sunIrradiance * saturate(dot(up, l)) + sky);
    return (sky * (0.5 + 0.5 * nu) + bounce * (0.5 - 0.5 * nu)) * atmosphere + AsteriaNightTint * _AsteriaParams.z;
}

// 鏡のような面（水・ガラス・金）に映る放射輝度（主星の円盤は除く。照り返しは直射の鏡面反射が描く）。direction は反射の向き（天体座標）。
// 上へ向く反射は空: カメラが大気の中なら SkyView LUT（カメラの位置の空。近くの面には正しい）、外なら天空照度の平均（一様な空: 放射輝度 = 照度 / π）。
// 下へ向く反射（上から見下ろした壁）は、照らされた地面（平均の反射率）を映します。空のままにすると、見下ろした壁が明るく浮きました。
// 夜は星明かりの環境光だけ。
float3 AsteriaSkyReflection(float3 direction, float3 up, float3 l, float3 planet)
{
    float3 night = AsteriaNightTint * _AsteriaParams.z;
    if (!AsteriaAtmLightingReady())
    {
        return night;
    }
    float elevation = dot(direction, up);
    float3 d = elevation < 0.02 ? normalize(direction + (0.02 - elevation) * up) : direction;
    float3 average = AsteriaAtmSampleSkyIrradiance(planet * 0.001, l) * _AsteriaSunDirection.w;
    float3 sky = average;
    if (_AsteriaAtmCamera.w > 0.5 && length(_AsteriaAtmCamera.xyz) < _AsteriaAtmPlanet.y)
    {
        sky = AsteriaAtmSampleSkyView(d) * PI * _AsteriaSunDirection.w;
    }
    float3 ground = AsteriaGroundAlbedo * (AsteriaSunIrradiance(planet, l) * saturate(dot(up, l)) + average);
    return lerp(ground, sky, smoothstep(-0.05, 0.02, elevation)) + night;
}

// 名所（スパイア・名所の塔）を夜に足元から照らし上げる投光の色と強さ（反射率に掛ける放射照度）。
static const float3 AsteriaFloodlightColor = float3(1.0, 0.86, 0.68);
static const float AsteriaFloodlight = 1.4;

// 夜の灯りの点き具合（0..1）。主星が地平線の 7° 上で点き始め、地平線の 4.6° 下で全部点く。
// 昼に灯りを残すと、稼働する区が明るい四角と縁取りとして地面に浮きました。
float AsteriaLightsOn(float3 up, float3 l)
{
    return 1.0 - smoothstep(-0.08, 0.12, dot(up, l));
}

// ── 都市の窓の灯り（近景の壁 AsteriaStructurePass と遠景のラスタ AsteriaCityPlanOverlay が同じ定義を使う。SCALE-1） ──
// 窓の区画（幅 6 m の柱間 × 階 4.5 m）。階の間の腰壁 1.5 m は光らない。点く窓の割合は平均 22%（建物ごと・階ごとにばらつくが平均は変えない）。
static const float2 AsteriaCityWindowCell = float2(6.0, 4.5);
static const float AsteriaCityWindowSpandrel = 1.5;
static const float AsteriaCityWindowLit = 0.22;
static const float AsteriaCityWindowGain = 1.2;

// 窓の灯りの色（線形 sRGB）。warmth 0 = 2700 K（暖かい白熱色）、1 = 5000 K（昼白色）。地区の用途で寄せ、窓ごとに揺らす。
float3 AsteriaWindowColor(float warmth)
{
    return lerp(float3(1.0, 0.40, 0.10), float3(1.0, 0.77, 0.62), saturate(warmth));
}

// 壁の面積あたりの窓の灯りの平均（材質の灯りの強さ 1、名所の窓の灯り _AsteriaLandmarkGlow.y を掛ける前）。遠景のラスタが使う。
float3 AsteriaCityWindowAverage(float warmth)
{
    float glass = 1.0 - AsteriaCityWindowSpandrel / AsteriaCityWindowCell.y;
    return AsteriaWindowColor(warmth) * AsteriaCityWindowLit * glass * AsteriaCityWindowGain;
}

// 街路の灯り（舗装の地面の発光）、線の灯り（幹線・運河の岸・回廊の縁）、駅前広場の灯りの色と強さ（地表の emission の単位）。
// 線を 1.6・広場を線と同じ白にした版は、支線の駅（1 km ごとの格子）の広場が白い四角の並びとして窓の灯りの 80 倍に光りました。
static const float3 AsteriaStreetLightColor = float3(1.0, 0.62, 0.30);
static const float AsteriaStreetLight = 0.15;
static const float3 AsteriaLineLightColor = float3(0.85, 0.90, 1.00);
static const float AsteriaLineLight = 0.5;
static const float AsteriaPlazaLight = 0.2;

// ラスタの灯りの層（G 線、A 駅前広場）から、地面の灯り（emission の単位）。
float3 AsteriaCityGroundLights(float4 cityLights)
{
    return AsteriaLineLightColor * AsteriaLineLight * cityLights.g + AsteriaStreetLightColor * AsteriaPlazaLight * cityLights.a;
}

#endif
