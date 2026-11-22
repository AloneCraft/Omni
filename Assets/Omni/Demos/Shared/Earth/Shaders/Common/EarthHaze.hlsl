// 谷にたまる霞と、山の影を通る太陽の光の筋(R4)。EarthSky.shader の合成で、大気の後・雲の前に重ねる。
// 霞は地域の実在の標高がある所だけに置き、低い所ほど濃い(谷底の高さより上は、高さの尺度ごとに 1/e)。
// 霞の各点は、太陽の光(山の影と、太陽までの大気の透過率を掛ける)と空の光で照らす。山の影に入った霞が暗く、入らない霞が明るいので、
// 太陽の向きに光の筋が出る(筋を別に描くことはしない)。
// 使う側は EarthAtmosphere.hlsl と EarthRegion.hlsl を先に読む。
#ifndef EARTH_HAZE_INCLUDED
#define EARTH_HAZE_INCLUDED

// x: 谷底の消散係数(1/km)、y: 谷底の高さ(km)、z: 高さの尺度(km)、w: 1 で有効(EarthSkyRenderer が置く)
float4 _EarthHaze;
// 地面のすぐ上の層。x: 地面での消散係数(1/km)、y: 地面からの高さの尺度(km)。切り替えは _EarthHaze.w と同じ(EarthSkyRenderer が置く)。
float4 _EarthGroundHaze;

#define EARTH_HAZE_MAX_KM 40.0
#define EARTH_HAZE_STEPS 40
// 目の近くを等間隔にする区間の数と長さ(km)
#define EARTH_HAZE_NEAR_STEPS 8
#define EARTH_HAZE_NEAR_STEP_KM 0.025
// 霞の粒の散乱の向きの偏り(前へ強く散る)と、光を吸わずに散らす割合
#define EARTH_HAZE_G 0.65
#define EARTH_HAZE_ALBEDO 0.9

