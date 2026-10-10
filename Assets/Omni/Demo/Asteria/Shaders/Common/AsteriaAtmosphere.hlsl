// アステリアの大気モデル。合成（AsteriaAtmosphereComposite）と LUT 生成（AsteriaAtmosphereLut）が共有します。
// EarthToMoon の E2AtmosphereCommon.hlsl の複製で（デモどうしはコードを共有しない）、大気の濃さを寸法表から変えられるようにしました。
// 単位は km。Rayleigh・Mie・オゾンの単一散乱に、多重散乱 LUT（Hillaire 2020）の 2 次以上の散乱を足します。
// 大気の濃さ（_AsteriaAtmDensity）: x = Rayleigh のスケールハイト、y = Mie のスケールハイト（km）、z = 地表の密度の地球比。
// 散乱係数は地球の海面の値（Bruneton と Hillaire の値）に地表の密度の比を掛けます。
//
// 透過率 LUT（256x64）: Bruneton（2017）の写像で、半径 r と天頂角の余弦 mu から大気上端までの透過率を引きます。
// SkyView LUT（192x108）: カメラ位置ごとの空の放射輝度（太陽円盤なし、太陽の放射照度倍率を掛ける前）。
//     横は太陽との方位差（0〜180度、空は太陽を含む面で左右対称）、縦は仰角で、地平線付近に解像度を寄せます（Hillaire 2020）。
// 多重散乱 LUT（32x32）: 横は太陽の天頂角の余弦、縦は高度。Ψ_ms = L2 / (1 - f_ms)（Hillaire 2020）。
// 天空照度 LUT（64x16）: 横は太陽の天頂角の余弦、縦は高度。水平な面が上の半球の空から受ける放射照度 ∫ L cosθ dω（太陽の放射照度倍率を掛ける前、
//     多重散乱を含む）。地表と構造物の照明（AsteriaLighting.hlsl）が、空の光（昼の青、夕暮れと薄明の色）に使います。
// ブラックホール（第 2 の光源、赤橙。_AsteriaBlackHoleLight）: 透過率・多重散乱・天空照度の LUT は光源の天頂角の余弦だけを軸にするので、ブラックホールの向きでそのまま引きます。
//     SkyView LUT だけは光源の方位を軸にする（空は光源を含む面で左右対称）ので、ブラックホールの向きで作る 2 枚目（96x54、20 段）を持ちます（AsteriaAtmosphereLut の Pass 4）。
//     夜の空は光が弱く滑らかで、光源（円盤の像）も 29° と広いので、主星の SkyView（192x108、30 段）の約 1/6 の手間で足ります。
//     空気遠近（AsteriaAtmIntegrateScattering）は、同じレイマーチで主星とブラックホールの散乱を足します。散乱では光源を円盤の像の中心の点とみなします。
#ifndef ASTERIA_ATM_ATMOSPHERE_COMMON_INCLUDED
#define ASTERIA_ATM_ATMOSPHERE_COMMON_INCLUDED

static const float3 AsteriaAtmRayleighScattering = float3(5.802e-3, 13.558e-3, 33.1e-3);
static const float AsteriaAtmMieScattering = 2.0e-3;
static const float AsteriaAtmMieAbsorption = 0.22e-3;
static const float3 AsteriaAtmOzoneAbsorption = float3(0.650e-3, 1.881e-3, 0.085e-3);
static const float AsteriaAtmMieG = 0.8;
#define ASTERIA_ATM_TRANSMITTANCE_WIDTH 256
#define ASTERIA_ATM_TRANSMITTANCE_HEIGHT 64
#define ASTERIA_ATM_SKYVIEW_WIDTH 192
#define ASTERIA_ATM_SKYVIEW_HEIGHT 108
#define ASTERIA_ATM_MULTISCATTERING_SIZE 32
#define ASTERIA_ATM_IRRADIANCE_WIDTH 64
#define ASTERIA_ATM_IRRADIANCE_HEIGHT 16
#define ASTERIA_ATM_SKYVIEW_BH_WIDTH 96
#define ASTERIA_ATM_SKYVIEW_BH_HEIGHT 54

