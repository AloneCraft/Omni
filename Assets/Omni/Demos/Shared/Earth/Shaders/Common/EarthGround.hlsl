// 地球の地表の近景: 地面の細部(色むらと凹凸)と、海の波。地表のシェーダー(EarthTerrain)が使います。
// 昼の画像は 1 画素が約 5 km なので、それより細かい所はここで手続きで作ります(実在の地面の姿ではなく、それらしく作った細部)。
// 座標は「目の位置の 1,024 m の格子の端数 + 目からの差」(m、天体座標)。周期は全て 1,024 m を割り切る長さ(1,024 m から 1 m まで 4 倍ずつの 6 つ)にしているので、
// 格子に丸めた分は周期で消え、地球の中心からの位置を float で持つ誤差(約 0.5 m)を受けずに細部を読めます(1 m の周期のノイズの最も細かい形は約 1 cm)。
// 1 画素より細かい大きさは、その都度消します(遠くでは何も足さない)。
#ifndef EARTH_GROUND_INCLUDED
#define EARTH_GROUND_INCLUDED

TEXTURE3D(_EarthDetailNoise);
SAMPLER(sampler_EarthDetailNoise);
// xyz: 目の位置の、1,024 m の格子の端数(m、天体座標)。w: 近景の細部を使うか(1 / 0。3D ノイズが無ければ 0)。
float4 _EarthEyeFraction;

#define EARTH_GROUND_OCTAVES 6
#define EARTH_GROUND_NOISE_SIZE 128.0

bool EarthGroundEnabled()
{
    return _EarthEyeFraction.w > 0.5;
}

// 画素の、細部を作る座標(m)。cameraRelativeWorld はカメラから見た位置(m、ワールドの軸)。
float3 EarthGroundLocal(float3 cameraRelativeWorld)
{
    return _EarthEyeFraction.xyz + EarthWorldToBody(cameraRelativeWorld);
}

// 周期 periodM の大きさの重み(1 画素の広さ footprintM が周期の 1/16 より小さいと 1、1/4 より大きいと 0)と、それに合う mip。
float EarthGroundOctaveWeight(float periodM, float footprintM)
{
    return 1.0 - smoothstep(periodM / 16.0, periodM / 4.0, footprintM);
}

// 地面の細部。day: 昼の画像の色(線形)、slope: 地面の傾き(0 = 水平、1 = 垂直)。
// height: 凹凸の高さ(m。法線を作るのに使う)、albedo: 色に掛ける値。
void EarthGroundDetail(float3 localM, float footprintM, float3 day, float slope, out float height, out float albedo)
{
    height = 0.0;
    albedo = 1.0;
    if (!EarthGroundEnabled())
    {
        return;
    }
    // 地面の種類(推測): 明るく色の薄い所は雪、明るい黄土色は砂、急な所は岩。凹凸の強さだけを変えます(色は昼の画像の色のまま)。
    float luminance = dot(day, float3(0.2126, 0.7152, 0.0722));
    float peak = max(day.r, max(day.g, day.b));
    float saturation = (peak - min(day.r, min(day.g, day.b))) / max(peak, 1e-4);
    float snow = smoothstep(0.30, 0.55, luminance) * (1.0 - smoothstep(0.10, 0.25, saturation));
    float sand = smoothstep(0.12, 0.30, luminance) * step(day.b, day.g) * step(day.g, day.r) * (1.0 - snow);
    float rock = smoothstep(0.25, 0.60, slope);
    // 雪では粗さを変えない: 縁の数 m で粗さが 0.4 倍に変わると、何 m もある凹凸の高さが縁で急に変わり、目の近くで雪の縁に青黒い縁取りが出た。
    float roughness = lerp(0.7, 1.5, rock) * (1.0 - 0.5 * sand);
    float period = 1024.0;
    float variation = 0.0;
    [unroll]
    for (int i = 0; i < EARTH_GROUND_OCTAVES; i++)
    {
        float weight = EarthGroundOctaveWeight(period, footprintM);
        if (weight > 0.0)
        {
            float lod = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / period));
            float4 n = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / period, lod);
            // 凹凸(法線)には、ノイズの画像の 1 画素が画面の 2〜8 画素より大きく引き伸ばされる周期を使わない。GPU は画素の間をつなぐ割合を 8 bit で
            // 計算するので、大きく拡大すると高さが細かな段々になり、その傾きから作る法線が、目の近くで格子の線とカメラの真下を中心とする輪に見えた。
            // その大きさの起伏は、地形のメッシュの形が持っている。色むらは使い続ける。
            float magnified = 1.0 - smoothstep(2.0 * footprintM, 8.0 * footprintM, period / EARTH_GROUND_NOISE_SIZE);
            // 凹凸は、岩ではセルの形がはっきりした Worley(G・B)、砂・雪・草地ではなめらかな Perlin-Worley(R。平均 約 0.83)。中心を 0 にしてから足します。
            // (砂に Worley を使うと、細かいセルがレンガを並べたような模様に見えた)
            float worley = (n.g + n.b) - 1.0;
            float smooth = (n.r - 0.83) * 3.0;
            // なめらかな地面(草地・砂・雪)では周期 4 m 以下の凹凸を落とす(岩は残す)。ノイズの画像は全ての色に Worley の折れ目があり、
            // 周期 1 m の細部の折れ目(約 25 cm おき)が目の近くでレンガのような格子に見えた。この大きさの凹凸は、本物の草地では草に隠れる。
            float smoothWeight = smoothstep(2.0, 16.0, period);
            height += weight * magnified * period * 0.03 * roughness * lerp(smooth * smoothWeight, worley, rock);
            variation += weight * 0.18 * (n.a - 0.5);
        }
        period *= 0.25;
    }
    // 雪と砂は色むらを弱くします。
    albedo = clamp(1.0 + variation * (1.0 - 0.6 * snow) * (1.0 - 0.3 * sand) * 2.0, 0.6, 1.4);
}

