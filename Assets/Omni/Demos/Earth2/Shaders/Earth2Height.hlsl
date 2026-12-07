// Earth2 の区画の形(DevelopmentDocs/Plans/0.2.0/Earth2Design.md)。区画の一覧 _Earth2Tiles(C# の Earth2Quadtree.WriteInstance と同じ並び)から、
// 格子の頂点の番号を、目が原点・天体の局所の軸の位置へ写す。区画は「基準の球」(海面の半径 + 目の真下の地面の高さ)の上で選び、
// 頂点は地面の高さ(Earth2Gebco + 細部のノイズ。C# の Earth2HeightModel と同じ式)と基準の高さの差だけ外向きに動かす。
// 精度: 区画の中心の目からの差は CPU が倍精度で引いて渡す。区画の中の点は「中心からの小さな差」で球面の位置を作る式で求める(桁落ちしない)。
// ノイズの座標は、目の位置の分を CPU が倍精度で求めた端数(_Earth2OctaveEye)で受け取り、目からの差を足す(遠くの大きな座標を float にしない)。
// 寄せ方(CDLOD): 奇数の番号の頂点を、粗い格子での位置(隣の 2 頂点の中点。球の上ではなく直線の上)へ距離に応じて寄せる。
// 寄せるほど高さの細かい波を省き、寄せ終わると粗い段と同じ高さ・同じ直線になるので、細かい区画の縁は粗い隣の縁と一致する。
#ifndef EARTH2_HEIGHT_INCLUDED
#define EARTH2_HEIGHT_INCLUDED

StructuredBuffer<float4> _Earth2Tiles;
// x: 基準の球の半径、y: 基準の高さ(目の真下の地面 m)、z: 海面の半径、w: 1 なら地面の高さを足す(0 なら高さ 0 の球)
float4 _Earth2Planet;
// 標高(GEBCO、m。行 0 が南端)。4 点を自分で読んでつなぐ(GPU の自動のつなぎは割合が 8 bit で、CPU の写しと数 m ずれる)。
Texture2D<float> _Earth2Gebco;
float4 _Earth2GebcoSize;
// 波ごとの、目の位置の端数(R^i · 目 / 波長 を格子の周期で巻いた値。CPU が倍精度で求める)。
float4 _Earth2OctaveEye[16];
// 巨大なビームの爆発の跡(Earth2GiantBeam が毎フレーム置く。最大 4 発)。A: xyz = 道筋の中心の外向きの単位方向、w = 規模(m)。
// B: xyz = 前の向き(地面に沿う単位ベクトル。右は up × 前)、w = 正規化した経過時間(1 = 道筋を走り切る。0 以下なら無し)。未設定(全部 0)なら跡は無い。
float4 _Earth2BlastA[4];
float4 _Earth2BlastB[4];

#define EARTH2_GRID_CELLS 64.0
#define EARTH2_OCTAVES 15
#define EARTH2_LONGEST_WAVELENGTH 20000.0
#define EARTH2_LATTICE_MASK 1023u
// 頂点で使う波の細かさ: 波長が「頂点の間隔 × この数 × 4」以上の波だけを頂点の高さに使う(細かい凹凸は画素の向きで出す)。
// C# の Earth2HeightModel.VertexDetailScale と同じ値。1(全部の波を頂点で)では地上の頂点の計算が重く、4 で地上の 1 フレーム 16.9 ms、
// 8 で 16.3 ms(2560×1440、Editor。差は測るたびの揺れの内。2026-11-22)。省いた波は、画素が頂点の傾きに足して向きを作る(Earth2FineSlope)。
#define EARTH2_VERTEX_DETAIL_SCALE 8.0
// すその深さ(1 マスの幅に対する比)。境目の丸めのずれ(相対 約 1e-7)より十分に大きく、外からは見えない深さ。
#define EARTH2_SKIRT_DEPTH 0.5

