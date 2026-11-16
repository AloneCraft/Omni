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
    float roughness = lerp(0.7, 1.5, rock) * (1.0 - 0.6 * snow) * (1.0 - 0.5 * sand);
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
            // 凹凸は、岩ではセルの形がはっきりした Worley(G・B)、砂・雪・草地ではなめらかな Perlin-Worley(R。平均 約 0.83)。中心を 0 にしてから足します。
            // (砂に Worley を使うと、細かいセルがレンガを並べたような模様に見えた)
            float worley = (n.g + n.b) - 1.0;
            float smooth = (n.r - 0.83) * 3.0;
            height += weight * period * 0.03 * roughness * lerp(smooth, worley, rock);
            variation += weight * 0.18 * (n.a - 0.5);
        }
        period *= 0.25;
    }
    // 雪と砂は色むらを弱くします。
    albedo = clamp(1.0 + variation * (1.0 - 0.6 * snow) * (1.0 - 0.3 * sand) * 2.0, 0.6, 1.4);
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
