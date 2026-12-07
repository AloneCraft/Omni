# SpeedTreeの影用投影を分離した候補の4条件

Unity 6000.6.6f1、URP 17.6.0、Direct3D 12、960×540。Fantasy Kingdomの木3本と太陽の影を、Height Fog、Cubemap Fog、SSAOを有効にしたまま `RenderPipeline.SubmitRenderRequest(StandardRequest)` で撮影した。木の位置は以前と同じ `(-7,0,6)`、`(0,0,6)`、`(7,0,6)`。シーン再読込後とPlayModeのLogical座標で確認した。PNGはUnityの原画像で、出力時と保存時のSHA-256が一致する。

| 標準近距離 | Omni候補の近距離 |
| --- | --- |
| ![標準近距離](01-standard-near.png) | ![Omni候補の近距離](02-omni-near.png) |
| **Omni候補の100m** | **Omni候補の共通座標1e21** |
| ![Omni候補の100m](03-omni-far-100m.png) | ![Omni候補の共通座標1e21](04-omni-huge-1e21.png) |

| 比較 | RGB最大チャンネル差が16を超えた画素 | 最大差 |
| --- | ---: | ---: |
| 標準近距離と変更前Omni近距離 | 44 | 53 |
| 標準近距離とOmni候補の近距離 | 0 | 4 |
| 標準近距離とOmni候補の共通座標1e21 | 0 | 4 |
| Omni候補の近距離と共通座標1e21 | 0 | 0 |
| 保存済み標準100mとOmni候補の100m | 0 | 10 |

最初の4行は同じPlayModeプロセス・同じ停止時刻の比較。100mの標準参照は以前に別プロセスで撮影したもので、風の開始時刻が異なる。今回の標準近距離と以前の標準近距離の最大差は1。候補の近距離と共通座標1e21はRGBA全画素一致した。

![標準近距離と共通座標1e21を比較し、RGB差が16を超えた画素の位置](difference-pixel-locations.png)

赤点は各比較でRGBのいずれかのチャンネル差が16を超えた画素。左は[初回の標準とOmni](../20261104/README.md)、中央と右は診断28の同じ標準画像を基準とした。中央に使った従来投影の近距離画像は、同条件の巨大座標画像とPNGのSHA-256が一致した。点の数は450→44→0、最大差は149→53→4だった。

元の450画素差には、巨大座標でLODGroupが有限代理Transformを参照したことと、Cameraの代理原点化で有限な軸の値も失われ、影の計算が変わったことが関与していた。Logical位置からLODを評価し、有限なCamera原点を保持した候補13で、Omni近距離と巨大座標の差が0になった。今回の候補は残りの標準との差を調べ、Unityが影のカスケードを生成するときに標準の自動投影を使い、Omniのクリップと深度は従来の投影で維持した。カスケード球・半径は標準と一致し、影行列には微差が残った。

PlayModeは `SpeedTreeObservationTests.Native` と `SpeedTreeObservationTests.Radial` の2件が合格した。木のRenderer抑止0とBRG地面1件を確認し、各条件の木なし対照との差分と原画像で木・影の表示を確認した。作業コピーの入力とLogical座標は復元済み。今回の候補は専用コピーの検証版であり、製品の一般カリング、複数カメラ、モーション履歴、XR、任意のRenderer Featureへの適用は未検証。

[比較結果と試験データ](scene-split-comparison.json) · [原画像のSHA-256と元Run](provenance.json)
