---
id: guide.forward-and-forward-plus
status: draft
description: "URP の 2 つの Rendering Path(Forward と Forward+)の違い(追加ライトの扱い)、Omni での動き、選び方と設定の仕方、Deferred を使うとビルドが止まること。"
---
# Forward と Forward+

Omni は、URP の Rendering Path のうち、**Forward+ と Forward** に対応します。迷ったら Forward+ を選びます。Deferred と Deferred+ は未対応で、使うと Player のビルドが止まります。

## 目的

2 つの Rendering Path で、点光源とスポットライト(追加ライト)の当たり方がどう違うかを知り、Scene に合う方を選ぶことです。

## 使う場面

- 点光源やスポットライトで、一括描画(Scene BRG)の物体を照らしたいとき。
- 「点光源だけ当たらない」と気づいたとき。
- Player のビルドが Deferred を理由に止まったとき。

## 違い

| | Forward+ | Forward |
| --- | --- | --- |
| メインライト(平行光)とその影 | 当たる | 当たる |
| 点光源・スポットライトとその影(一括描画の物体) | 当たる | 当たらない |
| 一括描画(Scene BRG) | 使える | 止まり、通常の描画になる |
| 状態 | 対応 | 対応(上の制限つき) |

- Forward は追加ライトを、物体ごとのライト一覧でシェーダーへ渡します。BatchRendererGroup で描く物体には、この一覧がありません。Forward+ は、画面を区切って光を割り当てる方式なので、一覧が要りません。
- **これは標準の URP の制限で、Omni 固有ではありません。** Omni を通さない素の BatchRendererGroup でも、Forward では点光源とスポットライトの寄与が 0 でした。Forward+ では 0.97 と 0.93(通常の描画を 1 とした比)でした(Unity `6000.6.4f1`、URP 17.6、検証 Scene `Fixtures/Lighting/ForwardLightingPaths.unity`)。
- Unity 自身も、同じ BatchRendererGroup を使う GPU Resident Drawer は、Forward+ または Deferred+ の Renderer でだけ動くとしています。

## Omni の動き

Forward のカメラ(Game View または Scene View)があるあいだ、Omni は Scene BRG を止めて、通常の Renderer で描きます。通常の描画では追加ライトとその影が当たるので、間違った照明は出ません。そのカメラが無くなると、Scene BRG を作り直します。

Forward を使っているときは、デモの HUD と Omni Manager に、次の趣旨の注記が出ます。

> 描画の注記: このカメラは URP の Forward を使っています。Forward では、Unity が点光源・スポットライトとその影を一括描画(BRG)の物体へ渡せないため、Omni は通常の描画に切り替えています。反射や Light Probe の選び方は標準とずれることがあります。一括描画を使うには Forward+ にしてください。

通常の描画は、反射と Light Probe の選び方が標準とずれることがあります。

## 選び方

| 目的 | 選ぶもの |
| --- | --- |
| 一括描画の速さと、すべての光 | Forward+ |
| メインライトだけで足りる Scene で、一括描画が要らない | Forward でもよい。何もしなくて構いません |
| Deferred、Deferred+ | 使えません。Forward+ へ変えます |

## 操作

1. Project Settings > Graphics と Quality で、使う URP 資産を開きます。
2. その資産の Renderer(Universal Renderer の資産)を選びます。
3. Inspector の Rendering Path を Forward+ にします。

## 設定項目

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Rendering Path(Renderer の資産) | 追加ライトの渡し方 | URP 資産の設定 | Forward、Forward+(Deferred、Deferred+ は未対応) |

## 設定を変えたときの結果

- Forward から Forward+ へ変えると、一括描画の物体にも点光源・スポットライトとその影が当たり、Scene BRG が使われます。
- Forward+ から Forward へ変えると、Scene BRG が止まり、通常の描画になります。追加ライトは当たりますが、反射と Light Probe の選び方が標準とずれることがあります。
- Deferred の Renderer があると、使っていなくても、`RadialCamera` を含む Scene の Player のビルドが止まります。理由は、URP が Deferred の Renderer が 1 つでもあると、全シェーダーに GBuffer の Pass を足して variant を増やすためです。ビルド対象の品質レベルが参照する URP 資産の Renderer を、Forward か Forward+ にしてください。

## 検証用 Scene

開発プロジェクトの `Lighting_Forward` と `Lighting_ForwardPlus` は同じ配置を比較する検証Sceneです。配布版では、自分のSceneに点光源と照らす物体を1個ずつ置き、使用中のRenderer Dataで次を試せます。

| 操作 | 観察するところ |
| --- | --- |
| Forward+を選ぶ | Scene BRGを有効にした対応物体に、点光源が当たる |
| 同じ配置でForwardに変える | Omni Managerの通常描画への切替注記を見る。通常のRendererでも点光源は当たる |

## ほかの機能との関係

- 一括描画は[Scene BRG](scene-brg.md)、照明の考え方は[ライティング](lighting.md)です。
- Light Probe で照らす物がある Scene は、Scene BRG(Forward+)で描いてください([Light Probe・APV・Lightmap](light-probes.md))。

## 注意

- Forward のあいだ、Scene BRG は止まります。物体が多い Scene では、負荷が変わることがあります(測定していません)。
- 点光源の当たり方を、Forward の見た目に合わせることはできません。標準の URP と同じ制限です。

## 関連

- [Scene BRG](scene-brg.md)
- [レンダリングパイプラインの設定](rendering-pipeline.md)
- [ビルド](build.md)
- [描画と照明の症状](../Support/Troubleshooting/rendering-and-lighting.md)
- [対応表](../Support/Compatibility/index.md)
