// 線光源（夜の通りの導線の発光が周りを照らす光）。DevelopmentDocs/Plans/AsteriaNightStreet.md「光」。
// 光源 1 つ = 円筒の発光（半径 r、長さ L の線分、表面の放射輝度 Le）。見える発光のメッシュと同じ値から作る（C# の AsteriaLineLights）。
// 位置は Logical（倍精度）が正本で、float への変換は描画の境界だけ（光源は通りの局所座標、通りの原点はカメラ相対。下の「区画の一覧」）。
// 画素の位置は OmniRadialObjectToLogicalCameraRelative（カメラ相対の Logical の差分）で、通りの原点のカメラ相対の位置を引いて局所座標にする。
//
// 拡散: 線分上の放射強度 dI = Le × 2r × dx の点光源の Lambert を、線分に沿って閉じた式で積分する（線光源の放射照度。法線に対するコサインを含む形）。
//       積分の前に、届く距離の球の外の部分と面の裏へ回る部分（n·l < 0）を切り、範囲の窓は積分の重みで平均した距離で 1 回掛ける（AsteriaLineLightDiffuse）。
//       点の和（以前の 3 点）は、面が線に近い（壁と線の 0.1 m など）と点の間隔（2.5 m）の明るい点（ビーズ）になった。積分は点の位置に依らず、継ぎ目でも和が変わらない。
// 鏡面: 反射の光線と、線分を含む直線の最近点を求め、光線が円錐（粗さで広がる）の中で円筒に当たる割合を、放射輝度 × 割合で足す。
//       線に沿った方向の割合は、線分の範囲の中にある分だけ（erf の差。AsteriaLineLightSpecularShare）。隣り合う線分の割合の和は 1 になるので、継ぎ目で筋が 2 倍にならない。
//       放射輝度そのものを使うので、濡れた床には発光の線が連続した筋で映り、粗い面ではにじんで弱まる（総エネルギーは 2r / (2 d tanα) 倍に落ちる）。
// C# の参照は AsteriaLineLightMath（同じ式。AsteriaLineLightsTests が細かい点の和の参照と比べ、GPU でもこの関数を評価して一致を確かめる）。
// keyword を増やさない。
//
// 区画の一覧（DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の区画の一覧」。C# の AsteriaLineLightSectors）:
//   光源は通りの局所座標（X = 東、Y = 上、Z = 北 = s）の float で StructuredBuffer に 1 回だけ置き、毎カメラは通りの原点のカメラ相対の位置と軸だけを受け取る。
//   画素は自分の位置・法線・視線を通りの局所座標にし、s の区画（一定の長さ）の一覧の光源だけを回す。一覧は「その区画の画素に届きうる光源」（届く範囲の s の区間と区画が重なるもの）なので、
//   一覧に無い光源は、線分の最近点が届く距離より遠く、下の打ち切りで必ず 0 になる（まとめず、上限を超えて捨てない限り、全光源を回した結果と一致する。和の順は、床の高さの光源 → そのほか、どちらの中も番号は昇順）。
//   既定では、同じ直線上で続く同じ光源の線分を区画ごとに 1 本の項目へまとめる（buffer の元の光源の後ろに置く）。拡散の積分と鏡面の割合は分けても同じで、
//   違いは範囲の窓を 1 回で掛けることと届く距離の打ち切りだけ（DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の届く距離と区画のまとめ」）。
//   位置の精度: 画素の局所の位置 = R^T (画素のカメラ相対 − 原点のカメラ相対)。原点のカメラ相対は CPU が倍精度の差を取ってから float にした値（以前の光源の端点と同じ作り方）、
//   光源の局所の端点は通りの原点からの差を倍精度で回してから float にした値。通りの長さ（数百 m）の float の刻みは 0.1 mm 以下。
// WebGPU などで fragment が StructuredBuffer を読めないときは、C# が光源の数を 0 にして光を足さない（Fail Closed。発光の帯は残る）。
#ifndef ASTERIA_LINE_LIGHTS_INCLUDED
#define ASTERIA_LINE_LIGHTS_INCLUDED

