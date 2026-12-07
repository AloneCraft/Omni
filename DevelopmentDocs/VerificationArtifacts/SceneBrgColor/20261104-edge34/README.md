# SpeedTreeの影と葉の輪郭の比較

Unity 6000.6.6f1、URP 17.6.0、Direct3D 12、960×540。Fantasy Kingdomの木3本、太陽の影、Height Fog、Cubemap Fog、SSAOを有効にし、`RenderPipeline.SubmitRenderRequest(StandardRequest)` で撮影した。標準とOmniの比較は、近距離と100mそれぞれで同じUnityプロセス、停止時刻、画角、CameraのLogical座標を使用した。巨大座標ではカメラとシーンの両方へ共通のX方向 `1e21` を加えた。

| 標準近距離 | Omni候補の近距離 |
| --- | --- |
| ![標準近距離](01-standard-near.png) | ![Omni候補の近距離](02-omni-near.png) |
| **Omni候補の100m** | **Omni候補の共通座標1e21** |
| ![Omni候補の100m](03-omni-far-100m.png) | ![Omni候補の共通座標1e21](04-omni-huge-1e21.png) |

| 比較 | RGB最大チャンネル差が16を超えた画素 | 最大差 |
| --- | ---: | ---: |
| 標準近距離と従来Omni近距離 | 44 | 53 |
| 標準近距離とOmni候補の近距離 | 0 | 4 |
| Omni候補の近距離と共通座標1e21 | 0 | 0 |
| 標準100mと従来Omni 100m | 5 | 97 |
| 標準100mと投影分離のみのOmni 100m | 4 | 97 |
| 標準100mと葉のラスタライズも変更したOmni 100m | 0 | 3 |

Omni候補の近距離と共通座標1e21はRGBA全画素が一致した。100mの対照では、投影分離を維持したまま、自己中心の透視描画でShader Graphの頂点が使うclip空間のxy/wと透視補間を物理側へ切り替えた。松の葉の輪郭に残っていた4画素はこの切り替えで解消した。 [標準100mの原画像](reference-standard-far-100m.png) · [比較JSON](scene-split-comparison.json)

`SpeedTreeObservationTests.Native` と `SpeedTreeObservationTests.Radial` が合格。コンパイルとシェーダーのエラーは0件で、作業コピーの入力を復元した。一般のカリング・クリップ境界・Pickingと製品反映は別に検証する。 [原画像のSHA-256](provenance.json)
