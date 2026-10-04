// CosmicScale の小さい物の表面（CosmicMicroLit の ForwardLit）。形・材質・模様は画像を使わず、すべて計算で作ります。
// _CosmicBody.y: 0 = ゴルフボール（球。ディンプルは球面フィボナッチ格子の最寄りの点を中心にした浅いくぼみ）、
//   1 = 砂粒（石英。形は CosmicScaleMeshBuilder の角を丸めた多面体、表面は計算の模様と凹凸）、
//   2 = 集積回路のダイ（薄い四角形。上面は四分木の区画（SRAM・ロジック・アナログ・バス）、ボンディングパッド、シールリング。
//       側面はダイシングで切ったシリコンの断面）、3 = シリコン原子（球。電子の雲の濃淡と縁の光）、
//   4 = C60 フラーレン（原子の球 60 個と結合 90 本のメッシュ。UV の x が材質: 0 = 原子、1 = 結合）、
//   5 = 半導体の構造（トランジスター、SRAM の配列、チップの断面。箱の組み立てで、UV の x が材質の番号）。
// 照明は演出用の主光源（_CosmicKeyLight）の拡散と GGX の光沢、弱い環境の照り返し（URP のライトは使いません）。
// _CosmicP0: xyz = 模様の回転の角速度（rad/s、0 で静止）、w = 予備。
// _CosmicP1: x = 環境の明るさ（拡散の下地、主光源の強さに対する比）。
// _CosmicP2: x = 電子顕微鏡の像にする度合い（0..1）。1 では光学的な反射（鏡面・フレネル）を持たず、陰影はマット（金属は金属の色を拡散の色にする）で、
//   縁が明るい（二次電子が増える）。原子〜チップの断面（可視光の波長に近い、またはそれ以下で、実際に電子顕微鏡で見る段）に使います。
#ifndef COSMIC_MICRO_SURFACE_INCLUDED
#define COSMIC_MICRO_SURFACE_INCLUDED

// 照明。diffuse は拡散の色（金属は 0）、f0 は垂直入射の反射率（金属は色付き）。fill は主光源に依らない拡散の下地（環境）の強さ。
float3 CosmicMicroShade(float3 diffuse, float3 f0, float roughness, float3 normalWS, float3 viewWS, float occlusion, float fill)
{
    // 電子顕微鏡の像（_CosmicP2.x）: 反射を持たせず、金属も拡散の色にする。
    float matte = _CosmicP2.x;
    diffuse = diffuse + f0 * matte;
    f0 = f0 * (1.0 - matte);
    roughness = lerp(roughness, 1.0, matte);
    float3 lightDir = normalize(_CosmicKeyLight.xyz);
    float intensity = _CosmicKeyLight.w;
    float nl = saturate(dot(normalWS, lightDir));
    float nv = max(dot(normalWS, viewWS), 1e-4);
    float3 halfVector = normalize(lightDir + viewWS);
    float nh = saturate(dot(normalWS, halfVector));
    float vh = saturate(dot(halfVector, viewWS));
    float alpha = max(roughness * roughness, 0.002);
    float a2 = alpha * alpha;
    float denominator = nh * nh * (a2 - 1.0) + 1.0;
    float distribution = a2 / (COSMIC_PI * denominator * denominator);
    float smith = (roughness + 1.0) * (roughness + 1.0) / 8.0;
    float visibility = 1.0 / ((nl * (1.0 - smith) + smith) * (nv * (1.0 - smith) + smith) * 4.0);
    float3 fresnel = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
    float3 specular = distribution * visibility * fresnel * COSMIC_PI * nl * intensity;
    float3 color = diffuse * intensity * nl * (1.0 - fresnel) + specular;
    // 環境: 主光源の側が明るいなだらかな照り返し（拡散の下地と、粗さで広がる鏡面）。
    float3 reflected = reflect(-viewWS, normalWS);
    float glow = pow(saturate(dot(reflected, lightDir) * 0.5 + 0.5), 3.0);
    float3 fresnelView = f0 + (1.0 - f0) * pow(1.0 - nv, 5.0);
    color += fresnelView * glow * 0.22 * intensity * (1.0 - 0.7 * roughness);
    // fill: 主光源に依らない環境の明るさ。拡散の下地と、金属の一様な環境の映り込み（鏡面の反射率 × 環境）。
    color += diffuse * (0.006 + fill * intensity * (0.55 + 0.45 * dot(normalWS, lightDir)));
    color += fresnelView * fill * intensity * 0.8;
    // 電子顕微鏡の像の縁: 面が視線に斜めな所ほど二次電子が増えて明るい。
    color += diffuse * pow(1.0 - nv, 2.5) * 0.55 * matte * intensity;
    // 疑似カラーが ACES で白く褪せないよう、電子顕微鏡の像は少し暗くします。
    return color * lerp(1.0, occlusion, 0.7) * lerp(1.0, 0.68, matte);
}

