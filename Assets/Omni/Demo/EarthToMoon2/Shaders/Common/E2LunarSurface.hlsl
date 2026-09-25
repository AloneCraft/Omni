// EarthToMoon2の月面の足元(P9 E1)。LunarSurfaceLit(ProceduralSurfaceの複製)のForwardLitから使います。
//
// 座標: 月面座標は到着施設(EarthToMoon2RideModel.MoonPoint(0,0,0))を原点とする東(E)・北(N)と、その地表面からの高さ(H)です。
// 画素の月面座標は「カメラの月面座標(C#がLogicalのdoubleから求めてfloatにしたもの)+画素のLogicalカメラ相対位置」で作ります。
// 詳細層(Textures/Moon、Tools/PrepareEarthToMoon2Moon.py): 0=基本のレゴリス(3m)、1=細かい粒(0.6m)、2=塵に覆われた面(2m)、3=足跡(2m)、4=轍(2m)。
// 色は持たず、平均1の輝度比を遠景の月面画像(LROC)に掛けます。質感の大半は法線と、高さを太陽方向にたどる微小な自己影です。
// 踏み荒らし: 到着施設の周り128mで足跡(形を主に、色は半分)と轍を混ぜ、わずかに暗くします(0.92倍)。
// 小クレーター(E3): 直径0.5m〜約1kmを1オクターブずつ11段置きます。直径128m未満はGault(1970)の平衡分布 N(>D)=10^-1.1 D^-2 (個/m²)、
// それより大きいものは生成分布(累積 D^-3。海の実測密度 N(>0.5km)≈0.03個/km² に合わせる)です。
// 形は椀(深さ/直径 0.03〜0.2、劣化で浅くなる)と縁の盛り上がり(外側はr^-3で減衰)、新しいものは内側に段差を持ちます。
// 形状は変えず、法線・輝度・太陽方向の影(そのクレーター自身の断面をたどる)だけで表します。
// 同じクレーターが高度によらず同じ位置に見えるように、カメラからの距離では消さず、画面上の大きさ(画素より十分大きいか)だけで段ごとに出し入れします。
// (以前は近景の層と一緒に距離150〜450mで消していたため、降下中に高度約450mで小クレーターが一斉に現れ、
// 上空から見えていた地形とつながりませんでした。)近景の層(レゴリス・足跡・轍・小石)は従来どおり600m以内だけです。
// 光: 主光源の拡散項だけを、Lunar-Lambert(McEwen 1991)とHapkeの衝効果に置き換えます(UniversalFragmentPBRの結果との差を足します)。
#ifndef E2_LUNAR_SURFACE_INCLUDED
#define E2_LUNAR_SURFACE_INCLUDED

TEXTURE2D_ARRAY(_MoonDetailA);  SAMPLER(sampler_MoonDetailA);
TEXTURE2D_ARRAY(_MoonDetailN);
// xyz: カメラの月面平面座標(東、北、月の中心から見た上方向の成分-到着地点の半径)、w: 1で有効
float4 _E2MoonCamera;
float4 _E2MoonEast;
float4 _E2MoonNorth;
// w: 到着地点の月面半径(m)
float4 _E2MoonUp;

#define E2_MOON_LAYER_REGOLITH 0
#define E2_MOON_LAYER_FINE 1
#define E2_MOON_LAYER_DUSTED 2
#define E2_MOON_LAYER_FOOTPRINTS 3
#define E2_MOON_LAYER_TRACK 4
// 小クレーターの段数(直径0.5mから1オクターブずつ)と、平衡分布に従う最後の段の下限直径(m)。これより大きい段は生成分布です。
#define E2_LUNAR_CRATER_OCTAVES 11
#define E2_LUNAR_CRATER_EQUILIBRIUM_LIMIT 64.0
// 月面座標(到着施設を原点とする東・北)を使う範囲(m)。小クレーターは45km〜60kmで薄め、範囲の端を目立たせません。
#define E2_LUNAR_PLANE_EXTENT 60000.0
#define E2_LUNAR_CRATER_FADE_START 45000.0
// 近景の層(レゴリス・足跡・轍・小石・岩の質感)を描く距離(m)。
#define E2_LUNAR_NEAR_DISTANCE 600.0

