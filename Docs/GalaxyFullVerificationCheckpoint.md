# Galaxy総合検証チェックポイント

更新日: 2026-08-31

判定: **進行中。Galaxy修正完了ではない。**

## Goal

Galaxyを最終受入シーンとして、Omniの宇宙空間基準RMBナビゲーションを含む普遍不変条件と
回帰条件を共通の論理座標・入力・描画経路で根本修正し、段階シーンから実Galaxy、Play Mode、
DX12 Player、性能まで同一runの証拠ですべて合格させる。途中成果は完了済み／未完了を明記し、
無関係な作業を混ぜず監査可能なコミット列へ整理する。

## 完了済み

ここでの「完了」は記載した範囲だけを指し、Galaxy総合合格を意味しない。

| 範囲 | 現在確認できる証拠 |
| --- | --- |
| Omni ManagerのRepaint／状態走査分離 | `RadialSwitchStateCacheTests` 6件、`OmniManagerHotPathTests` 2件、`RadialSceneMaterialEligibilityTests` 4件が最新Manager EditModeで合格 |
| BRG Scene Mesh基盤と所有権契約 | コミット直前の`run-scene-brg-editmode-tests`が42/42。加えてManager EditMode内の`BrgRendererOwnershipIsolationTests` 3件、`RadialRendererSuppressionRegistryTests` 4件が合格 |
| Shader Build上限の基盤 | Strip／Pass上限／累計上限／Graphics API復元のEditorテストが合格し、Garden実Buildは11,520 variantsを8,192上限超過として早期停止 |
| VFX／ShaderGraph変換のコード契約 | `RadialRenderingSwitchVfxStateTests` 3件、`RadialVfxShaderMultiPassTests` 1件、`RadialVfxShaderPatcherTests` 4件、`ShaderGraphDedicatedHarnessTests` 8件、`ShaderPatcherCorpusTests` 18件が最新Manager EditModeで合格 |
| 段階Sceneと二分探索基盤 | S00〜S10およびS08局所分割のbuilder、契約テスト、`Invoke-OmniGalaxyBisection.ps1`を追加。`OmniInteractionTestSceneContractTests` 9件、`GalaxyIntermediateSceneContractTests` 4件が合格 |
| 外部Windows入力の同期基盤 | nonce付き要求／応答、watchdog、Scene canvas hit判定、残留クラッチ解放、RMB down／8分割move／upを追加。`OmniExternalInputBridgeTests` 20件が合格 |
| S05と実Galaxyのクリック／空クリック／F遠近 | `TestResults/GalaxyFull/20260831T051649326Z-00a03161/bisection-results.json`でS05と実Galaxyが外部click、F、missを通過。実Galaxyは対象画素222,032、遠236px／近554px |
| U-08製品実装 | `OmniSpaceLookDriver`がドラッグ開始Quaternionと累積deltaからcamera-local up/right回転を再構成。Perspectiveは論理eyeを維持し、Overlayは`World Euler`を明示。U-08数値・シナリオ契約7件と外部RMB protocol契約が合格 |
| U-08 Perspective実入力行列 | 最新コンパイル済みAssemblyへ実Windows `SendInput`を送り、S00の直立／Top／Bottom／90度roll × 横／縦／斜めの12/12セルが合格。最新証拠は`TestResults/GalaxyFull/20260831T115254734Z-U08-S00_StandardPrimitive-upright-horizontal`から`20260831T115402600Z-U08-S00_StandardPrimitive-roll-diagonal`までの各ディレクトリ。全セルで期待Quaternion誤差0度、適用後10 Repaintのdrift 0度、論理eye不変、要求方向のGPU像移動を確認 |
| U-08 Radial／BRG／Galaxy代表経路 | S02 Legacy、S05 BRG、実Galaxyの90度roll＋水平RMBが再合格。証拠は`20260831T115435523Z-U08-S02_LogicalFarRadial-roll-horizontal`、`20260831T115439576Z-U08-S05_GalaxyRepresentativeBrg-roll-horizontal`、`20260831T115517316Z-U08-Galaxy-roll-horizontal` |
| U-08 Orthographic／2D／Rotation Lock | S00へ実Windows `SendInput`を送り、Orthographic rollの横／縦／斜め3/3、2D native pan 3/3、Rotation Lock native pan 3/3が合格。証拠は`20260831T131917304Z-U08-S00_StandardPrimitive-orthographic-roll-horizontal`から`20260831T132157721Z-U08-S00_StandardPrimitive-locked-diagonal`まで。Orthographicは期待Quaternion誤差0度、2D／Lockは回転変化0度で、全件GPU提示・hotControl解放・10 Repaint安定を確認 |
| Galaxy StillCapture raw姿勢復元 | 修正前の`run-galaxy-tests`で`GalaxyStillCapture_RestoresRawRotationAfterCaptureEvaluation`がraw limb `1→0`で失敗することを再現。Active状態を先に、raw姿勢を最後に復元する`5396cac`後、同じsuiteが21/21合格 |
| 最新Editor回帰 | `run-galaxy-interaction-regression-tests`が52/52、`run-galaxy-tests`が21/21、`run-editmode-tests`が853/853、failed／skip 0。`Logs/Editor.log`の最新`Tundra build success`はline 275438で、最新`error CS`のline 255186より後 |

