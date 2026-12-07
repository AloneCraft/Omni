// 衛星の地表の色（AsteriaSurface.shader の ForwardLit で、材質の _AsteriaBody が 1 以上のとき）。
// 規則は C# の AsteriaMoonTerrain と同じ式・同じ値（AsteriaShading が global で書く）なので、色と高さ（AsteriaMoonHeightSource）が一致します。
// イシュア（氷）: 稜線ノイズの裂谷の網目と極冠。ノクティス（暗い岩）: 衝突盆地（暗く平らな底と明るい縁）と、最大の盆地の底の採掘の段丘。
// 方向 d は衛星の中心からの単位ベクトル（天体座標）。AsteriaLayout.hlsl（ノイズ）と AsteriaPatterns.hlsl（箱フィルター）の後に読みます。
#ifndef ASTERIA_MOON_SHADING_INCLUDED
#define ASTERIA_MOON_SHADING_INCLUDED

#define ASTERIA_BASIN_COUNT 6
// x = 裂谷の稜線ノイズの周波数、y/z = 裂谷の幅の最小・最大（m）、w = 極冠の緯度（度）
float4 _AsteriaIceMoon;
// x/y = 種の下位・上位 16bit、z = 半径（m）、w = 天体の番号
float4 _AsteriaIceMoonSeed;
// x = 採掘の段丘の半径（m）、y = 段の幅（m）、z = 半径（m）、w = 天体の番号
float4 _AsteriaRockMoon;
// xyz = 衝突盆地の中心（単位方向）、w = 半径（m）。0 番が最大で、採掘の段丘がある
float4 _AsteriaRockBasins[ASTERIA_BASIN_COUNT];

uint AsteriaIceSeed()
{
    return ((uint)_AsteriaIceMoonSeed.y << 16u) | (uint)_AsteriaIceMoonSeed.x;
}

// イシュアの裂谷の深さの割合（0..1、1 が谷底）。C# の AsteriaMoonTerrain.Rift と同じ式。footprint は画素の大きさ（m）。
float AsteriaIceRift(float3 d, float footprint)
{
    uint seed = AsteriaIceSeed();
    float spacing = _AsteriaIceMoonSeed.z / _AsteriaIceMoon.x;
    float edge = max(0.004, footprint / spacing * 0.5);
    float ridge = 1.0 - abs(2.0 * AsteriaFbm(d, _AsteriaIceMoon.x, 3, seed ^ 0x51Fu) - 1.0);
    float widthNoise = AsteriaFbm(d, 2.0, 2, seed ^ 0x51Eu);
    float width = lerp(_AsteriaIceMoon.y, _AsteriaIceMoon.z, widthNoise);
    float threshold = 1.0 - width / spacing * 0.5;
    return smoothstep(threshold - edge, threshold + edge * 0.5, ridge);
}

AsteriaSurfaceColor AsteriaIceMoonAppearance(float3 d, float footprint)
{
    AsteriaSurfaceColor c = (AsteriaSurfaceColor)0;
    uint seed = AsteriaIceSeed();
    float latitude = asin(clamp(d.z, -1.0, 1.0)) * (180.0 / PI);
    float cap = smoothstep(_AsteriaIceMoon.w - 4.0, _AsteriaIceMoon.w + 2.0, abs(latitude));
    float rift = AsteriaIceRift(d, footprint);
    float frost = AsteriaFbm(d, 6.0, 3, seed ^ 0x1CEu);
    c.albedo = float3(0.72, 0.80, 0.90) * (0.8 + 0.3 * frost);
    c.albedo = lerp(c.albedo, float3(0.92, 0.95, 1.0), cap);
    c.albedo = lerp(c.albedo, float3(0.22, 0.34, 0.50), rift * 0.85);
    c.specular = 0.3;
    c.roughness = 0.35;
    return c;
}

AsteriaSurfaceColor AsteriaRockMoonAppearance(float3 d, float footprint)
{
    AsteriaSurfaceColor c = (AsteriaSurfaceColor)0;
    float radius = _AsteriaRockMoon.z;
    float grit = AsteriaFbm(d, 5.0, 4, 0xD0Cu);
    float3 albedo = float3(0.12, 0.105, 0.095) * (0.75 + 0.5 * grit);
    [unroll] for (int k = 0; k < ASTERIA_BASIN_COUNT; k++)
    {
        float4 b = _AsteriaRockBasins[k];
        float distance = acos(clamp(dot(d, b.xyz), -1.0, 1.0)) * radius;
        float s = distance / b.w;
        // 底は暗く平ら、縁は明るい（細い縁は画素の大きさで平均へ）
        float floorWeight = 1.0 - smoothstep(0.8, 1.0, s);
        float rim = AsteriaSingleLine(distance - b.w, b.w * 0.25, footprint);
        albedo *= lerp(1.0, 0.72, floorWeight);
        albedo *= 1.0 + 0.5 * rim;
        if (k == 0 && distance < _AsteriaRockMoon.x)
        {
            // 採掘の段丘: 同心円の段の縁（明るい）と、掘った底（灰色）
            float benches = AsteriaLineCoverage(distance, _AsteriaRockMoon.y, _AsteriaRockMoon.y * 0.25, footprint);
            float inside = 1.0 - smoothstep(_AsteriaRockMoon.x * 0.9, _AsteriaRockMoon.x, distance);
            albedo = lerp(albedo, float3(0.22, 0.20, 0.18), inside * 0.6);
            albedo *= 1.0 + 0.6 * benches * inside;
        }
    }
    c.albedo = albedo;
    c.roughness = 0.8;
    return c;
}

AsteriaSurfaceColor AsteriaMoonAppearance(int body, float3 d, float footprint)
{
    if (abs((float)body - _AsteriaIceMoonSeed.w) < 0.5)
    {
        return AsteriaIceMoonAppearance(d, footprint);
    }
    return AsteriaRockMoonAppearance(d, footprint);
}

#endif
