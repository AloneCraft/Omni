// Shader Graph の見本: 全画面の Shader Graph（Fullscreen）で深度を書く（Custom Function ノード「OmniGraphDepthMarch」、File モード）。
// 画面の画素ごとに、カメラから世界空間の光線を出し、距離関数（球とトーラス）を光線追跡します。当たった所の色と、
// カメラからの目の深度（Eye Depth、カメラの前方向に沿った距離）を出します。Graph の Fullscreen の設定で Depth Write を有効にし、
// 出力の Eye Depth のブロックへ繋ぐと、光線追跡で描いた形が普通のメッシュと深度で正しく前後します（交差する所が見える）。
// 当たらない画素はアルファ 0、深度は「遠方」の印（1e30 m）にします。深度へ直すと far の外になって far に丸められ、
// 深度の比較 LEqual で既に描かれた物体の深度を上書きしません。
// Radial（対数）では、Omni の変換器が、ここで出す物理の深度を深度バッファと同じ写像後の深度へ直します
// （OmniShaderGraphInjector が深度のブロックの手前に RadialFullscreenDepth を挟む）。写像はカメラから見た向きを変えないので、
// 光線追跡は物理の位置のままで、画面の位置は写像後のメッシュと一致します。
// 入力:
//   ScreenUV: 画面の UV（Screen Position ノード、Default）。CameraPositionWS: カメラの位置（Camera ノード、Position）。
//   CameraForwardWS: カメラの前方向（Camera ノード、Direction）。Time: 秒（Time ノード）。
//   Sphere: xyz = 球の中心（世界空間）、w = 半径。Torus: xyz = トーラスの中心、w = 大きい半径（細い半径は w × 0.22）。
//   Look: x = 回転の速さ（rad/s）、y = 歩数、z = 光線を歩く最大の距離（m）、w = 未使用。
#ifndef OMNI_GRAPH_DEPTH_MARCH_INCLUDED
#define OMNI_GRAPH_DEPTH_MARCH_INCLUDED

float OmniGraphSphereDistance(float3 p, float4 sphere)
{
    return length(p - sphere.xyz) - sphere.w;
}

float OmniGraphTorusDistance(float3 p, float4 torus, float angle)
{
    float3 q = p - torus.xyz;
    // トーラスをゆっくり傾けて回します（X 軸のまわり）。
    float s = sin(angle), c = cos(angle);
    q = float3(q.x, c * q.y - s * q.z, s * q.y + c * q.z);
    float2 t = float2(length(q.xz) - torus.w, q.y);
    return length(t) - torus.w * 0.22;
}

float OmniGraphDepthMarchScene(float3 p, float4 sphere, float4 torus, float angle)
{
    return min(OmniGraphSphereDistance(p, sphere), OmniGraphTorusDistance(p, torus, angle));
}

float3 OmniGraphDepthMarchNormal(float3 p, float4 sphere, float4 torus, float angle)
{
    const float e = 1e-3;
    float d = OmniGraphDepthMarchScene(p, sphere, torus, angle);
    return normalize(float3(
        OmniGraphDepthMarchScene(p + float3(e, 0, 0), sphere, torus, angle) - d,
        OmniGraphDepthMarchScene(p + float3(0, e, 0), sphere, torus, angle) - d,
        OmniGraphDepthMarchScene(p + float3(0, 0, e), sphere, torus, angle) - d));
}

void OmniGraphDepthMarch_float(
    float2 ScreenUV, float3 CameraPositionWS, float3 CameraForwardWS, float Time,
    float4 Sphere, float4 Torus, float4 Look,
    out float3 Color, out float Alpha, out float EyeDepth)
{
    Color = 0;
    Alpha = 0;
    EyeDepth = 1.0e30;
    // 画面の UV から世界空間の光線（far の面の点の方向）。
    float3 farPoint = ComputeWorldSpacePosition(ScreenUV, UNITY_RAW_FAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
    float3 direction = normalize(farPoint - CameraPositionWS);
    float angle = Time * Look.x;
    int steps = clamp((int)Look.y, 8, 256);
    float t = 0;
    float limit = max(Look.z, 1.0);
    [loop] for (int i = 0; i < steps; i++)
    {
        float3 p = CameraPositionWS + direction * t;
        float d = OmniGraphDepthMarchScene(p, Sphere, Torus, angle);
        if (d < 1e-3 * max(t, 1.0))
        {
            float3 n = OmniGraphDepthMarchNormal(p, Sphere, Torus, angle);
            float3 light = normalize(float3(0.4, 0.8, -0.45));
            float diffuse = saturate(dot(n, light));
            float rim = pow(1.0 - saturate(dot(n, -direction)), 3.0);
            // 球は橙、トーラスは青緑（どちらに当たったかで色を変える）。
            bool sphereHit = OmniGraphSphereDistance(p, Sphere) <= OmniGraphTorusDistance(p, Torus, angle);
            float3 albedo = sphereHit ? float3(1.0, 0.55, 0.2) : float3(0.2, 0.8, 0.85);
            Color = albedo * (0.12 + 0.88 * diffuse) + rim * 0.35;
            Alpha = 1;
            // 目の深度 = カメラの前方向に沿った距離（Fullscreen の Eye Depth のブロックの値）。
            EyeDepth = max(dot(p - CameraPositionWS, normalize(CameraForwardWS)), 1e-4);
            return;
        }
        t += d;
        if (t > limit) break;
    }
}

#endif
