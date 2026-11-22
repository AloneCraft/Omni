// 地球の雲。位置は地球の中心からの km(天体座標)。Common/EarthAtmosphere.hlsl の後に include します。
// 被覆(どこに雲があるか)は雲の画像(8k、1 画素は赤道で約 4.9 km)から引き、画像より細かい形は 3D ノイズで作ります。
// 殻の雲(遠くから見た雲)は、高さ EARTH_CLOUD_SHELL_KM の球面の上で「真上から見た光学的厚さ」を求め、斜めに見るほど厚く見せます。
// 合成(EarthSky)が視線と殻の交点で雲の色と不透明度を求め、地表(EarthTerrain)が太陽方向の交点で雲の影を落とします。
// どちらも同じ関数(EarthCloudShellOpticalDepth)を使うので、見えている雲と影の形が揃います。
#ifndef EARTH_CLOUDS_INCLUDED
#define EARTH_CLOUDS_INCLUDED

TEXTURE2D(_EarthCloudMap);
SAMPLER(sampler_EarthCloudMap);
TEXTURE3D(_EarthCloudNoise);
SAMPLER(sampler_EarthCloudNoise);
// x: 雲の描き方(0 = 描かない、1 = 殻、2 = 立体)。y: 雲の濃さの倍率。
float4 _EarthCloudParams;

// 殻の高さ(雲の層の中ほど)と、雲の画像の 1 画素の大きさ、ノイズの周期(km)。
// 既定 3 km。_EarthCloudShellKm が 0 より大きいときはその値(km)にする(Earth2 は、チベット高原やヒマラヤが 3 km の殻を突き抜けて雲が等高線で切れるので、高く上げる)。
// グローバルが未設定のとき 0 なので、設定しない場面(今の Earth)は 3 km のまま。
float _EarthCloudShellKm;
#define EARTH_CLOUD_SHELL_KM (_EarthCloudShellKm > 0.5 ? _EarthCloudShellKm : 3.0)
#define EARTH_CLOUD_MAP_TEXEL_KM 4.9
#define EARTH_CLOUD_NOISE_KM 48.0
#define EARTH_CLOUD_NOISE_SIZE 128.0
// 雲の画像の、これ以下を雲なしとみなす値(EarthCloudCoverage)。
#define EARTH_CLOUD_MAP_FLOOR 0.06

bool EarthCloudsEnabled()
{
    return _EarthCloudParams.x > 0.5;
}

// 地面の高さ(m、海は 0。地球全体の標高の格子 GEBCO を RHalf の画像にしたもの。EarthSurfaceSetup が global に置く)。
// 立体の雲の層は「海面からの高さ − 地面の高さ」で測る。海面から測ると、標高 2〜5 km の高原(ロッキー、チベット、アンデス)で
// 地形が雲の層の中に入り込み、10 km から見て地面が厚い雲の板に覆われた。
TEXTURE2D(_EarthGroundHeight);
SAMPLER(sampler_EarthGroundHeight);
// x: 1 で有効
float4 _EarthGroundHeightParams;
// 地面の高さの上限(km)。雲の層を積分する範囲の上を、この分だけ上げる。
#define EARTH_CLOUD_GROUND_MAX_KM 6.0

// 方向 direction(単位)の下の、標高の格子の高さ(m。手続きの起伏を足す前)。lod: 0 で約 14 km、2 で約 50 km の平均。無効なら 0。
float EarthGroundBasisMeters(float3 direction, float lod)
{
    if (_EarthGroundHeightParams.x < 0.5)
    {
        return 0.0;
    }
    float2 uv = float2(atan2(direction.z, direction.x) / (2.0 * PI) + 0.5, asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5);
    return SAMPLE_TEXTURE2D_LOD(_EarthGroundHeight, sampler_EarthGroundHeight, uv, lod).r;
}

