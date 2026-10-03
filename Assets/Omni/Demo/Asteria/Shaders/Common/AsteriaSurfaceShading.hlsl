// アステリアの地表の色（昼の反射率・夜の灯り・海の照り返し）。AsteriaSurface.shader の ForwardLit だけが使います。
// 区域と区の稼働は AsteriaLayout.hlsl の規則（C# と同じ）から決めるので、遠景の灯りの位置は近景の建物と一致します。
// 区画の模様（区 L8、街区 L11、敷地 L14）と道路の線は、画素の大きさ footprint(m) で箱フィルターします。
// 区画や線が画素より小さいときは、その平均（確率・覆う割合）へなめらかに置き換わるので、遠景でちらつきません。
#ifndef ASTERIA_SURFACE_SHADING_INCLUDED
#define ASTERIA_SURFACE_SHADING_INCLUDED

// 都市の地面の色。区ごとに色を変えると区の格子がタイルのように見えるので、色合いと明るさは区の格子に沿わない
// なめらかなノイズ（約 160 km と 40 km）だけで変え、細かい明暗は街区（L11）と敷地（L14）に任せます。
static const float3 AsteriaUrbanCool = float3(0.30, 0.31, 0.34);
static const float3 AsteriaUrbanWarm = float3(0.36, 0.33, 0.28);
// エネルギー施設（集光面の広がり）: なめらかなノイズの高い所。色と、ノイズのしきい値。
static const float3 AsteriaSolarColor = float3(0.07, 0.10, 0.17);
#define ASTERIA_ENERGY_THRESHOLD 0.76
// 幹線道路（区の境）と街路（街区の境）の幅(m)
#define ASTERIA_ARTERIAL_WIDTH 250.0
#define ASTERIA_STREET_WIDTH 60.0
// 護岸の線の幅(m)
#define ASTERIA_SEAWALL_WIDTH 240.0

// 階層 level の区画の 1 辺（m、等角の立方体面の近似）。
float AsteriaCellSize(uint level)
{
    return _AsteriaLayout0.x * (PI * 0.5) / (float)(1u << level);
}

// 区画の模様をそのまま見せる重み。区画が画素の 4 倍以下で 0（平均）、8 倍以上で 1。
// 数画素の乱数の区画は砂粒のように見えるので、十分に大きくなってから見せます。
float AsteriaResolved(float cellSize, float footprint)
{
    return saturate(cellSize / max(footprint * 4.0, 1e-3) - 1.0);
}

// 区画ごとの乱数（0..1）を、区画が画素より小さいときは平均 mean へ寄せた値。
float AsteriaFilteredHash(uint face, float2 ab, uint level, uint salt, float mean, float footprint)
{
    uint2 cell; float2 f;
    AsteriaCell(ab, level, cell, f);
    float h = AsteriaUnit(AsteriaHash4(face, cell.x, cell.y, AsteriaSeed() ^ salt));
    return lerp(mean, h, AsteriaResolved(AsteriaCellSize(level), footprint));
}

// 区画ごとの on/off（確率 threshold）を、区画が画素より小さいときは確率そのものへ寄せた値。
float AsteriaFilteredChance(uint face, float2 ab, uint level, uint salt, float threshold, float footprint)
{
    uint2 cell; float2 f;
    AsteriaCell(ab, level, cell, f);
    float on = AsteriaUnit(AsteriaHash4(face, cell.x, cell.y, AsteriaSeed() ^ salt)) < threshold ? 1.0 : 0.0;
    return lerp(threshold, on, AsteriaResolved(AsteriaCellSize(level), footprint));
}

// 周期 period(m) ごとに幅 width(m) の線が並ぶときの、0 から x までに線が占める長さ。
float AsteriaLineIntegral(float x, float period, float width)
{
    float q = x / period;
    return floor(q) * width + min(frac(q) * period, width);
}

// 区画の境（x = 0, period, ...）を中心にした幅 width の線が、中心 x・幅 filter の画素に占める割合（箱フィルター）。
float AsteriaLineCoverage(float x, float period, float width, float filter)
{
    float f = max(filter, 1e-3);
    float x0 = x + 0.5 * width - 0.5 * f;
    return saturate((AsteriaLineIntegral(x0 + f, period, width) - AsteriaLineIntegral(x0, period, width)) / f);
}