static const float3x3 Earth2Rotation = float3x3(0.00, 0.80, 0.60, -0.80, 0.36, -0.48, -0.60, -0.48, 0.64);

// 面ごとの U・V(C# の Earth2Quadtree と同じ。外から見て U が右、V が上)。
static const float3 Earth2FaceU[6] = { float3(0, 0, 1), float3(0, 0, -1), float3(1, 0, 0), float3(1, 0, 0), float3(-1, 0, 0), float3(1, 0, 0) };
static const float3 Earth2FaceV[6] = { float3(0, 1, 0), float3(0, 1, 0), float3(0, 0, 1), float3(0, 0, -1), float3(0, 1, 0), float3(0, 1, 0) };

struct Earth2TileData
{
    float3 centerFromEye; // 区画の中心の目からの差(基準の球の上)
    float uvStep;         // 1 マスの uv の幅
    float3 cubeCenter;    // 中心の面の点(球へ写す前)
    float morphStart;     // 寄せ始めの距離
    float morphEnd;       // 寄せ終わりの距離
    uint face;
    uint level;
};

Earth2TileData Earth2LoadTile(uint instance)
{
    float4 a = _Earth2Tiles[instance * 3];
    float4 b = _Earth2Tiles[instance * 3 + 1];
    float4 c = _Earth2Tiles[instance * 3 + 2];
    Earth2TileData tile;
    tile.centerFromEye = a.xyz;
    tile.uvStep = a.w;
    tile.cubeCenter = b.xyz;
    tile.morphStart = b.w;
    tile.morphEnd = c.x;
    tile.face = (uint)(c.y + 0.5);
    tile.level = (uint)(c.z + 0.5);
    return tile;
}

// 精度の高い atan2(誤差 約 1e-7 ラジアン)。GPU の atan2・asin は近似で誤差が 約 1e-4 ラジアンあり、標高の格子で 0.05 画素ずれて、
// 急な所で CPU の写しと 約 20 m 違った(2026-11-22、Earth2HeightTests.GpuHeightMatchesCpu)。
// 範囲を [0, tan(π/12)] へ狭め(π/6 ずらす)、atan の級数を 9 乗まで足す(残りは 0.268^11 / 11 ≈ 5e-8)。
float Earth2AtanUnit(float t) // 0 ≤ t ≤ 1
{
    const float tan15 = 0.26794919;
    const float invSqrt3 = 0.57735027;
    bool shifted = t > tan15;
    float u = shifted ? (t - invSqrt3) / (1.0 + t * invSqrt3) : t;
    float u2 = u * u;
    float a = u * (1.0 + u2 * (-1.0 / 3.0 + u2 * (1.0 / 5.0 + u2 * (-1.0 / 7.0 + u2 * (1.0 / 9.0)))));
    return shifted ? a + PI / 6.0 : a;
}

float Earth2Atan2(float y, float x)
{
    float ax = abs(x), ay = abs(y);
    float big = max(ax, ay), small = min(ax, ay);
    float a = big > 0.0 ? Earth2AtanUnit(small / big) : 0.0;
    a = ay > ax ? PI * 0.5 - a : a;
    a = x < 0.0 ? PI - a : a;
    return y < 0.0 ? -a : a;
}

