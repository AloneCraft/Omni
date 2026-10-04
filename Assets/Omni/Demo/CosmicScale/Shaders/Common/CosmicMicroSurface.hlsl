// CosmicScale の小さい物の表面（CosmicMicroLit の ForwardLit）。形・材質・模様は画像を使わず、すべて計算で作ります。
// _CosmicBody.y: 0 = ゴルフボール（球。ディンプルは球面フィボナッチ格子の最寄りの点を中心にした浅いくぼみ）、
//   1 = 砂粒（石英。形は CosmicScaleMeshBuilder の角を丸めた多面体、表面は計算の模様と凹凸）、
//   2 = 集積回路のダイ（薄い四角形。上面は四分木の区画（SRAM・ロジック・アナログ・バス）、ボンディングパッド、シールリング。
//       側面はダイシングで切ったシリコンの断面）。
// 照明は演出用の主光源（_CosmicKeyLight）の拡散と GGX の光沢、弱い環境の照り返し（URP のライトは使いません）。
// _CosmicP0: xyz = 模様の回転の角速度（rad/s、0 で静止）、w = 予備。
// _CosmicP1: x = 環境の明るさ（拡散の下地、主光源の強さに対する比）。
#ifndef COSMIC_MICRO_SURFACE_INCLUDED
#define COSMIC_MICRO_SURFACE_INCLUDED

