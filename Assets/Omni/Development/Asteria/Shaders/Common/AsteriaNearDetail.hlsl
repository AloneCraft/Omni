// 地面の近接の細部（Virtual Object の R3、DevelopmentDocs/Plans/AsteriaVirtualObject.md）。自然の陸（陸・結晶地帯）の色むらと粒、微細な法線を手続きで足します。
// 模様は天体座標の位置の周期的な 3 次元値ノイズ（周期 _AsteriaNearOffset.w = 4096 m）。惑星の半径（6,500 km）の座標を float にすると 0.5 m 刻みになるので、
// C# の AsteriaShading が倍精度で求めた「カメラの位置を周期で割った余り」(_AsteriaNearOffset.xyz) に、画素のカメラ相対の位置を足して使います。
// 周期で繰り返すので、カメラが周期の境を越えて余りが変わっても模様は動きません。C# の AsteriaNearDetail と同じ式です。
// 使う側は AsteriaCommon.hlsl → AsteriaLayout.hlsl（AsteriaHash4、AsteriaUnit）→ AsteriaPatterns.hlsl（AsteriaResolved）の後に読みます。
#ifndef ASTERIA_NEAR_DETAIL_INCLUDED
#define ASTERIA_NEAR_DETAIL_INCLUDED

// x,y,z = カメラの天体座標 mod 周期（m）、w = 周期（m。0 なら近接の細部なし）
float4 _AsteriaNearOffset;

// 周期的な値ノイズ [0,1) と、位置 p (m) についての勾配（1/m）。cell は格子の大きさ（m。周期の約数）。
float AsteriaNearNoise(float3 p, float cell, uint seed, out float3 gradient)
{
    float3 q = p / cell;
    float3 fl = floor(q);
    float3 f = q - fl;
    float3 w = f * f * (3.0 - 2.0 * f);
    float3 dw = 6.0 * f * (1.0 - f);
    int n = max((int)round(_AsteriaNearOffset.w / cell), 1);
    int3 i = (int3)fl;
    i = ((i % n) + n) % n;
    float c[8];
    [unroll] for (int k = 0; k < 8; k++)
    {
        int3 o = int3(k & 1, (k >> 1) & 1, (k >> 2) & 1);
        int3 j = (i + o) % n;
        c[k] = AsteriaUnit(AsteriaHash4((uint)j.x, (uint)j.y, (uint)j.z, seed));
    }
    float x00 = lerp(c[0], c[1], w.x), x10 = lerp(c[2], c[3], w.x), x01 = lerp(c[4], c[5], w.x), x11 = lerp(c[6], c[7], w.x);
    float y0 = lerp(x00, x10, w.y), y1 = lerp(x01, x11, w.y);
    float dx = lerp(lerp(c[1] - c[0], c[3] - c[2], w.y), lerp(c[5] - c[4], c[7] - c[6], w.y), w.z);
    float dy = lerp(lerp(c[2] - c[0], c[3] - c[1], w.x), lerp(c[6] - c[4], c[7] - c[5], w.x), w.z);
    float dz = y1 - y0;
    gradient = float3(dw.x * dx, dw.y * dy, dw.z * dz) / cell;
    return lerp(y0, y1, w.z);
}

// 自然の陸の近接の細部。position = 画素のカメラ相対の位置（m）、footprint = 画素が覆う長さ（m、カメラ相対から求めた値）、
// weight = 自然の陸の度合い。albedoScale は色に掛ける倍率（平均 1）、slope は高さの勾配（無次元。法線を -slope だけ傾ける）。
// 格子が画素の 4 倍以下の層は平均（倍率 1、勾配 0）へ置き換えるので、遠景でちらつかず、色も変わらない。
void AsteriaNearDetail(float3 position, float footprint, float weight, out float albedoScale, out float3 slope)
{
    albedoScale = 1.0;
    slope = 0.0;
    if (_AsteriaNearOffset.w <= 0.0 || weight <= 0.0)
    {
        return;
    }
    float3 p = _AsteriaNearOffset.xyz + position;
    // 格子の大きさ（m）、色むらの強さ、高さの振幅（格子の大きさに対する比）
    static const float cells[9] = { 256.0, 64.0, 16.0, 4.0, 1.0, 0.25, 0.0625, 0.015625, 0.00390625 };
    static const float tint[9] = { 0.16, 0.16, 0.18, 0.20, 0.16, 0.14, 0.12, 0.10, 0.08 };
    static const float relief[9] = { 0.0, 0.0, 0.0, 0.0, 0.0, 0.10, 0.18, 0.22, 0.25 };
    float scale = 1.0;
    [unroll] for (int o = 0; o < 9; o++)
    {
        float resolved = AsteriaResolved(cells[o], footprint) * weight;
        if (resolved <= 0.0)
        {
            continue;
        }
        float3 g;
        float v = AsteriaNearNoise(p, cells[o], 0xA57Eu + 131u * (uint)o, g);
        scale += tint[o] * (2.0 * v - 1.0) * resolved;
        slope += relief[o] * cells[o] * g * resolved;
    }
    albedoScale = max(scale, 0.2);
}

#endif
