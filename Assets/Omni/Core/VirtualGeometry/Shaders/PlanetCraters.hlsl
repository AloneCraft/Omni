// 天体全体の生成クレーター(GPU 版)。CPU の正本 PlanetCraterField.cs と同じ定義で、同じ点に同じクレーターを返す。
// 用途: 画素ごとの陰影(法線の勾配・明るさの比・太陽の影)。地形メッシュの凹みは CPU(PlanetCraterHeightProvider)が入れ、陰影はここで 1 回だけ付ける。
//
// 契約(Cell ごとの値。PlanetCraterShadingSource が書く):
//   _VGCraterInfo     = (段の数(0 = 無効), 基準球の半径 R(m), 最も小さい段の最小直径(m), 平衡分布の上限(m))
//   _VGCraterLatticeA = (段 0 の格子の x の 0〜23 ビット, 24〜47 ビット, y の 0〜23, 24〜47)  ※ Cell の球面上の原点 R·up ÷ 段 0 のマス
//   _VGCraterLatticeB = (z の 0〜23, 24〜47, seed の下位 16 ビット, 上位 16 ビット)
//   _VGCraterLatticeC = (原点の端数 x, y, z(0〜1), 置かない範囲の数)
//   _VGCraterKeepOut[i]       = (範囲の中心 − Cell の球面上の原点(m), 半径(m))
//   _VGCraterKeepOutParams[i] = (この直径以上を置かない(m), 影響半径を足すか(0/1), 0, 0)
// 位置は Cell の球面上の原点からの相対位置(PlanetNoiseLocalMeters)。画素ごとの格子の座標は「端数 + 相対位置 ÷ マス」を 2 倍ずつ細かくして作る
// (整数部は桁送り。PlanetGradientNoise と同じ)。
#ifndef VG_PLANET_CRATERS_INCLUDED
#define VG_PLANET_CRATERS_INCLUDED
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetGradientNoise.hlsl"

#define VG_CRATER_MAX_LEVELS 16
#define VG_CRATER_MAX_KEEPOUTS 4
#define VG_CRATER_GEOMETRY_MIN_CELLS 6.0
#define VG_CRATER_GEOMETRY_FULL_CELLS 12.0

float4 _VGCraterInfo;
float4 _VGCraterLatticeA, _VGCraterLatticeB, _VGCraterLatticeC;
float4 _VGCraterKeepOut[VG_CRATER_MAX_KEEPOUTS];
float4 _VGCraterKeepOutParams[VG_CRATER_MAX_KEEPOUTS];

struct VGCrater
{
    float3 offset;      // 画素の点 − クレーターの中心(m)
    float radius;
    float depth;
    float rim;
    float terrace;
    float fresh;
    float degrade;
    float elongation;
    float lobePhase;
    float3 axis;
};

float VGCraterUnit(uint h)
{
    return float(h & 0x00FFFFFFu) / 16777216.0;
}

uint VGCraterNext(uint h, uint salt)
{
    return PlanetNoiseMix(h + salt);
}

// CPU の PlanetGradientNoise.Hash と同じ順(x 下位、x 上位、y 下位、…)。
uint VGCraterHash(uint2 x, uint2 y, uint2 z, uint seed)
{
    uint h = seed;
    h = PlanetNoiseMix(h ^ x.x); h = PlanetNoiseMix(h ^ x.y);
    h = PlanetNoiseMix(h ^ y.x); h = PlanetNoiseMix(h ^ y.y);
    h = PlanetNoiseMix(h ^ z.x); h = PlanetNoiseMix(h ^ z.y);
    return h;
}

float VGCraterSmoothMin(float a, float b, float k)
{
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    return lerp(b, a, h) - k * h * (1.0 - h);
}

// 古さ age から深さ・縁・段差・新しさ・崩れ具合(PlanetCraterField.Shape と同じ)。
void VGCraterShape(float age, float diameter, inout VGCrater c)
{
    float ratio;
    if (age < 0.05)
        ratio = lerp(0.2, 0.15, age / 0.05);
    else if (age < 0.30)
        ratio = lerp(0.15, 0.06, (age - 0.05) / 0.25);
    else
        ratio = lerp(0.06, 0.015, (age - 0.30) / 0.70);
    c.fresh = saturate((0.05 - age) / 0.05);
    c.degrade = smoothstep(0.05, 0.6, age);
    c.depth = diameter * ratio;
    c.rim = c.depth * 0.2 * (1.0 - c.degrade);
    c.terrace = c.depth * 0.18 * c.fresh;
}