// 点 p の下の地面の高さ(km)。約 50 km の平均(mip 2)で読み、谷ごとに雲の層が上下しないようにする。
float EarthCloudGroundKm(float3 p)
{
    return clamp(EarthGroundBasisMeters(normalize(p), 2.0) * 0.001, 0.0, EARTH_CLOUD_GROUND_MAX_KM);
}

// 立体の雲の層の中での高さ(km。海面からの高さ − 地面の高さ)。
float EarthCloudAltitudeKm(float3 p)
{
    return length(p) - _EarthAtmPlanet.x - EarthCloudGroundKm(p);
}

float EarthCloudRemap(float v, float l0, float h0, float l1, float h1)
{
    return l1 + saturate((v - l0) / max(h0 - l0, 1e-4)) * (h1 - l1);
}

// 3D ノイズの塊の形(Perlin-Worley を低周波の Worley で持ち上げた値)は、0.73〜0.91 の狭い範囲に集まります(平均 0.83)。
// そのまま「形 > 1 − 被覆」で雲にすると、被覆 0.3 以上でほぼ全部が雲になりました。
// そこで分布の 5〜95% の値から作った smoothstep で順位(0〜1 のほぼ一様な値)へ直し、順位と被覆を比べます(覆う割合 ≈ 被覆)。
// 値は EarthCloudNoiseBuilder の生成から数えたもので、テスト(EarthCloudTests)が同じ生成から確かめます。
#define EARTH_CLOUD_SHAPE_LOW 0.70
#define EARTH_CLOUD_SHAPE_HIGH 0.96

float EarthCloudShapeRank(float4 n)
{
    float lowFbm = n.g * 0.625 + n.b * 0.25 + n.a * 0.125;
    float shape = EarthCloudRemap(n.r, lowFbm - 1.0, 1.0, 0.0, 1.0);
    return smoothstep(EARTH_CLOUD_SHAPE_LOW, EARTH_CLOUD_SHAPE_HIGH, shape);
}

// 位置 p の雲の画像の被覆(0〜1)。pixelKm は見ている 1 画素の広さで、それに合う mip を読みます(縮小で折り返さない)。
float EarthCloudCoverage(float3 p, float pixelKm)
{
    float3 direction = normalize(p);
    float2 uv = float2(atan2(direction.z, direction.x) / (2.0 * PI) + 0.5, asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5);
    // mip 1 以上(2x2 の平均、1 画素 約 9.8 km)で読みます。画像の 8x8 の圧縮の四角の縁には「にじみ」の値が 1 texel 幅で残り、
    // 1 画素が数 km の距離で、雲のない所に四角い枠の形の薄い雲が見えた。画像より細かい形は 3D ノイズが作ります。
    float lod = max(1.0, log2(max(pixelKm, 1e-3) / EARTH_CLOUD_MAP_TEXEL_KM));
    float value = SAMPLE_TEXTURE2D_LOD(_EarthCloudMap, sampler_EarthCloudMap, uv, lod).r;
    // 画像の暗い値(6% 以下)は、圧縮の 8x8 の四角いむらで、雲ではありません。0 にして、その上はなだらかにつなぎます
    // (残すと、晴れた海の上に薄い霞が広がり、値 0 の四角だけが抜けて、近くで四角い穴に見えた)。
    float coverage = saturate((value - EARTH_CLOUD_MAP_FLOOR) / (1.0 - EARTH_CLOUD_MAP_FLOOR));
    // 天候の加算(_EarthCloudParams.w。0 なら今までと同じ)。曇りでは、画像で雲の無い所にも一面に雲を足す(足す量 = w × (1 − 被覆)。w = 1 で一面の厚い雲)。
    return saturate(coverage + _EarthCloudParams.w * (1.0 - coverage));
}

