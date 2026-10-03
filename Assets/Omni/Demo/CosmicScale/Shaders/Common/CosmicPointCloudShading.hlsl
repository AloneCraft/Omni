// CosmicHierarchy の点群（CosmicPointCloud、恒星・銀河のカタログと推定の点）。1点ごとの四角形（頂点の位置 = 点の中心、uv = 角 -1..1）を
// 画素単位で広げ、見かけの等級から明るさと大きさを決めます。加算合成、SV_Depth は点の中心の深度（手前の不透明な天体に隠れる）。
// 見かけの等級 m = 絶対等級 + 5 log10(距離 pc) − 5。明るさは基準の等級との差の光束 10^(−0.4 (m − 基準)) で、上限 6 です。
// 基準の等級（露出）はカメラの側の性質で、カメラと注視点の距離に合わせて上げます（_CosmicP0.y + 5 log10(距離 pc) − 5 + _CosmicP1.x）。
// ただし下限 _CosmicP1.y（恒星なら肉眼の 6.5 等）と上限 _CosmicP1.z で止めます。上限が無いと、構造の外へ出るほど一点の明るさが保たれたまま
// 画面上の点の密度だけが増え、面輝度が距離の 2 乗で増えて白く飛びます（2026-10-03 の撮影で確認）。上限で止まった後は、外から見た構造の
// 面輝度は物理と同じく距離によらず一定です。上限を固定の値だけにすると、月や地球の場面でも遠い銀河が全部見えてしまいます（同日に確認）。
// 暗い点（光束 < 閾値 _CosmicP1.w）は消さずに、光束 ÷ 閾値 の確率で残して閾値の明るさで描きます（点ごとの乱数 TEXCOORD1.z）。
// 光の総量の期待値が保たれるので、遠ざかっても構造は暗くならず、描く点の数は減ります。
// _CosmicP0: x = 物体空間の 1 が何 pc か、y = 基準の絶対等級、z = 点の半径（画素）、w = 明るさ。
// _CosmicP1: x = 基準のずらし（等級）、y = 基準の下限、z = 基準の上限、w = 間引きの閾値。
// global の _CosmicPointExposure.x = log10(カメラと注視点の距離 pc)。頂点の TEXCOORD1: x = 絶対等級、y = 大きさの倍率、z = 点ごとの一様乱数 [0, 1)。
#ifndef COSMIC_POINT_CLOUD_SHADING_INCLUDED
#define COSMIC_POINT_CLOUD_SHADING_INCLUDED

float4 _CosmicPointExposure;

struct CosmicCloudAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float2 uv         : TEXCOORD0;
    float4 data       : TEXCOORD1;
    float4 color      : COLOR;
};

struct CosmicCloudVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float2 corner : TEXCOORD0;
    nointerpolation float4 colorIntensity : TEXCOORD1;
    nointerpolation float4 depthOS : TEXCOORD2;
};

CosmicCloudVaryings CosmicCloudVertex(CosmicCloudAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    CosmicCloudVaryings output = (CosmicCloudVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 center = input.positionOS.xyz;
    float4 clip = OmniRadialUsesLogicalTransform() ? CosmicInvariantLogicalClip(center) : CosmicInvariantObjectClip(center);
    float distancePc = max(length(CosmicGlowEyeObjectSpace() - center) * _CosmicP0.x, 1e-6);
    float apparent = input.data.x + 5.0 * log10(distancePc) - 5.0;
    float reference = clamp(_CosmicP0.y + 5.0 * _CosmicPointExposure.x - 5.0 + _CosmicP1.x, _CosmicP1.y, _CosmicP1.z);
    float flux = exp2(-0.4 * 3.3219281 * (apparent - reference));
    float intensity = min(flux, 6.0) * CosmicFade();
    // 閾値より暗い点は確率 intensity / 閾値 で閾値の明るさにし、残りは四角形を潰します（画素を塗らない）。
    float threshold = _CosmicP1.w;
    float visible = 1.0;
    if (intensity < threshold)
    {
        visible = input.data.z * threshold < intensity ? 1.0 : 0.0;
        intensity = threshold;
    }
    float radius = _CosmicP0.z * input.data.y * (0.65 + 0.35 * saturate(log10(1.0 + flux))) * visible;
    clip.xy += input.uv * (2.0 * radius) / _ScaledScreenParams.xy * clip.w;
    output.positionCS = clip;
    output.corner = input.uv;
    output.colorIntensity = float4(input.color.rgb, saturate(intensity / 6.0) * 6.0 * _CosmicP0.w);
    output.depthOS = CosmicInvariantDepthPosition(center);
    return output;
}

void CosmicCloudFragment(CosmicCloudVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float r2 = dot(input.corner, input.corner);
    if (r2 >= 1.0 || input.colorIntensity.a <= 0.001) discard;
    float core = exp(-r2 * 9.0);
    float halo = exp(-r2 * 3.0) * 0.15 * (1.0 - r2);
    outputColor = half4(input.colorIntensity.rgb * (input.colorIntensity.a * (core + halo)), 0);
    outputDepth = CosmicInvariantFragmentDepth(input.depthOS, input.positionCS.z);
}

#endif
