// アステリアの空に見える超大質量ブラックホール（Schwarzschild: 影・光子リング・重力レンズ・降着円盤・ドップラー効果・フレア・コロナ）。
// AsteriaSky.hlsl が AsteriaBlackHoleSky を呼びます。設計は DevelopmentDocs/Plans/AsteriaBlackHole.md（§13 と §17 の実装メモ）。
//
// ── 方式 ──
// 単位は Rs = 2GM/c^2 = 1。観測者（アステリア）は距離 r_o（78.322 Rs。惑星での全放射 937 W/m^2 と f = 4.5e-7 から決まる。円盤 3〜20 Rs の見かけは平坦な幾何で 28.65°、影の直径 3.78°）の静止観測者。
// 光線は面内で d^2u/dphi^2 + u = (3/2) u^2（u = 1/r）に従い、画素の方向とブラックホールの方向のなす角 psi から
// 衝突径数 b = r_o sin(psi) / sqrt(1 - 1/r_o) が決まる。画素ごとの積分はせず、C#（AsteriaBlackHoleLens）が起動時に作る表を引く:
//   _AsteriaBhLens        u(b, phi)（RHalf。観測者から逆にたどった光線の、面内角 phi での 1/r。b は b_c の近くを細かく取る非一様な軸）
//   _AsteriaBhDeflection  全偏向角 alpha(b)（RHalf。背景の星のずらしに使う）
//   _AsteriaBhChroma      黒体の色の表（RGBAHalf。全放射輝度 1 あたりの線形 sRGB を 5,013 K の R 成分で割った値）。演出の色（_AsteriaBlackHole3.w = 0）が引く
//   _AsteriaBhChromaPhysical  物理の色（_AsteriaBlackHole3.w = 1）の黒体の色の表（RGBAHalf、300〜40,000 K の 512 点）。値は上と同じ色の 1/8 乗（補間後に 8 乗する。低温の可視の割合が桁で小さいので）
// 円盤面（赤道面）を光線が k 回目に横切る面内角は phi_k = k pi - delta、delta = atan2(sin el, cos el cos(alpha))（alpha は像の上から右へ測った方位）。
// 横切る半径 r_k = 1 / u(b, phi_k) が円盤（ISCO 3 Rs ～ 20 Rs）の中なら、そこの放射が見える（k = 1 一次像、2 二次像、3 三次像）。
// 円盤は幾何学的に薄く、縁（内縁・外縁）で不透明度が滑らかに 0 へ落ちる（縁のちらつきを防ぐ）。手前の像が奥の像を隠す（前から合成）。
// 仰角の大きさは 1° 以上に収める（C# が渡す）。厚み 0 の円盤を真横から見ると一次像が消えるので、H/r ≈ 0.017 の最小の厚みを持たせる。
// 画素の位置から b・alpha を求めるときは、角を経由しない: d が単位ベクトルなので sin(psi) = rho = |(X, Y)| から b を求め、方位は (Y, X)/rho の cos・sin をそのまま使う。
// acos(dot) は float の刻みが粗く、D3D の atan2・sin も 1e-5 ほどの誤差があり、影の縁と光子リングが数画素の幅なので崩れる（atan2 で b を求めると影の縁が 1e-3 Rs ずれた）。
// 偏向の表の引きは、表の範囲外の b（> B_MAX）では円盤を描かず、背景の星のずらしだけを psi が LENS_FADE の外側で滑らかに 0 へ消す。
// 全偏向角の表の b の上限（60。r_o = 78.322 で psi = 49.6°）は、ずらしが 0 になる psi = 45°（b = 55.7）を覆い、観測者から見える b の上限 r_o / sqrt(1 - 1/r_o) = 78.8 より小さい。
//
// ── 放射 ──
// 面放射 F(r) ∝ r^-3 (1 - sqrt(3/r))（Novikov-Thorne 型、r = 49/12 で最大）。局所の温度 T ∝ F^(1/4)。観測される全放射輝度は g^4 F、色温度は g T:
//   g = sqrt(1 - 3/(2r)) / (1 - Omega b cos(el) sin(alpha))、Omega = sqrt(1/(2 r^3))（c/Rs）。right（sin(alpha) > 0）の側が近づく（青く明るい）。
// 色は C# が作る表（黒体の可視光。演出の色の表は CIE 1931 等色関数の解析近似、物理の色の表は標準の CIE 1931）を T_peak × g × (F/F_peak)^(1/4) で引く。T_peak（_AsteriaBlackHole2.w）は C# が決める
// （g = 1・F(r) = F_peak の点の温度で、像のどこにも現れない基準値。観測される最高の輝度温度は約 1.33 倍）:
//   物理の色（_AsteriaBlackHole3.w = 1、既定）: 円盤は光学的に厚い熱放射とみなし、色温度は局所の全放射輝度の輝度温度 (pi I_b / sigma)^(1/4)。I_b = (F / J) g^4 F(r)/F_peak × 模様 なので
//     T = T_peak g (F(r)/F_peak × 模様)^(1/4)、T_peak = (pi F / (sigma J))^(1/4)（f = 4.5e-7、仰角 6° で約 1,640 K）。可視の割合は表（低温ほど桁で小さい）が自動で与える。コロナの色温度も輝度温度 T_peak × corona^(1/4)。
//   演出の色（_AsteriaBlackHole3.w = 0）: T_peak = 設定の PeakTemperature（8,000 K）固定、コロナは 12,000 K 固定。f は明るさの倍率にしか効かない（従来どおり）。
//
// 可視の帯（偽色。_AsteriaBlackHole3.w = 2。物理の色の上に重ねる表示の約束）:
//   物理の色のままだと、通常運転（T_peak 1,640 K）で可視光を出すのは内側（≲ 6 Rs）の近づく側だけで、円盤の大半（外側 10〜20 Rs は T ≲ 1,000 K）は赤外で画面では真っ黒になる。
//   偽色は、円盤の局所の全放射輝度 B（画素値の単位。scale × g^4 × F(r)/F_peak × 模様）と輝度温度 T_loc（上と同じ）を、可視の赤〜橙の見かけへ写す（赤外を可視へ縮めた表示。波長を 1/m にするのは、黒体の温度を m 倍にするのと同じ）:
//     色温度（表示）T_disp = clamp(m T_loc, T_min, T_max)、輝度 L = L_ref (B / B_ref)^gamma、画素値 = L × (T_disp の黒体の線形 sRGB を輝度 1 に正規化した色)。
//   B ∝ f なので、f が大きいほど明るく（L ∝ f^gamma）、T_loc ∝ f^(1/4) で黄へ寄る。近づく側が明るい・内側ほど明るい構造は B がそのまま運ぶ。コロナは B を AsteriaBhBandCorona 倍して同じ式（暗い霞）。
//   画素値の倍率 scale は B の換算に使うだけで、出力にもう一度は掛けない（emission = rgb）。地面を照らすブラックホールの光（AsteriaBlackHoleLight の表）は物理のまま（偽色は空の見た目だけ）。
//   色の表は物理の色の表（AsteriaBhChromaPhysical）を使う。
//
// ── 明るさの換算 ──
// シェーダーの単位は地表の照明と同じ（大気の外の主星が白い面に真上から当たると 1 = 放射輝度 E*/pi。E* = 198.86 W/m^2 は主星 K2V の 1.48 AU での放射照度。主星の色は R 成分が 1）。
// ブラックホールの全放射の放射照度を F [W/m^2]（f = L/L_Edd から等方に L/(4 pi d^2)、f = 4.5e-7 で 937 W/m^2 = E* の 4.71 倍）とすると、
// 像の全放射の形状 I_shape（円盤の最大強度 = 1）の立体角積分 J(el) = ∫ I_shape dOmega [sr] に対して、
//   画素の放射輝度（単位つき） = scale × I_shape × (色の表)、 scale = pi F / (E* J(el)) × exposure
// とする。J は Python の基準実装（仕様/Asteria/blackhole/flux_table.py）が 1° 刻みで出した表で、C#（AsteriaBlackHoleImage.FluxIntegral）が引く。
// （像を立体角で積分すると F になる: ∫ I_b dOmega = F。I_b = (F / J) I_shape、画素値 = pi I_b / E*。）
// 色の表は可視光（380〜780 nm）だけを数えるので、可視光の放射照度は F の一部（黒体の全放射に対する割合は 3,000 K で 0.13、5,000 K で 0.42、6,500 K で 0.49、10,000 K で 0.41。光束は 5,000 K で 82 lm/W）。
//
// ── 時間変化 ──
// 円盤の模様（2 本腕の渦巻き + 乱流の筋）は剛体として回し（差動回転で巻き込むと画素より細かくなる）、フレアのホットスポットは自分の半径の角速度で公転する。
// 回る向きは円盤の回転（spin、+1 なら right の側が近づく）と同じ。見かけの回転は Omega_vis = 0.33 Omega_K（r = 6 で周期 約 400 秒）。
//
// 使う側は Core.hlsl（TEXTURE2D・SAMPLER・PI）の後に読みます。キーワードもコンピュートも使いません（WebGPU でも同じ経路）。
#ifndef ASTERIA_BLACKHOLE_INCLUDED
#define ASTERIA_BLACKHOLE_INCLUDED