// 殻の雲の、真上から見た光学的厚さ。
// 遠く(1 画素が 1 km 以上)では、被覆からなだらかな厚さを直接作ります(ノイズの塊は画素より細かく、硬い縁の白い粒とちらつきになるため)。
// 近く(1 画素が 0.25 km 以下)では、被覆をノイズの閾値に使い、画像より細かい雲の塊と切れ間を作ります。間は連続に混ぜます。
float EarthCloudShellOpticalDepth(float3 p, float pixelKm)
{
    float coverage = EarthCloudCoverage(p, pixelKm);
    if (coverage < 0.01)
    {
        return 0.0;
    }
    float alphaFar = clamp(coverage * 0.95, 0.0, 0.95);
    float depthFar = -log(1.0 - alphaFar);
    // ノイズの細部は、塊(1 texel 約 0.375 km)がほぼ解像できる距離(1 画素 0.25〜1 km)だけで使います。
    // 殻は 1 画素に 1 点しか読まないので、それより遠くで半ば平均された粗い mip のノイズを順位に直すと、値がほぼ 0 か 1 になり、
    // 白い粒の斑点になった(立体の雲は視線に沿って多くの点を足すので、同じ距離でもなめらかになる)。
    float detail = 1.0 - smoothstep(0.25, 1.0, pixelKm);
    if (detail <= 0.0)
    {
        return depthFar * _EarthCloudParams.y;
    }
    // ノイズは周期で繰り返します(テクスチャの繰り返し)。1 画素の広さに合う mip を読みます。
    float3 q = p / EARTH_CLOUD_NOISE_KM;
    float lod = max(0.0, log2(max(pixelKm, 1e-3) * EARTH_CLOUD_NOISE_SIZE / EARTH_CLOUD_NOISE_KM));
    float shape = EarthCloudShapeRank(SAMPLE_TEXTURE3D_LOD(_EarthCloudNoise, sampler_EarthCloudNoise, q, lod));
    // 縁を細かい Worley でゆらします。
    float4 fine = SAMPLE_TEXTURE3D_LOD(_EarthCloudNoise, sampler_EarthCloudNoise, q * 5.0, lod + 2.32);
    float erosion = fine.g * 0.625 + fine.b * 0.25 + fine.a * 0.125;
    shape -= (erosion - 0.5) * 0.25;
    // 被覆が大きいほど閾値が下がり、雲が広がります。閾値の前後に幅を持たせ、縁をなだらかに薄くします
    // (幅が無いと、縁の硬い白い切り抜きになった)。
    float cloud = smoothstep(1.0 - coverage - 0.25, 1.0 - coverage + 0.35, shape);
    // 塊の中心ほど厚くします。被覆の大きい所(厚い雲の帯)は全体に厚くなります。
    float depthNear = cloud * (1.0 + 6.0 * coverage);
    return lerp(depthFar, depthNear, detail) * _EarthCloudParams.y;
}

// ---- 立体の雲(近くから見た雲) ----
// 雲の層は底 EARTH_CLOUD_BOTTOM_KM から、被覆に応じた頂(EarthCloudTopKm)まで。被覆の大きい所(厚い雲の帯)ほど背が高くなります。
// 雲の量は殻と揃えます: 高さ方向に積分した厚さが、殻の「真上から見た光学的厚さ」とおおむね同じになるよう、層の厚さで割ります。
// 形は殻と同じ被覆・同じ 3D ノイズから作るので、殻から立体へ切り替えても雲の場所は変わりません。
#define EARTH_CLOUD_BOTTOM_KM 0.8
// 高さの形(底は平ら、頂は丸い)を 0〜1 で積分した値。EarthCloudProfile の積分(1/12 + 1/3 + 1/4)。
#define EARTH_CLOUD_PROFILE_MEAN 0.6667

float EarthCloudTopKm(float coverage)
{
    return EARTH_CLOUD_BOTTOM_KM + 1.5 + 7.5 * coverage * coverage;
}

// 層の中の高さ h01(0 = 底、1 = 頂)での雲の多さの形。底の近くで急に増え、上半分で頂へ向けて減ります。
float EarthCloudProfile(float h01)
{
    return saturate(h01 * 6.0) * saturate((1.0 - h01) * 2.0);
}

