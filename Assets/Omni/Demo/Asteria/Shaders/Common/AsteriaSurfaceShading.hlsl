// アステリアの地表の色（昼の反射率・夜の灯り・海の照り返し）。AsteriaSurface.shader の ForwardLit だけが使います。
// 区域と区の稼働は AsteriaLayout.hlsl の規則（C# と同じ）から決めるので、遠景の灯りの位置は近景の建物と一致します。
// 区画の模様（区 L8、街区 L11、敷地 L14）と道路の線は、画素の大きさ footprint(m) で箱フィルターします。
// 区画や線が画素より小さいときは、その平均（確率・覆う割合）へなめらかに置き換わるので、遠景でちらつきません。
#ifndef ASTERIA_SURFACE_SHADING_INCLUDED
#define ASTERIA_SURFACE_SHADING_INCLUDED

#include "Assets/Omni/Demo/Asteria/Shaders/Common/AsteriaLighting.hlsl"
#include "Assets/Omni/Demo/Asteria/Shaders/Common/AsteriaCityPlan.hlsl"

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
    float4 normal;       // xyz = 規則から求めた照明の法線（配置の座標）、w = その重み（0 ならメッシュの法線）
};

AsteriaSurfaceColor AsteriaBlendColor(AsteriaSurfaceColor a, AsteriaSurfaceColor b, float t)
{
    AsteriaSurfaceColor c;
    c.albedo = lerp(a.albedo, b.albedo, t);
    c.emission = lerp(a.emission, b.emission, t);
    c.roughness = lerp(a.roughness, b.roughness, t);
    c.specular = lerp(a.specular, b.specular, t);
    c.normal = lerp(a.normal, b.normal, t);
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
    c.emission = float3(1.0, 0.72, 0.38) * density * AsteriaAwakeActivity(s.activity) * population * lit;
    return c;
}

// 段の壁として見える割合。斜面（傾き tan α、水平の向き h）は、垂直の壁と水平の踏み面を細かく繰り返す段を平均した形とみなし、
// 壁と踏み面を視線へ投影した面積の比で分けます（壁の高さ : 踏み面の奥行き = tan α : 1）。水平な面は踏み面だけ、垂直な面は壁だけ。
float AsteriaFacadeFraction(float3 normal, float3 up, float3 view)
{
    float vertical = dot(normal, up);
    float3 horizontal = normal - up * vertical;
    float slope = length(horizontal) / max(vertical, 1e-3);
    float wall = saturate(dot(view, horizontal / max(length(horizontal), 1e-6))) * slope;
    float tread = saturate(dot(view, up));
    return wall / max(wall + tread, 1e-4);
}

