// 落ちている岩の表面(EarthRockPass.hlsl の ForwardLit。岩だけ)。画像のデータを持たず、地面と同じ 3 次元のノイズ(_EarthDetailNoise)だけで作る。
// 3 次元のノイズを岩の中の座標で直に読むので、2 次元の画像を 3 方向から貼る方法(トリプラナー)の継ぎ目や引き伸ばしが無い。
// 苔と雪だけは、トリプラナーの「上から貼る面」と同じ考え方で、上を向く面に付ける。
// 目標は実写の岩の素材(Megascans の北欧の苔むした岩・花崗岩、2026-11-20 に利用者が示したもの)。
// ノイズのチャンネル(EarthCloudNoiseBuilder): R = なめらかな Perlin-Worley、G・B・A = 周期 8・16・32 セルの細胞(反転 Worley。特徴点の近くで 1、境目で 0)。
// 使う側は EarthGround.hlsl(ノイズの宣言と EarthGroundOctaveWeight・EarthSnowlineMeters)を先に読む。
#ifndef EARTH_ROCK_SURFACE_INCLUDED
#define EARTH_ROCK_SURFACE_INCLUDED

// 周期 period(m)のノイズを、1 画素の広さ footprint(m)に合う mip で読む。
float4 EarthRockNoise(float3 p, float period, float footprint)
{
    float lod = max(0.0, log2(max(footprint, 1e-4) * EARTH_GROUND_NOISE_SIZE / period));
    return SAMPLE_TEXTURE3D_LOD(_EarthDetailNoise, sampler_EarthDetailNoise, p / period, lod);
}

