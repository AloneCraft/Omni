# 木の色・影・巨大座標の実描画確認

この保存先のPNGはUnityが出力した原画像であり、補正していない。`comparison-4-conditions.png`だけは原画像を縮小して配置した閲覧用の比較図である。原画像のSHA-256は`provenance.json`に保存した。

![標準・Omni近距離・100m・巨大座標の比較](comparison-4-conditions.png)

原画像: [標準近距離](01-standard-near.png)、[Omni近距離](02-omni-near.png)、[標準100m](../20261104/reference-standard-far-100m.png)、[Omni 100m](../20261104/03-omni-far-100m.png)。100m画像は別保存先の追跡済みファイルとSHA-256が一致し、巨大座標画像はOmni近距離とバイト単位で一致する。元Runの画像はローカルに保持する。

## 実行条件と観測結果

Unity 6000.6.6f1、URP 17.6.0、DX12、Linear、960×540。Fantasy Kingdomの木3本、地面、強度1.5のDirectional LightとSoft Shadowを使用した。FullscreenのHeightFog、CubeMapFog、SSAOは有効。Unity標準のRenderSettings.fogは元設定どおりfalseであり、霧の表示はFullscreen featureが担当する。元Materialの風キーワードを保持し、LODはUnityの自動選択を使用した。ForceLODは使っていない。撮影はRenderPipeline.SubmitRenderRequest(StandardRequest)による。

| 比較 | RGBの最大差が16を超える画素数 | 平均絶対RGB差（0〜255） | 最大差 |
| --- | ---: | ---: | ---: |
| 標準近距離とOmni近距離 | 44 | 0.0155446 | 53 |
| 標準100mとOmni100m | 1 | 0.00372492 | 17 |
| 標準近距離とOmni巨大座標 | 44 | 0.0155446 | 53 |
| Omni近距離とOmni巨大座標 | 0 | 0 | 0 |

Omni近距離と巨大座標はRGBA全画素が完全一致した。標準描画との境界差は残っており、原因の切り分けを継続中である。木を消した画像との画素差は木の存在を確かめるための値であり、標準対Omniの誤差には数えていない。

近距離Cameraは(0,10,-26)、注視点(0,8,6)、画角60度。遠距離は距離100m、比較のため画角約20.97491度。巨大座標はCamera・地面・木・光を含む6つのLogical rootへ共通の+1e21 Xオフセットを加え、相対配置を維持した。巨大な物体のscaleを検証した条件ではない。

Time.timeScale=0として各実行内の時刻を固定した。標準とOmniは別プロセスのため起動時のTime.timeは同一ではない（native約0.08215秒、radial約0.07298秒）。風の設定を変えて結果を一致させていない。個別の描画状態（native-state.json、radial-state.json）は元Runとともにローカル保管した。

## 確認した原因と修正

有限proxyへ切り替わると、UnityのLODGroupはLogical上の距離ではなくproxy Transformを使っていた。Cameraごとの描画中だけLOD評価用の参照点とsizeへLogical位置・大きさを渡し、描画後に復元する。LODの閾値、fade、著者設定、Logical raw値は維持する。

巨大座標のCameraを全軸ゼロのproxyへ戻すと、元の有限なY/Z座標も失われ、物理shadow空間の演算結果が変わっていた。既存のpresentation placeholder所有権APIを使って有限な描画原点を描画context中に設定し、終了後に所有権を解放する。Logical正本を直接書き換える診断用の回避は製品修正に採用していない。

## 検証と保存

候補CoreのSHA-256は`a9b8fba0090c2d91a95b34beb465552e2a530c89f958902ceb69f5a29b2e5ef9`。正式Python exporterが別runへ出力したCoreとも全ファイルの内容Hashが一致することを確認した（gzipコンテナ自体のHashは異なる）。正式リリースは置き換えていない。

限定EditModeは9/9、撮影PlayModeはNative/Radialの2/2合格。追加テストの完全修飾名はscope-results.xmlで確認できる。

- Omni.Editor.Manager.Tests.RadialLodGroupPresentationTests.ApplyAndRestore_PreserveLogicalPoseAndAuthoringAcrossCameras
- Omni.Editor.Manager.Tests.RadialCameraPhysicalOriginTests.Origin_PreservesLowCoordinatesAndRestoresOwnedPresentation

変更後のTundra build successとerror CSの前後関係を実行JSONで確認した。ローカルに保管したcomparison.jsonのrestoredとallInputsRestoredはいずれもtrue。元入力、追加ファイル、Package設定、生成資産の復元Hashを照合した。

元runはG:/Unity/6.6/Omni/TestResults/SampleProjects/20261104-tree-edge-13-product-result。全体Manager回帰の再実行、Player、大量の木の性能、全LOD／ビルボード境界の受入はこの結果へ含めない。