// 項目 1 つ = float4 × 3: (始点の局所 xyz、届く距離 m)、(終点の局所 xyz、円筒の半径 m)、(表面の放射輝度 rgb（HDR。見える発光と同じ値）、0)。
// 先頭の _AsteriaLineLightsParams.x 個が元の光源、その後ろが区画ごとにまとめた項目（区画の一覧だけが指す）
StructuredBuffer<float4> _AsteriaLineLightData;
// 区画ごとに stride（= 区画の上限 + 1）個の uint: [本数 | 床の高さの光源の本数 << 16, 光源の番号 × 本数（先頭の床の高さの光源の本数ぶんが床の高さの光源。どちらの中も昇順）]
StructuredBuffer<uint> _AsteriaLineLightSectorData;
// x = 最初の区画の始まりの s（m）、y = 1 / 区画の長さ（1/m）、z = 区画の数、w = stride
float4 _AsteriaLineLightSectors;
// x = 元の光源の数（0 なら何もしない = 光が出ない Fail Closed）、y = 診断（street:debug:N）、z = 精度の検査で調べる光源の番号、
// w = 1 なら区画を使わず元の光源をすべて回す（検証の参照。旧方式と同じ本数。まとめた項目は回さない）
float4 _AsteriaLineLightsParams;

// 通りの原点（局所 0）のカメラ相対の位置（m）。CPU が倍精度の差を取ってから float にしたもの。光の計算と精度の検査（実験 E3。street:debug:4〜8）の両方が使う
float4 _AsteriaStreetOriginRel;
// 通りの局所 → 天体座標の回転の列（局所の X・Y・Z 軸の天体座標での向き）
float4 _AsteriaStreetCol0;
float4 _AsteriaStreetCol1;
float4 _AsteriaStreetCol2;
// 調べる光源（_AsteriaLineLightsParams.z 番目）の端点の通りの局所座標（始点・終点）
float4 _AsteriaStreetProbeA;
float4 _AsteriaStreetProbeB;

// 床の映り込みの実験（実験 E2。DevelopmentDocs/Plans/AsteriaNightStreet.md「E2 の結果」）。AsteriaStreet が毎カメラ書く。
// x = 画面空間の反射（AsteriaStreetSsr）がこのカメラで床の鏡面を受け持つ（1 なら forward は床の線光源の鏡面を足さない。SSR のパスが同じ式で足す）、
// y = 床の粗さのむら（水たまり）を使う（0 なら材質の粗さの一様な値）。どちらも 0 が既定（E1 の見た目）。
float4 _AsteriaStreetSsr;

// 床の水たまりの mask（0 = 水たまり、1 = 乾いた板）。通りの局所座標（X, Z。m）の値の雑音（5 オクターブ）を、Blender の目標画（street_lookdev.py の wet_floor）と同じ閾値 0.46..0.54 で切る。
float AsteriaStreetHash(float2 p)
{
    float3 q = frac(float3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float AsteriaStreetValueNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = AsteriaStreetHash(i);
    float b = AsteriaStreetHash(i + float2(1, 0));
    float c = AsteriaStreetHash(i + float2(0, 1));
    float d = AsteriaStreetHash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float AsteriaStreetPuddleMask(float2 localXZ)
{
    float2 p = localXZ * 0.12 + float2(17.3, 5.1);
    float sum = 0.0;
    float amplitude = 0.5;
    float norm = 0.0;
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        sum += amplitude * AsteriaStreetValueNoise(p);
        norm += amplitude;
        p = p * 2.03 + 11.7;
        amplitude *= 0.5;
    }
    return smoothstep(0.46, 0.54, sum / norm);
}

// 床の粗さ（知覚的）。むらを使わないときは材質の値（baseRoughness）。使うときは水たまり 0.03 ↔ 乾いた板 0.38（Blender の目標画と同じ）。
float AsteriaStreetFloorRoughness(float2 localXZ, float baseRoughness)
{
    return _AsteriaStreetSsr.y > 0.5 ? lerp(0.03, 0.38, AsteriaStreetPuddleMask(localXZ)) : baseRoughness;
}

struct AsteriaLineLightResult
{
    float3 diffuse;       // 放射照度（albedo を掛ける前）
    float3 specular;      // 鏡面の放射輝度（F0 を掛ける前）
    float3 specularFloor; // splitFloorLevel のとき、床の高さの光源（端点が床の上 AsteriaLineLightFloorHeight 以内。床の誘導線・破線）だけの鏡面。そうでなければ 0
};

// 床の高さの光源とみなす端点の高さ（通りの床の上、m）。床に貼り付いた発光は、反射の光線が掠めて当たる・外れるを繰り返す（画面空間の反射では筋が途切れる）ので、解析の鏡面で扱う。
static const float AsteriaLineLightFloorHeight = 0.25;

// UE 風の距離の窓（range で 0 になり、手前では 1 に近い）
float AsteriaLineLightWindow(float distance, float range)
{
    float x = saturate(distance / max(range, 1e-3));
    float x2 = x * x;
    float w = saturate(1.0 - x2 * x2);
    return w * w;
}

// erf（Abramowitz & Stegun 7.1.26、誤差 1.5e-7）。奇関数として扱う（継ぎ目で隣り合う線分の割合が打ち消し合うため）。
float AsteriaLineLightErf(float x)
{
    float ax = abs(x);
    float t = 1.0 / (1.0 + 0.3275911 * ax);
    float poly = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429))));
    float y = 1.0 - poly * exp(-ax * ax);
    return x < 0.0 ? -y : y;
}

