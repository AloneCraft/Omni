// 地域の実在の標高(EarthSurfaceSetup が global に置く、粗い格子の R16 の画像)。地表のシェーダーが、材質を決める大きな斜面の法線と山の影に使います。
// 格子は緯度経度の点の格子で、行 0 が北端。画素 (c, r) の中心が点 (r, c)。高さ m = _EarthRegionSize.z + _EarthRegionSize.w × 読んだ値。
// 縁で全体の高さへ混ぜる重みは、C# の EarthRegionalHeightProvider.EdgeWeight と同じ式(縁から内側 30 km をなめらかに)。
#ifndef EARTH_REGION_INCLUDED
#define EARTH_REGION_INCLUDED

TEXTURE2D(_EarthRegionHeight);
SAMPLER(sampler_EarthRegionHeight);
// 水の地図(湖と川。0〜1、R8)。並びは高さの画像と同じ。
TEXTURE2D(_EarthRegionWater);
SAMPLER(sampler_EarthRegionWater);
// x: 北端の緯度、y: 西端の経度、z: 点の間隔(度)、w: 1 で有効
float4 _EarthRegionGrid;
// x: 幅(点)、y: 高さ(点)、z: Offset、w: Scale × 65535
float4 _EarthRegionSize;

#define EARTH_METERS_PER_DEGREE 111194.93
#define EARTH_REGION_FEATHER_METERS 30000.0

bool EarthRegionEnabled()
{
    return _EarthRegionGrid.w > 0.5;
}

// 天体座標の単位方向の緯度・経度(度)。EarthDefinition と同じ(緯度 = asin(y)、経度 = atan2(z, x))。
float2 EarthLatitudeLongitude(float3 up)
{
    return float2(degrees(asin(clamp(up.y, -1.0, 1.0))), degrees(atan2(up.z, up.x)));
}

float EarthRegionHeightAt(float latitude, float longitude)
{
    float r = (_EarthRegionGrid.x - latitude) / _EarthRegionGrid.z;
    float c = (longitude - _EarthRegionGrid.y) / _EarthRegionGrid.z;
    float2 uv = float2((c + 0.5) / _EarthRegionSize.x, (r + 0.5) / _EarthRegionSize.y);
    return _EarthRegionSize.z + _EarthRegionSize.w * SAMPLE_TEXTURE2D_LOD(_EarthRegionHeight, sampler_EarthRegionHeight, uv, 0).r;
}

// 湖と川の水の割合(0〜1)。範囲の外は 0(呼ぶ側が縁の重みを掛ける)。
float EarthRegionWaterAt(float latitude, float longitude)
{
    float r = (_EarthRegionGrid.x - latitude) / _EarthRegionGrid.z;
    float c = (longitude - _EarthRegionGrid.y) / _EarthRegionGrid.z;
    float2 uv = float2((c + 0.5) / _EarthRegionSize.x, (r + 0.5) / _EarthRegionSize.y);
    return SAMPLE_TEXTURE2D_LOD(_EarthRegionWater, sampler_EarthRegionWater, uv, 0).r;
}

// 範囲の縁から内側の距離による重み(外は 0、内側 30 km より奥は 1)。
float EarthRegionWeight(float latitude, float longitude)
{
    if (!EarthRegionEnabled())
    {
        return 0.0;
    }
    float south = _EarthRegionGrid.x - (_EarthRegionSize.y - 1.0) * _EarthRegionGrid.z;
    float east = _EarthRegionGrid.y + (_EarthRegionSize.x - 1.0) * _EarthRegionGrid.z;
    float scale = EARTH_METERS_PER_DEGREE * cos(radians(latitude));
    float inside = min(min((_EarthRegionGrid.x - latitude) * EARTH_METERS_PER_DEGREE, (latitude - south) * EARTH_METERS_PER_DEGREE),
                       min((longitude - _EarthRegionGrid.y) * scale, (east - longitude) * scale));
    return smoothstep(0.0, 1.0, saturate(inside / EARTH_REGION_FEATHER_METERS));
}

// 山の影: 位置(地球の中心からの km、天体座標)から太陽の方向へ、60 m から約 31 km まで 28 歩(1.25 倍ずつ)たどり、地域の標高より下へ入れば影。
// 縁のぼけは太陽の見かけの半径(約 0.27 度)に、格子と細部のずれの分を足した幅。地域の外へ出たら打ち切る(地域の外の山は影を落とさない)。
// 始点は、メッシュ(細部を含む)と格子の標高の差で自分の影に入らないよう、格子の標高より下なら格子の上へ持ち上げる。
// 使う側は EarthAtmosphere.hlsl(_EarthAtmPlanet)を先に読む。
float EarthRegionSunShadow(float3 positionKm, float3 sun)
{
    float3 up = normalize(positionKm);
    float2 ll = EarthLatitudeLongitude(up);
    if (EarthRegionWeight(ll.x, ll.y) <= 0.0 || dot(sun, up) < -0.2)
    {
        return 1.0;
    }
    float radius = _EarthAtmPlanet.x;
    float altitude = length(positionKm) - radius;
    float ground = EarthRegionHeightAt(ll.x, ll.y) * 0.001;
    float3 origin = positionKm + up * max(0.0, ground - altitude);
    float visibility = 1.0;
    float d = 0.06;
    [loop]
    for (int i = 0; i < 28; i++)
    {
        float3 p = origin + sun * d;
        float2 pll = EarthLatitudeLongitude(normalize(p));
        if (EarthRegionWeight(pll.x, pll.y) <= 0.0)
        {
            break;
        }
        float above = (length(p) - radius) - EarthRegionHeightAt(pll.x, pll.y) * 0.001;
        float penumbra = d * 0.0047 + 0.015 + d * 0.004;
        visibility = min(visibility, saturate(above / penumbra * 0.5 + 0.5));
        if (visibility <= 0.0)
        {
            break;
        }
        d *= 1.25;
    }
    return visibility;
}

// 地域の標高の大きな斜面の法線(天体座標。格子の間隔の差分)。weight は混ぜる重み(範囲の外は 0 で、up を返す)。
float3 EarthRegionNormal(float3 up, out float weight)
{
    float2 ll = EarthLatitudeLongitude(up);
    weight = EarthRegionWeight(ll.x, ll.y);
    if (weight <= 0.0)
    {
        return up;
    }
    float d = _EarthRegionGrid.z;
    float gradientNorth = (EarthRegionHeightAt(ll.x + d, ll.y) - EarthRegionHeightAt(ll.x - d, ll.y)) / (2.0 * d * EARTH_METERS_PER_DEGREE);
    float gradientEast = (EarthRegionHeightAt(ll.x, ll.y + d) - EarthRegionHeightAt(ll.x, ll.y - d)) / (2.0 * d * EARTH_METERS_PER_DEGREE * max(cos(radians(ll.x)), 1e-3));
    float longitude = radians(ll.y), latitude = radians(ll.x);
    float3 east = float3(-sin(longitude), 0.0, cos(longitude));
    float3 north = float3(-sin(latitude) * cos(longitude), cos(latitude), -sin(latitude) * sin(longitude));
    return normalize(up - gradientNorth * north - gradientEast * east);
}

#endif
