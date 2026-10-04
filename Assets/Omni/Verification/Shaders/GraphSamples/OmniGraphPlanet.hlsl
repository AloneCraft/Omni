// Shader Graph の見本: 月（Custom Function ノード「OmniGraphSphereUv」と「OmniGraphMoonLight」、File モード）。
// CosmicScale の手書きの月（Demo/CosmicScale/Shaders/Common/CosmicPlanetSurface.hlsl の kind 0）と同じ式を、
// CosmicScale の global を使わず Material のプロパティだけで動くように写したものです。
// Graph の中では、OmniGraphSphereUv で求めた UV を Sample Texture 2D ノードへ渡し、その色を OmniGraphMoonLight へ渡します。
// ・UV: CosmicScale の球と同じ規約（Y が北極、u = (atan2(z, x) + π) / 2π、v = asin(y) / π + 0.5）。経度の継ぎ目で隣の画素との差が
//   大きくなりミップが最も粗くなって線が見えないよう、継ぎ目を反対側へ移した u と比べて画面上の変化が小さい方を使います
//   （テクスチャの横方向は Repeat にする）。
// ・照明: 演出用の主光源（KeyLight、URP のライトは使いません）。月面の拡散は、満月で縁が暗くならない Lommel-Seeliger と Lambert の混合。
#ifndef OMNI_GRAPH_PLANET_INCLUDED
#define OMNI_GRAPH_PLANET_INCLUDED

// PositionOS: 物体空間の位置（Position ノード、Object）。UV: 画像の座標。
void OmniGraphSphereUv_float(float3 PositionOS, out float2 UV)
{
    float3 direction = normalize(PositionOS);
    float u = (atan2(direction.z, direction.x) + PI) / (2.0 * PI);
    float v = asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5;
    float wrapped = frac(u + 0.5) - 0.5;
    UV = float2(fwidth(u) <= fwidth(wrapped) + 1e-6 ? u : wrapped, v);
}

// Albedo: 画像の色（Sample Texture 2D ノード）。NormalWS: 世界空間の法線（Normal Vector ノード）。
// ViewDirectionWS: 世界空間の視線（View Direction ノード、正規化）。KeyLight: xyz = 主光源の向き（世界空間、光が来る方向）、w = 強さ。
void OmniGraphMoonLight_float(float3 Albedo, float3 NormalWS, float3 ViewDirectionWS, float4 KeyLight, out float3 Color)
{
    float3 normal = normalize(NormalWS);
    float3 lightDirection = normalize(KeyLight.xyz);
    float mu0 = dot(normal, lightDirection);
    float mu = saturate(dot(normal, normalize(ViewDirectionWS)));
    float3 ambient = float3(0.012, 0.013, 0.016);
    float ls = mu0 > 0 ? 2.0 * mu0 / (mu0 + mu + 1e-4) : 0;
    float diffuse = lerp(saturate(mu0), ls * 0.5, 0.6);
    Color = Albedo * (KeyLight.w * diffuse + ambient) * 1.35;
}

#endif