// 森の樹冠(遠くと中くらいの距離の森)。forest: 森の割合(0〜1)。height: 樹冠の高さ(m。法線を作る)、shade: 色に掛ける値(樹冠の間の暗がり)。
// 細胞状のノイズ(G。周期の中に 8 つの細胞)を周期 64 m で読み、細胞の中心ほど高い丸い樹冠(約 8 m おき、高さ 6 m)にする。
// 周期 256 m のなめらかなノイズで、木の密な所とまばらな所(空き地)を分ける。1 画素が 2〜8 m より粗い所では消す(昼の画像と材質の色だけ)。
// 大きさの手がかり: 大きさの決まった物(樹冠 約 8 m、岩 1〜2 m、沢筋 幅 10〜20 m)を、画面で 1〜2 画素になる距離まで描き続ける。
// 本物の景色は、どの距離にも大きさの決まった物が写っていて、高さや大きさが絵から読める。手がかりが 1 種類だけ(雲や岩だけ)だと、
// それが無い所では大きさが全く分からなかった(利用者の指摘、2026-11-17)。

// 沢筋: 斜面の下る向き(downhill。天体座標の水平な単位ベクトル)に長く伸びた溝。下る向きに周期の約 1/10 おきの 5 か所のノイズの平均が小さい所を溝にする
// (世界の向きでずらして読むので、目の位置の格子をまたいでも模様は跳ばない。周期は 1,024 m を割り切る長さにする。128 m で溝 約 16 m おき、512 m で 約 64 m おき)。
// steepness: 傾きの重み(0〜1)。height: 溝の深さ(m、負)、shade: 色に掛ける値。
void EarthGullies(float3 localM, float footprintM, float3 downhill, float steepness, float period, out float height, out float shade)
{
    height = 0.0;
    shade = 1.0;
    // 溝の幅は周期の約 1/8。1 画素がその 1/4〜1 より粗い所では消す
    float visible = steepness * (1.0 - smoothstep(period / 32.0, period / 8.0, footprintM));
    if (visible <= 0.0 || !EarthGroundEnabled())
    {
        return;
    }
    float lod = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / period));
    float sum = 0.0;
    [unroll]
    for (int i = -2; i <= 2; i++)
    {
        sum += SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, (localM + downhill * (period * 0.094 * i)) / period, lod).g;
    }
    float streak = sum * 0.2;
    // 細胞状のノイズ(G。周期 128 m に 8 つで約 16 m)の細胞の境目(値が小さい)を下る向きに平均し、境目が下る向きに続く所を溝にする。
    // (なめらかなノイズ R の平均では、溝の値まで下がる所がほとんど無く、1 km から見えなかった)
    float channel = 1.0 - smoothstep(0.22, 0.42, streak);
    float magnified = 1.0 - smoothstep(2.0 * footprintM, 8.0 * footprintM, period / EARTH_GROUND_NOISE_SIZE);
    height = -visible * magnified * period * 0.047 * channel;
    shade = lerp(1.0, 0.6, visible * channel);
}

