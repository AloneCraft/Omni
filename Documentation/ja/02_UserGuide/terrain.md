---
id: guide.terrain
status: draft
description: "Unity の Terrain を対数レンダリングで描く仕組み(保存しない patch)、4 レイヤーまでの制限、5 レイヤー以上のときの表示、木・草(detail)の扱いと、うまく表示されないときの確かめ方。"
---
# Terrain と草木

Unity の Terrain(地形)の地表を対数レンダリングで描く方法と、木・草の扱いを説明します。

## 地表と木を別々に確認する

手前の地形が描けていても、その上の木や影まで変換できたとは限りません。撮影例で見る対象を分け、地表・樹木・detail の順に確認します。

![地表と木を別々に確認する](../../Shared/Images/terrain-near.webp)

## 目的

Terrain を、標準の URP と同じ見た目のまま、対数レンダリングのカメラで描くことです。標準の Terrain の地表は、頂点の写像を解釈できません。そこで Omni は、地表を「保存しない Mesh の小片(patch)」で描きます。

## 使う場面

- 大きな Terrain を、対数レンダリングの Scene に置くとき。
- Terrain に木や草を植えて、対数レンダリングで見せるとき。
- Terrain が表示されない、または地表だけ出て木や草が出ないとき。

## 操作

1. Terrain の Material(Terrain Lit)を使う Scene を開きます。
2. Omni Manager で「対数レンダリング」を選び、適用します。Terrain の Material が対数版へ切り替わります。標準の Unity が持つ既定の Terrain の Material は書き換えられないので、`Assets/Radial` に管理用の写しが作られます。
3. 木や草(detail)を持つ Terrain には、植生用の対応表(`RadialTerrainVegetationBinding`)が自動で付きます。木の Prefab と Mesh の草が使う Material の対数版が、`Assets/Radial/TerrainVegetation` に作られます。元の Terrain Data・Prefab・Material は変わりません。
4. `RadialCamera` のあるカメラで確かめます。

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

検証用の Scene として `Assets/Developer/Verification/Core/Examples/Terrain_Vegetation.unity` と、Terrain のシェーダーごとの Scene(`Shader_13_TerrainLit`、`Shader_14_TerrainLitAdd`、`Shader_15_TerrainLitBase`、`Shader_16_TerrainLitBasemapGen`)があります。この Scene で見た結果の数値は、このページには載せていません。

## 地表(patch)

- Terrain Data が常に正本です。patch は描画のための派生物で、Scene にも資産にも保存しません。
- 地表を描く Material が対数に対応しているとき、Omni は patch で地表を描きます。
- 標準の Terrain の地表は、すべての patch を作り終えたあとだけ隠します。patch を作れなかったときは、標準の Terrain の表示が残ります。
- 高さ(Heightmap)や穴(Holes)を変えると、変更範囲に重なる patch だけが、次の描画で作り直されます。穴は、その四角形の三角形を出さないことで表します。
- patch は Terrain の外で描くので、地表のシェーダーが読む制御のテクスチャとレイヤーの値(`_Control`、`_Splat0` 〜 `_Splat3`、タイリングなど)を、Omni が Terrain Data から写します。
- Shader Graph の地形(Terrain Lit)では、対数のカメラが描く間、Terrain の Base Map Distance を使わず、遠い所も同じ Graph で描きます。Base Map Distance より遠い所を描く URP のシェーダーは、写像をしないためです。Terrain の設定の値は変わりません。
- 写像をしないカメラ(`RadialCamera` の無いカメラ、平行投影など)が描く間は、そのカメラの間だけ patch を隠して、標準の Terrain を描きます。

## 4 レイヤーまでの制限

patch は、地表の基本の Pass が 1 回で描く**4 レイヤーまで**を描きます。5 枚目以降のレイヤーは、標準の Terrain では追加の Pass(Terrain Lit Add)で重ねますが、patch はこれを描きません。

一部のレイヤーが欠けた絵を出さないために、**5 レイヤー以上の Terrain は patch を作らず、標準の Terrain を表示します**。この間は対数の写像が掛かりません。対数で描きたいときは、Terrain のレイヤーを 4 枚以下にします。

## 木と草

木と草(detail)は、地表とは別の経路で描きます。Terrain Data から、保存しない描画物を作ります。

