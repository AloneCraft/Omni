// CosmicScale の画像のガイドを持つ星雲の「形の模型」（Docs/Plans/CosmicNebula3D.md）。観測で分かっている立体の形を、
// 画像の面の座標 v（単位半径の球、xy = 画像の横・縦、z = 奥行き。主役のカメラは −z の側）の密度の式で表します。
// 色と明るさは画像（ガイド）が決め、ここは「各画素の光を視線のどの深さに置くか」だけを決めます。
// tint はその画素の画像の粗い色（ガイドのミップ COSMIC_NEBULA_TINT_LOD 段目、線形）。色で奥行きの置き方を変える模型
// （シンクロトロンの青白い光は体積を満たし、赤い繊維は殻に、など）が使います。視線の上では一定なので、正面の一致は保たれます。
// 主役のカメラから見た視線ごとの密度の積分（CosmicVolumeBake.compute の BakeGuideColumn）で割るので、正面は画像どおりになります。
// 数値は文献と画像の計測から決め、どの関数も compute と描画（CosmicVolumeShading.hlsl）で同じものを使います。
// 純粋な数式だけで、他の include に依存しません。
#ifndef COSMIC_NEBULA_MODELS_INCLUDED
#define COSMIC_NEBULA_MODELS_INCLUDED

// 模型の番号（CosmicVolumeAtlas.ModelOf と同じ）。0 は模型なし（カメラへ回した 1 枚の面で描く）。
#define COSMIC_NEBULA_MODEL_NONE 0
#define COSMIC_NEBULA_MODEL_RING 1
#define COSMIC_NEBULA_MODEL_HELIX 2
#define COSMIC_NEBULA_MODEL_CATSEYE 3
#define COSMIC_NEBULA_MODEL_CRAB 4
#define COSMIC_NEBULA_MODEL_ORION 5
#define COSMIC_NEBULA_MODEL_EAGLE 6
#define COSMIC_NEBULA_MODEL_TARANTULA 7

// 模型が読む画像の粗い色のミップの段（1024² のガイドで 64²）。compute と描画で同じ段を読みます。
#define COSMIC_NEBULA_TINT_LOD 4.0

float CosmicModelGauss(float x, float sigma) { return exp(-(x * x) / (sigma * sigma)); }

// 主役のカメラ（画像の面の座標で eye）から、画像の面（z = 0）の点 p を通る視線。カメラが面の手前に無いとき
// （eye.z ≥ −1.2）は、真っすぐ奥へ（z の向き）の視線にします（CosmicVolumeBake.compute の BakeGuided と同じ規則）。
void CosmicGuideRay(float2 p, float3 eye, out float3 origin, out float3 direction)
{
    if (eye.z < -1.2)
    {
        origin = eye;
        direction = normalize(float3(p, 0.0) - eye);
    }
    else
    {
        origin = float3(p, -2.0);
        direction = float3(0.0, 0.0, 1.0);
    }
}

// 点 v を主役のカメラから画像の面へ投影した位置。
float2 CosmicGuideProject(float3 v, float3 eye)
{
    if (eye.z < -1.2) return eye.xy + (v.xy - eye.xy) * (-eye.z / max(v.z - eye.z, 1e-4));
    return v.xy;
}

