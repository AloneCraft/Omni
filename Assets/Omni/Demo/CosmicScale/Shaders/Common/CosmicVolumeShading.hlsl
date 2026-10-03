// 星雲・星団・銀河・電波銀河・大規模構造・観測可能な宇宙（CosmicVolume）。境界の球（単位半径 q、|q| ≤ 1）の中を光線で積分し、
// 放射と吸収を前から後ろへ合成します（乗算済みアルファ）。形は _CosmicBody.y の番号（keyword ではなく uniform の分岐）。
// 形はどれも手続き生成の「それらしい概略」で、特定の天体の写真をなぞっていません（HUD と設計書で明示）。
// 時間変化はゆっくりにします（星雲の乱流のゆらぎ、銀河の差動回転と剛体回転する腕、宇宙の網のきらめき）。
// _CosmicBody.y（形）: 0 環状の惑星状星雲、1 双極の惑星状星雲、2 超新星残骸の繊維、3 HII 領域（散光星雲）、4 球状星団、
//   5 円盤銀河（渦巻・棒・不規則）、6 楕円銀河、7 電波銀河（ジェットとローブ、偽色）、8 宇宙の網（超銀河団・グレートウォール）、9 観測可能な宇宙。
// _CosmicP0: rgb = 主の色、w = 明るさ。_CosmicP1: rgb = 副の色、w = 密度。
// _CosmicP2: x,y,z = 形ごとの数値（下の各関数）、w = 時間の倍率。_CosmicP3: x,y,z = 形ごとの数値、w = 歩数の倍率。
#ifndef COSMIC_VOLUME_SHADING_INCLUDED
#define COSMIC_VOLUME_SHADING_INCLUDED

#define COSMIC_VOLUME_STEPS 32

// 起動時に焼いた3次元密度（CosmicVolumeAtlas）。_CosmicBody.w = スラブの番号（星雲 1.., 銀河 101.., 0 は焼いた形を使わない）。
TEXTURE3D(_CosmicNebulaAtlas); SAMPLER(sampler_CosmicNebulaAtlas);
TEXTURE3D(_CosmicGalaxyAtlas); SAMPLER(sampler_CosmicGalaxyAtlas);
float _CosmicVolumeBaked;
float _CosmicGuidedMask;
// x = 星雲のスラブ数、y = 銀河のスラブ数、z = 星雲の1スラブの格子数、w = 銀河の1スラブの奥行きの格子数。
float4 _CosmicAtlasInfo;
// x = 銀河の面の格子数。
float4 _CosmicAtlasPlane;

struct CosmicMedium
{
    float3 emission;
    float absorption;
};

CosmicMedium CosmicEmpty(){CosmicMedium m; m.emission = 0; m.absorption = 0; return m;}

// 0: 環状の惑星状星雲（環状星雲・らせん星雲）。環の軸は物体の Y。内側は青緑（[O III]）、外側は赤（Hα）。
CosmicMedium CosmicRingNebula(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float rho = length(q.xz);
    float ring = exp(-pow((rho - _CosmicP2.x) / _CosmicP2.y, 2.0)) * exp(-pow(q.y / (_CosmicP2.z + 0.2 * rho), 2.0));
    float n = CosmicFbmTex(q * 5.0 + float3(0, t * 0.01, _CosmicBody.z), 5, fp * 5.0, 2.1, 0.55);
    // 彗星状の小塊（らせん星雲）: 半径方向に伸びた筋。
    float knots = pow(saturate(CosmicNoiseTex(float3(atan2(q.z, q.x) * 18.0, rho * 4.0, q.y * 3.0 + _CosmicBody.z), fp) * 0.5 + 0.5), 6.0) * _CosmicP3.x;
    float density = ring * (0.55 + 0.7 * (0.5 + 0.5 * n)) + knots * smoothstep(0.3, 0.9, rho) * smoothstep(1.0, 0.8, rho);
    float inner = exp(-pow(rho / max(_CosmicP2.x * 0.8, 0.05), 2.0)) * exp(-pow(q.y / 0.4, 2.0));
    float3 color = lerp(_CosmicP1.rgb, _CosmicP0.rgb, smoothstep(_CosmicP2.x - 0.15, _CosmicP2.x + 0.2, rho));
    m.emission = color * density + _CosmicP1.rgb * inner * 0.35;
    // 中心の白色矮星。
    m.emission += float3(0.8, 0.9, 1.0) * exp(-dot(q, q) / 0.0004) * 4.0;
    return m;
}

