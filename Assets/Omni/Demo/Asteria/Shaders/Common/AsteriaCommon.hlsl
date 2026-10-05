// Asteria のシェーダーが共有する global の値（カメラごと・フレームごとに C# の AsteriaShading が書く）。
// BRG は材質を一度しか写さないので、変わる値は材質ではなく global にします。
#ifndef ASTERIA_COMMON_INCLUDED
#define ASTERIA_COMMON_INCLUDED

// xyz = カメラの位置 − 惑星の中心（天体座標、m）、w = 1 なら有効
float4 _AsteriaCameraPlanet;
// xyz = 主星へ向かう単位方向（天体座標）、w = 放射照度の倍率（地球の日射 = 1）
float4 _AsteriaSunDirection;
// rgb = 主星の光の色（5,013 K の黒体を最大成分 1 に正規化）、a = 露出の倍率
float4 _AsteriaSunColor;
// x = 時刻（秒、灯りのゆらぎ）、y = 夜の灯りの強さ、z = 環境光の強さ、w = 未使用
float4 _AsteriaParams;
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

// 地表の近くの面が主星の直射の外で受ける光（反射率を掛ける前の放射照度）。n は面の法線、up は天体の中心から外向き、l は主星の向き（天体座標）。
// 空の光は上向きの面ほど、地面の照り返し（平均の反射率 0.25 の砂と舗装）は下向きの面ほど受けます（半球の近似）。
// atmosphere は空の光と照り返しの倍率（惑星 1、大気の無い衛星 0）。
// 定数の環境光 _AsteriaParams.z だけだと、日の当たらない壁が直射の面の 1/25 になり、大気の色が乗って紺の板に見えました。
float3 AsteriaGroundAmbient(float3 n, float3 up, float3 l, float atmosphere)
{
    float geo = dot(up, l);
    float nu = dot(n, up);
    float3 sun = _AsteriaSunColor.rgb * _AsteriaSunDirection.w;
    float3 sky = sun * float3(0.15, 0.17, 0.20) * saturate(geo + 0.1) * (0.5 + 0.5 * nu);
    float3 bounce = sun * 0.25 * saturate(geo) * (0.5 - 0.5 * nu);
    return (sky + bounce) * atmosphere + _AsteriaParams.z;
}

#endif
