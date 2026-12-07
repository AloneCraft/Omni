---
id: developer.hlsl-functions
status: draft
description: "Omni の HLSL の公開 include の読み込み順と、写像・逆写像・画面空間の関数の使い方。各関数の入力と出力が写像前(論理空間)か写像後(描画空間)かを示す。"
---
# HLSL の関数を使う

Omni は、対数描画に使う HLSL を `Assets/Omni/Core/Runtime/Sharders/` の include ファイルとして持っています(フォルダ名は `Sharders` で、綴りはこのままです)。このページは、それらの使い方を、**入力と出力がどの空間の値か**を明示して示します。

- **写像前(論理空間)**: Logical 座標の世界の値。巨大になり得ます。
- **写像後(描画空間)**: 写像 $F(d) = \log_2(1 + d\,M)$ を通した後の値。Unity の距離の単位で、有限の大きさに収まります。写像は[放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)を見てください。

通常は、これらの関数を自分で呼ぶ必要はありません。手書きシェーダーは変換器が、Shader Graph は変換器が差し込むノードが、写像を引き受けます([独自のシェーダーを対応させる](custom-shaders.md)、[Shader Graph と連携する](shader-graph.md))。このページは、変換器の出力を読むとき、画面空間の処理を書くとき([既存の描画の仕組みと統合する](renderer-features.md))、写像の計算を自分のコードで再現するときのためのものです。

## 同じ頂点から描画と照明に値を渡す

「画面に描く位置」と「照明に渡す位置」を順に押し、元と生成後の行を比べます。以下の関数を選ぶときも、入力の空間と出力を使う側を先に決めます。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit" title="同じ頂点から描画と照明に値を渡す" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=Lit)

## 公開 include と読み込み順

| ファイル | 役割 | 読み込み |
| --- | --- | --- |
| `RadialWarp.hlsl` | 写像の数式の唯一の実装。絶対座標を扱わない | 単独で読める。`RadialInject.hlsl` と `RadialScreenSpace.hlsl` が読み込む |
| `RadialInject.hlsl` | カメラごとのデータ(packet)と、座標変換・深度復元の共通実装 | Core.hlsl の後 |
| `RadialVertexHooks.hlsl` | URP の頂点の入口を、Radial の投影へつなぐ | `RadialInject.hlsl` の後。**単独で読まない** |
| `RadialVertexInject.hlsl` | `RadialInject.hlsl` と `RadialVertexHooks.hlsl` をこの順に読む入口 | Core.hlsl(と `LitInput.hlsl`)の後、各 Pass の実装の前 |
| `RadialObjectMotionVectors.hlsl` | 現在と前フレームの位置から Motion Vectors を作る専用の入口 | MotionVectors の Pass だけ。通常の Forward Pass に流用しない |
| `RadialWarpNode.hlsl` | Shader Graph の Custom Function の入口 | Graph が読む |

include の指定は、パッケージの場所で書きます。

```hlsl
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl"
```

ファイル一覧は [include ファイル](../APIReference/HLSL/includes.md)にあります。

### 読み込み順の規則

1. `Core.hlsl`(URP)を先に読む。`RadialVertexInject.hlsl` は、`OMNI_RADIAL_EXPECT_ACTIVE` が定義されているときに Core.hlsl が先に読まれていなければ、コンパイルエラーにします。
2. `RadialVertexInject.hlsl` は、Core.hlsl(と `LitInput.hlsl`)の後、Pass の実装の前に読む。
3. `RadialVertexHooks.hlsl` は、`RadialInject.hlsl` より先に読むとエラーになります。

### 頂点フックが差し替える関数

`RadialVertexHooks.hlsl` は、次の URP の関数を、マクロで Radial 用の関数へ差し替えます。Core.hlsl が読まれ、`OMNI_RADIAL_HOOKS_DISABLED` が定義されていないときだけ有効です。

