// PlanetGradientNoise(PlanetHeightProvider.cs)の GPU 版。CPU と同じ格子・hash・gradient・quintic で、同じ点に同じ値を返す。
// 用途: メッシュの間隔では表せない短い波長の octave(CPU の帯域制限 BandWeight が落とした分)を、画素ごとの陰影・POM に足す。
//
// 契約:
//  - 格子の番号は 64 ビットの整数(uint2: x = 下位 32 ビット、y = 上位 32 ビット、2 の補数)。hash は CPU と同じ順(x 下位、x 上位、y 下位、…)に混ぜる。
//  - 惑星の座標 ÷ 波長は 10^9 周期に達するので float にしない。Cell の原点の格子番号と端数は CPU が double で求め(PlanetNoiseLattice.cs)、
//    shader は Cell の原点からの相対位置(m)÷ 波長だけを float で足す。細かい octave は 2 倍を正確に繰り返して作る(整数は桁送り、端数は 2 倍)。
//  - Cell ごとの値(1 層 4 つの float4、PlanetNoiseLattice.TryEncodeLayer が作る):
//      A = (x の 0〜23 ビット, x の 24〜47 ビット, y の 0〜23, y の 24〜47)  ※ 48 ビットの 2 の補数を 24 ビットずつ(float で正確)
//      B = (z の 0〜23, z の 24〜47, 最初の octave の番号 k0, octave の数(0 = 無効))
//      C = (原点の端数 x, y, z(0〜1), seed の下位 16 ビット)
//      D = (k0 の波長(m), k0 の振幅(m), 1 段ごとの振幅の比 2^-H, seed の上位 16 ビット)
#ifndef PLANET_GRADIENT_NOISE_INCLUDED
#define PLANET_GRADIENT_NOISE_INCLUDED

// 一度に足す octave の上限。画素の大きさで止まるので、通常は 4〜8 段。目の高さ 1 cm(画素 14.5 µm)の砂の層は、波長 3.9 mm〜30 µm の 8 段が実際に効き、
// 余裕を見て 16(CPU の層の最大 octave 数 = 砂の層 30 µm まで 16 段)。上限で切れても、足されないだけ(安全側)。
#define PLANET_NOISE_MAX_OCTAVES 16

uint PlanetNoiseMix(uint x)
{
    x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
    return x;
}

uint2 PlanetNoiseAdd(uint2 a, int b)
{
    uint2 c = uint2((uint)b, b < 0 ? 0xffffffffu : 0u);
    uint low = a.x + c.x;
    uint carry = low < a.x ? 1u : 0u;
    return uint2(low, a.y + c.y + carry);
}

uint2 PlanetNoiseShiftLeft(uint2 a, uint shift)
{
    if (shift == 0u)
        return a;
    return uint2(a.x << shift, (a.y << shift) | (a.x >> (32u - shift)));
}

// 24 ビット × 2 の float(48 ビットの 2 の補数)から 64 ビットの整数へ。
uint2 PlanetNoiseDecode(float chunk0, float chunk1)
{
    uint c0 = (uint)chunk0;
    uint c1 = (uint)chunk1;
    uint low = c0 | ((c1 & 0xffu) << 24);
    uint high = (c1 >> 8) | ((c1 & 0x800000u) != 0u ? 0xffff0000u : 0u);
    return uint2(low, high);
}

// 12 方向(立方体の辺の中点)。CPU の Corner の switch と同じ順(k = h % 12)を、分岐なしで作る:
// 4 つずつの組 g = k / 4 が 0 なら (a, b, 0)、1 なら (a, 0, b)、2 なら (0, a, b)。a は k の bit 0、b は bit 1 が立てば −1。
// (switch にすると画素ごとに分岐が分かれ、2560×1440 で数 ms 遅かった。)
float3 PlanetNoiseGradientVector(uint h)
{
    uint k = h % 12u;
    uint group = k >> 2;
    float a = (k & 1u) != 0u ? -1.0 : 1.0;
    float b = (k & 2u) != 0u ? -1.0 : 1.0;
    return float3(group < 2u ? a : 0.0, group == 0u ? b : (group == 2u ? a : 0.0), group == 0u ? 0.0 : b);
}