// 1: 双極の惑星状星雲（キャッツアイ星雲）。傾いた入れ子の楕円体の殻と、同心の淡い環。
CosmicMedium CosmicBipolarNebula(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float n = CosmicFbmTex(q * 6.0 + _CosmicBody.z + t * 0.005, 4, fp * 6.0, 2.0, 0.5);
    float3 a = q / float3(0.35, 0.75, 0.35);
    float3 b = CosmicRotateAxis(q, normalize(float3(0.3, 0, 1)), 0.9) / float3(0.3, 0.6, 0.3);
    float shellA = exp(-pow((length(a) - 1.0) / 0.12, 2.0));
    float shellB = exp(-pow((length(b) - 1.0) / 0.10, 2.0));
    float halo = exp(-pow(frac(length(q) * 5.0) - 0.5, 2.0) / 0.01) * smoothstep(1.0, 0.5, length(q)) * 0.15;
    m.emission = _CosmicP0.rgb * (shellA * (0.7 + 0.5 * n)) + _CosmicP1.rgb * (shellB * (0.8 + 0.4 * n)) + _CosmicP0.rgb * halo;
    m.emission += float3(0.85, 0.95, 1.0) * exp(-dot(q, q) / 0.0003) * 4.0;
    return m;
}

// 2: 超新星残骸（かに星雲）。楕円体の中の橙赤の繊維の網と、青白いシンクロトロンの拡散光。
CosmicMedium CosmicSupernovaRemnant(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float3 e = q / float3(1.0, 0.68, 0.75);
    float r = length(e);
    if (r > 1.0) return m;
    float n = CosmicFbmTex(e * 3.5 + _CosmicBody.z + float3(t * 0.004, 0, 0), 5, fp * 3.5, 2.1, 0.55);
    float filaments = pow(saturate(1.0 - abs(n) * 3.0), 5.0) * smoothstep(1.0, 0.55, r);
    float synchrotron = exp(-r * r * 2.5);
    m.emission = _CosmicP0.rgb * filaments * 1.6 + _CosmicP1.rgb * synchrotron * 0.45;
    // 中心のパルサー（点滅）。
    m.emission += float3(0.8, 0.9, 1.0) * exp(-dot(q, q) / 0.0002) * (3.0 + 2.0 * sin(t * 12.0));
    return m;
}

// 3: HII 領域（オリオン大星雲・わし星雲・タランチュラ星雲）。赤い電離ガスの雲、青緑の芯、暗い塵の柱と筋、埋もれた若い星。
CosmicMedium CosmicHiiRegion(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float r = length(q);
    float3 drift = float3(t * 0.006, t * 0.003, 0);
    if (r > 1.0) return m;
    // 不規則な外形: 低周波のノイズで半径をゆがめ、雲の切れ目を作ります（球の塊に見せない）。
    // 外形を先に求め、外側では高い周波数の雲を引きません（1歩あたりのテクスチャ参照を減らす）。
    float shape = CosmicFbmTex(q * 1.3 + _CosmicBody.z * 3.1, 2, fp * 1.3, 2.0, 0.5);
    float envelope = smoothstep(1.0, 0.45, r * (1.0 - 0.45 * shape));
    if (envelope <= 0.0) return m;
    float cloud = CosmicFbmTex(q * 2.2 + _CosmicBody.z + drift, 4, fp * 2.2, 2.05, 0.55);
    float detail = CosmicFbmTex(q * 7.0 - drift, 2, fp * 7.0, 2.1, 0.5);
    float density = saturate(smoothstep(-0.15, 0.45, cloud + 0.25 * shape) * 1.2 + detail * 0.25) * envelope;
    float core = exp(-pow(r / 0.35, 2.0));
    // 塵の柱（わし星雲の「創造の柱」を連想させる、ノイズの筋）。
    float pillars = _CosmicP2.x > 0.05 ? smoothstep(0.15, 0.45, CosmicFbmTex(float3(q.x * 4.0, q.y * 1.2, q.z * 4.0) + _CosmicBody.z * 2.0, 2, fp * 4.0, 2.0, 0.5)) * _CosmicP2.x : 0.0;
    float dust = saturate(smoothstep(0.1, 0.5, detail) * 0.6 + pillars) * envelope;
    m.emission = (_CosmicP0.rgb * density + _CosmicP1.rgb * core * density * 1.5) * (1.0 - 0.5 * dust);
    m.absorption = dust * _CosmicP2.y;
    return m;
}

