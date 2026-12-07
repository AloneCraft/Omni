// Earth2 の地表の色と光(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「色と光」)。Earth2Height.hlsl の後に include する。
// 計算は天体座標(+Y 北極、+X 経度 0、+Z 東経 90 度)。物体空間の軸は天体の局所の軸なので、向きはそのまま天体座標。
// 遠く: 地球の画像(昼・夜の街の光・陸と海)。近く(約 20 km より近く): 傾き・高さ・緯度から岩・草・砂・雪を決め、地球の画像の色合いを残してつなぐ。
// 形は粗く、細かさは画素ごとの向き(細部のノイズの傾き)で出す。海は海面にそろえ、波の向き・空の映り込み・太陽の照り返しで描く。
// 大気の値(太陽の向きと強さ、透過率、空の光)は EarthSkyRenderer が global に置く。無ければ描かない(根拠のない照明を出さない)。
#ifndef EARTH2_SURFACE_INCLUDED
#define EARTH2_SURFACE_INCLUDED

// 天候の霧(Earth2Weather が global に置く。x: 地面のすぐ上の霧の消散係数(1/km)、y: その霧の厚さ(地面からの高さ km)、z: 谷の霞の消散係数(1/km)、w: 1 で有効)。
// 今の Earth の霧(EarthHaze.hlsl)は地域の標高がある所だけで効くので、Earth2 では地表の画素が自分で、距離に応じて空の色へ混ぜる(空気遠近)。
float4 _Earth2Fog;
// 地面の濡れ(0〜1)。Earth2Weather が降水の強さから global に置く。0 なら乾いたまま。
float _Earth2Wetness;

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

// 近くの地形の差(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「自然らしさ」)。
// 色の基準は、遠くから近くまで同じ地球の画像の色(day)で、近づいても色相は変えない。近くで足すのは、
// 画像の色に掛ける「明るさ・彩度の倍率」だけ(遠くから近づくと途中で色が変わって見えたため。2026-11-22 利用者の指摘)。
// 倍率は、地球の画像から読み取った緑の濃さ(植生)・乾き・水気と、傾き・高さ・緯度・細部の斑で決める:
//   草原 = 明るく鮮やか / 森 = 暗く細かい斑 / 低木の荒れ地 = 斑のある黄ばみ / 砂漠 = 明るく砂紋の斑 / 湿地 = 暗い /
//   岩山 = 彩度を下げて割れ目の縞 / 雪 = 雪線より上で明るく彩度を下げる(吹きだまり)/ ツンドラ = 彩度を下げる。
// strength(0〜1)は距離で連続的に増える。値は推測を含む初期値。
float3 Earth2NearAlbedo(float3 day, float3 up, float steep, float height, float detail, float strength)
{
    float latitude = degrees(asin(clamp(up.y, -1.0, 1.0)));
    // 雪線: 赤道〜緯度 30 度で 約 6,000 m、緯度 70 度で 約 500 m(実際の地球の雪線の大まかな形。推測を含む値)。
    float snowline = lerp(6000.0, 500.0, smoothstep(30.0, 70.0, abs(latitude)));
    float luminance = max(dot(day, float3(0.2126, 0.7152, 0.0722)), 1.0e-3);
    float green = saturate((day.g - 0.5 * (day.r + day.b)) / luminance * 2.2);
    float dry = saturate((day.r - day.b) / luminance * 0.8) * (1.0 - green);
    float wet = saturate(green * (1.0 - luminance * 1.6));
    float patch = saturate(detail * 1.6 - 0.3);
    float blotch = saturate(abs(detail - 0.5) * 3.2);
    // 明るさの倍率(植生ごと)
    float wForest = smoothstep(0.55, 0.85, green);
    float wGrass = smoothstep(0.25, 0.55, green) * (1.0 - wForest);
    float wDesert = smoothstep(0.35, 0.65, dry);
    float wMarsh = smoothstep(0.45, 0.8, wet) * (1.0 - smoothstep(8.0, 60.0, height));
    float brightness = 1.0;
    brightness *= lerp(1.0, lerp(0.55, 0.85, patch), wForest);
    brightness *= lerp(1.0, lerp(1.05, 1.3, patch), wGrass);
    brightness *= lerp(1.0, lerp(0.9, 1.25, blotch), wDesert);
    brightness *= lerp(1.0, 0.7, wMarsh);
    // 彩度の倍率(1 でそのまま。1 より小さいと灰色へ)
    float saturation = lerp(1.0, 1.25, wGrass * patch);
    // 高い所は樹木が減って荒れ地へ(森林限界は緯度で下がる)。明るく少し彩度を下げる。
    float treeline = lerp(4200.0, 1200.0, smoothstep(25.0, 65.0, abs(latitude)));
    float bare = smoothstep(treeline - 300.0, treeline + 500.0, height);
    brightness *= lerp(1.0, 1.15, bare);
    saturation *= lerp(1.0, 0.75, bare);
    // 岩: 急な斜面は彩度を下げて、割れ目の縞(細かい斑)で明暗をつける。緑が濃い所は苔で覆われて出にくい。
    float rock = smoothstep(0.20 + 0.10 * green, 0.40 + 0.10 * green, steep);
    brightness *= lerp(1.0, 0.7 + 0.6 * blotch, rock);
    saturation *= lerp(1.0, 0.35, rock);
    // ツンドラ: 高緯度は彩度を下げる。
    saturation *= lerp(1.0, 0.7, smoothstep(55.0, 70.0, abs(latitude)));
    // 雪: 雪線より上の緩い斜面で、明るく彩度を下げる(画像の色を基準に、白へ寄せるだけ)。
    float snow = smoothstep(snowline - 250.0, snowline + 250.0, height + 400.0 * (detail - 0.5)) * (1.0 - smoothstep(0.30, 0.50, steep));
    float3 albedo = day * brightness;
    float grey = dot(albedo, float3(0.2126, 0.7152, 0.0722));
    albedo = lerp(float3(grey, grey, grey), albedo, saturation);
    albedo = lerp(albedo, albedo * 0.4 + Earth2SnowAlbedo * 0.6, snow * 0.8);
    // 砂浜: 海岸(高さ 0〜10 m)は明るく彩度を下げる。
    float beach = (1.0 - smoothstep(2.0, 12.0, height)) * (1.0 - rock);
    albedo = lerp(albedo, albedo * 1.2, beach * 0.5);
    // 小さな明暗(落ち葉・石ころ・影の斑)
    albedo *= 0.82 + 0.36 * detail;
    // 画像の色(基準)と、倍率を掛けた色を、距離で連続的に混ぜる。strength = 0 で画像の色そのまま。
    return lerp(day, albedo, strength);
}

