---
id: guide.fog
status: draft
description: "URP の Fog が対数描画でどの距離で計算されるか。変換した Shader が、標準と同じ式に物理の位置を入れること、確かめた範囲、全画面の霧の使い方。"
---
# Fog

標準の URP の Fog(Lighting ウィンドウの Environment で設定する霧)は、対数描画(Radial)でも使えます。ただし、霧の強さを**どの距離で**計算するかは、Shader の種類で違います。このページは、実装を読んで確かめたことと、確かめていないことを分けて書きます。

## 目的

- 霧が、標準の URP と同じ設定(Mode、Color、Start、End、Density)で、同じ距離の感覚で効くかを知る。
- 全画面の霧(Full Screen Pass と Fullscreen の Shader Graph)を、対数描画で使う方法を知る。

## 使う場面

- 標準の Scene を対数描画へ切り替えたあとで、霧の濃さが変わったと感じるとき。
- 全画面の霧を、遠くの天体や景色にも効かせたいとき。

## 霧の距離がどの空間で決まるか

標準の URP の Fog は、カメラから見た**奥行き**(カメラの前方向に沿った距離。視線までの直線距離ではありません)から、Near を引いた値で計算します。Linear なら Start と End、Exponential なら Density が、この値に効きます。

対数描画では、物体の位置は写像後(描画空間)で描かれます。霧を写像後の奥行きで計算すると、遠くの霧が標準より薄く見えます。写像後の奥行きは、遠いほど縮むからです。そこで、Omni は、Shader の種類ごとに、次のようにします。

| 経路 | 霧を計算する位置 | 状態 |
| --- | --- | --- |
| 変換した URP Lit(Forward)、Simple Lit、Unlit、Baked Lit | 画素ごとに、**物理(写像前)の位置**から計算する | 試験で確認。300 m 先の板を、正面と横 40 度、Linear と Exponential Squared で撮り、標準の URP と同じ色になりました |
| Terrain のテクスチャの草・Billboard の草 | 画素ごとに、**物理の位置**から計算する | 試験で確認。草の Shader を 300 m 先の板に付け、正面と横 40 度、Linear・Exponential・Exponential Squared で、標準の URP Simple Lit と同じ色になりました。Terrain に植えた草の画面では未検証 |
| 変換した URP Terrain Lit、SpeedTree 8、SpeedTree 7 | 画素ごとに、**物理の位置**から計算する | 実装で確認。画面では未検証 |
| 変換した URP Particles Lit、Particles Simple Lit、Particles Unlit | 画素ごとに、**物理の位置**から計算する | 実装で確認。画面では未検証 |
| Shader Graph の Fog ノード | 物理の world 位置と View 行列から計算する(URP 標準の関数) | 実装の記述から読み取ったもの。遠距離の実画面では未検証 |
| 全画面の Graph(Fullscreen)が Scene Depth から計算する霧 | Scene の深度を物理の距離へ戻してから計算する | 実装で確認。下の「全画面の霧」を読んでください |

URP 17.7 の標準のシェーダーは、霧を画素ごとに、画素の深度から計算します(URP の `BlendDistanceFog`)。Omni が変換したシェーダーは、写像後の深度の代わりに、物理の位置から求めた奥行きを、同じ霧の式へ渡します(URP の `BlendDistanceFogFromEyeDepth` など)。

次の図は、同じ大きさの柱を 4 本、いろいろな距離に立てて、霧の濃さを比べるものです。上のグラフは、柱までの実際の距離(横軸)と、霧の濃さ(縦軸)を表します。グラフの番号を左右に動かすと、柱の距離が変わります。下の 3 つの絵は、同じ 4 本の柱を、標準の URP、Omni が変換した対数の Shader、写像後の奥行きを使った場合の霧で描いたものです。標準と Omni は、霧の式へ「柱までの実際の距離」を渡すので、同じ薄れ方になります。写像後の奥行きは遠くでも小さいので、そのまま使うと遠い柱に霧がかかりません。この図は、同じ式で描いた絵で、実際の Shader は動かしていません。

<iframe class="omni-interactive" src="../../Shared/Interactive/fog-space/index.html" title="標準の霧と、対数の霧を、同じ設定で比べる" loading="lazy" height="720"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/fog-space/index.html)。

