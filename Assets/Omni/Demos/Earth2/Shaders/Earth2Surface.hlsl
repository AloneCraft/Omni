// Earth2 の地表の色と光(Docs/Plans/0.2.0/Earth2Design.md の「色と光」)。Earth2Height.hlsl の後に include する。
// 計算は天体座標(+Y 北極、+X 経度 0、+Z 東経 90 度)。物体空間の軸は天体の局所の軸なので、向きはそのまま天体座標。
// 遠く: 地球の画像(昼・夜の街の光・陸と海)。近く(約 20 km より近く): 傾き・高さ・緯度から岩・草・砂・雪を決め、地球の画像の色合いを残してつなぐ。
// 形は粗く、細かさは画素ごとの向き(細部のノイズの傾き)で出す。海は海面にそろえ、波の向き・空の映り込み・太陽の照り返しで描く。
// 大気の値(太陽の向きと強さ、透過率、空の光)は EarthSkyRenderer が global に置く。無ければ描かない(根拠のない照明を出さない)。
#ifndef EARTH2_SURFACE_INCLUDED
#define EARTH2_SURFACE_INCLUDED

TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
TEXTURE2D(_NightMap);  SAMPLER(sampler_NightMap);
TEXTURE2D(_LandMask);  SAMPLER(sampler_LandMask);

#include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthFrame.hlsl"
#include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAtmosphere.hlsl"
#include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthClouds.hlsl"

// 近くの材質の色(リニアの反射率。推測を含む初期値)。
static const float3 Earth2RockAlbedo = float3(0.20, 0.185, 0.17);
static const float3 Earth2SnowAlbedo = float3(0.80, 0.82, 0.85);
static const float3 Earth2SandAlbedo = float3(0.42, 0.37, 0.27);
// 近くの材質へ切り替える距離(m)。これより遠くは地球の画像のまま。
#define EARTH2_NEAR_START 8000.0
#define EARTH2_NEAR_END 20000.0