// 断面の高さ(PlanetCraterField.Height と同じ)。
float VGCraterHeight(VGCrater c, float d)
{
    float x = d / c.radius;
    float t = saturate((x - 0.38) / 0.14);
    float inner = c.rim + c.depth * (x * x - 1.0) + c.terrace * (t * t * (3.0 - 2.0 * t) - 1.0);
    float xo = max(x, 0.3);
    float outer = c.rim / (xo * xo * xo) * (1.0 - smoothstep(1.2, 2.0, x));
    float sharp = VGCraterSmoothMin(inner, outer, 0.6 * c.rim + 0.08 * c.depth);
    float soft = -c.depth * (1.0 - smoothstep(0.0, 1.6, x));
    return lerp(sharp, soft, c.degrade);
}

// 楕円の軸の座標(u, v)でのゆがめた距離(PlanetCraterField.WarpedDistance と同じ)。
float VGCraterWarped(VGCrater c, float u, float v)
{
    float rho = sqrt(u * u / c.elongation + v * v * c.elongation);
    float lobe = 1.0 + 0.05 * sin(3.0 * atan2(v, u) + c.lobePhase);
    return rho / lobe;
}

// 画素の接平面(法線 n)の、楕円の軸の向き e1 と直交する e2。
void VGCraterFrame(VGCrater c, float3 n, out float3 e1, out float3 e2)
{
    float3 a = c.axis - n * dot(c.axis, n);
    float al = length(a);
    if (al > 1e-6)
    {
        e1 = a / al;
    }
    else
    {
        float3 t = abs(n.x) < 0.9 ? float3(1, 0, 0) : float3(0, 1, 0);
        t -= n * dot(t, n);
        e1 = normalize(t);
    }
    e2 = cross(n, e1);
}

// 段 level のマス(64 ビットの格子番号)の候補を作る。cellRel は「マスの角 − 画素」(マスの単位)。
// localSphere は画素の点の、Cell の球面上の原点からの相対位置(m)。n は画素の単位方向。
bool VGCraterTry(uint2 ix, uint2 iy, uint2 iz, uint levelSeed, float dMin, float cell, float3 cellRel,
    float3 localSphere, float3 n, out VGCrater c)
{
    c = (VGCrater)0;
    uint h = VGCraterHash(ix, iy, iz, levelSeed);
    float expected = 0.0794 * 0.75 / (dMin * dMin) * cell * cell;
    float limit = _VGCraterInfo.w;
    if (dMin > limit)
        expected *= limit / dMin;
    if (VGCraterUnit(h) >= expected)
        return false;
    uint h2 = VGCraterNext(h, 0x9E3779B9u);
    uint h3 = VGCraterNext(h2, 0x85EBCA6Bu);
    uint h4 = VGCraterNext(h3, 0xC2B2AE35u);
    uint h5 = VGCraterNext(h4, 0x27D4EB2Fu);
    uint h6 = VGCraterNext(h5, 0x165667B1u);
    uint h7 = VGCraterNext(h6, 0xD3A2646Cu);
    float3 off = 0.25 + 0.5 * float3(VGCraterUnit(h3), VGCraterUnit(h4), VGCraterUnit(h5));
    float3 q = (cellRel + off) * cell;     // 候補の点 − 画素の点(m)
    float radius = _VGCraterInfo.y;
    // 候補の点の基準球からの高さ |q| − R(画素の点は基準球の上)。大きな値どうしを引かない。
    float along = dot(n, q);
    float s = (2.0 * radius * along + dot(q, q)) / (2.0 * radius + along);
    if (!(s >= -0.5 * cell && s < 0.5 * cell))
        return false;
    float diameter = dMin / sqrt(1.0 - 0.75 * VGCraterUnit(h2));
    c.radius = diameter * 0.5;
    // 中心 = R·q/|q|。中心 − 画素 = q(1 − k) − n·R·k(k = s / (R + s))。
    float k = s / (radius + s);
    float3 centerRel = q * (1.0 - k) - n * (radius * k);
    c.offset = -centerRel;
    int zones = (int)(_VGCraterLatticeC.w + 0.5);
    [loop]
    for (int z = 0; z < min(zones, VG_CRATER_MAX_KEEPOUTS); z++)
    {
        float4 zone = _VGCraterKeepOut[z];
        float4 p = _VGCraterKeepOutParams[z];
        if (diameter < p.x)
            continue;
        float reach = zone.w + (p.y > 0.5 ? 2.0 * c.radius : 0.0);
        if (length(localSphere + centerRel - zone.xyz) < reach)
            return false;
    }
    VGCraterShape(VGCraterUnit(h6), diameter, c);
    c.axis = float3(VGCraterUnit(h7) - 0.5, VGCraterUnit(VGCraterNext(h7, 0x2545F491u)) - 0.5, VGCraterUnit(VGCraterNext(h7, 0x9E3779B1u)) - 0.5);
    c.elongation = 1.0 + 0.15 * VGCraterUnit(VGCraterNext(h6, 0x5BD1E995u));
    c.lobePhase = VGCraterUnit(VGCraterNext(h6, 0x68E31DA4u)) * 6.28318530718;
    return true;
}