## 操作

### 標準の Fog を使う

1. Window > Rendering > Lighting を開き、Environment タブの Fog をオンにします。
2. Mode(Linear、Exponential、Exponential Squared)、Color、Start・End(Linear)、Density(Exponential 系)を、標準の URP と同じように設定します。距離の単位は、物理(写像前)のメートルです。
3. Scene View と Game View で、標準レンダリングと対数レンダリングの見え方を比べます。

### 全画面の霧を使う

1. Fullscreen の Shader Graph で、Scene Depth ノードを使って霧を作ります。
2. Renderer の Full Screen Pass Renderer Feature に、その Material を割り当てます。
3. 対数レンダリングへ切り替えます。Omni が、Graph を対数用へ変換します。Scene Depth ノードが読む深度は、写像後の深度から物理の距離へ戻されます。
4. 遠くまで霧を効かせたい Scene では、RadialCamera の論理 Far Clip(`farClip`)を、霧を止めたい距離へ設定します(次の節)。

## 設定項目

霧の項目は、標準の URP の設定です。Omni が足す設定はありません。対数描画で効く、Omni の設定は 1 つです。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Fog(Lighting ウィンドウ) | 霧の有無、Mode、Color、Start・End、Density | Unity の設定のとおり | Unity の設定のとおり |
| RadialCamera の論理 Far Clip(`farClip`) | 全画面の霧などが Scene Depth を読むときの、遠くの面の距離(m、論理空間)。何も描かれていない画素(空など)は、この距離にあるものとして読まれる | 約 3.96×10²⁸ m(表せる最大の値で、実質的に無制限)。Omni Manager が自動で付けたときは、元の Camera の Far | 論理 Near Clip より大きい値 |

## 設定を変えたときの結果

- **論理 Far Clip を既定のままにする**: Scene Depth の「遠くの面」が非常に遠くなります。深度を 0 から 1 にした値(Linear01 Depth)は、遠くの面に対する割合なので、ほぼすべての画素で 0 に近くなります。霧の濃さを Linear01 の深度で決める Graph は、ほとんど霧が出ません。
- **論理 Far Clip を、霧を止めたい距離へ設定する**: Linear01 の深度が、その距離に対する割合になります。標準の URP で Camera の Far を設定したときと同じ感覚で、霧を作れます。何も描かれていない画素は、いちばん奥(この距離)として扱われます。
- **Eye 深度(メートル)で霧を作る Graph**: 論理 Far Clip の影響を受けません。物理の距離が、そのまま使われます。

## ほかの機能との関係

- **Depth Fade**: Scene Depth を読む点が同じです。物体の Graph と全画面の Graph の違いは、[Depth Fade](depth-fade.md) を読んでください。
- **View Scale と Near・Far**: 論理 Far Clip は、カリング(遠くを描かない範囲)にも効きます。[View Scale と Near・Far](../05_TechnicalReference/view-scale-and-clipping.md) を読んでください。
- **Shader の種類**: 変換できる Shader と、できない Shader は、[Shader の変換](shader-conversion.md) を読んでください。

## 注意

- 上の表のうち「未検証」とした経路で、標準と霧の濃さが違うと感じたときは、その Shader を、物理の位置で霧を計算する Lit へ替えるか、全画面の霧を使ってください。
- 目が写像の中心にない描画(観察者のカメラ、Scene View の比較表示)での、全画面の霧の見え方は、確かめていません(未検証)。
- 開発側では、外部のサンプル Scene(Oasis)で、全画面の霧が標準に近い画になることを確かめた記録があります。この Scene は配布物に入っていないので、利用者の環境では再現できません。数値は載せません。
- 霧を含む Scene の画素ごとの一致を、配布物の検証用 Scene で確かめる手順は、まだ用意していません。

## 関連

- [Depth Fade](depth-fade.md)
- [Soft Particle](soft-particles.md)
- [ポストプロセスと Motion Vectors](post-processing.md)
- [深度バッファと深度の精度](../05_TechnicalReference/depth.md)
- [ライティングを評価する空間](../05_TechnicalReference/lighting-space.md)
- [トラブルシューティング](../Support/Troubleshooting/index.md)
