// 線光源（夜の通りの導線の発光が周りを照らす光）。Docs/Plans/AsteriaNightStreet.md「光」。
// 光源 1 つ = 円筒の発光（半径 r、長さ L の線分、表面の放射輝度 Le）。見える発光のメッシュと同じ値から作る（C# の AsteriaLineLights）。
// 位置は CPU が倍精度で「光源 − カメラ」を求め、カメラ相対の float で渡す（Logical が正本。float への変換は描画の境界だけ）。
// 画素の位置は OmniRadialObjectToLogicalCameraRelative（カメラ相対の Logical の差分）なので、同じ空間で引き算するだけで精度が保たれる。
//
// 拡散: 線分を AsteriaLineLightSamples 点に分け、点光源の放射強度 I = Le × 2r × (L / 点数) で Lambert。範囲の窓で打ち切る。
// 鏡面: 反射の光線と線分の最近点を求め（代表点）、光線が円錐（粗さで広がる）の中で円筒に当たる割合を、放射輝度 × 割合で足す。
//       放射輝度そのものを使うので、濡れた床には発光の線が連続した筋で映り、粗い面ではにじんで弱まる（総エネルギーは 2r / (2 d tanα) 倍に落ちる）。
// keyword を増やさない。buffer を使わず、他の Asteria のグローバル配列（_AsteriaCameraBodies など）と同じく float4 の配列で渡す（WebGPU でも同じ経路）。
#ifndef ASTERIA_LINE_LIGHTS_INCLUDED
#define ASTERIA_LINE_LIGHTS_INCLUDED

#define ASTERIA_MAX_LINE_LIGHTS 64
#define ASTERIA_LINE_LIGHT_SAMPLES 3

// xyz = 始点（カメラ相対、m）、w = 届く距離（m）
float4 _AsteriaLineLightsA[ASTERIA_MAX_LINE_LIGHTS];
// xyz = 終点（カメラ相対、m）、w = 円筒の半径（m）
float4 _AsteriaLineLightsB[ASTERIA_MAX_LINE_LIGHTS];
// rgb = 表面の放射輝度（HDR。見える発光と同じ値）
float4 _AsteriaLineLightsC[ASTERIA_MAX_LINE_LIGHTS];
// x = 使う光源の数（0 なら何もしない = 光が出ない Fail Closed）
float4 _AsteriaLineLightsParams;

struct AsteriaLineLightResult
{
    float3 diffuse;   // 放射照度（albedo を掛ける前）
    float3 specular;  // 鏡面の放射輝度（F0 を掛ける前）
};

// UE 風の距離の窓（range で 0 になり、手前では 1 に近い）
float AsteriaLineLightWindow(float distance, float range)
{
    float x = saturate(distance / max(range, 1e-3));
    float x2 = x * x;
    float w = saturate(1.0 - x2 * x2);
    return w * w;
}

// positionRel = 画素のカメラ相対の位置（m）、n = 法線、v = 画素からカメラへの単位ベクトル、roughness = 知覚的な粗さ
AsteriaLineLightResult AsteriaLineLights(float3 positionRel, float3 n, float3 v, float roughness)
{
    AsteriaLineLightResult result;
    result.diffuse = 0.0;
    result.specular = 0.0;
    int count = min((int)_AsteriaLineLightsParams.x, ASTERIA_MAX_LINE_LIGHTS);
    float3 r = reflect(-v, n);
    // 粗さから鏡面の円錐の半角（tan）。粗さ 0.05 でごく細く、0.5 で広い
    float alpha = max(roughness * roughness, 0.002);
    float coneTan = alpha;
    [loop]
    for (int i = 0; i < count; i++)
    {
        float4 a4 = _AsteriaLineLightsA[i];
        float4 b4 = _AsteriaLineLightsB[i];
        float3 le = _AsteriaLineLightsC[i].rgb;
        float3 a = a4.xyz - positionRel;
        float3 b = b4.xyz - positionRel;
        float range = a4.w;
        float radius = b4.w;
        float3 ab = b - a;
        float length2 = dot(ab, ab);
        float segLength = sqrt(length2);
        // 近い光源だけを評価する（線分の最近点までの距離が範囲より遠ければ飛ばす）
        float t0 = saturate(-dot(a, ab) / max(length2, 1e-6));
        float3 nearest = a + ab * t0;
        float nearestDistance2 = dot(nearest, nearest);
        if (nearestDistance2 > range * range)
        {
            continue;
        }
        // 拡散: 線分を等間隔の点に分けた点光源（放射強度 I = Le × 2r × L / 点数）
        float intensityScale = 2.0 * radius * segLength / ASTERIA_LINE_LIGHT_SAMPLES;
        [unroll]
        for (int s = 0; s < ASTERIA_LINE_LIGHT_SAMPLES; s++)
        {
            float t = (s + 0.5) / ASTERIA_LINE_LIGHT_SAMPLES;
            float3 d = a + ab * t;
            float dist2 = dot(d, d) + radius * radius;
            float dist = sqrt(dist2);
            float3 l = d / dist;
            float window = AsteriaLineLightWindow(dist, range);
            result.diffuse += le * (intensityScale * saturate(dot(n, l)) * window / dist2);
        }
        // 鏡面: 反射の光線（原点 0、向き r）と線分 a→b の最近点（Karis の代表点）
        float roD = dot(r, ab);
        float aoD = dot(a, ab);
        float aoR = dot(a, r);
        float denom = max(length2 - roD * roD, 1e-6);
        float tSeg = saturate((aoR * roD - aoD) / denom);
        float3 p = a + ab * tSeg;
        float along = dot(p, r);
        if (along > 0.0)
        {
            float3 onRay = r * along;
            float miss = length(p - onRay);                // 光線から最近点までの距離
            float dist = max(length(p), 1e-3);
            float spread = radius + dist * coneTan;        // 円筒 + 円錐の広がり
            float coverage = exp(-2.0 * (miss * miss) / (spread * spread));
            // 円筒の幅 2r に対し円錐の幅が広いほど、放射輝度が薄まる（総エネルギーの保存）
            float energy = min(1.0, radius / max(dist * coneTan, 1e-4));
            result.specular += le * (coverage * energy * AsteriaLineLightWindow(dist, range));
        }
    }
    return result;
}

#endif