// 6: 楕円銀河（IC 1101）。Sérsic 型（n = 4）の滑らかな黄色い光と、まわりの球状星団の点。
CosmicMedium CosmicElliptical(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float3 e = q / float3(1.0, 0.72, 0.85);
    float r = max(length(e), 1e-3);
    float profile = exp(-7.67 * (pow(r / 0.25, 0.25) - 1.0));
    m.emission = lerp(_CosmicP0.rgb, _CosmicP1.rgb, saturate(r * 1.4)) * min(profile, 40.0) * 0.06;
    return m;
}

// 5: 円盤銀河。腕は剛体回転する密度波（対数らせん）、星と塵は差動回転（平坦な回転曲線: Ω ∝ 1/r）を2位相リセットで回します。
// _CosmicP2: x = 腕の本数、y = 腕のピッチ角（ラジアン）、z = 棒の強さ。_CosmicP3: x = 不規則さ（0 渦巻 〜 1 不規則）、y = 円盤の厚さ、z = バルジの強さ。
CosmicMedium CosmicDiskGalaxy(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float r = length(q.xz);
    float thickness = _CosmicP3.y;
    float vertical = exp(-abs(q.y) / thickness);
    float disk = exp(-r / 0.42) * vertical * smoothstep(1.0, 0.85, r);
    if (disk < 1e-4 && r > 0.2) return m;
    float pattern = t * 0.0025;
    float phi = atan2(q.z, q.x);
    float arms = _CosmicP2.x;
    float spiral = log(max(r, 0.02)) / tan(max(_CosmicP2.y, 0.05));
    float armWave = 0.5 + 0.5 * cos(arms * (phi - spiral - pattern));
    // 棒（中心の細長い明るい部分）。
    float2 barAxis = float2(cos(pattern * 1.3), sin(pattern * 1.3));
    float along = dot(q.xz, barAxis), across = dot(q.xz, float2(-barAxis.y, barAxis.x));
    float bar = exp(-pow(along / 0.32, 2.0) - pow(across / 0.07, 2.0)) * _CosmicP2.z;
    float stars = 0;
    [unroll] for (int j = 0; j < 2; j++)
    {
        float tau, weight, epoch;
        CosmicFlowPhase(t, 60.0, j, tau, weight, epoch);
        float omega = 0.05 / max(r, 0.05);
        float3 p = CosmicRotateY(q, -omega * tau * 60.0);
        float3 domain = p * float3(6.0, 12.0, 6.0) + (CosmicHash3(int3((int)epoch, j, (int)_CosmicBody.z)) - 0.5) * 4.0;
        stars += (0.5 + 0.5 * CosmicFbmTex(domain, 3, fp * 12.0, 2.1, 0.55)) * weight;
    }
    // 塵のむらは差動回転させず、剛体回転する腕と一緒に回します（2位相分のテクスチャ参照を省く）。
    float dustNoise = 0.5 + 0.5 * CosmicFbmTex(CosmicRotateY(q, -pattern) * float3(10.0, 20.0, 10.0) + 9.0 + _CosmicBody.z, 2, fp * 20.0, 2.0, 0.5);
    float irregular = _CosmicP3.x;
    float armMask = lerp(pow(armWave, 2.0) * (0.6 + 0.6 * stars), stars, irregular);
    float young = armMask * stars;
    float3 old = _CosmicP1.rgb * disk * (0.45 + 0.4 * stars);
    float3 blue = _CosmicP0.rgb * disk * young * 2.4;
    // 星形成領域（腕の上のピンクの点）。
    float knots = pow(saturate(stars * 1.4 - 0.55), 4.0) * armMask * disk * 6.0;
    float bulge = exp(-pow(length(q / float3(1.0, 0.7, 1.0)) / 0.08, 1.2)) * _CosmicP3.z;
    m.emission = old + blue + float3(1.0, 0.45, 0.6) * knots + _CosmicP1.rgb * (bulge * 3.0 + bar * disk * 2.0);
    // 塵の帯（腕の内側の縁）。
    float lane = pow(saturate(0.5 + 0.5 * cos(arms * (phi - spiral - pattern) + 1.2)), 6.0) * (1.0 - irregular * 0.6);
    m.absorption = disk * exp(-abs(q.y) / (thickness * 0.5)) * (lane * 0.8 + dustNoise * 0.4) * 9.0;
    return m;
}

