# Omni QA Handoff

## 現在の実行枠

- Run ID: `QA-20260915-1001`
- Mode: `FOCUSED`
- 状態: `TIMEBOX_ENDED`（製品品質完了ではなく、今回の実行枠を終了）
- 開始: 2026-09-15 10:01:30 JST
- 終了期限: 2026-09-15 14:01:30 JST
- 新規作業停止: 2026-09-15 13:46:30 JST
- 実行枠終了: 2026-09-15 13:57:04 JST
- 終了理由: 新規作業停止時刻に達したため、既存変更の証拠固定と引き継ぎ更新を完了
- HEAD: `d435ef04c76e1ce47bceaea2a449efbb22daa5de`
- 開始時working-tree fingerprint: `A240C584F017DBA7EAF49E59BE0153F4688C12E3E8CF7D8902B44807BB5626C9`

## 現在の状態

- Unity `6000.5.10f1`、URP `17.5.0`、Input System `1.20.0`
- Windows 11 Home build 26200、Direct3D 12、NVIDIA GeForce RTX 4060 Ti
- 開始時のメインUnity PID: `49604`
- Scene: `Assets/Scenes/Demo/Earth to Moon/EarthToMoonStandardComparison.unity`
- 開始時: Play停止、Compile停止、Scene clean、Selection 0、Radial有効
- 既存の未コミット変更が87件あるため、全体reset／clean／無差別復元は禁止

## 作業中

- `UB-023` は実OS入力で `VERIFIED`。位置・角度の不正入力警告が保持され、再編集／正常入力で即時消去されることを画像で確認した。
- `UB-024` は `VERIFIED`。角度欄を `DoubleField` にし、Quaternion生成前に有限性とfloat表現範囲を検証する。`1e39`／`NaN` はUIだけで拒否され、視点不変、Console/Editor.log新規異常0件。
- `UB-025` は `VERIFIED`。Unity 6.5の廃止Object検索APIを順序非依存APIへ移し、コンパイル警告7件を0件にした。Planet Surface 151/151成功。
- `UB-026` は `VERIFIED`。販売用Policyに反するデバッグメニュー2件と移行済み旧互換属性18件を削除。Policy 4/4と関連ゲート計130件が成功。
- `UB-027` は `VERIFIED`。広範囲再コンパイルで追加露出した重複using、Galaxy廃止API、未使用fieldの警告8種も解消し、warning/error/Exception 0件。
- `UB-028` は `VERIFIED`。Q95.32で表現不能な旧境界値を現行契約へ直し、最小量子が `0.250 nm` と歪む表示をLogical正本からのSI整形へ修正。設定10/10、選択22/22、Culling 9/9、長さ書式10/10成功。
- `UB-029` は `VERIFIED`。TMP URP Lit/Unlit ShaderGraphへTMPフォールバック必須プロパティを追加。Focused 1/1、Shader Validator 42/42、新規Console異常0件。
- `UB-030` は `VERIFIED`。SmallScale fixtureを現行の自己中心Radial有効条件へ揃え、表現不能な1e30と失効したBounds/Near assertを現行契約へ更新。
- `UB-031` は `VERIFIED`。巨大原点のEnvelope中心計算を範囲安全な補間へ変更し、Q95.32中間overflowを解消。
- `UB-032` は `VERIFIED`。Dollyを整数比で丸め、ボタンOrbitを既存の連続位置・残差保持経路へ統合。24回転の1量子ドリフトを解消。
- `UB-033` は `VERIFIED`。無ズーム投影往復ではfloat sizeから再構成せず、切替前のLogical透視距離を保持。
- `UB-034` は `VERIFIED`。Scene Viewアンカーでhardware nearとlogical nearを分離し、viewごとのQ95.32 Nearを直接伝播。
- `UB-035` は `VERIFIED`。LogDepthの単独実行fixtureをactive Scene依存から分離し、現行WarpCamera override契約へ更新。Alt+RMB境界と自己中心MMB Panを実OS入力で各1/1成功。
- `UB-036` は `VERIFIED`。Omniが一時的に隠したRendererと利用者が隠したRendererの所有権を分離し、PickerとsceneClosing復元を修正。比較選択を実入力で1/1成功。
- `UB-037` は `VERIFIED`。Legacy/BRG画像差を対象存在と3px安定内部へ分解し、ラスタ境界差を変換不一致として誤検出しない契約へ更新。BRG resident 56/56成功。
- `UB-038` は `VERIFIED`。RMBドラッグ全段階同期とUnity native clutchの相互待ちを除去し、失敗後の入力解放・再前面化・Escape回復を追加。入力ブリッジ47/47、実OS入力総合1/1成功。
- `UB-039` は `VERIFIED`。fixtureによる意図的な視点置換へ不連続通知を追加し、`Stable without input`／`Move within bound`の誤警告を解消。
- `UB-040` は `VERIFIED`。投影可能だがシルエット辺0本の通常Meshへ有限投影外接矩形fallbackを追加。選択輪郭24/24、実OS入力総合1/1成功。
- SmallScale 30/30、WarpCameraSelection 16/16、RadialCullingBoundsBuilder 12/12成功。最新コンパイルはTundra成功でC# warning/error 0件。
- `OBS-004`: Unity Licensing Clientのentitlement照会404が成功したテスト後にもEditor.logへ出る。その後に`Successfully resolved entitlement details`が記録される周期を確認。製品由来の警告とは分離し、環境状態として追跡中。警告抑止はしていない。
- 実験後は角度 `0/0/0`、Scene clean、Selection 0へ復元済み。
- Computer UseはWindows sandboxのACL適用エラーで起動できなかったため、監査済みの `Tools/Invoke-OmniUserQaInput.ps1` をPID固定・アイドル確認付きで使用した。
- 現在版の既修正Focused回帰とGalaxy相互作用回帰は成功。
- 最終受入証拠: 選択輪郭24/24、入力ブリッジ47/47、実OS入力総合1/1。最新の`Tundra build success`は過去の実験中`error CS0117`より後で、現在のC# warning/errorは0件。
- `git diff --check`は内容エラーなし。既存working treeのLF→CRLF注意だけを出力した。