// 拡散の放射照度（Le を掛ける前）。n = 法線、radius = 円筒の半径、range = 届く距離。
// 線分の方向 u、y = 線分の上の位置（画素に最も近い直線上の点が 0）、h² = 直線までの距離² + r² として、
//   E = 2r ∫ (c0 + c1 y) / (y² + h²)^(3/2) dy = 2r [ c0 / h² · y / s − c1 / s ]（s = √(y² + h²)、c0 + c1 y = n·(画素から線上の点)）。
// 差は桁落ちしない形で求める（同じ側の 2 点は y/s の差を有理化 = h² (y1² − y0²) / (s0 s1 (y1 s0 + y0 s1))、1/s の差は常に有理化）。
// 範囲の窓は、積分の重み 1/s³ で平均した y² の距離 √(h² + <y²>) で 1 回掛ける（<y²> = h² (Δasinh(y/h) − Δ(y/s)) / Δ(y/s)。Δasinh は log 1 回）。
// a = 画素から見た始点、u = 線分の向き（単位）、segLength = 長さ（AsteriaLineLightsSplit が 1 回だけ求めて拡散と鏡面へ渡す）。
// 場合分けは選択だけにして、割り算・log は 1 回ずつ（GPU では ?: の両辺が評価されるため）。
float AsteriaLineLightDiffuse(float3 a, float3 u, float segLength, float3 n, float radius, float range)
{
    float f0 = dot(n, a);
    float fu = dot(n, u);
    float along = dot(a, u);
    float3 perpendicular = a - u * along;
    float perpendicular2 = dot(perpendicular, perpendicular);
    // 届く距離の球の中の部分だけ（x = 始点からの距離。画素の足 x = −along から ±√(range² − 直線までの距離²)）。
    // 線分の長さ・継ぎ目の位置に依らない（区画ごとにまとめた長い線分でも、届く距離の外の部分は足さない。区画の境で値が跳ばない）
    float halfChord = sqrt(max(range * range - perpendicular2, 0.0));
    float x0 = max(0.0, -along - halfChord);
    float x1 = min(segLength, -along + halfChord);
    // 面の表側（n·(線上の点) > 0）の部分だけ
    if (abs(fu) > 1e-7)
    {
        float xz = -f0 / fu;
        if (fu > 0.0) { x0 = max(x0, xz); } else { x1 = min(x1, xz); }
    }
    else if (f0 <= 0.0)
    {
        return 0.0;
    }
    if (x1 <= x0)
    {
        return 0.0;
    }
    float h2 = perpendicular2 + radius * radius;
    float y0 = x0 + along;
    float y1 = x1 + along;
    float s0 = sqrt(y0 * y0 + h2);
    float s1 = sqrt(y1 * y1 + h2);
    float invS01 = 1.0 / (s0 * s1);
    float dInv = (y0 * y0 - y1 * y1) * invS01 / (s0 + s1);                     // 1/s1 − 1/s0
    // y1/s1 − y0/s0: 同じ側の 2 点は h² (y1² − y0²) / (s0 s1 (y1 s0 + y0 s1))、反対側は (y1 s0 − y0 s1) / (s0 s1)
    bool sameSide = y0 * y1 > 0.0;
    float dSin = (sameSide ? h2 * (y1 * y1 - y0 * y0) : (y1 * s0 - y0 * s1)) * invS01 / (sameSide ? (y1 * s0 + y0 * s1) : 1.0);
    float c0 = f0 - along * fu;
    float irradiance = max(2.0 * radius * (c0 * dSin / h2 - fu * dInv), 0.0);
    // asinh(y1/h) − asinh(y0/h) を log 1 回で（asinh(y/h) = log((y + s)/h)。負の側は対称にして桁落ちを避ける）
    float logNum = y0 >= 0.0 ? (y1 + s1) : (y1 <= 0.0 ? (s0 - y0) : (y1 + s1) * (s0 - y0));
    float logDen = y0 >= 0.0 ? (y0 + s0) : (y1 <= 0.0 ? (s1 - y1) : h2);
    float dAsinh = log(logNum / logDen);
    float meanY2 = h2 * max(dAsinh - dSin, 0.0) / max(dSin, 1e-12);
    return irradiance * AsteriaLineLightWindow(sqrt(h2 + meanY2), range);
}

