// EarthToMoon2の島(太平洋赤道、経度-150)の表面を、地球表面(EarthSurfaceLit)のForwardLitへ重ねます。
//
// 座標: 島座標は施設パッド中心を原点とする東(E)・北(N)の弧長メートルと海抜(H)です(EarthToMoon2IslandLayoutと同じ)。
// 画素の島座標は「カメラの島座標(C#がLogicalのdoubleから求めてfloatにしたもの)+画素のLogicalカメラ相対位置」で作ります。
// 巨大な絶対座標をfloatにしないため、足元でも数mm以下の精度になります。カメラ座標はカメラごとに
// EarthToMoon2IslandShadingがbeginCameraRenderingで設定し、解決できないカメラではw=0で島を描きません。
//
// 遠景: 5m間隔の焼き込み(_IslandAlbedo: 各層の平均アルベドをマスクで混ぜたもの、水域は水柱込みの見かけの色)。
// 近景: 6層(砂・濡れ砂・玄武岩・サンゴ礫・草地・土)のテクスチャ配列を、上面はhex tiling、側面は1方向投影で読み、
// 重みの大きい2層を高さで混ぜます。近景の平均は遠景の色と一致するよう作ってあるため、距離で混ぜても明るさが跳びません。
// P5で海面メッシュができるまで、海底は海面0で平らにしてあり(高さ上書き層で頭打ち)、水域はこの関数が水として塗ります。
#ifndef E2_ISLAND_SURFACE_INCLUDED
#define E2_ISLAND_SURFACE_INCLUDED

TEXTURE2D(_IslandAlbedo);  SAMPLER(sampler_IslandAlbedo);
TEXTURE2D(_IslandMask);
TEXTURE2D(_IslandHeight);
TEXTURE2D_ARRAY(_IslandDetailAlbedo);  SAMPLER(sampler_IslandDetailAlbedo);
TEXTURE2D_ARRAY(_IslandDetailSurface);

// xyz: カメラの島平面座標(東、北、地球中心から見た上方向の成分-地球半径)、w: 1で有効。
float4 _E2IslandCamera;
// Logicalワールドでの島の東・北・上の単位ベクトル。_E2IslandUp.wは地球半径(m)。
float4 _E2IslandEast;
float4 _E2IslandNorth;
float4 _E2IslandUp;

#define E2_ISLAND_LAYERS 6
#define E2_LAYER_SAND 0
#define E2_LAYER_WET 1
#define E2_LAYER_BASALT 2
#define E2_LAYER_CORAL 3
#define E2_LAYER_GRASS 4
#define E2_LAYER_SOIL 5

struct E2IslandSurface
{
    float3 albedo;
    float3 normalWS;
    float smoothness;
    float land;   // 1で陸、0で水(海の反射と夜景の判定に使います)
    float weight; // 島を適用する重み(0で地球の画像のまま)
    // 以下は島の外でも、島座標が有効な範囲(40km以内)なら設定します。海面(E2Ocean.hlsl)が使います。
    float valid;       // 1で島座標が有効
    float3 position;   // 島座標(東、北、海抜)
    float footprint;   // 画素1つが覆う水平距離(m)
    float ground;      // 島の高さテクスチャの海抜(島の外は外洋として-1000)
    float4 mask;       // 砂・岩・植生・サンゴ(島の外は0)
};

float4 E2IslandMean(int layer)
{
    float4 m = _IslandMean0;
    if (layer == 1) { m = _IslandMean1; }
    if (layer == 2) { m = _IslandMean2; }
    if (layer == 3) { m = _IslandMean3; }
    if (layer == 4) { m = _IslandMean4; }
    if (layer == 5) { m = _IslandMean5; }
    return m;
}

// ── hex tiling(Mikkelsen 2022, "Practical Real-Time Hex-Tiling")──
float2 E2HexHash(float2 p)
{
    float2 r = mul(float2x2(127.1, 311.7, 269.5, 183.3), p);
    return frac(sin(r) * 43758.5453);
}