// 軸 axis まわりの回転（角度は ω × 秒）。ω = 0 なら恒等。
float3 CosmicMicroSpin(float3 value, float3 omega, float sign)
{
    float speed = length(omega);
    if (speed < 1e-6) { return value; }
    return CosmicRotateAxis(value, omega / speed, sign * speed * CosmicSeconds());
}

// ── ゴルフボール ──
#define COSMIC_GOLF_DIMPLES 336.0
#define COSMIC_GOLF_ANGLE 0.092
#define COSMIC_GOLF_DEPTH 0.0117

float3 CosmicFibonacciPoint(float index, float count)
{
    float z = 1.0 - (2.0 * index + 1.0) / count;
    float r = sqrt(max(0.0, 1.0 - z * z));
    float phi = index * 2.3999632;
    return float3(r * cos(phi), z, r * sin(phi));
}

// 方向 q に最も近いディンプルの中心（球面フィボナッチ格子 336 点）と、その cos。
void CosmicGolfNearest(float3 q, out float3 center, out float cosine)
{
    float count = COSMIC_GOLF_DIMPLES;
    float first = floor((1.0 - q.y) * 0.5 * count);
    cosine = -2.0;
    center = float3(0.0, 1.0, 0.0);
    [loop] for (int k = -45; k <= 45; k++)
    {
        float index = first + k;
        if (index < 0.0 || index >= count) { continue; }
        float3 c = CosmicFibonacciPoint(index, count);
        float d = dot(q, c);
        if (d > cosine) { cosine = d; center = c; }
    }
}

float3 CosmicGolfBallColor(CosmicSurface s)
{
    float3 omega = _CosmicP0.xyz;
    float3 q = normalize(CosmicMicroSpin(s.normalOS, omega, -1.0));
    float3 center;
    float cosine;
    CosmicGolfNearest(q, center, cosine);
    float angle = acos(clamp(cosine, -1.0, 1.0));
    float t = angle / COSMIC_GOLF_ANGLE;
    float inside = t < 1.0 ? 1.0 : 0.0;
    float profile = inside * (1.0 - t * t) * (1.0 - t * t);
    // くぼみの斜面（外へ向かって高くなる）。法線は中心の側へ傾きます。
    float slope = inside * 4.0 * COSMIC_GOLF_DEPTH * t * (1.0 - t * t) / COSMIC_GOLF_ANGLE;
    float weight = CosmicOctaveWeight(1.0 / (2.0 * COSMIC_GOLF_ANGLE), s.footprint);
    float3 away = q - center * dot(q, center);
    float3 tangent = away / max(length(away), 1e-5);
    float3 normalPattern = normalize(q - weight * slope * tangent);
    float3 normalOS = normalize(CosmicMicroSpin(normalPattern, omega, 1.0));
    float3 normalWS = normalize(OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalNormal(normalOS) : TransformObjectToWorldNormal(normalOS));

    // 汚れ（ごくわずかなくすみ）と、くぼみの底の暗さ。
    float dust = CosmicFbm(q * 4.0 + 13.0, 3, s.footprint * 4.0, 2.0, 0.5);
    float3 diffuse = float3(0.86, 0.85, 0.82) * (1.0 - 0.06 * saturate(dust * 0.5 + 0.5));
    float occlusion = 1.0 - 0.5 * weight * profile;
    return CosmicMicroShade(diffuse, float3(0.05, 0.05, 0.05), 0.24 + 0.1 * weight * profile, normalWS, s.viewWS, occlusion, 0.0);
}