// メガキャニオンの段丘（設計図 S07: 縁から 250 m ごとに段が下がり、段の上は奥行き 400 m の街、最後の段は谷底へつながる）。
// 段の上は都市の地面（峡谷は稼働する名所なので区の稼働によらず灯る）と縁の遊歩道の灯り、段の壁は窓の並ぶ壁面、谷底は暗い舗装と
// 中央の磁気浮上の軌道。建物・導管・橋は近景のメッシュ（AsteriaCanyon）が描きます。
// ・近景の段のメッシュ（s.terrace = 1）: 踏み面と垂直の段の壁は実際の形なので、メッシュの法線で照らし、急な面を段の壁として塗ります。
// ・地形（段の下の角を結ぶ斜面。AsteriaLayout.CanyonTerrainDepth）: 照明の法線は同じ規則の斜面から求め（LOD のパッチの法線の差を出さない）、
//   段は、壁の見える割合 F の帯として塗ります。斜面の 1 段分（深さが段の壁 1 枚分下がる幅）のうち、深い側の F が段の壁、浅い側が踏み面です。
AsteriaSurfaceColor AsteriaCanyonAppearance(AsteriaSurfaceInfo s, float3 d, float footprint)
{
    float run = _AsteriaCanyon.x;
    float stepHeight = _AsteriaCanyon.y;
    float steps = _AsteriaCanyon.z;
    float fromRim = _AsteriaLayout1.w - s.canyonDistance;
    float terraced = 1.0 - smoothstep(steps * run - 24.0, steps * run, fromRim);

    float3 normal;
    float facadeWeight;
    float promenadeAt;
    [branch] if (s.terrace > 0.5)
    {
        normal = s.meshNormal;
        facadeWeight = saturate((0.7 - dot(normal, d)) / 0.4);
        promenadeAt = fromRim + 15.0;
    }
    else
    {
        // 斜面の傾き: 段の下の角を結ぶ斜面、谷底（最後の段から先）は水平（縁で下がる斜面は縁の壁の下で、峡谷の区域の外）
        float slope = fromRim < (steps - 1.0) * run ? stepHeight / run : 0.0;
        // 峡谷がメッシュの間隔（画素の約 _AsteriaCanyonBand.x 倍）に比べて細いと、高さ源と同じく浅くする
        float visible = saturate(2.0 * _AsteriaLayout1.w / (6.0 * _AsteriaCanyonBand.x * footprint));
        normal = normalize(d - slope * visible * s.canyonOutward);
        float wallShare = AsteriaFacadeFraction(normal, d, s.view);
        facadeWeight = AsteriaLineCoverage(fromRim + 0.5 * wallShare * run, run, wallShare * run, footprint) * terraced;
        // 遊歩道は踏み面の帯の、段の壁の帯の手前
        promenadeAt = fromRim + wallShare * run + 15.0;
    }

    s.activity = max(s.activity, 0.85);
    // 夜の灯りは都市の窓と同じ桁に揃えます（窓の灯りの最大は 1.2 で、地表は _AsteriaParams.y（1.5）倍されるので 0.8 が同じ明るさ。
    // 3.0 だった版は、近くの都市より約 4 倍明るく、夜でも昼のような橙の壁になりました）。
    AsteriaSurfaceColor top = AsteriaUrban(s, d, footprint, 0.7, float3(1.05, 1.0, 0.92));
    // 段の外縁の遊歩道（幅 20 m、次の段の壁の手前 15 m）
    float promenade = AsteriaLineCoverage(promenadeAt, run, 20.0, footprint) * terraced;
    top.albedo = lerp(top.albedo, float3(0.50, 0.48, 0.44), promenade);
    top.emission += float3(1.0, 0.78, 0.45) * 0.8 * promenade;

    // 谷底（暗い舗装と中央の軌道）
    AsteriaSurfaceColor floorColor = (AsteriaSurfaceColor)0;
    float track = AsteriaSingleLine(s.canyonDistance, 30.0, footprint);
    floorColor.albedo = lerp(float3(0.10, 0.10, 0.11), float3(0.55, 0.56, 0.58), track);
    floorColor.roughness = 0.6;
    floorColor.emission = float3(1.0, 0.8, 0.5) * (0.1 + 1.0 * track);
    AsteriaSurfaceColor ground = AsteriaBlendColor(floorColor, top, terraced);

    // 段の壁（窓の帯は高さ 6 m ごとに 2.4 m、柱は 10 m ごとに 2 m。窓の区画ごとに 35% が灯る）
    AsteriaSurfaceColor facade = (AsteriaSurfaceColor)0;
    float rows = AsteriaLineCoverage(s.altitude, 6.0, 2.4, footprint);
    float piers = AsteriaLineCoverage(s.canyonAlong, 10.0, 2.0, footprint);
    float glass = rows * (1.0 - piers);
    int2 window = int2(floor(s.canyonAlong / 10.0), floor(s.altitude / 6.0));
    float lit = AsteriaUnit(AsteriaHash4((uint)window.x, (uint)window.y, 0xCA7u, AsteriaSeed())) < 0.35 ? 1.0 : 0.0;
    lit = lerp(0.35, lit, AsteriaResolved(6.0, footprint));
    facade.albedo = lerp(float3(0.22, 0.21, 0.20), float3(0.04, 0.05, 0.06), glass);
    facade.roughness = lerp(0.8, 0.15, glass);
    facade.specular = 0.4 * glass;
    facade.emission = float3(1.0, 0.76, 0.42) * 0.8 * glass * lit;

    AsteriaSurfaceColor c = AsteriaBlendColor(ground, facade, facadeWeight);
    c.normal = float4(normal, 1.0);
    return c;
}