// 鏡面の割合（Le に掛ける）。a・u・segLength は拡散と同じ、r = 反射の向き（単位）、coneTan = 粗さの円錐の半角の tan。
// 光線と、線分を含む直線の最近点 q（直線上の位置 x）での外れ miss と、線に沿った方向の割合（光線からの外れが exp(−2 d²/spread²) の重みを、
// 線に沿って線分の範囲（届く距離の球の中の部分 [lo, hi]）で積分して正規化したもの = 0.5 (erf(k (hi − x)) + erf(k (x − lo)))、k = √2 sinθ / spread）の積。
// 割合は線分が連続すれば足して 1（継ぎ目で 2 倍にならない）。線分の中ほどでは 1 で、端は鏡像の端を中心にぼける。
float AsteriaLineLightSpecular(float3 a, float3 u, float segLength, float3 r, float radius, float range, float coneTan)
{
    float roU = dot(r, u);
    float sin2 = max(1.0 - roU * roU, 1e-6);
    float x = (dot(a, r) * roU - dot(a, u)) / sin2;
    float3 q = a + u * x;
    float along = dot(q, r);
    if (along <= 0.0)
    {
        return 0.0;
    }
    float3 offRay = q - r * along;
    float miss2 = dot(offRay, offRay);                 // 光線から直線の最近点までの距離²
    float dist = max(length(q), 1e-3);
    float spread = radius + dist * coneTan;           // 円筒 + 円錐の広がり
    // 外れが広がりの 3 倍を超える光源は exp(−18) 未満なので評価しない（ほとんどの画素と光源の組。隣り合う線分は同じ値なので継ぎ目の和は保たれる）
    if (miss2 > 9.0 * spread * spread)
    {
        return 0.0;
    }
    // 線に沿った割合は、線分のうち届く距離の球の中の部分 [lo, hi] だけで求める（拡散と同じ切り方。光線が線とほぼ平行だと erf の幅が長く、
    // 球の外の線分の端が割合を変え、区画ごとにまとめた線分の長さの違いで区画の境に跳びが出るため）
    float along0 = dot(a, u);
    float halfChord = sqrt(max(range * range - (dot(a, a) - along0 * along0), 0.0));
    float lo = max(0.0, -along0 - halfChord);
    float hi = min(segLength, -along0 + halfChord);
    if (hi <= lo)
    {
        return 0.0;
    }
    float k = sqrt(2.0 * sin2) / spread;
    float share = 0.5 * (AsteriaLineLightErf(k * (hi - x)) + AsteriaLineLightErf(k * (x - lo)));
    float coverage = exp(-2.0 * miss2 / (spread * spread)) * share;
    // 円筒の幅 2r に対し円錐の幅が広いほど、放射輝度が薄まる（総エネルギーの保存）
    float energy = min(1.0, radius / max(dist * coneTan, 1e-4));
    return coverage * energy * AsteriaLineLightWindow(dist, range);
}