// xyz = ブラックホールへ向かう単位方向（空の慣性座標）、w = 観測者の距離 r_o（Rs）。w <= 0 なら無効（表が未作成、または無効）
float4 _AsteriaBlackHole0;
// xyz = 円盤の軸の像の向き（n に垂直な単位ベクトル）、w = 円盤の回転の向き（+1 なら right の側が近づく）
float4 _AsteriaBlackHole1;
// x = |sin(el)|、y = cos(el)（el は観測者の円盤面からの有効な仰角: 大きさを 1° 以上に収めた値。円盤の見かけの最小の厚み）、z = 画素値の倍率 scale、w = 円盤の最も熱い所の色温度 T_peak（K）
float4 _AsteriaBlackHole2;
// x = フレアの強さ、y = 時間（秒）、z = 仰角の符号（+1 / -1）、w = 色の種類の印（0 = 従来の演出の色、1 = 物理の色: 物理の色の表と輝度温度のコロナ、2 = 可視の帯（偽色）: 物理の色の上に重ねる表示。2 のとき _AsteriaBlackHole2.z は B の換算にだけ使う）
float4 _AsteriaBlackHole3;
// 表の軸: x = 軸の幅 W（b = b_c + W sinh(s)）、y = s の下端、z = s の幅、w = B_MAX（円盤の表の b の上限）
float4 _AsteriaBlackHoleLens;
// x = phi の上限、y = b 軸の点数、z = phi 軸の点数、w = B_MIN
float4 _AsteriaBlackHoleLens2;
// 全偏向角の表: x = s の下端、y = s の幅、z = 点数、w = 表の b の上限（これより外は星をずらさない）
float4 _AsteriaBlackHoleDeflection;
// 色の表: x = ln T の下端、y = ln T の幅、z = 点数、w = 未使用
float4 _AsteriaBlackHoleChroma;
// 物理の色の表: x = ln T の下端、y = ln T の幅、z = 点数、w = 未使用
float4 _AsteriaBlackHoleChromaPhysical;
TEXTURE2D(_AsteriaBhLens);
TEXTURE2D(_AsteriaBhDeflection);
TEXTURE2D(_AsteriaBhChroma);
TEXTURE2D(_AsteriaBhChromaPhysical);
SAMPLER(sampler_AsteriaBhLinearClamp);

