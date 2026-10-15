// アステリアの惑星配置の規則（HLSL 版）。C# の Omni.Asteria.AsteriaLayout と、基準実装 仕様/Asteria/blender/asteria_layout.py と同じ式です。
// 海と結晶地帯は、C# が L7 の格子点で評価した fBm（_AsteriaCoastGrid、6 面 × (n+1)²、RG = 大陸・結晶）を整数座標で読み、
// 区画を対角線で分けた三角形ごとに線形に補間します（岸は任意の向きの直線をつないだ折れ線。画素ごとに大陸の fBm を計算しない）。
// 区（L8）の稼働は、C# が焼いた _AsteriaDistricts（6 面 × 256²、R8、ミップマップ付き）を区の中心で補間して引きます。
// 赤道帯・子午線・極の中枢・中央都市区・峡谷・海上のリングは、global の値から解析的に判定します。
// 値は AsteriaShading（C#）が Shader の global として書きます（BRG は材質を一度しか写さないため、材質の値にしない）。
#ifndef ASTERIA_LAYOUT_INCLUDED
#define ASTERIA_LAYOUT_INCLUDED

#define ASTERIA_ZONE_SEA 0
#define ASTERIA_ZONE_LAND 1
#define ASTERIA_ZONE_BELT 2
#define ASTERIA_ZONE_MERIDIAN 3
#define ASTERIA_ZONE_HUB 4
#define ASTERIA_ZONE_CENTRAL 5
#define ASTERIA_ZONE_CANYON 6
#define ASTERIA_ZONE_CRYSTAL 7
#define ASTERIA_ZONE_LAYERED 8
#define ASTERIA_ZONE_OCEAN_RING 9
#define ASTERIA_ZONE_PLAZA 10

#define ASTERIA_MAX_FEATURES 4

Texture2DArray<float2> _AsteriaCoastGrid;
TEXTURE2D_ARRAY(_AsteriaDistricts);
SAMPLER(sampler_AsteriaDistricts);
// x = 半径(m)、y = 種の下位 16bit、z = 種の上位 16bit、w = L7 の区画の数 n（格子点は n+1）
float4 _AsteriaLayout0;
// x = 稼働する区の割合、y = 中央都市区の半径(m)、z = 広場の半径(m)、w = 峡谷の半幅(m)
float4 _AsteriaLayout1;
// x = 赤道帯の半幅(rad)、y = 子午線の半幅(m)、z = 北極の中枢の半径(m)、w = 南極の節点の半径(m)
float4 _AsteriaLayout2;
// x = 海のしきい値、y = 結晶のしきい値、z = 海岸の格子の区画の 1 辺(m)、w = 未使用
float4 _AsteriaLayout3;
// x = 結晶の円の数、y = 海上のリングの数、z = 峡谷の弧の数、w = 海上のリングの断面の半幅(m)
float4 _AsteriaLayoutCounts;
float4 _AsteriaSpire;          // xyz = 配置の座標の単位方向、w = 未使用
float4 _AsteriaLayered;        // xyz、w = 半径(m)
float4 _AsteriaArtificialSea;  // xyz、w = 半径(m)
float4 _AsteriaCrystals[ASTERIA_MAX_FEATURES];
float4 _AsteriaOceanRings[ASTERIA_MAX_FEATURES];
// 峡谷の弧（xyz = 始点・終点の単位方向、A.w = 始点までの経路の長さ m、B.w = 未使用）
float4 _AsteriaCanyonA[ASTERIA_MAX_FEATURES];
float4 _AsteriaCanyonB[ASTERIA_MAX_FEATURES];
// 峡谷の段丘（設計図 S07）: x = 段の奥行き(m)、y = 段の高さ(m)、z = 段の数、w = 未使用
float4 _AsteriaCanyon;
// x = 地表 LOD のメッシュの間隔のおよその画素数、y = 未使用、z = 峡谷の回廊（造成された陸）の縁から外への幅(m)、w = 未使用
float4 _AsteriaCanyonBand;
// レイヤードシティ（設計図 S08）: x = 板の間隔(m)、y = 板の大きさ(m)、z = 最上層の番号、w = 未使用
float4 _AsteriaLayeredGrid;
// 近景の区画を作ったか（区画ごとに 1 画素、AsteriaLayeredCity）。x = 区画の 1 辺(m)、y = 中心から端までの区画の数
Texture2D<float> _AsteriaLayeredTiles;
float4 _AsteriaLayeredTileInfo;

