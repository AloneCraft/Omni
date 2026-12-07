// Shader Graph の見本: 環状の惑星状星雲（Custom Function ノード「OmniGraphNebula」、File モード）。
// CosmicScale の手書きの手続き生成の体積（Demo/CosmicScale/Shaders/Common/CosmicVolumeShading.hlsl の CosmicRingNebula と体積の積分）と同じ形を、
// （CosmicScale のデモの環状星雲は写真から作った板 CosmicGuidedCards で描きますが、見本の Scene の手書きの列はこの手続き生成の体積で描きます）
// CosmicScale の global を使わず Material のプロパティだけで動くように写したものです（模様のノイズは、手書き版の3次元テクスチャの
// 代わりに同じ種類の勾配ノイズを計算で求めるので、模様の細部は手書き版と一致しません）。
// ・物体は単位直径の球（半径 0.5、q = 位置 × 2 で単位半径）の境界の殻です。カメラからの光線が殻の中を通る区間を等間隔に歩き、
//   放射を前から後ろへ足します（乗算済みアルファ、Blending Mode = Premultiply）。
// 深度の制限（手書き版と同じ）: 深度は殻の面（このメッシュ）の深度です。殻の中にある物体とは正しく前後しません。
// 入力:
//   PositionOS: 物体空間の位置（Position ノード、Object）。CameraOS: 物体空間のカメラの位置（Camera → Transform World→Object）。
//   ScreenUV: 画面の UV（歩く始点を画素ごとにずらして縞を消す）。Time: 秒。
//   Color0: rgb = 外側の色（Hα の赤）、w = 明るさ。Color1: rgb = 内側の色（[O III] の青緑）、w = 密度。
//   Ring: x = 環の半径（単位半径）、y = 環の幅、z = 環の厚さ、w = 時間の倍率。
//   Look: x = 彗星状の小塊の強さ、y = 乱数の種、z = 歩数、w = 未使用。
#ifndef OMNI_GRAPH_NEBULA_INCLUDED
#define OMNI_GRAPH_NEBULA_INCLUDED

#include "OmniGraphCommon.hlsl"

float3 OmniGraphRingNebula(float3 q, float t, float fp, float4 color0, float4 color1, float4 ring, float knotsStrength, float seed)
{
    float rho = length(q.xz);
    float shell = exp(-pow((rho - ring.x) / max(ring.y, 1e-3), 2.0)) * exp(-pow(q.y / (ring.z + 0.2 * rho), 2.0));
    float n = OmniGraphFbm(q * 5.0 + float3(0, t * 0.01, seed), 5, fp * 5.0, 2.1, 0.55);
    // 彗星状の小塊: 半径方向に伸びた筋。
    float knots = pow(saturate(OmniGraphNoise(float3(atan2(q.z, q.x) * 18.0, rho * 4.0, q.y * 3.0 + seed)) * 0.5 + 0.5), 6.0) * knotsStrength;
    float density = shell * (0.55 + 0.7 * (0.5 + 0.5 * n)) + knots * smoothstep(0.3, 0.9, rho) * smoothstep(1.0, 0.8, rho);
    float inner = exp(-pow(rho / max(ring.x * 0.8, 0.05), 2.0)) * exp(-pow(q.y / 0.4, 2.0));
    float3 color = lerp(color1.rgb, color0.rgb, smoothstep(ring.x - 0.15, ring.x + 0.2, rho));
    float3 emission = color * density + color1.rgb * inner * 0.35;
    // 中心の白色矮星。
    emission += float3(0.8, 0.9, 1.0) * exp(-dot(q, q) / 0.0004) * 4.0;
    return emission;
}

void OmniGraphNebula_float(
    float3 PositionOS, float3 CameraOS, float2 ScreenUV, float Time,
    float4 Color0, float4 Color1, float4 Ring, float4 Look,
    out float3 Color, out float Alpha)
{
    Color = 0;
    Alpha = 0;
    float3 origin = CameraOS;
    float3 direction = normalize(PositionOS - CameraOS);
    float2 hit = OmniGraphRaySphere(origin, direction, 0.5);
    float enter = max(hit.x, 0.0), exit = max(hit.y, enter);
    float length01 = exit - enter;
    if (length01 <= 0) return;
    float3 dx = ddx(direction), dy = ddy(direction);
    float pixelAngle = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-6);
    float t = Time * Ring.w;
    int steps = clamp((int)Look.z, 8, 256);
    float dt = length01 / steps;
    // 画素ごとに始点をずらして段差の縞を消します（インターリーブド勾配ノイズ、画面の画素の座標から求める）。
    float2 pixel = floor(ScreenUV * _ScaledScreenParams.xy);
    float jitter = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    float3 color = 0;
    [loop] for (int i = 0; i < steps; i++)
    {
        float s = enter + (i + jitter) * dt;
        float3 q = (origin + direction * s) * 2.0;
        if (dot(q, q) > 1.0) continue;
        float footprint = pixelAngle * max(s, 1e-4) * 2.0;
        color += OmniGraphRingNebula(q, t, footprint, Color0, Color1, Ring, Look.x, Look.y) * Color1.w * dt * 2.0;
    }
    Color = color * Color0.w;
    // 環状星雲は光学的に薄い放射だけなので、後ろの景色を暗くしません（アルファ 0 の加算と同じ）。
    Alpha = 0;
}

#endif