// 岩壁の割れ目の 1 組(R3)。axis: 割れ目の面に垂直な向き(天体座標の整数の組。目の位置の格子 1,024 m をまたいでも模様が跳ばないように、
// 1,024 m のずれが間隔 spacing の整数倍になる向きだけを使う)。割れ目の位置はノイズで少しずらし、まっすぐな線が続かないようにする。
// crack: 割れ目の中ほど 1(色を暗くする)、bulge: 塊の面の膨らみ(0〜1。縁が丸く落ちる)。
void EarthRockJoint(float3 localM, float footprintM, float3 axis, float spacing, out float crack, out float bulge)
{
    float lod = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / (spacing * 4.0)));
    float wobble = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / (spacing * 4.0), lod).r;
    float f = frac(dot(localM, axis) / spacing + 0.6 * (wobble - 0.5));
    float edge = min(f, 1.0 - f);
    // 割れ目の幅は間隔の 3%。1 画素より細くはしない(細い線が画素の間でちらつかないように)。
    float width = max(0.015, 1.5 * footprintM / spacing);
    // 割れ目は所々にだけ通す(細胞状のノイズ。周期は間隔の 2 倍)。どこまでも続くと、岩壁が規則正しい網の目に見えた(R3 の最初の撮影)。
    float lodPresence = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / (spacing * 2.0)));
    float presence = smoothstep(0.45, 0.65, SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / (spacing * 2.0) + axis * 0.37, lodPresence).g);
    crack = (1.0 - smoothstep(0.0, width, edge)) * presence;
    bulge = lerp(1.0, smoothstep(0.0, 0.25, edge), presence);
}

// 岩壁(R3)。ベルニナの花崗岩・片麻岩のように、縦と斜めと横(板状の剥がれ)の 3 組の割れ目で角張った塊に分ける。
// 割れ目は 32 m・8 m・2 m の 3 段で、1 画素がその間隔の 1/4 より粗い段は足さない。割れ目の中を暗くし(窪みの暗さ)、塊の面を少し膨らませる。
// 鉄分の染みは、割れ目から下る向き(downhill)に流れた筋として、水の集まり(flow、侵食の結果)が多い所ほど濃くする。
// rock: 岩壁の重み(0〜1)。height: 凹凸の高さ(m)、shade: 色に掛ける値、stain: 鉄分の染みの重み(0〜1)。
void EarthRockFace(float3 localM, float footprintM, float3 downhill, float rock, float flow, out float height, out float shade, out float stain)
{
    height = 0.0;
    shade = 1.0;
    stain = 0.0;
    if (rock <= 0.0 || !EarthGroundEnabled())
    {
        return;
    }
    // 縦の割れ目 2 組(東西と南北の軸に沿う)と、斜めの板状の割れ目 1 組
    const float3 axes[3] = { float3(1, 0, 0), float3(0, 0, 1), float3(1, 1, 1) };
    const float spacings[3] = { 32.0, 8.0, 2.0 };
    float crackSum = 0.0;
    [unroll]
    for (int s = 0; s < 3; s++)
    {
        float visible = EarthGroundOctaveWeight(spacings[s] * 4.0, footprintM);
        if (visible <= 0.0)
        {
            continue;
        }
        [unroll]
        for (int a = 0; a < 3; a++)
        {
            float crack, bulge;
            // (斜めの組の面の間隔は spacing ÷ √3 になる。間隔そのものを変えると 1,024 m のずれが整数倍でなくなるので変えない)
            EarthRockJoint(localM, footprintM, axes[a], spacings[s], crack, bulge);
            crackSum = max(crackSum, crack * visible * (s == 0 ? 0.45 : 0.6));
            height += visible * spacings[s] * 0.04 * (bulge - 1.0);
        }
    }
    // 鉄分の染み: 下る向きに伸びた筋(沢筋と同じ読み方。周期 32 m)
    float streak = 0.5;
    if (dot(downhill, downhill) > 0.5)
    {
        float lod = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 32.0));
        streak = 0.0;
        [unroll]
        for (int i = -2; i <= 2; i++)
        {
            streak += SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, (localM + downhill * (3.0 * i)) / 32.0, lod).r;
        }
        streak *= 0.2;
    }
    stain = rock * smoothstep(0.50, 0.65, streak + 0.25 * flow);
    height *= rock;
    shade = lerp(1.0, 0.6, rock * crackSum);
}