// 臨界衝突径数 3 sqrt(3)/2（影の縁）
static const float AsteriaBhCritical = 2.5980762;
// 円盤の内縁（ISCO）と外縁（Rs）
static const float AsteriaBhDiscIn = 3.0;
static const float AsteriaBhDiscOut = 20.0;
// F(r) の最大（r = 49/12 での r^-3 (1 - sqrt(3/r)) ）の逆数
static const float AsteriaBhFluxPeakInverse = 476.58738;
// 円盤の見かけの回転（Omega_K に掛ける）と、模様の剛体回転の半径
static const float AsteriaBhTimeScale = 0.33;
static const float AsteriaBhPatternRadius = 6.0;
// フレアのホットスポット: (半径 Rs, 初期の方位 rad, ln r の幅, 方位の幅 rad)
static const float4 AsteriaBhSpots[2] = { float4(6.0, 0.9, 0.12, 0.28), float4(9.5, 3.9, 0.10, 0.22) };
static const float AsteriaBhFlareGain = 6.0;
// コロナ: 円盤の最大強度 = 1 に対する b = 0 での明るさ、広がり（Rs）、色温度（K）
static const float AsteriaBhCoronaGain = 0.02;
static const float AsteriaBhCoronaScale = 5.0;
static const float AsteriaBhCoronaTemperature = 12000.0;
// 背景の星をずらす範囲（psi の度から rad）。25° までは完全に、45° までに滑らかに 0 へ
static const float2 AsteriaBhLensFade = float2(0.43633232, 0.78539816);
// 可視の帯（偽色）: 表示の色温度の倍率 m、表示の色温度の範囲（K）、輝度の式 L = L_ref (B / B_ref)^gamma（B は画素値の単位の全放射輝度）、コロナの B の倍率
static const float AsteriaBhBandTemperatureGain = 1.8;
static const float2 AsteriaBhBandTemperatureRange = float2(900.0, 6000.0);
static const float AsteriaBhBandReference = 1000.0;
static const float AsteriaBhBandLuminance = 0.4;
static const float AsteriaBhBandExponent = 0.85;
static const float AsteriaBhBandCorona = 0.2;
static const float3 AsteriaBhLuminanceWeights = float3(0.2126, 0.7152, 0.0722);
// 放射の上限（スカイボックスは半精度（最大 65504）で出力するので、露出を掛けても溢れないように。仰角 6° で、演出の色は f ≳ 2e-6、物理の色はフレア・事故（f = 1e-5）以上で当たる）
static const float AsteriaBhOutputLimit = 30000.0;