uint AsteriaPcg(uint v)
{
    v = v * 747796405u + 2891336453u;
    uint w = ((v >> ((v >> 28u) + 4u)) ^ v) * 277803737u;
    return (w >> 22u) ^ w;
}

uint AsteriaHash4(uint a, uint b, uint c, uint d)
{
    return AsteriaPcg(a ^ AsteriaPcg(b ^ AsteriaPcg(c ^ AsteriaPcg(d))));
}

float AsteriaUnit(uint h)
{
    return (float)(h >> 8u) * (1.0 / 16777216.0);
}

uint AsteriaSeed()
{
    return ((uint)_AsteriaLayout0.z << 16u) | (uint)_AsteriaLayout0.y;
}

// 3 次元の値ノイズ [0,1)（C# の AsteriaNoise.Value と同じ式。負の格子座標は 2 の補数で uint にする）。
float AsteriaValueNoise(float3 p, uint seed)
{
    float3 fl = floor(p);
    int3 i = (int3)fl;
    float3 f = p - fl;
    float3 w = f * f * (3.0 - 2.0 * f);
    float total = 0.0;
    [unroll] for (int dz = 0; dz < 2; dz++)
    {
        [unroll] for (int dy = 0; dy < 2; dy++)
        {
            [unroll] for (int dx = 0; dx < 2; dx++)
            {
                uint h = AsteriaHash4((uint)(i.x + dx), (uint)(i.y + dy), (uint)(i.z + dz), seed);
                float k = (dx == 1 ? w.x : 1.0 - w.x) * (dy == 1 ? w.y : 1.0 - w.y) * (dz == 1 ? w.z : 1.0 - w.z);
                total += AsteriaUnit(h) * k;
            }
        }
    }
    return total;
}

// 単位方向の fBm（振幅は半分ずつ、周波数は 2 倍ずつ、オクターブごとに 17 ずらす）。C# の AsteriaNoise.Fbm と同じ式。
float AsteriaFbm(float3 d, float frequency, int octaves, uint seed)
{
    float total = 0.0, amplitude = 0.5, norm = 0.0;
    for (int o = 0; o < octaves; o++)
    {
        float f = frequency * (float)(1u << (uint)o);
        total += amplitude * AsteriaValueNoise(d * f + 17.0 * (float)o, seed + 1013u * (uint)o);
        norm += amplitude;
        amplitude *= 0.5;
    }
    return total / norm;
}

// 天体座標（+X 東経90°、+Y 経度0°、+Z 北極）→ 配置の座標（+X 経度0°、+Y 東経90°、+Z 北極）。C# の AsteriaFrames と同じ。
float3 AsteriaBodyToLayout(float3 body)
{
    return float3(body.y, body.x, body.z);
}

// 単位方向 → 面（0..5）と等角の面内座標 [-1,1]。C# の AsteriaCube.Face と同じ。
void AsteriaCubeFace(float3 d, out uint face, out float2 ab)
{
    float3 m = abs(d);
    float2 uv;
    if (m.x >= m.y && m.x >= m.z)
    {
        if (d.x > 0) { face = 0; uv = float2(d.y, d.z) / m.x; }
        else { face = 1; uv = float2(-d.y, d.z) / m.x; }
    }
    else if (m.y >= m.z)
    {
        if (d.y > 0) { face = 2; uv = float2(-d.x, d.z) / m.y; }
        else { face = 3; uv = float2(d.x, d.z) / m.y; }
    }
    else
    {
        if (d.z > 0) { face = 4; uv = float2(d.y, -d.x) / m.z; }
        else { face = 5; uv = float2(d.y, d.x) / m.z; }
    }
    ab = atan(uv) * (4.0 / PI);
}