// 7: 電波銀河（アルキオネウス）。中心の小さな母銀河、細いジェット、両端の大きなローブ。電波の強さを偽色で表します。
CosmicMedium CosmicRadioGalaxy(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float host = exp(-dot(q, q) / 0.0006);
    float rho = length(q.xz);
    float jet = exp(-pow(rho / (0.008 + 0.03 * abs(q.y)), 2.0)) * smoothstep(0.85, 0.2, abs(q.y));
    float3 lobeCenter = float3(0, sign(q.y) * 0.72, 0);
    float3 l = (q - lobeCenter) / float3(0.26, 0.24, 0.26);
    float lobeNoise = CosmicFbmTex(q * 4.0 + _CosmicBody.z + float3(0, t * 0.002, 0), 5, fp * 4.0, 2.1, 0.55);
    float lobe = exp(-pow(length(l) * (1.0 + 0.35 * lobeNoise), 2.0) * 1.4);
    m.emission = float3(1.0, 0.92, 0.75) * host * 3.0 + _CosmicP1.rgb * jet * 0.8 + lerp(_CosmicP0.rgb, _CosmicP1.rgb, saturate(0.5 + lobeNoise)) * lobe * 0.35;
    return m;
}

// 8: 宇宙の網（超銀河団・グレートウォール）。Worley の稜線で銀河のフィラメントと結節点を作り、全体の形で包みます。
// _CosmicP2: x = 網の細かさ、y = 形（0 球、1 壁: 薄い板）、z = 中心へ集まる流れの強さ（ラニアケア）。
CosmicMedium CosmicCosmicWeb(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float3 shapeQ = _CosmicP2.y > 0.5 ? q / float3(1.0, 0.22, 0.5) : q;
    // 外形は低周波のノイズでゆがめ、完全な球や板に見せません。
    float edge = CosmicFbmTex(q * 1.4 + _CosmicBody.z * 0.37, 3, fp * 1.4, 2.0, 0.5);
    float envelope = smoothstep(1.0, 0.6, length(shapeQ) * (1.0 - 0.35 * edge));
    if (envelope <= 0) return m;
    float frequency = _CosmicP2.x;
    // 中心へ集まる流れ: 中心に近いほど網を引き寄せて濃くします（銀河の流れの「盆地」）。
    float3 p = q * frequency * (1.0 + _CosmicP2.z * 0.35 * (1.0 - length(q)));
    // 大きな空洞の壁（銀河のフィラメント）と、その中の細かい網の2段。交わるところが銀河団（明るい結節点）になります。
    float2 w = CosmicWorleyTex(p + _CosmicBody.z, fp * frequency);
    float wall = exp(-pow((w.y - w.x) / 0.08, 2.0));
    float2 w2 = CosmicWorleyTex(p * 2.6 + 11.0 + _CosmicBody.z, fp * frequency * 2.6);
    float fine = exp(-pow((w2.y - w2.x) / 0.07, 2.0)) * CosmicOctaveWeight(frequency * 2.6, fp);
    float cluster = pow(wall * fine, 2.0);
    float sparkle = CosmicOctaveWeight(frequency * 8.0, fp) * pow(saturate(CosmicNoiseTex(q * frequency * 8.0 + _CosmicBody.z, fp) * 0.5 + 0.5), 6.0) * 2.0;
    float filament = wall * (0.35 + 0.65 * fine);
    m.emission = (_CosmicP0.rgb * filament * 0.45 + _CosmicP1.rgb * cluster * 2.5 + _CosmicP1.rgb * sparkle * filament) * envelope;
    return m;
}

