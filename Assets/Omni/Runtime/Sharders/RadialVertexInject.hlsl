// 手書き .shader 経路の入口です。OmniShaderPatcher が生成物の各パスへ
// この 1 行を挿し込みます。乗っ取りの実装本体は RadialVertexHooks.hlsl にあり、
// ShaderGraph 経路（RadialWarpNode.hlsl）と共有しています。
//
// ── include 位置（厳守）──────────────────────────────────────────────
// 必ず **パイプラインの Core.hlsl を include した後**（＝ Xxx"Input".hlsl の後）、
// かつ **頂点関数を定義するパスファイルの前**（＝ Xxx"ForwardPass".hlsl の前）に置くこと。
//
// Core.hlsl より前に置くと、乗っ取りマクロが SpaceTransforms.hlsl 内の
// 「関数定義そのもの」（例: float4 TransformWorldToHClip(float3 positionWS)）を
// 書き換えてしまい構文エラーになります。これは旧 RadialInject.hlsl 直挿し方式が
// 実際に踏んでいた事故で、生成物が軒並みマゼンタ（FallbackError）になっていました。
//
// ── ShadowCaster / Meta には効かせないこと ──────────────────────────
// これらは「カメラからの距離」という概念が成立しないパスです。二段構えで守ります。
//   1. 生成側（OmniShaderPatcher）が ShaderLab の LightMode タグを見て include しない。
//      手書きシェーダーはこちらだけで決着します。
//   2. 下の SHADERPASS 自己スキップ。手書き URP シェーダーは SHADERPASS を定義しないので
//      通常は不発ですが、ShaderGraph 書き出しの ShaderLab では定義されるため効きます。
#ifndef OMNI_RADIAL_VERTEX_INJECT_INCLUDED
#define OMNI_RADIAL_VERTEX_INJECT_INCLUDED

// ── 位置アサーション ────────────────────────────────────────────────
// OmniShaderPatcher は注入と同時に OMNI_RADIAL_EXPECT_ACTIVE を定義します。
// 「注入したのにガードが立っていない」＝ include 位置を外したということなので、
// ここで即コンパイルエラーにします。
//
// これが無いと、位置を外したとき下の #ifdef が false になって
// 「コンパイルは通るがワープが黙って効かない」という最悪の故障モードになります。
// 実際に生成済み 26 本中 12 本がこの状態でした。エラーにしておけば
// OmniShaderErrorChecker（ShaderUtil.ShaderHasError）で機械的に検出できます。
//
// 誤爆しない根拠: パッチャは「無条件 include のみを辿った閉包」がガードを定義する
// 位置にしか注入しません。条件付き include 経由でしかガードが立たない経路は
// そもそも注入対象から外れるため、variant によってここが立ったり立たなかったり
// することはありません。
#if defined(OMNI_RADIAL_EXPECT_ACTIVE) && !defined(UNIVERSAL_PIPELINE_CORE_INCLUDED)
    #error "RadialVertexInject.hlsl was included before the pipeline Core.hlsl (or into a non-URP pass). The radial warp would be silently disabled. Fix the injection point in OmniShaderPatcher."
#endif

// _RadialGlobal_* と SCALESPACE_RADIAL_WARP_WORLD マクロを取り込みます。
// （SCALESPACE_RADIAL_REDIRECT_CLIP は定義しません。リダイレクトは共有フックが行います）
#include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

// ワープのパラメータの取り出し方。手書き経路は CBUFFER 外の plain global から取ります。
#define OMNI_RADIAL_WARP_WORLD(worldPos) SCALESPACE_RADIAL_WARP_WORLD(worldPos)
#define OMNI_RADIAL_WARP_OBJECT(positionOS) ScaleSpaceRadialObjectToWarpedWorld(positionOS)

// ShaderGraph 生成コードでのみ SHADERPASS が定義されます。手書き URP シェーダーでは
// 未定義なのでこの条件は常に false になり、生成側の LightMode 判定だけが効きます。
// （C プリプロセッサでは未定義識別子は 0 として評価されるため、
//   defined(SHADERPASS) が 0 の時点で式全体が 0 になります）
#if defined(SHADERPASS) && (SHADERPASS == SHADERPASS_SHADOWCASTER || SHADERPASS == SHADERPASS_META)
    #define OMNI_RADIAL_HOOKS_DISABLED
#endif

// 乗っ取りの実装本体。ShaderGraph 経路と共有しています。
// 他の SRP へ広げるときは RadialVertexHooks.hlsl 側へ #elif ブロックを足し、
// C# 側の RadialPipelineProfile にも記述子を 1 つ足してください。
#define OMNI_RADIAL_HANDWRITTEN_PATH 1
#include "Assets/Omni/Runtime/Sharders/RadialVertexHooks.hlsl"
#undef OMNI_RADIAL_HANDWRITTEN_PATH

#endif // OMNI_RADIAL_VERTEX_INJECT_INCLUDED
