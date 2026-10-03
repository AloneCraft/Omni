// 恒星の表面（CosmicStarSurface の ForwardLit、StarSurface）。画像を使わず、温度・セルの大きさ・活動度・シードから表面を作ります。
// ・粒状斑: 動く Worley の細胞（明るい中心と暗い間隙）。2つの世代を時間でクロスフェードし、生まれては消える対流を表します。
// ・超粒状斑: 大きな細胞の明るい網目（彩層のネットワーク）。
// ・差動回転: 赤道が速く極が遅い回転を、2位相の周期リセットで描きます。
// ・黒点と白斑: 活動帯（±35°）にゆっくり形を変える暗い斑点と、そのまわりの明るい白斑（周縁で強い）。
// ・フレア: シードで決まる時刻・位置に、磁力線のループの束が伸びながら明るくなり、ゆっくり消えます。
// ・周縁減光: 温度が低いほど強く、周縁で赤みを帯びます。
// 構造の寿命は細胞の大きさに比例させます（大きな恒星ほど重々しくゆっくり変化し、大きさの体感を強める）。
// 画素の大きさ（footprint）より細かい階層は平均へ溶かすので、遠くから見ても、ちらつかずに表面がゆっくり活動して見えます。
// _CosmicP0: rgb = 光球の色（C# が温度から黒体の色を求めた線形 RGB、輝度 1）、w = 明るさ。
// _CosmicP1: x = 粒状斑の数（赤道1周あたり）、y = 明暗のコントラスト、z = 周縁減光の係数、w = 活動度（0..1）。
// _CosmicP2: x = 超粒状斑の数（赤道1周あたり）、y = 時間の倍率（大きい恒星ほど小さい）、z = 差動回転の強さ、w = 自転の表示周期（秒）。
// _CosmicP3: x = 色の幅と円板の活動領域の強さ（0 = 黒体の単色、太陽は 1）。
#ifndef COSMIC_STAR_SURFACE_SHADING_INCLUDED
#define COSMIC_STAR_SURFACE_SHADING_INCLUDED

// 対流セルの明るさ（0..1）。cells は赤道1周あたりの数、time は細胞の時間。
float CosmicConvection(float3 q, float cells, float time, float footprint, float seed)
{
    float frequency = cells / 6.2831853;
    float weight = CosmicOctaveWeight(frequency, footprint * 0.7);
    if (weight <= 0.0) return 0.5;
    // 2つの世代を時間でクロスフェード（細胞の誕生と消滅）。
    float generationTime = time / 6.0;
    float g = floor(generationTime);
    float a = generationTime - g;
    float3 offsetA = (CosmicHash3(int3((int)g, 5, (int)seed)) - 0.5) * 7.0;
    float3 offsetB = (CosmicHash3(int3((int)g + 1, 5, (int)seed)) - 0.5) * 7.0;
    float2 wa = CosmicWorley(q * frequency + offsetA, time, 1.0);
    float2 wb = CosmicWorley(q * frequency + offsetB, time, 1.0);
    // 細胞の中心が明るく盛り上がり、境界（F2−F1 が小さい）がなだらかに暗い（ひび割れのような細い線にしない）。
    float cellA = smoothstep(0.0, 0.7, wa.y - wa.x) * (1.0 - 0.45 * wa.x * wa.x);
    float cellB = smoothstep(0.0, 0.7, wb.y - wb.x) * (1.0 - 0.45 * wb.x * wb.x);
    float value = lerp(cellA, cellB, smoothstep(0.0, 1.0, a));
    return lerp(0.5, value, weight);
}