// positionRel = 画素のカメラ相対の位置（m）、n = 法線、v = 画素からカメラへの単位ベクトル（どれも天体座標の軸）、roughness = 知覚的な粗さ
// filter: 0 = すべての光源（拡散と鏡面。鏡面は specular）、1 = 床の高さの光源の鏡面だけ（specularFloor）、2 = それ以外の光源の鏡面だけ（specular）、3 = 鏡面だけを床の高さ（specularFloor）とそれ以外（specular）に分ける。
// 1〜3 は拡散を求めない（画面空間の反射のパスが使う。受け持つ光源と、解析で受け持つ光源を分ける）。
AsteriaLineLightResult AsteriaLineLightsSplit(float3 positionRel, float3 n, float3 v, float roughness, int filter)
{
    AsteriaLineLightResult result;
    result.diffuse = 0.0;
    result.specular = 0.0;
    result.specularFloor = 0.0;
    int total = (int)_AsteriaLineLightsParams.x;
    if (total <= 0)
    {
        return result;
    }
    // 画素の位置・法線・視線を通りの局所座標へ（光の式は回転に依らない）
    float3 offset = positionRel - _AsteriaStreetOriginRel.xyz;
    float3 p = float3(dot(_AsteriaStreetCol0.xyz, offset), dot(_AsteriaStreetCol1.xyz, offset), dot(_AsteriaStreetCol2.xyz, offset));
    float3 nLocal = float3(dot(_AsteriaStreetCol0.xyz, n), dot(_AsteriaStreetCol1.xyz, n), dot(_AsteriaStreetCol2.xyz, n));
    float3 vLocal = float3(dot(_AsteriaStreetCol0.xyz, v), dot(_AsteriaStreetCol1.xyz, v), dot(_AsteriaStreetCol2.xyz, v));
    float3 r = reflect(-vLocal, nLocal);
    // 回す光源: 区画の一覧（既定）か、全光源（検証の参照）
    bool direct = _AsteriaLineLightsParams.w > 0.5;
    int count = total;
    int begin = 0;
    uint listStart = 0;
    if (!direct)
    {
        float sector = floor((p.z - _AsteriaLineLightSectors.x) * _AsteriaLineLightSectors.y);
        // 区画の一覧が覆う範囲（全光源の届く範囲）の外は、どの光源も届かない
        if (sector < 0.0 || sector >= _AsteriaLineLightSectors.z)
        {
            return result;
        }
        uint sectorBase = (uint)sector * (uint)_AsteriaLineLightSectors.w;
        // 先頭の語: 下位 16 bit = 本数、上位 16 bit = 先頭に並んだ床の高さの光源の本数（C# の AsteriaLineLightSectorTable.PackSectorData）。
        uint header = _AsteriaLineLightSectorData[sectorBase];
        count = (int)(header & 0xFFFFu);
        int floorCount = (int)(header >> 16);
        listStart = sectorBase + 1;
        // 床の高さの光源の鏡面だけ（filter 1）・それ以外の鏡面だけ（filter 2）は、要らない側の光源を読まない
        if (filter == 1) { count = floorCount; }
        else if (filter == 2) { begin = floorCount; }
    }
    // 粗さから鏡面の円錐の半角（tan）。粗さ 0.05 でごく細く、0.5 で広い
    float alpha = max(roughness * roughness, 0.002);
    float coneTan = alpha;
    [loop]
    for (int k = begin; k < count; k++)
    {
        uint i = (uint)k;
        if (!direct)
        {
            i = _AsteriaLineLightSectorData[listStart + (uint)k];
        }
        float4 a4 = _AsteriaLineLightData[i * 3];
        float4 b4 = _AsteriaLineLightData[i * 3 + 1];
        float3 le = _AsteriaLineLightData[i * 3 + 2].rgb;
        bool floorLevel = false;
        if (filter != 0)
        {
            // 局所の Y = 床からの高さ
            floorLevel = max(a4.y, b4.y) < AsteriaLineLightFloorHeight;
            if ((filter == 1 && !floorLevel) || (filter == 2 && floorLevel))
            {
                continue;
            }
        }
        float3 a = a4.xyz - p;
        float3 b = b4.xyz - p;
        float range = a4.w;
        float radius = b4.w;
        float3 ab = b - a;
        float length2 = dot(ab, ab);
        // 近い光源だけを評価する（線分の最近点までの距離が範囲より遠ければ飛ばす）
        float t0 = saturate(-dot(a, ab) / max(length2, 1e-6));
        float3 nearest = a + ab * t0;
        float nearestDistance2 = dot(nearest, nearest);
        if (nearestDistance2 > range * range || length2 < 1e-12)
        {
            continue;
        }
        float segLength = sqrt(length2);
        float3 u = ab / segLength;
        // 拡散: 線光源の放射照度の閉じた式
        if (filter == 0)
        {
            result.diffuse += le * AsteriaLineLightDiffuse(a, u, segLength, nLocal, radius, range);
        }
        // 鏡面: 反射の光線（原点 0、向き r）と線分の直線の最近点、線に沿った割合
        float3 specularTerm = le * AsteriaLineLightSpecular(a, u, segLength, r, radius, range, coneTan);
        if (filter == 1 || (filter == 3 && floorLevel))
        {
            result.specularFloor += specularTerm;
        }
        else
        {
            result.specular += specularTerm;
        }
    }
    return result;
}

