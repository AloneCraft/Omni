// Shader Graph の見本: ブラックホール（Custom Function ノード「OmniGraphBlackHole」、File モード）。
// CosmicScale の手書きのブラックホール（Demo/CosmicScale/Shaders/Common/CosmicBlackHoleShading.hlsl）と同じ式を、
// CosmicScale の global を使わず Material のプロパティだけで動くように写したものです。
// ・物体は単位直径の球（半径 0.5）で、境界の球として描きます。光線は物体空間で、カメラから逆にシュヴァルツシルト時空の
//   ヌル測地線（加速度 −(3/2)·h²·x/|x|⁵、Rs = 1）に沿ってたどります。
// ・mode 0: 外側ほど厚くなる体積の降着円盤（赤道面 = 物体空間の y = 0）。mode 1: 光子リングの近くの光学的に薄い高温のガス。
// ・背景: 曲がった光線の向きの手続きの星空。置き換えるのは深度テクスチャで何も描かれていない（空の）画素だけです。
// ・合成: 乗算済みアルファ（Shader Graph の Blending Mode = Premultiply、Blend One OneMinusSrcAlpha）。
// 深度の制限（手書き版との違い）: このCustom Functionは交点深度をGraphの共通SV_Depth wrapperへ渡しません。深度は境界の球の
// 面（このメッシュ）の深度になります。手書き版はブラックホールの中心と同じ距離の深度を書くので、境界の球の中にある隣の物体を
// 正しく前後させますが、この Graph 版では、球の面より奥にある物体には影・円盤が上から描かれ、手前の物体は隠れません。
// 入力:
//   PositionOS: 物体空間の位置（Position ノード、Object）。CameraOS: 物体空間のカメラの位置（Camera ノードの Position を
//   Transform ノードで World → Object）。ScreenUV: 画面の UV（Screen Position ノード、Default）。
//   SceneRawDepth: 深度テクスチャの値（Scene Depth ノード、Raw）。Time: 秒（Time ノード）。
//   Shape: x = 境界の球の半径（Rs）、y = 円盤の内縁（Rs）、z = 外縁（Rs）、w = 形（0 円盤、1 光子リング型）。
//   Disk: x = 最高温度（K）、y = 明るさ、z = 乱数の種、w = 内縁の回転の表示周期（秒）。
//   Ring: x = リングの半径（Rs）、y = リングの幅（Rs）、z = 乱流の強さ、w = 厳密に曲げる範囲の半径 core（Rs）。
//   Look: x = 星空の明るさ、y = 円盤の発光の倍率、z = 円盤の光学的厚さ、w = 光線の歩数。
//   FixedTime: 0以上は指定した時刻（秒）、負の値は Time ノードの値を使います。
#ifndef OMNI_GRAPH_BLACK_HOLE_INCLUDED
#define OMNI_GRAPH_BLACK_HOLE_INCLUDED

#include "OmniGraphCommon.hlsl"

// 影の見かけの半径（衝突径数の臨界値 √27/2 Rs）。これより小さい衝突径数で入ってくる光線は必ず地平面へ落ちます。
#define OMNI_GRAPH_BH_CRITICAL_IMPACT 2.5980762
#define OMNI_GRAPH_DISK_COLOR_TEMPERATURE_SCALE 0.5
#define OMNI_GRAPH_DISK_DOPPLER_TINT 0.8

// 円盤の乱流の明るさ（0.3..1.6 程度）。点 x（Rs）を内側ほど速く回して標本化します（物質は +x で +z へ回る）。
float OmniGraphDiskTurbulence(float3 x, float r, float t, float innerPeriod, float rin, float footprint, float seed, int octaves)
{
    float value = 0;
    [unroll] for (int j = 0; j < 2; j++)
    {
        float tau, weight, epoch;
        float period = innerPeriod * 3.0;
        OmniGraphFlowPhase(t, period, j, tau, weight, epoch);
        float omega = 6.2831853 / innerPeriod * pow(max(r / rin, 1.0), -1.5);
        float3 p = OmniGraphRotateY(x, omega * tau * period);
        float3 domain = p * 0.9 + (OmniGraphHash3(int3((int)epoch, j, (int)seed)) - 0.5) * 5.0;
        float n = OmniGraphFbm(domain, octaves, footprint, 2.1, 0.55);
        float rings = 0.5 + 0.5 * sin(r * 3.1 + n * 7.0);
        float ringStrength = saturate(0.5 + 0.9 * OmniGraphFbm(domain * 0.37 + 17.0, 2, footprint * 0.37, 2.0, 0.5));
        value += (0.55 + 0.7 * (0.5 + 0.5 * n) * (1.0 - 0.6 * ringStrength + 0.6 * ringStrength * rings)) * weight;
    }
    return value;
}

