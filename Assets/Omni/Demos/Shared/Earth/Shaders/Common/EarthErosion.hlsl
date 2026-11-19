// 降りる場所の周りの侵食の結果(EarthSurfaceSetup が global に置く。C# の EarthErosionPatch と同じ格子)。
// 高さの画像(R16): 高さ m = _EarthErosionParams.y + _EarthErosionParams.z × 読んだ値。
// 地図の画像(RG16): R = 崩れた石と土の厚さ ÷ _EarthErosionExtra.y(m)、G = 水の集まり(0〜1)。
// 格子は緯度経度の点の格子で、行 0 が北端。画素 (c, r) の中心が点 (r, c)。使う側は EarthRegion.hlsl(EarthLatitudeLongitude)を先に読む。
#ifndef EARTH_EROSION_INCLUDED
#define EARTH_EROSION_INCLUDED

TEXTURE2D(_EarthErosionHeight);
SAMPLER(sampler_EarthErosionHeight);
TEXTURE2D(_EarthErosionMaps);
SAMPLER(sampler_EarthErosionMaps);
// x: 北端の緯度、y: 西端の経度、z: 南北の点の間隔(度)、w: 東西の点の間隔(度)
float4 _EarthErosionGrid;
// x: 点の数(1 辺)、y: 高さの最小(m)、z: 高さの幅(m)、w: 1 で有効
float4 _EarthErosionParams;
// x: 縁で元の高さへ戻す幅(m)、y: 崩れた石の厚さの 1 にあたる値(m)、z: 点の間隔(m)
float4 _EarthErosionExtra;

bool EarthErosionEnabled()
{
    return _EarthErosionParams.w > 0.5;
}

float2 EarthErosionUv(float2 ll)
{
    float r = (_EarthErosionGrid.x - ll.x) / _EarthErosionGrid.z;
    float c = (ll.y - _EarthErosionGrid.y) / _EarthErosionGrid.w;
    return float2(c + 0.5, r + 0.5) / _EarthErosionParams.x;
}

// 範囲の縁から内側の距離による重み(C# の EarthErosionPatch.EdgeWeight と同じ式)。
float EarthErosionWeight(float2 ll)
{
    if (!EarthErosionEnabled())
    {
        return 0.0;
    }
    float last = _EarthErosionParams.x - 1.0;
    float south = _EarthErosionGrid.x - last * _EarthErosionGrid.z;
    float east = _EarthErosionGrid.y + last * _EarthErosionGrid.w;
    float scale = EARTH_METERS_PER_DEGREE * cos(radians(ll.x));
    float inside = min(min((_EarthErosionGrid.x - ll.x) * EARTH_METERS_PER_DEGREE, (ll.x - south) * EARTH_METERS_PER_DEGREE),
                       min((ll.y - _EarthErosionGrid.y) * scale, (east - ll.y) * scale));
    return smoothstep(0.0, 1.0, saturate(inside / _EarthErosionExtra.x));
}

float EarthErosionHeightAt(float2 uv, float lod)
{
    return _EarthErosionParams.y + _EarthErosionParams.z * SAMPLE_TEXTURE2D_LOD(_EarthErosionHeight, sampler_EarthErosionHeight, uv, lod).r;
}

// 侵食した高さの斜面の法線(天体座標)。scaleM: 斜面を測る幅(m。点の間隔より細かくはしない)。weight: 混ぜる重み(範囲の外は 0 で、up を返す)。
float3 EarthErosionNormal(float3 up, float scaleM, out float weight)
{
    float2 ll = EarthLatitudeLongitude(up);
    weight = EarthErosionWeight(ll);
    if (weight <= 0.0)
    {
        return up;
    }
    float cell = _EarthErosionExtra.z;
    float lod = max(0.0, log2(max(scaleM, cell) / cell));
    float texels = exp2(floor(lod));
    float2 uv = EarthErosionUv(ll);
    float2 du = float2(texels / _EarthErosionParams.x, 0.0), dv = float2(0.0, texels / _EarthErosionParams.x);
    // 東向き(列が増える)と北向き(行が減る)の傾き
    float gradientEast = (EarthErosionHeightAt(uv + du, lod) - EarthErosionHeightAt(uv - du, lod)) / (2.0 * texels * cell);
    float gradientNorth = (EarthErosionHeightAt(uv - dv, lod) - EarthErosionHeightAt(uv + dv, lod)) / (2.0 * texels * cell);
    float longitude = radians(ll.y), latitude = radians(ll.x);
    float3 east = float3(-sin(longitude), 0.0, cos(longitude));
    float3 north = float3(-sin(latitude) * cos(longitude), cos(latitude), -sin(latitude) * sin(longitude));
    return normalize(up - gradientNorth * north - gradientEast * east);
}

// 崩れた石と土の厚さ(m)と、水の集まり(0〜1)。footprintM: 1 画素の広さ(m)。範囲の外は 0。
float2 EarthErosionMapsAt(float3 up, float footprintM)
{
    float2 ll = EarthLatitudeLongitude(up);
    float weight = EarthErosionWeight(ll);
    if (weight <= 0.0)
    {
        return float2(0.0, 0.0);
    }
    float lod = max(0.0, log2(max(footprintM, _EarthErosionExtra.z) / _EarthErosionExtra.z));
    float2 maps = SAMPLE_TEXTURE2D_LOD(_EarthErosionMaps, sampler_EarthErosionMaps, EarthErosionUv(ll), lod).rg;
    return float2(maps.r * _EarthErosionExtra.y, maps.g) * weight;
}

#endif