// 地面の岩の点: 約 2 m おきの細胞のうち、まばらな所(density で数を変える)を岩にし、太陽の側を明るく、反対側に小さな影を付ける。
// sunTangent: 太陽の向きの水平成分(天体座標の単位ベクトル)。1 画素が 0.5〜2 m より粗い所と、岩のメッシュがある目の近く(3 cm 未満)では消す。
float EarthBoulderShade(float3 localM, float footprintM, float3 sunTangent, float density)
{
    float visible = density * smoothstep(0.01, 0.03, footprintM) * (1.0 - smoothstep(0.5, 2.0, footprintM));
    if (visible <= 0.0 || !EarthGroundEnabled())
    {
        return 1.0;
    }
    float lod = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 16.0));
    float here = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 16.0, lod).g;
    float sunward = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, (localM + sunTangent * 1.5) / 16.0, lod).g;
    float rock = smoothstep(0.84, 0.92, here);
    float shadow = smoothstep(0.84, 0.92, sunward) * (1.0 - rock);
    return lerp(1.0, 1.0 + 0.6 * rock - 0.55 * shadow, visible);
}

void EarthForestCanopy(float3 localM, float footprintM, float forest, float3 sunTangent, out float height, out float shade)
{
    height = 0.0;
    shade = 1.0;
    // 樹冠(約 8 m)が 1 画素ほどになるまで(1 画素 3〜10 m で消す)
    float visible = forest * (1.0 - smoothstep(3.0, 10.0, footprintM));
    if (visible <= 0.0 || !EarthGroundEnabled())
    {
        return;
    }
    float lod = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 64.0));
    float4 crowns = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 64.0, lod);
    float lodClump = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 256.0));
    float clump = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 256.0, lodClump).r;
    float density = smoothstep(0.72, 0.86, clump);
    // 樹冠の境目をはっきりさせ(頂は明るく、間は暗く)、遠くでも 1 本ずつの点として読めるようにする(なめらかなままでは、こけのようなむらに見えた)
    float crown = smoothstep(0.45, 0.85, crowns.g);
    // 法線は、拡大しすぎる所(ノイズの 1 画素が画面の 8 画素より大きい)では使わない(地面の凹凸と同じ決まり)
    float magnified = 1.0 - smoothstep(2.0 * footprintM, 8.0 * footprintM, 64.0 / EARTH_GROUND_NOISE_SIZE);
    height = visible * magnified * density * 6.0 * crown * crown;
    // 樹冠の影: 太陽の側へ 4 m ずらした所の樹冠の方が高ければ、その影に入る
    float crownSunward = saturate(SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, (localM + sunTangent * 4.0) / 64.0, lod).g);
    float shadow = saturate((crownSunward * crownSunward - crown * crown) * 2.5) * density;
    shade = lerp(1.0, lerp(0.75, lerp(0.25, 1.15, crown), density) * (1.0 - 0.55 * shadow), visible);
}

// 森の床を描く度合い(目からの距離 m で決める)。近くの木(手続きの木のメッシュ、60〜80 m)がある所では、森の地面を木の下の床として描き、
// その先(90〜180 m)で、上から見た樹冠の色と模様(EarthForestCanopy)へつなぐ。木の下の地面に樹冠の模様(約 8 m の明暗の丸と 6 m の凹凸)と
// 樹冠の暗い緑(反射率 約 0.04)を描くと、森の中の地面が一面の暗い緑に見えた(2026-11-22、地上 1.7 m の画面)。
float EarthForestFloorDistanceWeight(float eyeDistanceM)
{
    return 1.0 - smoothstep(90.0, 180.0, eyeDistanceM);
}

// なめらかなノイズ(R。平均 約 0.83)を、中心 0.5 の 0〜1 へ広げる。
float EarthSmoothNoise01(float r)
{
    return saturate((r - 0.83) * 3.0 + 0.5);
}

