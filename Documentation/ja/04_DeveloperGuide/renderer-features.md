---
id: developer.renderer-features
status: draft
description: "独自の Renderer Feature や全画面の Pass が Scene の深度を読むときの規則。深度バッファの写像後の値を、物理(論理)の位置と深度へ戻す関数と手順。"
---
# 既存の描画の仕組みと統合する

独自の Renderer Feature や全画面の Pass(ポスト処理、SSAO のような画面空間の効果)が Scene の深度を読むとき、Radial では**標準と違う値**が入っています。このページは、その規則と、物理(論理)の位置へ戻す方法を書きます。

## Fullscreen の深度を物理距離で使う

8 m の境界をまたぐ画素を動かし、元の面までの距離を見ます。画面を覆う頂点の位置と、効果が読む深度の扱いを分けて考えてください。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen" title="Fullscreen の深度を物理距離で使う" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen)

## 要点

- Radial のカメラでは、深度バッファに **写像後(描画空間)の深度**が入っています。論理空間(写像前)の物理の深度ではありません。例外は、H2 が有効なカメラの `activeDepthTexture` です。ここには、論理空間の奥行きを H2 で符号化した値が入っています([深度](../05_TechnicalReference/depth.md))。
- 標準の書き方(`SampleSceneDepth` → `LinearEyeDepth`)で得た距離は、写像後の距離です。物理の距離と比べたり、物理の位置として使ったりすると、結果がずれます。
- 物理の位置が要るときは、深度から**写像後の位置**を復元し、カメラごとの値を使って、**物理の位置へ戻します**。
- Shader Graph の Fullscreen は、この戻しを変換器が自動で入れます([Shader Graph と連携する](shader-graph.md))。手書きの全画面シェーダーと C# の Renderer Feature では、利用者が行います。

## 規則

1. 今のカメラが Radial かを確かめる。Radial でなければ、標準の処理をそのまま使う(`OmniRadialScreenEnabled()`)。
2. 深度(`rawDepth`)から、**写像後のビュー空間の位置**を復元する(`activeDepthTexture` を直接読むときは `OmniRadialResolveMappedViewFromAttachment`、透視深度へ換算済みのコピーを読むときは `OmniRadialResolveMappedView`)。
3. ビュー空間の位置を、`_OmniRadialCamera_ViewRow0`〜`2` で、カメラからの**写像後の相対位置**へ回す。
4. 写像後の相対位置を、`OmniRadialScreenToPhysicalCameraRelative` で、カメラ(目)からの**物理(論理)の相対位置**へ戻す。
5. 絶対のワールド座標へ足し戻さない。巨大な座標を float で引くと、精度が壊れます。相対位置のまま使います。

物理の視点深度(カメラの向きに沿った距離)は、`OmniRadialScreenPhysicalLinearEyeDepth` で得られます。

## 例

次は、Omni 自身の仮想シャドウのシェーダー(`OmniVirtualShadows.shader`)が、画素のカメラからの相対位置(m、物理)を求める関数です。

```hlsl
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialScreenSpace.hlsl"

// 画素のカメラ(目)からの相対位置(m、物理)。
float3 VsmCameraRelative(float2 uv, float deviceDepth)
{
    if (!OmniRadialScreenEnabled())
    {
        // Radial でないカメラ: 標準の復元
        float4 positionCS = ComputeClipSpacePosition(uv, deviceDepth);
        float4 positionVS = mul(UNITY_MATRIX_I_P, positionCS);
        positionVS.xyz /= positionVS.w;
        return mul((float3x3)UNITY_MATRIX_I_V, positionVS.xyz);
    }
    // 写像後のビュー空間の位置
    float3 mappedView = OmniRadialResolveMappedViewFromAttachment(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(uv, deviceDepth),
        OmniRadialRawDepthFromNdc(deviceDepth), OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    // 写像後の、カメラからの相対位置(ワールドの軸)
    float3 mappedCameraRelative =
        _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
        _OmniRadialCamera_ViewRow1.xyz * mappedView.y +
        _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
    // 物理の相対位置へ戻す
    return OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative);
}
```

元のシェーダーは `RadialScreenSpaceShadows.hlsl`(内部で `RadialScreenSpace.hlsl` を読む)を読み込んでいます。上の例は、読み込みを `RadialScreenSpace.hlsl` に直して示しました。URP の SSAO も、同じ関数(`OmniRadialScreenPhysicalLinearEyeDepth`、`OmniRadialScreenToPhysicalCameraRelative`)で書き換えられて、Radial に対応しています。

### カメラごとの値

全画面の処理は、Material ごとの値(MaterialPropertyBlock)を読めません。そのため、`RadialScreenSpace.hlsl` は、カメラごとのグローバル値だけを使います。

