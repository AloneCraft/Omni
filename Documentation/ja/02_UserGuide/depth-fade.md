---
id: guide.depth-fade
status: draft
description: "Shader Graph の Scene Depth ノードを使う表現(水の縁の透明、交差の強調など)が対数描画でどう扱われるか。物体の Graph と全画面の Graph の違い、使い方、確かめていない範囲。"
---
# Depth Fade(Scene Depth を使う表現)

Shader Graph の **Scene Depth** ノードで、画面に描かれた物体までの距離を読み、自分の面との距離の差で見た目を変える表現があります。水の縁を透明にする、物体との交差を光らせる、などです。対数描画(Radial)では、Omni が、Scene Depth の値を**物理(写像前)の距離**へ戻します。ですから、標準の URP と同じ作り方のまま使えます。

## 接触部分の透明度を調べる

自分の面と背後の面を同じ距離だけ動かします。透明度まで変わるなら、比較に使った二つの深度とフェード幅が同じ単位かを確認してください。

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=fade" title="接触部分の透明度を調べる" loading="lazy" height="585"></iframe>

[図を別のタブで開く](../../Shared/Interactive/rendering-examples/index.html?case=fade)

## 目的

- Scene Depth を読む Graph を、標準の URP と同じ作り方で使えるようにする。
- 写像後の深度(遠いほど縮んだ値)をそのまま使って、水が透明になりすぎる、反射が消える、などの誤った結果が出るのを防ぐ。

## 使う場面

- 水面や、半透明の面の縁を、後ろの物体との距離で薄くする(Depth Fade)。
- 物体の交差した線を光らせる。
- 全画面の効果(霧、モーションブラー、被写界深度)で、画素ごとの距離を読む。

## 仕組み

対数描画では、深度バッファに入っている値が、**写像後**(描画空間)の深度です。一方、Graph の中の位置(Position、Screen Position)は、**物理(写像前)**の値です。2 つをそのまま比べると、差が写像で縮んでいるので、結果が誤ります。

Omni は、Graph を対数用に変換するとき、Scene Depth ノードと、Custom Function の中の `SampleSceneDepth` を、次の処理に置き換えます。

1. 同じ画素の、写像後の深度から、写像後の位置を作る。
2. 写像は視線の向きを変えないので、同じ画素の視線の上で、逆写像して物理の位置へ戻す。
3. 戻した位置から、物理の深度を作って、返す。

実装は `RadialWarpNode.hlsl` の `OmniRadialGraphPhysicalSceneDepth` です。何も描かれていない画素(深度が奥の限界の画素)は、値をそのまま返します。

## 物体の Graph と全画面の Graph の違い

| | 物体の Graph(Lit、Unlit) | 全画面の Graph(Fullscreen) |
| --- | --- | --- |
| Scene Depth の値 | 物理の距離へ戻される。Camera の `_ZBufferParams`(Camera の Near と Far)で符号化するので、標準の URP と同じ式で読める | 物理の距離へ戻される。符号化は、論理 Near と論理 Far を基準にする(遠くの天体の深度が範囲の外になるのを避けるため) |
| 画素ごとの深度の出力 | Graph からは出せない(URP の Lit・Unlit の Graph に、深度を出すブロックがない)。深度は、描いたメッシュの面から、Omni が写像して書く | Depth Write を有効にすると、Eye、Linear01、Raw のどれかの深度を書ける。Graph が書いた物理の深度は、Omni が写像後の深度へ直す |
| 置き換えが効く Pass | 色(Forward)の Pass など、Scene Depth を要求する Pass | Fullscreen の Pass |
| 置き換えが効かない Pass | ShadowCaster、Meta、Decal の Projector | なし |

全画面の Graph では、論理 Far Clip の設定が、Linear01 の深度と、何も描かれていない画素の距離に効きます([Fog](fog.md))。

## 操作

### 水の縁を薄くする(Depth Fade)

1. Shader Graph で、Surface Type を Transparent にした Lit(または Unlit)の Graph を作ります。
2. **Scene Depth** ノード(Sampling Mode: Eye)と、**Screen Position** ノード(Mode: Raw)の W 成分を、Subtract ノードで引きます。Scene Depth(後ろの物体までの距離)から、自分の面までの距離を引く形です。
3. 結果を、薄める距離(メートル)で割り、Saturate で 0 から 1 に収めます。これを Alpha(または色)に掛けます。
4. 使う Camera(または URP の設定)で、Depth Texture をオンにします。
5. 対数レンダリングへ切り替えます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。Omni が、Graph を対数用に変換します。
6. Omni Manager のシェーダータブで、この Graph の警告を確かめます。