// 標高(m)。単位方向 up で、4 点を線形につなぐ(C# の Earth2HeightModel.Gebco と同じ)。
float Earth2Gebco(float3 up)
{
    float width = _Earth2GebcoSize.x, rows = _Earth2GebcoSize.y;
    float x = (Earth2Atan2(up.z, up.x) / (2.0 * PI) + 0.5) * width - 0.5;
    float y = (0.5 - Earth2Atan2(up.y, sqrt(up.x * up.x + up.z * up.z)) / PI) * rows - 0.5;
    float fx = floor(x), fy = floor(y);
    float tx = x - fx, ty = y - fy;
    int w = (int)width, r = (int)rows;
    // 経度の列は周期で巻く(整数の余りは遅いので、小数で巻いてから整数にする)。
    int x0 = (int)(fx - floor(fx / width) * width);
    x0 = x0 >= w ? x0 - w : x0;
    int x1 = x0 + 1 >= w ? 0 : x0 + 1;
    int y0 = clamp((int)fy, 0, r - 1), y1 = clamp((int)fy + 1, 0, r - 1);
    // 画像の行 0 は南端なので、北からの行を逆にして読む。
    float a = _Earth2Gebco.Load(int3(x0, r - 1 - y0, 0));
    float b = _Earth2Gebco.Load(int3(x1, r - 1 - y0, 0));
    float c = _Earth2Gebco.Load(int3(x0, r - 1 - y1, 0));
    float d = _Earth2Gebco.Load(int3(x1, r - 1 - y1, 0));
    return lerp(lerp(a, b, tx), lerp(c, d, tx), ty);
}

// 標高(m)と、その地面に沿う傾き(4 点のつなぎ方の微分。海は海面にそろえた高さで)。画素の向きに使う(3 回読んで差を取るより軽い)。
float Earth2GebcoWithSlope(float3 up, out float3 slope)
{
    float width = _Earth2GebcoSize.x, rows = _Earth2GebcoSize.y;
    float horizontal = sqrt(up.x * up.x + up.z * up.z);
    float x = (Earth2Atan2(up.z, up.x) / (2.0 * PI) + 0.5) * width - 0.5;
    float y = (0.5 - Earth2Atan2(up.y, horizontal) / PI) * rows - 0.5;
    float fx = floor(x), fy = floor(y);
    float tx = x - fx, ty = y - fy;
    int w = (int)width, r = (int)rows;
    int x0 = (int)(fx - floor(fx / width) * width);
    x0 = x0 >= w ? x0 - w : x0;
    int x1 = x0 + 1 >= w ? 0 : x0 + 1;
    int y0 = clamp((int)fy, 0, r - 1), y1 = clamp((int)fy + 1, 0, r - 1);
    float a = max(_Earth2Gebco.Load(int3(x0, r - 1 - y0, 0)), 0.0);
    float b = max(_Earth2Gebco.Load(int3(x1, r - 1 - y0, 0)), 0.0);
    float c = max(_Earth2Gebco.Load(int3(x0, r - 1 - y1, 0)), 0.0);
    float d = max(_Earth2Gebco.Load(int3(x1, r - 1 - y1, 0)), 0.0);
    // 格子の 1 画素の長さ(m): 東へ 2πR cos(緯度) / 幅、北へ πR / 行(行の番号は南へ増える)
    float eastMeters = max(2.0 * PI * _Earth2Planet.z * horizontal / width, 1.0);
    float northMeters = PI * _Earth2Planet.z / rows;
    float dx = lerp(b - a, d - c, ty) / eastMeters;
    float dy = -lerp(c - a, d - b, tx) / northMeters;
    float3 east = horizontal > 1.0e-6 ? float3(-up.z, 0.0, up.x) / horizontal : float3(1, 0, 0);
    float3 north = cross(up, east);
    slope = east * dx + north * dy;
    return lerp(lerp(a, b, tx), lerp(c, d, tx), ty);
}

// 標高から、細部を足す強さ(C# の Earth2HeightModel.MountainWeight と同じ)。
float Earth2MountainWeight(float gebco)
{
    if (gebco < 30.0) return 0.0;
    float lowland = saturate((gebco - 30.0) / 270.0) * 0.1;
    return lowland + 0.9 * smoothstep(300.0, 2500.0, gebco);
}

// 格子点の勾配(整数の hash pcg3d。C# の Earth2HeightModel.Gradient と同じ)。
float3 Earth2LatticeGradient(int3 cell)
{
    uint3 v = uint3(cell) & EARTH2_LATTICE_MASK;
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    return float3(v & 0xffffu) / 32767.5 - 1.0;
}

