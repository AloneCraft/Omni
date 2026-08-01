// SRP 標準シェーダーの頂点パイプラインを乗っ取り、Radial（対数距離）ワープを適用するヘッダです。
// OmniShaderGenerator が生成するラッパーシェーダーから include されます。
//
// ── include 位置（厳守）──────────────────────────────────────────────
// 必ず **パイプラインの Core.hlsl を include した後**（＝ Xxx"Input".hlsl の後）、
// かつ **頂点関数を定義するパスファイルの前**（＝ Xxx"ForwardPass".hlsl の前）に置くこと。
//
// Core.hlsl より前に置くと、下で定義するマクロが SpaceTransforms.hlsl 内の
// 「関数定義そのもの」（例: float4 TransformWorldToHClip(float3 positionWS)）を
// 書き換えてしまい構文エラーになります。これは旧 RadialInject.hlsl 直挿し方式が
// 実際に踏んでいた事故で、生成物が軒並みマゼンタ（FallbackError）になっていました。
//
// ── ShadowCaster / Meta パスには include しないこと ──────────────────
// これらは「カメラからの距離」という概念が成立しないパスです。
// 生成側（OmniShaderGenerator）が LightMode タグを見て、これらのパスには
// この include を挿入しません。ここで SHADERPASS マクロによる自己判定を行わないのは、
// URP の手書きシェーダーが SHADERPASS を定義しないため（ShaderGraph 生成物専用）です。
#ifndef OMNI_RADIAL_VERTEX_INJECT_INCLUDED
#define OMNI_RADIAL_VERTEX_INJECT_INCLUDED

// _RadialGlobal_* と SCALESPACE_RADIAL_WARP_WORLD マクロを取り込みます。
// （SCALESPACE_RADIAL_REDIRECT_CLIP は定義しません。リダイレクトは下で自前に行います）
#include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

// ── URP ブランチ ────────────────────────────────────────────────────
// 他の SRP へ広げるときは、同じ形の #elif ブロックをここへ並べて足します
// （HDRP は既定でカメラ相対レンダリングのため、RadialWarp の前提から組み替えが要ります）。
#ifdef UNIVERSAL_PIPELINE_CORE_INCLUDED

// ここではまだ下のマクロが未定義なので、各ヘルパは URP 本来の関数を呼びます。
// マクロ定義を必ずヘルパ定義の「後」に置くこと（順序が逆だと自己再帰的な展開になります）。

/// オブジェクト空間 → ワープ後クリップ空間。DepthOnly / DepthNormals 系が使う
/// TransformObjectToHClip の置き換え先です。
float4 OmniWarpObjectToHClip(float3 positionOS)
{
    return TransformWorldToHClip(SCALESPACE_RADIAL_WARP_WORLD(TransformObjectToWorld(positionOS)));
}

/// ワールド空間 → ワープ後クリップ空間。TransformWorldToHClip を直接書いている
/// パス向けの置き換え先です。
float4 OmniWarpWorldToHClip(float3 positionWS)
{
    return TransformWorldToHClip(SCALESPACE_RADIAL_WARP_WORLD(positionWS));
}

/// URP の GetVertexPositionInputs の置き換え先です。
///
/// positionWS だけワープ「前」の実座標を返すのが要点です。この戻り値ひとつが
/// フラグメント側の反射プローブのボックス投影・追加ライトの距離減衰・
/// Forward+ の z スライス選択・シャドウ座標の *すべて* に使われるためで、
/// ここをワープ後にすると、それらが軒並み「実際には存在しない位置」で評価されます。
///
/// ラスタライズと深度に効く positionCS / positionVS だけをワープ後にすることで、
/// 「見た目の奥行きは圧縮されるが、ライティングは実空間どおり」を両立させます。
/// これは手書きの RadialGlobalLit.shader で個別に入れていた修正を、
/// SRP 標準シェーダー全体へ一括で効かせるものです。
///
/// なお viewDirectionWS はワープ前後で同じ値になります（ワープはカメラからの
/// レイ上で距離だけを動かし、方向を変えないため）。
VertexPositionInputs OmniGetVertexPositionInputs(float3 positionOS)
{
    VertexPositionInputs o;

    float3 realWS = TransformObjectToWorld(positionOS);
    float3 drawWS = SCALESPACE_RADIAL_WARP_WORLD(realWS);

    o.positionWS = realWS;                        // ライティング用（実座標）
    o.positionVS = TransformWorldToView(drawWS);  // フォグ等の奥行き（ワープ後）
    o.positionCS = TransformWorldToHClip(drawWS); // ラスタライズ・深度（ワープ後）

    float4 ndc = o.positionCS * 0.5f;
    o.positionNDC.xy = float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
    o.positionNDC.zw = o.positionCS.zw;

    return o;
}

// ── リダイレクト本体 ────────────────────────────────────────────────
// これ以降にテキストとして現れる呼び出しが、上のヘルパへ差し替わります。
// この include より後に読まれるパスファイル（*ForwardPass.hlsl 等）が対象です。
#define GetVertexPositionInputs(positionOS) OmniGetVertexPositionInputs(positionOS)
#define TransformObjectToHClip(positionOS)  OmniWarpObjectToHClip(positionOS)
#define TransformWorldToHClip(positionWS)   OmniWarpWorldToHClip(positionWS)

#endif // UNIVERSAL_PIPELINE_CORE_INCLUDED

#endif // OMNI_RADIAL_VERTEX_INJECT_INCLUDED
