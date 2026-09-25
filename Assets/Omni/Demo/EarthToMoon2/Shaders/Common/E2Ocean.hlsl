// EarthToMoon2の海面(P5)。地表(海抜0)をそのまま海面として、EarthSurfaceLitのForwardLitで水の画素だけを塗り替えます。
// 形状は変えません(頂点変位なし)。海専用のPlanetSurfaceLodを追加すると、低高度のLOD崩れとCPU予算が2倍になるためです。
//
// 波: 貿易風7m/s(東風、波は西へ進む)のPierson-Moskowitzスペクトルから、波長60〜0.5mのGerstner波16本の法線を解析的に求めます。
//     島座標(E2IslandSurfaceのposition、精度はmm)が有効な範囲(島から40km以内)だけで使います。
// 粗さ: 画素より細かい波は法線から外し、その傾きの分散を粗さへ移します(ちらつき防止)。解像しない細かい波の分散は
//     Cox-Munk(平均二乗傾き0.003+0.00512U=0.039)との差として一定値を足します。遠方や島座標が無効な画素は全分散になります。
// 礁湖: 礁に守られるので波の振幅を下げます。
// 泡: 汀線の寄せ波、礁の砕波、白波(Gerstnerのヤコビアン)。
// 空の映り込み: EarthSurfaceLitが大気のSkyView LUTをフレネル反射で足します(LUTの基準がないカメラだけE2OceanSkyApproxの近似色)。
#ifndef E2_OCEAN_INCLUDED
#define E2_OCEAN_INCLUDED

#define E2_OCEAN_WAVES 16
#define E2_OCEAN_GRAVITY 9.81
#define E2_OCEAN_WIND_SPEED 7.0
// 解像しない細かい波の平均二乗傾き(Cox-Munk 0.039から、16本の波の分0.017を引いたもの)。
#define E2_OCEAN_UNRESOLVED_MSS 0.022

struct E2OceanSurface
{
    float3 normalWS;
    float smoothness;
    float foam;
};

float E2OceanHash(float n)
{
    return frac(sin(n * 12.9898) * 43758.5453);
}

// 波番号iの波長(m)、振幅(m)、進行方向(島座標の東・北)。Pierson-Moskowitzの帯域積分で振幅を決めます。
void E2OceanWave(int i, out float wavelength, out float amplitude, out float2 direction)
{
    const float shortest = 0.5;
    const float longest = 60.0;
    float ratio = shortest / longest;
    float t = (float)i / (E2_OCEAN_WAVES - 1);
    wavelength = longest * pow(ratio, t);
    float halfStep = 0.5 / (E2_OCEAN_WAVES - 1);
    float lo = longest * pow(ratio, t + halfStep);
    float hi = longest * pow(ratio, t - halfStep);
    float g = E2_OCEAN_GRAVITY;
    float w = sqrt(2.0 * PI * g / wavelength);
    float w1 = sqrt(2.0 * PI * g / hi);
    float w2 = sqrt(2.0 * PI * g / lo);
    float wp = 0.877 * g / E2_OCEAN_WIND_SPEED;
    float spectrum = 8.1e-3 * g * g / pow(w, 5.0) * exp(-1.25 * pow(wp / w, 4.0));
    amplitude = sqrt(2.0 * spectrum * (w2 - w1));
    // 東風(波は西へ)。方向は±45度に散らし、隣り合う波で左右に振ります。
    float spread = (E2OceanHash(i + 1.7) - 0.5) * 1.57;
    float angle = PI + spread;
    direction = float2(cos(angle), sin(angle));
}

// island: 島座標(東、北、海抜)。footprint: 画素1つが覆う水平距離(m)。shelter: 1で外洋、0で完全に守られた礁湖。
E2OceanSurface E2EvaluateOcean(float3 island, float footprint, bool valid, float shelter, float3 geometricNormal, float time)
{
    E2OceanSurface o = (E2OceanSurface)0;
    o.normalWS = geometricNormal;
    float resolvedMss = 0.0;
    float totalMss = 0.0;
    float3 slope = 0.0; // (dh/dE, dh/dN, 1-ヤコビアン補正)
    float fold = 0.0;
    float amplitudeScale = lerp(0.25, 1.0, shelter);
    [unroll]
    for (int i = 0; i < E2_OCEAN_WAVES; i++)
    {
        float wavelength, amplitude;
        float2 direction;
        E2OceanWave(i, wavelength, amplitude, direction);
        amplitude *= amplitudeScale;
        float k = 2.0 * PI / wavelength;
        float ka = k * amplitude;
        totalMss += ka * ka * 0.5;
        // 波長が画素6つ分より細かい波は法線から外し、分散を粗さへ移します。
        float weight = 0.0;
        if (valid)
        {
            weight = saturate((wavelength / max(footprint, 1e-4) - 6.0) / 6.0);
        }
        resolvedMss += weight * ka * ka * 0.5;
        if (weight > 0.0)
        {
            float speed = sqrt(E2_OCEAN_GRAVITY / k);
            // 位相は周期で割った小数部で持ち、40km先でもfloatの精度を保ちます。
            float cycles = frac(dot(direction, island.xy) / wavelength - time * speed / wavelength);
            float theta = cycles * 2.0 * PI;
            float c = cos(theta);
            float s = sin(theta);
            float steepness = 0.6;
            slope.xy += weight * direction * ka * c;
            fold += weight * steepness * ka * s;
        }
    }
    float3 east = _E2IslandEast.xyz;
    float3 north = _E2IslandNorth.xyz;
    float3 n = normalize(geometricNormal * (1.0 - fold) - east * slope.x - north * slope.y);
    o.normalWS = n;
    float mss = max(totalMss - resolvedMss, 0.0) + E2_OCEAN_UNRESOLVED_MSS * lerp(0.4, 1.0, shelter);
    // GGXの平均二乗傾きはα²なので、α=√mss、知覚粗さ=√α。
    float alpha = sqrt(mss);
    o.smoothness = 1.0 - sqrt(alpha);
    // 白波: 波頭が折れかける(ヤコビアンが小さい)所だけ。風速7m/sではまばらです。
    o.foam = smoothstep(0.35, 0.6, fold) * shelter;
    return o;
}

