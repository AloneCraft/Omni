// Shader Graph の見本（Verification/Functions/Shaders/GraphSamples）の Custom Function ノードが共通に使う部品。
// global も材質の定数も持たない自己完結のコードです（CosmicScale の Common/CosmicNoise.hlsl・CosmicSkyFunctions.hlsl と同じ式を写したもの。
// 見本を CosmicScale のデモに依存させないため）。ハッシュは整数演算なので、D3D12 と WebGPU で同じ模様になります。
#ifndef OMNI_GRAPH_COMMON_INCLUDED
#define OMNI_GRAPH_COMMON_INCLUDED

// ── ハッシュとノイズ ──
uint3 OmniGraphPcg3(uint3 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    return v;
}

// 整数格子点の [0,1) の乱数3つ。
float3 OmniGraphHash3(int3 p) { return float3(OmniGraphPcg3(asuint(p))) * (1.0 / 4294967296.0); }

float3 OmniGraphQuintic(float3 t) { return t * t * t * (t * (t * 6.0 - 15.0) + 10.0); }

// 3次元の勾配ノイズ（-1..1 程度）。
float OmniGraphNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = p - i;
    int3 c = (int3)i;
    float3 u = OmniGraphQuintic(f);
    float n000 = dot(OmniGraphHash3(c + int3(0, 0, 0)) * 2.0 - 1.0, f - float3(0, 0, 0));
    float n100 = dot(OmniGraphHash3(c + int3(1, 0, 0)) * 2.0 - 1.0, f - float3(1, 0, 0));
    float n010 = dot(OmniGraphHash3(c + int3(0, 1, 0)) * 2.0 - 1.0, f - float3(0, 1, 0));
    float n110 = dot(OmniGraphHash3(c + int3(1, 1, 0)) * 2.0 - 1.0, f - float3(1, 1, 0));
    float n001 = dot(OmniGraphHash3(c + int3(0, 0, 1)) * 2.0 - 1.0, f - float3(0, 0, 1));
    float n101 = dot(OmniGraphHash3(c + int3(1, 0, 1)) * 2.0 - 1.0, f - float3(1, 0, 1));
    float n011 = dot(OmniGraphHash3(c + int3(0, 1, 1)) * 2.0 - 1.0, f - float3(0, 1, 1));
    float n111 = dot(OmniGraphHash3(c + int3(1, 1, 1)) * 2.0 - 1.0, f - float3(1, 1, 1));
    float x00 = lerp(n000, n100, u.x), x10 = lerp(n010, n110, u.x);
    float x01 = lerp(n001, n101, u.x), x11 = lerp(n011, n111, u.x);
    return lerp(lerp(x00, x10, u.y), lerp(x01, x11, u.y), u.z) * 1.6;
}

// 帯域制限した fBm（-1..1 程度）。画素の大きさ footprint（座標の単位）より細かい段は平均へ溶かします（遠くでちらつかない）。
float OmniGraphFbm(float3 p, int octaves, float footprint, float lacunarity, float gain)
{
    float sum = 0, amplitude = 0.5, frequency = 1.0, norm = 0;
    [loop] for (int k = 0; k < octaves; k++)
    {
        float w = saturate(1.5 - 2.0 * frequency * footprint);
        if (w <= 0.0) break;
        sum += amplitude * w * OmniGraphNoise(p * frequency + float(k) * 17.13);
        norm += amplitude;
        amplitude *= gain; frequency *= lacunarity;
    }
    return norm > 0 ? sum / norm : 0;
}

// 動く Worley（細胞）。特徴点は格子ごとのハッシュの位置のまわりを時間でゆっくり回ります。x = 最近距離 F1、y = 2番目 F2。
float2 OmniGraphWorley(float3 p, float time, float wobble)
{
    float3 i = floor(p);
    float3 f = p - i;
    int3 c = (int3)i;
    float f1 = 8.0, f2 = 8.0;
    [unroll] for (int z = -1; z <= 1; z++)
    [unroll] for (int y = -1; y <= 1; y++)
    [unroll] for (int x = -1; x <= 1; x++)
    {
        int3 o = int3(x, y, z);
        float3 h = OmniGraphHash3(c + o);
        float3 jitter = 0.5 + (h - 0.5) * 0.8 + wobble * 0.18 * sin(time * (0.6 + h.yzx) + h.zxy * 6.2831);
        float3 d = float3(o) + jitter - f;
        float dd = dot(d, d);
        if (dd < f1) { f2 = f1; f1 = dd; } else if (dd < f2) { f2 = dd; }
    }
    return sqrt(float2(f1, f2));
}

