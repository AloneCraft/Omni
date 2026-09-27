# Phase03 完了: 照明位置契約の回帰

> この文書はPhase03検証完了時の記録です。記録後、テストと文書は `68af02e2` にコミットしました。最終検収後の状態は `../../State.md` を参照してください。

2026-09-27。対象 `D:\Unity\6.6\Omni`、branch `0.1.0`、基準HEAD `51a2ec1f6ddc3117aa2cf555e2fda08debcc81bb`。Phase02はこのコミットに保存済み。本フェーズの変更は既存テスト3ファイルと記録文書で、production変更はありません。

## 実行結果

既存 `run-brg-resident-regression-tests` を変更前後各1回実行しました。fixture全体を含む既存filterのため、テスト追加に伴う自動化/asmdef変更は不要です。

| Fixture | 基準PASS / total | 最終PASS / total |
| --- | --- | --- |
| OmniLightProbeSpaceTests | 11 / 11 | 14 / 14 |
| OmniAdaptiveProbeVolumeSpaceTests | 31 / 31 | 33 / 33 |
| OmniLightProbeSpaceValidatorTests | 2 / 23 | 23 / 23 |
| RadialSceneBatchCoreTests | 9 / 9 | 9 / 9 |
| RadialSceneBatchRendererServiceTests | 40 / 40 | 40 / 40 |
| RadialSceneResidentStateIndexTests | 11 / 11 | 11 / 11 |
| RadialBrgSceneMaterialCollectionTests | 4 / 4 | 4 / 4 |
| 合計 | 108 / 129、失敗21 | 134 / 134、失敗0 |

双方skip 0。最終XMLは開始05:53:40Z、終了05:54:04Z、所要23.72秒。応答成功、要求後に更新されたXML、完全修飾test名で追加分の実行を確認しました。

## 既存失敗と修正

基準21件は `OmniLightProbeSpaceValidatorTests.CreateScene` における `InvalidOperationException: Cannot create a new scene additively with an untitled scene unsaved.` で、検証対象のassertより前に停止していました。既存OneTimeSetUpはbatchmodeだけでanchorを準備していたため、open EditorのTest Runnerが用意したuntitled Sceneを扱えていませんでした。

fixture内だけを修正し、clean・単一のuntitled Scene（空または既定Camera/Lightのみ、子なし・追加Componentなし）をGUID付きの試験所有anchorとして保存します。名前付きSceneや未保存編集は保存しません。teardownは所有anchorだけを閉じて削除し、他のloaded SceneをSingle-closeしません。固定名bootstrapの事前削除もなくしました。既存の製品期待値を緩和せず、21件は最終実行で全て成功しました。

## 追加した境界と所有者

| 実契約 | 追加検査 | 判断 |
| --- | --- | --- |
| Probe: display float world → nearest display root inverse → baked root | resident位置を現在Renderer Transformと変え、外側/内側mapping・中間親・回転・非一様scaleを配置。手計算 `(6,28,62)→(1,2,3)→(13,-16,26)` と比較 | Root階層・入力元・変換順を外から固定。位置変換とSH方向の正当性は別 |
| Probe: probeAnchorがあればresident/mappingを迂回 | 既存anchor試験をresident位置有限/NaNの2条件へ。成功・anchor位置・空reasonを確認 | 不要なresident入力を先に拒否する回帰を検出 |
| Probe: 最終位置の有限性 | 有限float.MaxValueのresident位置と有限baked scale 2で変換後overflow。falseと非空reasonを確認 | 失敗時out値を新しい仕様として固定しない |
| APV: worldOffsetの有限性 | 有限の+Max/-Max原点差だけがoverflowしても拒否 | 同一基底/単一mapping/有限matrixという既存条件だけでは足りない境界を固定 |
| APV: runtime clone/overrideの寿命 | 適用→weight不正→解除→weight修復と新位置適用。shared profile/値は不変、runtime clone同一 | 同期TryRefreshNowの契約。Editorフレーム自動更新やGPUを代替したと報告しない |

追加は4メソッドと既存1メソッドのparameter化によるnet5ケース。既存float許容差・既存期待値は不変です。

`OmniLightingSpace` の位置APIはLogical差分を先に計算してfloat境界へ出す一方、Probeはfloat点、APVは同一基底で平行移動だけです。null Root、複数mappingの扱い、失敗通知、状態所有も異なります。Assets/Tools検索ではLightingSpaceの位置APIの実呼出しは定義以外になく、型の生成/設定/参照だけが見つかりました。新Core、Context、interface、汎用TransformPoint、asmdefは不要と判断します。

## 環境・復元・保証範囲

- Unity6000.6.0f1、D側Editor PID38444。外部編集batchでRefresh/compile各1回、Domain Reload9→10。最新Tundra成功は保存Editor.logの9,337行。C# error0、今回unique warning2はPhase02にもあったOmniProductSceneLayoutTestsのCS0618と一致、新規警告0。
- 基準4,094ファイル中4,091はSHA-256一致、差分はProbe/APV/Validatorテスト3ファイルのみ。production、Shader、serialized/GUID、Scene/Bake、Packages/ProjectSettingsは不変。テスト用一時Scene資産は残存0。
- TerminalSceneのみloaded、dirty=false。Logical raw、姿勢/pivot/size、selection、Radial/BRG/culling設定は一致。View Entity IDだけDomain Reloadで29686813982529→20890720960330に再採番。playing/compiling/updating=false。
- `.gitignore`の変更と`TestResults/testlog.txt`のstaged削除は維持。Stage/commitの混入なし。Phase03の変更は未コミット。
- NOT RUN: SH方向、APV GPU/streaming、ベイク互換、Player、性能。Phase02のUnlit観測とPhase01のLogical128旧資産checker失敗は別問題として維持。

読み取りの独立レビューで、試験所有anchorのcleanup、APV state/clone cleanup、Probe手計算期待値、production無変更について必須修正なし。change-trace-sync分類はlocal-only（テスト実行基盤と既存契約の回帰追加）で、公開API/データ/製品仕様は変更していません。

## 証跡

完全版: `TestResults/SpatialRefactor/Phase03-20260927/`。

- `baseline/workspace.json`: HEAD、既存差分、4,094基準hash。
- `baseline/brg-resident/` と `candidate/brg-resident/`: 応答、結果XML、test名・失敗情報。
- `candidate/hash-comparison.json`、`candidate/acceptance-state.json`、`candidate/Editor.log`、`candidate/compiler-warnings.txt`。
- `verification-summary.json`: 新旧件数、追加test名、旧失敗21件の成功、コンパイル/hash/復元の総括。

このHistoryには実行依頼、両XML、summary、hash比較、warning、実行helperも保存します。次はproduction無変更の最終検収1単位で、これ以上の共通化を前提にしません。