| 名前 | 内容 |
| --- | --- |
| `_OmniRadialCamera_State` | `x` が 0.5 を超えると、このカメラは Radial。`z` は目の種類 |
| `_OmniRadialCamera_Curve` | 写像の引数(`S`、`mode`、`reserved`、`log2ViewScale`) |
| `_OmniRadialCamera_EyeRelative` | 目の、写像の中心からの相対位置(`xyz` は仮数、`w` は指数。論理空間) |
| `_OmniRadialCamera_ViewRow0`〜`2` | 平行移動を含まない、ワールドからビューへの回転の行 |

一覧は[グローバルのプロパティ](../APIReference/ShaderProperties/globals.md)にあります。

## Scene Depth を物理の基準で扱う

Shader Graph の Fullscreen では、Scene Depth を**物理の基準**の深度として返します(`RadialScenePhysicalDepth.hlsl`)。物理の基準は、手前の面を論理の Near Clip、遠くの面を論理の Far Clip としたものです。

- Radial は論理の Far Clip より遠い物を描かないので、何も描かれていない画素は、いつも「いちばん奥」になります。
- カメラの描画上の far を基準にすると、far より遠い天体の深度が範囲の外になり、空のほうが手前と読まれます。それを避けるための基準です。
- 論理の Far Clip の既定は、実質無制限(約 3.96e28 m)です。Omni Manager が自動で付けたときは、元の Camera の Far です。霧のように距離で決まる効果を、標準のカメラの far に合わせたいときは、RadialCamera の Far Clip を設定します。

`RadialScenePhysicalDepth.hlsl` の `OmniRadialPhysicalZBufferParams(logicalNear, logicalFar)` は、この基準の `_ZBufferParams` を返します。`OmniRadialEncodePhysicalRawDepth(physicalEyeDepth, params)` は、物理の距離を、その基準の深度の値へ書きます。

## ほかの仕組みとの組み合わせ

- **Render Objects**(URP の Renderer Feature)で、Material やシェーダーを上書きするときは、上書きに使うシェーダーが、Scene BRG と同じ要件を満たす必要があります(`#pragma multi_compile _ DOTS_INSTANCING_ON` か `#pragma multi_compile DOTS_INSTANCING_ON`、頂点入力の `UNITY_VERTEX_INPUT_INSTANCE_ID`、Radial の取り込み)。足りないと、Player Build の検査で止まることがあります。
- **SSAO**: Omni が URP の SSAO を、上の関数で書き換えて対応させます。
- **CQF Volumetric Fog 0.5.91** を使う Renderer では、対数表示への切り替えで、霧の描画と深度を使うぼかし・拡大処理に対応したシェーダーが接続されます。空の画素は元の霧の計算を使います。標準表示に戻すと元のシェーダーに戻ります。
- **Meryuhi FullScreenFog 0.2.0** の標準グラフでは、霧が使うワールド位置を、Omni の深度の値から物理座標へ戻します。パッケージ同梱のオーバーレイ Renderer を使うプロジェクトでは、対数表示中はプロジェクト内に生成した Renderer の複製に接続し、標準表示に戻すと元の Renderer を参照します。
- **Omni が集める Renderer の外で描く経路**(`Graphics.RenderMeshIndirect` など)は、[独自の GPU 描画とつなぐ](external-draw-paths.md)を見てください。

## 限界

- `RadialScreenSpace.hlsl`、`RadialScenePhysicalDepth.hlsl`、`RadialDepthEncoding.hlsl` は、公開 include の一覧(API リファレンス)には載っていません。ファイルの場所と関数名は変わり得ます。
- 自作の C# の Renderer Feature に、組み合わせの確認済みの一覧はありません。互換を確かめていない Renderer Feature の動作は、利用者が確かめてください。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 写像後の位置から物理の位置へ | `Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl` | `OmniRadialScreenToPhysicalCameraRelative`、`OmniRadialScreenToMappedCameraRelative`、`OmniRadialScreenPhysicalLinearEyeDepth` |
| 深度からビュー空間の位置の復元 | `Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl` | `OmniRadialResolveMappedView`、`OmniRadialResolveMappedViewFromAttachment`、`OmniRadialRawDepthFromNdc` |
| 物理の基準の深度 | `Assets/Omni/Core/Runtime/Sharders/RadialScenePhysicalDepth.hlsl` | `OmniRadialPhysicalZBufferParams`、`OmniRadialEncodePhysicalRawDepth` |
| 実際の使用例 | `Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadows.shader` | `VsmCameraRelative` |
| SSAO の書き換え | `Assets/Omni/Core/Editor/Manager/Hlsl/HlslSsaoFamilyRewrite.cs` | `OmniRadialScreen*` の呼び出し |
| Fullscreen の Scene Depth の置き換え | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `OmniRadialGraphPhysicalSceneDepth` |
| 変換の規則 | `DevelopmentDocs/RadialGenerator.md` | 「Fullscreen」 |

## 関連

- [HLSL の関数を使う](hlsl-functions.md)
- [Shader Graph と連携する](shader-graph.md)
- [独自の GPU 描画とつなぐ](external-draw-paths.md)
- [写像後の深度](../05_TechnicalReference/depth.md)
- [グローバルのプロパティ](../APIReference/ShaderProperties/globals.md)
