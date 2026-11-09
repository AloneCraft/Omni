# 標準／Omni の色と影の修正・4条件比較（2026-11-04）

標準対Omniの大きな色・明るさの差を修正した。追加撮影で見つかった100mでの影の欠落も修正した。画像はこのDocs配下へ固定保存し、元PNGとSHA-256が一致する。TempやDドライブの作業コピーの削除には依存しない。

## 問題と原因

1. Fantasy Kingdomの`CubeMapFog`が、Scene切替後も標準用Fullscreen Shader Graphを使っていた。Material収集がScene Renderer、Terrain、Decal、Render Objectsを対象とし、`FullScreenPassRendererFeature.passMaterial`を含んでいなかった。霧が対数深度を物理距離として解釈していたため、Omniでは霧の色の混ざり方が弱く、木が濃く見えた。
2. 100m条件では太陽の影が消えた。通常MeshRendererのBoundsが写像後のカメラ近傍だけを包み、物理位置にあるcasterがDirectional Lightのcascade選別から落ちた。既存の非ワープ範囲を含める判定はForwardの物体別照明と影付きSpot／Point Lightに対応していたが、Directional Lightを含んでいなかった。

## 修正と切り分け根拠

- `OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials`へ、有効なFullscreen PassのMaterialを追加した。既存のFullscreen Graph変換による物理深度復元を使い、標準へ戻す際も同じ範囲を扱う。Materialの色、太陽の強度、霧の濃度は補正していない。
- `RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume`で影付きDirectional Lightにも物理範囲を含める。Light列挙は既存のフレーム単位キャッシュを共有する。Directional Lightを追加ライトの一覧へ混ぜず、Spot／Point専用のpresentation placeholder取得は維持した。
- 未修正CoreでCubeMapFogだけを切った対照は、差>16が46,925から121画素へ減った。HeightFogだけを切っても46,968画素だった。Material共通プロパティと照明設定は一致していた。
- 100mで診断用に物理Boundsを和集合へ加えると、差>16が7,085から1画素へ減り、影が戻った。最終画像には診断用のBounds書換えcallbackを使用していない。

## 同じ構図での修正前後

RGBはPNGの8 bit値、差>16はRGBのいずれか1チャンネルの絶対差が16を超える画素を数える。全画像は960×540（518,400画素）。平均差は全画素・全RGBチャンネルの平均絶対差（0〜255）。

| 同じ旧近距離構図 | 差>16 | 全RGB平均差 |
|---|---:|---:|
| 修正前 | 46,925 | 3.678270 |
| 修正後 | 43 | 0.023483 |

[標準の基準画像](reference-standard-original-near.png)、[修正前のOmni](before-omni-original-near.png)、[修正後のOmni](after-omni-original-near.png)。大きな差の画素数は約99.91%減った。

## 4条件

カメラは木の全体が収まる位置へ揃えた。近距離のカメラは(0,10,-26)、注視点は(0,8,6)、距離は約32.06m、垂直画角60度。100mは同じ注視点から100mの位置へカメラを移し、木の大きさを比較できるよう垂直画角を約20.97度へ狭めた。遠距離画像の薄い色は標準でも生じる距離に応じた霧であり、別に撮影した標準100mを比較基準とする。

巨大座標条件は近距離配置の全6 Logical rootへ共通のX方向`1e21`オフセットを加えた。カメラと木の相対配置・木の大きさを変える条件ではない。

| 撮影条件 | 比較基準 | 差>16 | 全RGB平均差 |
|---|---|---:|---:|
| 標準・近距離 | 基準画像 | 0 | 0 |
| Omni・近距離 | 標準・近距離 | 65 | 0.016941 |
| Omni・100m | 標準・100m | 1 | 0.003725 |
| Omni・巨大座標 | 標準・近距離 | 450 | 0.132948 |

### 標準・近距離

![標準・近距離](01-standard-near.png)

### Omni・近距離

![Omni・近距離](02-omni-near.png)

### Omni・100m

![Omni・100m](03-omni-far-100m.png)

[比較基準の標準100m画像](reference-standard-far-100m.png)。

### Omni・巨大座標

