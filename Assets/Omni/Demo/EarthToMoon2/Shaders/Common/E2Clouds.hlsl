// EarthToMoon2の雲(P7)。2.5Dの二重殻で、積雲(高度2km、厚さ1km)と巻雲(高度8km、薄い)を描きます。
// 合成(AtmosphereComposite)が視線と殻の交点で雲の色と不透明度を求め、地表(EarthSurfaceLit)が太陽方向の交点で雲の影を落とします。
// 被覆率はNASA Blue Marbleの雲画像(8k、1画素約5km)に、200m〜5kmの細部(値ノイズのfBmとWorley)を足して決めます。
// 低軌道から見たときの解像度不足を補うためです。地上アンカーから30km以内は、晴天積雲(被覆率0.5、細部のしきい値を通ると見た目は2〜3割)で上書きします。
// 位置はすべて地球中心からのkm(Logicalワールド軸)。天体座標(緯度経度)への回転はglobalの_E2EarthBodyRow0〜2です。
#ifndef E2_CLOUDS_INCLUDED
#define E2_CLOUDS_INCLUDED

TEXTURE2D(_E2CloudMap);
SAMPLER(sampler_E2CloudMap);
// Logicalワールド→天体座標(+Z北極、+Y経度0、+X東経90度)の回転の行。wは未使用。
float4 _E2EarthBodyRow0;
float4 _E2EarthBodyRow1;
float4 _E2EarthBodyRow2;
// xyz: 地上アンカーの方向(Logicalワールド軸、単位ベクトル)、w: 1で雲を描く
float4 _E2CloudAnchor;

#define E2_CUMULUS_BASE_KM 2.0
#define E2_CUMULUS_THICKNESS_KM 1.0
#define E2_CIRRUS_BASE_KM 8.0
#define E2_ISLAND_FAIR_WEATHER_KM 30.0

float E2CloudHash(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.x + p.y) * p.z);
}

float E2CloudValueNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    float3 u = f * f * (3.0 - 2.0 * f);
    float n000 = E2CloudHash(i);
    float n100 = E2CloudHash(i + float3(1, 0, 0));
    float n010 = E2CloudHash(i + float3(0, 1, 0));
    float n110 = E2CloudHash(i + float3(1, 1, 0));
    float n001 = E2CloudHash(i + float3(0, 0, 1));
    float n101 = E2CloudHash(i + float3(1, 0, 1));
    float n011 = E2CloudHash(i + float3(0, 1, 1));
    float n111 = E2CloudHash(i + float3(1, 1, 1));
    return lerp(lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y), lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y), u.z);
}

// 反転Worley(セルの中心付近で1)。積雲の丸い塊を作ります。
float E2CloudWorley(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    float nearest = 1.0;
    [unroll]
    for (int z = -1; z <= 1; z++)
    {
        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                float3 cell = float3(x, y, z);
                float3 feature = float3(E2CloudHash(i + cell), E2CloudHash(i + cell + 17.1), E2CloudHash(i + cell + 31.7));
                float3 d = cell + feature - f;
                nearest = min(nearest, dot(d, d));
            }
        }
    }
    return 1.0 - saturate(sqrt(nearest));
}

// 位置(km)の雲画像の被覆率(0〜1)。アンカーの30km以内は晴天積雲0.5へ寄せます。
float E2CloudCoverage(float3 p)
{
    float3 world = normalize(p);
    float3 body = float3(dot(_E2EarthBodyRow0.xyz, world), dot(_E2EarthBodyRow1.xyz, world), dot(_E2EarthBodyRow2.xyz, world));
    float2 uv = float2(atan2(body.x, body.y) / (2.0 * PI) + 0.5, asin(clamp(body.z, -1, 1)) / PI + 0.5);
    float coverage = SAMPLE_TEXTURE2D_LOD(_E2CloudMap, sampler_E2CloudMap, uv, 0).r;
    float anchorKm = acos(clamp(dot(world, _E2CloudAnchor.xyz), -1, 1)) * length(p);
    float fair = smoothstep(E2_ISLAND_FAIR_WEATHER_KM * 0.6, E2_ISLAND_FAIR_WEATHER_KM, anchorKm);
    return lerp(0.5, coverage, fair);
}

