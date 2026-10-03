// ブラックホール（CosmicBlackHole）。境界の球の中で、シュバルツシルト時空の光線（ヌル測地線）を数値積分します。
// 単位はシュバルツシルト半径 Rs = 1。光線をカメラから逆にたどり、加速度 a = −(3/2)·h²·x/|x|⁵（h = |x × v| は保存量）で曲げます
// （空間への射影がシュバルツシルトのヌル測地線と一致する、実時間描画でよく使われる形）。
// ・r < 1 で事象の地平面に吸い込まれた光線は黒（影）。影の見かけの半径は √27/2 Rs ≈ 2.6 Rs になり、地平面より大きく見えます。
// ・降着円盤（mode 0: 薄い円盤、クエーサー型）: 光線が赤道面（物体空間の y = 0）を横切る点で放射を足します。円盤の裏側を回り込んだ光で、
//   円盤の上下に裏側の像ができます。温度は r^(−3/4)(1−√(r_in/r))^(1/4)、ケプラー回転（Ω ∝ r^−1.5）のドップラー効果と重力赤方偏移
//   g = δ√(1−1/r) で、近づく側が明るく青く、遠ざかる側が暗く赤くなります（強度 ∝ g⁴、色温度 ∝ g）。
// ・mode 1: EHT で撮影された M87*・いて座A* のような、光子リングの近くの光学的に薄い高温のガス（体積の放射）。
// ・模様: 円盤の乱流ノイズを内側ほど速く回し（差動回転）、2位相の周期リセットで巻きすぎを防ぎます。
// ・背景: 曲がった光線の向きが画面内なら不透明テクスチャ（_CameraOpaqueTexture、カメラごとに有効化）、画面外なら CosmicSky の関数。
//   境界の球の近くでは曲がりを元の向きへ戻し、球の外の本物の背景とつなげます（境界の継ぎ目を消すための近似）。
// _CosmicP0: x = 境界の球の半径（Rs）、y = 円盤の内縁（Rs）、z = 外縁（Rs）、w = 形（0 薄い円盤、1 光子リング型）。
// _CosmicP1: x = 円盤の最高温度（K）、y = 明るさ、z = ジェットの強さ、w = 円盤の内縁の回転の表示周期（秒）。
// _CosmicP2: x = リングの半径（Rs）、y = リングの幅（Rs）、z = 乱流の強さ。
#ifndef COSMIC_BLACK_HOLE_SHADING_INCLUDED
#define COSMIC_BLACK_HOLE_SHADING_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
#include "Assets/Omni/Demo/CosmicScale/Shaders/Common/CosmicSkyFunctions.hlsl"

#define COSMIC_BH_STEPS 180

// 円盤の乱流の明るさ（0.3..1.6 程度）。点 x（Rs）を内側ほど速く回して標本化します。
float CosmicDiskTurbulence(float3 x, float r, float t, float innerPeriod, float rin, float footprint, float seed, int octaves)
{
    float value = 0;
    [unroll] for (int j = 0; j < 2; j++)
    {
        float tau, weight, epoch;
        float period = innerPeriod * 3.0;
        CosmicFlowPhase(t, period, j, tau, weight, epoch);
        float omega = 6.2831853 / innerPeriod * pow(max(r / rin, 1.0), -1.5);
        float3 p = CosmicRotateY(x, -omega * tau * period);
        float3 domain = p * 0.9 + (CosmicHash3(int3((int)epoch, j, (int)seed)) - 0.5) * 5.0;
        float n = CosmicFbmTex(domain, octaves, footprint, 2.1, 0.55);
        float rings = 0.5 + 0.5 * sin(r * 3.1 + n * 2.5);
        value += (0.55 + 0.7 * (0.5 + 0.5 * n) * (0.6 + 0.4 * rings)) * weight;
    }
    return value;
}

// 速度 β（局所静止観測者から見たケプラー円運動）と、光子の向き（観測者へ）から、ドップラー因子 × 重力赤方偏移 g。
float CosmicRedshift(float3 x, float r, float3 towardObserver)
{
    float beta = min(sqrt(0.5 / max(r - 1.0, 0.05)), 0.95);
    float gamma = rsqrt(1.0 - beta * beta);
    float3 tangent = normalize(float3(-x.z, 0, x.x));
    float delta = 1.0 / (gamma * (1.0 - beta * dot(tangent, towardObserver)));
    return delta * sqrt(saturate(1.0 - 1.0 / r));
}

// 背景: 星空は CosmicSky の関数で画面の解像度のまま鋭く描き、画面内の天体（不透明テクスチャ）は明るい部分だけを重ねます
// （不透明テクスチャは縮小されていて星がぼけるため、星空そのものには使いません）。
float3 CosmicBackground(float3 directionOS, float pixelAngle)
{
    float3 world = OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalDirection(directionOS) : normalize(TransformObjectToWorldDir(directionOS));
    float3 view = OmniRadialUsesLogicalTransform() ? OmniRadialCameraRelativeToView(world) : mul((float3x3)UNITY_MATRIX_V, world);
    float3 sky = CosmicSkyColor(world, pixelAngle);
    if (view.z < -1e-3)
    {
        float4 clip = mul(UNITY_MATRIX_P, float4(view, 1.0));
        float2 ndc = clip.xy / clip.w;
        if (all(abs(ndc) < 0.995))
        {
            float2 uv = ndc * 0.5 + 0.5;
#if UNITY_UV_STARTS_AT_TOP
            uv.y = 1.0 - uv.y;
#endif
            return sky + max(SampleSceneColor(uv) - 0.08, 0.0);
        }
    }
    return sky;
}