// 空の近似放射輝度(主光源の色と強さに比例)。SkyView LUTの基準位置がないカメラ(Scene Viewなど)だけで使います。
float3 E2OceanSkyApprox(float3 direction, float3 up, float3 sunDirection, float3 sunColor)
{
    float elevation = saturate(dot(direction, up));
    float sunElevation = saturate(dot(sunDirection, up) * 3.0 + 0.1);
    float3 horizon = float3(0.55, 0.68, 0.85);
    float3 zenith = float3(0.16, 0.32, 0.72);
    float3 sky = lerp(horizon, zenith, sqrt(elevation));
    return sky * sunColor * sunElevation * 0.35;
}

float E2FoamNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = E2OceanHash(dot(i, float2(1.0, 57.0)));
    float b = E2OceanHash(dot(i + float2(1.0, 0.0), float2(1.0, 57.0)));
    float c = E2OceanHash(dot(i + float2(0.0, 1.0), float2(1.0, 57.0)));
    float d = E2OceanHash(dot(i + float2(1.0, 1.0), float2(1.0, 57.0)));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// 汀線の寄せ波と礁の砕波の泡(0〜1)。ground: 島の高さテクスチャの海抜、coral: サンゴのマスク。
// outer: 外洋側の礁の縁で1(近くに深い外洋がある所)。うねりが砕けるのは礁の外縁だけで、礁の上の内側は穏やかです。
// footprint: 画素1つが覆う水平距離(m)。泡の粒(0.4〜1.4m)は画素が大きくなるにつれて平均へ寄せ、寄せ波と砕波の帯(数十m幅)より
// 画素が大きい遠方(20〜80m)では泡を消します。遠方では高さテクスチャの粗いmipの平均水深が寄せ波の範囲に入り、
// 粒のノイズが画素ごとにばらついて、水平線の近くの外洋に灰色の点(映り込みのない泡に雲の影が掛かったもの)が並びました。
float E2ShoreFoam(float3 island, float ground, float coral, float outer, float footprint, float time)
{
    float fade = 1.0 - smoothstep(20.0, 80.0, footprint);
    if (fade <= 0.0)
    {
        return 0.0;
    }
    // 島座標は最大±40kmなので、ノイズの座標は周期で折り返してfloatの精度を保ちます。
    float2 p = frac(island.xy / 512.0) * 512.0;
    float grain = E2FoamNoise(p * 0.7) * 0.6 + E2FoamNoise(p * 2.3) * 0.4;
    grain = lerp(grain, 0.5, smoothstep(0.5, 3.0, footprint));
    // 寄せ波: 汀線の少し沖(海抜-0.6〜0m)を、約9秒周期で前後する帯として描きます。
    float surge = 0.5 + 0.5 * sin(time * 0.7 + E2FoamNoise(p * 0.05) * 6.0);
    float line_ = smoothstep(-0.7, -0.05 - 0.45 * surge, ground) * (1.0 - smoothstep(-0.05, 0.05, ground));
    float shore = line_ * smoothstep(0.35, 0.7, grain);
    // 礁の砕波: 浅い礁の上(海抜-1.2〜0m、サンゴ)で、うねりの到来に合わせて強まります。
    float set = 0.5 + 0.5 * sin(time * 0.45 + p.x * 0.02);
    float reef = outer * smoothstep(0.4, 0.8, coral) * smoothstep(-1.4, -0.4, ground) * smoothstep(0.45 - 0.25 * set, 0.8, grain);
    return saturate(shore + reef) * fade;
}

// 礁の外縁の重み。周囲4方向・距離60mに深い外洋(-15mより深い)があれば1です。浅い礁の画素でだけ呼びます。
float E2OuterReef(float3 island)
{
    float half_ = _IslandParams.x;
    float deepest = 0.0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float angle = i * (PI * 0.5);
        float2 p = island.xy + float2(cos(angle), sin(angle)) * 60.0;
        float2 uv = p / (2.0 * half_) + 0.5;
        float h = _IslandParams.y + SAMPLE_TEXTURE2D_LOD(_IslandHeight, sampler_IslandAlbedo, uv, 0).r * _IslandParams.z;
        deepest = min(deepest, h);
    }
    return smoothstep(-8.0, -15.0, deepest);
}

#endif
