// アステリアの空（手続き生成、画像なし）。AsteriaSky.shader（スカイボックス）が使います。
// アステリア系はアンドロメダ銀河（M31）の円盤の中にあるので、内側から見た M31 の円盤の帯が空を横切り、
// 帯から離れた方向に、故郷の天の川が小さな渦巻き（直径 約2°）として見えます。主星は視直径 0.27° の円盤です（K2V、0.75 太陽半径、1.48 AU）。
// 星は方向の 3 次元格子のセルごとに 1 個まで置き、画素の角度の大きさで描きます（解像度に合わせて鋭く見える）。
// CosmicScale の CosmicSkyFunctions.hlsl と同じ考え方の、Asteria 用の書き直しです（デモどうしはコードを共有しない）。
// 超大質量ブラックホール（影・光子リング・重力レンズ・降着円盤）は Common/AsteriaBlackHole.hlsl。慣性の空（黄道の上）に固定で、空の回転で星空と一緒に回ります。
// ブラックホールの方向の周りでは、背景（星・アンドロメダの帯・故郷の天の川）を重力レンズでずらし、影の内側と円盤の裏では背景を隠します。主星の円盤は前景なのでずらしません。
#ifndef ASTERIA_SKY_INCLUDED
#define ASTERIA_SKY_INCLUDED

#include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaBlackHole.hlsl"

// 天体座標 → 空の慣性座標（自転の回転 Rz(θ)。AsteriaShading が主星の直下点の経度（時刻）から毎フレーム書く。C# AsteriaCelestial.SkyRotation）
float4x4 _AsteriaSkyRotation;

uint AsteriaSkyPcg(uint v)
{
    v = v * 747796405u + 2891336453u;
    uint w = ((v >> ((v >> 28u) + 4u)) ^ v) * 277803737u;
    return (w >> 22u) ^ w;
}

float3 AsteriaSkyHash3(int3 c)
{
    uint h = AsteriaSkyPcg((uint)c.x ^ AsteriaSkyPcg((uint)c.y ^ AsteriaSkyPcg((uint)c.z)));
    uint h2 = AsteriaSkyPcg(h ^ 0x9E3779B9u);
    uint h3 = AsteriaSkyPcg(h2 ^ 0x85EBCA6Bu);
    return float3(h >> 8, h2 >> 8, h3 >> 8) * (1.0 / 16777216.0);
}

// 値ノイズ（空の雲と暗黒帯用、[0,1)）。
float AsteriaSkyNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    int3 c = (int3)i;
    float n000 = AsteriaSkyHash3(c).x, n100 = AsteriaSkyHash3(c + int3(1, 0, 0)).x;
    float n010 = AsteriaSkyHash3(c + int3(0, 1, 0)).x, n110 = AsteriaSkyHash3(c + int3(1, 1, 0)).x;
    float n001 = AsteriaSkyHash3(c + int3(0, 0, 1)).x, n101 = AsteriaSkyHash3(c + int3(1, 0, 1)).x;
    float n011 = AsteriaSkyHash3(c + int3(0, 1, 1)).x, n111 = AsteriaSkyHash3(c + int3(1, 1, 1)).x;
    return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y), lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
}

// fBm。画素の角度より細かいオクターブは平均（0.5）に置き換えます（ちらつかない）。
float AsteriaSkyFbm(float3 p, int octaves, float pixelScale)
{
    float total = 0.0, amplitude = 0.5, norm = 0.0, frequency = 1.0;
    for (int o = 0; o < octaves; o++)
    {
        float visible = saturate(1.5 - pixelScale * frequency * 2.0);
        total += amplitude * lerp(0.5, AsteriaSkyNoise(p * frequency + 17.0 * o), visible);
        norm += amplitude;
        amplitude *= 0.5;
        frequency *= 2.0;
    }
    return total / norm;
}

// 黒体の色（おおよそ、最大成分 1）。
float3 AsteriaSkyBlackbody(float t)
{
    float x = saturate((t - 3000.0) / 9000.0);
    return normalize(float3(1.0, lerp(0.55, 0.92, sqrt(x)), lerp(0.25, 1.15, x))) * 1.6;
}

// 1 層分の星。density はセルの細かさ（方向 1 あたり）、probability はセルに星がある確率。
float3 AsteriaStarLayer(float3 d, float density, float probability, float pixelAngle, int layer)
{
    float3 p = d * density;
    int3 cell = (int3)floor(p);
    float3 h = AsteriaSkyHash3(cell + int3(layer * 131, 7, 3));
    if (h.x > probability) { return 0; }
    float3 h2 = AsteriaSkyHash3(cell + int3(19, layer * 37, 101));
    float3 star = normalize((float3(cell) + 0.5 + (h2 - 0.5) * 0.4) / density);
    float distance = length(d - star);
    float size = max(pixelAngle * 0.75, 1e-6);
    float core = exp(-distance * distance / (size * size));
    float magnitude = pow(h.y, 10.0) * 4.0 + 0.04;
    return AsteriaSkyBlackbody(lerp(3200.0, 11000.0, h.z * h.z)) * core * magnitude;
}