struct E2LunarDetail
{
    float valid;
    float ratio;        // 輝度比(平均1)
    float3 normalWS;    // 詳細を加えた法線
    float sunShadow;    // 微小な自己影(1で影なし)
};

float2 E2LunarHash(float2 p)
{
    float2 r = mul(float2x2(127.1, 311.7, 269.5, 183.3), p);
    return frac(sin(r) * 43758.5453);
}

// hex tiling(Mikkelsen 2022)で1層を読みます。戻り値: A(R比/2,G高さ,B AO)、nxy(法線XY、-1〜1、平面座標へ回し戻し済み)。
void E2LunarHex(float2 uv, float2 dx, float2 dy, int layer, out float4 a, out float2 nxy)
{
    float2 st = uv * (2.0 * 1.7320508);
    float2 skewed = mul(float2x2(1.0, -0.57735027, 0.0, 1.15470054), st);
    int2 baseId = int2(floor(skewed));
    float3 temp = float3(frac(skewed), 0.0);
    temp.z = 1.0 - temp.x - temp.y;
    float s = step(0.0, -temp.z);
    float s2 = 2.0 * s - 1.0;
    float3 w = float3(-temp.z * s2, s - temp.y * s2, s - temp.x * s2);
    int2 vs[3] = { baseId + int2(s, s), baseId + int2(s, 1 - s), baseId + int2(1 - s, s) };
    float4 as[3];
    float2 ns[3];
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float angle = fmod(abs(float(vs[i].x * vs[i].y)) + abs(float(vs[i].x + vs[i].y)) + PI, 2.0 * PI);
        float c = cos(angle);
        float sn = sin(angle);
        float2x2 r = float2x2(c, -sn, sn, c);
        float2 center = mul(float2x2(1.0, 0.5, 0.0, 1.0 / 1.15470054), float2(vs[i])) / (2.0 * 1.7320508);
        float2 tuv = mul(uv - center, r) + center + E2LunarHash(float2(vs[i]));
        as[i] = SAMPLE_TEXTURE2D_ARRAY_GRAD(_MoonDetailA, sampler_MoonDetailA, tuv, layer, mul(dx, r), mul(dy, r));
        float2 n = SAMPLE_TEXTURE2D_ARRAY_GRAD(_MoonDetailN, sampler_MoonDetailA, tuv, layer, mul(dx, r), mul(dy, r)).xy * 2.0 - 1.0;
        ns[i] = mul(r, n);
    }
    float3 weights = pow(max(w, 1e-4), 7.0);
    weights /= dot(weights, 1.0);
    a = as[0] * weights.x + as[1] * weights.y + as[2] * weights.z;
    nxy = ns[0] * weights.x + ns[1] * weights.y + ns[2] * weights.z;
}

// 1層を平面座標で読みます(繰り返しが目立たない細かい層と、帯状の足跡・轍用)。
void E2LunarPlain(float2 uv, float2 dx, float2 dy, int layer, out float4 a, out float2 nxy)
{
    a = SAMPLE_TEXTURE2D_ARRAY_GRAD(_MoonDetailA, sampler_MoonDetailA, uv, layer, dx, dy);
    nxy = SAMPLE_TEXTURE2D_ARRAY_GRAD(_MoonDetailN, sampler_MoonDetailA, uv, layer, dx, dy).xy * 2.0 - 1.0;
}

float E2LunarNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = E2LunarHash(i).x;
    float b = E2LunarHash(i + float2(1, 0)).x;
    float c = E2LunarHash(i + float2(0, 1)).x;
    float d = E2LunarHash(i + float2(1, 1)).x;
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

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

// 1つのクレーターの断面(中心からの距離d)の高さ(地表0基準)です。影響半径は2rです(E2LunarCratersが2x2のセルだけを調べる前提)。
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
    // 直径32m以上の段は、到着施設(原点)に影響半径(2r)+100mより近い所には置きません。
    // 形状を変えず陰影と影だけで表すため、造成した平らな地面に斜面の陰影や影が乗るのを避けます(実際の着陸地点も大きなクレーターを避けて選びます)。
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