// 診断の色: 段で色相、区画ごとに明るさを変える(区画の境と段の分かれ方を見るため)。
float3 Earth2DebugTileColor(float level, float tileHash)
{
    float hue = frac(level * 0.161);
    float3 rgb = saturate(abs(frac(hue + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
    return rgb * lerp(0.55, 1.0, tileHash);
}

// 波 octave の座標(目の端数 + 回転した目からの差 / 波長)と、その回転(R^octave)。
float3 Earth2OctavePoint(int octave, float3 seaFromEye, out float3x3 rotation)
{
    rotation = float3x3(1, 0, 0, 0, 1, 0, 0, 0, 1);
    for (int i = 0; i < octave; i++) rotation = mul(Earth2Rotation, rotation);
    float wavelength = EARTH2_LONGEST_WAVELENGTH * exp2(-(float)octave);
    return _Earth2OctaveEye[octave].xyz + mul(rotation, seaFromEye) / wavelength;
}

// 海の波の傾き(地面に沿う)。波長 約 39 m と 約 9.8 m の 2 つ(波 9 と 11 の座標を使い回す)を時刻で流す。1 画素より細かい波は足さない。
float3 Earth2WaveSlope(float3 seaFromEye, float3 up, float footprint)
{
    float3 slope = 0;
    [unroll] for (int k = 0; k < 2; k++)
    {
        int octave = k == 0 ? 9 : 11;
        float wavelength = EARTH2_LONGEST_WAVELENGTH * exp2(-(float)octave);
        float weight = saturate(log2(wavelength / max(footprint, 1.0e-3)) - 1.0);
        if (weight <= 0.0) continue;
        float3x3 rotation;
        float3 c = Earth2OctavePoint(octave, seaFromEye, rotation) + float3(0.11, 0.0, 0.07) * _Time.y * (k == 0 ? 0.25 : 0.6);
        float3 gradient;
        Earth2Noise(c, gradient);
        float3 g = mul(gradient, rotation) / wavelength;
        g -= up * dot(g, up);
        slope += g * (wavelength * 0.04) * weight;
    }
    return slope;
}

// 近くの材質: 傾き(steep = 1 − 法線·鉛直)・海面からの高さ・緯度から、岩・雪・砂の割合を決め、草地は地球の画像の色のまま。
float3 Earth2NearAlbedo(float3 day, float3 up, float steep, float height, float detail)
{
    // 雪線: 赤道〜緯度 30 度で 約 6,000 m、緯度 70 度で 約 500 m(実際の地球の雪線の大まかな形。推測を含む値)。
    // (lerp(5200, 700, |sin 緯度|^1.5) では北緯 28 度で 約 3,800 m になり、ヒマラヤの 5,000 m の谷が一面の雪になった。
    //  5,800 m・緯度 25 度からでも、乾いたチベット高原(5,000〜5,700 m)が一面の雪になった)
    float latitude = degrees(asin(clamp(up.y, -1.0, 1.0)));
    float snowline = lerp(6000.0, 500.0, smoothstep(30.0, 70.0, abs(latitude)));
    float rock = smoothstep(0.22, 0.42, steep);
    float snow = smoothstep(snowline - 250.0, snowline + 250.0, height + 400.0 * detail) * (1.0 - smoothstep(0.30, 0.50, steep));
    float sand = (1.0 - smoothstep(2.0, 12.0, height)) * (1.0 - rock);
    // 地球の画像の色合い(明るさをそろえた色)を岩と砂に少し残す(遠くの色とつながるように)。
    float luminance = max(dot(day, float3(0.2126, 0.7152, 0.0722)), 1.0e-3);
    float3 tint = clamp(day / luminance, 0.5, 1.6);
    float3 albedo = day;
    albedo = lerp(albedo, Earth2SandAlbedo * lerp(1.0, tint, 0.3), sand);
    albedo = lerp(albedo, Earth2RockAlbedo * lerp(1.0, tint, 0.25), rock);
    albedo = lerp(albedo, Earth2SnowAlbedo, snow);
    return albedo * (0.82 + 0.36 * detail);
}

// 地表の色。up: 外向きの単位方向、seaFromEye: 海面の高さの点の目からの位置、height: 地面の海面からの高さ(海は 0)、footprint: 1 画素の広さ(m)。
// coarseSlope・vertexSpacing: 頂点で使った細部の波の傾きと細かさ(画素はそれより細かい波だけを足す)。
float3 Earth2SurfaceColor(float3 up, float3 seaFromEye, float3 positionFromEye, float height, float footprint, float3 coarseSlope, float vertexSpacing)
{
    float2 uv = EarthUvFromDirection(up);
    float3 day = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * _BaseColor.rgb;
    float land = SAMPLE_TEXTURE2D(_LandMask, sampler_LandMask, uv).r;
    float distance = length(positionFromEye);
    float3 view = -positionFromEye / max(distance, 1.0e-6);
    float near = 1.0 - smoothstep(EARTH2_NEAR_START, EARTH2_NEAR_END, distance);
    // 海: 遠くは陸と海の画像、近くは地面の高さで決める(標高のデータは海を 0 m で持つ。陸の 30 m 未満は細部を足さないので、0.5 m 以下を海とみなす)。
    float water = lerp(saturate(1.0 - land), height <= 0.5 ? 1.0 : 0.0, near);
    // 画素の向き: 標高の傾き + 細部のノイズの傾き(1 画素より細かい波は省く)。海は波の傾き。
    float3 noiseSlope = 0;
    float3 gebcoSlope = 0;
    float detail = 0.5;
    if (_Earth2Planet.w > 0.5 && water < 0.999)
    {
        // 色むらは高さの計算の中の波 8(約 78 m)の値を使い回す(1 画素より細かいときは 0 で、色むらも消える)。
        float detailValue;
        noiseSlope = coarseSlope + Earth2FineSlope(seaFromEye, up, footprint, vertexSpacing, coarseSlope, detailValue);
        detail = saturate(0.5 + 0.5 * detailValue);
        Earth2GebcoWithSlope(up, gebcoSlope);
    }
    float3 landNormal = normalize(up - (gebcoSlope + noiseSlope));
    // 波の向きは海の画素だけで求める(陸では使わない)。
    float3 waterNormal = water > 0.001 ? normalize(up - Earth2WaveSlope(seaFromEye, up, footprint)) : up;
    float3 normal = normalize(lerp(landNormal, waterNormal, water));
    float steep = 1.0 - saturate(dot(landNormal, up));
    float3 albedo = lerp(day, Earth2NearAlbedo(day, up, steep, max(height, 0.0), detail), near * (1.0 - water));

    float3 sun = normalize(_EarthAtmSun.xyz);
    // 透過率の表は地表より上で定義されるので、少しだけ上の点で引く。
    float3 litKm = up * (_EarthAtmPlanet.x + max(height, 0.0) * 0.001 + 0.001);
    float irradiance = _EarthAtmSun.w;
    float nl = saturate(dot(normal, sun));
    float nv = saturate(dot(normal, view));
    float3 direct = irradiance * EarthSunTransmittance(litKm, sun);
    direct *= EarthCloudShadow(litKm, footprint * 0.001);
    float3 skyIrradiance = irradiance * EarthSampleSkyIrradiance(up, sun);
    // 空からの光は、面の向きで見える空の割合を掛ける。地面からの照り返しは、周りの反射率をこの画素の反射率で代える(今の Earth と同じ考え方)。
    float skyView = 0.5 + 0.5 * dot(normal, up);
    float surrounding = clamp(dot(albedo, float3(0.2126, 0.7152, 0.0722)), 0.04, 0.9);
    float3 bounce = surrounding * (direct * saturate(dot(up, sun)) + skyIrradiance) * (1.0 - skyView);
    float3 color = albedo * (direct * nl + skyIrradiance * skyView + bounce) / PI;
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
    // 夜の街明かりは、太陽が地平線より下の所でだけ光らせる。都市は遠くから見た画像の光で表し、近くは自然の地面のまま。
    float night = smoothstep(0.08, -0.12, dot(up, sun));
    color += SAMPLE_TEXTURE2D(_NightMap, sampler_NightMap, uv).rgb * _NightIntensity * night * (1.0 - 0.8 * near);
    return color;
}
#endif