// 勾配ノイズ(値は約 −1〜1)と座標での勾配(C# の Earth2HeightModel.Noise と同じ)。
float Earth2Noise(float3 p, out float3 gradient)
{
    float3 i = floor(p);
    float3 f = p - i;
    float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float3 du = 30.0 * f * f * (f * (f - 2.0) + 1.0);
    int3 c = int3(i);
    float3 ga = Earth2LatticeGradient(c), gb = Earth2LatticeGradient(c + int3(1, 0, 0)), gc = Earth2LatticeGradient(c + int3(0, 1, 0)), gd = Earth2LatticeGradient(c + int3(1, 1, 0));
    float3 ge = Earth2LatticeGradient(c + int3(0, 0, 1)), gf = Earth2LatticeGradient(c + int3(1, 0, 1)), gg = Earth2LatticeGradient(c + int3(0, 1, 1)), gh = Earth2LatticeGradient(c + int3(1, 1, 1));
    float va = dot(ga, f), vb = dot(gb, f - float3(1, 0, 0)), vc = dot(gc, f - float3(0, 1, 0)), vd = dot(gd, f - float3(1, 1, 0));
    float ve = dot(ge, f - float3(0, 0, 1)), vf = dot(gf, f - float3(1, 0, 1)), vg = dot(gg, f - float3(0, 1, 1)), vh = dot(gh, f - float3(1, 1, 1));
    float k1 = vb - va, k2 = vc - va, k3 = ve - va, k4 = va - vb - vc + vd, k5 = va - vc - ve + vg, k6 = va - vb - ve + vf, k7 = -va + vb + vc - vd + ve - vf - vg + vh;
    gradient = ga + u.x * (gb - ga) + u.y * (gc - ga) + u.z * (ge - ga) + u.x * u.y * (ga - gb - gc + gd) + u.y * u.z * (ga - gc - ge + gg) + u.z * u.x * (ga - gb - ge + gf)
        + u.x * u.y * u.z * (-ga + gb + gc - gd + ge - gf - gg + gh)
        + du * float3(k1 + u.y * k4 + u.z * k6 + u.y * u.z * k7, k2 + u.z * k5 + u.x * k4 + u.z * u.x * k7, k3 + u.x * k6 + u.y * k5 + u.x * u.y * k7);
    return va + u.x * k1 + u.y * k2 + u.z * k3 + u.x * u.y * k4 + u.y * u.z * k5 + u.z * u.x * k6 + u.x * u.y * u.z * k7;
}

// 尾根の折れ目を丸める幅(ノイズの値の単位。C# の Earth2HeightModel.RidgeRounding と同じ)。
#define EARTH2_RIDGE_ROUNDING 0.1

// 地域の癖(約 1,000 km の広がりで、なめらかに変わる 3 つの値。C# の Earth2HeightModel.Character と同じ式)。
// x = 尾根の強さの倍率(0.1 = まるい丘、1 = 尾根のはっきりした岩山)、y = 細部の振れ幅の倍率(0.6〜1)、
// z = 細かい波ほど弱くする追加の指数(0〜0.15。0 以上なので振れ幅は増えない)。
// ノイズは 1 回だけ引き、値・傾きの x 成分・傾きの y 成分から 3 つの値を作る(3 回引くと地上の頂点が約 15% 重くなった。2026-11-23)。
// 頂点で 1 回求めて、画素へは補間して渡す(画素ごとには求めない)。
float3 Earth2Character(float3 up)
{
    float3 g;
    float a = Earth2Noise(up * 3.0 + float3(17.3, 4.1, 9.7), g);
    return float3(lerp(0.1, 1.0, smoothstep(0.3, 0.7, 0.5 + 1.1 * a)),
                  lerp(0.6, 1.0, smoothstep(0.25, 0.75, 0.5 + 0.6 * g.x)),
                  0.15 * smoothstep(0.3, 0.7, 0.5 + 0.6 * g.y));
}