// 立体の雲の、点 p(km)の光学的密度(1 km あたり)。pixelKm はその点での 1 画素の広さ(細部をどこまで描くか)。
// stepKm は視線に沿った段の間隔(細かいノイズをどこまで読むか)。
// cheap = true では縁の細かいノイズを読みません(太陽の方向へ光の通りを調べるときに使う)。
float EarthCloudVolumeDensity(float3 p, float pixelKm, float stepKm, bool cheap)
{
    float h = EarthCloudAltitudeKm(p);
    if (h <= EARTH_CLOUD_BOTTOM_KM)
    {
        return 0.0;
    }
    float coverage = EarthCloudCoverage(p, pixelKm);
    if (coverage < 0.01)
    {
        return 0.0;
    }
    float thickness = EarthCloudTopKm(coverage) - EARTH_CLOUD_BOTTOM_KM;
    float h01 = (h - EARTH_CLOUD_BOTTOM_KM) / thickness;
    if (h01 >= 1.0)
    {
        return 0.0;
    }
    float profile = EarthCloudProfile(h01);
    float alphaFar = clamp(coverage * 0.95, 0.0, 0.95);
    float depthFar = -log(1.0 - alphaFar);
    float scale = _EarthCloudParams.y / (thickness * EARTH_CLOUD_PROFILE_MEAN);
    float detail = 1.0 - smoothstep(0.5, 2.0, pixelKm);
    if (detail <= 0.0)
    {
        return depthFar * profile * scale;
    }
    float3 q = p / EARTH_CLOUD_NOISE_KM;
    float lod = max(0.0, log2(max(pixelKm, 1e-3) * EARTH_CLOUD_NOISE_SIZE / EARTH_CLOUD_NOISE_KM));
    float shape = EarthCloudShapeRank(SAMPLE_TEXTURE3D_LOD(_EarthCloudNoise, sampler_EarthCloudNoise, q, lod));
    // 頂と底の近くでは、ノイズの値が高い所だけを雲にします(塊の上が丸くなる)。
    shape -= (1.0 - profile) * 0.6;
    if (!cheap)
    {
        // 縁を細かい Worley で削ります。底は丸く、頂はもくもくと膨らむよう、高さで向きを変えます。
        // 細かい Worley(1 texel 約 75 m)は、視線に沿った段の間隔(stepKm)より細かい成分を mip の平均で読みます。
        // 段より細かい値を読むと、画素ごとの揺らぎで読む場所がずれるたびに値が大きく変わり、菱形の格子の模様になった。
        // 侵食の平均は 0.5(削る量 0)なので、平均で読んでも雲の量は偏りません。
        float fineLod = max(lod + 2.32, log2(max(stepKm, 1e-3) * EARTH_CLOUD_NOISE_SIZE * 5.0 / EARTH_CLOUD_NOISE_KM));
        float4 fine = SAMPLE_TEXTURE3D_LOD(_EarthCloudNoise, sampler_EarthCloudNoise, q * 5.0, fineLod);
        float erosion = fine.g * 0.625 + fine.b * 0.25 + fine.a * 0.125;
        erosion = lerp(erosion, 1.0 - erosion, saturate(h01 * 3.0));
        // 削る量は順位で ±0.12 ほど(0.25 倍では、塊が綿のようになめらかすぎた)。
        shape -= (erosion - 0.5) * 0.5;
    }
    // 近く(1 画素が 0.1 km 以下)では殻より狭い幅で閾値を切り、塊の中を濃くします(本物の積雲は 1 km あたり数十)。
    // 遠くの見た目と揃えるべきなのは「雲が覆う割合」(閾値で決まる)で、濃さの合計ではありません。
    // (殻と同じ幅と濃さでは、1 km あたり約 2 の薄い霧になり、近くで塊の輪郭が出なかった。
    //  逆にどこでも狭い幅にすると、軌道から見た雲が紙の切り抜きのような硬い縁になった。1 画素より細かい縁は、画素の中でぼける)
    float sharp = 1.0 - smoothstep(0.1, 1.0, pixelKm);
    float cloud = smoothstep(1.0 - coverage - lerp(0.25, 0.08, sharp), 1.0 - coverage + lerp(0.35, 0.12, sharp), shape);
    float depthNear = cloud * (1.0 + 6.0 * coverage) * lerp(1.0, 8.0, sharp);
    return lerp(depthFar * profile, depthNear, detail) * scale;
}

