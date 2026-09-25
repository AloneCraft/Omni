// EarthToMoon2の大気モデル(P6)。合成(AtmosphereComposite)、LUT生成(AtmosphereLut)、地表(EarthSurfaceLit)が共有します。
// 単位はkm。Rayleigh・Mie(晴れた海洋性大気)・オゾンの単一散乱に、多重散乱LUT(Hillaire 2020)の2次以上の散乱を足します。
// C#の参照実装EarthToMoon2AtmosphereModelと同じ定数・式を使い、テストで一致を確認します。
//
// 透過率LUT(256x64): Bruneton(2017)の写像で、半径rと天頂角の余弦muから大気上端までの透過率を引きます。
//     地面に当たる向き(地平線より下)は定義しません。太陽が地平線の下なら呼び出し側で0にします。
// SkyView LUT(192x108): カメラ位置ごとの空の放射輝度(太陽円盤なし、太陽の放射照度倍率を掛ける前)。
//     横は太陽との方位差(0〜180度、空は太陽を含む面で左右対称)、縦は仰角で、地平線付近に解像度を寄せます(Hillaire 2020)。
// 多重散乱LUT(32x32): 横は太陽の天頂角の余弦、縦は高度。2次散乱の等方近似 L2 と、無限次への等比級数 1/(1-f_ms) の積 Ψ_ms です(Hillaire 2020)。
//     散乱係数を掛けると、その点で全方向へ等方に散る多重散乱の放射輝度(太陽の放射照度倍率を掛ける前)になります。
#ifndef E2_ATMOSPHERE_COMMON_INCLUDED
#define E2_ATMOSPHERE_COMMON_INCLUDED

static const float3 E2RayleighScattering = float3(5.802e-3, 13.558e-3, 33.1e-3);
static const float E2MieScattering = 2.0e-3;
static const float E2MieAbsorption = 0.22e-3;
static const float3 E2OzoneAbsorption = float3(0.650e-3, 1.881e-3, 0.085e-3);
static const float E2MieG = 0.8;
#define E2_TRANSMITTANCE_WIDTH 256
#define E2_TRANSMITTANCE_HEIGHT 64
#define E2_SKYVIEW_WIDTH 192
#define E2_SKYVIEW_HEIGHT 108
#define E2_MULTISCATTERING_SIZE 32

// xyz: 太陽への方向(Logicalワールド軸)、w: 太陽の放射照度倍率
float4 _E2AtmSun;
// x: 地表半径(km)、y: 大気上端半径(km)、z: 多重散乱LUTの地面の反射率、w: 遠方を解析交点へ置き換える距離(km)
float4 _E2AtmPlanet;
// xyz: 地球中心から見たカメラ位置(km、Logicalワールド軸)、w: 1で有効(このカメラの値が設定済み)
float4 _E2AtmCamera;
TEXTURE2D(_E2TransmittanceLut);
TEXTURE2D(_E2SkyViewLut);
TEXTURE2D(_E2MultiScatteringLut);
SAMPLER(sampler_E2LinearClamp);

float2 E2RaySphere(float3 origin, float3 direction, float radius)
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

void E2Density(float height, out float rayleigh, out float mie, out float ozone)
{
    rayleigh = exp(-max(height, 0) / 8.0);
    mie = exp(-max(height, 0) / 1.2);
    ozone = max(0, 1 - abs(height - 25.0) / 15.0);
}

float3 E2Extinction(float height)
{
    float r, m, o;
    E2Density(height, r, m, o);
    return E2RayleighScattering * r + (E2MieScattering + E2MieAbsorption) * m + E2OzoneAbsorption * o;
}

float E2HenyeyGreenstein(float mu, float g)
{
    float g2 = g * g;
    return (1 - g2) / (4 * PI * pow(max(1 + g2 - 2 * g * mu, 1e-4), 1.5));
}

float E2RayleighPhase(float mu)
{
    return 3.0 / (16.0 * PI) * (1 + mu * mu);
}

// ── 透過率LUTの写像(Bruneton 2017) ──
float2 E2TransmittanceUv(float r, float mu)
{
    float rg = _E2AtmPlanet.x;
    float rt = _E2AtmPlanet.y;
    float h = sqrt(rt * rt - rg * rg);
    float rho = sqrt(max(r * r - rg * rg, 0));
    float discriminant = r * r * (mu * mu - 1) + rt * rt;
    float d = max(-r * mu + sqrt(max(discriminant, 0)), 0);
    float dMin = rt - r;
    float dMax = rho + h;
    float xMu = (d - dMin) / max(dMax - dMin, 1e-6);
    float xR = rho / h;
    float2 size = float2(E2_TRANSMITTANCE_WIDTH, E2_TRANSMITTANCE_HEIGHT);
    return 0.5 / size + float2(xMu, xR) * (1 - 1 / size);
}