// 段 level の画素の格子の座標(マスの単位)と、整数部の基準(段 0 の格子番号を level 桁送りしたもの)。
void VGCraterLevelLattice(float3 localSphere, int level, out float3 s, out uint2 bx, out uint2 by, out uint2 bz)
{
    float cell0 = 4.0 * _VGCraterInfo.z * exp2(_VGCraterInfo.x - 1.0);
    float3 base = _VGCraterLatticeC.xyz + localSphere / cell0;
    s = base * exp2((float)level);
    uint shift = (uint)level;
    bx = PlanetNoiseShiftLeft(PlanetNoiseDecode(_VGCraterLatticeA.x, _VGCraterLatticeA.y), shift);
    by = PlanetNoiseShiftLeft(PlanetNoiseDecode(_VGCraterLatticeA.z, _VGCraterLatticeA.w), shift);
    bz = PlanetNoiseShiftLeft(PlanetNoiseDecode(_VGCraterLatticeB.x, _VGCraterLatticeB.y), shift);
}

uint VGCraterLevelSeed(int level)
{
    uint seed = (uint)_VGCraterLatticeB.z | ((uint)_VGCraterLatticeB.w << 16);
    return PlanetNoiseMix(seed + 0x9e3779b9u * (uint)(level + 1));
}

// 地形メッシュ(間隔 spacing m)が持つクレーターの高さ(m)。PlanetCraterField.FieldHeight と同じ(検証用)。
float VGPlanetCraterFieldHeight(float3 localSphere, float3 n, float spacing)
{
    int levels = (int)(_VGCraterInfo.x + 0.5);
    float sum = 0.0;
    [loop]
    for (int m = 0; m < min(levels, VG_CRATER_MAX_LEVELS); m++)
    {
        float dMin = _VGCraterInfo.z * exp2((float)(levels - 1 - m));
        if (dMin * 2.0 <= VG_CRATER_GEOMETRY_MIN_CELLS * spacing)
            continue;
        float cell = 4.0 * dMin;
        float3 s;
        uint2 bx, by, bz;
        VGCraterLevelLattice(localSphere, m, s, bx, by, bz);
        float3 mf = floor(s - 0.5);
        uint seed = VGCraterLevelSeed(m);
        [loop]
        for (int k = 0; k <= 1; k++)
        {
            for (int j = 0; j <= 1; j++)
            {
                for (int i = 0; i <= 1; i++)
                {
                    float3 corner = mf + float3(i, j, k);
                    VGCrater c;
                    if (!VGCraterTry(PlanetNoiseAdd(bx, (int)corner.x), PlanetNoiseAdd(by, (int)corner.y), PlanetNoiseAdd(bz, (int)corner.z),
                        seed, dMin, cell, corner - s, localSphere, n, c))
                        continue;
                    if (length(c.offset) > c.radius * 2.5)
                        continue;
                    float3 e1, e2;
                    VGCraterFrame(c, n, e1, e2);
                    float3 o = c.offset - n * dot(c.offset, n);
                    float d = VGCraterWarped(c, dot(o, e1), dot(o, e2));
                    if (d >= c.radius * 2.0)
                        continue;
                    sum += smoothstep(VG_CRATER_GEOMETRY_MIN_CELLS, VG_CRATER_GEOMETRY_FULL_CELLS, c.radius * 2.0 / spacing) * VGCraterHeight(c, d);
                }
            }
        }
    }
    return sum;
}