// 格子の (ix, iy, iz) の箱の中の端数 t(0〜1)での値と、格子の座標についての勾配。値は CPU と同じく ±1 で頭打ち(頭打ちのとき勾配は 0)。
// hash は x → y → z の順に混ぜるので、x の 2 通り、xy の 4 通りを先に作って共有する(結果は CPU の Hash と同じ)。
float PlanetNoiseSample(uint2 ix, uint2 iy, uint2 iz, uint seed, float3 t, out float3 gradient)
{
    uint2 x1 = PlanetNoiseAdd(ix, 1), y1 = PlanetNoiseAdd(iy, 1), z1 = PlanetNoiseAdd(iz, 1);
    uint hx[2];
    hx[0] = PlanetNoiseMix(PlanetNoiseMix(seed ^ ix.x) ^ ix.y);
    hx[1] = PlanetNoiseMix(PlanetNoiseMix(seed ^ x1.x) ^ x1.y);
    float3 u = t * t * t * (t * (t * 6.0 - 15.0) + 10.0);
    float3 du = 30.0 * t * t * (t * (t - 2.0) + 1.0);
    float value = 0.0;
    gradient = 0.0;
    [unroll]
    for (int a = 0; a < 2; a++)
    {
        [unroll]
        for (int b = 0; b < 2; b++)
        {
            uint2 yy = b == 0 ? iy : y1;
            uint hxy = PlanetNoiseMix(PlanetNoiseMix(hx[a] ^ yy.x) ^ yy.y);
            [unroll]
            for (int c = 0; c < 2; c++)
            {
                uint2 zz = c == 0 ? iz : z1;
                uint h = PlanetNoiseMix(PlanetNoiseMix(hxy ^ zz.x) ^ zz.y);
                float3 g = PlanetNoiseGradientVector(h);
                float3 d = t - float3(a, b, c);
                float dotted = dot(g, d);
                float wx = a == 0 ? 1.0 - u.x : u.x;
                float wy = b == 0 ? 1.0 - u.y : u.y;
                float wz = c == 0 ? 1.0 - u.z : u.z;
                float sx = a == 0 ? -du.x : du.x;
                float sy = b == 0 ? -du.y : du.y;
                float sz = c == 0 ? -du.z : du.z;
                float w = wx * wy * wz;
                value += w * dotted;
                gradient += w * g + dotted * float3(sx * wy * wz, wx * sy * wz, wx * wy * sz);
            }
        }
    }
    if (abs(value) > 1.0)
    {
        gradient = 0.0;
        return clamp(value, -1.0, 1.0);
    }
    return value;
}

// CPU の BandWeight と同じ: x = 波長 ÷ 間隔 が 4 以上で 1、2 以下で 0、その間は滑らかに。
float PlanetNoiseBandWeight(float wavelength, float spacing)
{
    float t = saturate((wavelength / max(spacing, 1.0e-30) - 2.0) / 2.0);
    return t * t * (3.0 - 2.0 * t);
}

