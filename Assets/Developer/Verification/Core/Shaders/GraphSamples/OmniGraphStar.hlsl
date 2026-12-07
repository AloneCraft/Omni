// Shader Graph の見本: 恒星の表面（Custom Function ノード「OmniGraphStar」、File モード）。
// CosmicScale の手書きの恒星の表面（Demo/CosmicScale/Shaders/Common/CosmicStarSurfaceShading.hlsl）と同じ式を、
// CosmicScale の global を使わず Material のプロパティだけで動くように写したものです。画像は使いません。
// ・粒状斑（動く Worley の細胞、2つの世代を時間でクロスフェード）、超粒状斑の網目、差動回転（赤道が速い）、
//   活動帯の黒点と白斑、フレア（磁力線のループの束）、周縁減光。
// ・不透明の Unlit で、色だけを出します（URP のライトは使わない発光の面）。深度は普通のメッシュの深度で、手書き版と同じです。
// 入力:
//   PositionOS: 物体空間の位置（Position ノード、Object。単位直径の球）。NormalWS: 世界空間の法線（Normal Vector ノード、World）。
//   ViewDirectionWS: 世界空間の視線（View Direction ノード、World、正規化）。Time: 秒。
//   Surface0: rgb = 光球の色（黒体の色、最大の成分で正規化）、w = 明るさ。
//   Surface1: x = 粒状斑の数（赤道1周あたり）、y = 明暗のコントラスト、z = 周縁減光の係数、w = 活動度（0..1）。
//   Surface2: x = 超粒状斑の数、y = 時間の倍率、z = 差動回転の強さ、w = 自転の表示周期（秒）。
//   Surface3: x = 色の幅と円板の活動領域の強さ（0 = 黒体の単色、太陽は 1）、y = 乱数の種。
#ifndef OMNI_GRAPH_STAR_INCLUDED
#define OMNI_GRAPH_STAR_INCLUDED

#include "OmniGraphCommon.hlsl"

// 対流セルの明るさ（0..1）。cells は赤道1周あたりの数。
float OmniGraphConvection(float3 q, float cells, float time, float footprint, float seed)
{
    float frequency = cells / 6.2831853;
    float weight = saturate(1.5 - 2.0 * frequency * footprint * 0.7);
    if (weight <= 0.0) return 0.5;
    float generationTime = time / 6.0;
    float g = floor(generationTime);
    float a = generationTime - g;
    float3 offsetA = (OmniGraphHash3(int3((int)g, 5, (int)seed)) - 0.5) * 7.0;
    float3 offsetB = (OmniGraphHash3(int3((int)g + 1, 5, (int)seed)) - 0.5) * 7.0;
    float2 wa = OmniGraphWorley(q * frequency + offsetA, time, 1.0);
    float2 wb = OmniGraphWorley(q * frequency + offsetB, time, 1.0);
    float cellA = smoothstep(0.0, 0.7, wa.y - wa.x) * (1.0 - 0.45 * wa.x * wa.x);
    float cellB = smoothstep(0.0, 0.7, wb.y - wb.x) * (1.0 - 0.45 * wb.x * wb.x);
    float value = lerp(cellA, cellB, smoothstep(0.0, 1.0, a));
    return lerp(0.5, value, weight);
}