// 照明。diffuse は拡散の色（金属は 0）、f0 は垂直入射の反射率（金属は色付き）。fill は主光源に依らない拡散の下地（環境）の強さ。
float3 CosmicMicroShade(float3 diffuse, float3 f0, float roughness, float3 normalWS, float3 viewWS, float occlusion, float fill)
{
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
    return color * lerp(1.0, occlusion, 0.7);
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

// 区画の面積（正方形の一辺）: 四分木。0.38 → 0.19 → 0.095。
float CosmicDieBlock(float2 p, float seed, out float2 cell)
{
    float size = 0.38;
    cell = floor(p / size);
    [unroll] for (int level = 0; level < 2; level++)
    {
        float stop = level == 0 ? 0.25 : 0.4;
        if (CosmicDieHash(cell, level, seed) < stop) { return size; }
        size *= 0.5;
        cell = floor(p / size);
    }
    return size;
}

// 上面の色。diffuse = 拡散、f0 = 金属の反射、roughness。p は上面の座標（-0.5..0.5）、pixel は座標の単位の画素の大きさ、
// facing は法線・視線の内積（薄膜干渉の色の見る角度による変化）。
void CosmicDieTop(float2 p, float pixel, float facing, out float3 diffuse, out float3 f0, out float roughness)
{
    float seed = _CosmicBody.z;
    float edge = max(abs(p.x), abs(p.y));
    float3 silicon = float3(0.045, 0.05, 0.065);
    diffuse = silicon; f0 = float3(0.05, 0.05, 0.05); roughness = 0.3;
    float3 aluminium = float3(0.88, 0.9, 0.93);

    if (edge > 0.485)
    {
        // ダイシングの通り道: むきだしのシリコン。
        diffuse = float3(0.16, 0.16, 0.18); f0 = float3(0.12, 0.12, 0.13); roughness = 0.45;
        return;
    }
    if (edge > 0.462)
    {
        // シールリング: 2 本の金属の帯。
        float ring = max(CosmicDieStripe(edge, 0.012, 0.42, pixel) - 0.0, 0.0);
        diffuse = lerp(silicon, float3(0.0, 0.0, 0.0), ring); f0 = lerp(float3(0.05, 0.05, 0.05), aluminium, ring); roughness = 0.28;
        return;
    }
    // ボンディングパッド: 各辺に等間隔。
    if (edge > 0.388)
    {
        bool horizontalSide = abs(p.x) > abs(p.y);
        float along = horizontalSide ? p.y : p.x;
        float across = horizontalSide ? abs(p.x) : abs(p.y);
        float slot = round(along / 0.075);
        float2 local = float2(across - 0.4235, along - slot * 0.075);
        bool pad = abs(slot) <= 4.0 && abs(local.x) < 0.027 && abs(local.y) < 0.027;
        if (pad)
        {
            float frame = max(abs(local.x), abs(local.y));
            float opening = 1.0 - smoothstep(0.021 - pixel, 0.021 + pixel, frame);
            diffuse = lerp(float3(0.0, 0.0, 0.0), float3(0.0, 0.0, 0.0), opening);
            f0 = lerp(float3(0.5, 0.52, 0.55), aluminium, opening); roughness = lerp(0.35, 0.22, opening);
            return;
        }
        diffuse = silicon * 1.3; f0 = float3(0.05, 0.05, 0.06); roughness = 0.3;
        return;
    }
    // コア: 四分木の区画。区画の間は配線の通り道（暗い）。
    float2 cell;
    float size = CosmicDieBlock(p, seed, cell);
    float2 local = frac(p / size);
    float2 inner = min(local, 1.0 - local) * size;
    float gap = min(inner.x, inner.y);
    float channel = 1.0 - smoothstep(0.003 - pixel, 0.005 + pixel, gap);
    float typeRoll = CosmicDieHash(cell, 5.0, seed);
    float thickness = 0.6 + 2.4 * CosmicDieHash(cell, 6.0, seed);
    float3 film = 0.5 + 0.5 * cos(6.2831853 * (thickness / max(facing, 0.3) + float3(0.0, 0.33, 0.67)));
    float2 q = local * size;
    float coverage;
    if (typeRoll < 0.3)
    {
        // SRAM: ワード線（横）とビット線（縦）の格子。
        float h = CosmicDieStripe(q.y, 0.009, 0.45, pixel);
        float v = CosmicDieStripe(q.x, 0.006, 0.4, pixel);
        coverage = saturate(h * 0.7 + v * 0.7);
    }
    else if (typeRoll < 0.65)
    {
        // ロジック: 標準セルの行。各行は区切りのあるランダムな長さの線分。
        float row = floor(q.y / 0.012);
        float segment = floor(q.x / 0.03 + CosmicDieHash(float2(row, cell.x), 7.0, seed) * 9.0);
        float on = CosmicDieHash(float2(row, segment), 8.0, seed) > 0.28 ? 1.0 : 0.0;
        coverage = CosmicDieStripe(q.y, 0.012, 0.5, pixel) * lerp(0.5, on, saturate(1.0 - pixel / 0.01));
    }
    else if (typeRoll < 0.85)
    {
        // アナログ・電源: 太い縞。
        coverage = CosmicDieStripe(q.x + q.y * 0.0, 0.03, 0.7, pixel);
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
    // 通り道は暗い。
    diffuse = lerp(diffuse, silicon * 0.5, channel);
    f0 = lerp(f0, float3(0.04, 0.04, 0.045), channel);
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
        CosmicDieTop(p.xy, pixel, facing, diffuse, f0, roughness);
        // 配線と区画の下地は主光源に依らない環境でも明るく見える（薄膜の色）。
        return CosmicMicroShade(diffuse, f0, roughness, normalWS, s.viewWS, 1.0, _CosmicP1.x);
    }
    // 側面（ダイシングで切ったシリコンの断面）: 切断の縞と細かい粒。
    float marks = CosmicNoise(float3(p.x * 220.0 + p.y * 220.0, p.z * 40.0, 3.0));
    float grain = CosmicNoise(p * 400.0);
    diffuse = float3(0.24, 0.245, 0.27) * (0.85 + 0.1 * marks + 0.05 * grain);
    return CosmicMicroShade(diffuse, float3(0.14, 0.14, 0.16), 0.5, normalWS, s.viewWS, 1.0, _CosmicP1.x * 0.5);
}

float3 CosmicSurfaceColor(CosmicSurface s)
{
    uint kind = (uint)(_CosmicBody.y + 0.5);
    if (kind == 0) { return CosmicGolfBallColor(s); }
    if (kind == 1) { return CosmicSandGrainColor(s); }
    if (kind == 2) { return CosmicIcDieColor(s); }
    return float3(0.5, 0.5, 0.5);
}

#endif
