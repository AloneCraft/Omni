// アステリアの雲。2.5D の二重殻で、積雲（高度と厚さは寸法表の clouds）と巻雲（薄い）を描きます。
// 合成（AsteriaAtmosphereComposite）が視線と殻の交点で雲の色と不透明度を求めます。
// EarthToMoon の E2Clouds.hlsl をもとに、雲の画像の代わりに手続きの被覆率（天体座標の方向のなめらかな fBm、天気の塊 約100〜1,600 km）を使います。
// ノイズは整数のハッシュで作り、座標を折り返しません（折り返すと、惑星全体を見たとき雲に直線の継ぎ目が出る）。
// 雲の塊（数 km）が画素より小さい遠景では、しきい値を通した後の平均の濃さへ置き換えます（砂粒のようにちらつかない）。
// 位置はすべて惑星の中心からの km（Logical ワールド軸 = 天体座標）。
#ifndef ASTERIA_CLOUDS_INCLUDED
#define ASTERIA_CLOUDS_INCLUDED

// x: 1 で雲を描く、y: 被覆率（0..1）、z: 積雲の底の高さ（km）、w: 巻雲の高さ（km）
float4 _AsteriaAtmClouds;
#define ASTERIA_ATM_CUMULUS_THICKNESS_KM 1.0

uint AsteriaCloudPcg(uint v)
{
    v = v * 747796405u + 2891336453u;
    uint w = ((v >> ((v >> 28u) + 4u)) ^ v) * 277803737u;
    return (w >> 22u) ^ w;
}

float AsteriaCloudHash(int3 c, uint salt)
{
    uint h = AsteriaCloudPcg((uint)c.x ^ AsteriaCloudPcg((uint)c.y ^ AsteriaCloudPcg((uint)c.z ^ salt)));
    return (float)(h >> 8) * (1.0 / 16777216.0);
}

float AsteriaCloudValueNoise(float3 p, uint salt)
{
    float3 i = floor(p);
    float3 f = p - i;
    float3 u = f * f * (3.0 - 2.0 * f);
    int3 c = (int3)i;
    float n000 = AsteriaCloudHash(c, salt), n100 = AsteriaCloudHash(c + int3(1, 0, 0), salt);
    float n010 = AsteriaCloudHash(c + int3(0, 1, 0), salt), n110 = AsteriaCloudHash(c + int3(1, 1, 0), salt);
    float n001 = AsteriaCloudHash(c + int3(0, 0, 1), salt), n101 = AsteriaCloudHash(c + int3(1, 0, 1), salt);
    float n011 = AsteriaCloudHash(c + int3(0, 1, 1), salt), n111 = AsteriaCloudHash(c + int3(1, 1, 1), salt);
    return lerp(lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y), lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y), u.z);
}

// 反転 Worley（セルの中心付近で 1）。積雲の丸い塊を作ります。
float AsteriaCloudWorley(float3 p)
{
    float3 i = floor(p);
    float3 f = p - i;
    int3 c = (int3)i;
    float nearest = 1.0;
    [unroll] for (int z = -1; z <= 1; z++)
    {
        [unroll] for (int y = -1; y <= 1; y++)
        {
            [unroll] for (int x = -1; x <= 1; x++)
            {
                int3 cell = c + int3(x, y, z);
                float3 feature = float3(AsteriaCloudHash(cell, 11u), AsteriaCloudHash(cell, 23u), AsteriaCloudHash(cell, 37u));
                float3 d = float3(x, y, z) + feature - f;
                nearest = min(nearest, dot(d, d));
            }
        }
    }
    return 1.0 - saturate(sqrt(nearest));
}

// 天気の被覆率（0..1）。方向のなめらかな fBm を、寸法表の被覆率に合うしきい値で写します。
float AsteriaCloudCoverage(float3 p, uint salt)
{
    float3 d = normalize(p);
    float total = 0.0, amplitude = 0.5, norm = 0.0, frequency = 4.0;
    [unroll] for (int o = 0; o < 5; o++)
    {
        total += amplitude * AsteriaCloudValueNoise(d * frequency + 17.0 * o, salt + 101u * (uint)o);
        norm += amplitude;
        amplitude *= 0.5;
        frequency *= 2.0;
    }
    float field = total / norm;
    float c = _AsteriaAtmClouds.y;
    return smoothstep(0.62 - 0.4 * c, 0.78 - 0.4 * c, field);
}

// 積雲の光学的密度（1 km あたり）。footprint は交点での 1 画素の大きさ（km）。
// 画素が塊（約 2.5 km）より大きくなると、しきい値を通した後の平均の濃さ（被覆率の関数）へ移ります。
float AsteriaCumulusDensity(float3 p, float footprint)
{
    float coverage = AsteriaCloudCoverage(p, 0x5C0u);
    if (coverage < 0.02)
    {
        return 0.0;
    }
    float near = 1.0 - smoothstep(0.4, 2.0, footprint);
    float mean = smoothstep(0.1, 0.9, coverage) * 0.55;
    if (near <= 0.0)
    {
        return mean * 18.0;
    }
    float shape = AsteriaCloudWorley(p / 2.5) * 0.6 + AsteriaCloudValueNoise(p / 1.2, 0xC11u) * 0.4;
    float fineWeight = 1.0 - smoothstep(0.05, 0.3, footprint);
    float fine = AsteriaCloudValueNoise(p / 0.35, 0xC12u) * 0.6 + AsteriaCloudValueNoise(p / 0.15, 0xC13u) * 0.4;
    shape = lerp(shape, shape * 0.75 + fine * 0.25, fineWeight);
    float d = saturate((shape - (1.0 - coverage)) * 4.0);
    return lerp(mean, d, near) * 18.0;
}