// レイヤードシティ（設計図 S08: 地面・250 m・500 m の 3 層、板の開口（光の井戸）から下の層に光が落ちる）。
// 近景の区画（AsteriaLayeredCity が作った所。_AsteriaLayeredTiles）では、板・柱・建物はメッシュなので、地面を板の下の日陰の街として塗ります。
// 板の上と下の色は、名所の材質の部位と同じ明るさで、都市の地面の模様（集光面など）は使いません（近景のメッシュと食い違うため）。
// それ以外は、最上層の板（上に建物の街）と光の井戸（下の層の金の灯り）の模様を地面に塗ります（遠くでは板の高さ 500 m の視差は小さい）。
// 平面座標は C# の AsteriaLayeredCityModel と同じ心射図法（中心の東・北が軸）、板の規則も同じです。
AsteriaSurfaceColor AsteriaLayeredAppearance(AsteriaSurfaceInfo s, float3 d, float footprint)
{
    float3 c = _AsteriaLayered.xyz;
    float3 e = normalize(cross(float3(0.0, 0.0, 1.0), c));
    float3 n = cross(c, e);
    float2 p = _AsteriaLayout0.x * float2(dot(d, e), dot(d, n)) / max(dot(d, c), 1e-4);
    float pitch = _AsteriaLayeredGrid.x;
    float gap = pitch - _AsteriaLayeredGrid.y;

    int2 tile = (int2)floor(p / _AsteriaLayeredTileInfo.x) + (int)_AsteriaLayeredTileInfo.y;
    int range = 2 * (int)_AsteriaLayeredTileInfo.y;
    float built = (all(tile >= 0) && all(tile < range)) ? _AsteriaLayeredTiles.Load(int3(tile, 0)) : 0.0;

    // 最上層の板（板の間の溝は箱フィルター、井戸は区画が画素より小さいと 1/4 の平均）
    float gaps = 1.0 - (1.0 - AsteriaLineCoverage(p.x - 0.5 * pitch, pitch, gap, footprint)) * (1.0 - AsteriaLineCoverage(p.y - 0.5 * pitch, pitch, gap, footprint));
    int2 g = (int2)round(p / pitch);
    bool wellHere = ((((g.x + g.y + (int)_AsteriaLayeredGrid.z) % 4) + 4) % 4) == 0;
    bool inCity = length(float2(g) * pitch) <= _AsteriaLayered.w - 0.5 * pitch;
    float well = lerp(0.25, wellHere ? 1.0 : 0.0, AsteriaResolved(pitch, footprint));
    float plate = (1.0 - gaps) * (1.0 - well) * (inCity ? 1.0 : 0.0);
    // 板の上: メッシュと同じ明るい床（名所の材質の Light）と、小区画（板の間隔の 1/4）の 30% にある建物の屋上と影。
    // 都市の地面の模様（集光面の濃い青など）は使わない（近景の板のメッシュと色が食い違うため）。
    AsteriaSurfaceColor top = (AsteriaSurfaceColor)0;
    float sub = pitch * 0.25;
    int2 cell = (int2)floor((p + 0.5 * pitch) / sub);
    float building = AsteriaUnit(AsteriaHash4((uint)cell.x, (uint)cell.y, 0x1A7Eu, AsteriaSeed())) < 0.3 ? 1.0 : 0.0;
    building = lerp(0.3, building, AsteriaResolved(sub, footprint));
    top.albedo = lerp(float3(0.62, 0.62, 0.60), float3(0.30, 0.30, 0.31), building);
    top.roughness = 0.6;
    top.emission = float3(1.0, 0.76, 0.42) * 0.6 * building;
    // 板の下の地面（日陰の街。小区画の建物は同じ規則、灯りは板の下面の金の灯りの照り返し）。都市の地面の模様の集光面は板の下には無い
    AsteriaSurfaceColor below = (AsteriaSurfaceColor)0;
    below.albedo = lerp(float3(0.30, 0.29, 0.27), float3(0.16, 0.16, 0.17), building) * 0.6;
    below.roughness = 0.7;
    below.emission = float3(1.0, 0.75, 0.40) * 1.5;
    AsteriaSurfaceColor painted = AsteriaBlendColor(below, top, plate);
    // 近景の区画では、板・柱・建物はメッシュなので、地面は板の下の地面だけ
    return AsteriaBlendColor(painted, below, built);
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

// 中央都市区の都市の計画の遠景（SCALE-1）。AsteriaCity が計画から焼いたラスタ（AsteriaCityPlan.hlsl）を、計画の窓の中で塗ります。
// 窓の縁の 1 km で元の模様へ戻します。近景の区画を作った所は建物・公園・運河がメッシュなので、地面（舗装と地面の灯り）だけにします。
// 夜の灯り: 窓は近景の壁と同じ平均（AsteriaCityWindowAverage）に壁の見える割合を掛け、街路（舗装の地面）と線の灯り（幹線・運河の岸・
// 回廊の縁・駅前広場）は近景でも遠景でもこの地面が描きます（公園・広場・運河のメッシュは同じ線の灯りを読む）。
// 地面近くの暗さ: 舗装は周り（80 m）の建物が高いほど暗く、壁は近景の壁の UV2 と同じ式の高さ方向の平均。

// 近景のメッシュと同じ材質の明るさ（AsteriaStructurePass.hlsl の名所の部位: 屋根と広場は Light、壁面は Structure、公園、運河）
static const float3 AsteriaCityPaving = float3(0.40, 0.39, 0.37);
static const float3 AsteriaCityRoof = float3(0.62, 0.62, 0.60);
static const float3 AsteriaCityFacade = float3(0.52, 0.53, 0.55);
static const float3 AsteriaCityPark = float3(0.20, 0.27, 0.23);
static const float3 AsteriaCityWater = float3(0.025, 0.05, 0.09);

// 計画のラスタの値（窓の詳しいラスタと窓の外の粗い計画で同じ層）から、地表の色を求めます。far は 1 なら建物の壁も描く（近景のメッシュがある所は 0）。
AsteriaSurfaceColor AsteriaCityShade(AsteriaSurfaceInfo s, float3 d, float4 plan, float4 cityLights, float aroundHeight, float aroundLit, float far)
{
    // 建物の壁が見える割合: 視線の天頂角 θ から見ると、高さ h の壁は足元から h tanθ 先までの屋根と地面を隠すので、
    // 建物の間隔（約 40 m）との比から 1 − exp(−h tanθ / 40)（真上から 0、斜めほど・高いほど 1）。h は画素の平均の高さ。
    float height = plan.a * ASTERIA_CITY_HEIGHT_SCALE;
    float cosView = max(abs(dot(s.view, d)), 0.05);
    float tanView = sqrt(saturate(1.0 - cosView * cosView)) / cosView;
    float facade = 1.0 - exp(-height * tanView / 40.0);
    // 壁の明るさ: 見えている壁はカメラの側を向くので、その向きと主星の水平の向きから直射を求めます。照明は地面の法線（直射 sin e）で
    // 掛かるので、壁の直射（主星の水平成分との内積）との比で下地を変え、日陰の壁は空の光だけ（地面の約 1/4）とします。
    // 一定の 0.55 倍の版は、主星の側を向いて見ると（見える壁が日陰）、近景の建物より明るく浮きました。
    float3 sunLayout = AsteriaBodyToLayout(normalize(_AsteriaSunDirection.xyz));
    float sinSun = max(dot(sunLayout, d), 0.05);
    float3 sunFlat = sunLayout - dot(sunLayout, d) * d;
    float3 viewFlat = s.view - dot(s.view, d) * d;
    float wallSun = saturate(dot(viewFlat / max(length(viewFlat), 1e-4), sunFlat)) / sinSun;
    // 壁の地面近くの暗さの平均（近景: 1 − 0.65 s e^(−y/14)、路地の狭さ s の平均 0.55 を高さ h で平均）と、舗装の暗さ（周りが高いほど）
    float wallHeight = max(height, 1.0);
    float wallOcclusion = 1.0 - 0.65 * 0.55 * (14.0 / wallHeight) * (1.0 - exp(-wallHeight / 14.0));
    float3 paving = AsteriaCityPaving * (1.0 - 0.35 * (1.0 - exp(-aroundHeight / 30.0)));
    float3 albedo = lerp(paving, AsteriaCityRoof, plan.r);
    albedo = lerp(albedo, AsteriaCityFacade * clamp(0.25 + wallSun, 0.25, 1.5) * wallOcclusion, facade);
    albedo = lerp(albedo, AsteriaCityPark, plan.g);
    albedo = lerp(albedo, AsteriaCityWater, plan.b);
    AsteriaSurfaceColor city = (AsteriaSurfaceColor)0;
    city.albedo = lerp(paving, albedo, far);
    city.roughness = lerp(0.7, 0.08, plan.b * far);
    city.specular = 0.9 * plan.b * far;
    // 夜の窓の灯り（遠景だけ。近景は壁のメッシュ）: 近景の壁と同じ平均に、壁の見える割合と灯りの点いた地区の割合を掛けます。
    // 地表の灯りは AsteriaShadeSurface で _AsteriaParams.y 倍されるので、構造物の窓（倍率なし）と揃えるために割っておきます。
    float litShare = AsteriaAwakeActivity(saturate(cityLights.r * ASTERIA_CITY_HEIGHT_SCALE / max(height, 1e-3)));
    float3 windows = AsteriaCityWindowAverage(cityLights.b) * _AsteriaLandmarkGlow.y * facade * litShare / max(_AsteriaParams.y, 1e-3);
    // 街路の灯り（舗装の地面。灯りの点いた市街だけ）と線の灯り
    float pavingShare = saturate(1.0 - plan.r - plan.g - plan.b);
    float awakeLit = lerp(aroundLit, aroundHeight, AsteriaAwakeLevel * saturate(_AsteriaCityAwake.x));
    float3 street = AsteriaStreetLightColor * AsteriaStreetLight * pavingShare * (1.0 - exp(-awakeLit / 15.0));
    city.emission = windows * far + street + AsteriaCityGroundLights(cityLights);
    return city;
}

// 窓の外は粗い計画（中央都市区の全体）、窓の中は詳しいラスタ（窓の縁の 1 km でなめらかにつなぐ）。どちらもできていなければ元の模様のまま。
AsteriaSurfaceColor AsteriaCityPlanOverlay(AsteriaSurfaceInfo s, float3 d, AsteriaSurfaceColor old)
{
    AsteriaSurfaceColor result = old;
    float2 regionUv;
    if (AsteriaCityRegionCoordinates(d, regionUv))
    {
        // 分岐の中なので、勾配は明示します（異方性のフィルターに使う）
        float2 dx = ddx(regionUv), dy = ddy(regionUv);
        float4 plan = SAMPLE_TEXTURE2D_GRAD(_AsteriaCityRegionPlan, sampler_AsteriaCityRegionPlan, regionUv, dx, dy);
        float4 cityLights = SAMPLE_TEXTURE2D_GRAD(_AsteriaCityRegionLights, sampler_AsteriaCityRegionLights, regionUv, dx, dy);
        float2 texels = _AsteriaCityRegionRect.zw / ASTERIA_CITY_REGION_CELL;
        float aroundLod = max(log2(max(max(length(dx * texels), length(dy * texels)), 1e-4)), 1.0);
        float aroundHeight = SAMPLE_TEXTURE2D_LOD(_AsteriaCityRegionPlan, sampler_AsteriaCityRegionPlan, regionUv, aroundLod).a * ASTERIA_CITY_HEIGHT_SCALE;
        float aroundLit = SAMPLE_TEXTURE2D_LOD(_AsteriaCityRegionLights, sampler_AsteriaCityRegionLights, regionUv, aroundLod).r * ASTERIA_CITY_HEIGHT_SCALE;
        result = AsteriaCityShade(s, d, plan, cityLights, aroundHeight, aroundLit, 1.0);
    }
    float2 p, uv;
    float weight;
    if (AsteriaCityPlanCoordinates(d, p, uv, weight))
    {
        float2 dx = ddx(uv), dy = ddy(uv);
        float4 plan = SAMPLE_TEXTURE2D_GRAD(_AsteriaCityPlan, sampler_AsteriaCityPlan, uv, dx, dy);
        float4 cityLights = SAMPLE_TEXTURE2D_GRAD(_AsteriaCityLights, sampler_AsteriaCityLights, uv, dx, dy);
        float aroundLod = AsteriaCityAroundLod(dx, dy);
        float aroundHeight = SAMPLE_TEXTURE2D_LOD(_AsteriaCityPlan, sampler_AsteriaCityPlan, uv, aroundLod).a * ASTERIA_CITY_HEIGHT_SCALE;
        float aroundLit = SAMPLE_TEXTURE2D_LOD(_AsteriaCityLights, sampler_AsteriaCityLights, uv, aroundLod).r * ASTERIA_CITY_HEIGHT_SCALE;
        float far = 1.0 - AsteriaCityTileBuilt(p);
        result = AsteriaBlendColor(result, AsteriaCityShade(s, d, plan, cityLights, aroundHeight, aroundLit, far), weight);
    }
    return result;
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
            c = AsteriaCityPlanOverlay(s, d, AsteriaUrban(s, d, footprint, 1.6, float3(1.35, 1.27, 1.12)));
            break;
        case ASTERIA_ZONE_PLAZA:
        {
            // 広場の舗装（明るい石の大きな目地）。同心の壁と大通りは名所のメッシュ（AsteriaLandmarks）が描きます。
            float seams = AsteriaGridLines(s.ab, 14u, 20.0, footprint);
            c.albedo = float3(0.62, 0.58, 0.50) * (1.0 - 0.25 * seams);
            c.roughness = 0.5;
            c.emission = float3(1.0, 0.8, 0.5) * 0.25;
            break;
        }
        case ASTERIA_ZONE_CANYON:
            c = AsteriaCanyonAppearance(s, d, footprint);
            break;
        case ASTERIA_ZONE_LAYERED:
            c = AsteriaLayeredAppearance(s, d, footprint);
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

// 主星の光での陰影（AsteriaLighting.hlsl）。normalWS は物理の法線（天体座標）、viewWS は画素からカメラへの方向、up は天体の中心から外向き、
// atmosphere は空の光の倍率（惑星 1、大気の無い衛星 0）、planet は惑星の中心からの位置（m。直射の大気の透過率と天空照度に使う）。
float3 AsteriaShadeSurface(AsteriaSurfaceColor c, float3 normalWS, float3 viewWS, float3 up, float atmosphere, float3 planet)
{
    float3 l = normalize(_AsteriaSunDirection.xyz);
    float ndl = saturate(dot(normalWS, l));
    float3 sun = AsteriaSunIrradiance(planet, l);
    float3 color = c.albedo * sun * ndl;
    if (c.specular > 0)
    {
        float3 h = normalize(l + viewWS);
        float power = 2.0 / max(c.roughness * c.roughness, 1e-3);
        float spec = pow(saturate(dot(normalWS, h)), power) * (power + 2.0) / 8.0;
        float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(normalWS, viewWS)), 5.0);
        color += sun * spec * fresnel * c.specular * ndl;
        // 空の映り込み（海・運河・集光面。環境の近似、Schlick の Fresnel）
        color += c.specular * fresnel * AsteriaSkyReflection(reflect(-viewWS, normalWS), up, l, planet) * atmosphere;
    }
    color += c.albedo * AsteriaAmbientIrradiance(normalWS, up, l, planet, sun, atmosphere);
    // 灯りは夜側と夕方だけ（主星が地平線の 7° 上から点き始める）
    color += c.emission * _AsteriaParams.y * AsteriaLightsOn(up, l);
    return color * _AsteriaSunColor.a;
}

#endif
