// ブラックホール（CosmicBlackHole）。境界の球の中で、シュバルツシルト時空の光線（ヌル測地線）を数値積分します。
// 単位はシュバルツシルト半径 Rs = 1。光線をカメラから逆にたどり、加速度 a = −(3/2)·h²·x/|x|⁵（h = |x × v| は保存量）で曲げます
// （空間への射影がシュバルツシルトのヌル測地線と一致する、実時間描画でよく使われる形）。
// ・r < 1 で事象の地平面に吸い込まれた光線は黒（影）。影の見かけの半径は √27/2 Rs ≈ 2.6 Rs になり、地平面より大きく見えます。
// ・降着円盤（mode 0: クエーサー型）: 外側ほど厚くなる体積の円盤（赤道面 = 物体空間の y = 0）を、曲がった光線に沿ってたどります。
//   円盤の裏側を回り込んだ光で、円盤の上下に裏側の像ができます。温度は r^(−3/4)(1−√(r_in/r))^(1/4)、ケプラー回転（Ω ∝ r^−1.5）のドップラー効果と重力赤方偏移
//   g = δ√(1−1/r) で、近づく側が明るく青く、遠ざかる側が暗く赤くなります（強度 ∝ g⁴、色温度 ∝ g）。
// ・mode 1: EHT で撮影された M87*・いて座A* のような、光子リングの近くの光学的に薄い高温のガス（体積の放射）。
// ・模様: 円盤の乱流ノイズを内側ほど速く回し（差動回転）、2位相の周期リセットで巻きすぎを防ぎます。
// ・背景: 曲がった光線の向きの星空（CosmicSky の関数）。不透明度は光の曲がりの大きさで決め、曲がりの小さい所は透明にして
//   後ろの本物の景色をそのまま見せます。曲げた星空で置き換えるのは、深度テクスチャで何も描かれていない（空の）画素だけです
//   （画面内の天体はレンズで曲げません。手前の天体のずれた二重像や、隣の天体が星空で塗りつぶされるのを防ぐ割り切り）。
// ・曲がりの範囲: 実際の曲がりは弱い場で 2Rs/b と遠くまで続くので、境界の球（15 Rs）で打ち切ると縁で急に歪みが始まります。
//   中心から core（6 Rs）までは厳密に積分し、その外は境界（15 Rs）でゼロになるよう滑らかに弱めます。隣の天体が球の中に入ることがあり、
//   その場合も空の画素だけが置き換わるので天体は消えません。
// _CosmicP0: x = 境界の球の半径（Rs）、y = 円盤の内縁（Rs）、z = 外縁（Rs）、w = 形（0 薄い円盤、1 光子リング型）。
// _CosmicP1: x = 円盤の最高温度（K）、y = 明るさ、z = ジェットの強さ、w = 円盤の内縁の回転の表示周期（秒）。
// _CosmicP2: x = リングの半径（Rs）、y = リングの幅（Rs）、z = 乱流の強さ、w = 厳密に曲げる範囲の半径 core（Rs、外側は境界の球まで滑らかに弱める）。
// 深度はブラックホールの中心の深度を書きます（境界の球の面の深度だと、球の中にある隣の天体を影・円盤で上書きするため）。
#ifndef COSMIC_BLACK_HOLE_SHADING_INCLUDED
#define COSMIC_BLACK_HOLE_SHADING_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#include "Assets/Omni/Demo/CosmicScale/Shaders/Common/CosmicSkyFunctions.hlsl"

#define COSMIC_BH_STEPS 200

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

// 背景: 曲がった光線の向きの星空（CosmicSky の関数、画面の解像度のまま鋭い）。
float3 CosmicBackground(float3 directionOS, float pixelAngle)
{
    float3 world = OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalDirection(directionOS) : normalize(TransformObjectToWorldDir(directionOS));
    return CosmicSkyColor(world, pixelAngle);
}

