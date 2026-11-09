# 最新候補 Core の４条件描画

Fantasy Kingdom の木３本と BRG 地面を、Unity 6000.6.6f1 / URP 17.6.0 / Direct3D 12、960×540 で撮影した。撮影は `RenderPipeline.SubmitRenderRequest(StandardRequest)`。Height Fog、CubeMap Fog、SSAO、太陽の影を有効にした。巨大座標はカメラと対象を含む６つの Logical root へ共通 X = 1e21 を加えた条件で、物体の大きさの試験ではない。標準近距離・標準100mと Omni は同じ PlayMode プロセスの同じ時刻に撮影した。

画像は未加工の Unity 出力である。原画像のハッシュと実行元は [provenance.json](provenance.json)。

| 画像 | 条件 |
| --- | --- |
| [01-standard-near.png](01-standard-near.png) | 標準近距離 |
| [02-omni-near.png](02-omni-near.png) | Omni近距離 |
| [03-omni-100m.png](03-omni-100m.png) | Omni 100m |
| [04-omni-common-1e21.png](04-omni-common-1e21.png) | Omni 共通巨大座標 |
| [05-standard-100m-reference.png](05-standard-100m-reference.png) | 標準100m比較用 |

| 比較 | RGB差 > 16 の画素 | 最大差 | RGBA差あり |
| --- | ---: | ---: | ---: |
| 標準近距離と Omni近距離 | 0 | 4 | 2,064 |
| 標準100mと Omni 100m | 0 | 3 | 163 |
| 標準近距離と Omni巨大座標 | 0 | 4 | 2,064 |
| Omni近距離と Omni巨大座標 | 0 | 0 | 0 |

差は各 RGB チャンネルの８ビット値の最大絶対差。近距離と巨大座標は RGBA 全画素一致した。標準との完全一致はしていない。

近距離で RGBA が異なる 2,064 画素はすべて RGB の差で、α の差はない。最大チャンネル差の内訳は 1 が 2,017 画素、2 が 44 画素、3 が２画素、4 が１画素だった。木・影なしの標準／Omni 対照は RGBA 全画素一致し、影だけを残した対照の差は 11 画素で、最大差は１だった。通常画像で差がある画素のうち影だけの対照でも同じ位置に差があるのは５画素である。したがって、この撮影で残る差は主に木の表示に関係するが、画素の重なりだけでは Shader 演算やラスタライズのどちらが原因かまでは確定できない。[残差の分類](near-residual-classification.json)。

対象の有無を別途確認した。木を表示した画像と木の見た目だけを除いた画像の RGB差 > 2 は、近距離 26,688、100m 23,922、巨大座標 26,688 画素。木の影を残した画像と木・影なしの対照との差は、それぞれ 7,691、5,003、7,691 画素。これらは描画対象の存在を確かめる値で、標準との差ではない。近距離の代表対照は[影のみ](controls/radial-near-shadow-only.png)と[木・影なし](controls/radial-near-trees-off.png)。全条件の原画像は元Runとともにローカル保管した。[独立したPNG再計算](independent-pixel-audit.json)を参照。

近距離の残差分類に使った[標準の影のみの対照](controls/radial-near-native-shadow-only.png)も収録する。標準と Omni の木・影なし対照は SHA-256 が同じため、[共通の画像](controls/radial-near-trees-off.png)を参照する。

100 m の代表対照は、標準の[影のみ](controls/radial-far-native-shadow-only.png)と[木・影なし](controls/radial-far-native-trees-off.png)、Omni の[影のみ](controls/radial-far-shadow-only.png)と[木・影なし](controls/radial-far-trees-off.png)。

撮影時の比較値と、標準参照の有無は[描画集計](render-comparison.json)を参照する。

候補 Core SHA-256: `3807bf5be85ae31c120e6a9d74d8c01169105d85fdb83a65aecf92f778f45366`。専用コピーのシーン準備・変換は成功し、`SpeedTreeObservationTests.Radial` は PlayMode 1/1 合格。専用コピーの入力復元は一致した。[実行結果](comparison.json)、[結果XML](results.xml)を保存した。描画時状態（radial-state.json）は元Runとともにローカル保管した。正式 Core の置き換えはしていない。

この結果は１シーンの検証である。SpeedTree 7/8、一般の LOD／ビルボード、XR、大量の木の性能、最新候補の Player と全サンプルの受入には拡張しない。全体 Manager テストは再実行していない。
