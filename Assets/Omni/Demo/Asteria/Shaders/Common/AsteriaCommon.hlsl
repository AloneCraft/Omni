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

#endif