// 1 層(PlanetAmplifiedHeightProvider 1 つ)の、メッシュが表せない分の高さ(m)と、その勾配(Cell の物体空間の向き、m/m)を足す。
// localMeters: Cell の球面上の原点からの、球面上の点の相対位置 R·(d − u0)(PlanetNoiseLocalMeters)。
// quadMeters: この Cell の quad の弧長(メッシュの帯域制限の間隔)。pixelMeters: 画素の地上の大きさ(これの 2〜4 倍の波長で消す)。
// compensate: 1 なら、メッシュに入っている octave のうち、頂点の法線(2 quad 幅の中心差分)が弱めた勾配の分も足す(陰影用)。0 なら落とした分だけ(形用)。
// minimumWeight: 重みがこれ以下の octave は評価しない(負荷を抑える。0 で全部)。minimumAmplitude: 重み × 振幅(m)がこれ以下の octave も評価しない。
void PlanetNoiseAccumulate(float4 A, float4 B, float4 C, float4 D, float3 localMeters, float quadMeters, float pixelMeters, float compensate,
    float minimumWeight, float minimumAmplitude, inout float height, inout float3 gradient)
{
    int count = (int)(B.w + 0.5);
    if (count <= 0)
        return;
    uint2 ix = PlanetNoiseDecode(A.x, A.y);
    uint2 iy = PlanetNoiseDecode(A.z, A.w);
    uint2 iz = PlanetNoiseDecode(B.x, B.y);
    uint k0 = (uint)(B.z + 0.5);
    uint seed = (uint)C.w | ((uint)D.w << 16);
    float wavelength = D.x;
    float amplitude = D.y;
    float3 base = C.xyz + localMeters / wavelength;
    float scale = 1.0;
    [loop]
    for (int j = 0; j < min(count, PLANET_NOISE_MAX_OCTAVES); j++)
    {
        float pixelWeight = PlanetNoiseBandWeight(wavelength, pixelMeters);
        if (pixelWeight <= 0.0)
            break;
        float meshWeight = PlanetNoiseBandWeight(wavelength, quadMeters);
        float phase = 6.28318530718 * quadMeters / wavelength;
        float response = phase > 1.0e-4 ? sin(phase) / phase : 1.0;
        float weight = saturate(1.0 - meshWeight * lerp(1.0, response, compensate)) * pixelWeight;
        if (weight > max(minimumWeight, 1.0e-3) && weight * amplitude > minimumAmplitude)
        {
            float3 s = base * scale;
            float3 m = floor(s);
            uint shift = (uint)j;
            uint2 lx = PlanetNoiseAdd(PlanetNoiseShiftLeft(ix, shift), (int)m.x);
            uint2 ly = PlanetNoiseAdd(PlanetNoiseShiftLeft(iy, shift), (int)m.y);
            uint2 lz = PlanetNoiseAdd(PlanetNoiseShiftLeft(iz, shift), (int)m.z);
            uint octaveSeed = PlanetNoiseMix(seed + 0x9e3779b9u * (k0 + (uint)j + 1u));
            float3 g;
            float n = PlanetNoiseSample(lx, ly, lz, octaveSeed, s - m, g);
            height += weight * amplitude * n;
            gradient += (weight * amplitude / wavelength) * g;
        }
        wavelength *= 0.5;
        amplitude *= D.z;
        scale *= 2.0;
    }
}

// 1 層の、波長が画素の 16 倍以下の octave の振幅の和(m。20 倍で 0 へ、2〜4 倍で画素のフェードと同じく 0 へ)。|足す高さ| の上界に使う
// (メッシュが落とす帯域は quad の 4 倍未満で、quad は画面で 2〜4.4 画素なので、16〜18 画素未満)。
// Cell の quad に依らず、octave の通し番号で数えるので、Cell・階層の境界で連続する(k0 より粗い octave も同じ式で数える)。
float PlanetNoiseAmplitudeBound(float4 B, float4 D, float pixelMeters)
{
    int count = (int)(B.w + 0.5);
    if (count <= 0)
        return 0.0;
    // k0 から j 段細かい octave の波長は D.x·2^-j(j は負もとる)。波長が画素の 20 倍の段から数える。
    int first = max((int)ceil(log2(D.x / (20.0 * pixelMeters))), -(int)(B.z + 0.5));
    float bound = 0.0;
    [loop]
    for (int j = first; j < count && j < first + PLANET_NOISE_MAX_OCTAVES; j++)
    {
        float wavelength = D.x * exp2(-(float)j);
        float coarse = 1.0 - smoothstep(16.0, 20.0, wavelength / pixelMeters);
        float fine = PlanetNoiseBandWeight(wavelength, pixelMeters);
        if (fine <= 0.0)
            break;
        bound += D.y * exp2((float)j * log2(max(D.z, 1.0e-6))) * coarse * fine;
    }
    return bound;
}

// 物体空間の点 p(Cell の原点 = 中心の方向 up に距離 originDistance の点からの相対位置)の、半径 radius の球面上の点の、球面上の原点からの相対位置 R·(d − up)。
// |up·D + p| − D(D = originDistance)を差だけで求め、大きな値どうしを引かない(float でも Cell の大きさの 2^-23 程度の誤差)。
float3 PlanetNoiseLocalMeters(float3 p, float3 up, float originDistance, float radius)
{
    float along = dot(up, p);
    float squared = dot(p, p);
    float twice = 2.0 * originDistance;
    float estimate = along + squared / twice;
    float lift = (twice * along + squared) / (twice + estimate);
    return (p - lift * up) * (radius / (originDistance + lift));
}

#endif