## 部分完了

| 範囲 | 完了している部分 | 残っている部分 |
| --- | --- | --- |
| 選択・輪郭・F | 実Galaxyのclick、修飾なしmiss、F遠／近、対象画素を確認 | 輪郭GPU画素、Overlay非表示、3回目Fの遠復帰、各状態10 Repaintを同一run-idで未確認 |
| ホイール接近 | 外部入力とGPU IDマスクを使う検証入口を実装 | 最新実GalaxyはIDマスクと可視色の相関不足で失敗。見かけ変化・逆入力復元は未合格 |
| 安全域面・線 | 共通8隅／Blend／Shader契約を含む`OmniEditorSpatialBoundaryTests` 54件が合格 | 内外・手前奥・Legacy／BRGの実GPU合成と面線1px一致を同一runで未確認 |
| BRG Galaxy表示 | 実GalaxyでBRG Active、resident 24、Moon対象画素を確認 | Unity／Legacy／BRG、カリングON/OFF、主要天体、全Show／Shotの画像同等性は未確認 |
| Garden DX12 Build | variant爆発を早期診断できる | 失敗までにD3D11 shader compileが発生。DX12限定かつ30分以内の成功Buildは未達 |
| 性能計測 | Profiler captureとbenchmark出力基盤を追加 | 現行Unity・PC High・DX12・BRG・カリングONの300 warm-up＋1,000 frame合格値は未取得 |
| VFX／ShaderGraph変換 | patcher、manifest、外部化shader、Build検証の契約テストを確認 | Oasis実SceneおよびPlayerの表示・性能受入はGalaxy総合検証とは別で未確認 |
| U-08全姿勢・全入力行列 | S00でPerspective 4姿勢×3入力、Orthographic roll×3入力、2D×3入力、Rotation Lock×3入力を確認し、S02／S05／Galaxyの代表roll水平も再確認 | 全証拠を束ねる単一親run-id、S02／S05／Galaxyでの非代表セルは未確認 |

## 未完了・未着手

- `verify-galaxy-full`統合入口と、同一run-idによるU-01〜U-08／G-01〜G-31証拠集約。
- 移動・回転・拡縮ギズモの実drag、軸端点、縦横比のGPU検証。
- 安全域の内外・手前奥、Legacy／BRGを含む実GPU合成マトリクス。
- Standard／Short／Longの全Show・全Shot境界をScene View／Game View／Play Modeで検証。
- Scene再読込、Play開始終了、Domain Reload、Legacy／BRG切替、カリング切替のlifecycle検証。
- GalaxyのみのWindows x64 Development IL2CPP DX12 Player Buildと実Player入力検証。
- p95 16.7ms以下、Managed GC 0 B/frame、修正前比5%以上悪化なしの性能受入。

## 現在の既知失敗

1. 最新の`verify-sceneview:GalaxyWheelGpu`は、`galaxy_wheel_preclick.png`でMoon IDマスクと
   可視色画素の相関が`0.002165788`、必要値`0.0470588`のため失敗した。内部座標だけを理由に
   合格へ変更しない。
2. Garden Development Buildはvariant上限で意図どおり停止したが、それ以前にD3D11 shaderを
   コンパイルしている。DX12限定の受入条件を満たさない。
3. ルート直下の古いGalaxy／Manager XMLには失敗結果があり、今回の最新合格証拠へ再利用しない。
4. 既存Player性能結果はUnity 6000.5.9f1、warm-up 120、sample 600で、現行受入条件の証拠にしない。

## 次の実行順

1. U-08のPerspective／Orthographic／2D／Rotation Lockと段階代表結果を単一親run-idへ集約し、非代表段階セルの必要範囲を実行する。
2. GalaxyホイールのIDマスク／カラー相関失敗を同じ段階順で局所化し、共通層で修正する。
3. 輪郭、F 3状態、Overlay非表示、ギズモ、安全域GPUマトリクスを同一runへ統合する。
4. 全Show／Shot、Play/lifecycle、DX12 Player Build、300/1,000 frame性能の順に受入を完了する。

## このコミットの境界

Omni共通コード、BRG／Build基盤、VFX／ShaderGraph変換基盤、Galaxy診断、段階Scene、
関連テスト、Tools、仕様文書をチェックポイントとして含める。Oasis／Saturn Sceneそのもの、
TMP fallback、Graphics State削除、IDE設定、古いTestResults、別タスクの文書は含めない。
