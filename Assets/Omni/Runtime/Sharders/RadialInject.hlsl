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

#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

// RadialGlobalRenderSystem / RadialGlobalRenderFeature が書き込む per-camera パラメータ。
//
// ── 検証メモ（このコメントを消す前に読むこと） ──
// 一時的に CBUFFER_START(UnityPerMaterial) の内側へ入れる実験をしたが、それを
// 適用すると Omni/Radial/Lit がマゼンタ（Unity のシェーダーフォールバック色）で
// 描画されるようになった。UnityPerMaterial は SRP Batcher が全シェーダーで
// 同一レイアウトを期待する特別な CBUFFER であり、後から要素を追加するとその
// 前提が崩れて拒否されるとみられる。plain global（CBUFFER の外）のままなら
// 正常に描画される。この global 変数は Shader.SetGlobalXxx でのみ動き、
// Material.SetFloat / MaterialPropertyBlock の per-instance 上書きは
// 実際のGPU値に反映されない（HasProperty は Properties ブロック宣言により
// true になるが、それは書き込み可否の判定に使われるだけ）。
// ただし本システムは warp center を「描画しているカメラ自身の位置」に
// 常に一致させる設計であり、この場合 RadialWarp は「同じ視線（レイ）上の点を
// 深度だけ変えて再投影する」ため、色（2D画面上の見え方）には理論上一切
// 影響しない（ピンホールカメラでは同一レイ上の点は距離によらず同じ画素へ
// 投影されるため）。したがって「1カメラが同時に1つだけアクティブ」という
// 前提が保たれる限り、global 経由でも実用上は問題なく動作する。
// 複数カメラ（Scene+Game 同時等）で異なる camPos を同時に使いたい場合のみ、
// 真の per-instance 上書きが必要になる（未解決。CBUFFER 名を変える、
// ShaderGraph 側の Blackboard 方式に倣う等、別アプローチの検証が必要）。
float4 _RadialGlobal_CameraPos;
float4 _RadialGlobal_CameraPosLo; // _RadialGlobal_CameraPos のfloat32残差。RadialWarp.hlsl参照。
float  _RadialGlobal_RadialScale;
float  _RadialGlobal_Mode;
float  _RadialGlobal_NearClip;
float  _RadialGlobal_LinearRadius;
float  _RadialGlobal_Log2ViewScale; // log2(View Scale M)。Mそのものではない。RadialWarp.hlsl参照。
float4 _RadialGlobal_PrevCameraPos;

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