## 次の操作

1. ユーザーが次の実行枠を明示的に開始したら、`LogDepthSceneViewTests`クラス全体を現在版で実行し、07:52時点の残る失敗群を製品回帰・失効結果へ分類する。Focusedな実入力3件だけをクラス全体PASSへ拡大しない。
2. Consoleをクリアした各操作後に、Omni由来の警告・エラーとUnity Licensing 404を分離して差分確認する。
3. EarthToMoonStandardComparison、Galaxy、EarthToMoon、Saturnを実操作とS00〜S05段階Gateで巡回する。
4. 未実施coverageのうち、Editor lifecycle、Picking、Manager、Render paths、State restore、Asset pipeline、Demosを優先順にpairwise巡回する。
5. `OBS-003`: ShaderGraph全Harnessは196.7秒かかり自動化待機上限を超えるため、最終受入では結果XMLを遅延回収する。

## 人間確認

- `UB-009`: 既にRadial対応済みのScene外MaterialをManagerでどう表示・切替対象にするか。
- `UB-010`: Unity軸ギズモの補間を入力由来遷移として扱うか、Unity所有遷移として監視対象外にするか。
- `UB-012`: Saturnの日本語クレジットに使用するフォントとライセンス。

## 証跡

- 運用ルール: `QA_WORKFLOW.md`
- 機械状態: `qa/state.json`
- 追記履歴: `qa/history.jsonl`
- 既存の実操作計測: `TestResults/UserBugHunt/20260915/measurements-20260915.txt`
- 既存の全EditMode結果: `TestResults/UserBugHunt/20260915/full-editmode-0752.xml`
- UB-023/024実画面: `TestResults/UserBugHunt/20260915/ub023-*.png`、`ub024-*.png`
- Console警告修正後の正規回帰: `TestResults/UserBugHunt/20260915/planet-surface-after-console-warning-fix.xml`
- UB-028修正前後: `TestResults/UserBugHunt/20260915/culling-debug-before-fix.xml`、`*-after-fix.xml`
- UB-029修正前後: `TestResults/UserBugHunt/20260915/shadergraph-harness-current.xml`、`shadergraph-tmp-after-fix.xml`、`shader-pipeline-validator-after-tmp-fix.xml`
- UB-030〜034修正前後: `TestResults/UserBugHunt/20260915/small-scale-current.xml`、`small-scale-after-overflow-fix.xml`、`small-scale-after-navigation-fix.xml`、`small-scale-final.xml`
- Near/Bounds回帰: `TestResults/UserBugHunt/20260915/warp-camera-selection-after-near-fix.xml`、`radial-culling-bounds-after-small-scale-fix.xml`
- UB-035: `TestResults/UserBugHunt/20260915/logdepth-alt-right-boundary.xml`、`logdepth-self-centered-pan.xml`
- UB-036: `TestResults/UserBugHunt/20260915/logdepth-reference-comparison.xml`
- UB-037: `TestResults/UserBugHunt/20260915/logdepth-brg-comparison-diagnostics.txt`
- UB-038: `TestResults/UserBugHunt/20260915/logdepth-real-rmb-timeout-before-fix.xml`、`external-input-bridge-final.xml`
- UB-039/040実入力総合: `TestResults/UserBugHunt/20260915/logdepth-real-sceneview-final.xml`
- UB-040単体: `TestResults/UserBugHunt/20260915/selection-outline-final.xml`