// xyz: 太陽への方向（Logical ワールド軸 = 天体座標）、w: 太陽の放射照度倍率
float4 _AsteriaAtmSun;
// x: Rayleigh のスケールハイト（km）、y: Mie のスケールハイト（km）、z: 地表の密度の地球比、w: 未使用
float4 _AsteriaAtmDensity;
// x: 地表半径(km)、y: 大気上端半径(km)、z: 多重散乱LUTの地面の反射率、w: 遠方を解析交点へ置き換える距離(km)
float4 _AsteriaAtmPlanet;
// xyz: 惑星の中心から見たカメラ位置（km、Logical ワールド軸）、w: 1 で有効（このカメラの値が設定済み）
float4 _AsteriaAtmCamera;
TEXTURE2D(_AsteriaAtmTransmittanceLut);
TEXTURE2D(_AsteriaAtmSkyViewLut);
TEXTURE2D(_AsteriaAtmMultiScatteringLut);
TEXTURE2D(_AsteriaAtmIrradianceLut);
// x: 1 なら透過率・多重散乱・天空照度の LUT ができていて、地表と構造物の照明がそれを使える（AsteriaAtmosphere が書く）
float4 _AsteriaAtmLighting;
SAMPLER(sampler_AsteriaAtmLinearClamp);
// ブラックホールの光（第 2 の光源。AsteriaShading が毎フレーム書く。大気の無い所の照明も使うので、大気の値とは別に置く）。
// xyz: 円盤の像の中心へ向かう単位方向（天体座標）、w: 広がった光源の角半径（rad）
float4 _AsteriaBlackHoleLight;
// rgb: 大気の外・法線入射の可視の放射照度（照明の単位: 主星が白い面に真上から当たると 1。C# AsteriaBlackHoleLight）、w: 1 なら点いている
float4 _AsteriaBlackHoleLightColor;
// ブラックホールの向きで作った SkyView LUT（96x54、太陽の放射照度倍率と色を掛ける前）。x: 1 ならこのフレームのカメラで作ってある（AsteriaAtmosphere が書く）
TEXTURE2D(_AsteriaAtmSkyViewBlackHoleLut);
float4 _AsteriaAtmBlackHoleSky;

// ブラックホールの光が点いているか（global の値なので、枝は画素によらない）。
bool AsteriaAtmBlackHoleOn()
{
    return _AsteriaBlackHoleLightColor.w > 0.5;
}

// 一様な円の光源の中心が、直線の縁から高さ x（光源の角半径を 1 とする。−1..1）にあるとき、縁より上に見えている面積の割合（円の弓形）。
float AsteriaAtmDiscSegment(float x)
{
    x = clamp(x, -1.0, 1.0);
    return (acos(-x) + x * sqrt(saturate(1.0 - x * x))) / PI;
}

// 広がった光源（一様な円、角半径 angularRadius）のうち、球（中心は原点、半径 groundRadius。惑星の地面）に隠れずに見えている割合（0..1）と、見えている部分の重心の向き。
// p は球の中心からの位置、l は光源の中心の向き（単位ベクトル）。長さの単位は p と groundRadius で揃っていればよい（km でも m でも同じ）。
// 球の見かけの角半径 β が光源より大きい（地上・リング）: 縁を直線とみなし、光源の中心の縁からの高さ γ − β（γ は光源の中心と球の中心の離角）で弓形の面積を求め、
//     向きは弓形の重心へ持ち上げます（中心が沈んでも見えている上の部分の向き。大気の透過率と明暗の境の計算に使う）。
// 球が光源より小さい（衛星から見た惑星）: 隠れる割合は最大 (β/a)²（球の円が光源の中に入ったとき）で、向きは光源の中心のまま。
float AsteriaAtmExtendedSourceVisibility(float3 p, float3 l, float groundRadius, float angularRadius, out float3 visibleDirection)
{
    visibleDirection = l;
    float pointDistance = max(length(p), 1e-6);
    float3 down = -p / pointDistance;
    float beta = asin(saturate(groundRadius / max(pointDistance, groundRadius)));
    float gamma = acos(clamp(dot(l, down), -1.0, 1.0));
    float a = max(angularRadius, 1e-4);
    if (beta < a)
    {
        float ratio = beta / a;
        return 1.0 - ratio * ratio * AsteriaAtmDiscSegment((a - gamma) / max(beta, 1e-6));
    }
    float x = (gamma - beta) / a;
    if (x >= 1.0)
    {
        return 1.0;
    }
    if (x <= -1.0)
    {
        return 0.0;
    }
    float area = AsteriaAtmDiscSegment(x);
    // 弓形 y > −x（単位円）の重心の y = (2/3)(1 − x²)^(3/2) / 面積。光源の中心からの持ち上げ（rad）はその a 倍。地面に掠らないよう 0.003 rad 足す
    float centroidHeight = (2.0 / 3.0) * pow(saturate(1.0 - x * x), 1.5) / max(area * PI, 1e-6);
    float lifted = gamma + centroidHeight * a + 0.003;
    float3 tangent = l - dot(l, down) * down;
    float tangentLength = length(tangent);
    if (tangentLength > 1e-5)
    {
        visibleDirection = down * cos(lifted) + (tangent / tangentLength) * sin(lifted);
    }
    return area;
}