// ── 環状星雲（M57、NGC 6720） ──
// O'Dell ほか 2013（AJ 145, 92）: 主な環は中央に空洞のある不規則な円盤で、それに垂直な淡いローブがほぼ観測者の方向へ伸びる
// （2007 年の模型では半径 0.10・0.13・0.20 pc の三軸楕円体を、ほぼ極の方向から見ている）。
// 画像（heic1310a、視野 2.1′）の計測: 環の明るさの最大は半径 0.38（画像の半幅 = 1）、幅は約 0.25、長軸は横から −15°、短軸と長軸の比 0.86。
// 円盤の厚さとローブの長さは観測できないので、2007 年の模型の比（極方向 0.20 pc ÷ 赤道 0.13 pc ≈ 1.5）で決めます。
float CosmicRingNebulaModel(float3 v)
{
    // 環の軸: 視線（z）から少し傾けます（ほぼ極の方向から見ている）。
    float3 axis = normalize(float3(0.04, 0.10, 1.0));
    float3 major = normalize(float3(0.966, -0.259, 0.0) - axis * dot(float3(0.966, -0.259, 0.0), axis));
    float3 minor = cross(axis, major);
    float a = dot(v, major) / 0.42;
    float b = dot(v, minor) / 0.36;
    float h = dot(v, axis);
    float rho = sqrt(a * a + b * b);
    // 主な環（空洞のある厚い円盤）: 半径方向の幅 約 0.09、軸方向の厚さ 約 0.14。
    float ring = CosmicModelGauss((rho - 1.0) * 0.39, 0.085) * CosmicModelGauss(h, 0.14);
    // 軸の方向へ伸びるローブ（細長い楕円体の殻。赤道の半径は環と同じ、軸方向の半長 0.62）。
    float lobeRadius = length(float3(a, b, h / 0.62));
    float lobes = CosmicModelGauss(lobeRadius - 1.0, 0.13) * 0.3;
    // 外側の淡い暈（球殻）。
    float halo = CosmicModelGauss(length(v) - 0.72, 0.08) * 0.06;
    // 模型に乗らない画像の光を置く、画像の面のまわりの厚い層（ごく弱く）。
    float haze = CosmicModelGauss(v.z, 0.35) * 0.01;
    return ring + lobes + halo + haze;
}

// 軸 axis の向きに伸びた楕円体の殻（axis 方向の半長 c、それに垂直な 2 方向の半径 a・b、b の向き side）。width は殻の相対の幅。
float CosmicModelEllipsoidShell(float3 v, float3 center, float3 axis, float3 side, float a, float b, float c, float width)
{
    float3 d = v - center;
    float3 other = cross(axis, side);
    float3 e = float3(dot(d, side) / b, dot(d, other) / a, dot(d, axis) / c);
    return CosmicModelGauss(length(e) - 1.0, width);
}

// 中心 center、軸 axis、半径 radius の円環（太さ: 半径方向 radial、軸方向 height）。
float CosmicModelTorus(float3 v, float3 center, float3 axis, float radius, float radial, float height)
{
    float3 d = v - center;
    float h = dot(d, axis);
    float rho = length(d - axis * h);
    return CosmicModelGauss(rho - radius, radial) * CosmicModelGauss(h, height);
}

// ── らせん星雲（NGC 7293） ──
// O'Dell ほか 2004（AJ 128, 2339）: 直径 499″ の内側の円盤（軸の方向に淡いガス）と、その面に大きく傾いた直径 742″ の外側の輪（円環）、
// さらに外の直径 1500″ の輪。画像（eso1205a、視野 37.5′ = 半幅 1125″）では内側の円盤の半径 0.22、外側の輪 0.33、最も外側 0.67。
// 傾きは文献で値が揃わない（両者の角は約 78° とする報告がある）ので、画像の楕円（長軸の向き (−0.76, −0.65)、短軸 ÷ 長軸 ≈ 0.65）に合うように、
// 内側の円盤は視線から 20°、外側の輪は反対へ 50° 傾けます（両者の角 70°）。
float CosmicHelixNebulaModel(float3 v)
{
    float3 major = normalize(float3(-0.76, -0.65, 0.0));
    float3 minor = float3(-major.y, major.x, 0.0);
    float3 innerAxis = normalize(float3(0, 0, 1) * cos(radians(20.0)) + minor * sin(radians(20.0)));
    float3 outerAxis = normalize(float3(0, 0, 1) * cos(radians(50.0)) - minor * sin(radians(50.0)));
    float h = dot(v, innerAxis);
    float rho = length(v - innerAxis * h) / 0.22;
    // 内側の円盤（縁に向かって明るい厚い円盤）と、軸の方向の淡いガス（細長い楕円体の殻）。
    float disk = CosmicModelGauss(rho - 0.7, 0.45) * CosmicModelGauss(h, 0.07);
    float lobes = CosmicModelGauss(sqrt(rho * rho + (h / 0.5) * (h / 0.5)) - 1.0, 0.15) * 0.15;
    float outer = CosmicModelTorus(v, 0, outerAxis, 0.33, 0.05, 0.06);
    float outermost = CosmicModelTorus(v, 0, normalize(float3(0.0, 0.26, 1.0)), 0.67, 0.07, 0.10) * 0.25;
    float haze = CosmicModelGauss(v.z, 0.35) * 0.01;
    return disk + lobes + outer + outermost + haze;
}