void E2HexTriangleGrid(float2 st, out float3 w, out int2 v1, out int2 v2, out int2 v3)
{
    st *= 2.0 * 1.7320508;
    float2 skewed = mul(float2x2(1.0, -0.57735027, 0.0, 1.15470054), st);
    int2 baseId = int2(floor(skewed));
    float3 temp = float3(frac(skewed), 0.0);
    temp.z = 1.0 - temp.x - temp.y;
    float s = step(0.0, -temp.z);
    float s2 = 2.0 * s - 1.0;
    w = float3(-temp.z * s2, s - temp.y * s2, s - temp.x * s2);
    v1 = baseId + int2(s, s);
    v2 = baseId + int2(s, 1 - s);
    v3 = baseId + int2(1 - s, s);
}

float2 E2HexCenter(int2 v)
{
    return mul(float2x2(1.0, 0.5, 0.0, 1.0 / 1.15470054), float2(v)) / (2.0 * 1.7320508);
}

float2x2 E2HexRotation(int2 v)
{
    float angle = abs(float(v.x * v.y)) + abs(float(v.x + v.y)) + PI;
    angle = fmod(angle, 2.0 * PI);
    float c = cos(angle);
    float s = sin(angle);
    return float2x2(c, -s, s, c);
}

// 上面投影をhex tilingで読みます。3頂点の重みは輝度のコントラストで強め、継ぎ目を目立たなくします。
// 分岐の中で呼ぶため、微分(dx, dy)は呼び出し側が一様な制御フローで求めたものを受け取ります。
void E2SampleHex(float2 uv, float2 dx, float2 dy, int layer, out float4 albedo, out float4 surface)
{
    float3 w;
    int2 v1, v2, v3;
    E2HexTriangleGrid(uv, w, v1, v2, v3);
    int2 vs[3] = { v1, v2, v3 };
    float4 a[3];
    float4 s[3];
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float2x2 r = E2HexRotation(vs[i]);
        float2 c = E2HexCenter(vs[i]);
        float2 tuv = mul(uv - c, r) + c + E2HexHash(float2(vs[i]));
        a[i] = SAMPLE_TEXTURE2D_ARRAY_GRAD(_IslandDetailAlbedo, sampler_IslandDetailAlbedo, tuv, layer, mul(dx, r), mul(dy, r));
        s[i] = SAMPLE_TEXTURE2D_ARRAY_GRAD(_IslandDetailSurface, sampler_IslandDetailAlbedo, tuv, layer, mul(dx, r), mul(dy, r));
        // テクスチャを回して読んだ分、法線の向きを島座標へ回し戻します(戻さないとセルごとに光の当たり方が変わります)。
        s[i].xy = mul(r, s[i].xy * 2.0 - 1.0) * 0.5 + 0.5;
    }
    float3 lum = float3(dot(a[0].rgb, 0.333), dot(a[1].rgb, 0.333), dot(a[2].rgb, 0.333));
    float3 weights = w * lerp(1.0, lum, 0.6);
    weights = pow(max(weights, 1e-4), 7.0);
    weights /= dot(weights, 1.0);
    albedo = a[0] * weights.x + a[1] * weights.y + a[2] * weights.z;
    surface = s[0] * weights.x + s[1] * weights.y + s[2] * weights.z;
}

