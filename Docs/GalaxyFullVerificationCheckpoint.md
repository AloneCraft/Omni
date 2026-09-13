# Galaxy総合検証チェックポイント

更新日: 2026-09-02

判定: **Galaxy修正完了。同一runの49/49と、監視修正後の限定25/25が合格。**

## Goal

Galaxyを最終受入シーンとして、OmniのWorld／View選択式RMBナビゲーションを含む普遍不変条件と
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
| U-08製品実装 | `OmniSpaceLookDriver`がドラッグ開始Quaternionと累積deltaから回転を再構成。水平軸はOmni Settingsの`World`（既定、world Y）／`View`（開始時camera-local up）をRMB押下時に固定し、垂直軸は両方ともyaw後のcamera-local rightを使う。Perspectiveは論理eyeを維持し、Overlayは`World Euler`を明示。既存U-08外部実入力証跡は`View`を明示して従来のcamera-local契約を検証する |
| U-08 Perspective実入力行列 | 最新コンパイル済みAssemblyへ実Windows `SendInput`を送り、S00の直立／Top／Bottom／90度roll × 横／縦／斜めの12/12セルが合格。最新証拠は`TestResults/GalaxyFull/20260831T115254734Z-U08-S00_StandardPrimitive-upright-horizontal`から`20260831T115402600Z-U08-S00_StandardPrimitive-roll-diagonal`までの各ディレクトリ。全セルで期待Quaternion誤差0度、適用後10 Repaintのdrift 0度、論理eye不変、要求方向のGPU像移動を確認 |
| U-08 Radial／BRG／Galaxy代表経路 | S02 Legacy、S05 BRG、実Galaxyの90度roll＋水平RMBが再合格。証拠は`20260831T115435523Z-U08-S02_LogicalFarRadial-roll-horizontal`、`20260831T115439576Z-U08-S05_GalaxyRepresentativeBrg-roll-horizontal`、`20260831T115517316Z-U08-Galaxy-roll-horizontal` |
| U-08 Orthographic／2D／Rotation Lock | S00へ実Windows `SendInput`を送り、Orthographic rollの横／縦／斜め3/3、2D native pan 3/3、Rotation Lock native pan 3/3が合格。証拠は`20260831T131917304Z-U08-S00_StandardPrimitive-orthographic-roll-horizontal`から`20260831T132157721Z-U08-S00_StandardPrimitive-locked-diagonal`まで。Orthographicは期待Quaternion誤差0度、2D／Lockは回転変化0度で、全件GPU提示・hotControl解放・10 Repaint安定を確認 |
| Galaxy StillCapture raw姿勢復元 | 修正前の`run-galaxy-tests`で`GalaxyStillCapture_RestoresRawRotationAfterCaptureEvaluation`がraw limb `1→0`で失敗することを再現。Active状態を先に、raw姿勢を最後に復元する`5396cac`後、同じsuiteが21/21合格 |
| 最新Editor回帰 | 同一run内で`run-galaxy-interaction-regression-tests` 113/113、`run-galaxy-tests` 42/42、Manager EditMode 1036/1036（210.964秒）、failed／skip 0。監視修正後の短時間回帰は118/118（2.140秒）、Unityコンパイルも`scriptCompilationFailed=False` |
| Stable Resident cache | 世代付きHandle、free-list、固定page、局所Patch、容量超過時の原子的Rebuild、動的Register／Unregister／destroy、inactive、`Renderer.enabled`変更、Debug A/B（既定ON）を実装。専用Gateは24/24、2.471秒 |
| 同一runのGalaxy総合入力・GPU受入 | `TestResults/GalaxyFull/20260902-galaxy-full-integrated-01/galaxy-full.json`が49/49。S00〜S05、U-08、実Galaxyのclick／miss／輪郭／F、wheel往復、全Gizmo、安全域面線、Lifecycle、全Show、Player Build／入力／性能を18分56.872秒で合格 |
| Galaxy全Show／Shot | Standard／Short／LongのEdit 189画像＋Play 189画像を取得。実Camera aspectへ合わせたLineup framing修正後、縦長Game ViewのStandard／Longも対象欠落なし |
| DX12 Development IL2CPP Player | Galaxyだけを含むDX12 Playerを60.640秒でBuild。実Windowへ外部OS入力を送り、click／wheel／Fの3イベント受信と異なるGPU画像Hash 4件を確認。Direct3D12、BRG／Omni culling／Resident、PC High、1920x1080 |
| Player定常性能／GC | 同一runで300フレームwarm-up＋1,000フレームを計測し、CPU p95 4.946700ms、GPU p95 1.723392ms、CPU最大10.923300ms、GPU最大2.061312ms、GC event 0、Gate合格 |
| 短時間反復 | cache専用24/24が2.471秒、Galaxy入力回帰118/118が2.140秒。Manager全1036/1036・210.964秒は完成候補の最終境界でだけ実行し、通常修正は短時間Gateで反復する |
| Lifecycle監視 | `TestResults/GalaxyFull/20260902-monitor-lifecycle-05/galaxy-full.json`が25/25。Legacy／BRG、カリングON/OFF、Scene Reload、Domain Reload、実入力GPUを合格し、実行前ログ境界以降の不変条件警告0件 |

## Galaxy外の残件・比較制約

| 範囲 | 状態 |
| --- | --- |
| 修正前性能比較 | 同一環境の受入済み修正前baselineが存在しないため「5%以上悪化なし」の相対比較だけは未判定。絶対Gateのp95 16.7ms以下とGC 0は合格 |
| Garden DX12 Build | variant爆発の早期診断は実装済み。DX12限定かつ30分以内のGarden成功BuildはGalaxy受入範囲外で未達 |
| Oasis／VFX | patcher／manifestのコード契約は確認済み。Oasis実SceneとPlayerの表示・性能受入は別タスク |
| Resident局所Rebind | Transform／Logical／Visibility／動的追加削除は増分化済み。Material／Mesh／Layer変更は厳格な全Rebuildを維持し、局所Rebindは別タスク |

## Galaxy範囲で未完了のもの

- なし。修正前同一環境baselineがない相対性能比較は制約として残すが、Galaxyの絶対性能Gateと機能受入は完了した。

## 現在の既知失敗

1. 同一runと監視修正後runに既知のGalaxy製品失敗はない。実Player外部入力も実WindowへのOS入力とGPU画像で確認済み。
2. DX12 Player起動時にUnity内部の16MB upload bufferへ約24.1MBを要求する警告が1回出る。`QualitySettings.asyncUploadBufferSize`を32MBへ上げても変化せず、設定を復元した。定常1,000フレーム、GC、実画像には異常がないためUnity/DX12環境警告として分離する。
3. ルート直下の古いGalaxy／Manager XMLには失敗結果があり、今回の最新合格証拠へ再利用しない。

## 今後の実行順

1. 通常修正は2〜3秒の対象Gateだけを実行し、同種不具合が2回出た時点でキャッシュ／所有権／世代設計を見直す。
2. Manager全回帰とGalaxy総合runnerはマイルストーンまたは最終受入だけで再実行する。
3. Garden／Oasis／Material局所RebindはGalaxy完了コミットへ混在させず、別Goal・別証拠で扱う。

## このコミットの境界

Omni共通コード、BRG／Build基盤、VFX／ShaderGraph変換基盤、Galaxy診断、段階Scene、
関連テスト、Tools、仕様文書をチェックポイントとして含める。Oasis／Saturn Sceneそのもの、
TMP fallback、Graphics State削除、IDE設定、古いTestResults、別タスクの文書は含めない。
