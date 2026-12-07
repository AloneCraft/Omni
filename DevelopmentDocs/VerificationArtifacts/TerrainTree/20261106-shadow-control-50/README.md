# Terrain の木と影の対照

Fantasy Kingdom の Pine を Terrain に１本配置し、標準近距離、Omni近距離、Omni共通巨大座標 1e21 を撮影した。各条件で木のあり／なしと太陽の影のあり／なしを組み合わせ、木に依存する影の寄与を差の差で数えた。影なしは診断用の対照であり、提出する木あり画像では影を有効にしている。元の距離と影に戻した画像は、各条件とも RGB差 > 16 が０画素だった。

| 条件 | 木に依存する影の寄与（RGB差の差 > 2） |
| --- | ---: |
| 標準近距離 | 2,477画素 |
| Omni近距離 | 1,415画素 |
| Omni共通1e21 | 1,415画素 |

影の寄与の画素数は対象の存在を確認する指標で、標準とOmniの影の誤差画素数ではない。標準とOmniは別プロセスで撮影したため、風の時刻差などもあり得る。Omni近距離と巨大座標の木あり画像は RGBA 全画素が一致した。

ただし、標準ではTerrainがチェック柄、Omniでは暗い単色として描かれており、両画像の RGB差 > 16 は69,689画素ある。この fixture の TerrainData は TerrainLayer を設定していないため、標準のチェック表示が未設定用の代替表示か、また Omni 側に描画不具合があるかは未確定。TerrainLayer を持つ実際の地形へこの結果を拡張しない。実際の TerrainLayer を用いた対照と、レイヤーなし条件の扱いを確認する。

原画像・対照・テストXMLのハッシュは [provenance.json](provenance.json)、実行結果は [comparison.json](comparison.json)。`SpeedTreeObservationTests.Native` と `SpeedTreeObservationTests.Radial` は各１件合格し、入力は復元された。１本の木の限定試験で、LOD 遷移、Player、全サンプルの合格は示さない。