// 画素ごとのずらしの値(0〜1。Jimenez の interleaved gradient noise)。pixel: 画面の画素の位置。
float EarthHazeJitter(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

bool EarthHazeEnabled()
{
    return _EarthHaze.w > 0.5 && EarthRegionEnabled();
}

// 霞の消散係数(1/km)。p: 地球の中心からの km(天体座標)。
float EarthHazeDensity(float3 p)
{
    float3 up = normalize(p);
    float2 ll = EarthLatitudeLongitude(up);
    float weight = EarthRegionWeight(ll.x, ll.y);
    if (weight <= 0.0)
    {
        return 0.0;
    }
    float altitude = length(p) - _EarthAtmPlanet.x;
    float ground = EarthRegionHeightAt(ll.x, ll.y) * 0.001;
    // 地面のすぐ上の層(地面からの高さで薄くなる)。地面の高さは地域の標高の格子(約 90 m)で、見えている地面とは数 m〜数十 m ずれる。
    // 格子より下の点も地面の濃さにする(0 にすると、目の高さの点が格子の下に入る所で、霞が消えたり急に濃くなったりする)。
    float nearGround = _EarthGroundHaze.y > 0.0 ? _EarthGroundHaze.x * exp(-max(0.0, altitude - ground) / _EarthGroundHaze.y) : 0.0;
    if (altitude < ground)
    {
        return weight * nearGround;
    }
    // 谷の霞(低い所ほど濃い)
    float valley = _EarthHaze.x * exp(-max(0.0, altitude - _EarthHaze.y) / _EarthHaze.z);
    return weight * (valley + nearGround);
}

// 霞の点から太陽が見えるか(0〜1)。地面の山の影(EarthRegionSunShadow)の軽い版: 100 m から約 30 km まで 20 歩(1.35 倍ずつ)。
// (12 歩・1.6 倍ずつでは、遠くの 1 歩が 6 km になって尾根を飛び越え、光の筋がぼやけた)
float EarthHazeSunVisibility(float3 p, float3 sun)
{
    float radius = _EarthAtmPlanet.x;
    float visibility = 1.0;
    float d = 0.1;
    [loop]
    for (int i = 0; i < 20; i++)
    {
        float3 q = p + sun * d;
        float2 ll = EarthLatitudeLongitude(normalize(q));
        if (EarthRegionWeight(ll.x, ll.y) <= 0.0)
        {
            break;
        }
        float above = (length(q) - radius) - EarthRegionHeightAt(ll.x, ll.y) * 0.001;
        visibility = min(visibility, saturate(above / (0.02 + d * 0.01) * 0.5 + 0.5));
        if (visibility <= 0.0)
        {
            break;
        }
        d *= 1.35;
    }
    return visibility;
}

// 目(origin、km)から向き(direction)へ endKm までの霞。inscatter: 霞が目へ散らす光(太陽の放射照度を掛けた後)、transmittance: 霞の透過率。
// 調べる点は目の近くほど細かくする(距離の 2 乗で並べる)。jitter(0〜1、画素ごとに変える)で区間の中の調べる位置をずらし、
// 山の影の境目が区間ごとの段々の縞にならないようにする(ずらしの粒は、隣の画素と平均されて目立たない細かさ)。
void EarthIntegrateHaze(float3 origin, float3 direction, float endKm, float3 sun, float jitter, out float3 inscatter, out float transmittance)
{
    inscatter = float3(0, 0, 0);
    transmittance = 1.0;
    if (!EarthHazeEnabled())
    {
        return;
    }
    float maxKm = min(endKm, EARTH_HAZE_MAX_KM);
    if (maxKm <= 0.0)
    {
        return;
    }
    float mu = dot(direction, sun);
    // 前へ強く散る粒と、どの向きにも散る分を混ぜる(太陽の側だけが光る霞にしない)
    float phase = lerp(EarthHenyeyGreenstein(mu, EARTH_HAZE_G), 1.0 / (4.0 * PI), 0.35);
    float previous = 0.0;
    [loop]
    for (int i = 0; i < EARTH_HAZE_STEPS; i++)
    {
        // 区間の端: 目の近くは 25 m 刻み(8 区間 = 200 m)、その先は距離の 2 乗で 40 km まで並べる。
        // 2 乗だけでは、目の高さの森で最初の区間が 40〜400 m になり、1 つの調べる点が山の影の内外に落ちるたびに、
        // 画素ごとに白く光る塊(木の間が真っ白)になった(2026-11-20、利用者の指摘)。
        float t;
        if (i < EARTH_HAZE_NEAR_STEPS)
        {
            t = EARTH_HAZE_NEAR_STEP_KM * (i + 1.0);
        }
        else
        {
            float s = (i + 1.0 - EARTH_HAZE_NEAR_STEPS) / (EARTH_HAZE_STEPS - EARTH_HAZE_NEAR_STEPS);
            float nearEnd = EARTH_HAZE_NEAR_STEP_KM * EARTH_HAZE_NEAR_STEPS;
            t = nearEnd + (maxKm - nearEnd) * s * s;
        }
        t = min(t, maxKm);
        float dt = t - previous;
        if (dt <= 0.0)
        {
            break;
        }
        float mid = previous + jitter * dt;
        previous = t;
        float3 p = origin + direction * mid;
        float sigma = EarthHazeDensity(p);
        if (sigma <= 0.0)
        {
            continue;
        }
        float3 up = normalize(p);
        float3 sunLight = EarthSunTransmittance(p, sun) * EarthHazeSunVisibility(p, sun) * phase;
        // 空の光: 水平な面の照度を、どの向きにも散る分(1/4π)で
        float3 skyLight = EarthSampleSkyIrradiance(up, sun) / (4.0 * PI);
        float stepTransmittance = exp(-sigma * dt);
        // 1 区間の中で減る分も含めた散乱(区間の光 × (1 − 区間の透過率))
        inscatter += transmittance * (1.0 - stepTransmittance) * EARTH_HAZE_ALBEDO * (sunLight + skyLight);
        transmittance *= stepTransmittance;
        if (transmittance < 0.01)
        {
            break;
        }
    }
    inscatter *= _EarthAtmSun.w;
}

#endif