float4 CosmicShellShade(CosmicRay ray)
{
    float boundary = _CosmicP0.x;
    float scale = boundary / 0.5;
    float rin = _CosmicP0.y, rout = _CosmicP0.z;
    uint mode = (uint)(_CosmicP0.w + 0.5);
    float peakTemperature = _CosmicP1.x;
    float brightness = _CosmicP1.y * CosmicEmission();
    float t = CosmicSeconds();
    float seed = _CosmicBody.z;

    float3 x = (ray.origin + ray.direction * ray.enter) * scale;
    float3 v = ray.direction;
    float3 startDirection = v;
    float impact = length(cross(x, v)) / boundary;
    float h2 = dot(cross(x, v), cross(x, v));
    float3 emission = 0;
    float transmittance = 1;
    bool captured = false;
    float pixelRs = ray.pixelAngle * length(ray.origin * scale);
    [loop] for (int i = 0; i < COSMIC_BH_STEPS; i++)
    {
        float r = length(x);
        float dt = clamp(0.06 * r * r / (r + 2.0), 0.015, 0.5);
        float3 a = -1.5 * h2 * x / (r * r * r * r * r);
        float3 vNext = v + a * dt;
        float3 xNext = x + vNext * dt;
        if (mode == 0 && x.y * xNext.y < 0.0)
        {
            float f = x.y / (x.y - xNext.y);
            float3 c = lerp(x, xNext, f);
            float rc = length(c.xz);
            if (rc > rin && rc < rout && transmittance > 0.01)
            {
                float profile = pow(rc / rin, -0.75) * pow(saturate(1.0 - sqrt(rin / rc)), 0.25) / 0.488;
                float g = CosmicRedshift(c, rc, -normalize(vNext));
                float turbulence = CosmicDiskTurbulence(c, rc, t, _CosmicP1.w, rin, pixelRs * 0.9, seed, 5);
                float edge = smoothstep(rout, rout * 0.82, rc) * smoothstep(rin, rin * 1.08, rc);
                float temperature = peakTemperature * profile * g;
                float3 color = CosmicBlackbodyChroma(temperature) * pow(saturate(profile), 3.0) * pow(g, 4.0) * turbulence * edge;
                float alpha = 0.92 * edge;
                emission += transmittance * alpha * color;
                transmittance *= 1.0 - alpha;
            }
        }
        if (mode == 1)
        {
            // 光子リング型: リング半径のまわりの厚いトーラス状の高温ガス（光学的に薄い）。
            float rr = length(xNext);
            float rho = length(xNext.xz);
            float shell = exp(-pow((rho - _CosmicP2.x) / _CosmicP2.y, 2.0)) * exp(-pow(xNext.y / (0.45 * rho + 0.3), 2.0));
            if (shell > 1e-3 && rr > 1.05)
            {
                float g = CosmicRedshift(xNext, rr, -normalize(vNext));
                // 体積の放射は歩数ぶん評価するので、オクターブを減らします（光学的に薄く、細部は平均されて見えにくい）。
                float turbulence = CosmicDiskTurbulence(xNext, rr, t, _CosmicP1.w, _CosmicP2.x, pixelRs * 0.9, seed, 3);
                float3 color = CosmicBlackbodyChroma(peakTemperature * g) * pow(g, 3.0) * shell * turbulence * (0.6 + _CosmicP2.z * 0.4);
                emission += transmittance * color * dt * 0.9;
            }
        }
        if (_CosmicP1.z > 0)
        {
            // 相対論的ジェット（自転軸 ±y に沿った細い円錐、青白い）。
            float rho = length(xNext.xz);
            float jet = exp(-pow(rho / (0.12 * abs(xNext.y) + 0.25), 2.0)) * exp(-abs(xNext.y) / (boundary * 0.6)) * smoothstep(1.5, 3.0, abs(xNext.y));
            emission += transmittance * float3(0.55, 0.7, 1.0) * jet * _CosmicP1.z * dt * 0.08;
        }
        x = xNext; v = vNext;
        if (dot(x, x) < 1.0) { captured = true; break; }
        if (dot(x, x) > boundary * boundary * 1.0001 && dot(x, v) > 0.0) break;
    }
    // 境界の球の近くでは曲がりを元の向きへ戻し、球の外の本物の背景とつなげます。
    float blend = smoothstep(0.62, 0.98, impact);
    float3 outDirection = normalize(lerp(normalize(v), startDirection, blend));
    float3 background = captured ? 0 : CosmicBackground(outDirection, ray.pixelAngle);
    float coverage = 1.0 - smoothstep(0.88, 1.0, impact);
    float3 color = emission * brightness + background * transmittance * coverage;
    return float4(color, coverage);
}

#endif