// 細かい波(波 5 から 9)ほど尾根の形を弱める倍率(1 → 0.35)。
float Earth2RidgeFade(int octave)
{
    return lerp(1.0, 0.35, smoothstep(5.0, 9.0, (float)octave));
}

// 地面の高さ(m、海面から。海は 0)と、細部のノイズの地面に沿う傾き(C# の Earth2HeightModel.Height と同じ式)。
// seaFromEye: 海面の高さの点の目からの位置、up: 外向きの単位方向、spacing: 頂点の間隔か画素の広さ(m。波長がこの 4 倍以上で全部、2 倍以下で省く)。
float Earth2HeightDetail(float3 seaFromEye, float3 up, float spacing, float3 character, out float3 slope, out float detail)
{
    slope = 0;
    detail = 0;
    float gebco = Earth2Gebco(up);
    float weight = Earth2MountainWeight(gebco);
    if (weight <= 0.0) return gebco;
    float ridgeMultiplier = character.x, amplitudeMultiplier = character.y, extraHurst = character.z;
    float sum = 0;
    float3x3 m = float3x3(1, 0, 0, 0, 1, 0, 0, 0, 1);
    [loop] for (int i = 0; i < EARTH2_OCTAVES; i++)
    {
        float wavelength = EARTH2_LONGEST_WAVELENGTH * exp2(-(float)i);
        float w = saturate(log2(wavelength / max(spacing, 1.0e-6)) - 1.0);
        if (w <= 0.0) break;
        float3 c = _Earth2OctaveEye[i].xyz + mul(m, seaFromEye) / wavelength;
        float3 gradient;
        float value = Earth2Noise(c, gradient);
        // 尾根: 山の所(強さ weight)では、波 2 から先を「1 − 2|n|」に寄せ、とがった尾根の形にする(C# と同じ式)。
        float ridge = i >= 2 ? 0.6 * weight * ridgeMultiplier * Earth2RidgeFade(i) : 0.0;
        float rounded = sqrt(value * value + EARTH2_RIDGE_ROUNDING * EARTH2_RIDGE_ROUNDING);
        gradient = lerp(gradient, -1.2 * (value / rounded) * gradient, ridge);
        value = lerp(value, 0.6 - 1.2 * (rounded - EARTH2_RIDGE_ROUNDING), ridge);
        float3 g = mul(gradient, m) / wavelength;
        g -= up * dot(g, up);
        float amplitude = 800.0 * pow(wavelength / 28000.0, 0.75) * weight * w * amplitudeMultiplier * pow(wavelength / 28000.0, extraHurst);
        float damp = 1.0 / (1.0 + dot(slope, slope));
        sum += amplitude * value * damp;
        if (i == 8) detail = value;
        slope += amplitude * g * damp;
        m = mul(Earth2Rotation, m);
    }
    return gebco + sum;
}

float Earth2Height(float3 seaFromEye, float3 up, float spacing, out float3 slope)
{
    float detail;
    return Earth2HeightDetail(seaFromEye, up, spacing, Earth2Character(up), slope, detail);
}