float AsteriaBhAsinh(float x)
{
    float a = abs(x);
    return sign(x) * log(a + sqrt(a * a + 1.0));
}

// 正規化座標（0..1）→ 表の texel の中心を格子点に合わせた uv（双線形補間が表の格子点で厳密）
float2 AsteriaBhTexel(float2 coordinate, float2 size)
{
    return (0.5 + saturate(coordinate) * (size - 1.0)) / size;
}

// b → 表の b 軸の正規化座標（b = b_c + W sinh(s)、s は一様）
float AsteriaBhAxisCoordinate(float b)
{
    float s = AsteriaBhAsinh((b - AsteriaBhCritical) / _AsteriaBlackHoleLens.x);
    return (s - _AsteriaBlackHoleLens.y) / _AsteriaBlackHoleLens.z;
}

// 観測者から逆にたどった光線の、面内角 phi での 1/r。呑み込まれた光線は 1 以上、逃げ去った光線は 0 以下（表は両方向へ滑らかに延長している）。
float AsteriaBhInverseRadius(float tb, float phi)
{
    float2 size = float2(_AsteriaBlackHoleLens2.y, _AsteriaBlackHoleLens2.z);
    float2 uv = AsteriaBhTexel(float2(tb, phi / _AsteriaBlackHoleLens2.x), size);
    return SAMPLE_TEXTURE2D_LOD(_AsteriaBhLens, sampler_AsteriaBhLinearClamp, uv, 0).r;
}

