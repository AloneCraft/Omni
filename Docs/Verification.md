# Omni 検証

## 証拠の原則

- 内部状態、GPU画像、実入力、選択結果、性能値は別の観測です。一つの成功から他を推定しません。
- Scene View、Game View、Playerは別経路です。変更した経路と同じ入口を通る検証を選びます。
- 画像差分の前に、比較対象が両画像に実際に描画されていることをID maskまたは対象画素で確認します。
- Pickingは`Hit`、`Miss`、`Unavailable`を区別します。UI Toolkit OverlayやToolbarが入力点を覆う場合、その点は空クリック検証に使いません。
- 明示的なテストフィルターを使う場合は、テスト本体とフィルターを同時に更新し、結果XMLの完全修飾名または実行件数で実行を確認します。
- コンパイル成功は`isCompiling == false`だけでは判定しません。変更後の最新`Tundra build success`が、最新の`error CS`より後にあることを確認します。

過去の結果XML、ログ、スクリーンショット、性能値は現在の合格証拠ではありません。現在のRun IDと結果を対応付けて評価します。

## 通常のGate

変更経路に最も近い短時間Gateを先に実行します。利用可能なコマンドは `Tools/Invoke-OmniOpenEditorCommand.ps1` のValidateScriptを正本とします。代表例は次のとおりです。

| 領域 | コマンド |
| --- | --- |
| EditMode全般 | `run-editmode-tests` |
| Radial Shader 変換・Forward制約 | `run-shader-pipeline-validator-tests` |
| 描画統合回帰の生成 | `build-rendering-regression` |
| 描画統合回帰の契約 | `run-rendering-regression-contract-tests` |
| 描画統合回帰 VFX 5資産 | `generate-rendering-regression-vfx`（5/5 Ready 必須） |
| 描画統合回帰 Play 状態 | `open-rendering-regression` → `enter-playmode` → `rendering-regression-state` |
| 描画統合回帰の証拠採取 | `capture-rendering-regression`（PNG/JSON。期待値未採点は `NotRun`） |
| 既存 Radial Shader の差分再生成 | `generate-stale-radial-shaders` |
| 生成 Shader のコンパイル診断 | `check-generated-shader-errors` |
| Logical投影 | `run-logical-projection-regression-test` |
| 段階Scene | `run-interaction-stage-tests` |
| BRG resident | `run-brg-resident-regression-tests` |
| Galaxy相互作用 | `run-galaxy-interaction-regression-tests` |
| Galaxy | `run-galaxy-tests` |
| Saturn | `run-saturn-editmode-tests`、`run-saturn-playmode-tests`、`run-saturn-gpu-tests` |

描画統合回帰の Case、Scene、結果状態と保証境界は [RenderingRegression.md](RenderingRegression.md) を参照します。`Unsupported` と `NotRun` は Passed に集約しません。

コマンド追加・削除時はこの表を更新する前に、実際のValidateScriptと自動化テストを照合します。
### 外部編集とStandard URP Module

複数のC#、テスト、asmdefを外部から変更する場合は、`begin-external-edit-batch`が返したtokenを保持し、編集完了時に`end-external-edit-batch:<token>`を1回だけ実行します。通常の`refresh`はAssetDatabaseによる変更検出へ委譲し、強制コンパイルは`diagnostic-force-script-compilation`だけで明示します。応答の`assetRefreshes`、`compilationRequests`、`tundraCompletions`が1編集バッチにつき各1回を超えた場合は合格にしません。

Standard URP Shader Verificationで`Load Hub + Modules`を使うと22 Module Sceneが加算ロードされ、Domain Reloadの復元負荷が増えます。比較後は`Unload Modules`を使います。Hub、Camera、影確認用Planeは残り、dirtyなModuleが1件でもあればUnloadは変更を捨てずに中止します。Builderは開始時のScene setupを成功・失敗の両方で復元し、開始前にdirty Sceneがある場合は実行しません。

自動受入では`load-standard-urp-modules`と`unload-standard-urp-modules`を使用します。Unload後はHubだけが残り、Moduleがdirtyならコマンドは失敗して変更を保持します。

## 段階Sceneと総合受入

`Tools/Invoke-OmniInteractionStageAcceptance.ps1` はS00〜S05を順に実行し、Logical、Radial、境界合成、Cache、BRGの最初の失敗層を切り分けます。S06以降のGalaxy累積fixtureと深度fixtureの役割は [Assets/Omni/Verification/README.md](../Assets/Omni/Verification/README.md) を参照してください。

Galaxyの最終受入は `Tools/Invoke-OmniGalaxyFull.ps1` を使用します。1回の実行は1つのRun IDに対応し、正本manifestは `TestResults/GalaxyFull/<RunId>/galaxy-full.json` です。結果XML、GPU Capture、Playerログ、性能JSONは同じRun IDに対応付けます。失敗を同じRun ID内で自動再試行して成功扱いにしません。

