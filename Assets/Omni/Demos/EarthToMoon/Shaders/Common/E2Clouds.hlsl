// EarthToMoonの雲(P7)。2.5Dの二重殻で、積雲(高度2km、厚さ1km)と巻雲(高度8km、薄い)を描きます。
// 合成(AtmosphereComposite)が視線と殻の交点で雲の色と不透明度を求め、地表(EarthSurfaceLit)が太陽方向の交点で雲の影を落とします。
// 被覆率はNASA Blue Marbleの雲画像(8k、1画素約5km)に、200m〜5kmの細部(値ノイズのfBmとWorley)を足して決めます。
// 低軌道から見たときの解像度不足を補うためです。地上アンカーから30km以内は、晴天積雲(被覆率0.5、細部のしきい値を通ると見た目は2〜3割)で上書きします。
// 位置はすべて地球中心からのkm(Logicalワールド軸)。天体座標(緯度経度)への回転はglobalの_E2EarthBodyRow0〜2です。
// 地上アンカーから40km以内の積雲は、DX12の拡張として体積雲(E2VolumeDensity、3Dノイズ_E2CloudNoise3D)で描き、殻の積雲はその重みで消します。WebGPUでは殻だけです。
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
#define E2_VOLUME_RADIUS_KM 40.0
#define E2_VOLUME_BOTTOM_KM 1.9
#define E2_VOLUME_TOP_KM 3.4
#define E2_VOLUME_NOISE_KM 8.0

TEXTURE3D(_E2CloudNoise3D);
SAMPLER(sampler_E2CloudNoise3D);
// x: 1で体積雲を描きます(3Dノイズが設定され、雲が有効なとき)。
float4 _E2CloudVolume;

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
float E2CloudCoverageLod(float3 p, float lod)
{
    float3 world = normalize(p);
    float3 body = float3(dot(_E2EarthBodyRow0.xyz, world), dot(_E2EarthBodyRow1.xyz, world), dot(_E2EarthBodyRow2.xyz, world));
    float2 uv = float2(atan2(body.x, body.y) / (2.0 * PI) + 0.5, asin(clamp(body.z, -1, 1)) / PI + 0.5);
    float coverage = SAMPLE_TEXTURE2D_LOD(_E2CloudMap, sampler_E2CloudMap, uv, lod).r;
    float anchorKm = acos(clamp(dot(world, _E2CloudAnchor.xyz), -1, 1)) * length(p);
    float fair = smoothstep(E2_ISLAND_FAIR_WEATHER_KM * 0.6, E2_ISLAND_FAIR_WEATHER_KM, anchorKm);
    return lerp(0.5, coverage, fair);
}

float E2CloudCoverage(float3 p)
{
    return E2CloudCoverageLod(p, 0);
}

// 遠くから見た積雲の光学的密度(1kmあたり)。1画素が数十kmになる距離では、2.5km・0.35kmのノイズの閾値は画素より細かく、
// 雲が硬い縁の白い塊(と画素ごとのちらつき)になる。そこで被覆率(Blue Marbleの雲画像。1画素約5km)から滑らかな不透明度を直接作り、
// 画像は視線の1画素の広さに合わせたmipで読む(縮小で折り返さない)。pixelKm: 殻の交点での1画素の広さ(km)。
float E2CumulusFarDensity(float3 p, float pixelKm)
{
    float lod = max(0.0, log2(max(pixelKm, 1e-3) / 5.0));
    float coverage = E2CloudCoverageLod(p, lod);
    float alpha = clamp(coverage * 0.75, 0.0, 0.9);
    return -log(1.0 - alpha) / E2_CUMULUS_THICKNESS_KM;
}

float E2Remap(float v, float l0, float h0, float l1, float h1)
{
    return l1 + saturate((v - l0) / max(h0 - l0, 1e-4)) * (h1 - l1);
}

// 地上アンカーからの地表に沿った距離(km)です。体積雲の区域(40km)では弦の長さで近似します(弧との差は1e-5未満。acosより速い)。
float E2AnchorDistanceKm(float3 p)
{
    return length(normalize(p) - _E2CloudAnchor.xyz) * _E2AtmPlanet.x;
}

// 体積雲の重み(アンカーから30km以内で1、40kmで0)。DX12の拡張で、WebGPUや3Dノイズがないときは常に0です。
float E2VolumeWeightAt(float anchorKm)
{
#if defined(SHADER_API_WEBGPU)
    return 0.0;
#else
    if (_E2CloudVolume.x < 0.5 || _E2CloudAnchor.w < 0.5)
    {
        return 0.0;
    }
    return 1.0 - smoothstep(E2_VOLUME_RADIUS_KM * 0.75, E2_VOLUME_RADIUS_KM, anchorKm);
#endif
}

float E2VolumeWeight(float3 p)
{
    return E2VolumeWeightAt(E2AnchorDistanceKm(p));
}

