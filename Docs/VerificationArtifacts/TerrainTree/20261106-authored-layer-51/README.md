# 実 TerrainLayer を使う地面と木の比較

実サンプルの `Blockout_Grass_A.terrainlayer` とそのテクスチャを、検証用 TerrainData の１レイヤーとして使用した。Unity 6000.6.6f1、URP 17.6.0、Direct3D 12。Pine １本、太陽の影、標準近距離、Omni近距離、Omni共通巨大座標 1e21 を撮影した。標準とOmniは別プロセスである。

木ありと距離外の RGB差 > 16 は標準 5,567、Omni近距離 5,420、巨大座標 5,420 画素。木のあり／なしと影のあり／なしの差の差 > 2 はそれぞれ 2,439、2,372、2,372 画素だった。距離と影を戻した画像の差は各条件とも RGB差 > 16 が０。`SpeedTreeObservationTests.Native` と `SpeedTreeObservationTests.Radial` は各１件合格し、入力は復元した。Omni近距離と巨大座標の画像はRGBA全画素一致した。

**Terrain 表面の標準対Omniの見た目は未解決。** 標準の地面はOmniより明るく、木あり画像の RGB差 > 16 は18,192画素、最大差32 / 255。木を距離外にした画像でも18,227画素、最大差32である。別プロセスのため、この数値だけで原因やすべての画素差が地面由来とは断定できない。風以外の照明・マテリアル・Shader条件を同一プロセスで切り分ける。

[標準の原画像](native-near/native-near-terrain-tree-0.png) · [Omniの原画像](radial-near/radial-near-terrain-tree-0.png) · [巨大座標の原画像](radial-huge/radial-huge-terrain-tree-0.png) · [ハッシュと比較](provenance.json) · [実行結果](comparison.json)。影なしは存在確認用の対照であり、提出画像の影は有効にしている。１シーンの結果であり、Player、一般のLODや全サンプルの受入ではない。