// ── キャッツアイ星雲（NGC 6543、中心部） ──
// Reed ほか 1999（AJ 118, 2430）: 重なった細長い泡（楕円体の殻）が中心にあり、両端に結節（ジェット）、外側を同心の淡い殻の環が囲む。
// 画像（heic0414a、視野 1.17′）の計測: 中心部の長軸の向き (0.63, 0.78)、広がり（標準偏差）0.26 × 0.30。泡の傾きは観測から一意に決まらないので、
// 2 つの泡の長軸を視線から互いに反対へ傾け、正面から重なって見えるようにします。
float CosmicCatsEyeNebulaModel(float3 v)
{
    float3 major = normalize(float3(0.63, 0.78, 0.0));
    float3 minor = float3(-major.y, major.x, 0.0);
    float3 z = float3(0, 0, 1);
    float3 axisA = normalize(major * cos(radians(30.0)) + z * sin(radians(30.0)));
    float3 sideA = minor;
    float3 inPlaneB = major * cos(radians(35.0)) + minor * sin(radians(35.0));
    float3 axisB = normalize(inPlaneB * cos(radians(25.0)) - z * sin(radians(25.0)));
    float3 sideB = normalize(cross(z, inPlaneB));
    float bubbleA = CosmicModelEllipsoidShell(v, 0, axisA, sideA, 0.20, 0.20, 0.36, 0.10);
    float bubbleB = CosmicModelEllipsoidShell(v, 0, axisB, sideB, 0.16, 0.16, 0.30, 0.10) * 0.8;
    // 両端の結節（ジェットの先）。
    float knots = (CosmicModelGauss(length(v - (major * 0.6 + z * 0.15)), 0.07) + CosmicModelGauss(length(v + (major * 0.6 + z * 0.15)), 0.07)) * 0.6;
    // 同心の淡い殻の環（外へ行くほど弱く）と、全体の淡い暈。
    float r = length(v);
    float rings = 0.0;
    [unroll] for (int i = 0; i < 5; i++) rings += CosmicModelGauss(r - (0.42 + 0.1 * i), 0.025) * (0.07 - 0.01 * i);
    float halo = CosmicModelGauss(r, 0.8) * 0.02;
    return bubbleA + bubbleB + knots + rings + halo;
}