// 体積雲の光学的密度(1kmあたり)。平らな底と丸い頂の積雲の高さ分布に、被覆率とPerlin-Worleyの塊、Worleyの侵食を掛けます(Schneider 2015)。
// 被覆率はE2CloudCoverageと同じ(アンカーの18km以内は晴天積雲0.5)。縁は細かいWorleyで削ります。detail(0〜1)が小さいほど
// 細かいWorleyを読まずにその平均値で削ります。削る量の平均は変わらないので、細部を省く遠方でも雲の量は変わりません
// (以前は15kmより先で削るのをやめていたため、そこから先の雲が急に濃くなり、C1で円弧状の帯が見えました)。
float E2VolumeDensity(float3 p, float detail)
{
    float h = length(p) - _E2AtmPlanet.x;
    float h01 = (h - E2_VOLUME_BOTTOM_KM) / (E2_VOLUME_TOP_KM - E2_VOLUME_BOTTOM_KM);
    if (h01 <= 0.0 || h01 >= 1.0)
    {
        return 0.0;
    }
    float anchorKm = E2AnchorDistanceKm(p);
    float weight = E2VolumeWeightAt(anchorKm);
    if (weight <= 0.0)
    {
        return 0.0;
    }
    float fair = smoothstep(E2_ISLAND_FAIR_WEATHER_KM * 0.6, E2_ISLAND_FAIR_WEATHER_KM, anchorKm);
    float coverage = 0.5;
    if (fair > 0.0)
    {
        coverage = E2CloudCoverage(p);
    }
    // 殻の積雲は細部のしきい値を通るので、被覆率0.5でも見た目は2〜3割です。体積雲はそれに合わせて0.45倍します
    // (0.5のままでは島の上がほぼ曇天、0.6倍でも真下の5〜6割が雲で島が隠れた)。
    coverage *= 0.45;
    float profile = saturate(h01 * 10.0) * saturate((1.0 - h01) * 3.0);
    float3 q = fmod(p, 512.0) / E2_VOLUME_NOISE_KM;
    float4 n = SAMPLE_TEXTURE3D_LOD(_E2CloudNoise3D, sampler_E2CloudNoise3D, q, 0);
    float lowFbm = n.g * 0.625 + n.b * 0.25 + n.a * 0.125;
    float base = E2Remap(n.r, lowFbm - 1.0, 1.0, 0.0, 1.0) * profile;
    float cloud = E2Remap(base, 1.0 - coverage, 1.0, 0.0, 1.0) * coverage;
    if (cloud <= 0.0)
    {
        return 0.0;
    }
    // 細かいWorleyの平均は約0.5です。
    float fine = 0.5;
    if (detail > 0.0)
    {
        float4 d = SAMPLE_TEXTURE3D_LOD(_E2CloudNoise3D, sampler_E2CloudNoise3D, q * 2.7, 0);
        fine = lerp(fine, d.g * 0.625 + d.b * 0.25 + d.a * 0.125, detail);
    }
    // 底は丸く削り、頂はもくもくと膨らませます(強く削ると数百mの綿の粒ばかりになった)。
    float erode = lerp(fine, 1.0 - fine, saturate(h01 * 3.0));
    cloud = E2Remap(cloud, erode * 0.25, 1.0, 0.0, 1.0);
    return cloud * weight * 25.0;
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
    float shell = lerp(1.0, exp(-density * path * 0.5), 0.85);
    // 体積雲の区域では、体積雲の影に置き換えます(殻の積雲は描かれないため)。殻と同じく、太陽方向で層の中央の1点の密度
    // (描画と同じく縁を削ったもの)と層を斜めに通る長さから求め、影の形を見えている雲にそろえます。
    // (以前は太陽方向に層を4点で積分していたため、朝の低い太陽では層を約6km斜めに通って薄い縁の雲にもほぼ当たり、
    // 島全体が一様に影になりました。)
    float weight = E2VolumeWeight(p + sun * t);
    if (weight <= 0.0)
    {
        return shell;
    }
    float2 bottom = E2RaySphere(p, sun, _E2AtmPlanet.x + E2_VOLUME_BOTTOM_KM);
    float2 top = E2RaySphere(p, sun, _E2AtmPlanet.x + E2_VOLUME_TOP_KM);
    float t0 = max(bottom.y, 0.0);
    float t1 = top.y;
    float volume = 1.0;
    if (t1 > t0)
    {
        float volumeDensity = E2VolumeDensity(p + sun * (0.5 * (t0 + t1)), 1.0);
        float volumePath = min((E2_VOLUME_TOP_KM - E2_VOLUME_BOTTOM_KM) / max(dot(sun, up), 0.05), 20.0);
        volume = lerp(1.0, exp(-volumeDensity * volumePath * 0.5), 0.85);
    }
    return lerp(shell, volume, weight);
}

#endif
