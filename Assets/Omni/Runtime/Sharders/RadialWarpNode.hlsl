// ShaderGraph の Custom Function ノードから呼ぶ Radial ワープです。
// ScaleSpace からの移植版。頂点を独自に動かす ShaderGraph 系を Radial 化するためのフック。
//
// ── ノード規約 ──
// Custom Function（File モード）で本ファイルを指定し、関数名は "RadialWarpToObject"。
// 入力パラメータ CamPos / S / Mode / NearClip / LinearR / ViewScale は、Blackboard に公開した
// 参照名 _RadialGlobal_CameraPos / _RadialGlobal_RadialScale / _RadialGlobal_Mode /
// _RadialGlobal_NearClip / _RadialGlobal_LinearRadius / _RadialGlobal_ViewScale を
// プロパティノードで繋ぐ。
//
// ── 挿入位置 ──
// Vertex ステージで Position ノード (Object) の後、Position ブロックの手前に挿す。
// RadialWarpToObject: world → object（既定の Object 空間 Position ブロックへ直挿し）
#ifndef SCALESPACE_RADIAL_WARP_NODE_INCLUDED
#define SCALESPACE_RADIAL_WARP_NODE_INCLUDED

#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

// ShadowCaster / Meta はカメラ相対ワープを適用してはいけないパス
#if defined(SHADERPASS) && (SHADERPASS == SHADERPASS_SHADOWCASTER || SHADERPASS == SHADERPASS_META)
    #define SCALESPACE_RADIAL_SKIP_WARP 1
#else
    #define SCALESPACE_RADIAL_SKIP_WARP 0
#endif

// ── 基本形: world → world ──
void RadialWarp_float(
    float3 PositionWS, float3 CamPos, float S, float Mode, float NearClip, float LinearR,
    float ViewScale, out float3 Out)
{
#if SCALESPACE_RADIAL_SKIP_WARP
    Out = PositionWS;
#else
    Out = RadialWarp(PositionWS, CamPos, S, Mode, NearClip, LinearR, ViewScale);
#endif
}

void RadialWarp_half(
    half3 PositionWS, half3 CamPos, half S, half Mode, half NearClip, half LinearR,
    half ViewScale, out half3 Out)
{
#if SCALESPACE_RADIAL_SKIP_WARP
    Out = PositionWS;
#else
    Out = (half3)RadialWarp((float3)PositionWS, (float3)CamPos, (float)S, (float)Mode,
        (float)NearClip, (float)LinearR, (float)ViewScale);
#endif
}

// ── 便利形: world → object（既定の Object 空間 Position ブロックへ直結可）──
void RadialWarpToObject_float(
    float3 PositionWS, float3 CamPos, float S, float Mode, float NearClip, float LinearR,
    float ViewScale, out float3 Out)
{
#if SCALESPACE_RADIAL_SKIP_WARP
    Out = TransformWorldToObject(PositionWS);
#else
    float3 warped = RadialWarp(PositionWS, CamPos, S, Mode, NearClip, LinearR, ViewScale);
    Out = TransformWorldToObject(warped);
#endif
}

void RadialWarpToObject_half(
    half3 PositionWS, half3 CamPos, half S, half Mode, half NearClip, half LinearR,
    half ViewScale, out half3 Out)
{
#if SCALESPACE_RADIAL_SKIP_WARP
    Out = (half3)TransformWorldToObject((float3)PositionWS);
#else
    float3 warped = RadialWarp((float3)PositionWS, (float3)CamPos, (float)S, (float)Mode,
        (float)NearClip, (float)LinearR, (float)ViewScale);
    Out = (half3)TransformWorldToObject(warped);
#endif
}

// ── 後方互換（旧名）──
void RadialWarpVertex_float(
    float3 worldPos, float3 camPos, float  S, float  mode, float  nearClip,
    float  linearR, float  viewScale, out float3 warpedPos)
{
    RadialWarp_float(worldPos, camPos, S, mode, nearClip, linearR, viewScale, warpedPos);
}

#endif // SCALESPACE_RADIAL_WARP_NODE_INCLUDED
