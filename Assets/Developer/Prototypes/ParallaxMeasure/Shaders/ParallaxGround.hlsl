// 視差効果の測定用の地面(Development/ParallaxMeasure)。ParallaxGround.shader の2つのパスから使います。
//
// 高さ場 H(p) は 0..1 の手続き的な値ノイズです(3 m・0.6 m・0.12 m の3段、振幅比 20:6:2)。実際の高さ(m)は (H - ref) * heightScale で、
// 面(幾何の平面、y = 0)は H = ref の高さにあります。EarthToMoon の月面の足元の詳細層(レゴリス 2 cm + 細かい粒 0.6 cm)と同じ桁の振幅の代わりであり、
// 月面のテクスチャそのものではありません。
//
// 視差の方式(_PGMode):
//   0 Off    : 面の座標 p をそのまま使う。
//   1 Single : p の高さ s を1回だけ読み、目の方向へ s / v.y だけ座標をずらす(視差オフセット。以前 E2LunarSurface で試した方式と同じ)。
//   2 Pom    : 高さ場の厚み(最上面 (1-ref)*scale 〜 最下面 -ref*scale)を層に分け、目からの光線が最初に高さ場の下へ入る層を探し、直前の層との間を線形補間する。
// 座標の向き: v は面の点から目への単位ベクトル。光線が高さ y(負が下)にいる位置は p + v.xz / v.y * y です。
//
// C# の ParallaxMath(Runtime/ParallaxMath.cs)と同じ式です。式を変えるときは両方を変えます。
#ifndef PARALLAX_GROUND_INCLUDED
#define PARALLAX_GROUND_INCLUDED

float _PGMode;
float _PGHeightScale;
float _PGRefLevel;
float _PGMinEyeUp;
float _PGMaxSteps;
float _PGShading;
float4 _PGSunDir;
float _PGPlaneY;
// Analytic パス(Graphics.Blit)だけが使う: camera の位置・基底、x = tan(縦の半画角)、y = アスペクト、z = 1画素の角度(rad)
float4 _PGCamPos;
float4 _PGCamRight;
float4 _PGCamUp;
float4 _PGCamFwd;
float4 _PGProj;
float _PGOutput;
float4 _PGBackground;

#define PG_MIN_STEPS 8.0

uint PGHash(uint x, uint y)
{
    uint h = x * 374761393u + y * 668265263u;
    h = (h ^ (h >> 13)) * 1274126177u;
    return h ^ (h >> 16);
}

float PGLattice(int2 c)
{
    return float(PGHash(asuint(c.x), asuint(c.y)) & 0xFFFFFFu) / 16777216.0;
}

float PGNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = p - i;
    float2 u = f * f * (3.0 - 2.0 * f);
    int2 c = int2(i);
    float a = PGLattice(c);
    float b = PGLattice(c + int2(1, 0));
    float cc = PGLattice(c + int2(0, 1));
    float d = PGLattice(c + int2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(cc, d, u.x), u.y);
}

// 0..1(平均およそ 0.5)
float PGHeight01(float2 p)
{
    return (0.020 * PGNoise(p / 3.0) + 0.006 * PGNoise(p / 0.6 + 17.3) + 0.002 * PGNoise(p / 0.12 + 41.7)) / 0.028;
}

// 面の点 p(y = 平面)から目へ向かう単位ベクトル v に対する、光線が高さ場に当たる座標。
float2 PGSurfacePoint(float2 p, float3 v)
{
    if (_PGMode < 0.5)
    {
        return p;
    }
    float vy = max(v.y, _PGMinEyeUp);
    float2 dir = v.xz / max(vy, 1e-5);
    if (_PGMode < 1.5)
    {
        return p + dir * ((PGHeight01(p) - _PGRefLevel) * _PGHeightScale);
    }
    float top = (1.0 - _PGRefLevel) * _PGHeightScale;
    float bottom = -_PGRefLevel * _PGHeightScale;
    int steps = int(lerp(_PGMaxSteps, PG_MIN_STEPS, saturate(v.y)));
    steps = max(steps, 1);
    float dy = (top - bottom) / steps;
    float prevY = top;
    float prevF = top - (PGHeight01(p + dir * top) - _PGRefLevel) * _PGHeightScale;
    float hitY = bottom;
    float found = 0.0;
    [loop]
    for (int i = 1; i <= steps; i++)
    {
        float y = top - i * dy;
        float f = y - (PGHeight01(p + dir * y) - _PGRefLevel) * _PGHeightScale;
        float crossing = step(f, 0.0) * (1.0 - found);
        float t = prevF / max(prevF - f, 1e-9);
        hitY = lerp(hitY, lerp(prevY, y, t), crossing);
        found = max(found, crossing);
        prevY = y;
        prevF = f;
    }
    return p + dir * hitY;
}

// q: 高さ場に当たった座標。pixelFootprint: 面の上の1画素の大きさ(m、線の滑らかさ用)
float3 PGShade(float2 q, float pixelFootprint)
{
    float h = PGHeight01(q);
    float3 albedo = lerp(0.40, 0.62, h);
    float eps = 0.01;
    float gx = (PGHeight01(q + float2(eps, 0)) - PGHeight01(q - float2(eps, 0))) / (2.0 * eps) * _PGHeightScale;
    float gz = (PGHeight01(q + float2(0, eps)) - PGHeight01(q - float2(0, eps))) / (2.0 * eps) * _PGHeightScale;
    float3 n = normalize(float3(-gx, 1.0, -gz));
    float light = lerp(1.0, 0.25 + 0.75 * saturate(dot(n, normalize(_PGSunDir.xyz))), _PGShading);
    // 目印の線: 0.25 m ごとの細い線(1 cm)と 1 m ごとの太い線(3 cm)。面の座標 q に描くので、高さ場の上に貼った模様として動きます。
    float2 fine = abs(frac(q / 0.25 + 0.5) - 0.5) * 0.25;
    float2 coarse = abs(frac(q / 1.0 + 0.5) - 0.5) * 1.0;
    float aa = max(pixelFootprint, 1e-4);
    float fineLine = 1.0 - smoothstep(0.005, 0.005 + aa, min(fine.x, fine.y));
    float coarseLine = 1.0 - smoothstep(0.015, 0.015 + aa, min(coarse.x, coarse.y));
    float3 color = albedo * light;
    color = lerp(color, float3(0.15, 0.25, 0.55), fineLine * 0.8);
    color = lerp(color, float3(0.85, 0.2, 0.1), coarseLine);
    return color;
}

#endif