// 地表の色。up: 外向きの単位方向、seaFromEye: 海面の高さの点の目からの位置、height: 地面の海面からの高さ(海は 0)、footprint: 1 画素の広さ(m)。
// coarseSlope・vertexSpacing: 頂点で使った細部の波の傾きと細かさ(画素はそれより細かい波だけを足す)。
float3 Earth2SurfaceColor(float3 up, float3 seaFromEye, float3 positionFromEye, float height, float footprint, float3 coarseSlope, float vertexSpacing, float3 character)
{
    float2 uv = EarthUvFromDirection(up);
    float3 day = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * _BaseColor.rgb;
    float land = SAMPLE_TEXTURE2D(_LandMask, sampler_LandMask, uv).r;
    float distance = length(positionFromEye);
    float3 view = -positionFromEye / max(distance, 1.0e-6);
    float near = 1.0 - smoothstep(EARTH2_NEAR_START, EARTH2_NEAR_END, distance);
    // 水: 遠くも近くも、陸と海の画像(陸地マスク)で決める。近くで地面の高さに切り替えると、標高のデータが持たない湖(海抜の高い水面)が、
    // 近づくと陸に変わって色が途中で変わった(2026-11-22)。
    // 湖の水面は、標高のデータでは陸の高さのまま(海抜に水平な面にならない)だが、色だけは水として描く。
    float water = saturate(1.0 - land);
    // 画素の向き: 標高の傾き + 細部のノイズの傾き(1 画素より細かい波は省く)。海は波の傾き。
    float3 noiseSlope = 0;
    float3 gebcoSlope = 0;
    float detail = 0.5;
    if (_Earth2Planet.w > 0.5 && water < 0.999)
    {
        // 色むらは高さの計算の中の波 8(約 78 m)の値を使い回す(1 画素より細かいときは 0 で、色むらも消える)。
        float detailValue;
        noiseSlope = coarseSlope + Earth2FineSlope(seaFromEye, up, footprint, vertexSpacing, coarseSlope, character, detailValue);
        detail = saturate(0.5 + 0.5 * detailValue);
        Earth2GebcoWithSlope(up, gebcoSlope);
    }
    float3 landNormal = normalize(up - (gebcoSlope + noiseSlope));
    // 波の向きは海の画素だけで求める(陸では使わない)。
    float3 waterNormal = water > 0.001 ? normalize(up - Earth2WaveSlope(seaFromEye, up, footprint)) : up;
    float3 normal = normalize(lerp(landNormal, waterNormal, water));
    float steep = 1.0 - saturate(dot(landNormal, up));
    float3 albedo = Earth2NearAlbedo(day, up, steep, max(height, 0.0), detail, near * (1.0 - water));
    // 爆発の跡: 焼けて暗くなる(威力に比例した範囲)。熱の光は照明のあとで足す。
    float blastBurn, blastGlow;
    Earth2BlastHeight(up, blastBurn, blastGlow);
    albedo *= lerp(1.0, 0.12, blastBurn * (1.0 - water));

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
    color += float3(1.0, 0.33, 0.06) * (blastGlow * 3.0 * (1.0 - water));
    // 濡れた地面(雨): 暗くなり(水を含む)、平らで低い所は水たまりのように空と太陽を鏡のように映す。傾いた所は薄い水膜のつやだけ。
    // 近くの陸だけ(遠くは地球の画像のまま、海は別の式)。_Earth2Wetness は Earth2Weather が降水の強さから置く。
    float wet = _Earth2Wetness * near * (1.0 - water);
    if (wet > 0.001)
    {
        float flat01 = smoothstep(0.985, 0.999, dot(landNormal, up));
        float puddle = flat01 * smoothstep(0.45, 0.7, detail) * smoothstep(0.2, 0.7, wet);
        float sheen = 0.25 * wet;
        float gloss = saturate(puddle + sheen);
        float alphaWet = lerp(0.35, 0.05, puddle);
        float alphaWet2 = alphaWet * alphaWet;
        float3 halfWet = normalize(sun + view);
        float nhWet = saturate(dot(normal, halfWet));
        float vhWet = saturate(dot(view, halfWet));
        float denominatorWet = nhWet * nhWet * (alphaWet2 - 1.0) + 1.0;
        float distributionWet = alphaWet2 / (PI * denominatorWet * denominatorWet);
        float visibilityWet = 0.5 / max(nl * sqrt(nv * nv * (1.0 - alphaWet2) + alphaWet2) + nv * sqrt(nl * nl * (1.0 - alphaWet2) + alphaWet2), 1.0e-4);
        float fresnelWet = 0.02 + 0.98 * pow(1.0 - vhWet, 5.0);
        float skyFresnelWet = 0.02 + 0.98 * pow(1.0 - nv, 5.0);
        // 水を含んで暗くなる(つやの分は別に足す)。水たまりでは、元の色を水の下の暗い色へ寄せる。
        color *= lerp(1.0, 0.6, wet * (1.0 - puddle * 0.5));
        color += gloss * (direct * nl * distributionWet * visibilityWet * fresnelWet + skyFresnelWet * skyIrradiance / PI);
    }
    // 夜の街明かりは、太陽が地平線より下の所でだけ光らせる。都市は遠くから見た画像の光で表し、近くは自然の地面のまま。
    float night = smoothstep(0.08, -0.12, dot(up, sun));
    color += SAMPLE_TEXTURE2D(_NightMap, sampler_NightMap, uv).rgb * _NightIntensity * night * (1.0 - 0.8 * near);
    // 天候の霧: 視線に沿う霧の厚さ(地面のすぐ上の層は高さで指数的に薄れ、谷の霞はほぼ一様)から透過率を求め、視線の向きの空の色へ混ぜる。
    if (_Earth2Fog.w > 0.5)
    {
        float distanceKm = distance * 0.001;
        float heightKm = max(height, 0.0) * 0.001;
        // 地面のすぐ上の霧: 厚さ y(km)で 1/e に薄れる層を、目と地面の高さの差で近似(水平に近い視線なら距離 × 係数、真下なら層の厚さ分)
        float layer = _Earth2Fog.x * min(distanceKm, _Earth2Fog.y * 4.0) * exp(-heightKm / max(_Earth2Fog.y, 1.0e-3));
        float valley = _Earth2Fog.z * distanceKm;
        float transmittance = exp(-(layer + valley));
        float3 skyColor = EarthSampleSkyView(-view) * _EarthAtmSun.w;
        color = lerp(skyColor, color, saturate(transmittance));
    }
    return color;
}
#endif
