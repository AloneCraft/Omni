# 製品Coreの標準／Omni 4条件の描画確認

製品ソースから正式生成器で書き出したCoreを使った撮影結果です。実験側からCameraの投影・near・culling行列や分離状態を書き換える処理はありません。影生成には製品が所有する物理自動投影、画面と深度には既存のRadial投影を使います。

Unity `6000.6.6f1`、URP `17.6.0`、Direct3D12、960×540。`RenderPipeline.SubmitRenderRequest(StandardRequest)`を使用しました。同一プロセス・同一時刻に標準近距離と標準100mの対照を撮影し、HeightFog、CubeMapFog、SSAO、太陽の影を維持しています。100mは距離に応じて画角を調整しています。巨大座標はCameraと対象に共通のLogicalオフセット`1e21`を与えています。

| 原画像 | 内容 |
| --- | --- |
| [01-standard-near.png](01-standard-near.png) | 標準近距離 |
| [02-omni-near.png](02-omni-near.png) | Omni近距離 |
| [03-omni-100m.png](03-omni-100m.png) | Omni 100m |
| [04-omni-common-1e21.png](04-omni-common-1e21.png) | Omni共通巨大座標1e21、近距離と同じ相対配置 |
| [05-standard-100m-reference.png](05-standard-100m-reference.png) | 100mの誤差測定に使った標準の追加対照 |

| 比較 | RGB差>16の画素 | RGB差>2の画素 | 各色の最大差 | RGBAが異なる画素 |
| --- | ---: | ---: | ---: | ---: |
| 標準近距離 → Omni近距離 | 0 | 3 | 4/255 | 2,064 |
| 標準100m → Omni100m | 0 | 2 | 3/255 | 163 |
| Omni近距離 → 共通1e21 | 0 | 0 | 0/255 | 0 |

標準との完全一致は確認していません。近距離の最大差53・差>16が44画素だった分離前の状態に対して、同じ症状が製品経路でも縮小したことを確認しています。原画像への色補正・明るさ補正・編集はしていません。

対象の存在は、標準との誤差とは別に確認しています。次の画素数は対象を除いた対照との差であり、大きいほど描画誤差が大きいという意味ではありません。`controls`に原画像を保存しています。値は各色の最大差が2を超えた画素数です。

| 条件 | 木の表示を除いた対照との差（影は維持） | 木の影を除いた対照との差 |
| --- | ---: | ---: |
| Omni近距離 | 26,688 | 7,691 |
| Omni100m | 23,922 | 5,003 |
| Omni共通1e21 | 26,688 | 7,691 |

3本の木と地面上の影は原画像でも確認しています。BRGの地面1件と通常描画の木が混在し、除外マーカー0、DirectDraw判定4件、木Rendererの抑止0です。標準とOmniのカスケード球は一致し、影行列の最大差は近距離`8.94e-8`、100m`5.96e-8`でした。

候補CoreのSHA-256は`1d2d5d11a0e031b03d39eac0aae4122aa0ec1dc6141b6f6d1980671f294d0647`です。候補アーカイブ `candidate/Omni-0.1.0.tgz` はローカルに保管し、Git には含めず、正式版の置き換えはしていません。[provenance.json](provenance.json)に実行環境・元の結果・BGOジョブを、[comparison-audit.json](comparison-audit.json)に元PNGからの再計算を、[sha256.json](sha256.json)に保存物のハッシュを記録しています。

Mainのコンパイル・書き出し、代表Shader147段階の生成・コンパイルと参照復元、カメラ状態EditMode5/5、PlayMode`SpeedTreeObservationTests.Radial` 1/1の証跡を`evidence`に保存しています。専用作業コピーのAssets・Packages・ProjectSettingsは全入力ハッシュが復元されています。147段階は147件のUnityテストという意味ではありません。

同じCore SHAのモーション履歴も、`SpeedTreeMotionObservationTests.ProductCameraHistory` 1/1で確認しました。480×270の実深度・モーションのfloatバッファを採取し、6サンプルで非有限値0、移動する前景63,236画素、往復時・異なるCameraを挟んだ場合の最大ベクトル差0でした。URPの正規のAdditionalCameraDataと実際のモーションパスで履歴を準備し、投影やShaderグローバル値の一時上書きは行っていません。元のバッファ、カメラ状態、XML、試験コードは`motion`に保存しています。これをすべての物体の変形・XR・任意の履歴機能の確認へ広げません。

[acceptance.json](acceptance.json)は工程別の現在の状態です。`candidate/exported.json`は書き出した時点の状態を保存する原記録なので、書き出し後の描画・モーションの合格は`acceptance.json`とそれぞれの実行証跡で確認します。

今回の新しい投影経路の適用は、自己中心・自動投影の単眼透視Cameraで、物理視錐台が写像視錐台を包含する場合です。他の条件は既存の写像Camera経路を維持します。この画像だけから、Player、XR、任意のRenderer Feature、大量の木、すべてのLOD／ビルボードや全サンプルの動作が合格したとは扱いません。全体Managerテストは再実行していません。

小規模Player受入は、新候補Core `9847a6e71a34f5e29c6d912857dfe25cb8dd8282eee202d0911d08b5247cf7c0` で成功しました。画像取得時のCoreからの差分はEditor/Buildのみで、Runtime・HLSL・変換器は同じです。Unity `6000.6.8f1`／URP `17.6.0`でシーン準備・正規変換・Playerビルド・実行がPassed、Build Error0・Warning40、実行時Shader Error0、1シーン失敗0でした。木3本、木の表示81,273画素・影19,104画素を非表示の対照で確認し、設定上の太陽影強度1、split=1、Renderer設定・全入力・元サンプルの復元も確認しています。[Player原画像](player/build-shadow-observation09/player/scene-0.png)、[影だけの対照](player/build-shadow-observation09/player/scene-0-shadow-only.png)、[木も影もない対照](player/build-shadow-observation09/player/scene-0-trees-off.png)、[結果](player/build-shadow-observation09/comparison.json)を保存しました。描画外のCPU Shader変数が0のため失敗した元Player08は[Failedのまま保存](player/build-import-state08/comparison.json)し（[完了記録](player/build-import-state08/player/completed.json)は1シーン中1件失敗）、成功したPlayer09では観測コードだけを修正しました。これはSpeedTree9の1シーンの受入であり、7/8、全サンプル、一般LOD／ビルボードや警告40件の新旧比較は未検証です。