// 階層 level の区画の番号と区画の中の位置 [0,1]。
void AsteriaCell(float2 ab, uint level, out uint2 cell, out float2 f)
{
    float n = (float)(1u << level);
    float2 p = (ab + 1.0) * 0.5 * n;
    cell = (uint2)clamp(floor(p), 0.0, n - 1.0);
    f = p - (float2)cell;
}

// 2 つの単位方向の間の中心角。acos(a·b) は float では 1 の近くの刻み（6e-8）のため、角 θ の刻みが 6e-8 / sin θ になり
// （惑星の上で 2.3 km より近い距離は 0 か 2.3 km、10 km 先で約 270 m 刻み）、峡谷の端の丸みの谷底が網目になりました。
// atan2(|a × b|, a·b) はどの角でも約 1e-7 rad（1 m 未満）の誤差に収まります。
float AsteriaAngle(float3 a, float3 b)
{
    return atan2(length(cross(a, b)), dot(a, b));
}

// 大円の弧（a→b）までの中心角。C# の AngleToArc と同じ。along は弧に沿った始点からの中心角（弧の外は端に寄せる）、
// outward は d での、弧から離れる向き（地表の接線、単位）。
float AsteriaAngleToArc(float3 d, float3 a, float3 b, out float along, out float3 outward)
{
    float3 n = normalize(cross(a, b));
    float s = dot(d, n);
    float off = abs(asin(clamp(s, -1.0, 1.0)));
    float3 foot = normalize(d - s * n);
    bool inside = dot(cross(a, foot), n) >= 0 && dot(cross(foot, b), n) >= 0;
    along = atan2(dot(cross(a, foot), n), dot(a, foot));
    if (inside)
    {
        outward = normalize((s >= 0 ? 1.0 : -1.0) * (n - s * d) + 1e-9);
        return off;
    }
    float toA = AsteriaAngle(d, a), toB = AsteriaAngle(d, b);
    float3 end = toA < toB ? a : b;
    along = toA < toB ? 0.0 : AsteriaAngle(a, b);
    outward = normalize(-(end - dot(end, d) * d) + 1e-9);
    return min(toA, toB);
}

float AsteriaAngleToArc(float3 d, float3 a, float3 b)
{
    float along;
    float3 outward;
    return AsteriaAngleToArc(d, a, b, along, outward);
}

// 海岸と結晶の格子の三角形補間（C# の AsteriaLayout.TriangleField と同じ式）。
// 戻り値の xy = 大陸と結晶の値、gradient の xy = 大陸の勾配、zw = 結晶の勾配（区画の単位あたり）。
float2 AsteriaCoastField(uint face, float2 ab, out float4 gradient)
{
    uint level = (uint)round(log2(_AsteriaLayout0.w));
    uint2 cell; float2 f;
    AsteriaCell(ab, level, cell, f);
    int3 base = int3((int)cell.x, (int)cell.y, (int)face);
    float2 v00 = _AsteriaCoastGrid.Load(int4(base, 0));
    float2 v10 = _AsteriaCoastGrid.Load(int4(base + int3(1, 0, 0), 0));
    float2 v01 = _AsteriaCoastGrid.Load(int4(base + int3(0, 1, 0), 0));
    float2 v11 = _AsteriaCoastGrid.Load(int4(base + int3(1, 1, 0), 0));
    if (f.x + f.y <= 1.0)
    {
        float2 gx = v10 - v00, gy = v01 - v00;
        gradient = float4(gx.x, gy.x, gx.y, gy.y);
        return v00 + f.x * gx + f.y * gy;
    }
    float2 hx = v11 - v01, hy = v11 - v10;
    gradient = float4(hx.x, hy.x, hx.y, hy.y);
    return v11 + (1.0 - f.x) * (v01 - v11) + (1.0 - f.y) * (v10 - v11);
}

