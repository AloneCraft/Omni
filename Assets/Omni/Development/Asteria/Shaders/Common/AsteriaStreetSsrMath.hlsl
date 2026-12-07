// 夜の通りの床の画面空間の反射（AsteriaStreetSsr.shader。DevelopmentDocs/Plans/AsteriaNightStreet.md「E2 の結果」）の、画面や深度に依らない式。
// 描画の Shader と、GPU で式を確かめる試験（Tests/EditMode/Asteria/AsteriaStreetSsrContract.compute）が同じ関数を呼ぶ（Shader の式を C# へ写した値ではなく、実際に描画が使う式を検証するため）。
#ifndef ASTERIA_STREET_SSR_MATH_INCLUDED
#define ASTERIA_STREET_SSR_MATH_INCLUDED

#include "Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl"

// 自己中心の Radial（目の差分 _OmniRadialCamera_EyeRelative が 0、state.z = 0）で、物理のカメラ相対の位置 physical を写像後のカメラ相対の位置へ写す。
// OmniRadialScreenToMappedCameraRelative と同じ値（目の写像は 0、目の差分との指数の加算は何も足さない）で、光線の 1 段ごとに目の写像と指数の加算を求めない近道。
// curve = _OmniRadialCamera_Curve。自己中心でないときは使わない（AsteriaStreetSsr は自己中心のときだけ光線の結果を使う）。試験 AsteriaStreetSsrTests が OmniRadialScreenToMappedCameraRelative と一致することを確かめる。
float3 AsteriaStreetSsrMappedEgocentric(float3 physical, float4 curve)
{
    return RadialMapRelativeExponent(physical, 0.0, curve.x, curve.y, curve.z, curve.w);
}

// 反射の光線を画面上の等間隔（線形の媒介変数 s = 0（始点）..1（終点））で進むとき、s に対する光線の長さ方向の位置 t（m）。
// 透視投影では画面上の線形の動きと 3 次元の線形の動きは一致せず、視点からの奥行き w の逆数 1/w が s の一次式になる（始点・終点の奥行き w0・w1 は物理、m、正）。
// rayLength = 光線の長さ（m）。奥行きがほぼ変わらない光線（画像の平面と平行）は t = s × rayLength。
float AsteriaStreetSsrRayT(float w0, float w1, float rayLength, float s)
{
    float dw = w1 - w0;
    if (abs(dw) < 1e-4)
    {
        return s * rayLength;
    }
    float invW = lerp(rcp(w0), rcp(w1), s);
    return saturate((rcp(invW) - w0) / dw) * rayLength;
}

#endif
