// 線光源（夜の通りの導線の発光が周りを照らす光）。Docs/Plans/AsteriaNightStreet.md「光」。
// 光源 1 つ = 円筒の発光（半径 r、長さ L の線分、表面の放射輝度 Le）。見える発光のメッシュと同じ値から作る（C# の AsteriaLineLights）。
// 位置は CPU が倍精度で「光源 − カメラ」を求め、カメラ相対の float で渡す（Logical が正本。float への変換は描画の境界だけ）。
// 画素の位置は OmniRadialObjectToLogicalCameraRelative（カメラ相対の Logical の差分）なので、同じ空間で引き算するだけで精度が保たれる。
//
// 拡散: 線分上の放射強度 dI = Le × 2r × dx の点光源の Lambert を、線分に沿って閉じた式で積分する（線光源の放射照度。法線に対するコサインを含む形）。
//       面の裏へ回る部分（n·l < 0）は積分の前に線分を切り、範囲の窓は積分の重みで平均した距離で 1 回掛ける（AsteriaLineLightDiffuse）。
//       点の和（以前の 3 点）は、面が線に近い（壁と線の 0.1 m など）と点の間隔（2.5 m）の明るい点（ビーズ）になった。積分は点の位置に依らず、継ぎ目でも和が変わらない。
// 鏡面: 反射の光線と、線分を含む直線の最近点を求め、光線が円錐（粗さで広がる）の中で円筒に当たる割合を、放射輝度 × 割合で足す。
//       線に沿った方向の割合は、線分の範囲の中にある分だけ（erf の差。AsteriaLineLightSpecularShare）。隣り合う線分の割合の和は 1 になるので、継ぎ目で筋が 2 倍にならない。
//       放射輝度そのものを使うので、濡れた床には発光の線が連続した筋で映り、粗い面ではにじんで弱まる（総エネルギーは 2r / (2 d tanα) 倍に落ちる）。
// C# の参照は AsteriaLineLightMath（同じ式。AsteriaLineLightsTests が細かい点の和の参照と比べ、GPU でもこの関数を評価して一致を確かめる）。
// keyword を増やさない。buffer を使わず、他の Asteria のグローバル配列（_AsteriaCameraBodies など）と同じく float4 の配列で渡す（WebGPU でも同じ経路）。
#ifndef ASTERIA_LINE_LIGHTS_INCLUDED
#define ASTERIA_LINE_LIGHTS_INCLUDED

#define ASTERIA_MAX_LINE_LIGHTS 64

// xyz = 始点（カメラ相対、m）、w = 届く距離（m）
float4 _AsteriaLineLightsA[ASTERIA_MAX_LINE_LIGHTS];
// xyz = 終点（カメラ相対、m）、w = 円筒の半径（m）
float4 _AsteriaLineLightsB[ASTERIA_MAX_LINE_LIGHTS];
// rgb = 表面の放射輝度（HDR。見える発光と同じ値）
float4 _AsteriaLineLightsC[ASTERIA_MAX_LINE_LIGHTS];
// x = 使う光源の数（0 なら何もしない = 光が出ない Fail Closed）
float4 _AsteriaLineLightsParams;

// 精度の検査（実験 E3。street:debug:4〜8）。CPU が倍精度で求めた「通りの原点・向き・調べる光源の端点」と、画素の位置（Radial の Logical 差分）を同じ空間で比べる。
// xyz = 通りの原点（局所 0）のカメラ相対の位置（m）。CPU が倍精度の差を取ってから float にしたもの（線光源の端点と同じ作り方）
float4 _AsteriaStreetOriginRel;
// 通りの局所 → 天体座標の回転の列（局所の X・Y・Z 軸の天体座標での向き）
float4 _AsteriaStreetCol0;
float4 _AsteriaStreetCol1;
float4 _AsteriaStreetCol2;
// 調べる光源（_AsteriaLineLightsParams.z 番目）の端点の通りの局所座標（始点・終点）
float4 _AsteriaStreetProbeA;
float4 _AsteriaStreetProbeB;