// 値としきい値の差を勾配で割った符号付きの距離（m）。C# の AsteriaLayout.SignedDistance と同じ。
float AsteriaFieldDistance(float value, float threshold, float2 gradient)
{
    float g = length(gradient) / _AsteriaLayout3.z;
    return g > 1e-12 ? (value - threshold) / g : (value >= threshold ? 1e9 : -1e9);
}

// 区（L8）の稼働（0..1）。C# の AsteriaLayout.BakeDistrictActivity の値を、区の中心を texel の中心として双線形で補間します。
// 区が画素の 4 倍より小さくなると、ミップマップの平均（その範囲で稼働する区の割合）を引くので、遠景でちらつきません。
float AsteriaDistrictActivity(uint face, float2 ab, float footprint)
{
    float districtSize = _AsteriaLayout0.x * (PI * 0.5) / 256.0;
    float lod = max(0.0, log2(max(footprint * 4.0 / districtSize, 1e-6)));
    float2 uv = saturate((ab + 1.0) * 0.5);
    return SAMPLE_TEXTURE2D_ARRAY_LOD(_AsteriaDistricts, sampler_AsteriaDistricts, uv, face, lod).r;
}

// 地表の情報（区域、陸らしさ、区の稼働など）。
struct AsteriaSurfaceInfo
{
    int zone;
    float landness;        // 0 海 .. 1 陸（岸は blend の幅でなめらか）
    float coastDistance;   // 岸までの符号付きの距離 m（陸が正。人工の海の縁も含む）
    float crystal;         // 結晶地帯らしさ 0..1（陸のときだけ使う）
    float activity;        // 区の稼働 0..1（区の間と遠景は補間・平均）
    float tone;            // 区の明るさのゆらぎ [0,1)
    float latitude;        // ラジアン
    float meridianDistance;// m（子午線の半球でなければ大きな値）
    float spireDistance;   // m
    float canyonDistance;  // m
    float canyonAlong;     // 峡谷の経路に沿った始点からの長さ m（最も近い弧で測る）
    float altitude;        // 基準半径からの高さ m（カメラの近くで精密。AsteriaSurfacePass が書く）
    float3 canyonOutward;  // 峡谷の中心線から離れる向き（配置の座標の地表の接線、単位）
    float3 view;           // 画素からカメラへの単位方向（配置の座標。AsteriaSurfacePass が書く）
    float3 meshNormal;     // メッシュの法線（配置の座標。AsteriaSurfacePass が書く）
    float terrace;         // 1 なら峡谷の近景の段のメッシュ（材質の _AsteriaBody.y。AsteriaSurfacePass が書く）
    float hubDistance;     // 北極からの距離 m
    uint face;
    float2 ab;
};

