// EarthToMoonの月面の平面座標(到着施設を原点とする東・北)と、その上の決まり(造成面)です。テクスチャに依存しない関数だけを置き、
// E2LunarSurface.hlsl(近景の層・小石)と、CPUの同じ定義(Runtime/Moon/EarthToMoonMoonFrame.cs)との一致を確かめるテスト用のcomputeから使います。
// 平面座標: 月の中心から見た方向で決めます(e,n)=R_s*(方向・東, 方向・北)。高さによらないので、地形の高さが変わっても模様は滑りません。
// 生成クレーターは月全体の共通部品(VGのPlanetCraters.hlsl。Moon・SolarSystemと同じ)で、ここには置きません。
#ifndef E2_LUNAR_PLANE_INCLUDED
#define E2_LUNAR_PLANE_INCLUDED

// 月面座標(到着施設を原点とする東・北)を使う範囲(m)。
#define E2_LUNAR_PLANE_EXTENT 60000.0
// 造成面(到着施設のパッド)の半幅(東・北)とフェザー(m)。EarthToMoonMoonFrameと同じです。生成クレーターも造成面の上では重み0です。
#define E2_LUNAR_PAD_HALF_EAST 55.0
#define E2_LUNAR_PAD_HALF_NORTH 45.0
#define E2_LUNAR_PAD_FEATHER 20.0

uint E2LunarHashU(uint3 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    return v.x ^ v.y ^ v.z;
}

float E2LunarUnit(uint h)
{
    return float(h & 0x00FFFFFFu) / 16777216.0;
}

// 矩形(半幅halfSize、フェザーfeather)の内側で1、外側で0になる重みです(共有coreのLocalSurfaceHeightOverrideと同じsmoothstep)。
float E2LunarRectWeight(float2 p, float2 halfSize, float feather)
{
    float t = saturate(min(halfSize.x - abs(p.x), halfSize.y - abs(p.y)) / feather);
    return t * t * (3.0 - 2.0 * t);
}

// E2LunarRectWeightの勾配です(フェザーの帯の中だけ0以外)。
float2 E2LunarRectWeightGradient(float2 p, float2 halfSize, float feather)
{
    float ex = halfSize.x - abs(p.x);
    float ny = halfSize.y - abs(p.y);
    float m = min(ex, ny);
    float t = m / feather;
    if (t <= 0.0 || t >= 1.0)
    {
        return 0.0;
    }
    float2 gm = float2(0.0, -sign(p.y));
    if (ex < ny)
    {
        gm = float2(-sign(p.x), 0.0);
    }
    return 6.0 * t * (1.0 - t) / feather * gm;
}

// 画素の月面座標moon(東・北・到着地点の月面からの上方向の成分)から、方向で決める平面座標を返します。radiusは到着地点の月面半径(m)です。
// (e,n)/|P|*radius で、|P|=sqrt(e²+n²+(radius+z)²) は月の中心からの距離です。float でも相対誤差は約1e-7(60kmで約6mm)です。
float2 E2LunarPlanePoint(float3 moon, float radius)
{
    float a = 1.0 + moon.z / radius;
    float k = rsqrt(a * a + dot(moon.xy, moon.xy) / (radius * radius));
    return moon.xy * k;
}

#endif
