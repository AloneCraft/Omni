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
    float  _RadialGlobal_LinearRadius;
    float  _RadialGlobal_Log2ViewScale; // log2(View Scale M)。Mそのものではない。RadialWarp.hlsl参照。
    float4 _RadialGlobal_PrevCameraPos;
    float4 _RadialGlobal_ObjectRelativeHi;
    float4 _RadialGlobal_ObjectRelativeLo;
    float  _RadialGlobal_UseObjectRelative;
    float  _RadialGlobal_UseRadialTransform;
    float4 _RadialGlobal_RadialTransformRelative;
    float4 _RadialGlobal_RadialTransformExponents;
    float4 _RadialGlobal_RadialTransformBasisRow0;
    float4 _RadialGlobal_RadialTransformBasisRow1;
    float4 _RadialGlobal_RadialTransformBasisRow2;
    float4 _RadialGlobal_RadialTransformNormalRow0;
    float4 _RadialGlobal_RadialTransformNormalRow1;
    float4 _RadialGlobal_RadialTransformNormalRow2;
CBUFFER_END

#define SCALESPACE_RADIAL_WARP_WORLD(worldPos) \
    RadialWarp((worldPos), _RadialGlobal_CameraPos.xyz, _RadialGlobal_CameraPosLo.xyz, \
        _RadialGlobal_RadialScale, _RadialGlobal_Mode, \
        _RadialGlobal_LinearRadius, _RadialGlobal_Log2ViewScale)

// 仮想論理Scene Viewでは、floatの平行移動成分を含むTransformObjectToWorldを
// 使わず、ローカル頂点へCPU側で高精度化した相対原点を足します。回転・スケールは
// SRP CoreのGetObjectToWorldMatrix()の3x3線形成分だけを使うため、遠方で頂点同士が潰れません。
float3 ScaleSpaceRadialObjectToWorld(float3 positionOS)
{
    if (_RadialGlobal_UseObjectRelative > 0.5f)
    {
        float3 localOffset = mul((float3x3)GetObjectToWorldMatrix(), positionOS);
        return localOffset + _RadialGlobal_ObjectRelativeHi.xyz +
            _RadialGlobal_ObjectRelativeLo.xyz;
    }

    return TransformObjectToWorld(positionOS);
}

// カメラ単位のRadialTransformを使える場合は、論理絶対座標を経由せず直接ワープします。
float3 ScaleSpaceRadialObjectToWarpedWorld(float3 positionOS)
{
    if (_RadialGlobal_UseRadialTransform > 0.5f)
    {
        float3x3 basis = float3x3(
            _RadialGlobal_RadialTransformBasisRow0.xyz,
            _RadialGlobal_RadialTransformBasisRow1.xyz,
            _RadialGlobal_RadialTransformBasisRow2.xyz);
        float3 localMantissa = mul(basis, positionOS);
        float3 relativeMantissa;
        float relativeExponent;
        RadialAddExponentVectors(
            _RadialGlobal_RadialTransformRelative.xyz,
            _RadialGlobal_RadialTransformExponents.x,
            localMantissa,
            _RadialGlobal_RadialTransformExponents.y,
            relativeMantissa,
            relativeExponent);
        return RadialWarpRelativeExponent(
            relativeMantissa,
            relativeExponent,
            _RadialGlobal_CameraPos.xyz,
            _RadialGlobal_RadialScale,
            _RadialGlobal_Mode,
            _RadialGlobal_LinearRadius,
            _RadialGlobal_Log2ViewScale);
    }

    return SCALESPACE_RADIAL_WARP_WORLD(
        ScaleSpaceRadialObjectToWorld(positionOS));
}

float3 ScaleSpaceRadialObjectToWorldNormal(float3 normalOS)
{
    if (_RadialGlobal_UseRadialTransform > 0.5f)
    {
        float3x3 normalBasis = float3x3(
            _RadialGlobal_RadialTransformNormalRow0.xyz,
            _RadialGlobal_RadialTransformNormalRow1.xyz,
            _RadialGlobal_RadialTransformNormalRow2.xyz);
        return normalize(mul(normalBasis, normalOS));
    }

    return TransformObjectToWorldNormal(normalOS);
}

float3 ScaleSpaceRadialObjectToWorldDir(float3 directionOS)
{
    if (_RadialGlobal_UseRadialTransform > 0.5f)
    {
        float3x3 basis = float3x3(
            _RadialGlobal_RadialTransformBasisRow0.xyz,
            _RadialGlobal_RadialTransformBasisRow1.xyz,
            _RadialGlobal_RadialTransformBasisRow2.xyz);
        return normalize(mul(basis, directionOS));
    }

    return TransformObjectToWorldDir(directionOS);
}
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