// 配置の座標の単位方向 d と、画素の大きさ footprint(m) から地表の情報を求めます。
AsteriaSurfaceInfo AsteriaClassify(float3 d, float footprint)
{
    AsteriaSurfaceInfo s = (AsteriaSurfaceInfo)0;
    float radius = _AsteriaLayout0.x;
    AsteriaCubeFace(d, s.face, s.ab);
    float blend = max(2.0 * footprint, 500.0);
    float4 gradient;
    float2 field = AsteriaCoastField(s.face, s.ab, gradient);
    float coast = AsteriaFieldDistance(field.x, _AsteriaLayout3.x, gradient.xy);
    float seaEdge = AsteriaAngle(d, _AsteriaArtificialSea.xyz) * radius - _AsteriaArtificialSea.w;
    s.canyonDistance = 1e9;
    for (int a = 0; a < (int)_AsteriaLayoutCounts.z; a++)
    {
        float along;
        float3 outward;
        float arc = AsteriaAngleToArc(d, _AsteriaCanyonA[a].xyz, _AsteriaCanyonB[a].xyz, along, outward) * radius;
        if (arc < s.canyonDistance)
        {
            s.canyonDistance = arc;
            s.canyonAlong = _AsteriaCanyonA[a].w + along * radius;
            s.canyonOutward = outward;
        }
    }
    // 峡谷の回廊は造成された陸で、結晶地帯でもない（C# の AsteriaLayout.CanyonCorridorSignedDistance）
    float corridor = _AsteriaLayout1.w + _AsteriaCanyonBand.z - s.canyonDistance;
    s.coastDistance = max(min(coast, seaEdge), corridor);
    float corridorLand = smoothstep(-blend, blend, corridor);
    s.landness = smoothstep(-blend, blend, s.coastDistance);
    s.crystal = smoothstep(-blend, blend, AsteriaFieldDistance(field.y, _AsteriaLayout3.y, gradient.zw));
    for (int i = 0; i < (int)_AsteriaLayoutCounts.x; i++)
    {
        s.crystal = max(s.crystal, smoothstep(-blend, blend, _AsteriaCrystals[i].w - AsteriaAngle(d, _AsteriaCrystals[i].xyz) * radius));
    }
    s.crystal = min(s.crystal, 1.0 - corridorLand);
    s.zone = s.landness < 0.5 ? ASTERIA_ZONE_SEA : (s.crystal >= 0.5 ? ASTERIA_ZONE_CRYSTAL : ASTERIA_ZONE_LAND);

    s.latitude = asin(clamp(d.z, -1.0, 1.0));
    if (abs(s.latitude) < _AsteriaLayout2.x) { s.zone = ASTERIA_ZONE_BELT; }
    // 子午線（経度 0° の大円の、経度 0° 側の半分）。配置の座標では経度 0° の面の法線は +Y。
    s.meridianDistance = d.x > 0 ? abs(asin(clamp(d.y, -1.0, 1.0))) * radius : 1e9;
    if (s.meridianDistance < _AsteriaLayout2.y) { s.zone = ASTERIA_ZONE_MERIDIAN; }
    s.hubDistance = (PI * 0.5 - s.latitude) * radius;
    if (s.hubDistance < _AsteriaLayout2.z || (PI * 0.5 + s.latitude) * radius < _AsteriaLayout2.w) { s.zone = ASTERIA_ZONE_HUB; }
    s.spireDistance = AsteriaAngle(d, _AsteriaSpire.xyz) * radius;
    if (s.spireDistance < _AsteriaLayout1.y) { s.zone = ASTERIA_ZONE_CENTRAL; }
    if (s.spireDistance < _AsteriaLayout1.z) { s.zone = ASTERIA_ZONE_PLAZA; }
    if (AsteriaAngle(d, _AsteriaLayered.xyz) * radius < _AsteriaLayered.w) { s.zone = ASTERIA_ZONE_LAYERED; }
    if (s.canyonDistance < _AsteriaLayout1.w) { s.zone = ASTERIA_ZONE_CANYON; }
    for (int r = 0; r < (int)_AsteriaLayoutCounts.y; r++)
    {
        float dr = AsteriaAngle(d, _AsteriaOceanRings[r].xyz) * radius;
        if (abs(dr - _AsteriaOceanRings[r].w) < _AsteriaLayoutCounts.w) { s.zone = ASTERIA_ZONE_OCEAN_RING; }
    }

    uint2 cell8; float2 f8;
    AsteriaCell(s.ab, 8u, cell8, f8);
    uint seed = AsteriaSeed();
    s.activity = AsteriaDistrictActivity(s.face, s.ab, footprint);
    s.tone = AsteriaUnit(AsteriaHash4(s.face, cell8.x, cell8.y, seed ^ 0x70Eu));
    return s;
}

#endif