// ── 回転と流れ ──
float3 OmniGraphRotateY(float3 p, float angle)
{
    float s = sin(angle), c = cos(angle);
    return float3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
}

// 2位相の周期リセット（flow map と同じ考え方）。巻きすぎを防ぎつつ、場所ごとに違う速さの流れを表します。
void OmniGraphFlowPhase(float t, float period, int j, out float tau, out float weight, out float epoch)
{
    float x = t / period + 0.5 * j;
    epoch = floor(x);
    tau = x - epoch;
    weight = 1.0 - abs(2.0 * tau - 1.0);
}

// ── 色 ──
// 黒体の色（線形 sRGB、輝度でおおよそ正規化）。1000〜40000 K の近似。
float3 OmniGraphBlackbody(float kelvin)
{
    float t = clamp(kelvin, 1000.0, 40000.0) / 100.0;
    float r = t <= 66.0 ? 1.0 : saturate(1.29293618 * pow(t - 60.0, -0.1332047592));
    float g = t <= 66.0 ? saturate(0.39008157 * log(t) - 0.63184144) : saturate(1.12989086 * pow(t - 60.0, -0.0755148492));
    float b = t >= 66.0 ? 1.0 : (t <= 19.0 ? 0.0 : saturate(0.54320679 * log(t - 10.0) - 1.19625409));
    float3 srgb = float3(r, g, b);
    float3 linearColor = srgb * srgb * (srgb * 0.3 + 0.7);
    float luminance = dot(linearColor, float3(0.2126, 0.7152, 0.0722));
    return linearColor / max(luminance, 1e-3);
}

// 黒体の色度（最大の成分で正規化、0..1）。
float3 OmniGraphBlackbodyChroma(float kelvin)
{
    float3 c = OmniGraphBlackbody(kelvin);
    return c / max(max(c.r, c.g), max(c.b, 1e-4));
}

// ── 形 ──
// 原点を中心とする半径 radius の球と光線の交点（入る t、出る t）。交わらなければ x > y。
float2 OmniGraphRaySphere(float3 origin, float3 direction, float radius)
{
    float b = dot(origin, direction);
    float c = dot(origin, origin) - radius * radius;
    float h = b * b - c;
    if (h < 0.0) return float2(1.0, -1.0);
    h = sqrt(h);
    return float2(-b - h, -b + h);
}

// ── 星空（手続き生成、画素の角度の大きさで描くので画面の解像度で鋭い） ──
float3 OmniGraphStarLayer(float3 d, float density, float probability, float pixelAngle, int layer)
{
    float3 p = d * density;
    int3 cell = (int3)floor(p);
    float3 h = OmniGraphHash3(cell + int3(layer * 131, 7, 3));
    if (h.x > probability) return 0;
    float3 h2 = OmniGraphHash3(cell + int3(19, layer * 37, 101));
    float3 star = normalize((float3(cell) + 0.5 + (h2 - 0.5) * 0.4) / density);
    float distance = length(d - star);
    float size = max(pixelAngle * 0.75, 1e-6);
    float core = exp(-distance * distance / (size * size));
    float magnitude = pow(h.y, 10.0) * 4.0 + 0.04;
    return OmniGraphBlackbody(lerp(3200.0, 11000.0, h.z * h.z)) * core * magnitude;
}

float3 OmniGraphStars(float3 d, float pixelAngle)
{
    return OmniGraphStarLayer(d, 40.0, 0.35, pixelAngle, 0) * 1.4 +
        OmniGraphStarLayer(d, 120.0, 0.16, pixelAngle, 1) * 0.6 +
        OmniGraphStarLayer(d, 360.0, 0.035, pixelAngle, 2) * 0.35;
}

#endif