// ── 砂粒 ──
float3 CosmicSandGrainColor(CosmicSurface s)
{
    float3 p = s.unitPosition * 0.5;
    float pixel = s.footprint * 0.5;
    float seed = _CosmicBody.z;
    float mottle = CosmicFbm(p * 3.0 + seed, 4, pixel * 3.0, 2.0, 0.5);
    float fine = CosmicFbm(p * 70.0 + seed * 1.7, 3, pixel * 70.0, 2.0, 0.5);
    float stain = smoothstep(0.2, 0.6, CosmicFbm(p * 6.0 + seed * 3.1, 3, pixel * 6.0, 2.0, 0.5));
    // 石英の粒: 乳白色から淡い琥珀色。鉄分のしみは橙褐色。
    float3 diffuse = lerp(float3(0.66, 0.54, 0.38), float3(0.88, 0.78, 0.62), saturate(mottle * 0.5 + 0.5));
    diffuse = lerp(diffuse, float3(0.58, 0.34, 0.17), stain * 0.5);
    diffuse *= 1.0 - 0.16 * saturate(fine * 0.5 + 0.5);

    // 貝殻状の細かい凹凸: 3 次元の fBm の勾配（接線方向だけ）で法線を傾けます。
    float3 normalOS = normalize(s.normalOS);
    const float bumpFrequency = 14.0;
    float bumpWeight = CosmicOctaveWeight(bumpFrequency, pixel);
    if (bumpWeight > 0.0)
    {
        const float h = 0.004;
        float3 q = p * bumpFrequency;
        float f0 = CosmicFbm(q, 3, pixel * bumpFrequency, 2.0, 0.5);
        float3 gradient = float3(
            CosmicFbm(q + float3(h * bumpFrequency, 0, 0), 3, pixel * bumpFrequency, 2.0, 0.5) - f0,
            CosmicFbm(q + float3(0, h * bumpFrequency, 0), 3, pixel * bumpFrequency, 2.0, 0.5) - f0,
            CosmicFbm(q + float3(0, 0, h * bumpFrequency), 3, pixel * bumpFrequency, 2.0, 0.5) - f0) / h;
        gradient -= dot(gradient, normalOS) * normalOS;
        normalOS = normalize(normalOS - bumpWeight * 0.008 * gradient);
    }
    float3 normalWS = normalize(OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalNormal(normalOS) : TransformObjectToWorldNormal(normalOS));

    // 半透明に見せる補正: 裏から回り込む光（巻き付き）と、縁の暖色の透け。
    float3 lightDir = normalize(_CosmicKeyLight.xyz);
    float wrap = saturate((dot(normalWS, lightDir) + 0.45) / 1.45) - saturate(dot(normalWS, lightDir));
    float rim = pow(1.0 - saturate(dot(normalWS, s.viewWS)), 3.0);
    float3 color = CosmicMicroShade(diffuse, float3(0.045, 0.045, 0.045), 0.32, normalWS, s.viewWS, 1.0, 0.0);
    color += diffuse * _CosmicKeyLight.w * (wrap * 0.35 + rim * 0.1 * float3(1.0, 0.85, 0.6));
    return color;
}

// ── 集積回路のダイ ──
// 縞（周期 pitch、線の太さの割合 duty）の被覆率。1 画素に周期が入りきらない細かさは平均（duty）へ薄めます。
float CosmicDieStripe(float x, float pitch, float duty, float pixel)
{
    float f = frac(x / pitch);
    float d = abs(f - 0.5) * 2.0;
    float aa = max(pixel / pitch, 0.02);
    float cover = 1.0 - smoothstep(duty - aa, duty + aa, d);
    return lerp(duty, cover, saturate(1.0 - 2.0 * pixel / pitch));
}

float CosmicDieHash(float2 cell, float level, float seed)
{
    return CosmicHash1(int3((int)cell.x, (int)cell.y, (int)(level * 17.0 + seed * 3.0)));
}

