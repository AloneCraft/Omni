// EarthToMoon2の月面の足元(P9 E1)。LunarSurfaceLit(ProceduralSurfaceの複製)のForwardLitから使います。
//
// 座標: 月面座標は到着施設(EarthToMoon2RideModel.MoonPoint(0,0,0))を原点とする東(E)・北(N)と、その地表面からの高さ(H)です。
// 画素の月面座標は「カメラの月面座標(C#がLogicalのdoubleから求めてfloatにしたもの)+画素のLogicalカメラ相対位置」で作ります。
// 詳細層(Textures/Moon、Tools/PrepareEarthToMoon2Moon.py): 0=基本のレゴリス(3m)、1=細かい粒(0.6m)、2=塵に覆われた面(2m)、3=足跡(2m)、4=轍(2m)。
// 色は持たず、平均1の輝度比を遠景の月面画像(LROC)に掛けます。質感の大半は法線と、高さを太陽方向にたどる微小な自己影です。
// 踏み荒らし: 到着施設の周り128mで足跡(形を主に、色は半分)と轍を混ぜ、わずかに暗くします(0.92倍)。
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

// rel: 画素のLogicalカメラ相対位置(m)。normalWS: 地形の法線。toSun: 太陽への方向。
E2LunarDetail E2EvaluateLunarDetail(float3 rel, float3 normalWS, float3 toSun)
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
    if (_E2MoonCamera.w < 0.5 || abs(e) > 20000.0 || abs(n) > 20000.0 || distance > 600.0)
    {
        return o;
    }
    o.valid = 1.0;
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

    o.ratio = lerp(1.0, a.r * 2.0 * lerp(1.0, a.b, 0.2) * lerp(1.0, 0.92, disturbed), farFade);
    o.normalWS = normalize(normalWS + (east * nxy.x + north * nxy.y) * farFade);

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