// 森の床の色(反射率、線形)。treelineM: 森林限界(m)、wetness: 水の集まる所(0〜1)。
// 木の種類は、置き場所の規則(EarthForestLibrary.Choose)と同じ: 森林限界に対する高さ t が 0.55〜0.75 で広葉樹が減る。
// 広葉樹(ブナ・カエデ・白樺)の下は茶色の落ち葉、トウヒ・カラマツの下は赤茶の針葉と苔。色の値は推測を含む初期値。
// 大きさの層: 約 4 m と約 1 m の塊(周期 16 m・4 m のなめらかなノイズ)で、落ち葉・むき出しの土・苔の斑に分け、
// 約 12 cm の細胞(周期 4 m の A と、ずらした周期 1 m の G。1 周期に 32・8 個)で、葉 1 枚ずつの明暗を付ける。
// 1 画素が葉より粗い所では、葉の明暗の代わりに平均の割合(EARTH_FOREST_FLOOR_LEAF_COVERAGE、推測)を使い、遠くでも色の平均を変えない。
#define EARTH_FOREST_FLOOR_LEAF_COVERAGE 0.45
float3 EarthForestFloor(float3 localM, float footprintM, float altitudeM, float treelineM, float wetness)
{
    float t = treelineM > 1.0 ? altitudeM / treelineM : 1.0;
    float broadleaf = 1.0 - smoothstep(0.55, 0.75, t);
    float lod16 = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 16.0));
    float lod4 = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 4.0));
    float lod1 = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 1.0));
    float p16 = lerp(0.5, EarthSmoothNoise01(SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 16.0, lod16).r), EarthGroundOctaveWeight(16.0, footprintM));
    float4 n4 = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 4.0, lod4);
    float p4 = lerp(0.5, EarthSmoothNoise01(n4.r), EarthGroundOctaveWeight(4.0, footprintM));
    // (周期 1 m は座標を 0.37 周期ずらして読む。周期 4 m の細胞と格子を重ねないため)
    float4 n1 = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 1.0 + 0.37, lod1);
    float p1 = lerp(0.5, EarthSmoothNoise01(n1.r), EarthGroundOctaveWeight(1.0, footprintM));
    float patches = 0.6 * p16 + 0.4 * p4;

    // 落ち葉の色: 乾いたブナの葉の橙がかった茶(25 cm ほどの塊で、赤みと灰色みを振る)と、針葉の赤茶。
    float3 leafDry = lerp(float3(0.115, 0.075, 0.045), float3(0.165, 0.085, 0.038), p1);
    float3 needles = lerp(float3(0.070, 0.048, 0.030), float3(0.100, 0.060, 0.032), p1);
    float3 litter = lerp(needles, leafDry, broadleaf);
    // 葉 1 枚ずつ: 葉の上は明るく、葉と葉の間(下の古い葉と影)は暗い。針葉は細かいので明暗を弱める。
    float leafVisible = 1.0 - smoothstep(0.015, 0.05, footprintM);
    float leaves = EARTH_FOREST_FLOOR_LEAF_COVERAGE;
    if (leafVisible > 0.0)
    {
        float l = max(smoothstep(0.55, 0.85, n4.a), smoothstep(0.55, 0.85, n1.g));
        leaves = lerp(EARTH_FOREST_FLOOR_LEAF_COVERAGE, l, leafVisible);
    }
    litter *= lerp(1.0, lerp(0.55, 1.15, leaves), lerp(0.45, 1.0, broadleaf));
    // 湿って朽ちた葉(塊の低い所と、水の集まる所ほど暗く青みに寄る)
    float decay = saturate((1.0 - smoothstep(0.30, 0.55, patches)) * 0.6 + 0.5 * wetness);
    float3 color = lerp(litter, litter * float3(0.60, 0.62, 0.70), decay);
    // むき出しの土(塊のいちばん低い所)
    color = lerp(color, float3(0.042, 0.031, 0.022), 1.0 - smoothstep(0.12, 0.28, patches));
    // 苔(塊の高い所。針葉樹の下と、湿った所ほど多い)。苔の中にも 25 cm ほどの明暗
    float3 moss = lerp(float3(0.040, 0.068, 0.016), float3(0.080, 0.120, 0.028), p1);
    float mossWeight = smoothstep(0.62, 0.80, patches + 0.15 * (1.0 - broadleaf) + 0.20 * wetness);
    return lerp(color, moss, mossWeight);
}

// 雪線(m)。赤道から南北 25 度までは 5,000 m、46 度で 3,100 m(アルプスの夏)、70 度で 0 m。値は推測を含む初期値(2,900 m ではアルプスの峰が雪をかぶりすぎた)。
float EarthSnowlineMeters(float latitudeDegrees)
{
    float a = abs(latitudeDegrees);
    return a < 25.0 ? 5000.0 : (a < 46.0 ? lerp(5000.0, 3100.0, (a - 25.0) / 21.0) : max(0.0, lerp(3100.0, 0.0, (a - 46.0) / 24.0)));
}