AsteriaLineLightResult AsteriaLineLights(float3 positionRel, float3 n, float3 v, float roughness)
{
    return AsteriaLineLightsSplit(positionRel, n, v, roughness, 0);
}

// 精度の検査の出力。HDR の色バッファの a は最終の blit で 1 に潰れ、負の値は 32 bit の色バッファでは出ないので、値は正の範囲へずらして rgb に書く。
// 誤差 e（モード 4〜6 は cm、モード 8 は px）は rgb = 1.5 + e × 係数（cm は 0.2、px は 0.5。値は [1, 2) に入り、half の刻みは約 0.001 = 0.005 cm / 0.002 px）、
// モード 7 は rgb = 100 + 通りの局所座標（m。検査の画素の印を兼ねる）。C# の AsteriaStreetProbe が同じ規約で復号する。
// 大気（AsteriaAtmosphere）の後処理は色（距離で減衰・加算）を変えて検査値を壊すので、検査の間は切る（AsteriaStreetProbe が自動で切って戻す。street:debug:4〜8 を手で使うときは street:atmosphere:off）。mode:
//   4 = 画素の位置の誤差 = (Radial の画素の位置) - (通りの原点 + R * 局所座標)（局所座標は頂点の補間で正確）
//   5 / 6 = 調べる光源の始点 / 終点と画素の相対位置の誤差 = R * ((buffer の局所の端点 - 画素の局所の位置) - (局所の端点 - 局所座標))。
//           画素の局所の位置は光の計算と同じ R^T (Radial の画素の位置 - 通りの原点)。buffer の端点は天体座標から倍精度で局所にした値、局所の端点はメッシュと同じ float の値
//   7 = Radial の画素の位置から求めた通りの局所座標（m。距離の分類用）
//   8 = ラスタの画素の位置 - Logical の画素の位置を投影した位置（px。幾何が Logical の位置に描かれているか）
#ifndef ASTERIA_LINE_LIGHTS_NO_DEBUG
// 線光源の評価数（street:debug:9）: x = 届く距離の内側で拡散と鏡面を評価する項目の数、y = 回す一覧の本数（区画の一覧、または全光源の参照なら全部）。
// 打ち切りの判定は AsteriaLineLightsSplit（filter 0）と同じ（変えるときは両方を変える）。
float2 AsteriaLineLightsCount(float3 positionRel)
{
    int total = (int)_AsteriaLineLightsParams.x;
    if (total <= 0)
    {
        return 0.0;
    }
    float3 offset = positionRel - _AsteriaStreetOriginRel.xyz;
    float3 p = float3(dot(_AsteriaStreetCol0.xyz, offset), dot(_AsteriaStreetCol1.xyz, offset), dot(_AsteriaStreetCol2.xyz, offset));
    bool direct = _AsteriaLineLightsParams.w > 0.5;
    int count = total;
    uint listStart = 0;
    if (!direct)
    {
        float sector = floor((p.z - _AsteriaLineLightSectors.x) * _AsteriaLineLightSectors.y);
        if (sector < 0.0 || sector >= _AsteriaLineLightSectors.z)
        {
            return 0.0;
        }
        uint sectorBase = (uint)sector * (uint)_AsteriaLineLightSectors.w;
        count = (int)(_AsteriaLineLightSectorData[sectorBase] & 0xFFFFu);
        listStart = sectorBase + 1;
    }
    float evaluated = 0.0;
    [loop]
    for (int k = 0; k < count; k++)
    {
        uint i = direct ? (uint)k : _AsteriaLineLightSectorData[listStart + (uint)k];
        float4 a4 = _AsteriaLineLightData[i * 3];
        float4 b4 = _AsteriaLineLightData[i * 3 + 1];
        float3 a = a4.xyz - p;
        float3 ab = b4.xyz - a4.xyz;
        float length2 = dot(ab, ab);
        float3 nearest = a + ab * saturate(-dot(a, ab) / max(length2, 1e-6));
        if (dot(nearest, nearest) <= a4.w * a4.w && length2 >= 1e-12)
        {
            evaluated += 1.0;
        }
    }
    return float2(evaluated, (float)count);
}