// 観測者から見た光線の全偏向角 alpha(b)（無限遠までの面内角 - (pi - psi)）。b が表の下端（b_c + 5e-4）より内側なら先頭の値。
float AsteriaBhDeflection(float b)
{
    float s = AsteriaBhAsinh((max(b, AsteriaBhCritical + 5e-4) - AsteriaBhCritical) / _AsteriaBlackHoleLens.x);
    float t = (s - _AsteriaBlackHoleDeflection.x) / _AsteriaBlackHoleDeflection.y;
    float2 uv = float2((0.5 + saturate(t) * (_AsteriaBlackHoleDeflection.z - 1.0)) / _AsteriaBlackHoleDeflection.z, 0.5);
    return SAMPLE_TEXTURE2D_LOD(_AsteriaBhDeflection, sampler_AsteriaBhLinearClamp, uv, 0).r;
}

// 色温度 T（K）の黒体の、全放射輝度 1 あたりの線形 sRGB（5,013 K の R 成分を 1 に正規化。主星の色と単位が合う）
float3 AsteriaBhChroma(float temperature)
{
    float x = (log(clamp(temperature, 1000.0, 40000.0)) - _AsteriaBlackHoleChroma.x) / _AsteriaBlackHoleChroma.y;
    float2 uv = float2((0.5 + saturate(x) * (_AsteriaBlackHoleChroma.z - 1.0)) / _AsteriaBlackHoleChroma.z, 0.5);
    return SAMPLE_TEXTURE2D_LOD(_AsteriaBhChroma, sampler_AsteriaBhLinearClamp, uv, 0).rgb;
}

// 物理の色: 色温度 T（K）の黒体の、全放射輝度 1 あたりの線形 sRGB（上と同じ単位）。表は色の 1/8 乗を ln T で一様に格納してあるので、補間してから 8 乗する（T は表の範囲に収める。下端の 300 K で R は 5.3e-25 なので、それ未満は端の値でよい）。
float3 AsteriaBhChromaPhysical(float temperature)
{
    float x = (log(max(temperature, 1.0)) - _AsteriaBlackHoleChromaPhysical.x) / _AsteriaBlackHoleChromaPhysical.y;
    float2 uv = float2((0.5 + saturate(x) * (_AsteriaBlackHoleChromaPhysical.z - 1.0)) / _AsteriaBlackHoleChromaPhysical.z, 0.5);
    float3 root8 = SAMPLE_TEXTURE2D_LOD(_AsteriaBhChromaPhysical, sampler_AsteriaBhLinearClamp, uv, 0).rgb;
    float3 power2 = root8 * root8;
    float3 power4 = power2 * power2;
    return power4 * power4;
}

// 色の表を引く（物理の色の印 _AsteriaBlackHole3.w で、物理の表と従来の表を切り替える。印は global なので、枝は画素によらない）
float3 AsteriaBhColor(float temperature)
{
    float3 color;
    [branch]
    if (_AsteriaBlackHole3.w > 0.5)
    {
        color = AsteriaBhChromaPhysical(temperature);
    }
    else
    {
        color = AsteriaBhChroma(temperature);
    }
    return color;
}

// 可視の帯（偽色）の画素値。radiance は画素値の単位の全放射輝度 B（0 なら 0）、temperature は局所の輝度温度 T_loc（K）。
float3 AsteriaBhBandColor(float radiance, float temperature)
{
    float3 color = 0;
    [branch]
    if (radiance > 0.0)
    {
        float luminance = AsteriaBhBandLuminance * exp2(AsteriaBhBandExponent * log2(radiance / AsteriaBhBandReference));
        float3 chroma = AsteriaBhChromaPhysical(clamp(temperature * AsteriaBhBandTemperatureGain, AsteriaBhBandTemperatureRange.x, AsteriaBhBandTemperatureRange.y));
        color = luminance * chroma / dot(chroma, AsteriaBhLuminanceWeights);
    }
    return color;
}

// ── 円盤の模様 ──
uint AsteriaBhPcg(uint v)
{
    v = v * 747796405u + 2891336453u;
    uint w = ((v >> ((v >> 28u) + 4u)) ^ v) * 277803737u;
    return (w >> 22u) ^ w;
}

