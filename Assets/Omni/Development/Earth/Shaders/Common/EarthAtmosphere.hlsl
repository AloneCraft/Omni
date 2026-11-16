// 地球の大気モデル。合成(EarthSky)、LUT 生成(EarthAtmosphereLut)、地表(EarthTerrain)が共有します。
// 単位は km。座標は地球の天体座標(+Y 北極、+X 経度 0、+Z 東経 90 度)で、原点は地球の中心。
// Rayleigh・Mie(晴れた海洋性大気)・オゾンの単一散乱に、多重散乱 LUT(Hillaire 2020)の 2 次以上の散乱を足します。
// C# の参照実装 EarthAtmosphereModel と同じ定数・式を使い、テストで一致を確認します。
//
// 透過率 LUT(256x64): Bruneton(2017)の写像で、半径 r と天頂角の余弦 mu から大気上端までの透過率を引きます。
//     地面に当たる向き(地平線より下)は定義しません。太陽が地平線の下なら呼び出し側で 0 にします。
// SkyView LUT(192x108): カメラ位置ごとの空の放射輝度(太陽円盤なし、太陽の放射照度を掛ける前)。
//     横は太陽との方位差(0〜180 度、空は太陽を含む面で左右対称)、縦は仰角で、地平線付近に解像度を寄せます(Hillaire 2020)。
// 多重散乱 LUT(32x32): 横は太陽の天頂角の余弦、縦は高度。2 次散乱の等方近似 L2 と、無限次への等比級数 1/(1-f_ms) の積 Ψ_ms です。
// 天空照度 LUT(64x2): 横は太陽の天頂角の余弦。地表の水平な面が空から受ける放射照度(太陽の放射照度を掛ける前)。
// ブラウザ版(WebGPU)でも補間して読めるよう、LUT は全て 16 bit 浮動小数にします(32 bit 浮動小数は補間できない)。
#ifndef EARTH_ATMOSPHERE_COMMON_INCLUDED
#define EARTH_ATMOSPHERE_COMMON_INCLUDED

static const float3 EarthRayleighScattering = float3(5.802e-3, 13.558e-3, 33.1e-3);
static const float EarthMieScattering = 2.0e-3;
static const float EarthMieAbsorption = 0.22e-3;
static const float3 EarthOzoneAbsorption = float3(0.650e-3, 1.881e-3, 0.085e-3);
static const float EarthMieG = 0.8;
#define EARTH_TRANSMITTANCE_WIDTH 256
#define EARTH_TRANSMITTANCE_HEIGHT 64
#define EARTH_SKYVIEW_WIDTH 192
#define EARTH_SKYVIEW_HEIGHT 108
#define EARTH_MULTISCATTERING_SIZE 32

// xyz: 太陽への方向(天体座標)、w: 太陽の放射照度(大気の外で、光に垂直な面が受ける値)。地表と空が同じ値を使います。
float4 _EarthAtmSun;
// x: 地表半径(km)、y: 大気上端半径(km)、z: 多重散乱LUTの地面の反射率、w: 遠方を解析交点へ置き換える距離(km)
float4 _EarthAtmPlanet;
// xyz: 地球中心から見たカメラ位置(km、天体座標)、w: 1で有効(このカメラの値が設定済み)
float4 _EarthAtmCamera;
TEXTURE2D(_EarthTransmittanceLut);
TEXTURE2D(_EarthSkyViewLut);
TEXTURE2D(_EarthMultiScatteringLut);
SAMPLER(sampler_EarthLinearClamp);
TEXTURE2D(_EarthSkyIrradianceLut);
// ワールドの向きを天体座標へ回す行(地球の回転の逆)。
float4 _EarthBodyRow0;
float4 _EarthBodyRow1;
float4 _EarthBodyRow2;
#define EARTH_IRRADIANCE_WIDTH 64

float3 EarthWorldToBody(float3 direction)
{
    return float3(dot(_EarthBodyRow0.xyz, direction), dot(_EarthBodyRow1.xyz, direction), dot(_EarthBodyRow2.xyz, direction));
}

// 大気の値が設定済みか(設定前は地表半径が 0)。
bool EarthAtmosphereReady()
{
    return _EarthAtmPlanet.x > 1.0;
}

float2 EarthRaySphere(float3 origin, float3 direction, float radius)
{
    float b = dot(origin, direction);
    float c = dot(origin, origin) - radius * radius;
    float h = b * b - c;
    if (h < 0)
    {
        return float2(-1, -1);
    }
    h = sqrt(h);
    return float2(-b - h, -b + h);
}

void EarthDensity(float height, out float rayleigh, out float mie, out float ozone)
{
    rayleigh = exp(-max(height, 0) / 8.0);
    mie = exp(-max(height, 0) / 1.2);
    ozone = max(0, 1 - abs(height - 25.0) / 15.0);
}

float3 EarthExtinction(float height)
{
    float r, m, o;
    EarthDensity(height, r, m, o);
    return EarthRayleighScattering * r + (EarthMieScattering + EarthMieAbsorption) * m + EarthOzoneAbsorption * o;
}