// 9: 観測可能な宇宙。内側は宇宙の網、外縁は宇宙マイクロ波背景放射（CMB）を連想させる殻（手続き生成の揺らぎ、観測図ではありません）。
CosmicMedium CosmicUniverse(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicCosmicWeb(q, t, fp);
    float r = length(q);
    float shell = exp(-pow((r - 0.97) / 0.025, 2.0));
    float fluctuation = shell > 0.01 ? CosmicFbmTex(q * 9.0 + 3.0, 5, fp * 9.0, 2.0, 0.6) : 0.0;
    float3 cmb = lerp(float3(0.15, 0.25, 0.9), float3(1.0, 0.55, 0.15), saturate(0.5 + fluctuation * 1.4));
    m.emission += cmb * shell * 0.9;
    return m;
}

int CosmicSlabCode() { return (int)(_CosmicBody.w + 0.5); }

// 星雲の atlas（値は平方根で入っているので2乗して返す）。ミップは画素の大きさで選び、スラブの境界の半格子より内側だけを読みます。
float4 CosmicNebulaTexel(float3 q, float footprint)
{
    float texels = _CosmicAtlasInfo.z;
    float lod = clamp(log2(max(footprint * texels * 0.5, 1e-6)), 0.0, 5.0);
    float halfTexel = 0.5 * exp2(lod) / texels;
    float3 uvw = saturate(q * 0.5 + 0.5);
    uvw.z = ((float)(CosmicSlabCode() - 1) + clamp(uvw.z, halfTexel, 1.0 - halfTexel)) / _CosmicAtlasInfo.x;
    float4 c = SAMPLE_TEXTURE3D_LOD(_CosmicNebulaAtlas, sampler_CosmicNebulaAtlas, uvw, lod);
    return c * c;
}

// 銀河の atlas。テクスチャの x, y = 円盤の面（q.x, q.z）、z = 鉛直（±halfHeight を ±1 へ）。
float4 CosmicGalaxyTexel(float3 q, float halfHeight, float footprint)
{
    float lod = clamp(log2(max(footprint * _CosmicAtlasPlane.x * 0.5, 1e-6)), 0.0, 4.0);
    float halfTexel = 0.5 * exp2(lod) / _CosmicAtlasInfo.w;
    float v = clamp(q.y / halfHeight, -1.0, 1.0) * 0.5 + 0.5;
    float3 uvw = float3(saturate(q.x * 0.5 + 0.5), saturate(q.z * 0.5 + 0.5),
        ((float)(CosmicSlabCode() - 101) + clamp(v, halfTexel, 1.0 - halfTexel)) / _CosmicAtlasInfo.y);
    float4 c = SAMPLE_TEXTURE3D_LOD(_CosmicGalaxyAtlas, sampler_CosmicGalaxyAtlas, uvw, lod);
    return c * c;
}