float AsteriaBhHash(int3 c)
{
    uint h = AsteriaBhPcg((uint)c.x ^ AsteriaBhPcg((uint)c.y ^ AsteriaBhPcg((uint)c.z)));
    return (h >> 8) * (1.0 / 16777216.0);
}

// 値ノイズ [0,1)
float AsteriaBhNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    int3 c = (int3)i;
    float n000 = AsteriaBhHash(c), n100 = AsteriaBhHash(c + int3(1, 0, 0));
    float n010 = AsteriaBhHash(c + int3(0, 1, 0)), n110 = AsteriaBhHash(c + int3(1, 1, 0));
    float n001 = AsteriaBhHash(c + int3(0, 0, 1)), n101 = AsteriaBhHash(c + int3(1, 0, 1));
    float n011 = AsteriaBhHash(c + int3(0, 1, 1)), n111 = AsteriaBhHash(c + int3(1, 1, 1));
    return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y), lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
}

float AsteriaBhOmegaVisual(float r)
{
    return AsteriaBhTimeScale * sqrt(0.5 / (r * r * r));
}

float AsteriaBhWrapPi(float x)
{
    return x - 2.0 * PI * floor((x + PI) / (2.0 * PI));
}

// 円盤の面放射に掛ける模様（平均 ≈ 1）とフレアの上乗せ。r は Rs、phiD は円盤面内の方位、footprint は円盤の面上での画素の半径方向の大きさ（Rs）。
float AsteriaBhPattern(float r, float phiD, float time, float footprint, float flare, float spin)
{
    float twoPi = 2.0 * PI;
    float turns = spin * AsteriaBhOmegaVisual(AsteriaBhPatternRadius) * time / twoPi;
    float ph = phiD - twoPi * (turns - floor(turns));
    float lnR = log(r);
    float arm = 0.5 + 0.5 * cos(2.0 * (ph - 1.8 * (lnR - log(5.0))));
    // 画素より細かい筋は平均へ（ちらつかない）
    float fine = saturate(1.0 - footprint * 14.0 / max(r, 1.0));
    // 乱流の筋: 方位に長く、半径に細かい（円柱座標 (cos, sin, ln r)）
    float3 q = float3(cos(ph) * 3.0, sin(ph) * 3.0, lnR * 14.0 + 11.0);
    float n1 = AsteriaBhNoise(q);
    float n2 = AsteriaBhNoise(float3(q.x * 2.3 + 5.1, q.y * 2.3 + 1.7, q.z * 2.1 + 3.3));
    float turbulence = 0.65 * n1 + 0.35 * n2 - 0.5;
    float multiplier = 1.0 + 0.30 * (arm - 0.5) + 0.9 * turbulence * fine;
    // フレア: 自分の半径の角速度で公転するホットスポット
    float spot = 0.0;
    [unroll]
    for (int i = 0; i < 2; i++)
    {
        float4 s = AsteriaBhSpots[i];
        float turnsSpot = spin * AsteriaBhOmegaVisual(s.x) * time / twoPi;
        float pf = s.y + twoPi * (turnsSpot - floor(turnsSpot));
        float dl = (lnR - log(s.x)) / s.z;
        float dp = AsteriaBhWrapPi(phiD - pf) / s.w;
        spot += exp(-0.5 * (dl * dl + dp * dp));
    }
    return max(multiplier, 0.05) * (1.0 + flare * AsteriaBhFlareGain * spot);
}

// コロナ（像の面での淡い霞。円盤の最大強度 = 1 の単位）。影の内側は 0、b_c の近くで滑らかに立ち上がり、表の範囲の外へ向けて 0 へ。
float AsteriaBhCorona(float b)
{
    float outside = smoothstep(AsteriaBhCritical * 0.98, AsteriaBhCritical * 1.25, b);
    float fade = 1.0 - smoothstep(0.6 * _AsteriaBlackHoleLens.w, _AsteriaBlackHoleLens.w, b);
    float x = b / AsteriaBhCoronaScale;
    return AsteriaBhCoronaGain * outside * fade / (1.0 + x * x * x);
}

