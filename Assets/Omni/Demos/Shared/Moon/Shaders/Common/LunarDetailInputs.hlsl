// 月の共通のシェーダー(LunarTerrainVG)の、メッシュより細かい凹凸の法線(足元の細部)。
// 形(CPU の PlanetAmplifiedHeightProvider)と同じ関数の、メッシュの間隔では表せない octave を、画素ごとの法線へ足す(陰影だけ。位置と深度は変えない)。
// 値は、月の差し込み(Moon デモの MoonStreamingSetup)が Cell ごとの MaterialPropertyBlock に書く(MoonCellProperties と _MoonDetailParams)。
// 書かれていなければ _MoonDetailParams.x = 0 で、関数の入口ですぐに抜ける(EarthToMoon は使わない。分かれ道は画面の全画素で同じ向きなので費用はほぼ無い)。
// 2026-11-19 に Moon デモの MoonTerrainPass.hlsl と MoonPom.hlsl から分けた(POM は使わない: 利用者の判断、比較の B)。
// 使う側は Core.hlsl → RadialInject.hlsl の後、_PlanetCellUp を宣言してから読む。
#ifndef LUNAR_DETAIL_INPUTS_INCLUDED
#define LUNAR_DETAIL_INPUTS_INCLUDED

// _PlanetCellQuad.x = この Cell の quad の弧長(VG が書く。メッシュの帯域制限の間隔)。
float4 _PlanetCellQuad;
// 形の 2 層の、Cell の原点の格子(MoonCellProperties が書く。並びは PlanetGradientNoise.hlsl)。
float4 _PlanetNoise0A, _PlanetNoise0B, _PlanetNoise0C, _PlanetNoise0D;
float4 _PlanetNoise1A, _PlanetNoise1B, _PlanetNoise1C, _PlanetNoise1D;
// x = 有効(0/1)、y = 頂点の法線が弱めた勾配も補う(0/1)、z = noise の球の半径(m)、w = 評価する octave の重みの下限。
float4 _MoonDetailParams;

#include "Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/PlanetGradientNoise.hlsl"

// 論理空間(world 軸)の方向を物体空間へ。惑星全体で共通の基底の逆(Cell ごとの回転は無い)。
float3 LunarLogicalToObjectDirection(float3 directionWS)
{
    if (OmniRadialUsesLogicalTransform() && !OmniRadialUsesSharedUnityTransform())
        return normalize(OmniRadialInverseDirection(OmniRadialBasis(), directionWS));
    return normalize(TransformWorldToObjectDir(directionWS, false));
}

// 画素が地面に落ちる長さ(m)。浅い視線では視線の方向に 1/cos 倍に伸びるので、長い方の軸にする(20 倍で頭打ち)。距離から決め、画面微分は使わない。
float LunarPixelFootprint(float3 positionOS)
{
    precise float3 relative = OmniRadialObjectToLogicalCameraRelative(positionOS);
    if (!OmniRadialUsesAnyTransform())
        relative -= _WorldSpaceCameraPos;
    float eyeDistance = length(relative);
    float pixelAngle = 2.0 / max(abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y, 1.0);
    float3 toEye = LunarLogicalToObjectDirection(OmniRadialObjectToLogicalViewDirection(positionOS));
    float3 sphereUp = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + positionOS);
    float stretch = 1.0 / max(abs(dot(toEye, sphereUp)), 0.05);
    return max(eyeDistance * pixelAngle * stretch, 1.0e-6);
}

// メッシュが表せない短い波長の凹凸の、地面に沿った勾配(物体空間)。足す octave は Cell の quad で決まり、画素の大きさの 2〜4 倍の波長で消す。
bool LunarDetailActive() { return _MoonDetailParams.x > 0.5; }
float3 LunarDetailGradient(float3 positionOS, float3 normalOS)
{
    float detailHeight = 0.0;
    float3 gradient = 0.0;
    float pixelMeters = LunarPixelFootprint(positionOS);
    float3 local = PlanetNoiseLocalMeters(positionOS, _PlanetCellUp.xyz, _PlanetCellUp.w, _MoonDetailParams.z);
    PlanetNoiseAccumulate(_PlanetNoise0A, _PlanetNoise0B, _PlanetNoise0C, _PlanetNoise0D, local, _PlanetCellQuad.x, pixelMeters, _MoonDetailParams.y, _MoonDetailParams.w, 0.0, detailHeight, gradient);
    PlanetNoiseAccumulate(_PlanetNoise1A, _PlanetNoise1B, _PlanetNoise1C, _PlanetNoise1D, local, _PlanetCellQuad.x, pixelMeters, _MoonDetailParams.y, _MoonDetailParams.w, 0.0, detailHeight, gradient);
    return gradient - normalOS * dot(gradient, normalOS);
}

#endif
