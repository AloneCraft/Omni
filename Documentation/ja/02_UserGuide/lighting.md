---
id: guide.lighting
status: draft
description: "対数レンダリングでの照明の考え方。光・影・反射は写像前の物理の位置で計算すること、Forward と Forward+ での点光源とスポットライトの違い、照明を正しく出せないとき止まること。"
---
# ライティング

対数レンダリングでは、画面に描く位置と、光を計算する位置が違います。Omni は、この 2 つを混ぜません。光・影・反射は**写像前の物理の位置**(論理空間)で計算し、正しく照らせない描き方では**絵を出さずに止めます**(Fail Closed)。

## カメラだけを動かして光の減衰を確かめる

球が同じ光源に照らされたまま遠ざかるとき、光源までの距離は一定です。変換のどこでその距離が保たれるか、図と実際の生成コードを照合できます。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit" title="カメラだけを動かして光の減衰を確かめる" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=Lit)

## 目的

遠くの物を縮めて描いても、標準の Unity と同じ明るさ・影・反射で見えるようにすることです。

![描画空間の位置 p′ = û·F(d) と、物理の位置 p = û·d は等しくない。ラスタライズは p′、光・影・反射は p を使う。](../../Shared/Diagrams/lighting-evaluation-space.svg)

- 左(青)が、画面に描く位置です(描画空間、写像後)。どこに見えるか、どちらが手前かを決めます。
- 右(橙)が、光の計算に使う位置です(論理空間、写像前)。明るさ・影・反射、ライトからの距離を決めます。

縮めた後の位置で光を計算すると、ライトからの距離が変わって明るさが変わり、影の向きや長さが変わり、反射がずれます。しかも一見もっともらしく見えます。そのため Omni は、シェーダーへ描く位置とは別に物理の位置の情報(Physical Lighting Data)を渡します。

## 使う場面

- 遠くの点光源・スポットライト・恒星の光で、近くの物を照らすとき。
- 影を落とす物と受ける物が、原点から遠い場所にあるとき。
- Light Probe・APV・Lightmap・Reflection Probe を使うとき(それぞれ[Light Probe・APV・Lightmap](light-probes.md)を見てください)。

## 操作

照明を対数向けに切り替える操作はありません。Omni Manager で「対数レンダリング」を選ぶと、対数版のシェーダーが物理の位置を受け取る形で作られます([Omni Manager](omni-manager.md))。利用者が決めるのは、次の 2 つです。

1. URP の Renderer の Rendering Path を **Forward+** にします(下の「Forward と Forward+」)。
2. ベイクする Lightmap・Light Probe・Reflection Probe は、原点の近く(安全域 1 万 m の内側)に置いた配置で焼きます。Unity のベイクは `float` の位置で計算するので、遠い場所で焼くと位置が丸まって光や影がずれます。

## Forward と Forward+

| Renderer | メインライト | 点光源・スポットライトとその影 |
| --- | --- | --- |
| Forward+ | 当たる | 当たる |
| Forward | 当たる | 一括描画(Scene BRG)の物体には当たらない |

Forward は追加ライトを「物体ごとのライト一覧」で渡します。一括描画(BatchRendererGroup)の物体にはその一覧がありません。**これは標準の URP の制限で、Omni 固有ではありません。** Omni を通さない素の BatchRendererGroup でも、Forward では点光源とスポットライトの寄与が 0 になることが、検証で確かめられています(Unity `6000.6.4f1`、URP 17.6。検証 Scene `Verification/Fixtures/Lighting/ForwardLightingPaths.unity`)。

Omni は、Forward のカメラがあるあいだ、一括描画を止めて通常の描画で描きます。通常の描画では追加ライトが当たるので、間違った照明は出しません。ただし、通常の描画は反射と Light Probe の選び方が標準とずれることがあります。詳しい選び方は [Forward と Forward+](forward-and-forward-plus.md) を見てください。

