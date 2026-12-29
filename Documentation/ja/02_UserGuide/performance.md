---
id: guide.performance
status: draft
description: "対数描画で負荷に効く設定(Rendering Path、Scene BRG、Shader の variant、影)と、調べ方。実測していない数値は載せない。"
---
# パフォーマンス

このページは、対数描画(Radial)の負荷に効く設定と、負荷を調べる方法を説明します。**実測していない数値は載せません。** このページには、フレーム時間やメモリの実測値がありません。数値が要るときは、自分の Scene と機種で測ってください。

## 目的

- 負荷に効く設定を知り、先に確かめる順番を決められるようにする。
- 負荷の調べ方を知る。

## 使う場面

- 対数描画へ切り替えたあと、重くなったとき。
- Player Build が、Shader の variant の数で止まったとき。
- 影や一括描画の設定を決めるとき。

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=performance" title="どこに負荷が増えるか" loading="lazy" height="360"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/api-map/index.html?area=performance)。

## 負荷に効く設定

おもに、効き方の向きを書きます。速さを測って確かめたのは、対数描画の重ね描きと、Scene BRG の CPU の負荷だけです。

| 設定 | 効き方 | 根拠 |
| --- | --- | --- |
| URP の Rendering Path(Forward+ か Forward) | Forward のカメラがあるあいだは、Scene BRG(一括描画)が止まり、通常の描画になります。点光源とスポットライトを一括描画の物体に当てたいときも、Forward+ を使います | 実装と検証で確認([Forward と Forward+](forward-and-forward-plus.md)) |
| Scene BRG | 一括描画で、同じ Material の物体をまとめて描きます。SpeedTree は載りません(1 本ずつ描きます)。通常の描画では、物体ごとの CPU の処理がメインスレッドで動きます。1,000 個以上の物体では、Scene BRG のほうが CPU の負荷がずっと小さくなりました | 実装と、開発側の測定(同じ物体を 1,000 個と 1 万個)で確認([Scene BRG](scene-brg.md)) |
| Shader の variant の数(Player Build) | 変換した Shader は、元の URP の Shader のほかに、対数版と一括描画用の版が、最大で合計 3 本になります。variant の数は、URP の設定(下の表)で変わります。 | 開発側の variant の方針の記録。この記録は組み合わせの増え方を示すもので、数は載せません |
| 影(Directional の主光源) | Virtual Shadows は、ページ数と描き直しの設定で、負荷が変わります。置き場の既定は、深度 8192×8192 画素(256 MB)です | 設定の値から計算([シャドウ](shadows.md))。負荷は未計測 |
| ベイク(Lightmap、Light Probe) | ベイクした照明は、リアルタイムの光と影の計算を減らします。Unity の一般的な性質で、Omni で測った値ではありません | [Light Probe・APV・Lightmap](light-probes.md) |
| Depth Priming | 深度を書く全 Pass が同じ深度を書く作りなので、有効にしても、画素が欠けないようにしてあります。有効にしたほうが速いかは、未計測で、推奨はありません | 実装で確認(速さは未計測) |
| 対数描画そのもの | 対数描画は、画素ごとに写像を計算して深度を書きます。そのため、隠れる画素を GPU が先に捨てる処理(early-Z)が効きません。物が何枚も重なる場面で、標準より負荷が増えます | 実測([重ね描きの実測](../05_TechnicalReference/performance.md#重ね描きの実測))。普通の Scene での量は未計測 |

## Shader の variant

Player Build では、URP が、使う設定の組み合わせの数だけ Shader の variant(Shader の組み合わせ)を作ります。variant が多いと、ビルドの時間とメモリが増えます。Omni のビルドは、次の上限を超えると止まります。

| 上限 | 値 |
| --- | ---: |
| 1 つの Shader・Pass・段(頂点・画素)の variant の数(不要な組み合わせを除いた後) | 65,536 |
| ビルド全体の variant の合計 | 500,000 |

URP の設定のうち、variant の数に効くものと、効かないものは次のとおりです(Unity 6000.7.1f1、URP 17.7.0 の、ビルドの処理を読んだ結果です)。

| 効かない設定(品質レベルごとに違ってもよい) | 効く設定(品質レベルごとに違うと、和になる) |
| --- | --- |
| Render Scale、Upscaling(Point 以外)、影の解像度・距離・Cascade の数・bias、Soft Shadows の品質、MSAA、HDR の精度、Volume の値 | Soft Shadows の有無、追加ライトの影、Light Layers、Terrain Holes、LOD Cross Fade、Fast sRGB、Reflection Probe の Blending と Box Projection、APV、Rendering Path、Renderer Feature(SSAO、SSR、Volumetric Fog、Decal など。追加して有効にしてあれば、Volume で切っていても数に入ります) |

- ビルドの対象の、すべての品質レベルが参照する URP 資産と Renderer の、組み合わせの和が残ります。品質ごとの違いは、効かない設定で作ると、variant が増えません。
- Omni が足す keyword の数は、Shader ごとに 0 を目安にしています(例外は、3D の文字を描く Shader の `OMNI_TMP_MOBILE` と `OMNI_TMP_SCREEN_DERIVATIVES` です。使う Material がある組み合わせだけが残ります。Scene Color を読む不透明の Unlit の Shader Graph には `OMNI_GRAPH_FACE_PLANE` を足し、その Pass の variant が 2 倍になります)。
- Deferred の Renderer が 1 つでもあると、使っていなくても variant が増え、Omni のビルドが止まります([ビルドと環境の症状](../Support/Troubleshooting/build-and-platform.md))。

## 調べ方

1. **Scene BRG の状態を見る**: Omni Manager の一括描画(BRG)のタブで、一括描画が有効か、載っている Material の数、止まっている理由を見ます([Scene BRG](scene-brg.md))。
2. **Profiler を使う**: Unity の Profiler に、Omni のマーカーが出ます。名前は Omni. で始まります。主なものは次のとおりです。マーカーは、コードで定義されています。どのマーカーがどの条件で出るかを、すべて確認してはいません(未検証)。

   ```text
   Omni.Radial.Camera.Prepare            カメラの準備
   Omni.Radial.Culling                   カリング
   Omni.Radial.Render.Bindings           描画の値の設定
   Omni.Logical.Transform.World          Logical Transform のワールド変換
   Omni.Saturn.BRG.Culling               Scene BRG のカリング
   Omni.Saturn.BRG.InstanceWrite         Scene BRG の物体の値の書き込み
   ```

3. **Frame Debugger を使う**: 描画の呼び出しの数と、使われている Shader を見ます。
4. **標準と並べて測る**: 同じ Scene を標準レンダリングで測り、対数との差を見ます。Omni の Verification Hub と、Scene の比較の道具は、描画の一致を確かめるもので、速さを測るものではありません([Verification Hub](verification-hub.md))。

## 設定を変えたときの結果

- **Forward から Forward+ へ替える**: Scene BRG が使え、点光源とスポットライトが、一括描画の物体にも当たります。
- **品質レベルごとの違いを、効かない設定で作る**: variant が増えません。
- **Virtual Shadows の Pages Per Frame を下げる**: 1 フレームの負荷が下がります。かわりに、細かい影が出そろうまで遅れます([シャドウ](shadows.md))。

## ほかの機能との関係

- [Scene BRG](scene-brg.md)、[シャドウ](shadows.md)、[Forward と Forward+](forward-and-forward-plus.md) の設定が、負荷に直接効きます。
- 技術的な仕様(写像の計算の式)は、[パフォーマンスの技術仕様](../05_TechnicalReference/performance.md)にあります。

## 注意

- **このページに、フレーム時間、メモリ、variant の数の実測値はありません。** 開発側で測った値(特定の機種・Scene・版の記録)はありますが、利用者の環境へは当てはまらないので、載せません。
- Windows Player での、Virtual Shadows の負荷は、未測定です。
- WebGPU(Web)での負荷は、二枚の板だけの小さな場面を Edge で測っただけです。大量の物体では未測定です。
- 数値を載せるときは、機種、Unity と URP の版、Scene、測定の条件を一緒に書きます。

## 関連

- [Scene BRG](scene-brg.md)
- [シャドウ](shadows.md)
- [Forward と Forward+](forward-and-forward-plus.md)
- [Light Probe・APV・Lightmap](light-probes.md)
- [ポストプロセスと Motion Vectors](post-processing.md)
- [パフォーマンスの技術仕様](../05_TechnicalReference/performance.md)
- [トラブルシューティング: ビルドと環境の症状](../Support/Troubleshooting/build-and-platform.md)