// 円盤の像。b は衝突径数、cosA・sinA は像の方位（上から右へ）の cos・sin、footprint は画素の大きさ（b の単位、Rs）。
// 戻りは全放射の形状（円盤の最大強度 = 1）に色の表を掛けた値で、scale を掛ける前（可視の帯 = 偽色は scale を掛けた後の画素値そのもの）。transmittance は円盤に隠されずに背景へ届く割合。
float3 AsteriaBhDiscImage(float b, float cosA, float sinA, float footprint, out float transmittance)
{
    float sEl = max(_AsteriaBlackHole2.x, 1.7e-4);
    float cEl = _AsteriaBlackHole2.y;
    float spin = _AsteriaBlackHole1.w;
    float flare = _AsteriaBlackHole3.x;
    float time = _AsteriaBlackHole3.y;
    float cosAe = cosA * _AsteriaBlackHole3.z;
    float delta = atan2(sEl, cEl * cosAe);
    float tb = AsteriaBhAxisCoordinate(clamp(b, _AsteriaBlackHoleLens2.w, _AsteriaBlackHoleLens.w));
    // 可視の帯（偽色）の印。global なので、枝は画素によらない
    bool band = _AsteriaBlackHole3.w > 1.5;
    float3 rgb = 0;
    float trans = 1.0;
    [unroll]
    for (int k = 1; k <= 3; k++)
    {
        if (trans > 0.002)
        {
            float phi = (float)k * PI - delta;
            float u = AsteriaBhInverseRadius(tb, phi);
            float r = u > 1e-4 ? rcp(u) : 1e4;
            float a = smoothstep(AsteriaBhDiscIn, AsteriaBhDiscIn + 0.3, r) * (1.0 - smoothstep(AsteriaBhDiscOut - 0.5, AsteriaBhDiscOut + 1.0, r));
            if (a > 0.0)
            {
                // 交差点の円盤面内の方位（x_d は right の向き、y_d は観測者の側へ傾けた向き）
                float sinPhi = sin(phi), cosPhi = cos(phi);
                float phiD = atan2(cEl * cosPhi - sEl * cosAe * sinPhi, sinA * sinPhi);
                float omega = sqrt(0.5 / (r * r * r));
                float g = sqrt(max(1.0 - 1.5 / r, 1e-6)) / max(1.0 - spin * omega * b * cEl * sinA, 0.05);
                float flux = max(1.0 - sqrt(3.0 / r), 0.0) / (r * r * r) * AsteriaBhFluxPeakInverse;
                // 円盤の面上での画素の半径方向の大きさ（斜めから見るほど縦に伸びる）
                float sFoot = max(sEl, 0.05);
                float footprintR = footprint * sqrt(cos(phiD) * cos(phiD) + sin(phiD) * sin(phiD) / (sFoot * sFoot));
                float pattern = AsteriaBhPattern(r, phiD, time, footprintR, flare, spin);
                float g4 = g * g * g * g;
                float intensity = g4 * flux * pattern;
                float temperature = _AsteriaBlackHole2.w * g * sqrt(sqrt(max(flux * pattern, 1e-8)));
                [branch]
                if (band)
                {
                    rgb += trans * a * AsteriaBhBandColor(_AsteriaBlackHole2.z * intensity, temperature);
                }
                else
                {
                    rgb += trans * a * intensity * AsteriaBhColor(temperature);
                }
            }
            trans *= 1.0 - a;
        }
    }
    float corona = AsteriaBhCorona(b);
    // コロナの色温度: 物理の色は輝度温度（円盤と同じ全放射の換算。corona は円盤の最大強度 = 1 の単位なので T_peak × corona^(1/4)）、演出の色は 12,000 K 固定
    float coronaTemperature = AsteriaBhCoronaTemperature;
    if (_AsteriaBlackHole3.w > 0.5)
    {
        coronaTemperature = _AsteriaBlackHole2.w * sqrt(sqrt(corona));
    }
    [branch]
    if (band)
    {
        rgb += trans * AsteriaBhBandColor(_AsteriaBlackHole2.z * corona * AsteriaBhBandCorona, coronaTemperature);
    }
    else
    {
        rgb += corona * trans * AsteriaBhColor(coronaTemperature);
    }
    transmittance = trans;
    return rgb;
}

