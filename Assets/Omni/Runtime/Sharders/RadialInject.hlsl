// 手書き URP シェーダーを Radial 化するためのアダプタです。
// フォーク先はこの 1 ファイルを include し、各パスの頂点で
//   worldPos = SCALESPACE_RADIAL_WARP_WORLD(worldPos);
// を「自前の頂点変位（波・風など）の後、クリップ変換の直前」に 1 行足すだけで済みます。
//
// include 位置: URP の Core.hlsl（SpaceTransforms.hlsl を含む）を include した後に置くこと。
//
// ── なぜ _RadialGlobal_* を専用CBUFFER（UnityPerMaterialではない）に置くか ──
// これらは RadialGlobalRenderSystem がカメラごとに MaterialPropertyBlock で書き込みます。
// 以前は CBUFFER の外（plain global）に置いていましたが、これだと Shader.SetGlobalXxx
// 経由の値しかGPUへ反映されず、Material.SetFloat / MaterialPropertyBlock の per-instance
// 上書きが無視されていました。「同時にアクティブなカメラは1台だけ」という前提の下では
// 問題になりませんでしたが、複数カメラが同一フレームで同時に描画される構成（分割
// ビューポートでの比較シーン等）では、最後に描画したカメラの値を全カメラが共有する
// 競合状態になり、意図しないカメラのワープ値で描画される不具合が起きていました。
// UnityPerMaterial の内側へ入れる実験は、SRP Batcher が全シェーダーで同一レイアウトを
// 期待する特別な CBUFFER であるため（または本家 LitInput.hlsl 側との重複宣言のため）
// マゼンタ（シェーダーフォールバック）になり失敗しました。UnityPerMaterial という名前を
// 使わない専用CBUFFERにすることで、その制約を避けつつ per-instance の定数バッファとして
// 正しく扱われ、MPB の上書きがGPU値へ反映されます。
#ifndef SCALESPACE_RADIAL_INJECT_INCLUDED
#define SCALESPACE_RADIAL_INJECT_INCLUDED

#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

// RadialGlobalRenderSystem / RadialGlobalRenderFeature が書き込む per-camera パラメータ。
CBUFFER_START(RadialGlobalPerMaterial)
    float4 _RadialGlobal_CameraPos;
    float4 _RadialGlobal_CameraPosLo; // _RadialGlobal_CameraPos のfloat32残差。RadialWarp.hlsl参照。
    float  _RadialGlobal_RadialScale;
    float  _RadialGlobal_Mode;
    float  _RadialGlobal_NearClip;
    float  _RadialGlobal_LinearRadius;
    float  _RadialGlobal_Log2ViewScale; // log2(View Scale M)。Mそのものではない。RadialWarp.hlsl参照。
    float4 _RadialGlobal_PrevCameraPos;
CBUFFER_END

#define SCALESPACE_RADIAL_WARP_WORLD(worldPos) \
    RadialWarp((worldPos), _RadialGlobal_CameraPos.xyz, _RadialGlobal_CameraPosLo.xyz, \
        _RadialGlobal_RadialScale, _RadialGlobal_Mode, _RadialGlobal_NearClip, \
        _RadialGlobal_LinearRadius, _RadialGlobal_Log2ViewScale)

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
