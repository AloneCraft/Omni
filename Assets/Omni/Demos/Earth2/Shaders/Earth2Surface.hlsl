// Earth2 の地表の色と光(段階 1: 遠くから見た地球の画像と、今の Earth と同じ物理の値の光)。
// 計算は天体座標(+Y 北極、+X 経度 0、+Z 東経 90 度)で行う。物体空間の軸は天体の局所の軸なので、向きはそのまま天体座標。
// 大気の値(太陽の向きと強さ、透過率、空の光)は EarthSkyRenderer が global に置く。無ければ描かない(根拠のない照明を出さない)。
#ifndef EARTH2_SURFACE_INCLUDED
#define EARTH2_SURFACE_INCLUDED

TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
TEXTURE2D(_NightMap);  SAMPLER(sampler_NightMap);
TEXTURE2D(_LandMask);  SAMPLER(sampler_LandMask);

#include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthFrame.hlsl"
#include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAtmosphere.hlsl"
#include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthClouds.hlsl"

// 診断の色: 段で色相、区画ごとに明るさを変える(区画の境と段の分かれ方を見るため)。
float3 Earth2DebugTileColor(float level, float tileHash)
{
    float hue = frac(level * 0.161);
    float3 rgb = saturate(abs(frac(hue + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
    return rgb * lerp(0.55, 1.0, tileHash);
}

// up: 外向きの単位方向、view: 目へ向かう単位方向、pixelKm: 1 画素の広さ(km。雲の影のぼかしに使う)。
float3 Earth2SurfaceColor(float3 up, float3 view, float pixelKm)
{
    float2 uv = EarthUvFromDirection(up);
    float3 day = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * _BaseColor.rgb;
    float land = SAMPLE_TEXTURE2D(_LandMask, sampler_LandMask, uv).r;
    float3 sun = normalize(_EarthAtmSun.xyz);
    float3 normal = up;
    float water = saturate(1.0 - land);
    // 透過率の表は地表より上で定義されるので、少しだけ上の点で引く。
    float3 litKm = up * (_EarthAtmPlanet.x + 0.001);
    float irradiance = _EarthAtmSun.w;
    float nl = saturate(dot(normal, sun));
    float nv = saturate(dot(normal, view));
    float3 direct = irradiance * EarthSunTransmittance(litKm, sun);
    direct *= EarthCloudShadow(litKm, pixelKm);
    float3 skyIrradiance = irradiance * EarthSampleSkyIrradiance(up, sun);
    float3 color = day * (direct * nl + skyIrradiance) / PI;
    // 海: 荒れた水面の鏡面反射(GGX)と空の映り込み(今の Earth と同じ式)。
    if (water > 0.001)
    {
        float alpha = max(_OceanRoughness, 0.02);
        float alpha2 = alpha * alpha;
        float3 halfVector = normalize(sun + view);
        float nh = saturate(dot(normal, halfVector));
        float vh = saturate(dot(view, halfVector));
        float denominator = nh * nh * (alpha2 - 1.0) + 1.0;
        float distribution = alpha2 / (PI * denominator * denominator);
        float visibility = 0.5 / max(nl * sqrt(nv * nv * (1.0 - alpha2) + alpha2) + nv * sqrt(nl * nl * (1.0 - alpha2) + alpha2), 1.0e-4);
        float fresnel = 0.02 + 0.98 * pow(1.0 - vh, 5.0);
        color += water * direct * nl * distribution * visibility * fresnel;
        float skyFresnel = 0.02 + 0.98 * pow(1.0 - nv, 5.0);
        color += water * skyFresnel * skyIrradiance / PI;
    }
    // 夜の街明かりは、太陽が地平線より下の所でだけ光らせる。
    float night = smoothstep(0.08, -0.12, dot(up, sun));
    color += SAMPLE_TEXTURE2D(_NightMap, sampler_NightMap, uv).rgb * _NightIntensity * night;
    return color;
}
#endif