float EarthHenyeyGreenstein(float mu, float g)
{
    float g2 = g * g;
    return (1 - g2) / (4 * PI * pow(max(1 + g2 - 2 * g * mu, 1e-4), 1.5));
}

float EarthRayleighPhase(float mu)
{
    return 3.0 / (16.0 * PI) * (1 + mu * mu);
}

// ── 透過率LUTの写像(Bruneton 2017) ──
float2 EarthTransmittanceUv(float r, float mu)
{
    float rg = _EarthAtmPlanet.x;
    float rt = _EarthAtmPlanet.y;
    float h = sqrt(rt * rt - rg * rg);
    float rho = sqrt(max(r * r - rg * rg, 0));
    float discriminant = r * r * (mu * mu - 1) + rt * rt;
    float d = max(-r * mu + sqrt(max(discriminant, 0)), 0);
    float dMin = rt - r;
    float dMax = rho + h;
    float xMu = (d - dMin) / max(dMax - dMin, 1e-6);
    float xR = rho / h;
    float2 size = float2(EARTH_TRANSMITTANCE_WIDTH, EARTH_TRANSMITTANCE_HEIGHT);
    return 0.5 / size + float2(xMu, xR) * (1 - 1 / size);
}

void EarthTransmittanceRMu(float2 uv, out float r, out float mu)
{
    float2 size = float2(EARTH_TRANSMITTANCE_WIDTH, EARTH_TRANSMITTANCE_HEIGHT);
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    float rg = _EarthAtmPlanet.x;
    float rt = _EarthAtmPlanet.y;
    float h = sqrt(rt * rt - rg * rg);
    float rho = h * x.y;
    r = sqrt(rho * rho + rg * rg);
    float dMin = rt - r;
    float dMax = rho + h;
    float d = dMin + x.x * (dMax - dMin);
    mu = 1;
    if (d > 0)
    {
        mu = clamp((h * h - rho * rho - d * d) / (2 * r * d), -1, 1);
    }
}

// 点(地球中心からの位置、km)から方向sunへの透過率。地面に遮られると0、大気の外で大気を通らない向きは1です。
float3 EarthSunTransmittance(float3 p, float3 sun)
{
    float r = length(p);
    float mu = dot(p / r, sun);
    float2 ground = EarthRaySphere(p, sun, _EarthAtmPlanet.x);
    if (ground.x > 0)
    {
        return 0;
    }
    if (r > _EarthAtmPlanet.y)
    {
        float2 top = EarthRaySphere(p, sun, _EarthAtmPlanet.y);
        if (top.x < 0)
        {
            return 1;
        }
        p += sun * top.x;
        r = _EarthAtmPlanet.y;
        mu = dot(p / r, sun);
    }
    return SAMPLE_TEXTURE2D_LOD(_EarthTransmittanceLut, sampler_EarthLinearClamp, EarthTransmittanceUv(r, mu), 0).rgb;
}

// ── SkyView LUTの写像 ──
// カメラの局所座標: up=地球中心からの向き、forward=太陽の方位(水平成分)。
void EarthSkyFrame(float3 camera, float3 sun, out float3 up, out float3 forward, out float3 right)
{
    up = normalize(camera);
    float3 horizontal = sun - up * dot(sun, up);
    if (dot(horizontal, horizontal) < 1e-8)
    {
        horizontal = float3(1, 0, 0);
        if (abs(up.y) < 0.9)
        {
            horizontal = float3(0, 1, 0);
        }
        horizontal -= up * dot(horizontal, up);
    }
    forward = normalize(horizontal);
    right = cross(up, forward);
}

float2 EarthSkyViewUv(float r, float3 direction, float3 up, float3 forward, float3 right)
{
    // 幾何学的な地平線の仰角(地上ではわずかに負)。
    float horizon = -acos(clamp(_EarthAtmPlanet.x / r, -1, 1));
    float elevation = asin(clamp(dot(direction, up), -1, 1));
    float v;
    if (elevation >= horizon)
    {
        float coord = (elevation - horizon) / (0.5 * PI - horizon);
        v = 0.5 + 0.5 * sqrt(saturate(coord));
    }
    else
    {
        float coord = (horizon - elevation) / (horizon + 0.5 * PI);
        v = 0.5 - 0.5 * sqrt(saturate(coord));
    }
    float2 flat = float2(dot(direction, forward), abs(dot(direction, right)));
    float azimuth = atan2(flat.y, flat.x);
    float u = azimuth / PI;
    float2 size = float2(EARTH_SKYVIEW_WIDTH, EARTH_SKYVIEW_HEIGHT);
    return 0.5 / size + float2(u, v) * (1 - 1 / size);
}