// 階層 level の区画の境に沿う格子の線が、画素に占める割合。
// 線の間隔が数画素しかないと、箱フィルターをしても規則的な網目（モアレ）に見えるので、間隔が画素の 4〜8 倍より
// 狭いときは格子全体の平均の割合へ寄せます。
float AsteriaGridLines(float2 ab, uint level, float width, float footprint)
{
    uint2 cell; float2 f;
    AsteriaCell(ab, level, cell, f);
    float size = AsteriaCellSize(level);
    float cx = AsteriaLineCoverage(f.x * size, size, width, footprint);
    float cy = AsteriaLineCoverage(f.y * size, size, width, footprint);
    float share = saturate(width / size);
    float mean = 1.0 - (1.0 - share) * (1.0 - share);
    return lerp(mean, 1.0 - (1.0 - cx) * (1.0 - cy), AsteriaResolved(size, footprint));
}

// 1 本の線（中心からの距離 distance、幅 width）が画素に占める割合。
float AsteriaSingleLine(float distance, float width, float footprint)
{
    float f = max(footprint, 1e-3);
    float lo = max(distance - 0.5 * f, -0.5 * width);
    float hi = min(distance + 0.5 * f, 0.5 * width);
    return saturate((hi - lo) / f);
}

// 同心の輪（壁）の明るさ。中心からの距離 distance(m) が spacing ごとの ±halfWidth に入ると 1（箱フィルター）。
float AsteriaRings(float distance, float spacing, float halfWidth, float footprint)
{
    return AsteriaLineCoverage(distance, spacing, 2.0 * halfWidth, footprint);
}

struct AsteriaSurfaceColor
{
    float3 albedo;
    float3 emission;     // 夜の灯り（主星の光と関係なく光る）
    float roughness;     // 照り返しの広がり
    float specular;      // 0 なら照り返しなし
};

AsteriaSurfaceColor AsteriaBlendColor(AsteriaSurfaceColor a, AsteriaSurfaceColor b, float t)
{
    AsteriaSurfaceColor c;
    c.albedo = lerp(a.albedo, b.albedo, t);
    c.emission = lerp(a.emission, b.emission, t);
    c.roughness = lerp(a.roughness, b.roughness, t);
    c.specular = lerp(a.specular, b.specular, t);
    return c;
}

// 都市の地面の色（地方のなめらかな濃淡と寒暖、エネルギー施設の集光面）。energy は集光面の割合（照り返しに使う）。
float3 AsteriaDistrictAlbedo(AsteriaSurfaceInfo s, float3 d, float footprint, out float energy)
{
    uint seed = AsteriaSeed();
    float warm = smoothstep(0.35, 0.65, AsteriaFbm(d, 25.0, 2, seed ^ 0xD15u));
    float3 albedo = lerp(AsteriaUrbanCool, AsteriaUrbanWarm, warm);
    albedo *= 0.8 + 0.4 * AsteriaFbm(d, 40.0, 2, seed ^ 0x6A7u);
    // 集光面の広がり（数十 km の不定形）。縁は画素の大きさで丸めます。
    float field = AsteriaFbm(d, 60.0, 3, seed ^ 0xE6Eu);
    float edge = max(fwidth(field), 1e-4);
    energy = smoothstep(ASTERIA_ENERGY_THRESHOLD - edge, ASTERIA_ENERGY_THRESHOLD + edge, field);
    return lerp(albedo, AsteriaSolarColor, energy);
}