// 空の 1 方向 d（空の慣性座標の単位ベクトル）のブラックホールの層。
// backgroundDirection: 背景（星・アンドロメダの帯・銀河）を引く方向（重力レンズでずらす。ずらしは psi が 25° より外側で滑らかに 0 へ）、
// backgroundMask: 背景が見える割合（影の内側と円盤の裏は 0）、emission: 円盤・コロナの放射（scale 込み）。
// 無効（_AsteriaBlackHole0.w <= 0）や psi が 45° より外側では背景はそのまま、放射は 0。主星の円盤はずらさず、背景のマスクも掛けない（前景なので）。
// pixelAngle は画素 1 つの角度（rad。呼び出し側が分岐の外で ddx・ddy から求めた値）。
void AsteriaBlackHoleSky(float3 d, float pixelAngle, out float3 backgroundDirection, out float backgroundMask, out float3 emission)
{
    backgroundDirection = d;
    backgroundMask = 1.0;
    emission = 0.0;
    float rObserver = _AsteriaBlackHole0.w;
    if (rObserver <= 0.0)
    {
        return;
    }
    float3 n = _AsteriaBlackHole0.xyz;
    float3 up = _AsteriaBlackHole1.xyz;
    float3 right = cross(up, n);
    float x = dot(d, right);
    float y = dot(d, up);
    float z = dot(d, n);
    float rho = sqrt(x * x + y * y);
    float psi = atan2(rho, z);
    if (psi > AsteriaBhLensFade.y)
    {
        return;
    }
    // 衝突径数 b = r_o sin(psi) / sqrt(1 - 1/r_o)。d は単位ベクトルなので sin(psi) = rho（atan2・sin は D3D の仕様で 1e-5 rad ほどの誤差があり、影の縁の位置が b で 1e-3 ずれる）
    float b = rObserver * rho * rsqrt(1.0 - 1.0 / rObserver);
    // 像の方位（上から右へ）。中心の画素は (0, 1) にしておく
    float cosA = rho > 1e-9 ? y / rho : 1.0;
    float sinA = rho > 1e-9 ? x / rho : 0.0;
    // 背景の星のずらし: 逆にたどった光線が無限遠へ達する面内角 Phi = pi - psi + alpha(b) の向きの星が見える
    if (b < _AsteriaBlackHoleDeflection.w)
    {
        float phiTotal = PI - psi + AsteriaBhDeflection(b);
        float sPerp = sin(phiTotal);
        float3 shifted = right * (sPerp * sinA) + up * (sPerp * cosA) + n * (-cos(phiTotal));
        float w = 1.0 - smoothstep(AsteriaBhLensFade.x, AsteriaBhLensFade.y, psi);
        backgroundDirection = normalize(lerp(d, shifted, w));
    }
    // 円盤・コロナ・影（b が表の範囲の内側だけ）
    if (b < _AsteriaBlackHoleLens.w)
    {
        float footprint = pixelAngle * rObserver * rsqrt(1.0 - 1.0 / rObserver);
        float transmittance;
        float3 rgb = AsteriaBhDiscImage(b, cosA, sinA, footprint, transmittance);
        float shadow = smoothstep(-0.5, 0.5, (b - AsteriaBhCritical) / max(footprint, 1e-6));
        backgroundMask = transmittance * shadow;
        // 可視の帯（偽色）の rgb は画素値そのもの（scale は B の換算に使い済み）なので、もう一度は掛けない
        float outputScale = _AsteriaBlackHole3.w > 1.5 ? 1.0 : _AsteriaBlackHole2.z;
        emission = min(rgb * outputScale, AsteriaBhOutputLimit);
    }
}

#endif