// 地面の材質(山地と温帯)。day: 昼の画像の色(線形)、altitudeM: 海面からの高さ、normal・up: 地形の法線と鉛直(天体座標)、
// localM・footprintM: 細部の座標と 1 画素の広さ(m)。返す色は、近くでは材質の反射率、遠く(1 画素が 0.5〜3 km)では昼の画像の色へ戻る。
// 森林限界は雪線の 1,100 m 下。急な所(28〜36 度。傾きは大きな斜面で測る)は岩肌、森林限界より高い所の 20〜28 度の斜面は砂利、雪線より上の 50 度までは雪。
// 植生(森と高山の草地)は、昼の画像が緑の所だけ。緑でない所(砂漠など)は画像の色のまま。境目はノイズで崩す。
// macroConfidence: 大きな斜面の向きが分かる度合い(地域の実在の標高の重み)。0 の所(地域の外)では、残雪・岩の帯を出さず、砂利を弱める。
// 地域の外の法線はメッシュの法線(数 m の起伏まで含む)なので、これらが小さな向きに反応して、白と灰色の斑が紙吹雪のように一面に散った。
// basisAltitudeM: 根拠のある高さ(地域では実在の標高、地域の外では手続きの起伏を足す前の標高の格子)。昼の画像に雪が無い所で雪にするかは、これで決める。
// massLiftM: 雪線と森林限界を上げる量(m。広い高原ほど高い。山塊の効果。地域の外だけ)。
float3 EarthGroundMaterial(float3 day, float altitudeM, float basisAltitudeM, float massLiftM, float3 normal, float3 up, float3 localM, float footprintM, float macroConfidence,
                          float looseM, out float forest, out float rockOut, out float screeOut)
{
    forest = 0.0;
    rockOut = 0.0;
    screeOut = 0.0;
    float near = 1.0 - smoothstep(500.0, 3000.0, footprintM);
    if (near <= 0.0)
    {
        return day;
    }
    float cosine = saturate(dot(normal, up));
    float slopeDegrees = degrees(acos(cosine));
    float latitude = degrees(asin(clamp(up.y, -1.0, 1.0)));
    float snowline = EarthSnowlineMeters(latitude) + massLiftM;
    float treeline = max(0.0, snowline - 1100.0);
    // 境目を崩すノイズ(周期 256 m と 64 m。画素が粗ければ平均の 0.5)
    float breakup = 0.5;
    if (EarthGroundEnabled())
    {
        float w0 = EarthGroundOctaveWeight(256.0, footprintM), w1 = EarthGroundOctaveWeight(64.0, footprintM);
        float lod0 = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 256.0));
        float lod1 = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 64.0));
        float n0 = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 256.0, lod0).a;
        float n1 = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 64.0, lod1).a;
        breakup = 0.5 + 0.65 * w0 * (n0 - 0.5) + 0.35 * w1 * (n1 - 0.5);
    }
    // 北向きの斜面(北半球。南半球は南向き)ほど雪が残る
    float3 pole = float3(0, sign(up.y + 1e-6), 0);
    float3 poleward = normalize(pole - up * dot(pole, up) + 1e-6);
    float shaded = dot(normal - up * cosine, poleward);
    // 植生: 昼の画像の緑の強さ
    float luminance = max(dot(day, float3(0.2126, 0.7152, 0.0722)), 1e-3);
    float green = saturate((day.g - max(day.r, day.b)) / luminance * 4.0);
    float3 forestColor = float3(0.035, 0.055, 0.030);
    float3 meadow = float3(0.090, 0.120, 0.045);
    float3 vegetation = lerp(forestColor, meadow, smoothstep(treeline - 200.0, treeline + 200.0, altitudeM + 300.0 * (breakup - 0.5)));
    float3 color = lerp(day, vegetation, green);
    // 岩肌と砂利。岩は花崗岩・片麻岩の明るい灰色(反射率 約 0.25。0.17 の暗い茶では、雪の中の急な岩壁が日陰で黒い塊に見えた。R3)。
    float3 rock = float3(0.25, 0.245, 0.23) * (0.85 + 0.3 * breakup);
    float3 scree = float3(0.115, 0.10, 0.08);
    // 森林限界の 300 m 上より高い砂利は、岩壁と同じ花崗岩の灰色に寄せる(茶色のままでは、岩の帯が茶色の汚れに見えた。R3)
    scree = lerp(scree, float3(0.17, 0.165, 0.155), smoothstep(treeline + 300.0, treeline + 800.0, altitudeM));
    // 崩れた石のたまり(侵食の結果。厚さ 0.3〜1.5 m で重みを上げる): 岩壁から落ちた花崗岩の石くずの灰色
    float3 talus = float3(0.20, 0.19, 0.175) * (0.9 + 0.2 * breakup);
    // 岩にする傾き: 森林限界より上は 28〜36 度、下は 38〜46 度(森は 40 度近い斜面まで覆う。28 度では谷の斜面の森が岩になった)。
    float alpine = smoothstep(treeline - 100.0, treeline + 300.0, altitudeM);
    float steepStart = lerp(38.0, 28.0, alpine);
    float steep = smoothstep(steepStart, steepStart + 8.0, slopeDegrees + 12.0 * (breakup - 0.5));
    float bare = smoothstep(treeline + 300.0, treeline + 700.0, altitudeM) * smoothstep(20.0, 28.0, slopeDegrees + 10.0 * (breakup - 0.5));
    color = lerp(color, scree, bare * (1.0 - steep) * lerp(0.3, 1.0, macroConfidence));
    float talusWeight = smoothstep(0.3, 1.5, looseM + 0.6 * (breakup - 0.5)) * (1.0 - steep);
    color = lerp(color, talus, talusWeight);
    color = lerp(color, rock, steep);
    // 大きな手がかり(数十〜数百 m。高度 1 km から 2〜10 km 先の斜面でも読める大きさ)の元になるノイズ: 周期 512 m(細胞 約 64 m)と 128 m。
    float n512 = 0.5, n128 = 0.5;
    if (EarthGroundEnabled())
    {
        float lod512 = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 512.0));
        float lod128 = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / 128.0));
        n512 = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 512.0, lod512).g;
        n128 = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, localM / 128.0, lod128).g;
    }
    // 岩の帯: 森林限界より上の 18〜45 度の斜面に、等高線に沿った岩の帯(高さ 約 45 m おき、ノイズで波打つ。厚い所で 10 m ほど)。
    float alpineBand = macroConfidence * smoothstep(treeline + 150.0, treeline + 450.0, altitudeM) * smoothstep(18.0, 26.0, slopeDegrees) * (1.0 - smoothstep(45.0, 55.0, slopeDegrees));
    float strata = 0.5 + 0.5 * sin(altitudeM * (6.2831853 / 45.0) + 9.0 * (n512 - 0.5) + 4.0 * (breakup - 0.5));
    // 128 m のノイズで途切れさせ、切れ切れの露頭にする(続いたままでは、10 km から地図の等高線のように見えた)
    color = lerp(color, rock * 0.8, alpineBand * smoothstep(0.65, 0.88, strata) * smoothstep(0.35, 0.6, n128));
    // 雪
    // 雪は、昼の画像(衛星写真)が雪の明るさを示す所か、雪線より十分高い所だけ。緯度だけで決めると、乾いたチベット高原(北緯 28 度、5,600 m)が
    // 一面の雪になった(本物は夏にほとんど茶色)。
    float snowHint = smoothstep(0.15, 0.30, luminance);
    float snow = smoothstep(snowline - 250.0, snowline + 150.0, altitudeM + 350.0 * (breakup - 0.5) + 200.0 * shaded)
               // 急な岩壁には雪が付かない。境目は狭く(50〜55 度)、ノイズで波打たせる。48〜60 度の広い幅では、雪と岩の境が数十 m ににじみ、
               // 岩壁が雪の上の汚れのように見えた(R3)。
               * (1.0 - smoothstep(50.0, 55.0, slopeDegrees + 14.0 * (breakup - 0.5)))
               // 昼の画像に雪が無くても雪にするのは、根拠のある高さが雪線より十分高い所だけ。手続きの起伏で持ち上がっただけの峰で雪にすると、
               // 地域の外の山(ロッキー)で、起伏の頂ごとに白い塊が散り、遠くの山並みが平らな白い板になった。
               * max(snowHint, smoothstep(snowline + 600.0, snowline + 1200.0, basisAltitudeM));
    // 残雪: 雪線の 900 m 下までの、北向きの斜面の 20〜200 m の雪の塊(夏のアルプスで、斜面の大きさを測る手がかり)。
    float lateZone = macroConfidence * smoothstep(snowline - 900.0, snowline - 500.0, altitudeM) * (1.0 - smoothstep(40.0, 50.0, slopeDegrees));
    // (細胞状のノイズの平均は 0.4〜0.5。境を 0.80 にすると、残雪がほとんど出なかった)
    // 256 m のノイズ(breakup)で残雪の多い所と無い所に分ける(一面に同じ大きさの塊が散ると、紙吹雪のように見えた)。
    // 境目はなだらかにする(急だと、雪で弱くなる地面の凹凸の強さが縁で跳ね、目の近くで雪の縁に青黒い縁取りが出た)。
    float lateSnow = lateZone * smoothstep(0.62, 0.74, 0.65 * n512 + 0.35 * n128 + 0.35 * saturate(shaded)) * smoothstep(0.42, 0.58, breakup)
        // 湿った山(植生の緑がある)か、昼の画像が雪を示す所だけ
        * max(green, snowHint);
    snow = max(snow, lateSnow);
    color = lerp(color, float3(0.80, 0.82, 0.86), snow);
    // 森の割合: 緑の所の、森林限界より下で、岩・砂利・雪でない所
    forest = near * green * (1.0 - smoothstep(treeline - 250.0, treeline + 50.0, altitudeM + 300.0 * (breakup - 0.5)))
           * (1.0 - steep) * (1.0 - snow);
    rockOut = near * steep * (1.0 - snow);
    screeOut = near * max(bare * (1.0 - steep) * lerp(0.3, 1.0, macroConfidence), talusWeight) * (1.0 - snow);
    return lerp(day, color, near);
}