// 都市の地面（陸・赤道帯・中央都市区・レイヤードシティの下地）。区の色、街区の明暗、道路、灯り。
// d は配置の座標の単位方向、density は灯りの多さの倍率、tint は区域ごとの色合い。
AsteriaSurfaceColor AsteriaUrban(AsteriaSurfaceInfo s, float3 d, float footprint, float density, float3 tint)
{
    AsteriaSurfaceColor c = (AsteriaSurfaceColor)0;
    float energy;
    float3 albedo = AsteriaDistrictAlbedo(s, d, footprint, energy) * tint;
    // 区の稼働は夜の灯りにだけ表れます（区の間は補間、遠景は平均）。
    // 街区（L11、約 5 km）と敷地（L14、約 600 m）ごとの屋根の明暗。画素より小さいと平均。
    float block = AsteriaFilteredHash(s.face, s.ab, 11u, 0xB10Cu, 0.5, footprint);
    float lot = AsteriaFilteredHash(s.face, s.ab, 14u, 0x1075u, 0.5, footprint);
    albedo *= (0.95 + 0.10 * block) * (0.9 + 0.2 * lot);
    // 道路（幹線は暗い舗装、街路は少しだけ暗い）。線が画素より細いときは覆う割合で混ざる。
    float arterial = AsteriaGridLines(s.ab, 8u, ASTERIA_ARTERIAL_WIDTH, footprint);
    float street = AsteriaGridLines(s.ab, 11u, ASTERIA_STREET_WIDTH, footprint);
    albedo = lerp(albedo, albedo * 0.75, street);
    albedo = lerp(albedo, float3(0.12, 0.12, 0.13), arterial);
    c.albedo = albedo;
    c.roughness = lerp(0.7, 0.3, energy);
    c.specular = 0.25 * energy;
    // 夜の灯り: 稼働する区だけ。幹線と街路の灯りと、敷地（L14、約 600 m）の窓の灯り。集光面には灯りがない。
    // 人口の濃淡（約 40 km のなめらかなノイズ）で、区の中にも中心部と郊外の差を付けます。
    float lots = AsteriaFilteredChance(s.face, s.ab, 14u, 0x107Au, 0.4, footprint);
    float population = 0.3 + 0.7 * smoothstep(0.35, 0.7, AsteriaFbm(d, 150.0, 2, AsteriaSeed() ^ 0x909u));
    float lit = arterial * 4.0 + street * 2.0 + lots * 0.35 * (1.0 - energy);
    c.emission = float3(1.0, 0.72, 0.38) * density * s.activity * population * lit;
    return c;
}

// 海（岸の近くは浅く明るい）。護岸の線を岸に沿って引きます。
AsteriaSurfaceColor AsteriaSea(AsteriaSurfaceInfo s, float footprint)
{
    AsteriaSurfaceColor c = (AsteriaSurfaceColor)0;
    float shallow = smoothstep(-8000.0, 0.0, s.coastDistance);
    c.albedo = lerp(float3(0.020, 0.045, 0.080), float3(0.035, 0.095, 0.120), shallow * shallow);
    c.specular = 1.0;
    c.roughness = 0.12;
    return c;
}