// 画素の向きの細かい分: 頂点が省いた波(重み = 画素の重み − 頂点の重み)の傾きだけを足す。頂点が使った波は頂点で求めた傾き coarseSlope を
// なめらかにつないで使う(画素で粗い波を計算し直さない)。弱め方(傾きが大きい所で細かい波を弱める)は coarseSlope から続ける。
float3 Earth2FineSlope(float3 seaFromEye, float3 up, float footprint, float vertexSpacing, float3 coarseSlope, float3 character, out float detail)
{
    detail = 0;
    float gebco = Earth2Gebco(up);
    float weight = Earth2MountainWeight(gebco);
    float3 slope = coarseSlope;
    float3 fine = 0;
    if (weight <= 0.0) return fine;
    float ridgeMultiplier = character.x, amplitudeMultiplier = character.y, extraHurst = character.z;
    float3x3 m = float3x3(1, 0, 0, 0, 1, 0, 0, 0, 1);
    [loop] for (int i = 0; i < EARTH2_OCTAVES; i++)
    {
        float wavelength = EARTH2_LONGEST_WAVELENGTH * exp2(-(float)i);
        float pixelWeight = saturate(log2(wavelength / max(footprint, 1.0e-6)) - 1.0);
        if (pixelWeight <= 0.0) break;
        float vertexWeight = saturate(log2(wavelength / max(vertexSpacing, 1.0e-6)) - 1.0);
        float w = pixelWeight - vertexWeight;
        if (w > 1.0e-3 || i == 8)
        {
            float3 c = _Earth2OctaveEye[i].xyz + mul(m, seaFromEye) / wavelength;
            float3 gradient;
            float value = Earth2Noise(c, gradient);
            float ridge = i >= 2 ? 0.6 * weight * ridgeMultiplier * Earth2RidgeFade(i) : 0.0;
            float rounded = sqrt(value * value + EARTH2_RIDGE_ROUNDING * EARTH2_RIDGE_ROUNDING);
            gradient = lerp(gradient, -1.2 * (value / rounded) * gradient, ridge);
            value = lerp(value, 0.6 - 1.2 * (rounded - EARTH2_RIDGE_ROUNDING), ridge);
            if (i == 8) detail = value * pixelWeight;
            if (w > 1.0e-3)
            {
                float3 g = mul(gradient, m) / wavelength;
                g -= up * dot(g, up);
                float amplitude = 800.0 * pow(wavelength / 28000.0, 0.75) * weight * w * amplitudeMultiplier * pow(wavelength / 28000.0, extraHurst);
                float damp = 1.0 / (1.0 + dot(slope, slope));
                fine += amplitude * g * damp;
                slope += amplitude * g * damp;
            }
        }
        m = mul(Earth2Rotation, m);
    }
    return fine;
}

// 標高の画像の地面に沿う傾き(画像の 1/4 画素の差から。海は海面にそろえた高さで)。
float3 Earth2GebcoSlope(float3 up)
{
    float3 east = cross(float3(0, 1, 0), up);
    east = dot(east, east) > 1.0e-12 ? normalize(east) : float3(1, 0, 0);
    float3 north = cross(up, east);
    float step = 0.25 * 2.0 * PI / _Earth2GebcoSize.x;
    float h0 = max(Earth2Gebco(up), 0.0);
    float he = max(Earth2Gebco(normalize(up + east * step)), 0.0);
    float hn = max(Earth2Gebco(normalize(up + north * step)), 0.0);
    float meters = step * _Earth2Planet.z;
    return east * ((he - h0) / meters) + north * ((hn - h0) / meters);
}

// 爆発の跡の高さの変化(m)。道筋(長さ 1.2 × 規模、左から右)に沿って、通った所から順に、椀状の凹み(深さ 0.006 × 規模。威力に比例)と縁の盛り上がり、
// 焼け跡(burn。0〜1)と、爆発直後の熱(glow。0〜1)を作る。座標は、中心からの弦の長さ(単位球で 1 = 地球の半径)を m へ直した値(1,000 km の規模でも 1% 台の歪みで、見た目には足りる)。
// 跡は消えない(経過時間が増えても残る)。高さの下限(海面 0)は呼ぶ側で掛ける。
float Earth2BlastHeight(float3 up, out float burn, out float glow)
{
    burn = 0;
    glow = 0;
    float h = 0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float4 A = _Earth2BlastA[i];
        float4 B = _Earth2BlastB[i];
        if (B.w <= 0.0 || A.w <= 0.0) continue;
        float scale = A.w;
        float3 U = A.xyz;
        float3 d = up - U;
        // 跡から遠い点は早く除く(道筋の半分の長さ + 溝の幅の余裕。弦の長さの二乗で比べる)。ほとんどの画素・頂点はここで終わる。
        float reach = 0.74 * scale / 6371000.0;
        if (dot(d, d) > reach * reach) continue;
        float3 F = B.xyz;
        float3 R = normalize(cross(U, F));
        float x = dot(d, R) * 6371000.0;
        float z = dot(d, F) * 6371000.0;
        float halfLength = 0.6 * scale;
        float along = clamp(x, -halfLength, halfLength);
        float dist = length(float2(x - along, z));
        float u = saturate(x / (2.0 * halfLength) + 0.5);
        float age = B.w - u;
        float formed = saturate(age * 4.0);
        float W = 0.03 * scale;
        float s = dist / W;
        float depth = 0.006 * scale;
        float lump = 0.65 + 0.35 * sin(x / (0.9 * W) + 6.0 * (float)i);
        float bowl = 1.0 - saturate(s * s);
        float rim = exp(-((s - 1.15) * (s - 1.15)) / 0.08) * 0.22;
        h += formed * depth * (rim - bowl * lump);
        float scorched = formed * (1.0 - smoothstep(1.0, 2.6, s));
        burn = max(burn, scorched);
        glow = max(glow, scorched * exp(-max(age, 0.0) * 1.2));
    }
    return h;
}