// 雲の中の点の明るさ(1 km あたりの散乱の強さを掛ける前の、散乱される光の放射輝度)。
// 太陽への光の通り(sunDepth、光学的厚さ)は、近くの 2 点と、頂までの道のりの見積もりから求めます。
// 多重散乱は、厚さを弱めた透過率で近似します(厚い雲の内側も真っ暗にならない)。
float3 EarthCloudInscatter(float3 p, float3 sun, float sunDepth, float phase, float h01)
{
    float3 up = normalize(p);
    float irradiance = _EarthAtmSun.w;
    float beer = max(exp(-sunDepth), 0.7 * exp(-0.25 * sunDepth));
    float powder = 1.0 - exp(-2.0 * sunDepth);
    // 殻と同じ明るさの式(太陽の光 ÷ π × 透過率 × 形の陰影 + 空の光)。殻から切り替えても明るさが跳ばないようにします。
    float3 direct = irradiance / PI * EarthSunTransmittance(p, sun) * beer * (0.6 + 0.4 * lerp(1.0, powder * 2.0, 0.5) * min(phase, 2.0));
    float3 ambient = irradiance * EarthSampleSkyIrradiance(up, sun) / PI * (0.5 + 0.5 * h01);
    return (direct + ambient) * 0.9;
}

// 雲の中の点 p(km)の、散乱される光の放射輝度。太陽への光の通りは、近くの 2 点(0.15 km と 0.6 km)と、
// 頂までの残りの道のり(雲の平均の濃さで見積もる)から求めます。
float3 EarthCloudLightAt(float3 p, float3 sun, float phase, float pixelKm)
{
    float3 up = normalize(p);
    float sunCosine = dot(sun, up);
    float coverage = EarthCloudCoverage(p, pixelKm);
    float thickness = EarthCloudTopKm(coverage) - EARTH_CLOUD_BOTTOM_KM;
    float h01 = saturate((EarthCloudAltitudeKm(p) - EARTH_CLOUD_BOTTOM_KM) / thickness);
    float nearDepth = EarthCloudVolumeDensity(p + sun * 0.15, pixelKm, 0.6, true) * 0.15
        + EarthCloudVolumeDensity(p + sun * 0.6, pixelKm, 0.6, true) * 0.45;
    float remaining = (1.0 - h01) * thickness / max(sunCosine, 0.05);
    float meanDensity = -log(1.0 - clamp(coverage * 0.95, 0.0, 0.95)) * _EarthCloudParams.y / (thickness * EARTH_CLOUD_PROFILE_MEAN);
    float sunDepth = nearDepth + max(remaining - 0.75, 0.0) * meanDensity * 0.5;
    return EarthCloudInscatter(p, sun, sunDepth, phase, h01);
}

