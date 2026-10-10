// Asteria のシェーダーが共有する global の値（カメラごと・フレームごとに C# の AsteriaShading が書く）。
// BRG は材質を一度しか写さないので、変わる値は材質ではなく global にします。
#ifndef ASTERIA_COMMON_INCLUDED
#define ASTERIA_COMMON_INCLUDED

// xyz = カメラの位置 − 惑星の中心（天体座標、m）、w = 1 なら有効
float4 _AsteriaCameraPlanet;
// xyz = 主星へ向かう単位方向（天体座標）、w = 放射照度の倍率（照明の単位: 大気の外の主星 198.86 W/m² = 1）
float4 _AsteriaSunDirection;
// rgb = 主星の光の色（5,013 K の黒体を最大成分 1 に正規化）、a = 露出の倍率
float4 _AsteriaSunColor;
// x = 時刻（秒、灯りのゆらぎ）、y = 夜の灯りの強さ、z = 夜の星明かり（照明の単位。0.002 lx 相当）、w = 未使用
float4 _AsteriaParams;
// x = 都市の目覚め（0..1）。0 なら灯りは稼働する地区（区の約 25%）だけ、1 なら灯りの消えた地区も AsteriaAwakeLevel の強さで点く。
// 物語の後の探検は 1（脚本 D2 の灯りの波で街が目覚めたあと）、物語の中で D2 より前は 0（M5 の物語が書き換える）。
float4 _AsteriaCityAwake;
// 目覚めたあと、もとは消えていた地区の灯りの強さ（稼働する地区に対する割合）。1 にすると夜側の陸が一枚の明るい板になり、
// 地区の濃淡（夜側の光の塊）が消えました。
static const float AsteriaAwakeLevel = 0.3;

// 区・地区の灯りの稼働（0..1）を、都市の目覚めで寄せた値。
float AsteriaAwakeActivity(float activity)
{
    return lerp(activity, 1.0, AsteriaAwakeLevel * saturate(_AsteriaCityAwake.x));
}
// 惑星の半径（m）
float _AsteriaPlanetRadius;
// x = カメラの高さ（惑星の中心からの距離 − 半径、m。倍精度で求めた値）、yzw = 未使用
float4 _AsteriaCameraAltitude;

// 天体ごとの、カメラの位置 − 天体の中心（天体座標、m）。0 = 惑星、1.. = 衛星（寸法表の moons の順）。w = 1 なら有効
#define ASTERIA_MAX_BODIES 3
float4 _AsteriaCameraBodies[ASTERIA_MAX_BODIES];

// 画素の惑星座標（天体座標、m）。カメラ相対の Logical 差分に、倍精度で求めたカメラの惑星座標を足します。
float3 AsteriaPlanetPosition(float3 positionOS)
{
    return _AsteriaCameraPlanet.xyz + OmniRadialObjectToLogicalCameraRelative(positionOS);
}

// 画素の天体 body の中心からの位置（m）。衛星の近くでも精度を保つため、天体ごとのカメラとの差を使います。
float3 AsteriaBodyPosition(float3 positionOS, int body)
{
    return _AsteriaCameraBodies[body].xyz + OmniRadialObjectToLogicalCameraRelative(positionOS);
}

// 画素の惑星の基準半径からの高さ（m）。relative は画素のカメラ相対の位置。
// length(惑星座標) − 半径 を float で求めると 0.5 m 刻みになるので、カメラの高さ（倍精度）に、カメラからの高さの差
// |E + r| − |E| = (2 E·r + r·r) / (|E + r| + |E|) を足します（近くでは r が小さく、差の誤差も小さい）。
float AsteriaPlanetAltitude(float3 relative)
{
    float3 e = _AsteriaCameraPlanet.xyz;
    float rise = (2.0 * dot(e, relative) + dot(relative, relative)) / max(length(e + relative) + length(e), 1.0);
    return _AsteriaCameraAltitude.x + rise;
}

#endif