// 1層を上面(hex)と側面(1方向)で読み、法線を島座標の接線空間からLogicalワールドへ戻します。
void E2SampleLayer(int layer, float3 island, float3 islandDx, float3 islandDy, float3 islandNormal,
    out float4 albedo, out float4 surface, out float3 detailNormal)
{
    float tile = E2IslandMean(layer).w;
    float top = saturate((abs(islandNormal.z) - 0.55) / 0.3);
    float4 at = 0, st = 0, as = 0, ss = 0;
    if (top > 0.0)
    {
        E2SampleHex(island.xy / tile, islandDx.xy / tile, islandDy.xy / tile, layer, at, st);
    }
    bool eastFacing = abs(islandNormal.x) > abs(islandNormal.y);
    float2 sideUv = island.xz / tile;
    float2 sideDx = islandDx.xz / tile;
    float2 sideDy = islandDy.xz / tile;
    float3 sideTangent = _E2IslandEast.xyz;
    if (eastFacing)
    {
        sideUv = island.yz / tile;
        sideDx = islandDx.yz / tile;
        sideDy = islandDy.yz / tile;
        sideTangent = _E2IslandNorth.xyz;
    }
    if (top < 1.0)
    {
        as = SAMPLE_TEXTURE2D_ARRAY_GRAD(_IslandDetailAlbedo, sampler_IslandDetailAlbedo, sideUv, layer, sideDx, sideDy);
        ss = SAMPLE_TEXTURE2D_ARRAY_GRAD(_IslandDetailSurface, sampler_IslandDetailAlbedo, sideUv, layer, sideDx, sideDy);
    }
    albedo = lerp(as, at, top);
    surface = lerp(ss, st, top);
    float2 n = surface.xy * 2.0 - 1.0;
    float3 topNormal = _E2IslandEast.xyz * n.x + _E2IslandNorth.xyz * n.y;
    float3 sideNormal = sideTangent * n.x + _E2IslandUp.xyz * n.y;
    detailNormal = lerp(sideNormal, topNormal, top);
}