float4 AsteriaStreetDebugOutput(int mode, float3 positionRel, float3 positionOS, float4 positionCS)
{
    float3 rotated = _AsteriaStreetCol0.xyz * positionOS.x + _AsteriaStreetCol1.xyz * positionOS.y + _AsteriaStreetCol2.xyz * positionOS.z;
    float3 value = 0.0;
    if (mode == 4)
    {
        value = (positionRel - (_AsteriaStreetOriginRel.xyz + rotated)) * 100.0;
    }
    else if (mode == 5 || mode == 6)
    {
        int index = clamp((int)_AsteriaLineLightsParams.z, 0, max((int)_AsteriaLineLightsParams.x - 1, 0));
        float3 endpoint = _AsteriaLineLightData[(uint)index * 3 + (mode == 5 ? 0 : 1)].xyz;
        float3 localEndpoint = mode == 5 ? _AsteriaStreetProbeA.xyz : _AsteriaStreetProbeB.xyz;
        float3 offset = positionRel - _AsteriaStreetOriginRel.xyz;
        float3 pixelLocal = float3(dot(_AsteriaStreetCol0.xyz, offset), dot(_AsteriaStreetCol1.xyz, offset), dot(_AsteriaStreetCol2.xyz, offset));
        float3 local = (endpoint - pixelLocal) - (localEndpoint - positionOS);
        value = (_AsteriaStreetCol0.xyz * local.x + _AsteriaStreetCol1.xyz * local.y + _AsteriaStreetCol2.xyz * local.z) * 100.0;
    }
    else if (mode == 7)
    {
        float3 d = positionRel - _AsteriaStreetOriginRel.xyz;
        value = float3(dot(_AsteriaStreetCol0.xyz, d), dot(_AsteriaStreetCol1.xyz, d), dot(_AsteriaStreetCol2.xyz, d));
    }
    else
    {
        float4 clip = OmniRadialCameraRelativeToHClip(positionRel);
        float2 ndc = clip.xy / clip.w;
        float2 expectedPixel = float2((ndc.x * 0.5 + 0.5) * _ScreenParams.x, (0.5 - ndc.y * 0.5) * _ScreenParams.y);
        value = float3(positionCS.xy - expectedPixel, 0.0);
    }
    return float4(mode == 7 ? 100.0 + value : 1.5 + value * (mode == 8 ? 0.5 : 0.2), 1.0);
}
#endif

#endif