// 視線に沿って立体の雲を積分します。origin: 目(km)、maxT: 形状までの距離(km)。pixelAngle: 1 画素の角度(ラジアン)。
// 戻り値は雲の放射輝度(不透明度を掛けた後)と不透明度。depthKm は不透明度で重みを付けた雲までの距離(手前の大気を重ねるため)。
// 段数はループの回数を実行時に決めます(手続きのノイズを使わず、テクスチャだけを読むので、FXC でもコンパイルできます)。
float4 EarthMarchCloudVolume(float3 origin, float3 direction, float maxT, float pixelAngle, float jitter, out float depthKm)
{
    depthKm = 0.0;
    float rb = _EarthAtmPlanet.x + EARTH_CLOUD_BOTTOM_KM;
    // 層の頂は、地面の高さの分(最大 EARTH_CLOUD_GROUND_MAX_KM)だけ上がりうる
    float rt = _EarthAtmPlanet.x + EarthCloudTopKm(1.0) + (_EarthGroundHeightParams.x > 0.5 ? EARTH_CLOUD_GROUND_MAX_KM : 0.0);
    float2 top = EarthRaySphere(origin, direction, rt);
    if (top.y <= 0.0)
    {
        return 0.0;
    }
    float2 bottom = EarthRaySphere(origin, direction, rb);
    float r = length(origin);
    float tStart = max(top.x, 0.0);
    float tEnd = top.y;
    if (r < rb)
    {
        tStart = bottom.y;
    }
    if (r >= rb && bottom.x > 0.0)
    {
        tEnd = bottom.x;
    }
    // 近くを細かく進みます(段の間隔を 2 乗で広げる)。遠い雲は霞みに隠れるので、層に入ってから 400 km 先までにします。
    // (等間隔だと、上から斜めに見たとき 1 段が数 km になり、段の長さに合わせて細部を消したため、雲の上面が模様のない平らな面になった)
    tEnd = min(min(tEnd, maxT), tStart + 400.0);
    if (tEnd <= tStart)
    {
        return 0.0;
    }
    const int steps = 96;
    float3 sun = normalize(_EarthAtmSun.xyz);
    float mu = dot(direction, sun);
    float phase = lerp(EarthHenyeyGreenstein(mu, -0.2), EarthHenyeyGreenstein(mu, 0.7), 0.6) * 4.0 * PI;
    float transmittance = 1.0;
    float3 light = 0.0;
    float weightSum = 0.0;
    float depthSum = 0.0;
    // 隣り合う 2 つの点(previousT と t)の間の区間ごとに積分します。両端のどちらかで区間が不透明に近い(光学的厚さ 0.5 超)なら、
    // 区間を 4 つに分け、分けた点ごとに濃さと光の当たり方を求め直します。雲の表面の位置の誤差が、区間の 1/4 になります。
    // (点の濃さだけで区間をまとめて扱うと、表面が点の位置でしか見つからず、揺らぎを止めると等高線の段々、
    //  揺らぎがあると菱形の格子の模様になった)
    float previousT = tStart;
    float previousDensity = 0.0;
    [loop]
    for (int i = 0; i < steps; i++)
    {
        float x = (i + jitter) / steps;
        float t = tStart + x * x * (tEnd - tStart);
        float dt = t - previousT;
        float3 p = origin + direction * t;
        // 1 画素の広さは、遠さと、区間の 1/4 の大きい方(区間よりずっと細かいノイズは、点ごとの揺らぎで粒になるため)。
        float pixelKm = max(t * pixelAngle, dt * 0.25);
        float density = EarthCloudVolumeDensity(p, pixelKm, dt, false);
        if (density < 1e-3 && previousDensity < 1e-3)
        {
            previousT = t;
            previousDensity = density;
            continue;
        }
        if (max(density, previousDensity) * dt > 0.5)
        {
            float partDt = dt * 0.25;
            for (int k = 0; k < 4; k++)
            {
                float tk = previousT + (k + 0.5) * partDt;
                float3 pk = origin + direction * tk;
                float dk = EarthCloudVolumeDensity(pk, pixelKm, dt, false);
                if (dk < 1e-3)
                {
                    continue;
                }
                float partT = exp(-dk * partDt);
                float partAbsorbed = transmittance * (1.0 - partT);
                light += partAbsorbed * EarthCloudLightAt(pk, sun, phase, pixelKm);
                depthSum += partAbsorbed * tk;
                weightSum += partAbsorbed;
                transmittance *= partT;
            }
        }
        else
        {
            // 薄い区間は、両端の平均の濃さで 1 回に積分し、光は区間の奥の点で求めます。
            float stepT = exp(-0.5 * (density + previousDensity) * dt);
            float absorbed = transmittance * (1.0 - stepT);
            light += absorbed * EarthCloudLightAt(p, sun, phase, pixelKm);
            depthSum += absorbed * t;
            weightSum += absorbed;
            transmittance *= stepT;
        }
        previousT = t;
        previousDensity = density;
        if (transmittance < 0.01)
        {
            break;
        }
    }
    depthKm = weightSum > 0.0 ? depthSum / weightSum : tEnd;
    return float4(light, 1.0 - transmittance);
}