// 焼いた星雲（と電波銀河のローブ）。テクスチャの解像度より細かい模様は、ゆっくり流れる3次元ノイズで足します。
CosmicMedium CosmicBakedNebula(float3 q, float t, float fp, uint shape)
{
    CosmicMedium m = CosmicEmpty();
    if (dot(q, q) > 1.0) return m;
    float4 c = CosmicNebulaTexel(q, fp);
    uint slab = (uint)(CosmicSlabCode() - 1);
    bool guided = ((((uint)(_CosmicGuidedMask + 0.5)) >> slab) & 1u) != 0u;
    float3 drift = float3(t * 0.004, t * 0.002, 0);
    float detail = 0.75 + 0.5 * saturate(CosmicNoiseTex(q * 9.0 + drift + _CosmicBody.z, fp * 9.0) * 0.5 + 0.5);
    if (guided)
    {
        // 画像のガイドから作ったスラブ: RGB = 放射（元の画像の色）、A = 塵の吸収（CosmicVolumeBake.compute の BakeGuided）。
        m.emission = c.rgb * (detail / 0.35);
        m.absorption = c.a * 20.0 / max(_CosmicP1.w, 1e-3);
        return m;
    }
    if (shape == 8 || shape == 9)
    {
        // 宇宙の網: 焼いた壁と結節点に、細かいきらめき（銀河の集まり）を足します。きらめきは線ではなく等方的な塊にします
        // （ノイズの稜線や、テクスチャから補間した Worley の壁は、等値線が指紋のような同心円の縞に見えたため）。
        float frequency = _CosmicP2.x;
        float blob = CosmicNoiseTex(q * frequency * 8.0 + _CosmicBody.z, fp * frequency * 8.0);
        float sparkle = CosmicOctaveWeight(frequency * 8.0, fp) * smoothstep(0.35, 0.75, blob) * 1.5;
        m.emission = _CosmicP0.rgb * c.r * 0.45 + _CosmicP1.rgb * c.g * 2.5 + _CosmicP1.rgb * sparkle * c.r;
        float3 cmb = lerp(float3(0.15, 0.25, 0.9), float3(1.0, 0.55, 0.15), c.a);
        m.emission += cmb * c.b * 0.9;
        return m;
    }
    if (shape == 7)
    {
        float host = exp(-dot(q, q) / 0.0006);
        m.emission = float3(1.0, 0.92, 0.75) * host * 3.0 + lerp(_CosmicP0.rgb, _CosmicP1.rgb, saturate(c.r * 1.4)) * c.r * 0.5 * detail + _CosmicP1.rgb * c.g * 1.2;
        return m;
    }
    m.emission = (_CosmicP0.rgb * c.r + _CosmicP1.rgb * c.g) * (1.4 * detail) + float3(0.85, 0.92, 1.0) * c.a * 2.0;
    m.absorption = c.b * 6.0 * detail;
    return m;
}

// 焼いた円盤銀河。腕の模様（密度波）は剛体回転、中心のバルジは解析的に足します。
CosmicMedium CosmicBakedGalaxy(float3 q, float t, float fp)
{
    CosmicMedium m = CosmicEmpty();
    float halfHeight = max(_CosmicP3.y * 8.0, 0.14) * 0.5;
    float pattern = t * 0.0025;
    float3 rq = CosmicRotateY(q, -pattern);
    float4 c = CosmicGalaxyTexel(rq, halfHeight, fp);
    float sparkle = 0.6 + 0.8 * saturate(CosmicNoiseTex(rq * float3(40.0, 60.0, 40.0) + _CosmicBody.z, fp * 40.0) * 0.5 + 0.5);
    float bulge = exp(-pow(length(q / float3(1.0, 0.7, 1.0)) / 0.08, 1.2)) * _CosmicP3.z;
    m.emission = _CosmicP1.rgb * (c.a * 1.2 + bulge * 3.0) + _CosmicP0.rgb * c.g * 2.2 * sparkle + float3(1.0, 0.45, 0.6) * c.r * 4.0;
    m.absorption = c.b * 18.0;
    return m;
}

CosmicMedium CosmicMediumAt(uint shape, float3 q, float t, float fp)
{
    if (_CosmicVolumeBaked > 0.5)
    {
        int code = CosmicSlabCode();
        if (code >= 101 && shape == 5) return CosmicBakedGalaxy(q, t, fp);
        if (code >= 1 && code < 101) return CosmicBakedNebula(q, t, fp, shape);
    }
    if (shape == 0) return CosmicRingNebula(q, t, fp);
    if (shape == 1) return CosmicBipolarNebula(q, t, fp);
    if (shape == 2) return CosmicSupernovaRemnant(q, t, fp);
    if (shape == 3) return CosmicHiiRegion(q, t, fp);
    if (shape == 5) return CosmicDiskGalaxy(q, t, fp);
    if (shape == 6) return CosmicElliptical(q, t, fp);
    if (shape == 7) return CosmicRadioGalaxy(q, t, fp);
    if (shape == 8) return CosmicCosmicWeb(q, t, fp);
    return CosmicUniverse(q, t, fp);
}