// 基準の球の上の点 p(目からの位置)を、地面の高さへ動かす。height は海面からの地面の高さ(海は 0)。
float3 Earth2DisplaceSlope(float3 p, float3 up, float spacing, float3 character, out float height, out float3 slope)
{
    height = 0;
    slope = 0;
    if (_Earth2Planet.w < 0.5) return p;
    float3 n = normalize(up);
    float detail;
    height = Earth2HeightDetail(p - n * _Earth2Planet.y, n, spacing, character, slope, detail);
    float blastBurn, blastGlow;
    height += Earth2BlastHeight(n, blastBurn, blastGlow);
    return p + n * (max(height, 0.0) - _Earth2Planet.y);
}

float3 Earth2Displace(float3 p, float3 up, float spacing, float3 character, out float height)
{
    float3 slope;
    return Earth2DisplaceSlope(p, up, spacing, character, height, slope);
}

// 面の点 cubeCenter + delta を球へ写した位置と、cubeCenter を写した位置の差(×半径)。
// 1/|q| − 1/|c| = −(2 c·d + d·d) / ((|c| + |q|)|q||c|) で、近い値どうしの引き算をしない。
float3 Earth2SphereOffset(float3 cubeCenter, float3 delta, float radius)
{
    precise float3 q = cubeCenter + delta;
    precise float lq = sqrt(dot(q, q));
    precise float lc = sqrt(dot(cubeCenter, cubeCenter));
    precise float change = -(2.0 * dot(cubeCenter, delta) + dot(delta, delta)) / ((lc + lq) * lq * lc);
    return radius * (delta / lq + cubeCenter * change);
}

// 格子の番号 g(0〜64)の点の、面の点の中心からの差。
float3 Earth2CubeDelta(Earth2TileData tile, float2 g)
{
    float2 d = (g - EARTH2_GRID_CELLS * 0.5) * tile.uvStep;
    return d.x * Earth2FaceU[tile.face] + d.y * Earth2FaceV[tile.face];
}

// 格子の番号 g の点の、目からの位置(基準の球の上、寄せる前)。
float3 Earth2TilePoint(Earth2TileData tile, float2 g)
{
    return tile.centerFromEye + Earth2SphereOffset(tile.cubeCenter, Earth2CubeDelta(tile, g), _Earth2Planet.x);
}

struct Earth2Vertex
{
    float3 positionOS; // 目からの位置(天体の局所の軸)
    float3 up;         // 外向きの方向(天体の局所の軸。長さは 1 でなくてよい)
    float morph;       // 寄せた割合(0〜1)
    float height;      // 地面の海面からの高さ(m。海は 0)
    float3 slope;      // 頂点で使った細部の波の、地面に沿う傾き(画素の向きの粗い分)
    float detailSpacing; // 頂点で使った波の細かさ(画素は、これより細かい波だけを計算する)
    float3 character;  // 地域の癖(尾根の強さ・振れ幅・粗さ。頂点で 1 回求め、画素へ補間して渡す)
};