// 上面の色。diffuse = 拡散、f0 = 金属の反射、roughness。区画・パッド・シールリングの形はメッシュの実際の凸（CosmicScaleMeshBuilder.CreateDie）で、
// ここでは面ごとの色と細かい配線の模様だけを作ります。tag = メッシュの UV: x = 材質の番号（0 シリコン、1 ボンディングパッド、2 シールリング、
// 3 SRAM、4 ロジック、5 アナログ・電源、6 バスの区画）、y = 区画の薄膜の厚みの乱数。p は上面の座標（-0.5..0.5）、pixel は座標の単位の画素の大きさ、
// facing は法線・視線の内積（薄膜干渉の色の見る角度による変化）。
void CosmicDieTop(float2 p, float2 tag, float pixel, float facing, out float3 diffuse, out float3 f0, out float roughness)
{
    float3 silicon = float3(0.045, 0.05, 0.065);
    float3 aluminium = float3(0.88, 0.9, 0.93);
    diffuse = silicon * 1.3; f0 = float3(0.05, 0.05, 0.06); roughness = 0.3;
    float id = tag.x;
    if (id < 0.5)
    {
        // シリコンの地: 外縁はダイシングの通り道（むきだしのシリコン）、内側は区画の間の暗い地。
        if (max(abs(p.x), abs(p.y)) > 0.485) { diffuse = float3(0.16, 0.16, 0.18); f0 = float3(0.12, 0.12, 0.13); roughness = 0.45; }
        return;
    }
    if (id < 1.5)
    {
        // ボンディングパッド: アルミの面と、保護膜の開口の縁。
        bool horizontalSide = abs(p.x) > abs(p.y);
        float along = horizontalSide ? p.y : p.x;
        float across = horizontalSide ? abs(p.x) : abs(p.y);
        float2 local = float2(across - 0.4235, along - round(along / 0.075) * 0.075);
        float frame = max(abs(local.x), abs(local.y));
        float opening = 1.0 - smoothstep(0.021 - pixel, 0.021 + pixel, frame);
        diffuse = float3(0.0, 0.0, 0.0);
        f0 = lerp(float3(0.5, 0.52, 0.55), aluminium, opening); roughness = lerp(0.35, 0.22, opening);
        return;
    }
    if (id < 2.5)
    {
        // シールリング: 金属の帯。
        float ring = CosmicDieStripe(max(abs(p.x), abs(p.y)), 0.012, 0.42, pixel);
        diffuse = lerp(silicon, float3(0.0, 0.0, 0.0), ring); f0 = lerp(float3(0.05, 0.05, 0.05), aluminium, ring); roughness = 0.28;
        return;
    }
    // 区画: 種類ごとの配線の模様。色は薄膜の干渉色。
    float typeIndex = id - 3.0;
    float seedCell = floor(tag.y * 1000.0);
    float thickness = 0.6 + 2.4 * tag.y;
    float3 film = 0.5 + 0.5 * cos(6.2831853 * (thickness / max(facing, 0.3) + float3(0.0, 0.33, 0.67)));
    float2 q = p + 0.5;
    float coverage;
    if (typeIndex < 0.5)
    {
        // SRAM: ワード線（横）とビット線（縦）の格子。
        float h = CosmicDieStripe(q.y, 0.009, 0.45, pixel);
        float v = CosmicDieStripe(q.x, 0.006, 0.4, pixel);
        coverage = saturate(h * 0.7 + v * 0.7);
    }
    else if (typeIndex < 1.5)
    {
        // ロジック: 標準セルの行。各行は区切りのあるランダムな長さの線分。
        float row = floor(q.y / 0.012);
        float segment = floor(q.x / 0.03 + CosmicDieHash(float2(row, seedCell), 7.0, 0.0) * 9.0);
        float on = CosmicDieHash(float2(row, segment), 8.0, seedCell) > 0.28 ? 1.0 : 0.0;
        coverage = CosmicDieStripe(q.y, 0.012, 0.5, pixel) * lerp(0.5, on, saturate(1.0 - pixel / 0.01));
    }
    else if (typeIndex < 2.5)
    {
        // アナログ・電源: 太い縞。
        coverage = CosmicDieStripe(q.x, 0.03, 0.7, pixel);
    }
    else
    {
        // バス: 縦の細い縞。
        coverage = CosmicDieStripe(q.x, 0.01, 0.55, pixel);
    }
    float3 metal = lerp(float3(0.78, 0.8, 0.85), film, 0.55);
    float3 dielectric = lerp(silicon, film * 0.12, 0.8);
    diffuse = lerp(dielectric, float3(0.0, 0.0, 0.0), coverage);
    f0 = lerp(float3(0.06, 0.06, 0.07), metal, coverage);
    roughness = lerp(0.35, 0.25, coverage);
}