// 画面の上の高さの変化から、法線を傾けます(Mikkelsen の面の勾配)。position: 細部の座標(m)、normal: 元の法線(天体座標)。
float3 EarthGroundBumpNormal(float3 position, float3 normal, float height)
{
    float3 dpdx = ddx(position);
    float3 dpdy = ddy(position);
    float dhdx = ddx(height);
    float dhdy = ddy(height);
    float3 r1 = cross(dpdy, normal);
    float3 r2 = cross(normal, dpdx);
    float det = dot(dpdx, r1);
    if (abs(det) < 1e-12)
    {
        return normal;
    }
    float3 gradient = sign(det) * (dhdx * r1 + dhdy * r2);
    return normalize(abs(det) * normal - gradient);
}

// 地面の凹凸の法線を、1 画素の中で向きがばらつく分だけ元の法線へ戻します(Toksvig の考え方: 1 画素の中の法線の平均は短く、元の向きに近い)。
// 隣の画素との法線の差が大きい所は、1 画素より細かい凹凸を飛び飛びに拾っている所。そのまま照らすと、日の当たる面と当たらない面が
// 画素ごとに入れ替わり、雪の上に黒と白の細かい点が散った(R1、2026-11-17)。凹凸を作る前の高さを早めに消す・細かい微分を使う、の 2 つは効かなかった。
float3 EarthGroundBumpNormalFiltered(float3 position, float3 normal, float height)
{
    float3 bumped = EarthGroundBumpNormal(position, normal, height);
    float3 nx = ddx(bumped);
    float3 ny = ddy(bumped);
    float spread = dot(nx, nx) + dot(ny, ny);
    float keep = 1.0 / (1.0 + 8.0 * spread);
    return normalize(lerp(normal, bumped, keep));
}