float4 CosmicShellShade(CosmicRay ray)
{
    float boundary = _CosmicP0.x;
    float scale = boundary / 0.5;
    float rin = _CosmicP0.y, rout = _CosmicP0.z;
    float core = _CosmicP2.w > 0 ? _CosmicP2.w : boundary;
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
        float dt = clamp(0.08 * r * r / (r + 2.0), 0.02, 2.0);
        // 体積の円盤（mode 0）の中と近くでは、厚さに合わせて歩幅を細かくします（薄い層を飛び越えないため）。
        float rhoHere = length(x.xz);
        float diskHalf = 0.06 * rhoHere + 0.05;
        if (mode == 0 && abs(x.y) < diskHalf * 4.0 && rhoHere > rin * 0.85 && rhoHere < rout * 1.1) dt = min(dt, max(diskHalf * 0.45, 0.025));
        // 中心から core までは厳密な曲がり、その外は曲がりを滑らかに弱めて境界の球でゼロにします
        // （実際の曲がりは 2Rs/b で遠くまで続くため、境界で急に歪みが始まって見えないよう連続的に減衰させる近似）。
        float taper = 1.0 - smoothstep(core, boundary, r);
        float3 a = -1.5 * h2 * x / (r * r * r * r * r) * taper;
        float3 vNext = v + a * dt;
        float3 xNext = x + vNext * dt;
        if (mode == 0 && transmittance > 0.01)
        {
            // 体積の円盤: 外側ほど厚くなる（フレアした）ガスの層。密度はケプラー回転で流れる乱流（内側ほど速い）で塊と筋になり、
            // 曲がった光線に沿ってたどるので、円盤の裏側の像も光子リングの近くの像も同じ積分から出ます。
            // 源関数 S（色）と光学的厚さで積分します（emission += T·S·(1 − e^(−α·dt))）。
            float3 m = (x + xNext) * 0.5;
            float rho = length(m.xz);
            float thickness = 0.06 * rho + 0.05;
            float vertical = exp(-pow(m.y / thickness, 2.0));
            if (vertical > 1e-3 && rho > rin * 0.9 && rho < rout * 1.05)
            {
                float edge = smoothstep(rout, rout * 0.82, rho) * smoothstep(rin * 0.95, rin * 1.1, rho);
                float profile = pow(rho / rin, -0.75) * pow(saturate(1.0 - sqrt(rin / rho)), 0.25) / 0.488;
                float g = CosmicRedshift(m, rho, -normalize(vNext));
                float turbulence = CosmicDiskTurbulence(m, rho, t, _CosmicP1.w, rin, max(pixelRs * 0.9, thickness * 0.5), seed, 3);
                float clump = saturate(turbulence - 0.25);
                float density = vertical * edge * clump * clump;
                float temperature = peakTemperature * profile * g;
                float3 source = CosmicBlackbodyChroma(temperature) * pow(saturate(profile), 3.0) * pow(g, 4.0) * turbulence;
                // 中央の面を垂直に横切ると光学的厚さがおよそ 2.5（従来の薄い円盤の不透明度 0.92 に相当）。
                // 近距離で粒子（VFX）が円盤を描く間は、その重み（_CosmicState.z）の分だけ薄めます。
                float alpha = density * 2.5 / (thickness * 1.7725) * (1.0 - _CosmicState[CosmicBodyIndex()].z);
                float stepOpacity = 1.0 - exp(-alpha * dt);
                emission += transmittance * source * stepOpacity;
                transmittance *= 1.0 - stepOpacity;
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
                float turbulence = CosmicDiskTurbulence(xNext, rr, t, _CosmicP1.w, _CosmicP2.x, pixelRs * 0.9, seed, 2);
                float3 color = CosmicBlackbodyChroma(peakTemperature * g) * pow(g, 3.0) * shell * turbulence * (0.6 + _CosmicP2.z * 0.4);
                emission += transmittance * color * dt * 0.9;
            }
        }
        if (_CosmicP1.z > 0)
        {
            // 相対論的ジェット（自転軸 ±y に沿った細い円錐、青白い）。
            float rho = length(xNext.xz);
            // 根元は影（半径 2.6 Rs）の外から立ち上げます（影に重なると、照らされた球の明暗のように見えたため）。
            float jet = exp(-pow(rho / (0.12 * abs(xNext.y) + 0.25), 2.0)) * exp(-abs(xNext.y) / (boundary * 0.6)) * smoothstep(3.5, 6.0, abs(xNext.y));
            emission += transmittance * float3(0.55, 0.7, 1.0) * jet * _CosmicP1.z * dt * 0.08;
        }
        x = xNext; v = vNext;
        if (dot(x, x) < 1.0) { captured = true; break; }
        if (dot(x, x) > boundary * boundary * 1.0001 && dot(x, v) > 0.0) break;
    }
    // 不透明度は「光の曲がりが何画素か」で決めます。曲がりが1画素未満の所は透明にして後ろの本物の景色をそのまま見せ、
    // それより内側を曲げた星空で置き換えます。曲がりは中心から外へ連続的に小さくなるので、置き換えの境目は見えません。
    // （画面内の天体を不透明テクスチャから引いて曲げる方式は、手前の天体のずれた二重像を出したため使いません。）
    // acos(dot) は小さい角で丸め誤差が大きく（1 − dot の最小単位で約 3e-4 rad ≒ 0.3 画素）、曲がっていない光線にも
    // 偽の不透明度が出て境界の球の縁が直線の境目として見えたため、外積の大きさとの atan2 で求めます。
    float3 endDirection = normalize(v);
    float bend = atan2(length(cross(endDirection, startDirection)), dot(endDirection, startDirection));
    float edge = 1.0 - smoothstep(0.92, 1.0, impact);
    float rawDepth = SampleSceneDepth(ray.screenUV);
    bool sky = rawDepth == UNITY_RAW_FAR_CLIP_VALUE;
    float coverage = captured ? 1.0 : (sky ? smoothstep(0.4, 1.5, bend / max(ray.pixelAngle, 1e-6)) * edge : 0.0);
    float3 background = captured ? 0 : CosmicBackground(normalize(v), ray.pixelAngle);
    float3 color = emission * brightness + background * transmittance * coverage;
    return float4(color, max(coverage, 1.0 - transmittance));
}

#endif