// 小クレーターの傾き(東北平面、高さの勾配)・輝度比・太陽方向の影を足し込みます。
// edge: 月面座標の範囲の端で0へ下げる重みです。
void E2LunarCraters(float2 p, float footprint, float edge, float2 sunFlat, float sunSlope, bool sunUp,
    inout float2 gradient, inout float ratio, inout float shadow)
{
    [loop]
    for (int octave = 0; octave < E2_LUNAR_CRATER_OCTAVES; octave++)
    {
        float dMin = 0.5 * exp2(float(octave));
        // 1画素より十分大きいクレーターだけ描きます(遠くの細かいものはちらつくため消します)。
        float weight = smoothstep(4.0, 12.0, dMin / max(footprint, 1e-4)) * edge;
        if (weight <= 0.0)
        {
            continue;
        }
        // 到着施設から100m以内の画素には、置かない規則(E2LunarCraterInCell)により大きな段のクレーターが届きません。
        if (dMin >= 32.0 && dot(p, p) < 100.0 * 100.0)
        {
            continue;
        }
        float cell = dMin * 4.0;
        // 自分のセルと、各軸で近い側の隣のセル(2x2)です。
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
                float2 offset = p - c.center;
                float d = length(offset);
                if (d > c.radius * 2.0)
                {
                    continue;
                }
                float h0 = E2LunarCraterHeight(c, d);
                float e = c.radius * 0.03;
                float slope = (E2LunarCraterHeight(c, d + e) - E2LunarCraterHeight(c, max(d - e, 0.0))) / (d + e - max(d - e, 0.0));
                gradient += offset / max(d, 1e-4) * slope * weight;
                if (d < c.radius)
                {
                    // 新しいクレーターの内側は未熟なレゴリスでわずかに明るい。
                    ratio *= lerp(1.0, 1.08, c.fresh * weight * (1.0 - smoothstep(0.7, 1.0, d / c.radius)));
                    if (sunUp)
                    {
                        // 太陽への半直線が縁(d=radius)を出る点 t を解析的に求めます。椀は下に凸なので、
                        // 途中の高さが太陽の傾きを超えるかは出口だけで決まります(段数の少ない探索は影が階段状になりました)。
                        float b = dot(offset, sunFlat);
                        float exitT = -b + sqrt(max(b * b - d * d + c.radius * c.radius, 0.0));
                        float over = E2LunarCraterHeight(c, c.radius) - h0 - sunSlope * exitT;
                        float occlusion = saturate(over / (0.004 * c.radius + 1e-4));
                        shadow = min(shadow, lerp(1.0, 1.0 - occlusion, weight));
                    }
                }
            }
        }
    }
}

// 小石(数cmの土塊と小石、S8の目標)。1個ずつのメッシュにはせず、E3の小クレーターと同じく法線と太陽方向の影だけで表します。
// 1〜32cmを1オクターブずつ5段、累積分布 N(>D)=4e-4*D^-2.5(個/m²、2cm以上で約7個/m²)で置きます。
// 形は平面が楕円のドーム(高さ/直径0.2〜0.35、縦横比1〜1.6、向きはランダム)で、輪郭は角ばらせ、明るさは岩ごとに変えます(暗い玄武岩〜明るい角礫岩)。
// 太陽の反対側の地面へ影を落とします。
struct E2LunarPebble
{
    float2 center;
    float2 axis;
    float radius;
    float aspect;
    float height;
    float fresh;
    float phase;
    float albedo;
};

bool E2LunarPebbleInCell(int2 id, int octave, float cell, float dMin, out E2LunarPebble s)
{
    s = (E2LunarPebble)0;
    uint h = E2LunarHashU(uint3(uint2(id + 32768), uint(octave) + 4099u));
    // このオクターブ [dMin,2dMin) に入る数 = 4e-4*(1-2^-2.5)*dMin^-2.5 (個/m²)。
    float expected = 4e-4 * 0.8232 * pow(dMin, -2.5) * cell * cell;
    if (E2LunarUnit(h) >= expected)
    {
        return false;
    }
    uint h2 = E2LunarHashU(uint3(h, 0x51EDu, uint(octave)));
    uint h3 = E2LunarHashU(uint3(h2, 0x2C1Bu, 11u));
    float diameter = dMin * pow(1.0 - 0.8232 * E2LunarUnit(h2), -0.4);
    s.center = (float2(id) + 0.15 + 0.7 * float2(E2LunarUnit(h3), E2LunarUnit(h3 >> 7))) * cell;
    float yaw = E2LunarUnit(h3 >> 11) * 6.2831853;
    s.axis = float2(cos(yaw), sin(yaw));
    s.aspect = 1.0 + 0.6 * E2LunarUnit(h2 >> 9);
    s.radius = diameter * 0.5;
    s.height = diameter * lerp(0.2, 0.35, E2LunarUnit(h2 >> 17));
    s.fresh = E2LunarUnit(h3 >> 19);
    s.phase = E2LunarUnit(h2 >> 3) * 6.2831853;
    s.albedo = lerp(0.8, 1.25, E2LunarUnit(h3 >> 5));
    return true;
}

