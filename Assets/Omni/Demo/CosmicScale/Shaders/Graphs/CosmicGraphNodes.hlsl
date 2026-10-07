// CosmicScale の Shader Graph（Graphs/*.shadergraph）の Custom Function ノードが使う関数です。
// Graph のノードでは書けない計算だけをここに置きます（画面上の微分 fwidth を使う UV の継ぎ目の選択）。
// 色や照明の計算は Graph のノードで組みます。global も材質の定数も持たない自己完結のコードです。
#ifndef COSMIC_GRAPH_NODES_INCLUDED
#define COSMIC_GRAPH_NODES_INCLUDED

// 物体空間の位置から、CosmicScale の球のメッシュと同じ UV（Y が北極、u = (atan2(z, x) + π) / 2π、v = asin(y) / π + 0.5）を求めます。
// 経度の継ぎ目（u が 1 から 0 へ跳ぶ所）で隣の画素との差が大きくなり、ミップが最も粗くなって線が見えないよう、
// 継ぎ目を反対側へ移した u と比べて、画面上の変化が小さい方を使います（テクスチャの横方向は Repeat にする）。
// Spin: 自転で u をずらす量（周）。継ぎ目の選択のあとで引くので、継ぎ目は自転で動きません。
void CosmicSphereUv_float(float3 PositionOS, float Spin, out float2 UV)
{
    float3 direction = normalize(PositionOS);
    float u = (atan2(direction.z, direction.x) + PI) / (2.0 * PI);
    float v = asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5;
    float wrapped = frac(u + 0.5) - 0.5;
    UV = float2((fwidth(u) <= fwidth(wrapped) + 1e-6 ? u : wrapped) - Spin, v);
}

// 視線（World、正規化済み）。Unlit の Graph（Lit でも）では View Direction ノードが論理視線にならない（Radial の写像後の world 位置から
// 求めるので、法線との内積が 0 になる）ので、Radial に変換した Graph では Radial の論理視線（RadialGetLogicalViewDirection、物体空間の位置 → 論理視線）を使う。
// 変換器が RadialWarpNode.hlsl を先に取り込んでいる（OMNI_RADIAL_WARP_NODE_INCLUDED）ときだけ使い、変換していない元の Graph（標準描画）では
// URP 標準の視線にする（ここで RadialWarpNode.hlsl を直接 include すると、元の Graph が Radial の宣言を持たずコンパイルできない）。
void CosmicLogicalView_float(float3 PositionOS, out float3 ViewWS)
{
#if defined(OMNI_RADIAL_WARP_NODE_INCLUDED)
    float3 view;
    RadialGetLogicalViewDirection_float(PositionOS, view);
#else
    float3 view = GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(PositionOS));
#endif
    ViewWS = normalize(view);
}

#endif
