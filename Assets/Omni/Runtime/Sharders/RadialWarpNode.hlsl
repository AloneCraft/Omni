// ShaderGraph Custom Function Node 用の RadialWarp ラッパーです。
//
// 使い方（手動、v1 ワークフロー）:
//   1. ShaderGraph の Blackboard に _RadialGlobal_* プロパティを手動追加
//      （Converter で JSON 注入済みの場合はスキップ可）
//   2. Vertex ステージに Custom Function Node を追加し、Source にこのファイルを指定
//   3. 頂点を TransformObjectToWorld した worldPos を入力に接続
//   4. 出力 warpedPos を以降の頂点処理（TransformWorldToHClip など）に接続
//
// 注意:
//   - このファイルは Assets/ 以下に配置し、ShaderGraph の Custom Function Node から
//     "File" 参照で読み込んでください。
//   - ShaderGraph は関数オーバーロード末尾の型サフィックス (_float) で
//     入出力の型を検出します。

#ifndef SCALESPACE_RADIAL_WARP_NODE_INCLUDED
#define SCALESPACE_RADIAL_WARP_NODE_INCLUDED

#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

// ShaderGraph 頂点ステージ用: worldPos → warpedPos
void RadialWarpVertex_float(
    float3 worldPos,
    float3 camPos,
    float  S,
    float  mode,
    float  nearClip,
    float  linearR,
    float  viewScale,
    out float3 warpedPos)
{
    warpedPos = RadialWarp(worldPos, camPos, S, mode, nearClip, linearR, viewScale);
}

#endif // SCALESPACE_RADIAL_WARP_NODE_INCLUDED