// ── かに星雲（M1） ──
// Hester 2008（ARA&A 46, 127）: 長軸 4.4 pc・短軸 2.9 pc の楕円体で、中を満たす青白いシンクロトロンの光と、表面近くの殻に赤橙の繊維。
// 画像（heic0515a、視野 6.41′）の計測: 長軸の向き (−0.75, −0.66)、画像の中で半長 0.85・半短 0.6。奥行きの半径は短軸と同じとし、
// 長軸を視線へ 15° 傾けます。画像の色が赤いほど殻（繊維）へ、青白いほど体積の全体（シンクロトロン）へ置きます。
float CosmicCrabNebulaModel(float3 v, float3 tint)
{
    float3 z = float3(0, 0, 1);
    float3 skyMajor = normalize(float3(-0.75, -0.66, 0.0));
    float3 axis = normalize(skyMajor * cos(radians(15.0)) + z * sin(radians(15.0)));
    float3 side = float3(-skyMajor.y, skyMajor.x, 0.0);
    float3 other = cross(axis, side);
    float3 e = float3(dot(v, axis) / 0.85, dot(v, side) / 0.60, dot(v, other) / 0.62);
    float r = length(e);
    float filled = 1.0 - smoothstep(0.7, 1.0, r);
    float shell = CosmicModelGauss(r - 0.82, 0.14);
    float red = tint.r / max(tint.r + tint.g + tint.b, 1e-4);
    float filaments = saturate((red - 0.3) / 0.3);
    float haze = CosmicModelGauss(v.z, 0.35) * 0.01;
    return lerp(filled * 0.6, shell, filaments) + haze;
}

// 中心 center、手前（−z）へ開いた放物面の発光層（中心の深さ depth、曲がり curvature、厚さ thickness）。HII 領域の、分子雲の手前の面に
// できた電離の面（ブリスター）。縁ほど観測者の方へ回り込みます。
float CosmicModelBlister(float3 v, float2 center, float depth, float curvature, float thickness)
{
    float2 d = v.xy - center;
    float surface = depth - curvature * dot(d, d);
    return CosmicModelGauss(v.z - surface, thickness * (1.0 + dot(d, d)));
}

// 線分 a–b のまわりの半径 radius の柱（両端は丸い）。
float CosmicModelCapsule(float3 v, float3 a, float3 b, float radius)
{
    float3 ab = b - a;
    float t = saturate(dot(v - a, ab) / max(dot(ab, ab), 1e-6));
    return CosmicModelGauss(length(v - (a + ab * t)), radius);
}

// ── オリオン大星雲（M42） ──
// O'Dell 2001（ARA&A 39, 99）: 明るい星雲は、分子雲 OMC-1 の手前の面にできた凹んだ薄い電離の層（ブリスター）で、
// その手前にトラペジウム（θ1 Ori C）があり、さらに手前を中性のガスと塵の「ベール」が覆う。
// 画像（heic0601a、視野 30′）の計測: 明るい中心核は p ≈ (−0.10, 0.08)、M43 は左上 (−0.41, 0.65) の小さな別の星雲。
float CosmicOrionNebulaModel(float3 v)
{
    float layer = CosmicModelBlister(v, float2(-0.10, 0.08), 0.28, 0.5, 0.06);
    // M43（小さな球殻に近い電離領域）。
    float m43 = CosmicModelGauss(length(v - float3(-0.41, 0.65, 0.1)) - 0.10, 0.05) * 0.8;
    float haze = CosmicModelGauss(v.z - 0.1, 0.35) * 0.01;
    return layer + m43 + haze;
}

// ── わし星雲（M16） ──
// 星団 NGC 6611 が吹き払った空洞の奥の壁（ブリスター）と、壁から突き出す柱（創造の柱）。McLeod ほか 2015（MUSE）: 柱は星団の手前・
// 星団・奥の 3 層に分かれ、柱 1 は北半分が星団の奥、南半分が手前の 2 本の重なり、柱 2・3 は星団と観測者の間にある。
// 画像（eso0926a、視野 32′）の計測: 明るい空洞の中心は p ≈ (0.0, −0.1)、柱は p ≈ (−0.12〜0.0, −0.36〜−0.22) の小さな暗い構造。
float CosmicEagleNebulaModel(float3 v)
{
    float wall = CosmicModelBlister(v, float2(0.0, -0.1), 0.3, 0.45, 0.07);
    // 柱: 根元は奥の壁、先は星団の方（手前・上）へ傾きます。柱 1 の北半分は奥、南半分と柱 2・3 は手前。
    float pillars = CosmicModelCapsule(v, float3(-0.12, -0.37, 0.22), float3(-0.11, -0.29, 0.14), 0.022)
                  + CosmicModelCapsule(v, float3(-0.11, -0.29, 0.05), float3(-0.10, -0.22, -0.02), 0.020)
                  + CosmicModelCapsule(v, float3(-0.05, -0.37, 0.02), float3(-0.05, -0.30, -0.06), 0.018)
                  + CosmicModelCapsule(v, float3(0.00, -0.36, 0.0), float3(0.00, -0.31, -0.05), 0.014);
    float haze = CosmicModelGauss(v.z - 0.1, 0.35) * 0.01;
    return wall + pillars * 3.0 + haze;
}