// 床の映り込みの実験（実験 E2。Docs/Plans/AsteriaNightStreet.md「E2 の結果」）。AsteriaStreetStrip が毎カメラ書く。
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
    // 面の表側（n·(線上の点) > 0）の部分だけ。x = 始点からの距離
    float x0 = 0.0;
    float x1 = segLength;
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
    float along = dot(a, u);
    float3 perpendicular = a - u * along;
    float h2 = dot(perpendicular, perpendicular) + radius * radius;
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
// 線に沿って線分の範囲で積分して正規化したもの = 0.5 (erf(k (L − x)) + erf(k x))、k = √2 sinθ / spread）の積。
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
    float k = sqrt(2.0 * sin2) / spread;
    float share = 0.5 * (AsteriaLineLightErf(k * (segLength - x)) + AsteriaLineLightErf(k * x));
    float coverage = exp(-2.0 * miss2 / (spread * spread)) * share;
    // 円筒の幅 2r に対し円錐の幅が広いほど、放射輝度が薄まる（総エネルギーの保存）
    float energy = min(1.0, radius / max(dist * coneTan, 1e-4));
    return coverage * energy * AsteriaLineLightWindow(dist, range);
}

// positionRel = 画素のカメラ相対の位置（m）、n = 法線、v = 画素からカメラへの単位ベクトル、roughness = 知覚的な粗さ
// filter: 0 = すべての光源（拡散と鏡面。鏡面は specular）、1 = 床の高さの光源の鏡面だけ（specularFloor）、2 = それ以外の光源の鏡面だけ（specular）、3 = 鏡面だけを床の高さ（specularFloor）とそれ以外（specular）に分ける。
// 1〜3 は拡散を求めない（画面空間の反射のパスが使う。受け持つ光源と、解析で受け持つ光源を分ける）。
AsteriaLineLightResult AsteriaLineLightsSplit(float3 positionRel, float3 n, float3 v, float roughness, int filter)
{
    AsteriaLineLightResult result;
    result.diffuse = 0.0;
    result.specular = 0.0;
    result.specularFloor = 0.0;
    int count = min((int)_AsteriaLineLightsParams.x, ASTERIA_MAX_LINE_LIGHTS);
    float3 r = reflect(-v, n);
    // 粗さから鏡面の円錐の半角（tan）。粗さ 0.05 でごく細く、0.5 で広い
    float alpha = max(roughness * roughness, 0.002);
    float coneTan = alpha;
    [loop]
    for (int i = 0; i < count; i++)
    {
        float4 a4 = _AsteriaLineLightsA[i];
        float4 b4 = _AsteriaLineLightsB[i];
        float3 le = _AsteriaLineLightsC[i].rgb;
        bool floorLevel = false;
        if (filter != 0)
        {
            float3 up = _AsteriaStreetCol1.xyz;
            float3 origin = _AsteriaStreetOriginRel.xyz;
            floorLevel = max(dot(up, a4.xyz - origin), dot(up, b4.xyz - origin)) < AsteriaLineLightFloorHeight;
            if ((filter == 1 && !floorLevel) || (filter == 2 && floorLevel))
            {
                continue;
            }
        }
        float3 a = a4.xyz - positionRel;
        float3 b = b4.xyz - positionRel;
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
            result.diffuse += le * AsteriaLineLightDiffuse(a, u, segLength, n, radius, range);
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
//   5 / 6 = 調べる光源の始点 / 終点と画素の相対位置の誤差 = (Upload の端点 - 画素) - R * (局所の端点 - 局所座標)
//   7 = Radial の画素の位置から求めた通りの局所座標（m。距離の分類用）
//   8 = ラスタの画素の位置 - Logical の画素の位置を投影した位置（px。幾何が Logical の位置に描かれているか）
#ifndef ASTERIA_LINE_LIGHTS_NO_DEBUG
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
        int index = clamp((int)_AsteriaLineLightsParams.z, 0, ASTERIA_MAX_LINE_LIGHTS - 1);
        float3 endpoint = mode == 5 ? _AsteriaLineLightsA[index].xyz : _AsteriaLineLightsB[index].xyz;
        float3 localEndpoint = mode == 5 ? _AsteriaStreetProbeA.xyz : _AsteriaStreetProbeB.xyz;
        float3 local = localEndpoint - positionOS;
        float3 expected = _AsteriaStreetCol0.xyz * local.x + _AsteriaStreetCol1.xyz * local.y + _AsteriaStreetCol2.xyz * local.z;
        value = ((endpoint - positionRel) - expected) * 100.0;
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