![Omni・巨大座標](04-omni-huge-1e21.png)

全条件で木と影を描画した。木を消す対照、影を消す対照は存在確認だけに使い、提出画像は両方有効である。除外マーカー0、DirectDrawの木Material4件、木Rendererの抑止0、地面のBRG登録1件を確認した。撮影は`RenderPipeline.SubmitRenderRequest(StandardRequest)`。

## 残る差と検証範囲

完全な画素一致ではない。近距離65、100mで1、巨大座標450の差>16は、すべて参照画像の強い境界を2画素拡張した範囲にある。境界は隣接8画素のいずれかとのRGB差>16として定義し、その外側の差>16は0だった。残る輪郭・影の境界差の根本原因は今回特定していない。数値をゼロと報告したり、全体の画素完全一致と解釈したりしない。

大量の木の性能、自動LOD／ビルボード切替全般、SpeedTree Player Build、以前のManager全体失敗群は今回の検証範囲に含めない。全体テストは再実行していない。主プロジェクトEditorも起動していない。現行ソースと同じ2ファイルを含む候補Coreを専用コピーでコンパイル・検証した。

## 限定テスト

EditMode 7/7、PlayMode 2/2、計9/9合格。完全修飾名は`comparison.json`にも保存した。

- `Omni.Editor.Manager.Tests.OmniMaterialShaderSwitchServiceTests.CollectLoadedSceneMaterials_FullscreenPassScope(True)`
- `Omni.Editor.Manager.Tests.OmniMaterialShaderSwitchServiceTests.CollectLoadedSceneMaterials_FullscreenPassScope(False)`
- `Omni.Editor.Manager.Tests.OmniMaterialShaderSwitchServiceTests.ApplyAndRevert_KeepMaterialReferenceAndPreservePostApplyEdits`
- `Omni.Editor.Manager.Tests.RadialGlobalRenderSystemTests.ResolveIncludeUnwarpedCullingVolume_DirectionalShadowState`
- `Omni.Editor.Manager.Tests.OmniCameraRenderingPathTests.UsesForwardPerObjectLights`
- `Omni.Editor.Manager.Tests.OmniCameraRenderingPathTests.UsesForwardPerObjectLightsBeforeThePipelineIsCreated`
- `Omni.Editor.Manager.Tests.OmniCameraRenderingPathTests.ForwardCameraIncludesTheUnwarpedCullingVolume`
- `SpeedTreeObservationTests.Native`
- `SpeedTreeObservationTests.Radial`

2種類の不具合は未修正Coreで限定テストの失敗を先に確認した。既存Cameraテストが参照するPC_HighのRenderer番号は、専用コピー内のテスト用資産で再現した。最終撮影のPlayModeテストには、各条件で木と影がそれぞれ1,000画素超の有意な変化を作るassertionも加えた。最終ログのC#エラーは0で、変更後のTundra成功を確認した。

## 証跡と復元

- [画像SHA、比較数値、全テスト名、ログ位置、候補Core SHA-256](comparison.json)
- [最終復元確認](restoration.json)
- 生のJSON、XML、Unityログ、全対照画像: `G:\Unity\6.6\Omni\TestResults\SampleProjects\20261104-tree-color-09-final-result`
- 実行スクリプト・spec・候補Core: `G:\Unity\6.6\Omni\TestResults\SampleProjects\20261104-tree-color-09-final`
- 候補Core SHA-256: `432cc848518596a75c61f6497ce32ce9df2d78258e5e704fd982789d34b5b0b4`

終了時のseedリセットが、直前の赤テストで準備された既存BRG資産6ファイルも消していた。元の`allInputsRestored:false`を原記録へ残し、開始時バックアップから6ファイルを復元してAssets／Packages／ProjectSettingsの全2,109ファイルのHash一致を再確認した。Logical raw値も復元した。元サンプルと正式Coreは変更していない。

途中のNUnit制約・テスト用asmdef参照不足によるコンパイル失敗、Dドライブ満杯による未完了試行もログに残す。最終9件の製品検証へ加算しない。Dの整理対象は、この作業で作成した終了済みコピー01と02だけで、画像とログはGに残した。
