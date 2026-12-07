// 中央都市区の都市の計画のラスタ（AsteriaCity が起動時に焼く。C# の AsteriaCityRaster）。ForwardLit だけが使います。
// 地表（遠景の模様と近景の区画の地面）と構造物（近景の公園・広場・回廊・運河のメッシュ）が同じ値を読むので、
// 尺度をまたいで灯りと色が一致します（SCALE-1）。平面座標は C# の AsteriaCityModel と同じ心射図法（スパイアが中心）。
#ifndef ASTERIA_CITY_PLAN_INCLUDED
#define ASTERIA_CITY_PLAN_INCLUDED

float4 _AsteriaCityAxes0;     // xyz = スパイアの単位方向（配置の座標）、w = 半径(m)
float4 _AsteriaCityAxes1;     // xyz = 東
float4 _AsteriaCityAxes2;     // xyz = 北
float4 _AsteriaCityPlanRect;  // xy = 窓の南西の隅（平面座標 m）、zw = 幅と高さ(m)。z = 0 なら無効
float4 _AsteriaCityTileInfo;  // x = 区画の 1 辺(m)、yz = 印の原点の区画の番号、w = 印の 1 辺の画素数
// 窓の外（中央都市区の全体）の粗い計画（段 2。C# の AsteriaCityRegion）。層は窓のラスタと同じ。
float4 _AsteriaCityRegionRect; // xy = 南西の隅（平面座標 m）、zw = 幅と高さ(m)。z = 0 なら無効
TEXTURE2D(_AsteriaCityRegionPlan);
SAMPLER(sampler_AsteriaCityRegionPlan);
TEXTURE2D(_AsteriaCityRegionLights);
SAMPLER(sampler_AsteriaCityRegionLights);
// 粗い計画の升の 1 辺（m、C# の AsteriaCityRegion.DefaultCell）
#define ASTERIA_CITY_REGION_CELL 500.0
// 粗い計画へ足す細部（近隣・街路・街区。C# の AsteriaCityDetail が決め、AsteriaCity が粗い計画と同時に渡す）。_AsteriaCityRegionDetail.x = 0 なら無効。
// 近隣は支線の駅の格子（間隔 x m）で、原点は名所の塔、向きは大通りの軸（駅の生活圏と同じ）。
float4 _AsteriaCityRegionFrame;   // xy = 大通りの軸の向き（東・北の単位ベクトル）、zw = 近隣の格子の原点（平面座標 m）
float4 _AsteriaCityRegionDetail;  // x = 近隣の格子の間隔(m)、y = 街路の幅(m)、z = 公園の近隣の割合
#define ASTERIA_CITY_ROLE_COUNT 8
// 近隣の用途の表（公園を除く）。x = 累積確率（最後の用途は 2）、yz = 街区の 1 辺の範囲(m)、w = 高さの係数（確率の重みの平均が 1）。使わない枠は最後の用途の複製。
float4 _AsteriaCityRegionRoles[ASTERIA_CITY_ROLE_COUNT];
// RGBA: R 屋根と広場、G 緑、B 水、A 建物の平均の高さ ÷ 600 m
TEXTURE2D(_AsteriaCityPlan);
SAMPLER(sampler_AsteriaCityPlan);
// RGBA: R 灯りの点いた建物の平均の高さ ÷ 600 m、G 線の灯り、B 窓の灯りの色温度の寄せ
TEXTURE2D(_AsteriaCityLights);
SAMPLER(sampler_AsteriaCityLights);
Texture2D<float> _AsteriaCityTiles;

// ラスタの画素の 1 辺（m、C# の AsteriaCityRaster.DefaultCell）と、平均の高さの目盛り（m、HeightScale）
#define ASTERIA_CITY_RASTER_CELL 20.0
#define ASTERIA_CITY_HEIGHT_SCALE 600.0

// 配置の座標の単位方向 d → 平面座標 p（m）とラスタの uv、窓の縁の 1 km で 0 へ下がる重み。窓が無効か窓の外なら false。
bool AsteriaCityPlanCoordinates(float3 d, out float2 p, out float2 uv, out float weight)
{
    p = 0;
    uv = 0;
    weight = 0;
    float denominator = dot(d, _AsteriaCityAxes0.xyz);
    if (_AsteriaCityPlanRect.z <= 0.0 || denominator <= 0.0)
    {
        return false;
    }
    p = _AsteriaCityAxes0.w * float2(dot(d, _AsteriaCityAxes1.xyz), dot(d, _AsteriaCityAxes2.xyz)) / denominator;
    float2 local = p - _AsteriaCityPlanRect.xy;
    float edge = min(min(local.x, _AsteriaCityPlanRect.z - local.x), min(local.y, _AsteriaCityPlanRect.w - local.y));
    weight = saturate(edge / 1000.0);
    uv = local / _AsteriaCityPlanRect.zw;
    return weight > 0.0;
}

// 配置の座標の単位方向 d → 粗い計画の uv と平面座標 p（m）。中央都市区の外か、粗い計画ができていなければ false。
bool AsteriaCityRegionCoordinates(float3 d, out float2 uv, out float2 p)
{
    uv = 0;
    p = 0;
    float denominator = dot(d, _AsteriaCityAxes0.xyz);
    if (_AsteriaCityRegionRect.z <= 0.0 || denominator <= 0.0)
    {
        return false;
    }
    p = _AsteriaCityAxes0.w * float2(dot(d, _AsteriaCityAxes1.xyz), dot(d, _AsteriaCityAxes2.xyz)) / denominator;
    uv = (p - _AsteriaCityRegionRect.xy) / _AsteriaCityRegionRect.zw;
    return all(uv >= 0.0) && all(uv <= 1.0);
}

// 近景の区画を作った所か（1 なら建物・公園・運河はメッシュ）。
float AsteriaCityTileBuilt(float2 p)
{
    int2 tile = (int2)floor(p / _AsteriaCityTileInfo.x) - (int2)_AsteriaCityTileInfo.yz;
    int count = (int)_AsteriaCityTileInfo.w;
    return (all(tile >= 0) && all(tile < count)) ? _AsteriaCityTiles.Load(int3(tile, 0)) : 0.0;
}

// 周り（少なくとも 4 画素 = 80 m）の平均を引くミップの段。uv の勾配 dx, dy から求めます。
float AsteriaCityAroundLod(float2 dx, float2 dy)
{
    float2 texels = _AsteriaCityPlanRect.zw / ASTERIA_CITY_RASTER_CELL;
    float footprint = max(length(dx * texels), length(dy * texels));
    return max(log2(max(footprint, 1e-4)), 2.0);
}

#endif
