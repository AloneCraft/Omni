# SpeedTreeの影用投影を分離し、深度を直接復元した候補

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
| 標準100mとOmni候補の100m | 4 | 97 |

Omni候補の近距離と共通座標1e21はRGBA全画素が一致した。100mで残った4画素は従来のOmniでも同じ座標にあり、RGB値は従来と候補で一致した。5つ目の差は候補で解消した。標準と候補の影のカスケード球・半径は近距離・100mとも一致し、影行列には微差が残った。 [100mの標準原画像](reference-standard-far-100m.png) · [残差画素の座標とRGB値](far-outlier-pixels.json)

`SpeedTreeObservationTests.Native` と `SpeedTreeObservationTests.Radial` が合格。コンパイルとシェーダーのエラーは0件で、作業コピーの入力を復元した。投影分離は検証候補であり、製品反映とクリップ境界、BRG、任意の描画構成の検証は継続中。 [比較JSON](scene-split-comparison.json) · [原画像のSHA-256](provenance.json)