// rel: 画素のLogicalカメラ相対位置(メートル、Logicalワールド軸)。normalWS: 幾何法線。
// weight=0なら島の外(呼び出し側は何も変えない)です。
E2IslandSurface E2EvaluateIsland(float3 rel, float3 normalWS)
{
    E2IslandSurface o = (E2IslandSurface)0;
    o.normalWS = normalWS;
    float radius = _E2IslandUp.w;
    float ep = _E2IslandCamera.x + dot(rel, _E2IslandEast.xyz);
    float np = _E2IslandCamera.y + dot(rel, _E2IslandNorth.xyz);
    float up = _E2IslandCamera.z + dot(rel, _E2IslandUp.xyz);
    float h = up + (ep * ep + np * np) / (2.0 * radius);
    float arc = radius / (radius + h);
    float3 island = float3(ep * arc, np * arc, h);
    // 微分は分岐より前(一様な制御フロー)で求め、以降のサンプルはすべて明示的な勾配で読みます。
    float3 islandDx = ddx(island);
    float3 islandDy = ddy(island);
    float half_ = _IslandParams.x;
    o.ground = -1000.0;
    // 裏側の地表(地球中心の反対側)と40kmより遠くは、島座標を無効にします。
    if (_E2IslandCamera.w < 0.5 || abs(ep) > 40000.0 || abs(np) > 40000.0 || up < -3000.0 || up > 5000.0)
    {
        return o;
    }
    o.valid = 1.0;
    o.position = island;
    o.footprint = max(length(islandDx.xy), length(islandDy.xy));
    if (abs(ep) > half_ || abs(np) > half_)
    {
        return o;
    }
    float2 uv = island.xy / (2.0 * half_) + 0.5;
    float2 uvDx = islandDx.xy / (2.0 * half_);
    float2 uvDy = islandDy.xy / (2.0 * half_);
    float4 far = SAMPLE_TEXTURE2D_GRAD(_IslandAlbedo, sampler_IslandAlbedo, uv, uvDx, uvDy);
    float4 mask = SAMPLE_TEXTURE2D_GRAD(_IslandMask, sampler_IslandAlbedo, uv, uvDx, uvDy);
    float ground = _IslandParams.y + SAMPLE_TEXTURE2D_GRAD(_IslandHeight, sampler_IslandAlbedo, uv, uvDx, uvDy).r * _IslandParams.z;
    float2 edge = saturate((half_ - abs(island.xy)) / (half_ * 0.03));
    o.weight = far.a * edge.x * edge.y;
    o.ground = lerp(-1000.0, ground, edge.x * edge.y);
    o.mask = mask;
    if (o.weight <= 0.0)
    {
        return o;
    }
    float water = smoothstep(0.05, -0.2, ground);
    o.albedo = far.rgb;
    o.land = 1.0 - water;
    // 水面の滑らかさは外洋(_OceanSmoothness)と同じにし、礁湖だけ太陽の照り返しが強くならないようにします。
    o.smoothness = lerp(0.2, _OceanSmoothness, water);

    // 近景。_IslandParams.w(m)より遠くでは焼き込みだけを使います。
    float distance = length(rel);
    float near = 1.0 - smoothstep(_IslandParams.w * 0.4, _IslandParams.w, distance);
    if (near > 0.0)
    {
        // 濡れた砂は汀線から海抜0.9mまで(EarthToMoon2IslandTextureBaker.WetLow/WetHighと同じ)。
        float wet = 1.0 - smoothstep(0.3, 0.9, ground);
        float soil = saturate(1.0 - dot(mask, 1.0));
        float weights[E2_ISLAND_LAYERS] = { mask.r * (1.0 - wet), mask.r * wet, mask.g, mask.a, mask.b, soil };
        // 重みの大きい2層だけを読みます(1画素あたりのサンプル数を抑えるため)。
        int first = 0;
        [unroll]
        for (int i = 1; i < E2_ISLAND_LAYERS; i++)
        {
            if (weights[i] > weights[first]) { first = i; }
        }
        int second = 0;
        if (first == 0)
        {
            second = 1;
        }
        [unroll]
        for (int j = 0; j < E2_ISLAND_LAYERS; j++)
        {
            if (j != first && weights[j] > weights[second]) { second = j; }
        }
        float3 islandNormal = float3(dot(normalWS, _E2IslandEast.xyz), dot(normalWS, _E2IslandNorth.xyz), dot(normalWS, _E2IslandUp.xyz));
        float4 a1, s1, a2, s2;
        float3 n1, n2;
        E2SampleLayer(first, island, islandDx, islandDy, islandNormal, a1, s1, n1);
        float w1 = weights[first];
        float w2 = weights[second];
        if (w2 > 0.02)
        {
            E2SampleLayer(second, island, islandDx, islandDy, islandNormal, a2, s2, n2);
        }
        else
        {
            a2 = a1; s2 = s1; n2 = n1; w2 = 0.0;
        }
        // 高さを使った混合。境界が粒や岩の輪郭に沿います。
        float b1 = w1 + a1.a * 0.5;
        float b2 = w2 + a2.a * 0.5;
        float top = max(b1, b2) - 0.25;
        float h1 = max(b1 - top, 0.0);
        float h2 = max(b2 - top, 0.0) * step(0.001, w2);
        float t = h2 / max(h1 + h2, 1e-4);
        float4 albedo = lerp(a1, a2, t);
        float4 surface = lerp(s1, s2, t);
        float3 detailN = lerp(n1, n2, t);
        // AOは掛けません。掛けると近景の平均が焼き込み(遠景)より暗くなり、距離で明るさが跳ぶためです。
        float3 nearAlbedo = albedo.rgb;
        float nearSmooth = surface.a;
        // 水中の底は水柱で減衰させます(焼き込みと同じ光学モデル)。
        float depth = max(0.0, -ground);
        float3 transmit = exp(-2.0 * float3(0.35, 0.065, 0.035) * depth);
        nearAlbedo = lerp(_IslandOcean.rgb, nearAlbedo, transmit);
        o.albedo = lerp(o.albedo, nearAlbedo, near);
        o.smoothness = lerp(o.smoothness, lerp(nearSmooth, _OceanSmoothness, water), near);
        float bump = near * (1.0 - water * saturate(depth * 2.0));
        o.normalWS = normalize(normalWS + detailN * bump);
    }
    return o;
}

#endif