// 小石の傾き(東北平面、高さの勾配)・輝度比・太陽方向の影を足し込みます。影を落とす小石は太陽側にあるので、探す範囲を太陽側へずらします。
void E2LunarPebbles(float2 p, float footprint, float2 sunFlat, float sunSlope, bool sunUp,
    inout float2 gradient, inout float ratio, inout float shadow)
{
    float2 across = float2(-sunFlat.y, sunFlat.x);
    [loop]
    for (int octave = 0; octave < 5; octave++)
    {
        float dMin = 0.01 * exp2(float(octave));
        // 1画素より十分大きい小石だけ描きます(遠くの細かいものはちらつくため消します)。
        float weight = smoothstep(3.0, 8.0, dMin / max(footprint, 1e-4));
        if (weight <= 0.0)
        {
            continue;
        }
        float cell = dMin * 4.0;
        float2 look = p;
        if (sunUp)
        {
            look += sunFlat * dMin * 1.5;
        }
        int2 baseId = int2(floor(look / cell));
        [unroll]
        for (int j = -1; j <= 1; j++)
        {
            [unroll]
            for (int i = -1; i <= 1; i++)
            {
                E2LunarPebble s;
                if (!E2LunarPebbleInCell(baseId + int2(i, j), octave, cell, dMin, s))
                {
                    continue;
                }
                float2 q = p - s.center;
                float2 side = float2(-s.axis.y, s.axis.x);
                float ra = s.radius * sqrt(s.aspect);
                float rb = s.radius / sqrt(s.aspect);
                float u = dot(q, s.axis) / ra;
                float v = dot(q, side) / rb;
                // 輪郭を角ばらせます(方位による半径の揺らぎ。3角と5角の重ね合わせ)。
                float angle = atan2(v, u);
                float lobe = 1.0 + 0.12 * sin(3.0 * angle + s.phase) + 0.07 * sin(5.0 * angle - 2.0 * s.phase);
                float x2 = (u * u + v * v) / (lobe * lobe);
                if (x2 < 1.0)
                {
                    // ドーム h=H*(1-x^2)^0.6 の勾配。縁では傾きが発散するので大きさを抑えます。
                    float dh = -s.height * 0.6 * pow(max(1.0 - x2, 1e-3), -0.4);
                    float2 g = dh * 2.0 * (u / ra * s.axis + v / rb * side);
                    float len = length(g);
                    g *= min(1.0, 4.0 / max(len, 1e-4));
                    gradient += g * weight;
                    // 新しい割れ面はわずかに明るく、上面には塵が積もります。
                    ratio *= lerp(1.0, s.albedo * (1.0 + 0.12 * s.fresh * x2), weight);
                    continue;
                }
                if (!sunUp)
                {
                    continue;
                }
                // 太陽の反対側の地面への影: 太陽への半直線が小石の上を通る高さ(中心を通る断面の最高点)と比べます。
                float behind = -dot(q, sunFlat);
                float lateral = dot(q, across) / s.radius;
                if (behind <= 0.0 || abs(lateral) >= 1.0)
                {
                    continue;
                }
                float peak = s.height * pow(1.0 - lateral * lateral, 0.6);
                float over = peak - sunSlope * behind;
                float occlusion = saturate(over / (0.15 * s.height + 1e-4)) * (1.0 - smoothstep(0.8, 1.0, abs(lateral)));
                shadow = min(shadow, lerp(1.0, 1.0 - occlusion * 0.9, weight));
            }
        }
    }
}

