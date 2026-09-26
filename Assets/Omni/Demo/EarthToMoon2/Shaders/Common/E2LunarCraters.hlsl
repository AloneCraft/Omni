// EarthToMoon2の月面の生成クレーター(E3)の場です。テクスチャに依存しない関数だけを置き、
// E2LunarSurface.hlsl(陰影)と、CPUの同じ定義(Runtime/Moon/EarthToMoon2CraterField.cs、地形メッシュの凹み・接地)との一致を確かめるテスト用のcomputeから使います。
// 定義を変えるときは、EarthToMoon2CraterField.csも同じに変えます(EarthToMoon2CraterFieldTestsがGPUとCPUの一致を確かめます)。
//
// 大きさによる分担: 実データ(SLDEM、到着地点の±9.5km、約59m/画素)で分かる大きさ(直径250m以上)のクレーターは実データの凹みに任せ、
// 生成クレーターはそれより小さいものだけにします(写真にないクレーターを乱数で足さないため)。実データの外では1km以下をすべて使います。
// 残すかどうかはクレーターごとに中心の位置で決めます(画素ごとに決めると、範囲の境目で半分だけ薄いクレーターになりました)。
// 平面座標: 到着地点を原点とする東・北を、月の中心から見た方向で決めます(e,n)=R_s*(方向・東, 方向・北)。
// 高さによらないので、地形メッシュの凹みやLODの補間で高さが変わってもクレーターは滑りません。
// 造成面(55x45m、フェザー20m、EarthToMoon2MoonSurfaceの造成層と同じ寸法)の上には凹みも陰影も出しません。
#ifndef E2_LUNAR_CRATERS_INCLUDED
#define E2_LUNAR_CRATERS_INCLUDED

// 小クレーターの段数(直径0.5mから1オクターブずつ)と、平衡分布に従う最後の段の下限直径(m)。これより大きい段は生成分布です。
#define E2_LUNAR_CRATER_OCTAVES 11
#define E2_LUNAR_CRATER_EQUILIBRIUM_LIMIT 64.0
// 月面座標(到着施設を原点とする東・北)を使う範囲(m)。小クレーターは45km〜60kmで薄め、範囲の端を目立たせません。
#define E2_LUNAR_PLANE_EXTENT 60000.0
#define E2_LUNAR_CRATER_FADE_START 45000.0
// 実データ(SLDEM)の範囲の半幅とフェザー(m)。EarthToMoon2MoonSurfaceのSLDEM層と同じです。
#define E2_LUNAR_REAL_HALF 9500.0
#define E2_LUNAR_REAL_FEATHER 1500.0
// 実データで分かる直径(m、SLDEMの約4画素)。中心が実データの範囲(重み0.5以上)にある、この直径以上の生成クレーターは置きません。
#define E2_LUNAR_REAL_CUTOFF_DIAMETER 250.0
// 造成面(到着施設のパッド)の半幅(東・北)とフェザー(m)。
#define E2_LUNAR_PAD_HALF_EAST 55.0
#define E2_LUNAR_PAD_HALF_NORTH 45.0
#define E2_LUNAR_PAD_FEATHER 20.0
// 地形メッシュが1つのクレーターを表すのに要る、直径あたりのメッシュ間隔の数(この間で凹みを入れていきます)。
#define E2_LUNAR_GEOMETRY_MIN_CELLS 6.0
#define E2_LUNAR_GEOMETRY_FULL_CELLS 12.0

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

struct E2LunarCrater
{
    float2 center;
    float radius;
    float depth;
    float rim;
    float terrace;
    float fresh;
};

float E2LunarSmoothMin(float a, float b, float k)
{
    float h = saturate(0.5 + 0.5 * (b - a) / k);
    return lerp(b, a, h) - k * h * (1.0 - h);
}

// 1つのクレーターの断面(中心からの距離d)の高さ(地表0基準)です。影響半径は2rです(2x2のセルだけを調べる前提)。
// 椀 rim+depth*(x^2-1)(新しいものは x=0.45 付近に内側の段差)と、外側の噴出物 rim*x^-3(x=1.2〜2で滑らかに0へ)の小さい方を取り、
// 縁の稜線を滑らかな最小で丸めます(折れ目のままだと、縁が切り抜いた円板のようにくっきり見えました)。
float E2LunarCraterHeight(E2LunarCrater c, float d)
{
    float x = d / c.radius;
    float t = saturate((x - 0.38) / 0.14);
    float inner = c.rim + c.depth * (x * x - 1.0) + c.terrace * (t * t * (3.0 - 2.0 * t) - 1.0);
    float xo = max(x, 0.3);
    float outer = c.rim / (xo * xo * xo) * (1.0 - smoothstep(1.2, 2.0, x));
    return E2LunarSmoothMin(inner, outer, 0.6 * c.rim + 0.08 * c.depth);
}