この作り方は、標準の URP の定番の作り方です。Omni で変える所はありません。薄める距離は、物理(写像前)のメートルで効きます。

### 全画面の効果で使う

1. Fullscreen の Shader Graph を作り、Scene Depth ノードで画素ごとの距離を読みます。
2. Renderer の Full Screen Pass Renderer Feature に、その Material を割り当てます。
3. 対数レンダリングへ切り替えます。Omni が、Graph を変換し、Scene Depth の値を物理の距離へ戻します。

見本は、検証用 Scene `GraphEffect_FullscreenDepth`(全画面の光線追跡で描いた球と輪が、床・柱・箱のメッシュと深度で交わる)です。

## 設定項目

Depth Fade に、Omni の設定項目はありません。次の設定は、標準の URP の設定です。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Scene Depth ノードの Sampling Mode | Eye(距離をメートルで)、Linear01(0 から 1)、Raw(深度バッファの生の値) | Shader Graph の設定のとおり | Eye、Linear01、Raw |
| Camera の Depth Texture | Scene Depth を読むために要る | Camera の設定のとおり | オン・オフ |
| RadialCamera の論理 Far Clip(`farClip`) | 全画面の Graph で、Linear01 の基準と、何も描かれていない画素の距離を決める | 約 3.96×10²⁸ m(実質的に無制限) | 論理 Near Clip より大きい値 |

## 設定を変えたときの結果

- **Sampling Mode を Raw にする**: 物体の Graph では、Camera の Near と Far で符号化した値(標準の URP と同じ式で距離へ戻せる値)になります。全画面の Graph では、論理 Near と論理 Far で符号化した値になります。生の値を、色として表示するだけの効果は、対象外です(深度バッファの生の値の見え方は、対数描画で変わります)。
- **Linear01 を使う(全画面の Graph)**: 論理 Far Clip を既定のままにすると、ほとんどの画素で 0 に近い値になります。距離で決まる効果を作るときは、論理 Far Clip を設定するか、Eye を使います。

## ほかの機能との関係

- **Soft Particle**: 同じ考え方(深度を物理の距離へ戻す)を、VFX Graph の Soft Particle にも使っています([Soft Particle](soft-particles.md))。
- **Decal**: Decal の Projector は、この置き換えの対象外で、別の方法で受け面の位置を復元します([Decal](decals.md))。
- **Shader Graph の変換**: Graph の変換の範囲と、警告の読み方は、[Shader Graph](shader-graph.md) を読んでください。
- **ポストプロセス**: 深度を読む標準の効果(SSAO など)は、[ポストプロセスと Motion Vectors](post-processing.md) を読んでください。

## 注意

- **物体の Graph では、深度を出せません。** 殻のメッシュに光線追跡で中身を描く効果(ブラックホール、体積の星雲)は、殻の面の深度で前後が決まります。殻の中で中心より奥にある物体は、本来は隠れるはずなのに、隠れません。殻をほかの物体と重ならない大きさにするか、全画面の Graph を使ってください。
- **Scene Depth を要求しない Graph**では、置き換えは入りません。Graph に Scene Depth ノードを置いて、深度テクスチャを要求させてください。Custom Function の中で `SampleSceneDepth` を呼ぶだけでは、深度テクスチャが要求されません。
- **正投影のカメラ**では、置き換えは働かず、深度は元の値のままです。
- **目が写像の中心にない描画**(観察カメラ、Scene View の比較表示)での、物体の Graph の Scene Depth は、実装では対応しています(目の位置のずれを補正して戻す)が、確かめていません(未検証)。
- **安全域(10 km)より遠い物体で、Transform ノードの行列を使う Graph** が正しく描かれるかは、確かめていません(未検証)。
- **Scene Color ノード**と、Custom Function の中身は、静的な検査も警告もありません。使うなら、遠距離の実画面で確かめてください。

## 関連

- [Soft Particle](soft-particles.md)
- [Fog](fog.md)
- [Shader Graph](shader-graph.md)
- [Decal](decals.md)
- [ポストプロセスと Motion Vectors](post-processing.md)
- [深度バッファと深度の精度](../05_TechnicalReference/depth.md)
- [Shader Graph を作るとき(開発者ガイド)](../04_DeveloperGuide/shader-graph.md)