// 画素の陰影にクレーターを足す。
// localSphere: 画素の点の、Cell の球面上の原点からの相対位置(m、PlanetNoiseLocalMeters)。n: 画素の単位方向。sun: 太陽への単位方向(n と同じ座標)。
// pixelMeters: 画素の地上の大きさ。weight: 呼び出し側の重み(造成面などで 0)。
// gradient: 接平面の高さの勾配(n と同じ座標。法線は normalize(法線 − gradient))。ratio: 明るさの比(掛ける)。shadow: 太陽の影(1 で影なし、min を取る)。
// 段は大きい方から調べ、画面で最小直径が 3〜8 画素の段から現す(それより小さい段は描かない)。
void VGPlanetCraters(float3 localSphere, float3 n, float3 sun, float pixelMeters, float weight,
    inout float3 gradient, inout float ratio, inout float shadow)
{
    int levels = (int)(_VGCraterInfo.x + 0.5);
    if (levels <= 0 || weight <= 0.0)
        return;
    float sunUp = dot(sun, n);
    float3 sunFlat = sun - n * sunUp;
    float sunFlatLength = max(length(sunFlat), 1e-4);
    float sunSlope = sunUp / sunFlatLength;
    [loop]
    for (int m = 0; m < min(levels, VG_CRATER_MAX_LEVELS); m++)
    {
        float dMin = _VGCraterInfo.z * exp2((float)(levels - 1 - m));
        float w = smoothstep(3.0, 8.0, dMin / max(pixelMeters, 1e-5)) * weight;
        if (w <= 0.0)
            break;
        float cell = 4.0 * dMin;
        float3 s;
        uint2 bx, by, bz;
        VGCraterLevelLattice(localSphere, m, s, bx, by, bz);
        float3 mf = floor(s - 0.5);
        uint seed = VGCraterLevelSeed(m);
        [loop]
        for (int k = 0; k <= 1; k++)
        {
            for (int j = 0; j <= 1; j++)
            {
                for (int i = 0; i <= 1; i++)
                {
                    float3 corner = mf + float3(i, j, k);
                    VGCrater c;
                    if (!VGCraterTry(PlanetNoiseAdd(bx, (int)corner.x), PlanetNoiseAdd(by, (int)corner.y), PlanetNoiseAdd(bz, (int)corner.z),
                        seed, dMin, cell, corner - s, localSphere, n, c))
                        continue;
                    if (length(c.offset) > c.radius * 2.5)
                        continue;
                    float3 e1, e2;
                    VGCraterFrame(c, n, e1, e2);
                    float3 o = c.offset - n * dot(c.offset, n);
                    float u = dot(o, e1), v = dot(o, e2);
                    float d = VGCraterWarped(c, u, v);
                    if (d >= c.radius * 2.0)
                        continue;
                    float h0 = VGCraterHeight(c, d);
                    float e = c.radius * 0.03;
                    float gu = (VGCraterHeight(c, VGCraterWarped(c, u + e, v)) - h0) / e;
                    float gv = (VGCraterHeight(c, VGCraterWarped(c, u, v + e)) - h0) / e;
                    gradient += (e1 * gu + e2 * gv) * w;
                    float x = d / c.radius;
                    if (x < 1.0)
                    {
                        // 新しいクレーターの内側は未熟なレゴリスでわずかに明るい。
                        ratio *= lerp(1.0, 1.08, c.fresh * w * (1.0 - smoothstep(0.7, 1.0, x)));
                        if (sunUp > 0.0 && c.degrade < 1.0)
                        {
                            // 太陽への半直線が縁を出る点を、楕円を円に戻した座標で解析的に求める(ふちの波は無視する)。
                            float root = sqrt(c.elongation);
                            float2 pw = float2(u / root, v * root);
                            float2 sw = float2(dot(sunFlat, e1) / root, dot(sunFlat, e2) * root) / sunFlatLength;
                            float lambda = max(length(sw), 1e-4);
                            sw /= lambda;
                            float b = dot(pw, sw);
                            float exitW = -b + sqrt(max(b * b - dot(pw, pw) + c.radius * c.radius, 0.0));
                            float over = VGCraterHeight(c, c.radius) - h0 - sunSlope * exitW / lambda;
                            // 影の境目は柔らかく(0.1r)、はっきりした影は新しいものだけ(崩れたものほど弱め、2 乗で早く消す)。
                            float occlusion = saturate(over / (0.1 * c.radius + 1e-4));
                            float keep = (1.0 - c.degrade) * (1.0 - c.degrade);
                            shadow = min(shadow, lerp(1.0, 1.0 - 0.9 * occlusion, w * keep));
                        }
                    }
                    else
                    {
                        // 新しいクレーターの周りの明るい噴出物の輪(縁から 2r まで)。
                        ratio *= 1.0 + 0.25 * c.fresh * w * (1.0 - smoothstep(1.0, 2.0, x));
                    }
                }
            }
        }
    }
}
#endif