// d は配置の座標の単位方向（地方の濃淡のノイズに使う）。
AsteriaSurfaceColor AsteriaSurfaceAppearance(AsteriaSurfaceInfo s, float3 d, float footprint)
{
    AsteriaSurfaceColor c = (AsteriaSurfaceColor)0;
    switch (s.zone)
    {
        case ASTERIA_ZONE_BELT:
            c = AsteriaUrban(s, d, footprint, 1.3, float3(1.18, 1.18, 1.20));
            break;
        case ASTERIA_ZONE_MERIDIAN:
        {
            float spine = 1.0 - smoothstep(3000.0, 6000.0 + footprint, s.meridianDistance);
            c.albedo = lerp(float3(0.52, 0.54, 0.58), float3(0.78, 0.74, 0.62), spine);
            c.roughness = 0.5;
            float panels = AsteriaGridLines(s.ab, 11u, 300.0, footprint);
            c.albedo *= 1.0 - 0.25 * panels;
            c.emission = float3(1.0, 0.85, 0.6) * (0.25 + 0.8 * spine) * (0.4 + panels);
            break;
        }
        case ASTERIA_ZONE_HUB:
        {
            float rings = AsteriaRings(s.hubDistance, 80000.0, 6000.0, footprint);
            c.albedo = lerp(float3(0.36, 0.38, 0.42), float3(0.70, 0.72, 0.76), rings);
            c.roughness = 0.5;
            c.emission = float3(0.85, 0.9, 1.0) * (0.15 + 0.8 * rings);
            break;
        }
        case ASTERIA_ZONE_CENTRAL:
            c = AsteriaUrban(s, d, footprint, 1.6, float3(1.35, 1.27, 1.12));
            break;
        case ASTERIA_ZONE_PLAZA:
        {
            float rings = AsteriaRings(s.spireDistance, 6000.0, 300.0, footprint);
            c.albedo = lerp(float3(0.55, 0.50, 0.40), float3(0.85, 0.78, 0.55), rings);
            c.roughness = 0.5;
            c.emission = float3(1.0, 0.8, 0.5) * (0.3 + 1.2 * rings);
            break;
        }
        case ASTERIA_ZONE_CANYON:
            c.albedo = float3(0.07, 0.07, 0.08);
            c.roughness = 0.8;
            c.emission = float3(1.0, 0.8, 0.5) * 0.25;
            break;
        case ASTERIA_ZONE_LAYERED:
            c = AsteriaUrban(s, d, footprint, 1.5, float3(1.30, 1.10, 0.90));
            break;
        case ASTERIA_ZONE_OCEAN_RING:
            c.albedo = float3(0.72, 0.74, 0.78);
            c.roughness = 0.4;
            c.emission = float3(0.7, 0.85, 1.0) * 1.2;
            break;
        default:
        {
            // 海・陸・結晶地帯は、岸と結晶地帯の縁でなめらかにつなぎます。
            AsteriaSurfaceColor land = AsteriaUrban(s, d, footprint, 1.0, float3(1.0, 1.0, 1.0));
            AsteriaSurfaceColor crystal = (AsteriaSurfaceColor)0;
            float facets = AsteriaFilteredHash(s.face, s.ab, 14u, 0xC5Bu, 0.5, footprint);
            crystal.albedo = float3(0.30, 0.17, 0.44) * (0.8 + 0.4 * facets);
            crystal.specular = 0.5;
            crystal.roughness = 0.2;
            crystal.emission = float3(0.45, 0.18, 0.9) * 0.08;
            land = AsteriaBlendColor(land, crystal, s.crystal);
            c = AsteriaBlendColor(AsteriaSea(s, footprint), land, s.landness);
            // 護岸（岸に沿う明るい線）
            float wall = AsteriaSingleLine(s.coastDistance, ASTERIA_SEAWALL_WIDTH, footprint);
            c.albedo = lerp(c.albedo, float3(0.55, 0.56, 0.58), wall);
            c.emission += float3(1.0, 0.8, 0.55) * 0.6 * wall;
            break;
        }
    }
    return c;
}

// 主星の光での陰影。normalWS は物理の法線（天体座標）、viewWS は画素からカメラへの方向、up は惑星の中心から外向き。
float3 AsteriaShadeSurface(AsteriaSurfaceColor c, float3 normalWS, float3 viewWS, float3 up)
{
    float3 l = normalize(_AsteriaSunDirection.xyz);
    float irradiance = _AsteriaSunDirection.w;
    float ndl = saturate(dot(normalWS, l));
    // 昼夜の境: 地平線の下でも少しだけ光が回る（大気が入るまでの仮の近似）
    float geo = dot(up, l);
    float daylight = smoothstep(-0.08, 0.12, geo);
    float3 sun = _AsteriaSunColor.rgb * irradiance;
    float3 color = c.albedo * sun * ndl;
    if (c.specular > 0)
    {
        float3 h = normalize(l + viewWS);
        float power = 2.0 / max(c.roughness * c.roughness, 1e-3);
        float spec = pow(saturate(dot(normalWS, h)), power) * (power + 2.0) / 8.0;
        float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(normalWS, viewWS)), 5.0);
        color += sun * spec * fresnel * c.specular * ndl;
    }
    color += c.albedo * _AsteriaParams.z;
    // 灯りは夜側と夕方だけ。昼に残すと、稼働する区が明るい四角と縁取りとして地面に浮く（主星が地平線から約 7° 上で消える）。
    color += c.emission * _AsteriaParams.y * (1.0 - daylight);
    return color * _AsteriaSunColor.a;
}

#endif