// 光線と球（中心は原点）の交点までの距離。b² − c の形はカメラが遠い（100 万 km）と float の桁落ちで交点が約 10 km ずれ、
// 雲の殻（地面から数 km）と地面の前後が入れ替わったので、球の中心から光線までの垂線の長さで判別式を求めます。
float2 AsteriaAtmRaySphere(float3 origin, float3 direction, float radius)
{
    float b = dot(origin, direction);
    float3 perpendicular = origin - b * direction;
    float h = radius * radius - dot(perpendicular, perpendicular);
    if (h < 0)
    {
        return float2(-1, -1);
    }
    h = sqrt(h);
    return float2(-b - h, -b + h);
}

void AsteriaAtmDensity(float height, out float rayleigh, out float mie, out float ozone)
{
    rayleigh = _AsteriaAtmDensity.z * exp(-max(height, 0) / _AsteriaAtmDensity.x);
    mie = _AsteriaAtmDensity.z * exp(-max(height, 0) / _AsteriaAtmDensity.y);
    ozone = _AsteriaAtmDensity.z * max(0, 1 - abs(height - 25.0) / 15.0);
}

float3 AsteriaAtmExtinction(float height)
{
    float r, m, o;
    AsteriaAtmDensity(height, r, m, o);
    return AsteriaAtmRayleighScattering * r + (AsteriaAtmMieScattering + AsteriaAtmMieAbsorption) * m + AsteriaAtmOzoneAbsorption * o;
}

float AsteriaAtmHenyeyGreenstein(float mu, float g)
{
    float g2 = g * g;
    return (1 - g2) / (4 * PI * pow(max(1 + g2 - 2 * g * mu, 1e-4), 1.5));
}

float AsteriaAtmRayleighPhase(float mu)
{
    return 3.0 / (16.0 * PI) * (1 + mu * mu);
}

// ── 透過率LUTの写像(Bruneton 2017) ──
float2 AsteriaAtmTransmittanceUv(float r, float mu)
{
    float rg = _AsteriaAtmPlanet.x;
    float rt = _AsteriaAtmPlanet.y;
    float h = sqrt(rt * rt - rg * rg);
    float rho = sqrt(max(r * r - rg * rg, 0));
    float discriminant = r * r * (mu * mu - 1) + rt * rt;
    float d = max(-r * mu + sqrt(max(discriminant, 0)), 0);
    float dMin = rt - r;
    float dMax = rho + h;
    float xMu = (d - dMin) / max(dMax - dMin, 1e-6);
    float xR = rho / h;
    float2 size = float2(ASTERIA_ATM_TRANSMITTANCE_WIDTH, ASTERIA_ATM_TRANSMITTANCE_HEIGHT);
    return 0.5 / size + float2(xMu, xR) * (1 - 1 / size);
}