// ── タランチュラ星雲（大マゼラン雲の 30 Doradus） ──
// Chu と Kennicutt 1994: 中心の星団 R136 のまわりに、大きさの違う複数の泡（殻）が重なる。R136 は画像（tarantula、視野 13.4′ × 13.7′）の
// 中心の座標とほぼ同じ位置（p ≈ (−0.02, 0.06)）。泡の配置は画像の大きな空洞（暗い穴）に合わせた概略です。
float CosmicTarantulaNebulaModel(float3 v)
{
    float3 core = float3(-0.02, 0.06, 0.0);
    float shells = CosmicModelGauss(length(v - core) - 0.30, 0.05)
                 + CosmicModelGauss(length(v - float3(0.42, 0.30, 0.12)) - 0.24, 0.05) * 0.8
                 + CosmicModelGauss(length(v - float3(-0.45, 0.28, -0.10)) - 0.22, 0.05) * 0.8
                 + CosmicModelGauss(length(v - float3(0.35, -0.42, -0.08)) - 0.26, 0.05) * 0.8
                 + CosmicModelGauss(length(v - float3(-0.38, -0.40, 0.15)) - 0.24, 0.05) * 0.8;
    float wall = CosmicModelBlister(v, core.xy, 0.38, 0.35, 0.08) * 0.6;
    float haze = CosmicModelGauss(v.z - 0.1, 0.35) * 0.01;
    return shells + wall + haze;
}

// 塵の薄い層を置く深さ: 主役の視線の上で、模型の放射の積分がこの割合に達する所。惑星状星雲と超新星残骸は半分（塵は放射と混ざる）、
// HII 領域は手前（オリオンのベールは星雲の全体の手前、わし・タランチュラの暗い構造は手前寄り）。
float CosmicNebulaDustFraction(uint model)
{
    float fraction = 0.5;
    if (model == COSMIC_NEBULA_MODEL_ORION) fraction = 0.02;
    else if (model == COSMIC_NEBULA_MODEL_EAGLE) fraction = 0.2;
    else if (model == COSMIC_NEBULA_MODEL_TARANTULA) fraction = 0.3;
    return fraction;
}

// 戻り値は 1 か所で返します（ループの中から呼ぶと、途中の return が「初期化されていない可能性のある変数」の警告になったため）。
float CosmicNebulaModelDensity(uint model, float3 v, float3 tint)
{
    float density = 0.0;
    if (model == COSMIC_NEBULA_MODEL_RING) density = CosmicRingNebulaModel(v);
    else if (model == COSMIC_NEBULA_MODEL_HELIX) density = CosmicHelixNebulaModel(v);
    else if (model == COSMIC_NEBULA_MODEL_CATSEYE) density = CosmicCatsEyeNebulaModel(v);
    else if (model == COSMIC_NEBULA_MODEL_CRAB) density = CosmicCrabNebulaModel(v, tint);
    else if (model == COSMIC_NEBULA_MODEL_ORION) density = CosmicOrionNebulaModel(v);
    else if (model == COSMIC_NEBULA_MODEL_EAGLE) density = CosmicEagleNebulaModel(v);
    else if (model == COSMIC_NEBULA_MODEL_TARANTULA) density = CosmicTarantulaNebulaModel(v);
    return density;
}

#endif