void OmniGraphStar_float(
    float3 PositionOS, float3 NormalWS, float3 ViewDirectionWS, float Time,
    float4 Surface0, float4 Surface1, float4 Surface2, float4 Surface3,
    out float3 Color)
{
    float t = Time * Surface2.y;
    float seed = Surface3.y;
    float3 baseColor = Surface0.rgb;
    float brightness = Surface0.w;
    float3 q0 = normalize(PositionOS);
    float3 dx = ddx(q0), dy = ddy(q0);
    float footprint = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-7);
    float pattern = 0;
    float spots = 0, faculae = 0;
    float rotationPeriod = max(Surface2.w, 1.0);
    [unroll] for (int j = 0; j < 2; j++)
    {
        float tau, weight, epoch;
        OmniGraphFlowPhase(t, 40.0, j, tau, weight, epoch);
        // 自転（剛体）＋差動回転（赤道が速い）。
        float lat2 = q0.y * q0.y;
        float spin = t / rotationPeriod * 6.2831853;
        float differential = -Surface2.z * lat2 * tau * 40.0 / rotationPeriod * 6.2831853;
        float3 q = OmniGraphRotateY(q0, -(spin + differential));
        float3 domain = q + (OmniGraphHash3(int3((int)epoch, j, (int)seed)) - 0.5) * 0.02;
        float granules = OmniGraphConvection(domain, Surface1.x, t, footprint, seed);
        float network = OmniGraphConvection(domain * 1.0 + 3.1, Surface2.x, t * 0.25, footprint, seed + 1);
        float mottle = OmniGraphFbm(domain * 3.0 + seed, 5, footprint * 3.0, 2.0, 0.55);
        float value = 0.62 * granules + 0.1 * network + 0.28 * (0.5 + 0.5 * mottle);
        // 黒点と白斑: 活動帯（±35°）に、ゆっくり形を変える低周波ノイズのしきい値で出します。
        float activeBand = exp(-pow((abs(q.y) - 0.42) / 0.16, 2.0));
        float activity = Surface1.w;
        float spotNoise = OmniGraphNoise(domain * 9.0 + float3(0, t * 0.004, seed)) * 0.75 + OmniGraphNoise(domain * 23.0 + seed) * 0.25;
        float s1 = smoothstep(0.55 - 0.25 * activity, 0.75 - 0.25 * activity, spotNoise) * activeBand * activity;
        float f1 = smoothstep(0.25, 0.55, spotNoise) * activeBand * activity * (1.0 - s1);
        pattern += value * weight;
        spots += s1 * weight;
        faculae += f1 * weight;
    }
    // フレア: 種で決まる 6 個の事象。磁力線のループの束（入れ子の楕円の弧）が伸びながら明るくなり、ゆっくり消えます。
    float flareLoops = 0;
    [loop] for (int k = 0; k < 6; k++)
    {
        float period = 18.0 + 14.0 * OmniGraphHash3(int3(k, 21, (int)seed)).x;
        float x = t / period + OmniGraphHash3(int3(k, 22, (int)seed)).x;
        float generation = floor(x);
        float age = (x - generation) * period;
        float3 h = OmniGraphHash3(int3(k, (int)generation, (int)seed + 31));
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
            float ringDistance = abs(length(e) - 1.0) * a;
            loops += exp(-pow(ringDistance / 0.035, 2.0)) * (d2.y >= 0 ? 1.0 : 0.25) * (0.7 + 0.3 * sin(i * 2.3 + h.z * 9.0));
        }
        float kernel = exp(-dot(d2, d2) / 0.03);
        flareLoops += (loops * 0.6 + kernel * 1.5) * envelope * Surface1.w;
    }
    float contrast = Surface1.y;
    float mu = saturate(dot(normalize(NormalWS), normalize(ViewDirectionWS)));
    float limbCoefficient = Surface1.z;
    // 二次の周縁減光 I(μ) = 1 − a(1−μ) − b(1−μ)²。
    float limb = saturate(1.0 - limbCoefficient * (1.0 - mu) - 0.25 * limbCoefficient * (1.0 - mu) * (1.0 - mu));
    float intensity = lerp(1.0, 0.45 + 1.1 * pattern, contrast);
    intensity *= 1.0 - 0.75 * spots;
    intensity += faculae * (0.35 * pow(1.0 - mu, 1.5) + 0.55 * Surface3.x);
    float heat = saturate((intensity - 0.55) / 0.9);
    float3 cool = baseColor * float3(1.0, 0.55, 0.3);
    float3 hot = lerp(baseColor, float3(1.0, 0.86, 0.45), 0.7);
    float3 tint = lerp(baseColor, lerp(cool, hot, heat), Surface3.x);
    float3 color = tint * intensity * limb;
    color *= lerp(float3(1, 1, 1), float3(1.15, 0.72, 0.5), pow(1.0 - mu, 3.0) * 0.6);
    color += lerp(baseColor, float3(1.0, 0.95, 0.82), 0.7) * flareLoops * limb;
    Color = color * brightness;
}

#endif