// 円盤の濃淡（0..1）: 円盤と一緒に回る大きめのノイズで、濃い塊と薄い隙間をまばらに作ります。
float OmniGraphDiskPatchiness(float3 x, float r, float t, float innerPeriod, float rin, float footprint, float seed)
{
    float n = OmniGraphDiskTurbulence(x * 0.45 + float3(31.0, 0.0, -17.0), r, t, innerPeriod, rin, footprint * 0.45, seed + 7.0, 2);
    return smoothstep(0.7, 1.3, n);
}

// ケプラー円運動のドップラー因子 × 重力赤方偏移 g。
float OmniGraphRedshift(float3 x, float r, float3 towardObserver)
{
    float beta = min(sqrt(0.5 / max(r - 1.0, 0.05)), 0.95);
    float gamma = rsqrt(1.0 - beta * beta);
    float3 tangent = normalize(float3(-x.z, 0, x.x));
    float delta = 1.0 / (gamma * (1.0 - beta * dot(tangent, towardObserver)));
    return delta * sqrt(saturate(1.0 - 1.0 / r));
}

void OmniGraphBlackHole_float(
    float3 PositionOS, float3 CameraOS, float2 ScreenUV, float SceneRawDepth, float Time,
    float4 Shape, float4 Disk, float4 Ring, float4 Look, float FixedTime,
    out float3 Color, out float Alpha)
{
    Color = 0;
    Alpha = 0;
    float time = FixedTime >= 0 ? FixedTime : Time;
    float3 origin = CameraOS;
    float3 direction = normalize(PositionOS - CameraOS);
    float2 hit = OmniGraphRaySphere(origin, direction, 0.5);
    float enter = max(hit.x, 0.0);
    if (hit.y < enter) return;
    float3 dx = ddx(direction), dy = ddy(direction);
    float pixelAngle = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-6);

    float boundary = max(Shape.x, 1.0);
    float scale = boundary / 0.5;
    float rin = Shape.y, rout = Shape.z;
    uint mode = (uint)(Shape.w + 0.5);
    float core = Ring.w > 0 ? Ring.w : boundary;
    float peakTemperature = Disk.x;
    float brightness = Disk.y;
    float seed = Disk.z;
    float innerPeriod = max(Disk.w, 0.1);
    float gain = mode == 0 ? Look.y : 1.0;
    float opticalDepth = Look.z;
    int stepCount = clamp((int)Look.w, 16, 512);

    float3 x = (origin + direction * enter) * scale;
    float3 v = direction;
    float3 startDirection = v;
    bool entering = dot(x, v) < 0.0;
    // 始点を画素ごとに歩幅の範囲でずらします（揃った歩幅による同心円の縞を、細かい白色ノイズへ変える）。
    float2 pixelCoord = floor(ScreenUV * _ScaledScreenParams.xy);
    float startJitter = OmniGraphHash3(int3((int)pixelCoord.x, (int)pixelCoord.y, 977)).x;
    {
        float r0 = length(x);
        x += v * startJitter * clamp(0.08 * r0 * r0 / (r0 + 2.0), 0.02, 2.0);
    }
    float impact = length(cross(x, v)) / boundary;
    float h2 = dot(cross(x, v), cross(x, v));
    float3 emission = 0;
    float transmittance = 1;
    bool captured = false;
    float pixelRs = pixelAngle * length(origin * scale);
    [loop] for (int i = 0; i < stepCount; i++)
    {
        float r = length(x);
        float dt = clamp(0.08 * r * r / (r + 2.0), 0.02, 2.0);
        float rhoHere = length(x.xz);
        float diskHalf = 0.06 * rhoHere + 0.05;
        if (mode == 0 && abs(x.y) < diskHalf * 4.0 && rhoHere > rin * 0.85 && rhoHere < rout * 1.1) dt = min(dt, max(diskHalf * 0.45, 0.025));
        // 中心から core までは厳密な曲がり、その外は曲がりを滑らかに弱めて境界の球でゼロにします。
        float taper = 1.0 - smoothstep(core, boundary, r);
        float3 a = -1.5 * h2 * x / (r * r * r * r * r) * taper;
        float3 vNext = v + a * dt;
        float3 xNext = x + vNext * dt;
        if (mode == 0 && transmittance > 0.01)
        {
            float3 m = (x + xNext) * 0.5;
            float rho = length(m.xz);
            float thickness = 0.06 * rho + 0.05;
            float vertical = exp(-pow(m.y / thickness, 2.0));
            if (vertical > 1e-3 && rho > rin * 0.9 && rho < rout * 1.05)
            {
                float edge = smoothstep(rout, rout * 0.82, rho) * smoothstep(rin * 0.95, rin * 1.1, rho);
                float profile = pow(rho / rin, -0.75) * pow(saturate(1.0 - sqrt(rin / rho)), 0.25) / 0.488;
                float g = OmniGraphRedshift(m, rho, -normalize(vNext));
                float footprint = max(pixelRs * 0.9, thickness * 0.5);
                float turbulence = OmniGraphDiskTurbulence(m, rho, time, innerPeriod, rin, footprint, seed, 3);
                float clump = saturate(turbulence - 0.15);
                float patch = lerp(0.15, 1.0, OmniGraphDiskPatchiness(m, rho, time, innerPeriod, rin, footprint, seed));
                float density = vertical * edge * clump * patch;
                float temperature = peakTemperature * profile * g;
                float3 chroma = OmniGraphBlackbodyChroma(temperature * OMNI_GRAPH_DISK_COLOR_TEMPERATURE_SCALE);
                float shift = saturate((g - 1.0) * 1.6 + 0.5);
                float3 tint = lerp(float3(1.0, 0.3, 0.12), float3(0.3, 0.5, 1.0), shift);
                chroma = lerp(chroma, tint, OMNI_GRAPH_DISK_DOPPLER_TINT * saturate(abs(g - 1.0) * 3.0));
                float3 source = chroma * pow(saturate(profile), 3.0) * pow(g, 3.0) * turbulence * patch;
                float alpha = density * opticalDepth / (thickness * 1.7725);
                float stepOpacity = 1.0 - exp(-alpha * dt);
                emission += transmittance * source * stepOpacity;
                transmittance *= 1.0 - stepOpacity;
            }
        }
        if (transmittance < 0.003) { x = xNext; v = vNext; break; }
        if (mode == 1)
        {
            float rr = length(xNext);
            float rho = length(xNext.xz);
            float shell = exp(-pow((rho - Ring.x) / max(Ring.y, 1e-3), 2.0)) * exp(-pow(xNext.y / (0.45 * rho + 0.3), 2.0));
            if (shell > 1e-3 && rr > 1.05)
            {
                float g = OmniGraphRedshift(xNext, rr, -normalize(vNext));
                float turbulence = OmniGraphDiskTurbulence(xNext, rr, time, innerPeriod, Ring.x, pixelRs * 0.9, seed, 2);
                float3 color = OmniGraphBlackbodyChroma(peakTemperature * g) * pow(g, 3.0) * shell * turbulence * (0.6 + Ring.z * 0.4);
                emission += transmittance * color * dt * 0.9;
            }
        }
        x = xNext; v = vNext;
        if (dot(x, x) < 1.0) { captured = true; break; }
        if (dot(x, x) > boundary * boundary * 1.0001 && dot(x, v) > 0.0) break;
    }
    // 歩数が尽きても、衝突径数が臨界値より小さく内向きに入った光線は必ず地平面へ落ちます（h は保存量）。
    if (!captured && entering && h2 < OMNI_GRAPH_BH_CRITICAL_IMPACT * OMNI_GRAPH_BH_CRITICAL_IMPACT) captured = true;
    // 不透明度は「光の曲がりが何画素か」で決めます（曲がりが 1 画素未満の所は透明にして、後ろの景色をそのまま見せる）。
    float3 endDirection = normalize(v);
    float bend = atan2(length(cross(endDirection, startDirection)), dot(endDirection, startDirection));
    float edgeFade = 1.0 - smoothstep(0.92, 1.0, impact);
    bool sky = SceneRawDepth == UNITY_RAW_FAR_CLIP_VALUE;
    float coverage = captured ? 1.0 : (sky ? smoothstep(0.4, 1.5, bend / pixelAngle) * edgeFade : 0.0);
    float3 background = captured || !sky ? 0 : OmniGraphStars(normalize(TransformObjectToWorldDir(endDirection)), pixelAngle) * Look.x;
    Color = emission * brightness * gain + background * transmittance * coverage;
    Alpha = max(coverage, 1.0 - transmittance);
}

void OmniGraphBlackHole_float(
    float3 PositionOS, float3 CameraOS, float2 ScreenUV, float SceneRawDepth, float Time,
    float4 Shape, float4 Disk, float4 Ring, float4 Look, out float3 Color, out float Alpha)
{
    OmniGraphBlackHole_float(PositionOS, CameraOS, ScreenUV, SceneRawDepth, Time,
        Shape, Disk, Ring, Look, -1.0, Color, Alpha);
}

#endif