float3 EarthSkyViewDirection(float2 uv, float r, float3 up, float3 forward, float3 right)
{
    float2 size = float2(EARTH_SKYVIEW_WIDTH, EARTH_SKYVIEW_HEIGHT);
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    // 幾何学的な地平線の仰角(地上ではわずかに負)。
    float horizon = -acos(clamp(_EarthAtmPlanet.x / r, -1, 1));
    float elevation;
    if (x.y >= 0.5)
    {
        float coord = (x.y - 0.5) * 2;
        elevation = horizon + coord * coord * (0.5 * PI - horizon);
    }
    else
    {
        float coord = (0.5 - x.y) * 2;
        elevation = horizon - coord * coord * (horizon + 0.5 * PI);
    }
    float azimuth = x.x * PI;
    float c = cos(elevation);
    return up * sin(elevation) + (forward * cos(azimuth) + right * sin(azimuth)) * c;
}

// 空の放射輝度(太陽の放射照度倍率を掛ける前)。カメラ位置の設定がなければ0を返します。
float3 EarthSampleSkyView(float3 direction)
{
    if (_EarthAtmCamera.w < 0.5)
    {
        return 0;
    }
    float3 up, forward, right;
    EarthSkyFrame(_EarthAtmCamera.xyz, normalize(_EarthAtmSun.xyz), up, forward, right);
    float r = max(length(_EarthAtmCamera.xyz), _EarthAtmPlanet.x + 0.001);
    float2 uv = EarthSkyViewUv(r, direction, up, forward, right);
    return SAMPLE_TEXTURE2D_LOD(_EarthSkyViewLut, sampler_EarthLinearClamp, uv, 0).rgb;
}

// ── 多重散乱LUTの写像 ──
float2 EarthMultiScatteringUv(float r, float muS)
{
    float2 x = float2(muS * 0.5 + 0.5, saturate((r - _EarthAtmPlanet.x) / (_EarthAtmPlanet.y - _EarthAtmPlanet.x)));
    float size = EARTH_MULTISCATTERING_SIZE;
    return 0.5 / size + x * (1 - 1 / size);
}

void EarthMultiScatteringRMu(float2 uv, out float r, out float muS)
{
    float size = EARTH_MULTISCATTERING_SIZE;
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    muS = x.x * 2 - 1;
    // 地表と上端ちょうどは交点計算が不安定なので、10mだけ内側にします。
    r = clamp(_EarthAtmPlanet.x + x.y * (_EarthAtmPlanet.y - _EarthAtmPlanet.x), _EarthAtmPlanet.x + 0.01, _EarthAtmPlanet.y - 0.01);
}

float3 EarthSampleMultiScattering(float3 p, float3 sun)
{
    float r = length(p);
    return SAMPLE_TEXTURE2D_LOD(_EarthMultiScatteringLut, sampler_EarthLinearClamp, EarthMultiScatteringUv(r, dot(p / r, sun)), 0).rgb;
}

// originからdirectionへ[start,end](km)を積分した、散乱光(太陽倍率前)と透過率。steps回のレイマーチです。
void EarthIntegrateScattering(float3 origin, float3 direction, float start, float end, int steps, out float3 light, out float3 transmittance)
{
    float3 sun = normalize(_EarthAtmSun.xyz);
    float mu = dot(direction, sun);
    float phaseR = EarthRayleighPhase(mu);
    float phaseM = EarthHenyeyGreenstein(mu, EarthMieG);
    float dt = (end - start) / steps;
    transmittance = 1;
    light = 0;
    for (int i = 0; i < steps; i++)
    {
        float t = start + dt * (i + 0.5);
        float3 p = origin + direction * t;
        float height = length(p) - _EarthAtmPlanet.x;
        float r, m, o;
        EarthDensity(height, r, m, o);
        float3 extinction = EarthRayleighScattering * r + (EarthMieScattering + EarthMieAbsorption) * m + EarthOzoneAbsorption * o;
        float3 sunT = EarthSunTransmittance(p, sun);
        float3 single = (EarthRayleighScattering * r * phaseR + EarthMieScattering * m * phaseM) * sunT;
        // 2次以上の散乱(多重散乱LUT)。地面に遮られた点でも、周りの空からの光で明るさが残ります。
        float3 multiple = (EarthRayleighScattering * r + EarthMieScattering * m) * EarthSampleMultiScattering(p, sun);
        float3 stepT = exp(-extinction * dt);
        light += transmittance * (single + multiple) * (1 - stepT) / max(extinction, 1e-6);
        transmittance *= stepT;
    }
}

// ── 天空照度 LUT の写像 ──
float2 EarthSkyIrradianceUv(float muS)
{
    float size = EARTH_IRRADIANCE_WIDTH;
    return float2(0.5 / size + (muS * 0.5 + 0.5) * (1 - 1 / size), 0.5);
}

// 地表の水平な面が空から受ける放射照度(太陽の放射照度を掛ける前)。up は地表の外向きの単位方向。
float3 EarthSampleSkyIrradiance(float3 up, float3 sun)
{
    return SAMPLE_TEXTURE2D_LOD(_EarthSkyIrradianceLut, sampler_EarthLinearClamp, EarthSkyIrradianceUv(dot(up, sun)), 0).rgb;
}

#endif
