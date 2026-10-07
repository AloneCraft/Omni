// CosmicGasGiant.shadergraph の Custom Function ノードが使う関数です。ガス惑星の大気は手続きノイズ（数百行）なので、ノードでは組まず、
// 手書き版と共有する自己完結の部品 Common/CosmicGasGiantAtmosphere.hlsl を Custom Function で包みます（HLSL の資産を Graph から使う見本）。
// 照明（周縁減光・明暗境界・かすみ）は Graph のノードで組みます。
#ifndef COSMIC_GAS_GIANT_NODES_INCLUDED
#define COSMIC_GAS_GIANT_NODES_INCLUDED

#include "Assets/Omni/Demo/CosmicScale/Shaders/Common/CosmicGasGiantAtmosphere.hlsl"

// ガス惑星（木星・海王星・土星）の大気の色（照明の前）と、縁のかすみの色。手続き生成なので Custom Function で包みます。
// PositionOS: 物体空間の位置、Seconds: _CosmicTime.x、Body: _CosmicBody（y = 種類 0 木星・1 海王星・2 土星、z = シード）、
// P0: _CosmicP0（x = 自転の周期、y = 流れの強さ、z = リセットの周期、w = 巨大渦の周期）。
void CosmicGasGiantAlbedo_float(float3 PositionOS, float Seconds, float4 Body, float4 P0, out float3 Albedo, out float3 Haze)
{
    float3 direction = normalize(PositionOS);
    float3 dx = ddx(direction), dy = ddy(direction);
    float footprint = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-7);
    uint style = (uint)(Body.y + 0.5);
    float spin = P0.x > 0 ? Seconds / P0.x * 6.2831853 : 0;
    float3 q = CosmicRotateY(direction, -spin);
    float tint;
    Albedo = CosmicGasGiantAtmosphere(q, Seconds, footprint, style, Body.z, P0, tint);
    Haze = style == 1 ? float3(0.10, 0.20, 0.45) : style == 2 ? float3(0.28, 0.24, 0.16) : float3(0.25, 0.22, 0.18);
}

// 法線と視線の内積 mu = saturate(dot(N, V))。Unlit の Graph では View Direction ノードが論理視線にならない（Radial の写像後の
// world 位置から求める）ので、Radial に変換した Graph では Radial の論理視線（RadialGetLogicalViewDirection、物体空間の位置 → 論理視線）を使います。
// 変換器が RadialWarpNode.hlsl を先に取り込んでいる（OMNI_RADIAL_WARP_NODE_INCLUDED）ときだけ使い、変換していない元の Graph
// （標準描画）では URP 標準の視線にします（ここで RadialWarpNode.hlsl を直接 include すると、元の Graph が Radial の宣言を持たずコンパイルできません）。
// NormalWS は Normal Vector ノード（World）の値です。
void CosmicLogicalMu_float(float3 PositionOS, float3 NormalWS, out float Mu)
{
#if defined(OMNI_RADIAL_WARP_NODE_INCLUDED)
    float3 viewWS;
    RadialGetLogicalViewDirection_float(PositionOS, viewWS);
#else
    float3 viewWS = GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(PositionOS));
#endif
    Mu = saturate(dot(normalize(NormalWS), normalize(viewWS)));
}

#endif
