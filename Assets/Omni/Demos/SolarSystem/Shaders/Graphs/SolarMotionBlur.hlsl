// SolarSystem のモーションブラー(Fullscreen の Shader Graph「SolarMotionBlur」の Custom Function)。
// 利用者が URP 標準の書き方だけで書くブラーの見本。Radial のことは何も書かない。
// Scene の深度は SampleSceneDepth と LinearEyeDepth、動きは _MotionVectorTexture、色は _BlitTexture で読む。
// Omni が Graph を Radial 版へ変換すると、SampleSceneDepth が物理の距離の深度を返すように置き換わる(RadialWarpNode.hlsl)。
//
// 考え方: 1 フレームの間に、この画素に何が見えていたかを平均する。
// 標本 Y の色がこの画素 X に届くのは、X が Y の通った線分(Y の前回の位置 → 今の位置)の上にあるときだけ。
// 回る天体の表面の点は前のフレームでも円盤の内側に映るので、どれだけ速く回しても縁の外へ色を出さない。
// 奥の色を手前の物へは混ぜない(前のフレームの深度を Graph から読めないため。回る天体では、混ぜないのが正しい)。
// 1 回の全画面処理なので、周りで最も長い動きは、周囲 16 点の動きから選ぶ(タイルごとの最大を先に求める段の代わり)。
#ifndef SOLAR_MOTION_BLUR_INCLUDED
#define SOLAR_MOTION_BLUR_INCLUDED

// 元の色(全画面の処理の入力)と動きの記録。Shader Graph は Custom Function のファイルを URP Sample Buffer ノードの宣言より
// 前に置くので、ノードには頼らずここで宣言する(Sample Buffer ノードと同じ名前で、URP が渡す物を読む)。
TEXTURE2D_X(_BlitTexture);
TEXTURE2D_X(_MotionVectorTexture);

// 画素が 1 フレームに動いた量(画素、現在 − 前回)。強さを掛けてから、長さを上限(画面に対する割合)で切る。
float2 SolarBlurVelocityPixels(int2 pixel, float4 settings)
{
    float2 velocity = LOAD_TEXTURE2D_X(_MotionVectorTexture, pixel).xy * settings.x;
    float length2 = dot(velocity, velocity);
    if (length2 > settings.y * settings.y)
        velocity *= settings.y * rsqrt(length2);
    return velocity * _ScreenSize.xy;
}

float SolarBlurEyeDepth(int2 pixel)
{
    return LinearEyeDepth(SampleSceneDepth((pixel + 0.5f) * _ScreenSize.zw), _ZBufferParams);
}

// 自分から offset だけ離れた点が、動き velocity で通った線分(前回の位置 → 今の位置)の上に自分があるか(0〜1)。
float SolarBlurOnPath(float2 offset, float2 velocity)
{
    float speed = length(velocity);
    float2 direction = velocity / max(speed, 1.0e-4f);
    float along = dot(offset, direction);
    float distance = length(offset);
    float across = sqrt(max(distance * distance - along * along, 0.0f));
    return saturate(along) * saturate(speed - along) * saturate(1.5f + 0.05f * distance - across);
}

void SolarBlurAccumulate(float2 origin, float2 offset, int2 limit, float depthX, float soft, float4 settings,
    inout float3 sum, inout float weight)
{
    int2 sample = clamp((int2)round(origin + offset), 0, limit);
    // 同じ物か手前の標本だけを、その標本の動きで自分へ届く分だけ混ぜる。
    float front = saturate(1.0f - (SolarBlurEyeDepth(sample) - depthX) / soft);
    float alpha = front * SolarBlurOnPath(offset, SolarBlurVelocityPixels(sample, settings));
    weight += alpha;
    sum += LOAD_TEXTURE2D_X(_BlitTexture, sample).rgb * alpha;
}

// Settings: x = 強さ(シャッターの割合)、y = 動きの長さの上限(画面に対する割合)、z = 標本数(線ごと)。
// CenterRawDepth は Scene Depth ノード(Raw)の値。ノードがあると、Graph は Scene の深度を使うと宣言する。
void SolarMotionBlur_float(float2 UV, float CenterRawDepth, float4 Settings, out float3 Color, out float Alpha)
{
    Alpha = 1.0f;
    int2 limit = (int2)_ScreenSize.xy - 1;
    int2 pixel = clamp((int2)(UV * _ScreenSize.xy), 0, limit);
    float4 center = LOAD_TEXTURE2D_X(_BlitTexture, pixel);
    Color = center.rgb;
    float2 origin = pixel;

    // 周りで最も長い動き(探す線の向きと長さ)。
    float reach = Settings.y * max(_ScreenSize.x, _ScreenSize.y);
    float2 neighbor = SolarBlurVelocityPixels(pixel, Settings);
    float best = dot(neighbor, neighbor);
    [unroll]
    for (int k = 0; k < 16; k++)
    {
        float angle = (k & 7) * (6.2831853f / 8.0f);
        float radius = k < 8 ? 0.5f * reach : reach;
        float2 velocity = SolarBlurVelocityPixels(clamp((int2)round(origin + float2(cos(angle), sin(angle)) * radius), 0, limit), Settings);
        float length2 = dot(velocity, velocity);
        if (length2 > best) { best = length2; neighbor = velocity; }
    }
    if (best < 0.25f)
        return;

    float2 velocityX = SolarBlurVelocityPixels(pixel, Settings);
    float depthX = LinearEyeDepth(CenterRawDepth, _ZBufferParams);
    // 前後の判定の柔らかさ(距離の 2%)。
    float soft = max(depthX * 0.02f, 1.0e-4f);
    float weight = 1.0f;
    float3 sum = center.rgb;
    int count = max((int)Settings.z, 1);
    float jitter = InterleavedGradientNoise(UV * _ScreenSize.xy, 0);
    [loop]
    for (int i = 0; i < count; i++)
    {
        float t = (i + jitter) / count;
        // 周りで最も長い動きの線(向きの違う物を拾うので両側を交互に見る)と、自分の動きの線。
        SolarBlurAccumulate(origin, neighbor * ((i & 1) != 0 ? -t : t), limit, depthX, soft, Settings, sum, weight);
        if (dot(velocityX, velocityX) >= 0.25f)
            SolarBlurAccumulate(origin, velocityX * t, limit, depthX, soft, Settings, sum, weight);
    }
    Color = sum / weight;
}

#endif
