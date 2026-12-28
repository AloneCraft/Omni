---
id: guide.rendering-pipeline
status: draft
description: "Omni が前提にする URP 資産と Renderer の設定、Player のビルドが止まる条件、品質レベルの間でそろえておくと Shader variant が増えない設定。"
---
# レンダリングパイプラインの設定

Omni は、プロジェクトの URP(Universal Render Pipeline)の上で動きます。独自の品質プロファイルや品質設定は持ちません。品質は、プロジェクトの URP 資産と Quality Settings で調整します。写像と深度は、品質レベルで変わりません。

## 目的

対数レンダリングを使うとき、URP 資産と Renderer の何を満たしておけばよいか、品質レベルを複数使うときに何をそろえるかを知ることです。

## 使う場面

- 対数レンダリングを入れる前に、プロジェクトの URP の設定を点検するとき。
- Player のビルドが止まったとき(理由は下の表)。
- 品質レベルを複数使い、Shader の variant(組合せ)が増えすぎるとき。

## 前提

| 項目 | 内容 |
| --- | --- |
| パイプライン | URP。Player のビルドは、URP 以外では止まります |
| Rendering Path | Forward と Forward+ だけ対応。Deferred、Deferred+ は未対応 |
| Shader Model | 4.5 以上(OpenGL ES 3.1 相当)。対応する Graphics API は[プラットフォームの互換性](platforms.md)を見てください |
| 2D Renderer | 未対応。対数のカメラが 2D Renderer を使うときは止まります |
| URP Global Settings の Strip Unused Variants | 有効にします。無効だと、`RadialCamera` を含む Scene の Player のビルドが止まります |
| BatchRendererGroup Variants(Project Settings > Graphics) | Scene BRG を含む Player のビルド中に、Omni が自動で Keep All にして、終わると元へ戻します。Keep All にならないと、ビルドが止まります |

URP と Unity の版の対応は[対応表](../Support/Compatibility/index.md)を見てください。

## 操作

1. Project Settings > Graphics と Quality で、使う URP 資産を確かめます。
2. その URP 資産の Renderer の Rendering Path を Forward+(または Forward)にします([Forward と Forward+](forward-and-forward-plus.md))。
3. URP Global Settings の Strip Unused Variants が有効なことを確かめます。
4. Renderer に Render Objects の feature があるときは、下の「Render Objects」を確かめます。

## Player のビルドが止まる条件

対数描画のビルドには以下の検査が適用されます。標準描画で [Scene BRG](omni-manager-scene-brg.md) を組み込む場合は、標準投影での上書き Pass と BRG 用の Shader variant を検査します。

| 条件 | 対処 |
| --- | --- |
| ビルド対象の品質レベルが使う URP 資産に、Deferred / Deferred+ の Renderer がある(使っていなくても同じ) | Rendering Path を Forward+(または Forward)にする。そのビルドで要らない品質レベルは、Project Settings > Quality でそのビルド対象から外す |
| ビルド対象の URP 資産の Renderer 一覧に、Omni の開発用・実験用の Renderer が入っている | Renderer List から外す |
| Strip Unused Variants が無効 | 有効にする |
| 1 つの Pass と stage の variant が 65,536 を超える、または累計が 500,000 を超える | 下の「品質レベルの間でそろえる設定」を見直す |
| Render Objects の上書き Pass が、DOTS instancing と 選択した投影方式に対応していない | 対象の Pass と上書き Material の互換性を確認する |
| 変換できない Material や VFX が残っている | Omni Manager で原因を直すか、標準レンダリングへ戻す |

止まったときの Console のメッセージの読み方は、[ビルド](build.md)にあります。

## Render Objects

Render Objects は Layer Mask の対象を指定の Pass で描き直します。Scene BRG を使う場合、この Pass には DOTS instancing への対応が必要です。対数描画では Radial 投影、標準描画では標準投影を使います。

## 品質レベルの間でそろえる設定

URP は、ビルド対象のすべての品質レベルの URP 資産の**和**で Shader variant を残します。品質レベルごとに違う設定があると、variant が増えます。

| 設定 | variant への影響 | 勧め |
| --- | --- | --- |
| Render Scale、影の解像度・距離・Cascade 数、Soft Shadows の品質、MSAA、HDR の精度、Volume の値 | なし | 品質レベルごとに変えてよい |
| Soft Shadows の有無、追加ライトの影、Light Layers、Terrain Holes、LOD Cross Fade、Rendering Path、Renderer Feature(SSAO、Decal など) | あり | 同じビルド対象の品質レベルの間でそろえる |

そろえないと variant が増え、Omni の上限(1 つの Pass・stage あたり 65,536)に当たることがあります。

## 設定項目

Omni 専用の設定項目は、ここにはありません。上の表の URP の設定が対象です。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Rendering Path | 追加ライトの渡し方 | URP 資産の設定 | Forward、Forward+ |
| Strip Unused Variants | 使わない variant を除く | URP の既定 | 有効にする |
| BatchRendererGroup Variants | Scene BRG の variant を残すか | Entities Graphics があるときだけ残す | Scene BRG を含むビルドの間は Keep All(自動) |

## 設定を変えたときの結果

- Rendering Path を Forward にすると、Scene BRG は止まり、通常の描画になります。
- 品質レベルごとに Renderer Feature が違うと、variant が増え、ビルドの時間と大きさが増えます。実測の数値は、このページには載せていません。

## ほかの機能との関係

- 一括描画は[Scene BRG](scene-brg.md)、ビルドは[ビルド](build.md)、負荷は[パフォーマンス](performance.md)です。
- 後処理の Renderer Feature(SSAO など)は[ポストプロセスと Motion Vectors](post-processing.md)を見てください。

## 注意

- Depth Priming や MSAA の推奨値は、まだ決まっていません。このページでは推奨しません。
- Omni が提供する品質のプリセット(Low、High など)はありません。

## 関連

- [Forward と Forward+](forward-and-forward-plus.md)
- [ビルド](build.md)
- [プラットフォームの互換性](platforms.md)
- [パフォーマンス](performance.md)
- [レンダリングパイプライン(技術仕様)](../05_TechnicalReference/rendering-pipeline.md)