void E2TransmittanceRMu(float2 uv, out float r, out float mu)
{
    float2 size = float2(E2_TRANSMITTANCE_WIDTH, E2_TRANSMITTANCE_HEIGHT);
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    float rg = _E2AtmPlanet.x;
    float rt = _E2AtmPlanet.y;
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
float3 E2SunTransmittance(float3 p, float3 sun)
{
    float r = length(p);
    float mu = dot(p / r, sun);
    float2 ground = E2RaySphere(p, sun, _E2AtmPlanet.x);
    if (ground.x > 0)
    {
        return 0;
    }
    if (r > _E2AtmPlanet.y)
    {
        float2 top = E2RaySphere(p, sun, _E2AtmPlanet.y);
        if (top.x < 0)
        {
            return 1;
        }
        p += sun * top.x;
        r = _E2AtmPlanet.y;
        mu = dot(p / r, sun);
    }
    return SAMPLE_TEXTURE2D_LOD(_E2TransmittanceLut, sampler_E2LinearClamp, E2TransmittanceUv(r, mu), 0).rgb;
}

// ── SkyView LUTの写像 ──
// カメラの局所座標: up=地球中心からの向き、forward=太陽の方位(水平成分)。
void E2SkyFrame(float3 camera, float3 sun, out float3 up, out float3 forward, out float3 right)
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

float2 E2SkyViewUv(float r, float3 direction, float3 up, float3 forward, float3 right)
{
    // 幾何学的な地平線の仰角(地上ではわずかに負)。
    float horizon = -acos(clamp(_E2AtmPlanet.x / r, -1, 1));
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
    float2 size = float2(E2_SKYVIEW_WIDTH, E2_SKYVIEW_HEIGHT);
    return 0.5 / size + float2(u, v) * (1 - 1 / size);
}

float3 E2SkyViewDirection(float2 uv, float r, float3 up, float3 forward, float3 right)
{
    float2 size = float2(E2_SKYVIEW_WIDTH, E2_SKYVIEW_HEIGHT);
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    // 幾何学的な地平線の仰角(地上ではわずかに負)。
    float horizon = -acos(clamp(_E2AtmPlanet.x / r, -1, 1));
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
float3 E2SampleSkyView(float3 direction)
{
    if (_E2AtmCamera.w < 0.5)
    {
        return 0;
    }
    float3 up, forward, right;
    E2SkyFrame(_E2AtmCamera.xyz, normalize(_E2AtmSun.xyz), up, forward, right);
    float r = max(length(_E2AtmCamera.xyz), _E2AtmPlanet.x + 0.001);
    float2 uv = E2SkyViewUv(r, direction, up, forward, right);
    return SAMPLE_TEXTURE2D_LOD(_E2SkyViewLut, sampler_E2LinearClamp, uv, 0).rgb;
}

// ── 多重散乱LUTの写像 ──
float2 E2MultiScatteringUv(float r, float muS)
{
    float2 x = float2(muS * 0.5 + 0.5, saturate((r - _E2AtmPlanet.x) / (_E2AtmPlanet.y - _E2AtmPlanet.x)));
    float size = E2_MULTISCATTERING_SIZE;
    return 0.5 / size + x * (1 - 1 / size);
}

void E2MultiScatteringRMu(float2 uv, out float r, out float muS)
{
    float size = E2_MULTISCATTERING_SIZE;
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    muS = x.x * 2 - 1;
    // 地表と上端ちょうどは交点計算が不安定なので、10mだけ内側にします。
    r = clamp(_E2AtmPlanet.x + x.y * (_E2AtmPlanet.y - _E2AtmPlanet.x), _E2AtmPlanet.x + 0.01, _E2AtmPlanet.y - 0.01);
}

float3 E2SampleMultiScattering(float3 p, float3 sun)
{
    float r = length(p);
    return SAMPLE_TEXTURE2D_LOD(_E2MultiScatteringLut, sampler_E2LinearClamp, E2MultiScatteringUv(r, dot(p / r, sun)), 0).rgb;
}

// originからdirectionへ[start,end](km)を積分した、散乱光(太陽倍率前)と透過率。steps回のレイマーチです。
void E2IntegrateScattering(float3 origin, float3 direction, float start, float end, int steps, out float3 light, out float3 transmittance)
{
    float3 sun = normalize(_E2AtmSun.xyz);
    float mu = dot(direction, sun);
    float phaseR = E2RayleighPhase(mu);
    float phaseM = E2HenyeyGreenstein(mu, E2MieG);
    float dt = (end - start) / steps;
    transmittance = 1;
    light = 0;
    for (int i = 0; i < steps; i++)
    {
        float t = start + dt * (i + 0.5);
        float3 p = origin + direction * t;
        float height = length(p) - _E2AtmPlanet.x;
        float r, m, o;
        E2Density(height, r, m, o);
        float3 extinction = E2RayleighScattering * r + (E2MieScattering + E2MieAbsorption) * m + E2OzoneAbsorption * o;
        float3 sunT = E2SunTransmittance(p, sun);
        float3 single = (E2RayleighScattering * r * phaseR + E2MieScattering * m * phaseM) * sunT;
        // 2次以上の散乱(多重散乱LUT)。地面に遮られた点でも、周りの空からの光で明るさが残ります。
        float3 multiple = (E2RayleighScattering * r + E2MieScattering * m) * E2SampleMultiScattering(p, sun);
        float3 stepT = exp(-extinction * dt);
        light += transmittance * (single + multiple) * (1 - stepT) / max(extinction, 1e-6);
        transmittance *= stepT;
    }
}

#endif