// セル(大きさcell=4dMin、直径の下限dMin)にクレーターがあれば作ります。中心はセルの中央半分に置きます。
// 半径はdMin未満、影響半径2rは0.5セル未満なので、画素に届くのは自分のセルと、各軸で近い側の隣のセルだけです(2x2)。
bool E2LunarCraterInCell(int2 id, int octave, float cell, float dMin, out E2LunarCrater c)
{
    c = (E2LunarCrater)0;
    uint h = E2LunarHashU(uint3(uint2(id + 32768), uint(octave) + 977u));
    // 平衡分布でこのオクターブ [dMin,2dMin) に入る数 = 10^-1.1*0.75/dMin^2 (個/m²)。
    // 大きいクレーターは平衡に達していないため、生成分布(累積 D^-3)へ移ります(1段ごとにさらに半分)。
    float expected = 0.0794 * 0.75 / (dMin * dMin) * cell * cell;
    if (dMin > E2_LUNAR_CRATER_EQUILIBRIUM_LIMIT)
    {
        expected *= E2_LUNAR_CRATER_EQUILIBRIUM_LIMIT / dMin;
    }
    if (E2LunarUnit(h) >= expected)
    {
        return false;
    }
    uint h2 = E2LunarHashU(uint3(h, 0x9E37u, uint(octave)));
    uint h3 = E2LunarHashU(uint3(h2, 0x85EBu, 7u));
    float u = E2LunarUnit(h2);
    // オクターブ内の直径も D^-2 の累積分布に従わせます。
    float diameter = dMin / sqrt(1.0 - 0.75 * u);
    c.radius = diameter * 0.5;
    c.center = (float2(id) + 0.25 + 0.5 * float2(E2LunarUnit(h3), E2LunarUnit(h3 >> 7))) * cell;
    // 直径32m以上の段は、到着施設(原点)に影響半径(2r)+100mより近い所には置きません(実際の着陸地点も大きなクレーターを避けて選びます)。
    if (dMin >= 32.0 && length(c.center) < c.radius * 2.0 + 100.0)
    {
        return false;
    }
    // 劣化: 大半は古く浅い(平衡状態)。新しいものは1割ほどです。
    float age = E2LunarUnit(h3 >> 3);
    c.fresh = saturate((0.12 - age) / 0.12);
    // 劣化度は古い側へ寄せます(中央値で深さ/直径約0.075。age^2では中央値0.13で、低い太陽で大半が真っ黒な穴になりました)。
    float degraded = saturate(sqrt(age) * 1.1);
    c.depth = diameter * lerp(0.2, 0.04, degraded);
    c.rim = diameter * lerp(0.04, 0.005, degraded);
    c.terrace = c.depth * 0.18 * c.fresh;
    return true;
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

// 生成クレーターを残すか(1)消すか(0)です。centerRealWeightはクレーターの中心での実データの範囲の重みです。
float E2LunarCraterKeep(float diameter, float centerRealWeight)
{
    return 1.0 - step(0.5, centerRealWeight) * step(E2_LUNAR_REAL_CUTOFF_DIAMETER, diameter);
}

// クレーターの中心での、実データの範囲の重みです。
float E2LunarCraterRealWeight(E2LunarCrater c)
{
    return E2LunarRectWeight(c.center, float2(E2_LUNAR_REAL_HALF, E2_LUNAR_REAL_HALF), E2_LUNAR_REAL_FEATHER);
}

// 地形メッシュ(間隔spacing m)がクレーター(直径diameter m)の凹みを持つ割合です。
float E2LunarCraterGeometryWeight(float diameter, float spacing)
{
    return smoothstep(E2_LUNAR_GEOMETRY_MIN_CELLS, E2_LUNAR_GEOMETRY_FULL_CELLS, diameter / spacing);
}

// 画素の月面座標moon(東・北・到着地点の月面からの上方向の成分)から、方向で決めるクレーターの平面座標を返します。radiusは到着地点の月面半径(m)です。
// (e,n)/|P|*radius で、|P|=sqrt(e²+n²+(radius+z)²) は月の中心からの距離です。float でも相対誤差は約1e-7(60kmで約6mm)です。
float2 E2LunarCraterPlane(float3 moon, float radius)
{
    float a = 1.0 + moon.z / radius;
    float k = rsqrt(a * a + dot(moon.xy, moon.xy) / (radius * radius));
    return moon.xy * k;
}

// 地形メッシュ(間隔spacing m)が持つ生成クレーターの高さ(m)です。EarthToMoon2CraterField.FieldHeightと同じ定義です。
float E2LunarCraterFieldHeight(float2 p, float spacing)
{
    float natural = 1.0 - E2LunarRectWeight(p, float2(E2_LUNAR_PAD_HALF_EAST, E2_LUNAR_PAD_HALF_NORTH), E2_LUNAR_PAD_FEATHER);
    float edge = 1.0 - smoothstep(E2_LUNAR_CRATER_FADE_START, E2_LUNAR_PLANE_EXTENT, max(abs(p.x), abs(p.y)));
    if (natural <= 0.0 || edge <= 0.0)
    {
        return 0.0;
    }
    float sum = 0.0;
    [loop]
    for (int octave = 0; octave < E2_LUNAR_CRATER_OCTAVES; octave++)
    {
        float dMin = 0.5 * exp2(float(octave));
        if (dMin * 2.0 <= E2_LUNAR_GEOMETRY_MIN_CELLS * spacing)
        {
            continue;
        }
        if (dMin >= 32.0 && dot(p, p) < 100.0 * 100.0)
        {
            continue;
        }
        float cell = dMin * 4.0;
        int2 baseId = int2(floor(p / cell - 0.5));
        [unroll]
        for (int j = 0; j <= 1; j++)
        {
            [unroll]
            for (int i = 0; i <= 1; i++)
            {
                E2LunarCrater c;
                if (!E2LunarCraterInCell(baseId + int2(i, j), octave, cell, dMin, c))
                {
                    continue;
                }
                float d = length(p - c.center);
                if (d > c.radius * 2.0)
                {
                    continue;
                }
                float diameter = c.radius * 2.0;
                float w = E2LunarCraterKeep(diameter, E2LunarCraterRealWeight(c)) * E2LunarCraterGeometryWeight(diameter, spacing);
                sum += w * E2LunarCraterHeight(c, d);
            }
        }
    }
    return natural * edge * sum;
}

#endif