| URP の関数 | 差し替え先 | 出力の空間 |
| --- | --- | --- |
| `TransformObjectToHClip(positionOS)` | `OmniWarpObjectToHClip` | クリップ座標(写像後の位置を投影した値) |
| `GetVertexPositionInputs(positionOS)` | `OmniGetVertexPositionInputs` | `positionCS`: 写像後。`positionWS`: カメラからの相対位置で**写像後**。物理のワールド位置ではない |
| `GetVertexNormalInputs` | `OmniGetVertexNormalInputs` | 法線・接線は論理の基底 |
| `TransformObjectToWorldNormal`、`TransformObjectToWorldDir` | `OmniGetLogicalObjectToWorldNormal`、`OmniGetLogicalObjectToWorldDir` | 論理の基底の法線・方向 |
| `GetWorldSpaceViewDir`、`GetWorldSpaceNormalizeViewDir` | Radial 用の視線 | 物理(論理)の視線 |
| `TransformWorldToHClip(positionWS)` | Shader Graph の経路だけ `OmniWarpWorldToHClip` | 手書きシェーダーでは**差し替わらない**(写像されないまま残る) |

`OMNI_RADIAL_HOOKS_DISABLED` は、`ShadowCaster` と `Meta` の Pass、Decal の Projector の Pass、Fullscreen の Graph で、Omni が自動で定義します。この Pass には写像が掛かりません。

## 写像の関数(`RadialWarp.hlsl`)

引数の `S`、`mode`、`reserved` は、呼び出しの形を保つために残してある引数です。`S` と `reserved` は**読まれません**。`mode` は、写像する(`OMNI_RADIAL_MODE_SMOOTHLOG` = 0.0)か、しない(`OMNI_RADIAL_MODE_IDENTITY` = -1.0)かだけを表します。`log2ViewScale` は View Scale $M$ の $\log_2$ で、写像する前の距離に掛かります。

| 関数 | 入力(空間) | 出力(空間) |
| --- | --- | --- |
| `RadialMapLog2ScaledDistance(log2ScaledDistance, S, mode, reserved)` | $\log_2(d\,M)$。$d$ は論理の距離(写像前) | 写像後の距離 $F$ |
| `RadialUnmapLog2Distance(mappedDistance, S, mode, reserved, log2ViewScale)` | 写像後の距離 $F$ | 論理の距離 $d$ の $\log_2$(写像前)。$F \le 0$ なら -126 |
| `RadialUnmapDistance(…)` | 同上 | 論理の距離 $d$(m、写像前)。指数は ±126 に制限 |
| `RadialMapRelativeExponent(mantissa, exponent, S, mode, reserved, log2ViewScale)` | 写像の中心からの相対ベクトル(写像前)。`mantissa × 2^exponent` の形 | 写像後の相対ベクトル(float3) |
| `RadialUnmapRelativeExponent(mappedRelative, …, out mantissa, out exponent)` | 写像後の相対ベクトル | 論理の相対ベクトル(写像前)を `mantissa × 2^exponent` で返す |
| `RadialUnmapRelative(mappedRelative, …)` | 写像後の相対ベクトル | 論理の相対ベクトル(写像前)を float3 で返す。巨大な値は float に収まらない |
| `RadialSampleRelativeExponent(mantissa, exponent, …)` | 論理の相対ベクトル(写像前) | `RadialMapSample`: `mappedRelative`(写像後)、`direction`(向き、無次元)、`log2Distance`(論理の距離の $\log_2$)、`log2TangentialScale` と `log2RadialScale`(局所の倍率の $\log_2$) |
| `RadialAddExponentVectors(…)` | 論理の相対ベクトル 2 つ(写像前) | その和(写像前)。大きいほうの指数へ揃えて足す |
| `RadialApplyJacobianForward(logicalDirection, sample)` | 論理の方向ベクトル(写像前) | 写像後の方向ベクトル(長さは正規化されない)。接線方向と放射方向に、局所の倍率を掛ける |
| `RadialApplyJacobianInverseTranspose(logicalNormal, sample)` | 論理の法線(写像前) | 写像後の法線(正規化済み) |

### 使い方の例