// 巻雲の光学的密度（薄い筋）。東西に引き伸ばした値ノイズです（筋の細部は画素の大きさで平均へ）。
float AsteriaCirrusDensity(float3 p, float footprint)
{
    float coverage = AsteriaCloudCoverage(p + float3(37.0, -11.0, 5.0), 0xC1Bu);
    float3 up = normalize(p);
    float3 east = normalize(cross(float3(0, 0, 1), up) + float3(1e-6, 0, 0));
    float3 north = cross(up, east);
    float3 q = float3(dot(p, east), dot(p, north), length(p));
    float coarse = AsteriaCloudValueNoise(float3(q.x * 0.08, q.y * 0.6, q.z * 0.6), 0xC1Cu);
    float detail = lerp(0.5, AsteriaCloudValueNoise(float3(q.x * 0.3, q.y * 2.0, q.z * 2.0), 0xC1Du), 1.0 - smoothstep(0.3, 1.5, footprint));
    coarse = lerp(0.5, coarse, 1.0 - smoothstep(1.0, 4.0, footprint));
    float streak = coarse * 0.7 + detail * 0.3;
    return saturate((streak - (1.0 - coverage * 0.6)) * 3.0) * 0.6;
}

// 殻（地表から heightKm）と視線の交点までの距離（km）。カメラより前の最初の交点、なければ -1。
float AsteriaAtmShellDistance(float3 origin, float3 direction, float heightKm)
{
    float2 hit = AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.x + heightKm);
    if (hit.x > 0)
    {
        return hit.x;
    }
    if (hit.y > 0)
    {
        return hit.y;
    }
    return -1;
}

// 雲の 1 層の放射輝度（合成と同じ単位）と不透明度。p: 交点（km）、direction: 視線、density: 1 km あたりの光学的密度、thickness: 層の厚さ（km）。
// 主星と、点いていればブラックホール（広がった光源。見えている部分の重心の向きと割合、AsteriaAtmExtendedSourceVisibility）の直射を足します。
// ブラックホールの位相関数は、光源が 29° と広く前方散乱の鋭い山がならされるので、前方の山を弱くします（g 0.7 → 0.4）。
float4 AsteriaAtmShadeCloud(float3 p, float3 direction, float density, float thickness, float3 sunColor, float3 ambient)
{
    float3 up = normalize(p);
    float3 sun = normalize(_AsteriaAtmSun.xyz);
    // 擬似的な厚み: 斜めに見るほど長い経路を通ります（20 km で打ち切り）。
    float path = min(thickness / max(abs(dot(direction, up)), 0.05), 20.0);
    float tau = density * path;
    float alpha = 1.0 - exp(-tau);
    // Beer-Powder: 太陽側の表面は明るく、厚い雲の内側は暗くなります。
    float sunPath = min(thickness / max(dot(sun, up), 0.05), 20.0) * 0.5;
    float sunTau = density * sunPath;
    float beerPowder = exp(-sunTau) * (1.0 - exp(-2.0 * sunTau)) * 2.0;
    float mu = dot(direction, sun);
    float phase = lerp(AsteriaAtmHenyeyGreenstein(mu, -0.2), AsteriaAtmHenyeyGreenstein(mu, 0.7), 0.6) * 4.0 * PI;
    float3 sunT = AsteriaAtmSunTransmittance(p, sun);
    float3 light = sunColor * sunT * (0.35 + 0.65 * beerPowder * phase) + ambient;
    [branch] if (AsteriaAtmBlackHoleOn())
    {
        float3 hole;
        float visible = AsteriaAtmExtendedSourceVisibility(p, normalize(_AsteriaBlackHoleLight.xyz), _AsteriaAtmPlanet.x, _AsteriaBlackHoleLight.w, hole);
        if (visible > 0.0)
        {
            float holeTau = density * min(thickness / max(dot(hole, up), 0.05), 20.0) * 0.5;
            float holePowder = exp(-holeTau) * (1.0 - exp(-2.0 * holeTau)) * 2.0;
            float holeMu = dot(direction, hole);
            float holePhase = lerp(AsteriaAtmHenyeyGreenstein(holeMu, -0.2), AsteriaAtmHenyeyGreenstein(holeMu, 0.4), 0.6) * 4.0 * PI;
            light += _AsteriaBlackHoleLightColor.rgb * visible * AsteriaAtmSunTransmittance(p, hole) * (0.35 + 0.65 * holePowder * holePhase);
        }
    }
    return float4(light * 0.9, alpha);
}

#endif