// 4: 球状星団（オメガ星団）。Plummer 分布の面密度で、視線に垂直な面の上に星を散らします（体積の積分は不要）。
float4 CosmicGlobularCluster(CosmicRay ray)
{
    float tc = -dot(ray.origin, ray.direction);
    float3 closest = ray.origin + ray.direction * tc;
    float b = length(closest) * 2.0;
    if (b > 1.0) return 0;
    float a = _CosmicP2.x;
    float surface = pow(1.0 + b * b / (a * a), -2.0);
    // 視線に垂直な面の2軸。
    float3 axisU = normalize(cross(ray.direction, abs(ray.direction.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
    float3 axisV = cross(ray.direction, axisU);
    float2 plane = float2(dot(closest, axisU), dot(closest, axisV)) * 2.0;
    float pixel = ray.pixelAngle * length(ray.origin) * 2.0;
    float3 stars = 0;
    [unroll] for (int layer = 0; layer < 3; layer++)
    {
        float density = 60.0 * (layer + 1) * (layer + 1);
        float2 cellPosition = plane * density;
        int2 cell = (int2)floor(cellPosition);
        float3 h = CosmicHash3(int3(cell, layer + (int)_CosmicBody.z * 7));
        if (h.x < surface * (layer == 0 ? 0.9 : 0.75))
        {
            float2 starPosition = (float2(cell) + 0.5 + (h.yz - 0.5) * 0.5) / density;
            float distance = length(plane - starPosition);
            float size = max(pixel * 0.8, 0.0006);
            float3 color = CosmicBlackbody(lerp(3800.0, 7500.0, CosmicHash1(int3(cell, 91))));
            stars += color * exp(-distance * distance / (size * size)) * (0.6 + 2.0 * pow(h.y, 4.0)) / (layer + 1);
        }
    }
    float3 glow = _CosmicP0.rgb * surface * 0.25;
    float3 color = (stars + glow) * _CosmicP0.w;
    return float4(color, 0);
}

float4 CosmicShellShade(CosmicRay ray)
{
    uint shape = (uint)(_CosmicBody.y + 0.5);
    if (shape == 4) return CosmicGlobularCluster(ray);
    float t = CosmicSeconds() * _CosmicP2.w;
    float enter = ray.enter, exit = ray.exit;
    if (shape == 5)
    {
        // 円盤銀河は薄い板の中だけを積分します（球全体を歩くと、ほとんどの歩数が空の空間に使われる）。
        float halfHeight = max(_CosmicP3.y * 8.0, 0.14) * 0.5;
        if (abs(ray.direction.y) > 1e-5)
        {
            float a = (-halfHeight - ray.origin.y) / ray.direction.y, b = (halfHeight - ray.origin.y) / ray.direction.y;
            enter = max(enter, min(a, b)); exit = min(exit, max(a, b));
        }
        else if (abs(ray.origin.y) > halfHeight) return 0;
    }
    float length01 = exit - enter;
    if (length01 <= 0) return 0;
    int steps = (int)(COSMIC_VOLUME_STEPS * max(_CosmicP3.w, 0.25));
    // 画像のガイドから作った星雲は、奥行きの層が薄いので歩数を2倍にします（取りこぼすと中心から放射状の筋が出たため）。
    int code = CosmicSlabCode();
    if (_CosmicVolumeBaked > 0.5 && code >= 1 && code < 101 && (((((uint)(_CosmicGuidedMask + 0.5)) >> (uint)(code - 1)) & 1u) != 0u)) steps *= 2;
    float dt = length01 / steps;
    // 画素ごとに始点をずらして段差の縞を消します（インターリーブド勾配ノイズ）。
    // 始点のずらしは画面の画素の座標から求めます（物体空間の面の位置から求めると隣の画素とほぼ同じ値になり、
    // 等間隔の標本の殻と薄い壁の交わりが指紋のような同心円の縞として残ったため）。
    float2 pixel = floor(ray.screenUV * _ScaledScreenParams.xy);
    float jitter = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    float3 color = 0;
    float transmittance = 1;
    float density = _CosmicP1.w;
    [loop] for (int i = 0; i < steps; i++)
    {
        float s = enter + (i + jitter) * dt;
        float3 q = (ray.origin + ray.direction * s) * 2.0;
        float footprint = ray.pixelAngle * max(s, 1e-4) * 2.0;
        CosmicMedium medium = CosmicMediumAt(shape, q, t, footprint);
        float stepLength = dt * 2.0;
        color += transmittance * medium.emission * density * stepLength;
        transmittance *= exp(-medium.absorption * density * stepLength);
        if (transmittance < 0.01) break;
    }
    color *= _CosmicP0.w;
    float alpha = 1.0 - transmittance;
    return float4(color, alpha);
}

#endif