void AsteriaAtmTransmittanceRMu(float2 uv, out float r, out float mu)
{
    float2 size = float2(ASTERIA_ATM_TRANSMITTANCE_WIDTH, ASTERIA_ATM_TRANSMITTANCE_HEIGHT);
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    float rg = _AsteriaAtmPlanet.x;
    float rt = _AsteriaAtmPlanet.y;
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

// 点(惑星の中心からの位置、km)から方向sunへの透過率。地面に遮られると0、大気の外で大気を通らない向きは1です。
float3 AsteriaAtmSunTransmittance(float3 p, float3 sun)
{
    float r = length(p);
    float mu = dot(p / r, sun);
    float2 ground = AsteriaAtmRaySphere(p, sun, _AsteriaAtmPlanet.x);
    if (ground.x > 0)
    {
        return 0;
    }
    if (r > _AsteriaAtmPlanet.y)
    {
        float2 top = AsteriaAtmRaySphere(p, sun, _AsteriaAtmPlanet.y);
        if (top.x < 0)
        {
            return 1;
        }
        p += sun * top.x;
        r = _AsteriaAtmPlanet.y;
        mu = dot(p / r, sun);
    }
    return SAMPLE_TEXTURE2D_LOD(_AsteriaAtmTransmittanceLut, sampler_AsteriaAtmLinearClamp, AsteriaAtmTransmittanceUv(r, mu), 0).rgb;
}

// ── SkyView LUTの写像 ──
// カメラの局所座標: up=惑星の中心からの向き、forward=太陽の方位(水平成分)。
void AsteriaAtmSkyFrame(float3 camera, float3 sun, out float3 up, out float3 forward, out float3 right)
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

float2 AsteriaAtmSkyViewUvSized(float r, float3 direction, float3 up, float3 forward, float3 right, float2 size)
{
    // 幾何学的な地平線の仰角(地上ではわずかに負)。
    float horizon = -acos(clamp(_AsteriaAtmPlanet.x / r, -1, 1));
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
    return 0.5 / size + float2(u, v) * (1 - 1 / size);
}

float2 AsteriaAtmSkyViewUv(float r, float3 direction, float3 up, float3 forward, float3 right)
{
    return AsteriaAtmSkyViewUvSized(r, direction, up, forward, right, float2(ASTERIA_ATM_SKYVIEW_WIDTH, ASTERIA_ATM_SKYVIEW_HEIGHT));
}

float3 AsteriaAtmSkyViewDirectionSized(float2 uv, float r, float3 up, float3 forward, float3 right, float2 size)
{
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    // 幾何学的な地平線の仰角(地上ではわずかに負)。
    float horizon = -acos(clamp(_AsteriaAtmPlanet.x / r, -1, 1));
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

float3 AsteriaAtmSkyViewDirection(float2 uv, float r, float3 up, float3 forward, float3 right)
{
    return AsteriaAtmSkyViewDirectionSized(uv, r, up, forward, right, float2(ASTERIA_ATM_SKYVIEW_WIDTH, ASTERIA_ATM_SKYVIEW_HEIGHT));
}

// 空の放射輝度(太陽の放射照度倍率を掛ける前)。カメラ位置の設定がなければ0を返します。
float3 AsteriaAtmSampleSkyView(float3 direction)
{
    if (_AsteriaAtmCamera.w < 0.5)
    {
        return 0;
    }
    float3 up, forward, right;
    AsteriaAtmSkyFrame(_AsteriaAtmCamera.xyz, normalize(_AsteriaAtmSun.xyz), up, forward, right);
    float r = max(length(_AsteriaAtmCamera.xyz), _AsteriaAtmPlanet.x + 0.001);
    float2 uv = AsteriaAtmSkyViewUv(r, direction, up, forward, right);
    return SAMPLE_TEXTURE2D_LOD(_AsteriaAtmSkyViewLut, sampler_AsteriaAtmLinearClamp, uv, 0).rgb;
}

// ブラックホールの光の空の放射輝度（太陽の放射照度倍率とブラックホールの色を掛ける前）。LUT が無い・光が消えていれば 0。
float3 AsteriaAtmSampleSkyViewBlackHole(float3 direction)
{
    if (_AsteriaAtmCamera.w < 0.5 || _AsteriaAtmBlackHoleSky.x < 0.5 || !AsteriaAtmBlackHoleOn())
    {
        return 0;
    }
    float3 up, forward, right;
    AsteriaAtmSkyFrame(_AsteriaAtmCamera.xyz, normalize(_AsteriaBlackHoleLight.xyz), up, forward, right);
    float r = max(length(_AsteriaAtmCamera.xyz), _AsteriaAtmPlanet.x + 0.001);
    float2 uv = AsteriaAtmSkyViewUvSized(r, direction, up, forward, right, float2(ASTERIA_ATM_SKYVIEW_BH_WIDTH, ASTERIA_ATM_SKYVIEW_BH_HEIGHT));
    return SAMPLE_TEXTURE2D_LOD(_AsteriaAtmSkyViewBlackHoleLut, sampler_AsteriaAtmLinearClamp, uv, 0).rgb;
}

// 主星とブラックホールの空の放射輝度の和（太陽の放射照度倍率 π を掛ける前。主星は白い光 1、ブラックホールはその色）。
float3 AsteriaAtmSampleSky(float3 direction)
{
    return AsteriaAtmSampleSkyView(direction) + AsteriaAtmSampleSkyViewBlackHole(direction) * _AsteriaBlackHoleLightColor.rgb;
}

// ── 多重散乱LUTの写像 ──
float2 AsteriaAtmMultiScatteringUv(float r, float muS)
{
    float2 x = float2(muS * 0.5 + 0.5, saturate((r - _AsteriaAtmPlanet.x) / (_AsteriaAtmPlanet.y - _AsteriaAtmPlanet.x)));
    float size = ASTERIA_ATM_MULTISCATTERING_SIZE;
    return 0.5 / size + x * (1 - 1 / size);
}

void AsteriaAtmMultiScatteringRMu(float2 uv, out float r, out float muS)
{
    float size = ASTERIA_ATM_MULTISCATTERING_SIZE;
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    muS = x.x * 2 - 1;
    // 地表と上端ちょうどは交点計算が不安定なので、10mだけ内側にします。
    r = clamp(_AsteriaAtmPlanet.x + x.y * (_AsteriaAtmPlanet.y - _AsteriaAtmPlanet.x), _AsteriaAtmPlanet.x + 0.01, _AsteriaAtmPlanet.y - 0.01);
}

float3 AsteriaAtmSampleMultiScattering(float3 p, float3 sun)
{
    float r = length(p);
    return SAMPLE_TEXTURE2D_LOD(_AsteriaAtmMultiScatteringLut, sampler_AsteriaAtmLinearClamp, AsteriaAtmMultiScatteringUv(r, dot(p / r, sun)), 0).rgb;
}

// ── 天空照度LUTの写像 ──
float2 AsteriaAtmIrradianceUv(float r, float muS)
{
    float2 x = float2(muS * 0.5 + 0.5, saturate((r - _AsteriaAtmPlanet.x) / (_AsteriaAtmPlanet.y - _AsteriaAtmPlanet.x)));
    float2 size = float2(ASTERIA_ATM_IRRADIANCE_WIDTH, ASTERIA_ATM_IRRADIANCE_HEIGHT);
    return 0.5 / size + x * (1 - 1 / size);
}

void AsteriaAtmIrradianceRMu(float2 uv, out float r, out float muS)
{
    float2 size = float2(ASTERIA_ATM_IRRADIANCE_WIDTH, ASTERIA_ATM_IRRADIANCE_HEIGHT);
    float2 x = saturate((uv - 0.5 / size) / (1 - 1 / size));
    muS = x.x * 2 - 1;
    r = clamp(_AsteriaAtmPlanet.x + x.y * (_AsteriaAtmPlanet.y - _AsteriaAtmPlanet.x), _AsteriaAtmPlanet.x + 0.01, _AsteriaAtmPlanet.y - 0.01);
}

// 点 p（惑星の中心からの位置、km）の水平な面が空から受ける放射照度（太陽倍率前）。大気の上端より上は上端の値です。
float3 AsteriaAtmSampleSkyIrradiance(float3 p, float3 sun)
{
    float r = length(p);
    return SAMPLE_TEXTURE2D_LOD(_AsteriaAtmIrradianceLut, sampler_AsteriaAtmLinearClamp, AsteriaAtmIrradianceUv(min(r, _AsteriaAtmPlanet.y), dot(p / r, sun)), 0).rgb;
}

// originからdirectionへ[start,end](km)を、太陽の向き sun で積分した散乱光(太陽倍率前)と透過率。steps回のレイマーチです。
void AsteriaAtmIntegrateScatteringSun(float3 origin, float3 direction, float3 sun, float start, float end, int steps, out float3 light, out float3 transmittance)
{
    float mu = dot(direction, sun);
    float phaseR = AsteriaAtmRayleighPhase(mu);
    float phaseM = AsteriaAtmHenyeyGreenstein(mu, AsteriaAtmMieG);
    float dt = (end - start) / steps;
    transmittance = 1;
    light = 0;
    for (int i = 0; i < steps; i++)
    {
        float t = start + dt * (i + 0.5);
        float3 p = origin + direction * t;
        float height = length(p) - _AsteriaAtmPlanet.x;
        float r, m, o;
        AsteriaAtmDensity(height, r, m, o);
        float3 extinction = AsteriaAtmRayleighScattering * r + (AsteriaAtmMieScattering + AsteriaAtmMieAbsorption) * m + AsteriaAtmOzoneAbsorption * o;
        float3 sunT = AsteriaAtmSunTransmittance(p, sun);
        float3 single = (AsteriaAtmRayleighScattering * r * phaseR + AsteriaAtmMieScattering * m * phaseM) * sunT;
        // 2次以上の散乱(多重散乱LUT)。地面に遮られた点でも、周りの空からの光で明るさが残ります。
        float3 multiple = (AsteriaAtmRayleighScattering * r + AsteriaAtmMieScattering * m) * AsteriaAtmSampleMultiScattering(p, sun);
        float3 stepT = exp(-extinction * dt);
        light += transmittance * (single + multiple) * (1 - stepT) / max(extinction, 1e-6);
        transmittance *= stepT;
    }
}

// 主星とブラックホール（色 bhColor。主星の白い光 1 に対する比）の 2 つの光源を、同じレイマーチで積分した散乱光（太陽倍率前）と透過率。
// ブラックホールは円盤の像の中心の点光源とみなします（中心が地平線の下へ沈むと、その高さの点では直射の散乱が 0 になり、上空の点の散乱と多重散乱が薄明として残る）。
void AsteriaAtmIntegrateScatteringTwo(float3 origin, float3 direction, float3 sun, float3 hole, float3 bhColor, float start, float end, int steps, out float3 light, out float3 transmittance)
{
    float mu = dot(direction, sun);
    float phaseR = AsteriaAtmRayleighPhase(mu);
    float phaseM = AsteriaAtmHenyeyGreenstein(mu, AsteriaAtmMieG);
    float muB = dot(direction, hole);
    float phaseRB = AsteriaAtmRayleighPhase(muB);
    float phaseMB = AsteriaAtmHenyeyGreenstein(muB, AsteriaAtmMieG);
    float dt = (end - start) / steps;
    transmittance = 1;
    light = 0;
    for (int i = 0; i < steps; i++)
    {
        float t = start + dt * (i + 0.5);
        float3 p = origin + direction * t;
        float height = length(p) - _AsteriaAtmPlanet.x;
        float r, m, o;
        AsteriaAtmDensity(height, r, m, o);
        float3 rayleigh = AsteriaAtmRayleighScattering * r;
        float mie = AsteriaAtmMieScattering * m;
        float3 extinction = rayleigh + (AsteriaAtmMieScattering + AsteriaAtmMieAbsorption) * m + AsteriaAtmOzoneAbsorption * o;
        float3 single = (rayleigh * phaseR + mie * phaseM) * AsteriaAtmSunTransmittance(p, sun);
        float3 multiple = (rayleigh + mie) * AsteriaAtmSampleMultiScattering(p, sun);
        float3 singleB = (rayleigh * phaseRB + mie * phaseMB) * AsteriaAtmSunTransmittance(p, hole);
        float3 multipleB = (rayleigh + mie) * AsteriaAtmSampleMultiScattering(p, hole);
        float3 stepT = exp(-extinction * dt);
        light += transmittance * (single + multiple + (singleB + multipleB) * bhColor) * (1 - stepT) / max(extinction, 1e-6);
        transmittance *= stepT;
    }
}

// originからdirectionへ[start,end](km)を積分した、散乱光(太陽倍率前)と透過率。steps回のレイマーチです。
// ブラックホールの光が点いていれば、その散乱も同じレイマーチで足します（空気遠近・大気の外から見た空・雲の手前の散乱）。LUT の生成は主星だけの AsteriaAtmIntegrateScatteringSun を使います。
void AsteriaAtmIntegrateScattering(float3 origin, float3 direction, float start, float end, int steps, out float3 light, out float3 transmittance)
{
    [branch] if (AsteriaAtmBlackHoleOn())
    {
        AsteriaAtmIntegrateScatteringTwo(origin, direction, normalize(_AsteriaAtmSun.xyz), normalize(_AsteriaBlackHoleLight.xyz), _AsteriaBlackHoleLightColor.rgb, start, end, steps, light, transmittance);
    }
    else
    {
        AsteriaAtmIntegrateScatteringSun(origin, direction, normalize(_AsteriaAtmSun.xyz), start, end, steps, light, transmittance);
    }
}

#endif
