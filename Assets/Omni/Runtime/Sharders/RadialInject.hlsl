// 手書き URP シェーダーを Radial 化するためのアダプタです。
// フォーク先はこの 1 ファイルを include し、各パスの頂点で
//   worldPos = SCALESPACE_RADIAL_WARP_WORLD(worldPos);
// を「自前の頂点変位（波・風など）の後、クリップ変換の直前」に 1 行足すだけで済みます。
//
// include 位置: URP の Core.hlsl（SpaceTransforms.hlsl を含む）を include した後に置くこと。
//
// ── なぜ _RadialGlobal_* を CBUFFER の外（plain global）に置くか ──
// これらは RadialGlobalRenderSystem がカメラごとに MaterialPropertyBlock で書き込みます。
// MPB を持つ Renderer はそもそも SRP Batcher のバッチから外れるため、UnityPerMaterial へ
// 混ぜ込む必要がありません。plain global にしておくと、フォーク先が本家 LitInput.hlsl 等を
// そのまま使え（UnityPerMaterial に手を入れない）、include 1 本で完結します。
// ※ 既存の RadialGlobal.shader は歴史的経緯で RadialGlobalInput.hlsl の UnityPerMaterial 内に
//    同名 uniform を宣言しているため、この RadialInject.hlsl とは併用しないこと（二重宣言になる）。
#ifndef SCALESPACE_RADIAL_INJECT_INCLUDED
#define SCALESPACE_RADIAL_INJECT_INCLUDED

#include "Assets/ScaleSpace/Runtime/Shaders/RadialWarp.hlsl"

// RadialGlobalRenderSystem / RadialGlobalRenderFeature が書き込む per-camera パラメータ。
float4 _RadialGlobal_CameraPos;
float  _RadialGlobal_RadialScale;
float  _RadialGlobal_Mode;
float  _RadialGlobal_NearClip;
float  _RadialGlobal_LinearRadius;
float  _RadialGlobal_Threshold;
float  _RadialGlobal_ViewScale;

// ★ 推奨・確実に効く注入ヘルパー。
//   world 位置を現在のカメラ設定で Radial 圧縮して返します。
//   フォーク先の各パス頂点で「最終 world 位置」に対して 1 行呼ぶだけ。
#define SCALESPACE_RADIAL_WARP_WORLD(worldPos) \
    RadialWarp((worldPos), _RadialGlobal_CameraPos.xyz, _RadialGlobal_RadialScale, \
        _RadialGlobal_Mode, _RadialGlobal_NearClip, _RadialGlobal_LinearRadius, \
        _RadialGlobal_ViewScale)

// ── 任意機能: クリップ変換の継ぎ目マクロ・リダイレクト ──
// SCALESPACE_RADIAL_REDIRECT_CLIP を define してからこのファイルを include すると、
// 以降に「テキストとして現れる」TransformWorldToHClip(x) の呼び出しが自動でワープ経由になります。
// 自己参照マクロは自身の展開中に再展開されない（C プリプロセッサの "blue paint" 規則）ため、
// 内側の TransformWorldToHClip は本家関数のまま無限再帰しません。
//
// 【重要な適用範囲】このリダイレクトは「マクロ定義より後に、パスのソース中へ直接書かれた
// TransformWorldToHClip 呼び出し」だけに効きます。URP の GetVertexPositionInputs() の
// 内部呼び出しは、Core.hlsl の時点で既にコンパイル済みのため捕捉されません。
// したがって:
//   - DepthOnly / DepthNormals / ShadowCaster / MotionVectors など、パス側で明示的に
//     TransformWorldToHClip(...) を書くパスには有効。
//   - GetVertexPositionInputs() 経由で positionCS を得る Forward 系には効かないため、
//     そちらは SCALESPACE_RADIAL_WARP_WORLD を明示挿入すること。
#ifdef SCALESPACE_RADIAL_REDIRECT_CLIP
    #define TransformWorldToHClip(positionWS) \
        TransformWorldToHClip(SCALESPACE_RADIAL_WARP_WORLD(positionWS))
#endif

#endif // SCALESPACE_RADIAL_INJECT_INCLUDED