// アンドロメダの円盤の帯（内側から見た M31）。中心（バルジ）の方向が明るく、暗黒帯が横切ります。
float3 AsteriaAndromedaBand(float3 d, float pixelAngle)
{
    float3 north = normalize(float3(0.30, -0.42, 0.86));
    float3 center = normalize(float3(0.62, 0.70, 0.12));
    center = normalize(center - north * dot(center, north));
    float latitude = dot(d, north);
    float band = exp(-pow(latitude / 0.14, 2.0));
    float bulge = exp(-pow(acos(clamp(dot(d, center), -1.0, 1.0)) / 0.45, 2.0)) * exp(-pow(latitude / 0.25, 2.0));
    float clouds = 0.45 + 0.55 * AsteriaSkyFbm(d * 7.0, 5, pixelAngle * 7.0);
    float dust = smoothstep(0.45, 0.75, AsteriaSkyFbm(d * 13.0 + 5.0, 4, pixelAngle * 13.0));
    float dustLane = exp(-pow((latitude + 0.01) / 0.03, 2.0));
    float3 c = float3(0.060, 0.050, 0.042) * band * clouds + float3(0.10, 0.075, 0.05) * bulge;
    return c * (1.0 - 0.75 * max(dust * band, dustLane * 0.8));
}

// 故郷の天の川（直径 約2°の渦巻き。2 本の腕と黄色いバルジ）。
float3 AsteriaHomeGalaxy(float3 d, float pixelAngle)
{
    float3 axis = normalize(float3(-0.55, 0.35, -0.76));   // 視線方向（空の中の位置）
    float3 tiltNormal = normalize(float3(0.2, 0.9, 0.38)); // 円盤の法線（斜めに見える）
    float3 offset = d - axis * dot(d, axis);
    if (dot(d, axis) < 0.999) { return 0; }
    float3 u = normalize(cross(tiltNormal, axis));
    float3 v = cross(axis, u);
    float2 q = float2(dot(offset, u), dot(offset, v)) / 0.018;  // 半径 約1°で 1
    q.y /= 0.55;                                                // 傾き
    float r = length(q);
    float theta = atan2(q.y, q.x);
    float arms = 0.5 + 0.5 * cos(2.0 * (theta - 2.6 * log(max(r, 0.05))));
    float disk = exp(-r * 2.2) * (0.35 + 0.65 * arms * smoothstep(0.1, 0.4, r));
    float core = exp(-r * r / 0.02);
    float3 c = float3(0.55, 0.62, 0.85) * disk * 0.05 + float3(1.0, 0.85, 0.6) * core * 0.12;
    // 画素より小さい細部は平均へ（遠くを広角で見たときにちらつかない）
    return c * saturate(0.018 / max(pixelAngle * 4.0, 1e-6));
}

// 主星（視直径 0.27°（角半径 0.00236 rad）、周縁減光、光芒）。sunDirection は天体座標の単位ベクトル。
float3 AsteriaSunDisc(float3 d, float3 sunDirection, float3 sunColor, float pixelAngle)
{
    float angle = acos(clamp(dot(d, sunDirection), -1.0, 1.0));
    float radius = 0.00236;
    float edge = max(pixelAngle, 1e-5);
    float disc = 1.0 - smoothstep(radius - edge, radius + edge, angle);
    float mu = sqrt(saturate(1.0 - pow(angle / radius, 2.0)));
    float limb = 1.0 - 0.6 * (1.0 - mu);
    float glow = 0.02 * exp(-angle / 0.03) + 0.004 * exp(-angle / 0.2);
    return sunColor * (disc * limb * 40.0 + glow);
}

float3 AsteriaSkyColor(float3 bodyDirection, float pixelAngle, float3 sunDirection, float3 sunColor)
{
    float3 d = normalize(mul((float3x3)_AsteriaSkyRotation, bodyDirection));
    // ブラックホールの層: 背景を引く方向（重力レンズでずらす）、背景が見える割合（影の内側と円盤の裏は 0）、円盤・コロナの放射。無効なら d・1・0 のまま
    float3 backgroundDirection;
    float backgroundMask;
    float3 blackHole;
    AsteriaBlackHoleSky(d, pixelAngle, backgroundDirection, backgroundMask, blackHole);
    float3 c = 0;
    c += AsteriaStarLayer(backgroundDirection, 40.0, 0.35, pixelAngle, 0) * 1.4;
    c += AsteriaStarLayer(backgroundDirection, 120.0, 0.16, pixelAngle, 1) * 0.6;
    c += AsteriaStarLayer(backgroundDirection, 360.0, 0.035, pixelAngle, 2) * 0.35;
    c += AsteriaAndromedaBand(backgroundDirection, pixelAngle);
    c += AsteriaHomeGalaxy(backgroundDirection, pixelAngle);
    c = c * backgroundMask + blackHole;
    c += AsteriaSunDisc(bodyDirection, sunDirection, sunColor, pixelAngle);
    return c;
}

#endif