// 岩(SurfaceRockMeshBuilderのメッシュ)の表面です。岩は_E2LunarRock=1の複製材質で描かれます(PlanetSurfaceLod.RockMaterialFlagProperty)。
// 地面の平面投影(クレーター・足跡)は掛けず、微分は呼び出し側が一様な制御フローで求めて渡します。月面座標の3面投影で基本のレゴリスの凹凸を細かく(0.5m)読みます。
// 側面は新しい岩の面で地面より明るく(1.15倍)、上を向いた面には塵が積もって地面と同じ明るさになります。
E2LunarDetail E2EvaluateLunarRock(float3 moon, float3 mdx, float3 mdy, float3 normalWS, float distance)
{
    E2LunarDetail o = (E2LunarDetail)0;
    o.valid = 1.0;
    o.ratio = 1.0;
    o.normalWS = normalWS;
    o.sunShadow = 1.0;
    float3 east = _E2MoonEast.xyz;
    float3 north = _E2MoonNorth.xyz;
    float3 up = _E2MoonUp.xyz;
    float3 local = float3(dot(normalWS, east), dot(normalWS, north), dot(normalWS, up));
    float3 w = pow(abs(local), 4.0);
    w /= max(dot(w, 1.0), 1e-4);
    float3 q = moon - floor(moon / 96.0) * 96.0;
    float3 qdx = mdx / 0.5;
    float3 qdy = mdy / 0.5;
    float4 ax, ay, az;
    float2 nx, ny, nz;
    E2LunarPlain(q.yz / 0.5, qdx.yz, qdy.yz, E2_MOON_LAYER_REGOLITH, ax, nx);
    E2LunarPlain(q.xz / 0.5, qdx.xz, qdy.xz, E2_MOON_LAYER_REGOLITH, ay, ny);
    E2LunarPlain(q.xy / 0.5, qdx.xy, qdy.xy, E2_MOON_LAYER_REGOLITH, az, nz);
    float farFade = 1.0 - smoothstep(60.0, 150.0, distance);
    float3 bump = (north * nx.x + up * nx.y) * w.x + (east * ny.x + up * ny.y) * w.y + (east * nz.x + north * nz.y) * w.z;
    o.normalWS = normalize(normalWS + bump * 0.8 * farFade);
    float dust = smoothstep(0.55, 0.85, local.z);
    float grain = ax.r * w.x + ay.r * w.y + az.r * w.z;
    o.ratio = lerp(1.15, 1.0, dust) * lerp(1.0, grain * 2.0, 0.5 * farFade);
    return o;
}