## 検証用 Scene

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

`Assets/Developer/Verification/Core/Examples/` に、標準・対数・CPU の参照を並べて比べる Scene があります。

| Scene | 見るもの |
| --- | --- |
| `Lighting_Forward`、`Lighting_ForwardPlus` | 主光源と追加ライトが作る陰影(Renderer 経路ごと) |
| `Lighting_PointLightFarFromOrigin` | 原点から 3 億 2,000 万 m で、床に当たる点光源の光 |
| `Lighting_DistantPointAndSpot` | 3 km 先の点光源と 20 km 先のスポットライトによる壁の色 |
| `Lighting_DistantStarlight` | カメラ範囲の外にある恒星の光が、壁と地面を照らすか |
| `Lighting_RealTimeShadow`、`Lighting_VirtualShadowDistance` | リアルタイムの影、カスケード影の限界([シャドウ](shadows.md)) |
| `Lighting_LightmapAndProbes`、`Lighting_BakedRoom` | ベイクした照明と Light Probe |
| `Lighting_SpecularAndProbeReflections`、`Lighting_OverlappingReflectionProbes` | 鏡面反射と Reflection Probe |
| `Lighting_SixWay` | Six-Way Lit の照明 |

この表は、Scene の用途の説明です。各 Scene の比較結果の数値は、このページには載せていません。

## 設定項目

照明のためだけの設定項目は、対数レンダリング側にはありません。関係する設定は次のとおりです。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| URP の Renderer の Rendering Path | 追加ライトの渡し方 | プロジェクトの設定 | Forward、Forward+(Deferred、Deferred+ は未対応) |
| ベイクの位置 | Lightmap・Probe を焼く配置 | プロジェクトの配置 | 原点の近く(安全域 1 万 m の内側)を勧める |

## 設定を変えたときの結果

- Rendering Path を Forward から Forward+ に変えると、一括描画の物体にも点光源・スポットライトとその影が当たります。
- Deferred または Deferred+ の Renderer が 1 つでもあると、`RadialCamera` を含む Scene の Player のビルドが止まります([ビルド](build.md))。

## 照明を正しく出せないとき(Fail Closed)

| 場面 | Omni がすること |
| --- | --- |
| 物理の位置を渡せない描き方(Lit) | 照明を出さない。VFX の URP Lit では、対数用の写しを使わず、理由を出して止まる |
| 変換できないシェーダー | 黄色と黒の斜線(診断表示)で描く |
| Deferred の Renderer がある | Player のビルドを止める |

もっともらしい絵が出ていると、間違いに誰も気づけません。はっきり止まるほうが、原因を探して直せます。

## ほかの機能との関係

- 照明の空間をそろえる部品は [Light Probe・APV・Lightmap](light-probes.md) にあります。`OmniLightingSpace` は、いまは検証用の Scene と開発用のコードだけが使っています。製品の描画は読みません。
- 影は [シャドウ](shadows.md)、霧は [Fog](fog.md) です。
- 技術的な背景は[ライティングを評価する空間](../05_TechnicalReference/lighting-space.md)と[Fail Closed の方針](../05_TechnicalReference/fail-closed.md)にあります。

## 注意

- Forward のとき、物体ごとの Reflection Probe と Light Probe の選び方が標準とずれることがあります(通常の描画で描くため)。
- 地球のデモは URP のライトではなく、専用の空の計算で地表を照らします。これはデモの作りで、通常の照明の使い方ではありません。
- 照明の機能ごとの対応表は、まだ整っていません。上の検証用 Scene で確かめられるものだけを書いています。確かめていないものは「未検証」です。

## 関連

- [Light Probe・APV・Lightmap](light-probes.md)
- [シャドウ](shadows.md)
- [Forward と Forward+](forward-and-forward-plus.md)
- [描画と照明の症状](../Support/Troubleshooting/rendering-and-lighting.md)
- [対応表](../Support/Compatibility/index.md)