float3 CosmicIcDieColor(CosmicSurface s)
{
    float3 p = s.unitPosition * 0.5;
    float pixel = s.footprint * 0.5;
    float3 normalWS = s.normalWS;
    float facing = saturate(dot(normalWS, s.viewWS));
    float3 diffuse, f0;
    float roughness;
    if (s.normalOS.z < -0.5)
    {
        CosmicDieTop(p.xy, s.uv, pixel, facing, diffuse, f0, roughness);
        // 配線と区画の下地は主光源に依らない環境でも明るく見える（薄膜の色）。
        return CosmicMicroShade(diffuse, f0, roughness, normalWS, s.viewWS, 1.0, _CosmicP1.x);
    }
    // 凸の部分（パッド・シールリング・区画）の側面: 暗い金属。
    if (s.uv.x > 0.5)
    {
        return CosmicMicroShade(float3(0.10, 0.10, 0.12), float3(0.35, 0.35, 0.4), 0.4, normalWS, s.viewWS, 1.0, _CosmicP1.x * 0.5);
    }
    // 本体の側面（ダイシングで切ったシリコンの断面）: 切断の縞と細かい粒。
    float marks = CosmicNoise(float3(p.x * 220.0 + p.y * 220.0, p.z * 40.0, 3.0));
    float grain = CosmicNoise(p * 400.0);
    diffuse = float3(0.24, 0.245, 0.27) * (0.85 + 0.1 * marks + 0.05 * grain);
    return CosmicMicroShade(diffuse, float3(0.14, 0.14, 0.16), 0.5, normalWS, s.viewWS, 1.0, _CosmicP1.x * 0.5);
}

// ── シリコン原子 ──
float3 CosmicSiliconAtomColor(CosmicSurface s)
{
    float3 normalWS = s.normalWS;
    float facing = saturate(dot(normalWS, s.viewWS));
    // 電子の雲: 球面上でゆっくり動く濃淡。
    float cloud = CosmicFbm(s.normalOS * 2.2 + float3(0.0, CosmicSeconds() * 0.05, 0.0), 3, s.footprint * 2.2, 2.0, 0.5);
    // シリコンは後の断面の疑似カラーと同じ緑。
    float3 diffuse = lerp(float3(0.36, 0.60, 0.20), float3(0.62, 0.82, 0.36), saturate(cloud * 0.5 + 0.5));
    // 電子顕微鏡の像: 反射なしのマットな陰影（縁は照明関数が明るくする）。
    return CosmicMicroShade(diffuse, float3(0.05, 0.05, 0.05), 0.35, normalWS, s.viewWS, 1.0, 0.25);
}

// ── C60 フラーレン ──
float3 CosmicFullereneColor(CosmicSurface s)
{
    bool bond = s.uv.x > 0.5;
    float3 diffuse = bond ? float3(0.55, 0.58, 0.65) : float3(0.10, 0.11, 0.14);
    float3 f0 = bond ? float3(0.06, 0.06, 0.07) : float3(0.05, 0.05, 0.06);
    float roughness = bond ? 0.4 : 0.22;
    // かごの内側（反対側の壁）は暗く: 中心からの距離で遮蔽を近似します。
    float3 p = s.unitPosition * 0.5;
    float occlusion = lerp(0.35, 1.0, smoothstep(0.2, 0.45, length(p)));
    return CosmicMicroShade(diffuse, f0, roughness, s.normalWS, s.viewWS, occlusion, 0.2);
}

// ── 半導体の構造（トランジスター、SRAM の配列） ──
// 色は電子顕微鏡（SEM）の断面図の疑似カラーの慣習に合わせます（2026-10-05 のユーザーの指示）: シリコン（チャネル・ソース・ドレイン）= 緑、
// ゲート（ポリシリコン）= 赤、ゲート絶縁膜・シリコン酸化膜 = 橙、コンタクト（W）= 黄、ビア（W）= ティール、配線は層ごとに青と紫を交互に、
// STI（酸化膜）= 明るい灰、絶縁膜 = 中間の灰、基板（Si）= 暗い灰。
// 材質の番号（メッシュの UV の x）: 0 シリコンのフィン、1 ゲート、2 STI、3 ソース・ドレイン、4 コンタクト、5 配線（青、M1 など）、6 酸化膜（橙）、
// 7 ビア、8 配線（紫、M2 など）、9 絶縁膜、10 基板。
float3 CosmicChipColor(float id)
{
    if (id < 0.5) { return float3(0.50, 0.75, 0.28); }
    if (id < 1.5) { return float3(0.88, 0.36, 0.34); }
    if (id < 2.5) { return float3(0.58, 0.58, 0.60); }
    if (id < 3.5) { return float3(0.60, 0.80, 0.32); }
    if (id < 4.5) { return float3(0.90, 0.82, 0.25); }
    if (id < 5.5) { return float3(0.25, 0.47, 0.90); }
    if (id < 6.5) { return float3(0.96, 0.62, 0.26); }
    if (id < 7.5) { return float3(0.25, 0.62, 0.58); }
    if (id < 8.5) { return float3(0.60, 0.36, 0.80); }
    if (id < 9.5) { return float3(0.38, 0.38, 0.40); }
    return float3(0.24, 0.24, 0.26);
}