// 積雲の光学的密度(1kmあたり)。被覆率を細部ノイズの閾値に使います。detailは0〜1(遠方では細部を省きます)。
float E2CumulusDensity(float3 p, float detail)
{
    float coverage = E2CloudCoverage(p);
    if (coverage < 0.02)
    {
        return 0.0;
    }
    // 座標は周期で折り返してfloatの精度を保ちます(ノイズの模様は数十kmで繰り返しても目立ちません)。
    float3 q = fmod(p, 512.0);
    float shape = E2CloudWorley(q / 2.5) * 0.6 + E2CloudValueNoise(q / 1.2) * 0.4;
    float fine = E2CloudValueNoise(q / 0.35) * 0.6 + E2CloudValueNoise(q / 0.15) * 0.4;
    shape = lerp(shape, shape * 0.75 + fine * 0.25, detail);
    float d = saturate((shape - (1.0 - coverage)) * 4.0);
    return d * 18.0;
}

// 巻雲の光学的密度(薄い筋)。風下(西)へ引き伸ばした値ノイズです。
float E2CirrusDensity(float3 p)
{
    float coverage = E2CloudCoverage(p + float3(37.0, -11.0, 5.0));
    float3 q = fmod(p, 512.0);
    float streak = E2CloudValueNoise(q * float3(0.08, 0.6, 0.6)) * 0.7 + E2CloudValueNoise(q * float3(0.3, 2.0, 2.0)) * 0.3;
    return saturate((streak - (1.0 - coverage * 0.6)) * 3.0) * 0.6;
}

// 殻(地表からheightKm)と視線の交点までの距離(km)。カメラより前の最初の交点、なければ-1。
float E2ShellDistance(float3 origin, float3 direction, float heightKm)
{
    float2 hit = E2RaySphere(origin, direction, _E2AtmPlanet.x + heightKm);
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

// 雲の1層の放射輝度(合成と同じ単位)と不透明度。p: 交点(km)、direction: 視線、density: 1kmあたりの光学的密度、thickness: 層の厚さ(km)。
float4 E2ShadeCloud(float3 p, float3 direction, float density, float thickness, float3 sunColor, float3 ambient)
{
    float3 up = normalize(p);
    float3 sun = normalize(_E2AtmSun.xyz);
    // 擬似的な厚み: 斜めに見るほど長い経路を通ります(20kmで打ち切り)。
    float path = min(thickness / max(abs(dot(direction, up)), 0.05), 20.0);
    float tau = density * path;
    float alpha = 1.0 - exp(-tau);
    // Beer-Powder: 太陽側の表面は明るく、厚い雲の内側は暗くなります。
    float sunPath = min(thickness / max(dot(sun, up), 0.05), 20.0) * 0.5;
    float sunTau = density * sunPath;
    float beerPowder = exp(-sunTau) * (1.0 - exp(-2.0 * sunTau)) * 2.0;
    float mu = dot(direction, sun);
    float phase = lerp(E2HenyeyGreenstein(mu, -0.2), E2HenyeyGreenstein(mu, 0.7), 0.6) * 4.0 * PI;
    float3 sunT = E2SunTransmittance(p, sun);
    float3 light = sunColor * sunT * (0.35 + 0.65 * beerPowder * phase) + ambient;
    return float4(light * 0.9, alpha);
}

// 地表の点p(km)に落ちる雲の影(1で影なし)。太陽方向に積雲の殻まで進んだ点の密度から求めます。
float E2CloudShadow(float3 p)
{
    if (_E2CloudAnchor.w < 0.5)
    {
        return 1.0;
    }
    float3 sun = normalize(_E2AtmSun.xyz);
    float3 up = normalize(p);
    if (dot(sun, up) <= 0.0)
    {
        return 1.0;
    }
    float t = E2ShellDistance(p, sun, E2_CUMULUS_BASE_KM + E2_CUMULUS_THICKNESS_KM * 0.5);
    if (t <= 0.0)
    {
        return 1.0;
    }
    float density = E2CumulusDensity(p + sun * t, 0.0);
    float path = min(E2_CUMULUS_THICKNESS_KM / max(dot(sun, up), 0.05), 20.0);
    return lerp(1.0, exp(-density * path * 0.5), 0.85);
}

#endif