## 表示・ライフサイクルの確認

- Standard/Radial、Legacy/BRG、Depth/Shadow/Culling/Pickingを、対象の仕様に必要な組合せで確認します。
- 複数Camera、A→B→A、Scene Reload、Domain Reload、Scene View複数化、明示的Camera置換では、View Entity IDとScene世代ごとに状態を分離して確認します。
- Still Capture等の状態復元は、先に`SetActive`を終え、最後に親から順にLogical raw値を復元します。見た目だけでは精度保持を証明できません。
- Acceptance stateは全Scene ViewのView Entity ID、Logical pivot、rotation、size、投影、Radial状態とScene setupを同じsnapshotへ保存します。Scene setup、描画backend、各ViewのLogical raw値、Selectionの順で復元し、dirty Sceneを含む開始状態は変更を失わないよう専有セッション要求として拒否します。
- URP Render ObjectsがBRG対象レイヤーへOverride Material／Shaderを適用する場合、対象passはDOTS variant、instance ID初期化、Omni Radial BRG投影契約を満たす必要があります。Editor有効化・Player Build・製品RendererData監査は同じvalidatorでFail Closedします。
- 既知のDX12 upload buffer警告は、発生条件、GPU画像、GCへの影響を記録して製品回帰と検証基盤・Unity環境の問題を分離します。

## 実行記録

### Scene View RMB描画エラー

`verify-sceneview:SceneCameraCullingProbe` はpreview Cameraの原点/巨大位置と自動/明示投影を比較する診断であり、製品受入ではない。`verify-sceneview:ProductSceneInteractionSmoke.HugeNative` はStandard・巨大Logical eye・報告時姿勢・cameraDistance約100で実Windows RMBを検証し、元の設定と視点へ復元する。経路名Nativeは修正前fixtureの名称であり、合格条件をその書込み方式に限定しない。

`ProductSceneInteractionSmoke.StaticOrigin`／`.StaticHuge` は静止比較。`.Variant.Origin`、`.Variant.HugeRadial`、`.Variant.HugeOrthographic`、`.Variant.HugeHiddenOverlay`、`.Variant.FlightMouseFirst`、`.Variant.FlightKeyFirst`、`.Variant.MultipleViews` は対応する実入力回帰で、HugeRadialは既存の設定元選択を必要とする。入力runは `Tools/Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:<scenario>` から実行する。

各runの `TestResults/SceneSweep/Interactions/<Scene>/<RunId>/result.json` が正本。3種類の描画エラーをworker threadも含めて捕捉し、画像取得後の件数、取得済みLogical eye、bridge応答、MouseDown、3回以上の適用Drag、MouseUp、clutch解放、Scene cleanを判定する。RMBのみはeye一致、RMB+Wはeye移動を要求する。Camera帰属のないログを特定Cameraのエラーと断定せず、Camera timelineと照合する。

記録には、実行対象、入力条件、現在のrevision、テスト名またはRun ID、結果、未検証項目を残します。固定の過去件数や性能値を閾値にせず、必要な性能目標は対象デモの受入仕様で定めます。

## Terminal性能計測

`Tools/Invoke-OmniTerminalPerformance.ps1` は `Assets/Scenes/Terminal/TerminalScene.unity` のScene View性能を固定条件で採取します。開始前に未保存Scene、compile失敗、相対出力パスを拒否し、`TestResults/TerminalPerformance/<RunId>/` へmanifest、環境、workspace fingerprint、Profiler `.data`、summary、frames、markers、allocations、条件スクリーンショットを保存します。計測前に、Scene canvas上のRenderer画素と空背景画素のOSスクリーン座標を確認し、`RendererScreenX/Y` と `BackgroundScreenX/Y` へ渡します。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File Tools/Invoke-OmniTerminalPerformance.ps1 `
  -RendererScreenX 1200 -RendererScreenY 600 `
  -BackgroundScreenX 1700 -BackgroundScreenY 800
```

正式条件は120 warmup＋600 sampleを3回、正順・逆順・正順で実行します。`SV-04`だけはOverlayを表示したまま計測セッション限定hover停止を使用し、終了、例外、Play Mode遷移、Domain Reloadで通常値へ復元します。`SV-07`は3軸Grid平面だけを停止します。開始・終了のworkspace fingerprintが異なるrunは無効です。

Scene View hover原因を`CONFIRMED`とするには、`SV-03`が`SV-01`より3回ともP50またはP95で1 ms以上かつ15%以上悪化し、`SV-04`で差の80%以上が回復し、専用marker合計がMain Thread差の70%以上を説明する必要があります。修正後は`SV-03`と`SV-01`のP50/P95差を1 ms未満または10%未満とし、修正後P95へ15%または1 msの大きい方を回帰guard bandとして設定します。Standaloneは同じrevisionの`build-performance:Terminal`で生成したWindows 64-bit Development IL2CPP Playerだけを比較対象にします。