```hlsl
// 論理空間の相対位置(写像前)を、写像後の相対位置へ写す。
// relativeMantissa × 2^relativeExponent は、写像の中心からの相対位置(m)。
float3 mapped = RadialMapRelativeExponent(
    relativeMantissa, relativeExponent,
    1, OMNI_RADIAL_MODE_SMOOTHLOG, 10, log2ViewScale);

// 写像後の相対位置から、論理の距離(m、写像前)へ戻す。
float d = RadialUnmapDistance(length(mapped), 1, OMNI_RADIAL_MODE_SMOOTHLOG, 10, log2ViewScale);
```

### 守る規則

- **入力と出力は、常に「写像の中心からの相対ベクトル」です。** 絶対のワールド座標を渡さない。`RadialWarp.hlsl` は絶対座標、カメラ位置、Unity の view 行列を一切扱いません。
- 巨大な値は `mantissa × 2^exponent` のまま扱い、早い段階で float の絶対値へ展開しない。
- 写像後の値へ、巨大なカメラの平行移動を足さない。
- `RadialUnmapRelative` と `RadialUnmapDistance` は float で返すので、巨大な距離を扱うときは、指数つきの `RadialUnmapRelativeExponent` を使います。

## 画面空間の関数(`RadialScreenSpace.hlsl`)

深度バッファには**写像後**の深度が入っています。URP の SSAO のような全画面の処理は、これらの関数で、深度から復元した位置を物理(論理)の位置へ戻します。このファイルは、カメラごとの値(`_OmniRadialCamera_*`)だけを使うので、Material ごとの値を読めない全画面の処理から使えます。詳しい使い方は[既存の描画の仕組みと統合する](renderer-features.md)を見てください。

| 関数 | 入力(空間) | 出力(空間) |
| --- | --- | --- |
| `OmniRadialScreenEnabled()` | なし | 今のカメラが Radial か(bool) |
| `OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative)` | 目(カメラ)からの写像後の相対位置 | 目からの物理(論理)の相対位置(m、写像前) |
| `OmniRadialScreenToMappedCameraRelative(physicalCameraRelative)` | 目からの物理の相対位置(写像前) | 目からの写像後の相対位置 |
| `OmniRadialScreenPhysicalLinearEyeDepth(physicalCameraRelative, standardLinearEyeDepth)` | 物理の相対位置と、標準の線形の視点深度 | 物理の視点深度(m)。Radial でなければ標準の値を返す |
| `OmniRadialScreenPositionVS(standardPositionVS, physicalCameraRelative)` | 標準のビュー空間の位置と、物理の相対位置 | 物理のビュー空間の位置。Radial でなければ標準の値を返す |

`RadialScreenSpace.hlsl` は、公開 include の一覧(API リファレンス)には載っていません。ファイルの場所と関数名は変わり得ます。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 写像と逆写像、局所の倍率 | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | `RadialMapLog2ScaledDistance`、`RadialUnmapLog2Distance`、`RadialSampleRelativeExponent`、`OMNI_RADIAL_MODE_*` |
| 共通の実装と include | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OMNI_RADIAL_INJECT_INCLUDED` |
| 頂点フック | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | `OmniGetVertexPositionInputs`、`OmniWarpObjectToHClip`、末尾の `#define` |
| 頂点の入口 | `Assets/Omni/Core/Runtime/Sharders/RadialVertexInject.hlsl` | `OMNI_RADIAL_EXPECT_ACTIVE`、`OMNI_RADIAL_HOOKS_DISABLED` |
| 画面空間 | `Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl` | `OmniRadialScreenToPhysicalCameraRelative` ほか |
| 契約の一覧 | `Assets/Omni/Core/Documentation/ShaderApi.md` | 「実在includeと入口」 |

## 関連

- [放射対数写像の定義](../05_TechnicalReference/radial-mapping.md)
- [独自のシェーダーを対応させる](custom-shaders.md)
- [Shader Graph と連携する](shader-graph.md)
- [既存の描画の仕組みと統合する](renderer-features.md)
- [写像の関数(API リファレンス)](../APIReference/HLSL/radial-warp.md)
- [include ファイル(API リファレンス)](../APIReference/HLSL/includes.md)