| 対象 | 扱い |
| --- | --- |
| 木(Tree) | Prefab の Mesh と Billboard の LOD を、描画物として作る。表示の距離は Terrain の Tree Distance に従う |
| Mesh の草(detail)。「Use GPU Instancing」が入 | Prefab の Material の対数版で、1 株ずつの位置・向き・大きさを使って描く。物の位置を使うシェーダー(距離で縮む草、風など)も、標準の URP と同じように動く。Detail Distance と Density に従う。地形が原点から遠く、Unity の座標では正しく描けないときは、patch ごとにまとめて描く。このとき、物の位置を使うシェーダーの見た目は変わる |
| Mesh の草(detail)。Render Mode が Grass | Prefab の Material の対数版で、patch ごとにまとめて描く。Detail Distance と Density に従う |
| Mesh の草(detail)。「Use GPU Instancing」が切で、Render Mode が Vertex Lit | 標準の URP と同じ小物用のシェーダー(`TerrainDetailLit`)の対数版で描く。標準と同じく、Material の主テクスチャだけを使い、影を落とさず、つや・凹凸・切り抜き・Material の色は使わない。それらが要るときは、「Use GPU Instancing」を入れる |
| テクスチャの草・Billboard の草 | Omni の草用のシェーダー(`Omni/RadialTerrainGrass`)で描く。風・波打ち・Billboard の展開・Alpha Clip・両面に対応する。URP の Fog も効く。影は受けるだけで、落とさない。テクスチャの草は 1 株を十字の板 2 枚で描くので、標準の URP(1 枚)より多く見える |

- 対数版の Material を作れない木や草は、**その種類(prototype)だけ**を除いて描きます。ほかの植生は描かれ、除いた理由が Console に `[Omni] Terrain vegetation was partially prepared:` で出ます。
- 対数レンダリングへ切り替えずみの Scene は、Omni Manager で切り替え直すまで、小物を前の Material で描きます。
- 植生用の対応表が無い、または Terrain Data が変わって古いときは、そのカメラの描画の間だけ、標準の木と草(`drawTreesAndFoliage`)を隠し、Console に警告を出します。Omni Manager で切替をやり直すと、対応表が付き直されます。
- 実描画での確認は、`Terrain_Vegetation` で行う作りです。Material の変換ができたことは、実描画や Player の受入済みを意味しません。

## 設定項目

Terrain 専用の Omni の設定項目は、Inspector にはありません。使う項目は Unity の Terrain のものです。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Terrain Layers の数 | 地表に重ねるレイヤー | Terrain の設定 | 4 まで(5 以上は標準の Terrain 表示) |
| Tree Distance | 木を描く距離 | Terrain の設定 | Unity の Terrain の範囲 |
| Detail Distance、Detail Density | 草を描く距離と密度 | Terrain の設定 | Unity の Terrain の範囲 |
| `RadialIdentityWarp`(任意) | 写像を恒等にして描く | 付けない | 付ける / 付けない |

## 設定を変えたときの結果

- レイヤーを 5 枚以上にすると、patch が作られず、標準の Terrain の表示になります。4 枚以下へ減らすと、patch で描かれます。
- Detail Distance や Tree Distance を変えると、植生が見える距離が変わります。
- `RadialIdentityWarp` を Terrain に付けると、写像を行うカメラでも、その Terrain を対数版のシェーダーのまま、写像を恒等にして描きます。標準の URP・対数の恒等・対数を、同じカメラ・同じフレームで並べて比べるための印です。恒等の Terrain は patch を作らず、実際の Transform で描きます。

## ほかの機能との関係

- Terrain の Material は、ほかの Material と同じく、対数への切替が対数版へ切り替えます([Omni Manager の Material](omni-manager-materials.md))。
- Terrain のシェーダー(Terrain Lit など)を Mesh Renderer に割り当てた場合は、一括描画(Scene BRG)で、入力を変換した Material で描きます([Scene BRG](scene-brg.md))。
- SpeedTree の木は Scene BRG に載らず、通常の描画で描きます([Scene BRG](scene-brg.md))。
- 影は[シャドウ](shadows.md)を見てください。

## 注意

- `Omni.Logical.Transform` の下にある Terrain の Material が対数に対応していないとき、その Terrain は `RadialCamera` では表示されません(Console に警告が出ます)。先に Omni Manager で切り替えてください。
- 対数に対応した Terrain の Material を持つ Terrain は、標準の Scene View では隠されます(Console に案内が出ます)。対数の Scene View へ切り替えてください。
- patch の LOD(距離に応じた切替)の有無は、このページを書いたときに確かめていません(未検証)。
- Terrain を Player で使うときの受入は、このページでは確かめていません(未検証)。

## 関連

- [Omni Manager の Material](omni-manager-materials.md)
- [Scene BRG](scene-brg.md)
- [シャドウ](shadows.md)
- [制限事項](limitations.md)
- [描画と照明の症状](../Support/Troubleshooting/rendering-and-lighting.md)