// rel: 画素のLogicalカメラ相対位置(m)。normalWS: 地形の法線。toSun: 太陽への方向。rock: 岩の画素か。
E2LunarDetail E2EvaluateLunarDetail(float3 rel, float3 normalWS, float3 toSun, bool rock)
{
    E2LunarDetail o = (E2LunarDetail)0;
    o.ratio = 1.0;
    o.normalWS = normalWS;
    o.sunShadow = 1.0;
    float3 east = _E2MoonEast.xyz;
    float3 north = _E2MoonNorth.xyz;
    float3 up = _E2MoonUp.xyz;
    float e = _E2MoonCamera.x + dot(rel, east);
    float n = _E2MoonCamera.y + dot(rel, north);
    float2 p = float2(e, n);
    // 微分は分岐より前(一様な制御フロー)で求めます。
    float2 pdx = ddx(p);
    float2 pdy = ddy(p);
    float distance = length(rel);
    float3 moon = float3(e, n, _E2MoonCamera.z + dot(rel, up));
    float3 mdx = ddx(moon);
    float3 mdy = ddy(moon);
    // 月の裏側(到着地点の反対側)も東・北の成分は小さくなるため、高さでも範囲を限ります(60km先の曲率による低下は約1km)。
    if (_E2MoonCamera.w < 0.5 || abs(e) > E2_LUNAR_PLANE_EXTENT || abs(n) > E2_LUNAR_PLANE_EXTENT || moon.z < -20000.0)
    {
        return o;
    }
    if (rock)
    {
        if (distance > E2_LUNAR_NEAR_DISTANCE)
        {
            return o;
        }
        return E2EvaluateLunarRock(moon, mdx, mdy, normalWS, distance);
    }
    o.valid = 1.0;

    // 小クレーター(E3)。距離によらず、画面上の大きさだけで段ごとに出し入れします。平面座標pは折り返さずに使います(60km以内でfloatの誤差は約4mm)。
    float sunElevationCrater = dot(toSun, up);
    float2 sunFlatCrater = float2(dot(toSun, east), dot(toSun, north));
    float sunFlatLength = max(length(sunFlatCrater), 1e-4);
    float2 craterGradient = 0.0;
    float craterRatio = 1.0;
    float craterShadow = 1.0;
    float footprint = max(length(pdx), length(pdy));
    float edge = 1.0 - smoothstep(E2_LUNAR_CRATER_FADE_START, E2_LUNAR_PLANE_EXTENT, max(abs(e), abs(n)));
    E2LunarCraters(p, footprint, edge, sunFlatCrater / sunFlatLength, sunElevationCrater / sunFlatLength,
        sunElevationCrater > 0.0, craterGradient, craterRatio, craterShadow);
    o.ratio = craterRatio;
    o.normalWS = normalize(normalWS - east * craterGradient.x - north * craterGradient.y);
    o.sunShadow = craterShadow;
    if (distance > E2_LUNAR_NEAR_DISTANCE)
    {
        return o;
    }
    // 詳細層の周期で折り返してfloatの精度を保ちます(3mと0.6mの公倍数)。
    float2 q = p - floor(p / 96.0) * 96.0;
    float farFade = 1.0 - smoothstep(150.0, 450.0, distance);
    float fineFade = 1.0 - smoothstep(12.0, 30.0, distance);

    float4 a0, a1, a2;
    float2 n0, n1, n2;
    E2LunarHex(q / 3.0, pdx / 3.0, pdy / 3.0, E2_MOON_LAYER_REGOLITH, a0, n0);
    // 塵に覆われた面は数十mの斑で混ぜます。
    float dusted = smoothstep(0.45, 0.7, E2LunarNoise(p / 23.0) * 0.7 + E2LunarNoise(p / 7.0) * 0.3);
    E2LunarPlain(q / 2.0, pdx / 2.0, pdy / 2.0, E2_MOON_LAYER_DUSTED, a2, n2);
    float4 a = lerp(a0, a2, dusted * 0.8);
    float2 nxy = lerp(n0, n2, dusted * 0.8);
    float height = a.g * 0.02;
    if (fineFade > 0.0)
    {
        E2LunarPlain(q / 0.6, pdx / 0.6, pdy / 0.6, E2_MOON_LAYER_FINE, a1, n1);
        a.r = lerp(a.r, a.r * a1.r * 2.0, fineFade);
        nxy += n1 * 0.6 * fineFade;
        height += a1.g * 0.006 * fineFade;
    }

    // 到着施設の周り128mは踏み荒らされています(足跡と轍、暗化0.92)。
    float r = length(p);
    // 足跡は形(法線と高さ)を主に使い、色は半分だけ混ぜます(全面で混ぜると油じみのような黒い斑に見えたため)。
    float trample = (1.0 - smoothstep(60.0, 128.0, r)) * smoothstep(0.35, 0.6, E2LunarNoise(p / 9.0)) * 0.7;
    float trackLane = (1.0 - smoothstep(0.0, 1.5, abs(frac(n / 40.0 + 0.3) - 0.5) * 40.0 - 3.0)) * (1.0 - smoothstep(80.0, 128.0, r));
    if (trample > 0.0)
    {
        float4 af;
        float2 nf;
        float2 fp = q / float2(2.0, 2.0 * 1.4048);
        E2LunarPlain(fp, pdx / 2.0, pdy / 2.0, E2_MOON_LAYER_FOOTPRINTS, af, nf);
        a.r = lerp(a.r, lerp(a.r, af.r, 0.5), trample);
        a.g = lerp(a.g, af.g, trample);
        nxy = lerp(nxy, nf, trample);
        height = lerp(height, af.g * 0.03, trample);
    }
    if (trackLane > 0.0)
    {
        float4 at;
        float2 nt;
        E2LunarPlain(q / float2(2.0, 2.0 * 1.5093), pdx / 2.0, pdy / 2.0, E2_MOON_LAYER_TRACK, at, nt);
        a = lerp(a, at, trackLane);
        nxy = lerp(nxy, nt, trackLane);
    }
    float disturbed = saturate(max(trample, trackLane));

    // 小石は近景の層として、距離150〜450mで消します(画素より小さくなるので、実際にはそれより手前で消えます)。
    float2 pebbleGradient = 0.0;
    float pebbleRatio = 1.0;
    float pebbleShadow = 1.0;
    E2LunarPebbles(p, footprint, sunFlatCrater / sunFlatLength, sunElevationCrater / sunFlatLength,
        sunElevationCrater > 0.0, pebbleGradient, pebbleRatio, pebbleShadow);
    nxy -= pebbleGradient;
    a.r *= pebbleRatio;

    o.ratio = lerp(1.0, a.r * 2.0 * lerp(1.0, a.b, 0.2) * lerp(1.0, 0.92, disturbed), farFade) * craterRatio;
    o.normalWS = normalize(normalWS + (east * (nxy.x * farFade - craterGradient.x) + north * (nxy.y * farFade - craterGradient.y)));

    // 微小な自己影: 高さを太陽方向へ4回たどり、太陽の高度角の傾きより高い所があれば影にします。
    float sunElevation = dot(toSun, up);
    if (sunElevation > 0.0 && fineFade > 0.0)
    {
        float2 sunFlat = float2(dot(toSun, east), dot(toSun, north));
        float flatLength = max(length(sunFlat), 1e-4);
        float2 step_ = sunFlat / flatLength * 0.025;
        float slope = sunElevation / flatLength;
        // 基準点も、たどる先と同じ読み方(hexなしの平面座標)の高さにそろえます。
        // 基準点だけhex tilingの高さを使うと、別の模様の高さと比べることになり、黒い斑の影が出ました。
        float4 c0;
        float4 cf;
        float2 cn;
        E2LunarPlain(q / 3.0, pdx / 3.0, pdy / 3.0, E2_MOON_LAYER_REGOLITH, c0, cn);
        E2LunarPlain(q / 0.6, pdx / 0.6, pdy / 0.6, E2_MOON_LAYER_FINE, cf, cn);
        float h0 = c0.g * 0.02 + cf.g * 0.006;
        float occlusion = 0.0;
        [unroll]
        for (int i = 1; i <= 4; i++)
        {
            float2 sp = q + step_ * i;
            float4 sa;
            float2 sn;
            E2LunarPlain(sp / 3.0, pdx / 3.0, pdy / 3.0, E2_MOON_LAYER_REGOLITH, sa, sn);
            float4 sf;
            E2LunarPlain(sp / 0.6, pdx / 0.6, pdy / 0.6, E2_MOON_LAYER_FINE, sf, sn);
            float h = sa.g * 0.02 + sf.g * 0.006;
            occlusion = max(occlusion, (h - h0 - slope * 0.025 * i) / 0.004);
        }
        o.sunShadow = lerp(1.0, 1.0 - saturate(occlusion) * 0.85, fineFade);
    }
    o.sunShadow = min(o.sunShadow, min(craterShadow, lerp(1.0, pebbleShadow, farFade)));
    return o;
}

// Lunar-Lambert(McEwen 1991)とHapkeの衝効果。戻り値は拡散の余弦項(法線入射・位相角が大きいときLambertと一致)。
float E2LunarDiffuse(float3 normalWS, float3 toLight, float3 toView)
{
    float cosI = saturate(dot(normalWS, toLight));
    float cosE = saturate(dot(normalWS, toView));
    float phaseDegrees = degrees(acos(clamp(dot(toLight, toView), -1.0, 1.0)));
    float l = 1.0 - 0.019 * phaseDegrees + 2.42e-4 * phaseDegrees * phaseDegrees - 1.46e-6 * phaseDegrees * phaseDegrees * phaseDegrees;
    l = saturate(l);
    float lunar = l * 2.0 * cosI / max(cosI + cosE, 1e-4) + (1.0 - l) * cosI;
    float opposition = 1.0 + 1.0 / (1.0 + tan(radians(phaseDegrees) * 0.5) / 0.05);
    return lunar * lerp(1.0, opposition, 0.5);
}

#endif