// 殻(地表から heightKm)と視線の交点までの距離(km)。カメラより前の最初の交点、なければ −1。
float EarthShellDistance(float3 origin, float3 direction, float heightKm)
{
    float2 hit = EarthRaySphere(origin, direction, _EarthAtmPlanet.x + heightKm);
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

// 殻の雲の放射輝度と不透明度。p: 交点(km)、direction: 視線、depth: 真上から見た光学的厚さ。
// 明るさは、地表と同じ太陽の放射照度(_EarthAtmSun.w)から求めます。
float4 EarthShadeCloudShell(float3 p, float3 direction, float depth)
{
    float3 up = normalize(p);
    float3 sun = normalize(_EarthAtmSun.xyz);
    // 斜めに見るほど長い経路を通ります。雲の層は切れ切れなので、真横でも厚さは数倍までにします
    // (0.15 で打ち切ると、地球の縁で雲が一面に重なり、白い輪になった)。
    float slant = depth / max(abs(dot(direction, up)), 0.35);
    float alpha = 1.0 - exp(-slant);
    float sunCosine = dot(sun, up);
    // Beer-Powder: 太陽側の表面は明るく、厚い雲の内側は暗くなります。
    float sunDepth = depth / max(sunCosine, 0.1) * 0.5;
    float beerPowder = exp(-sunDepth) * (1.0 - exp(-2.0 * sunDepth)) * 2.0;
    float mu = dot(direction, sun);
    float phase = lerp(EarthHenyeyGreenstein(mu, -0.2), EarthHenyeyGreenstein(mu, 0.7), 0.6) * 4.0 * PI;
    float irradiance = _EarthAtmSun.w;
    // 雲の上面は拡散面に近い反射です(太陽が低いと暗い)。地球の縁で雲が暗くなるのは、この余弦のためです。
    float3 direct = irradiance / PI * EarthSunTransmittance(p, sun) * saturate(sunCosine);
    float3 ambient = irradiance * EarthSampleSkyIrradiance(up, sun) / PI;
    // 位相関数は形の陰影を付ける分だけにします(太陽を背にした向きで強く光らない)。
    float3 light = direct * (0.6 + 0.4 * beerPowder * min(phase, 2.0)) + ambient;
    return float4(light * 0.9, alpha);
}

// 地表の点 p(km)に落ちる雲の影(1 で影なし)。太陽方向に殻まで進んだ点の厚さから求めます。pixelKm は地表の 1 画素の広さ。
float EarthCloudShadow(float3 p, float pixelKm)
{
    if (!EarthCloudsEnabled())
    {
        return 1.0;
    }
    float3 sun = normalize(_EarthAtmSun.xyz);
    float sunCosine = dot(sun, normalize(p));
    if (sunCosine <= 0.0)
    {
        return 1.0;
    }
    float t = EarthShellDistance(p, sun, EARTH_CLOUD_SHELL_KM);
    if (t <= 0.0)
    {
        return 1.0;
    }
    float depth = EarthCloudShellOpticalDepth(p + sun * t, pixelKm);
    // 雲は前方へ強く散乱するので、雲の下も真っ暗にはなりません。
    return lerp(1.0, exp(-depth / max(sunCosine, 0.1) * 0.5), 0.85);
}

#endif