// 面の上に並ぶ原子（球）の格子（2026-10-05 のユーザーの指示: 配線がブロックに見えるので、拡大したら原子が見えるようにする）。
// 面の座標 p（メッシュ単位、物体の幅 = 1）を、原子の間隔 spacing（同じ単位。実寸の原子の間隔 ÷ 物体の幅）の正方格子に区切り、1 つの格子を半球のドームとして
// 法線を傾け、原子の間の隙間は暗くします。結晶（シリコン、金属）は格子の位置のまま、非晶質（酸化膜、絶縁膜）は各原子の位置をずらします。
// 1 画素に原子が入りきらない距離では weight が 0 になり、平らな面へ戻ります（CosmicOctaveWeight）。
void CosmicAtomLattice(float3 p, float3 normalOS, float spacing, float amorphous, float weight, out float3 normalOut, out float occlusion)
{
    float3 an = abs(normalOS);
    float3 t1, t2;
    float2 c;
    if (an.x > an.y && an.x > an.z) { t1 = float3(0, 1, 0); t2 = float3(0, 0, 1); c = p.yz; }
    else if (an.y > an.z) { t1 = float3(1, 0, 0); t2 = float3(0, 0, 1); c = p.xz; }
    else { t1 = float3(1, 0, 0); t2 = float3(0, 1, 0); c = p.xy; }
    float2 g = c / spacing;
    float2 cell = floor(g);
    float2 f = frac(g) - 0.5;
    f -= (CosmicHash3(int3((int)cell.x, (int)cell.y, 3)).xy - 0.5) * amorphous;
    float r = length(f);
    const float R = 0.5;
    float inside = r < R ? 1.0 : 0.0;
    float rr = min(r, R * 0.98);
    float slope = rr / sqrt(R * R - rr * rr);
    float2 dir = r > 1e-4 ? f / r : float2(0.0, 0.0);
    float3 perturbed = normalize(normalOS + (t1 * dir.x + t2 * dir.y) * slope * 0.9);
    normalOut = normalize(lerp(normalOS, perturbed, weight * inside));
    occlusion = lerp(1.0, lerp(0.4, 1.0, inside * (1.0 - smoothstep(0.3, 0.5, r))), weight);
}

// _CosmicP0.y = 原子の間隔（メッシュ単位。0 なら格子なし）。酸化膜・絶縁膜・STI（材質 2、6、9）は非晶質。
float3 CosmicChipStructureColor(CosmicSurface s)
{
    float id = s.uv.x;
    float3 normalWS = s.normalWS;
    float occlusion = 1.0;
    float spacing = _CosmicP0.y;
    if (spacing > 0.0)
    {
        float weight = CosmicOctaveWeight(1.0 / spacing, s.footprint * 0.5);
        if (weight > 0.0)
        {
            bool amorphous = (id > 1.5 && id < 2.5) || (id > 5.5 && id < 6.5) || (id > 8.5 && id < 9.5);
            float3 normalOS;
            CosmicAtomLattice(s.unitPosition * 0.5, s.normalOS, spacing, amorphous ? 0.6 : 0.0, weight, normalOS, occlusion);
            normalWS = normalize(OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalNormal(normalOS) : TransformObjectToWorldNormal(normalOS));
        }
    }
    return CosmicMicroShade(CosmicChipColor(id), float3(0.03, 0.03, 0.03), 0.6, normalWS, s.viewWS, occlusion, _CosmicP1.x);
}

float3 CosmicSurfaceColor(CosmicSurface s)
{
    uint kind = (uint)(_CosmicBody.y + 0.5);
    if (kind == 5) { return CosmicChipStructureColor(s); }
    if (kind == 3) { return CosmicSiliconAtomColor(s); }
    if (kind == 4) { return CosmicFullereneColor(s); }
    if (kind == 0) { return CosmicGolfBallColor(s); }
    if (kind == 1) { return CosmicSandGrainColor(s); }
    if (kind == 2) { return CosmicIcDieColor(s); }
    return float3(0.5, 0.5, 0.5);
}

#endif