float3 CosmicSurfaceColor(CosmicSurface s)
{
    float t = CosmicSeconds() * _CosmicP2.y;
    float seed = _CosmicBody.z;
    float3 baseColor = _CosmicP0.rgb;
    float brightness = _CosmicP0.w * CosmicEmission();
    float3 q0 = normalize(s.unitPosition);
    float footprint = s.footprint;
    float pattern = 0;
    float spots = 0, faculae = 0;
    float rotationPeriod = max(_CosmicP2.w, 1.0);
    [unroll] for (int j = 0; j < 2; j++)
    {
        float tau, weight, epoch;
        CosmicFlowPhase(t, 40.0, j, tau, weight, epoch);
        // 自転（剛体）＋差動回転（赤道が速い）。
        float lat2 = q0.y * q0.y;
        float spin = t / rotationPeriod * 6.2831853;
        float differential = -_CosmicP2.z * lat2 * tau * 40.0 / rotationPeriod * 6.2831853;
        float3 q = CosmicRotateY(q0, -(spin + differential));
        float3 domain = q + (CosmicHash3(int3((int)epoch, j, (int)seed)) - 0.5) * 0.02;
        float granules = CosmicConvection(domain, _CosmicP1.x, t, footprint, seed);
        float network = CosmicConvection(domain * 1.0 + 3.1, _CosmicP2.x, t * 0.25, footprint, seed + 1);
        float mottle = CosmicFbm(domain * 3.0 + seed, 5, footprint * 3.0, 2.0, 0.55);
        // 白色光では超粒状斑の網目は弱く見えるので重みを小さくします（彩層の網目として薄く重ねる）。
        float value = 0.62 * granules + 0.1 * network + 0.28 * (0.5 + 0.5 * mottle);
        // 黒点と白斑: 活動帯に、ゆっくり形を変える低周波ノイズのしきい値で出します。
        float activeBand = exp(-pow((abs(q.y) - 0.42) / 0.16, 2.0));
        float activity = _CosmicP1.w;
        float spotNoise = CosmicNoise(domain * 9.0 + float3(0, t * 0.004, seed)) * 0.75 + CosmicNoise(domain * 23.0 + seed) * 0.25;
        float s1 = smoothstep(0.55 - 0.25 * activity, 0.75 - 0.25 * activity, spotNoise) * activeBand * activity;
        float f1 = smoothstep(0.25, 0.55, spotNoise) * activeBand * activity * (1.0 - s1);
        pattern += value * weight;
        spots += s1 * weight;
        faculae += f1 * weight;
    }
    // フレア: シードで決まる 6 個の事象。丸い光点ではなく、磁力線のループの束（入れ子の楕円の弧）として描き、
    // 弧が伸びながら明るくなり、ゆっくり消えます（丸い白い点は照らされた球の鏡面反射に見えたため）。
    float flareLoops = 0;
    [loop] for (int k = 0; k < 6; k++)
    {
        float period = 18.0 + 14.0 * CosmicHash1(int3(k, 21, (int)seed));
        float x = t / period + CosmicHash1(int3(k, 22, (int)seed));
        float generation = floor(x);
        float age = (x - generation) * period;
        float3 h = CosmicHash3(int3(k, (int)generation, (int)seed + 31));
        float lat = (h.x > 0.5 ? 1 : -1) * (0.2 + 0.35 * h.y);
        float lon = h.z * 6.2831853;
        float3 c = float3(cos(lat) * cos(lon), sin(lat), cos(lat) * sin(lon));
        if (dot(q0, c) < 0.9) continue;
        float3 e1 = normalize(cross(c, abs(c.y) < 0.95 ? float3(0, 1, 0) : float3(1, 0, 0)));
        float3 e2 = cross(c, e1);
        float size = 0.09 + 0.07 * h.y;
        float2 d2 = float2(dot(q0 - c, e1), dot(q0 - c, e2)) / size;
        float angle = h.x * 6.2831853;
        d2 = float2(cos(angle) * d2.x - sin(angle) * d2.y, sin(angle) * d2.x + cos(angle) * d2.y);
        float growth = 0.35 + 0.65 * smoothstep(0.0, 2.5, age);
        float envelope = smoothstep(0.0, 0.6, age) * exp(-age / 5.0);
        float loops = 0;
        [unroll] for (int i = 0; i < 4; i++)
        {
            float a = (0.35 + 0.22 * i) * growth;
            float2 e = d2 / float2(a, a * 0.5);
            float ring = abs(length(e) - 1.0) * a;
            loops += exp(-pow(ring / 0.035, 2.0)) * (d2.y >= 0 ? 1.0 : 0.25) * (0.7 + 0.3 * sin(i * 2.3 + h.z * 9.0));
        }
        float kernel = exp(-dot(d2, d2) / 0.03);
        flareLoops += (loops * 0.6 + kernel * 1.5) * envelope * _CosmicP1.w;
    }
    float contrast = _CosmicP1.y;
    float mu = saturate(dot(s.normalWS, s.viewWS));
    float limbCoefficient = _CosmicP1.z;
    // 二次の周縁減光 I(μ) = 1 − a(1−μ) − b(1−μ)²。
    float limb = saturate(1.0 - limbCoefficient * (1.0 - mu) - 0.25 * limbCoefficient * (1.0 - mu) * (1.0 - mu));
    float intensity = lerp(1.0, 0.45 + 1.1 * pattern, contrast);
    intensity *= 1.0 - 0.75 * spots;
    // 白斑・プラージュ: 周縁で強く、_CosmicP3.x > 0 の恒星（太陽）は円板の全体でも明るい活動領域として見せます。
    intensity += faculae * (0.35 * pow(1.0 - mu, 1.5) + 0.55 * _CosmicP3.x);
    // 色の幅（_CosmicP3.x、0 = 単色）: 暗い所ほど赤橙に、明るい所ほど黄白色に寄せます（温度の揺らぎ）。
    float heat = saturate((intensity - 0.55) / 0.9);
    float3 cool = baseColor * float3(1.0, 0.55, 0.3);
    float3 hot = lerp(baseColor, float3(1.0, 0.86, 0.45), 0.7);
    float3 tint = lerp(baseColor, lerp(cool, hot, heat), _CosmicP3.x);
    float3 color = tint * intensity * limb;
    // 周縁で赤みを帯びる（彩層の縁）。
    color *= lerp(float3(1, 1, 1), float3(1.15, 0.72, 0.5), pow(1.0 - mu, 3.0) * 0.6);
    // フレアのループは黄白色（表面の色に寄せた白）。
    color += lerp(baseColor, float3(1.0, 0.95, 0.82), 0.7) * flareLoops * limb;
    return color * brightness;
}

#endif
