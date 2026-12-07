# Terrain に配置した木の距離と巨大座標

Unity 6000.6.6f1、URP 17.6.0、Direct3D 12。TerrainData に Fantasy Kingdom の Pine を１本配置し、標準近距離、Omni近距離、Omni共通巨大座標 1e21 の順に撮影した。各条件で `Terrain.treeDistance` を通常値→０→通常値へ変え、木の有無と復帰を `RenderPipeline.SubmitRenderRequest(StandardRequest)` で観測した。太陽の影は設定上有効である。

| 条件 | 木ありと距離外の差（RGB差 > 16） | 復帰後との差（同） |
| --- | ---: | ---: |
| 標準近距離 | 5,747 | 0 |
| Omni近距離 | 4,547 | 0 |
| Omni共通1e21 | 4,547 | 0 |

この値は木が実際に描かれ、距離変更で消えることの確認であり、標準とOmniの画素誤差ではない。Omni近距離と巨大座標の木あり画像は RGBA 全画素一致。影は有効だが、影だけを除いた画像を撮影していないので影の存在はこの試験では独立に確認していない。

各フォルダーの `*-0.png` が木あり、`*-1.png` が距離外、`*-2.png` が復帰後。原画像、テストXML、候補のハッシュと結果を [provenance.json](provenance.json)・[comparison.json](comparison.json) に残す。`SpeedTreeObservationTests.Native` と `SpeedTreeObservationTests.Radial` は各１件合格し、専用コピーの入力は復元された。

１本の木・１つの表示距離を扱った限定試験である。LOD遷移、BillboardRenderer、影のみの差、Player、大量描画や全サンプルの合格は示さない。正規配布Coreの置き換えもしていない。