// p: 岩の中の座標(m。区画の局所座標)、normal: 面の向き(天体座標)、up: 外向き、footprint: 1 画素の広さ(m)、
// above: 足元からの高さ ÷ 半径、tone: 石の色調(0〜1)、altitudeM: 海抜(m)、latitude: 緯度(度)。
// albedo は石の色を受け取り、苔・地衣類・雪・汚れを載せて返す。height: 凹凸(m)。
void EarthRockSurface(float3 p, float3 normal, float3 up, float footprint, float above, float tone, float altitudeM, float latitude,
                      inout float3 albedo, out float height)
{
    // 岩ごとに模様をずらす(色調は岩ごとに違う)
    p += float3(37.0, 11.0, 23.0) * tone;
    float w2 = EarthGroundOctaveWeight(2.0, footprint), w05 = EarthGroundOctaveWeight(0.5, footprint);
    float w01 = EarthGroundOctaveWeight(0.125, footprint), w003 = EarthGroundOctaveWeight(0.03, footprint);
    // (読む周期の中に、G は 8 個・B は 16 個・A は 32 個の細胞が入る。8 m の G で約 1 m、2 m の G で約 25 cm の細胞)
    float w8 = EarthGroundOctaveWeight(8.0, footprint);
    float4 n8 = EarthRockNoise(p, 8.0, footprint);
    float4 n2 = EarthRockNoise(p, 2.0, footprint);
    float4 n05 = EarthRockNoise(p, 0.5, footprint);
    float4 n01 = EarthRockNoise(p, 0.125, footprint);
    float4 n003 = EarthRockNoise(p, 0.03, footprint);
    float facingUp = dot(normal, up);

    // 1. 形の凹凸: 2 m の膨らみ、50 cm のこぶ
    height = w2 * 0.15 * (n2.r - 0.5) + w05 * 0.05 * (n05.r - 0.5);
    // 2. 割れ目: 細胞の境目(値が小さい)を溝に。約 1 m と約 25 cm の 2 段。溝の奥ほど暗い(窪みの暗さ)
    float crack = max(w8 * (1.0 - smoothstep(0.03, 0.10, n8.g)), 0.6 * w2 * (1.0 - smoothstep(0.03, 0.09, n2.g)));
    height -= 0.03 * crack;
    // 3. 石の地: 明るさの斑、花崗岩の粒(黒い雲母と白い石英の点。近くだけ)
    // 岩ごとの色合い: 暖かい灰色(鉄分を含む)から冷たい灰色まで
    float3 stone = albedo * lerp(float3(1.07, 1.0, 0.92), float3(0.95, 0.99, 1.05), tone) * lerp(1.0, 0.8 + 0.4 * n05.r, w05);
    stone *= lerp(1.0, 0.45, w003 * smoothstep(0.82, 0.9, n003.a));
    stone = lerp(stone, stone * 1.6, w003 * smoothstep(0.7, 0.78, n003.b) * (1.0 - smoothstep(0.82, 0.9, n003.a)));
    height += w01 * 0.008 * (n01.a - 0.5) + w003 * 0.002 * (n003.g - 0.5);
    // 4. 雨の筋: 側面に、上から下へ流れた黒い筋(縦に伸ばしたノイズ。上を向く面には付けない)
    float3 streakP = p - up * dot(p, up) + up * dot(p, up) * 0.15;
    float streak = smoothstep(0.55, 0.75, EarthRockNoise(streakP, 0.5, footprint).r) * saturate(1.0 - abs(facingUp) * 1.5) * w05;
    stone *= lerp(1.0, 0.6, streak);
    stone *= lerp(1.0, 0.3, crack);

    // 5. 苔: 上を向く面に、ふさふさした緑の塊。森林限界より下ほど多く、雪線より上には無い。縁は細胞のノイズでちぎれる。
    float snowline = EarthSnowlineMeters(latitude);
    // 苔は森林限界(雪線の 1,100 m 下)の少し上で消える(雪線の 600 m 下まで残すと、2,000 m の高山の岩まで苔に覆われた)
    float mossClimate = 1.0 - smoothstep(snowline - 1600.0, snowline - 1000.0, altitudeM);
    // (上を向く面にまだらに付ける。岩の全体を覆うと、明るい緑の塊になり石の地が見えなかった。2026-11-20)
    // (平たい岩はほとんどの面が上を向くので、ノイズが高い所だけにする。上を向く面の 4 割ほど)
    float mossCover = 1.3 * facingUp + 0.9 * (n05.r - 0.5) + 0.7 * (n2.r - 0.5) - 1.0 + 0.1 * mossClimate;
    // (縁は 50 cm のなめらかなこぶで決める。12 cm の細胞で切ると、白と緑の細かい迷彩模様になった)
    float moss = mossClimate * smoothstep(0.05, 0.3, mossCover + 0.3 * (n05.g - 0.5)) * (1.0 - crack * 0.6);
    float3 mossColor = lerp(float3(0.025, 0.04, 0.01), float3(0.07, 0.09, 0.025), n05.b) * lerp(0.7, 1.15, n003.g);
    height += moss * (0.015 + 0.01 * n01.r);

    // 6. 地衣類: 苔の無い露出した面に、かさぶた状の斑(灰白・黄)。岩の上の方ほど多い
    float lichenSpots = smoothstep(0.62, 0.7, n01.b) * smoothstep(0.3, 0.6, n05.g) * saturate(above * 1.5) * (1.0 - moss);
    float3 lichenColor = lerp(float3(0.32, 0.32, 0.29), float3(0.36, 0.30, 0.08), smoothstep(0.4, 0.6, n2.b));
    stone = lerp(stone, lichenColor, 0.75 * lichenSpots * w05);

    albedo = lerp(stone, mossColor, moss);

    // 7. 雪: 雪線より上の、上を向く面
    float snow = smoothstep(snowline - 200.0, snowline + 200.0, altitudeM + 300.0 * (n2.r - 0.5)) * smoothstep(0.35, 0.6, facingUp + 0.2 * (n05.r - 0.5));
    albedo = lerp(albedo, float3(0.8, 0.82, 0.86), snow);
    height += snow * 0.03;

    // 8. 根元: 土の汚れ(足元から半径の 0.35 倍の高さまで)。苔と雪の上には薄く
    float base = (1.0 - smoothstep(0.0, 0.35, above + 0.1 * (n05.r - 0.5))) * (1.0 - 0.6 * max(moss, snow));
    albedo = lerp(albedo, float3(0.045, 0.04, 0.03), 0.6 * base);
}

#endif