// 海の波の高さ(m)。ゆるいうねり 2 つ(波長 80 m・35 m、傾き 0.04)と、時間で流れるなめらかなノイズの細かい波(周期 16 m・4 m・1 m)。
// 規則的な波だけを重ねると、くしのような縞になった。細かい波はノイズにして、向きと形をばらけさせます。
// resolved は、描いた波の傾きの 2 乗の和の見積もり(粗さから差し引く分)。
float EarthOceanHeight(float3 localM, float3 up, float footprintM, float time, out float resolved)
{
    float3 east = normalize(cross(float3(0, 1, 0), up) + float3(1e-5, 0, 0));
    float3 north = cross(up, east);
    float height = 0.0;
    resolved = 0.0;
    [unroll]
    for (int i = 0; i < 2; i++)
    {
        float wavelength = i == 0 ? 80.0 : 35.0;
        float weight = 1.0 - smoothstep(wavelength / 8.0, wavelength / 2.0, footprintM);
        float3 direction = i == 0 ? normalize(east * 0.9 + north * 0.44) : normalize(east * 0.6 - north * 0.8);
        float k = 2.0 * PI / wavelength;
        float slope = 0.04;
        height += weight * (slope / k) * sin(k * dot(localM, direction) - sqrt(9.81 * k) * time);
        resolved += weight * slope * slope * 0.5;
    }
    float period = 16.0;
    [unroll]
    for (int j = 0; j < 3; j++)
    {
        float weight = EarthGroundOctaveWeight(period, footprintM);
        if (weight > 0.0)
        {
            float lod = max(0.0, log2(max(footprintM, 1e-4) * EARTH_GROUND_NOISE_SIZE / period));
            // 波の速さ(深い水の位相速度)で風下へ流します。周期の格子は 1,024 m を割り切るので、流しても座標の丸めの分は消えます。
            float3 drift = (east * 0.8 + north * 0.6) * sqrt(9.81 * period / (2.0 * PI)) * time;
            float4 n = SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, (localM - drift) / period, lod);
            float slope = 0.07;
            height += weight * period * slope * 0.25 * (n.r - 0.83) * 3.0;
            resolved += weight * slope * slope;
        }
        period *= 0.25;
    }
    return height;
}

#endif
