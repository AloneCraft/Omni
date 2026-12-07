// 機械の表面の手続きの細部（画像を使わない）。鋲（格子の半球）と目地（格子の溝）の高さ場の勾配で法線を揺らし、パネルごとの色むらを足す。
// UV は面の上の長さ（m）、footprint は 1 画素の長さ（m）。画素より細かい模様は振幅を 0 へ落とす（遠くで平均になり、ちらつかない）。
// 使う側は AsteriaStructurePass.hlsl の ASTERIA_PASS_FORWARD の中。法線の揺らし方は、接線（UV0.x の向き）と符号（UV0.y への向き）から作る。
#ifndef ASTERIA_MECHANICAL_DETAIL_INCLUDED
#define ASTERIA_MECHANICAL_DETAIL_INCLUDED

struct AsteriaMechanicalSample
{
    float2 slope;   // 高さ場の勾配（m/m）。x は UV0.x（接線）、y は UV0.y（符号つきの従線）の向き
    float tone;     // パネルごとの色むら（0.94〜1.06）
    float groove;   // 目地の陰（0 = なし、1 = 溝の真ん中）
};

// 鋲: 格子 12 m、半径 1.6 m、高さ 0.6 m の半球。目地: 格子 60 m、幅 0.5 m、深さ 0.25 m の溝。
AsteriaMechanicalSample AsteriaMechanicalSurface(float2 uv, float footprint)
{
    AsteriaMechanicalSample s;

    const float rivetPitch = 12.0;
    const float rivetRadius = 1.6;
    const float rivetHeight = 0.6;
    float2 p = uv / rivetPitch;
    float2 cell = floor(p + 0.5);
    float2 offset = (p - cell) * rivetPitch;
    float r2 = dot(offset, offset) / (rivetRadius * rivetRadius);
    float rivetFade = 1.0 - smoothstep(rivetPitch * 0.25, rivetPitch * 0.5, footprint);
    float dome = sqrt(max(1.0 - r2, 0.001));
    float2 rivetSlope = r2 < 1.0 ? -rivetHeight * offset / (rivetRadius * rivetRadius * dome) : float2(0.0, 0.0);
    rivetSlope *= rivetFade;

    const float groovePitch = 60.0;
    const float grooveWidth = 0.5;
    const float grooveDepth = 0.25;
    float2 q = uv / groovePitch;
    float2 nearest = floor(q + 0.5);
    float2 distance = (q - nearest) * groovePitch;
    float2 a = abs(distance);
    float grooveFade = 1.0 - smoothstep(grooveWidth, grooveWidth * 4.0, footprint);
    float2 t = saturate(a / grooveWidth);
    // 溝の断面 h = −depth · (1 − smoothstep(t))。勾配は depth · 6t(1−t) / w を、溝の中心からの向きに。
    float2 grooveSlope = a < grooveWidth ? grooveDepth * 6.0 * t * (1.0 - t) / grooveWidth * sign(distance) : float2(0.0, 0.0);
    grooveSlope *= grooveFade;

    s.slope = rivetSlope + grooveSlope;

    // パネル（60 m の格子）ごとの色むら（整数の格子の番号から決まる。格子の番号は float の精度を超えない範囲）
    float2 panel = floor(q);
    float hash = frac(sin(dot(panel, float2(127.1, 311.7))) * 43758.5453);
    s.tone = 0.94 + 0.12 * hash;
    s.groove = saturate(1.0 - a.x / grooveWidth) * grooveFade + saturate(1.0 - a.y / grooveWidth) * grooveFade;
    s.groove = saturate(s.groove);
    return s;
}

#endif