// 格子の頂点(xy = 番号、z = 1 ならすそ)を、寄せた後の位置にする。すそは縁の頂点と同じ位置から、外向きと逆へ下げる。
Earth2Vertex Earth2TileVertex(uint instance, float3 grid)
{
    float2 g = grid.xy;
    Earth2TileData tile = Earth2LoadTile(instance);
    precise float3 sphere = Earth2TilePoint(tile, g);
    float3 up = tile.cubeCenter + Earth2CubeDelta(tile, g);
    // 寄せる割合は基準の球の上の点の距離で決める(C# の区画の選び方と同じ測り方)。
    float morph = saturate((length(sphere) - tile.morphStart) / (tile.morphEnd - tile.morphStart));
    // 頂点の間隔(この段の 1 マスの目安)。寄せるほど粗い段の間隔へ近づけ、寄せ終わると粗い段と同じ波だけを使う(粗い隣の頂点と同じ高さになる)。
    float spacing = tile.uvStep * _Earth2Planet.x;
    float detailSpacing = spacing * EARTH2_VERTEX_DETAIL_SCALE;
    float height;
    float3 slope;
    // 地域の癖は頂点で 1 回だけ求める(隣の頂点の高さを求めるときも、同じ癖を使う。癖は 1,000 km 規模で変わるので、隣との差は無視できる)。
    float3 character = _Earth2Planet.w > 0.5 ? Earth2Character(normalize(up)) : float3(0.1, 1.0, 0.0);
    precise float3 p = Earth2DisplaceSlope(sphere, up, detailSpacing * (1.0 + morph), character, height, slope);
    // 粗い格子での位置: 奇数の番号の向きの、隣の 2 頂点(粗い段の高さ)の中点(両方奇数なら、三角形の対角線 (i−1, j+1)-(i+1, j−1) の中点)。
    uint2 index = (uint2)(g + 0.5);
    bool oddI = (index.x & 1u) != 0u;
    bool oddJ = (index.y & 1u) != 0u;
    precise float3 target = p;
    float3 targetUp = up;
    // 寄せていない頂点(寄せる割合 0。大半の頂点)では行き先を使わないので、隣の 2 点の高さを求めない(答えは同じで計算だけ減る)。
    if ((oddI || oddJ) && morph > 0.0)
    {
        float2 offsetA = oddI && oddJ ? float2(-1.0, 1.0) : (oddI ? float2(-1.0, 0.0) : float2(0.0, -1.0));
        float2 offsetB = -offsetA;
        float3 upA = tile.cubeCenter + Earth2CubeDelta(tile, g + offsetA);
        float3 upB = tile.cubeCenter + Earth2CubeDelta(tile, g + offsetB);
        float heightA, heightB;
        float3 a = Earth2Displace(Earth2TilePoint(tile, g + offsetA), upA, detailSpacing * 2.0, character, heightA);
        float3 b = Earth2Displace(Earth2TilePoint(tile, g + offsetB), upB, detailSpacing * 2.0, character, heightB);
        target = 0.5 * (a + b);
        targetUp = 0.5 * (upA + upB);
        height = lerp(height, 0.5 * (heightA + heightB), morph);
    }
    Earth2Vertex vertex;
    vertex.positionOS = p + (target - p) * morph;
    vertex.up = lerp(up, targetUp, morph);
    vertex.morph = morph;
    vertex.height = height;
    vertex.slope = slope;
    vertex.detailSpacing = detailSpacing * (1.0 + morph);
    vertex.character = character;
    if (grid.z > 0.5)
    {
        vertex.positionOS -= normalize(vertex.up) * (EARTH2_SKIRT_DEPTH * spacing);
    }
    return vertex;
}
#endif
