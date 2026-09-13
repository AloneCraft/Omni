# Omni ユーザー視点 Bug Hunt ログ

初めてOmniを触る利用者が、数分〜十数分の通常操作で遭遇する不具合を「発見→記録→再現→原因→修正→検証」で追跡する継続ログ。

- 開始: 2026-09-11 Session `BH-20260911`（Claude Code, omni-20）
- 作業場所: git worktree `G:\Unity\6.5\OmniBugHunt`（branch `bughunt/20260911`、基点 `3e98d36d`）
  - 理由: 本体 `G:\Unity\6.5\Omni` のUnity Editorは別セッション(Codex)がEarthToMoonのビルド・編集に使用中。自動化チャネル(`Temp/OmniOpenEditorAutomation/request.txt`)が単一スロットで衝突するため、別Unityインスタンスで検証する。
  - `Library/` と `.gitignore` 対象の `Assets/Omni/Generated/*` は本体からrobocopyで複製した。
- 状態の定義: Found / Investigating / Fixed(Unverified) / Fixed / Verified / Blocked
- Severity: Critical / High / Medium / Low

## 実操作の方法（次セッション向け）

1. worktreeのUnityを起動: `"C:\Program Files\Unity\Hub\Editor\6000.5.10f1\Editor\Unity.exe" -projectPath G:\Unity\6.5\OmniBugHunt`
2. 自動化コマンド: worktree側の `Tools/Invoke-OmniOpenEditorCommand.ps1 <command>`（worktreeの`Temp`を使うので本体と衝突しない）
3. 実OS入力・画面撮影: `Tools/Invoke-OmniUserQaInput.ps1 -UnityPid <pid> -Action shot|click|drag|wheel|key|fly ...`
   - 座標はUnityメインウィンドウ左上基準（`shot`画像のピクセル座標と同一）
4. Console確認: worktreeの `Logs/Editor.log`

## 一時措置（他セッション由来の問題への暫定対応）

| ID | 内容 | 理由 | 復元方法 |
|---|---|---|---|
| T-002（09-12 10:5x、解消済み） | Hierarchyの「EarthToMoon」行でシーン可視性トグル（目アイコン）を誤って押し、シーンを非表示にした。フォールドアウト矢印を狙ったつもりが30px左の可視性トグルに当たった | 本セッションの誤操作（他セッション由来ではない） | 直後に同じ目アイコン（x=1682,y=140）を再クリックしてONへ戻し、マウスを離した状態の撮影で目アイコンが消えていること＝可視であることを、誤操作前の撮影と同一に見えることで確認済み。Sceneファイルは変わらない（SceneVisibilityはEditorのセッション状態） |
| T-001（18:06、解消済み） | Omni Debug「カリングの使用」を誤ってOFFにした。UB-014検証の「デバッグを閉じる→設定を開く」の1クリック目が、直前に押したクリアボタンへのフォーカスで消費されて「デバッグ」が閉じず、2クリック目が「デバッグ」内のトグル（y=323）に当たった | 本セッションの誤操作（他セッション由来ではない） | 18:07に同トグルを再クリックしてONへ戻し、撮影で✓と注意書きの消失を確認済み。値はSessionState（`Omni.Debug.UseCulling`）でファイルは変わらない。以後はOverlayのクリックを1回ごとに撮影して確認する |

## サマリー

| 項目 | 値 |
|---|---|
| 発見 | 16（UB-001〜UB-016） |
| Fixed(Unverified) | 0 |
| Verified | 11（UB-001〜UB-006、UB-011、UB-013〜UB-016。全て実画面または実機計測＋自動テストで確認） |
| Blocked | 5（UB-007／UB-008：一度だけ発生し再現せず。UB-009／UB-010／UB-012：仕様・設計判断待ち） |
| 未修正Bug | UB-007、UB-008（再現待ち）、UB-009、UB-010、UB-012（判断待ち） |
| 最後に作業していたBug | UB-016（2026-09-12 Verified。グリッドの軸ラベルが表示されない。IMGUIへ縮退した描画を含むフレームをキャッシュが「完全」と記録していたのが原因。撮影で`-4000`〜`-11000`が出ることを確認）。その前にUB-014の残り項目を完了（距離ボタンは`sceneViewSize`でちょうど1.2倍を計測、「フォーカス前の視点へ戻る」はF直前の値へビット一致で復元、いずれも不変条件の破れ0件）。その前がUB-015（2026-09-12 Verified。GalaxyのPlay停止後に`lineMeshVertices=0, visibleDrawn=0`が持続することを実測して再現し、修正後は`344, 1`になることを同一手順で確認。回帰テスト3件追加。前セッションの「Play停止後グリッド消失」観察の正体だった）。その前がUB-014（18:10 Verified） |
| 次に行うべき操作 | (1) **次回テストに含める: EarthToMoonデモ本編の50〜55秒付近で目立つガタつき**（ユーザー報告。修正は他AIが担当するため本ログでは調査しない。修正後にデモを再生し、該当区間が滑らかか確認する） (2) Omni Manager「放射を適用」と標準⇄対数切替（Saturn。データ保全のため作業後にシーンを破棄） (3) 本体Unityの再起動でUB-001を反映（プロセス終了はユーザー判断） |

### 変更ファイル（このセッションでworktreeに加えたもの）
- `ProjectSettings/OmniEditorSettings.asset`（UB-001）
- `Assets/Omni/Editor/Viewport/Logical/SceneViewViewportController.cs`（UB-002）
- `Assets/Omni/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`（UB-005）
- `Assets/Omni/Editor/Viewport/OmniSelectionOutline.cs`、`Assets/Omni/Editor/Viewport/HighDensitySelectionOutline.cs`（UB-003、UB-007診断）
- `Assets/Omni/Editor/Diagnostics/OmniInvariantMonitor.cs`（UB-003、UB-006、UB-007診断）
- `Assets/Omni/Editor/Overlay/OmniSceneOverlay.cs`（UB-004）
- `Assets/Omni/Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs`（UB-006）
- `Assets/_Project/Editor/OmniOpenEditorAutomation.cs`、`Tools/Invoke-OmniOpenEditorCommand.ps1`（QA用 `save-active-scene-copy`）
- `Tools/Invoke-OmniUserQaInput.ps1`（新規：実OS入力・撮影ツール）
- `Docs/UserBugHunt.md`（本ログ）

### 変更ファイル（16:30以降、本体`G:\Unity\6.5\Omni`へ直接加えたもの。未コミット）
- `Assets/Omni/Editor/Manager/OmniManagerWindow.cs`（UB-011）
- `Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs`（UB-013：`ViewportVetoInvalidated`イベントと発火1行のみ）
- `Assets/Omni/Editor/Overlay/OmniSceneOverlay.cs`（UB-013：購読・解除、`AttachForTests`／`DetachForTests`。同ファイルにはUB-004の変更も入っている）
- `Assets/Omni/Editor/Manager/Tests/OmniManagerHotPathTests.cs`（UB-011テスト）
- `Assets/Omni/Editor/Manager/Tests/OmniNavigatorOverlayTests.cs`（UB-013テスト）
- `Assets/Omni/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`（UB-014：`NotifyEditingViewReplaced`と4関数の成功時呼び出し。同ファイルにはUB-005の変更も入っている）
- `Assets/Omni/Editor/Diagnostics/OmniInvariantMonitor.cs`（UB-014：`NotifyCameraDiscontinuity`のコメントのみ。同ファイルにはUB-003／UB-006の変更も入っている）
- `Assets/Omni/Editor/Manager/Tests/Logical/SceneViewViewportControllerTests.cs`（新規、UB-014テスト。`.meta`はUnityが生成）
- `Assets/Omni/Editor/Manager/Tests/OmniTestContractResolver.cs`（`EditingNavigationSource`定数、UB-014テスト用）
- `Assets/_Project/Editor/OmniOpenEditorAutomation.cs`（QA：回帰ゲートのテスト名22件を修正、`grid-submission-state`コマンド追加。同ファイルには`save-active-scene-copy`とCodexの未コミット変更も入っている）
- `Assets/Omni/Editor/Viewport/OmniGridDepthRenderer.cs`（UB-015：`OmniGridDepthReplayStatus`、`RenderCached`の戻り値型、`ShouldResubmitAfterReplay`）
- `Assets/Omni/Editor/Viewport/OmniEditorSpatialBoundary.cs`（UB-015：`DrawBoundaryGrid`のキャッシュ再生失敗時の再提出）
- `Assets/Omni/Editor/Manager/Tests/OmniGridDepthRendererTests.cs`（UB-015テスト3件）
- `Assets/Omni/Editor/Diagnostics/OmniSceneViewVerification.cs`（QA：`DescribeGridSubmissionState`）
- `Assets/Omni/Editor/Manager/Tests/OmniEditorSpatialBoundaryTests.cs`（UB-016テスト2件）
- `Tools/Invoke-OmniOpenEditorCommand.ps1`（QA：`grid-submission-state`を許可リストへ追加）

### 追加・変更したRegression Test
- `Assets/Omni/Editor/Manager/Tests/OmniEditorSettingsTests.cs`（新規）`LogViewportReconstruction`
- `OmniApproachDriverTests.FrameSelectedCommandContract_ReplacesOnlyExecuteCommand`
- `OmniInvariantMonitorTests.NotifySelectionOutlinePresented_UnprojectableTargetIsSkipped`
- `OmniInvariantMonitorTests.ResolveCameraMoveOrbitRadius`
- `OmniManagerHotPathTests.SceneChange_RefreshesSceneDependentTabsOutsideGui`（UB-011、本体）
- `OmniNavigatorOverlayTests.NaturalSceneGui_ViewportVetoInvalidationRefreshesExternalState`（UB-013、本体）
- `Omni.Logical.SceneViewViewportControllerTests`（新規6件：`TryPlaceEditingView`／`StepEditingDistance`／`RotateEditingView`／`ToggleEditingProjection`／`RestoreEditingView`／`NotifyEditingViewReplaced`。UB-014、本体）

### 全EditModeスイート（Omni.Manager.Tests、変更適用後）
- 2026-09-11 実行: passed=1320, failed=24, skipped=2（235秒）
- 失敗の分類（変更との関係）:
  - 環境要因: `LogDepthSceneViewTests`×6（外部OS入力ブリッジの応答ファイルが無い／要求が保留中＝`Invoke-OmniGalaxyExternalInput.ps1`未起動で実行したため）、`ShaderPatcherCorpusTests`（Generatedを本体から複製したため生成物とパッチャ出力が不一致）、`ShaderGraphDedicatedHarnessTests`（TMPマテリアルの`_TextureWidth`エラー）
  - 変更していないコード・既存契約: `OmniEditorPolicyTests`×2（`EarthToMoonAutomation`のTools/Omniメニュー、`OmniEditorSettings.cs`の`FormerlySerializedAs`）、`SphereLabelRigidAnchorTests`（ソース文字列契約）、`OmniLengthFormatTests`、`1e29`/`1e40`をLogicalScalarとして解析できない系（`OmniSelectionOutlineTests.CameraRelativeVertices_AtExtremeDistance_KeepObjectExtent`、`OmniEditorSpatialBoundaryTests`×2）
  - 要確認だったもの→**変更前HEADでも同一失敗（回帰なし）**: `git stash`でHEADへ戻して同じフィクスチャを実行し比較。`OmniSmallScaleNavigationTests` HEADも6件失敗（同じ6件）、`OmniEditorSettingsClippingTests` 1件、`OmniCullingDebugTests` 1件、`NearClipRenderTests` 1件、`OmniSelectionOutlineTests` 1件、`OmniEditorSpatialBoundaryTests` 2件。いずれも本セッションの変更前から失敗している既存課題。
  - 注意: 全スイート実行後、Scene Viewが最大化されたまま（Game/Hierarchy/Inspector非表示）になっていた。外部入力系テスト（`LogDepthSceneViewTests`）がタイムアウト失敗し最大化を戻さなかったとみられる（テスト基盤の後始末漏れ。製品不具合ではない）。実入力QAの前にShift+Spaceで戻し、全体スクリーンショットで確認すること。
  - 注意: テスト実行中に`OmniEditorSettings`が保存され`ProjectSettings/OmniEditorSettings.asset`が書き直される（値は現在のメモリ値）。stash比較時はこれと`.vscode/settings.json`の自動変更で`stash pop`が衝突した。

### 本体Omniへの統合（2026-09-11、ユーザー指示）
- worktreeの変更12ファイルを`git apply`で本体`G:\Unity\6.5\Omni`の作業ツリーへ適用（全てクリーン適用。`OmniOpenEditorAutomation.cs`はCodexの未コミット変更と共存）。新規4ファイル（`OmniEditorSettingsTests.cs`＋`.meta`、`Tools/Invoke-OmniUserQaInput.ps1`、本ログ）をコピー。本体はコミットしていない。
- **このファイル（本体側）が以後の正本**。worktree側`Docs/UserBugHunt.md`は統合時点の写し。
- 本体のUnity（統合時にプロセスは起動中）はメモリ上の`LogViewportReconstruction=1`を保持しているため、UB-001を本体で有効にするには本体Unityの再起動が必要。再起動前にOmni設定を保存すると`ProjectSettings/OmniEditorSettings.asset`が`1`へ書き戻されるので、コミット前に`m_LogViewportReconstruction: 0`を確認すること。
- 以後の修正もworktreeで検証→対象ファイルの差分だけを本体へ`git apply`する。
- 16:23 worktreeのUnity（OmniBugHunt）は正常終了していた（レイアウト保存→シャットダウンのログ、クラッシュダンプなし）。以後は本体Omniの起動中Unityで検証を継続。本体Unityの再起動は権限判定で拒否されたため未実施（UB-001は本体再起動後に有効。それまでは本体Consoleに`[Omni] TryMoveCamera`等が出る）。
- 本体での検証: 統合後に本体Unityで`refresh`→コンパイル成功（Codexの未コミット変更と共存）。`OmniInvariantMonitorTests` 17/17、`OmniApproachDriverTests` 22/22、`OmniEditorSettingsTests` 1/1 PASS。
- 統合時点のスナップショット: worktreeで`git stash create`した`45fb086c5e67b56d296762f00251328ce3a8ea19`（ブランチ・stash一覧は不変）。追加修正の増分パッチは worktreeで `git diff 45fb086c -- <files>` で作る。

### QA基盤メモ
- 2026-09-11 17:4x: `Assets/_Project/Editor/OmniOpenEditorAutomation.cs`の`run-galaxy-interaction-regression-tests`が、存在しないテスト名`Omni.Editor.Manager.Tests.SceneViewLogicalViewportVetoTests.TryGetViewportVeto_ActiveBrgOnlyTarget_DoesNotReportEmptyScene`を指定していた。このテストは同コマンドで一度も実行されていなかった（他のテストは走るので全体の件数からは気づけない）。実在は`Omni.Logical.SceneViewViewportVetoTests`（`Assets/Omni/Editor/Manager/Tests/Logical/SceneViewViewportVetoTests.cs`）。名前を修正した（本体、未コミット。同ファイルにはCodexの未コミット変更もある）。
  - 修正後: 17:43:35（relayログ）にドメインリロード＝コンパイル成功。`run-editmode-tests:Omni.Logical.SceneViewViewportVetoTests.TryGetViewportVeto_ActiveBrgOnlyTarget_DoesNotReportEmptyScene`で**1件実行・PASS**（完全名が実在テストと一致）。`run-galaxy-interaction-regression-tests`全体は重いので未実行。
- `run-editmode-tests:<名前>`はフィルタが一致しなくても**0件で成功**を返す。結果の件数を必ず確認する。
- 2026-09-12: **回帰ゲートのテスト名を全件監査し、22件の不一致を修正した**。`Assets/_Project/Editor/OmniOpenEditorAutomation.cs`のフィルタ文字列（完全修飾テスト名115件＋フィクスチャ25件）を、実在するnamespace／クラス／メソッドと突き合わせた結果、6コマンドが存在しない名前を指しており、その分のテストが**一度も実行されていなかった**。
  - 内訳(1) namespace誤り19件: `Omni.Editor.Manager.Tests.Logical<X>Tests` と書かれているが実在は `Omni.Logical.<X>Tests`（`NearClipCameraState` / `LinearReferenceMeshRendererSelfCenteredPicking`(9件) / `LinearReferenceMeshRendererBrgTargets` / `RenderProxyRegistry` / `TransformOwnership` / `TransformSync` / `RenderPose`）。`SceneViewLogicalRenderContextCacheTests`→`Omni.Logical.SceneViewRenderContextCacheTests`。
  - 内訳(2) メソッド改名3件: `OmniApproachDriverTests.FocusSelection_UsesChildLogicalBoundsAndRootChildSelectionToggleFarAndNear`→`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`、`OmniExternalInputBridgeTests.ValidateRequest_RightDragEndOutsideSceneView_RejectsRequest`→`..._AllowsCapturedRelativeDrag`、`OmniNavigationMathTests.SpaceLookIgnoreTermination_CompletesOnlyReleasedAppliedGesture`→`..._ContinuesWhileApplicationActive`。いずれも同じ対象を扱う後継テストへ対応付けた。
  - 影響コマンドと修正後の実行件数: `run-logical-projection-regression-test` **0件→1件 PASS**（このゲートは丸ごと空だった。CLAUDE.mdが日常ゲートとして推奨しているコマンド）、`run-camera-combination-regression-tests` 9件 PASS、`run-comparison-brg-target-tests` 5件 PASS、`run-overlay-brg-regression-tests` 161 PASS/2 FAIL（失敗は既知の`1e40`系のみ）、`run-galaxy-interaction-regression-tests` **124件 PASS**、`run-log-depth-tests`（外部入力ブリッジが要るため未実行）。
  - 監査手順（再実行可能）: 自動化ファイルから`"..."` + `"..."`の連結を畳んで完全修飾名を抽出し、`Assets`配下の`class <X>Tests`と`public void/IEnumerator <Method>(`を索引して突き合わせる。監査後の再チェックで不一致0件を確認済み。
  - **教訓**: 「PASSした」だけでは不十分で、**件数が期待どおりかを見ないと空のゲートに気づけない**。前セッションで1件見つかった同種の問題は氷山の一角だった。
- 2026-09-12: **Omni ManagerはUnityメインウィンドウの外に別ウィンドウとして開く**（実測 (2520,810) 616x541、モニタは3440x1440の1枚）。`Tools/Invoke-OmniUserQaInput.ps1 -Action shot`はメインウィンドウ矩形しか撮らないため、Omni Managerは写らない。「開いたのに出てこない」と誤認しやすい。撮るときは`CopyFromScreen`でその矩形を直接撮る。ウィンドウ一覧は`EnumWindows`でUnityのPIDを絞ると出る。
- 2026-09-12: **Scene Viewのグリッド描画経路は画面から判別できない**。GPU深度経路とCPU(IMGUI)フォールバック、さらにキャッシュ再生と完全提出があり、見た目は同じになる。`grid-submission-state`の`fixedCacheHit`／`lineMeshVertices`／`visibleDrawn`／`labelRects`／`gridQuads`を先に読むこと（UB-015・UB-016はどちらもこれが無いと切り分けられなかった）。

### コミット状況
- worktreeブランチ`bughunt/20260911`は未コミット（ユーザーのコミット指示待ち）。本体`G:\Unity\6.5\Omni`へは何も変更していない。
- コミット時に**含めない**Unity自動変更: `.vscode/settings.json`、`Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF-Fallback.asset`（TMP動的アトラス。本体でも同様に変化している）、`ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json`、`OmniBugHunt.slnx`。コミットは上記「変更ファイル」＋テスト＋`.meta`をパス指定で行う。

## Bug一覧

| ID | Severity | 状態 | Scene | 機能 | 症状（要約） |
|---|---|---|---|---|---|
| UB-016 | Medium | Verified | 全Scene（EarthToMoon／Galaxy／LogicalTransformで確認） | Scene View グリッドの軸ラベル（座標の目盛り） | グリッドの軸ラベルが表示されない。ラベルは毎Repaint 12個生成されているのに、GPU glyph化が必ず失敗してIMGUIへ縮退し、キャッシュ再生フレームでは誰も描かない |
| UB-015 | Medium | Verified | 全Scene（Galaxyで実測） | Scene View グリッド／境界キューブの辺・ラベル（GPU深度描画） | Play停止後、カメラを動かすまでグリッド線・境界キューブの辺・軸ラベルが描かれない（境界キューブの面だけ残る） |
| UB-001 | Medium | Verified | 全Scene（Galaxyで確認） | Console / Scene View操作 | ホイール1ノッチ・F・視点変更ごとに`[Omni] TryMoveCamera`/`[Omni] Wheel`/`[Omni] Viewport rebuild`の長文診断ログがConsoleへ出る |
| UB-002 | Medium | Verified | Galaxy | Frame Selected (F) | Hierarchyでオブジェクトを選び、Hierarchyにフォーカスがある状態でFを押してもScene Viewが対象へ移動しない（ダブルクリックは動く） |
| UB-003 | Low | Verified | Galaxy | 選択輪郭 / 不変条件モニタ | 画面外の対象を選んだだけで「不変条件の破れ『Selection outline presented』」警告がConsoleとステータスバーに出る |
| UB-004 | Low | Verified | Galaxy | Omni Overlay 状態表示 | Overlay表示中・Radial有効なのに状態欄が「標準描画（ワープなし・オーバーレイ非表示中）」のまま更新されない（再コンパイル後、Overlay表示切替後も継続） |
| UB-014 | Low | Verified | EarthToMoon（本体、全Scene共通） | Omni Overlay「設定」の編集ナビゲーションボタン／不変条件モニタ | 「右15°」などのボタンで視点を回すと、正常に回るのにConsoleとステータスバーに「不変条件の破れ『Stable without input』」が出る |
| UB-013 | Medium | Verified | EarthToMoon（本体、全Scene共通） | Omni Overlay 状態欄（高精度ビューポート警告） | シーンを開き直すと、BRGが全Rendererを正常に所有した後も「⚠ 高精度ビューポートが無効です（Radial対象が1つもありません）」が出たまま消えない。カメラを動かすと消える |
| UB-012 | Low | Blocked（仕様判断：フォント/ライセンス） | Saturn（本体） | TMPテキスト（Voice Credit） | Game View右下のクレジット「VOICEVOX:九州そら」が「VOICEVOX□□□□」と豆腐表示になり、Consoleに欠落グリフ警告が4件出る |
| UB-011 | Medium | Verified | EarthToMoon→Saturn（本体） | Omni Manager マテリアルタブ | シーンを切り替えてもマテリアルタブのシーン概要・一覧が前のシーン（EarthToMoon）のまま。上部のスイッチ集計だけ新シーン（Saturn）に更新され、同一ウィンドウ内で2シーンの情報が混在する |
| UB-010 | Low | Blocked（設計判断） | EarthToMoon（本体） | Scene View 軸ギズモ（Top/Right等）／不変条件モニタ | 軸ギズモの矢印をクリックすると、Unity標準の軸切替アニメーションの各フレームが「Stable without input（入力なしで回転）」として数えられ警告される（X軸1回で27→39回） |
| UB-009 | Medium | Blocked（仕様判断） | EarthToMoon（本体） | Omni Manager マテリアル一覧／標準⇄対数スイッチ | Radial化済みシェーダーを直接使うマテリアル（Scene外の独自.mat）が「未生成」10件・「Omni 対応済 0」と表示され、実際はRadial描画中なのに「標準レンダリング／対数レンダリング」のどちらのラジオも未選択になる |
| UB-008 | Medium | Blocked（再現できず） | LogicalTransform | Hierarchyダブルクリック／F（再コンパイル直後） | スクリプト再コンパイル直後の最初のHierarchyダブルクリックでScene Viewが対象へ移動せず、Consoleに`[Omni] Viewport rebuild ... 拒否（上限超過のため未適用）`が出る。2回目以降は動く |
| UB-007 | Low | Blocked（再現できず） | LogicalTransform | 選択輪郭 / 不変条件モニタ | Hierarchyで「5m」をダブルクリックすると、輪郭は正しく描かれているのに「Selection outline presented」破れ（target=5m, segments=0）が1回記録・警告される |
| UB-006 | Low | Verified | Galaxy | Alt+LMB Trackball Orbit（自己中心Radial）/ 不変条件モニタ | 遠方の天体（Mars）を選んでAlt+左ドラッグでOrbitすると「不変条件の破れ『Move within bound』 moved 1.53e6m in one frame (bound 8m)」が出る |
| UB-005 | Low | Verified | Galaxy | F（自己中心Radial）/ 不変条件モニタ | 遠方の天体へF・ダブルクリックでフォーカスすると「不変条件の破れ『Move within bound』／『Stable without input』」警告がConsoleとステータスバーに出る |

## 既知・対象外として扱った観察

| 観察 | 判断 | 根拠 |
|---|---|---|
| Galaxy操作後にScene `Galaxy*`がdirty、Earthの名前が`f`に変わっていた | **テスト手順の誤り（製品不具合ではない）**。選択済みHierarchy項目の再クリックでUnity標準のリネームが始まり、続けて送ったFキーが名前として入力された。名前はInspectorで`Earth`へ戻した | `save-active-scene-copy`で保存したメモリ上Sceneとディスクの差分で確認。Hierarchy操作テストでは「選択済み項目を再クリックしない」 |
| メモリ上のMain Camera（RadialCamera＋Logical Transform）のUnity Transformが`(0,0,0)`、ディスクは`(46384740, 50455616, 286148000)` | 観察のみ（Logicalが正本でUnity Transformはカメラ相対proxyという設計どおりと判断）。dirty化の原因ではない。保存するとScene差分が出る点は将来の改善候補 | 同上の差分。Undo履歴にもTransform変更は無い |
| Galaxyの星空（何も描かれていない場所）をクリックすると`Pair_EarthSaturn/Saturn/Ring`が選択され、画面下に巨大な選択輪郭が出る | Unity標準と同じ（Pickingはテクスチャα無視でメッシュに当たる）。ほぼ透明な環の外周部に当たった。製品不具合ではない。ただし初見では「空クリックで何か選ばれた」と感じる | 選択後のHierarchy/Inspector（Ring）と輪郭の形状 |
| Alt+左ドラッグ（水平）でOrbitすると水平線が約17.6°傾く | 設計どおり（Trackball Orbit、`m_TrackballOrbitEnabled: 1`）。Unity標準のターンテーブル型Orbitに慣れた利用者には違和感。仕様判断のため変更しない | `4643dd73 選択オブジェクト固定Trackball Orbitを実装` |
| Play停止直後、原点付近の視点でScene Viewのグリッド線が一時的に消えていた（Galaxy） | **UB-015として確定・修正済み**（2026-09-12）。GalaxyでPlay→停止し、カメラに触れずに`grid-submission-state`を読むと、修正前は`fixedCacheHit=1, lineMeshVertices=0, visibleDrawn=0`が18秒後も持続＝86本の線が1本も描かれていなかった。修正後は同一手順で`lineMeshVertices=344, visibleDrawn=1`。詳細はUB-015へ移した。LogicalTransformで再現しなかったのは、Sceneごとの設定差でキャッシュキーが変わり1 Repaintで復帰するため | UB-015の修正前後の`grid-submission-state`実測 |
| Build Settings先頭のLogicalTransformでPlayすると「'5000m' はLogicalTransform配下ですが、マテリアルがRadialに非対応のためRadialカメラでは非表示です」警告が出て、Game Viewから5000mの球が消える（Scene View編集時は表示） | 仕様どおりの診断（`RadialGlobalRenderSystem` `NonRadialRendererHidden`）。球はURPパッケージ既定`Lit.mat`のままで、Radial版`Assets/Omni/Generated/Packages/.../Lit.mat`は生成済みだがSceneへ未適用。Scene Viewで見えるのは10000m安全圏内を標準描画する経路のため。**改善候補（仕様判断）**: 同梱サンプルを変換済み状態で保存する／初回に「Radial化」を促すUI。製品仕様の変更になるため今回は変更しない | Console警告、Scene YAMLのマテリアルGUID `31321ba1…`＝URP `Lit.mat` |
| EarthToMoon（本体、Codex作業中）Play→HUD「再生 / 一時停止」で、右上が「本編 / 一時停止」なのに再生中に見えた | **読み違い（不具合ではない）**。HUDは0.1秒ごとに`PlayableDirector.state`から表示を更新しており、再現試験3回（自動開始前クリック・後クリック・連続トグル）で表示と時間の進行は常に一致。13.8秒の2枚は同じ一時停止時点を撮っていた | `h-a*`〜`h-r*`の表示と時刻の連続サンプル、`EarthToMoonHud.Update` |
| EarthToMoon HUD右上の文字（OMNI/0.1、本編/自動移動、NASA+PROCEDURAL）が明るい空を背景にするとほぼ読めない | 見た目の軽微な課題（Codex作業中デモ。今回は変更しない） | 再生8〜11秒の切り抜き |
| 自動化が一切応答しなくなった（CPU 0%、`Responding=True`） | **QA手順の問題**。Win32メインメニューを開いてEscを1回送っただけではメニューバーが選択モードに残り、Editorのupdateが止まる。Escをもう1回送ると即復帰 | CPUサンプリング0.00秒→2回目Esc後2.58秒/2秒、自動化応答再開 |
| Omni Managerの3タブ（マテリアル／シェーダー／ベイク）をEarthToMoonで一巡した | **新規不具合なし**。マテリアルタブはUB-009がそのまま再現（10件すべて「未生成」、Omni 対応済 0、標準/対数ラジオがどちらも未選択）。シェーダータブは`Lit.shader`が「生成済」使用数1470で、マテリアル側の使用数合計（994+125+76+27+152+57+36+1+1+1=1470）と一致。ベイクタブは「『EarthToMoon』はまだベイクされていません。」の案内のみ。破壊的ボタン（放射を適用／生成／ベイク）は押していない | 2026-09-12のOmni Manager撮影3枚 |
| Omni Manager表示のON/OFFとOverlayチェックボックスの同期 | 正常。ウィンドウのXで閉じるとOverlayの「Omni Manager を表示」も自動でOFFになる（撮影で確認）。状態のズレなし | 同上 |
| Galaxyで木星/土星級の巨大球に近いと、球が角ばった箱状に崩れて見える | 既知の仕様上の限界。今回は修正しない | `Docs/対数(Radial)ビューで巨大な球のper-vertexワープが崩れて見える根本原因と、却下済みの誤仮説.md`。剛体アンカーワープは間隔精度とのトレードオフでユーザーが取り消し済み |

## Bug詳細

### UB-001 通常操作でConsoleに診断ログが大量に出る
- 発見: 2026-09-11 BH-20260911
- 対象Scene: 全Scene（Galaxyで確認）
- 対象機能: Scene View操作（Wheel / F / 視点再構築）、Console
- Severity: Medium（毎操作でConsoleが埋まり、本物のエラー・警告を見落とす。初回利用者は異常と誤解する）
- 状態: Verified（Editor再起動後、Galaxyでホイール3ノッチ・Fを実入力しConsoleに`[Omni]`ログ0件）
- 症状: ホイール1ノッチごとに`[Omni] TryMoveCamera: requested=(...)`と`[Omni] Wheel: deltaY=...`、Fやダブルクリック後に`[Omni] Viewport rebuild: ...`がLog出力される。
- 再現手順:
  1. Galaxy.unityを開く
  2. HierarchyでEarthをダブルクリック（フォーカス）
  3. Scene View上でホイールを3ノッチ回す
- Expected: 通常操作ではConsoleに何も出ない（診断ログは開発者が明示的に有効化したときだけ）
- Actual: 1ノッチにつき2件、長い座標付きログが出る
- 推定原因: `OmniEditorSettings.m_LogViewportReconstruction`のコード既定値は`false`だが、コミット済みの`ProjectSettings/OmniEditorSettings.asset`に`m_LogViewportReconstruction: 1`が保存されている（2026-08-22 `214f8a1f`で混入）。UIに切替がないため利用者は止められない。
- 関連ファイル: `ProjectSettings/OmniEditorSettings.asset`、`Assets/Omni/Editor/State/OmniEditorSettings.cs`
- 修正内容: 共有設定`ProjectSettings/OmniEditorSettings.asset`の`m_LogViewportReconstruction`を`0`へ戻した（コード既定値と一致）。
- 検証方法: `OmniEditorSettings`は`ScriptableSingleton`でドメインリロード後もメモリ値（1）を保持するため、ファイル修正だけではログが止まらないことを実機で確認済み。Editor再起動後にGalaxyでホイール・Fを行いConsoleに`[Omni] TryMoveCamera`/`Wheel`/`Viewport rebuild`が出ないことを確認する。
- 注意: 再起動前に何かOmni設定を変更すると`Save(true)`でメモリ値1がファイルへ書き戻される。コミット前にファイルが`0`であることを確認する。
- Regression test: `Assets/Omni/Editor/Manager/Tests/OmniEditorSettingsTests.cs` `LogViewportReconstruction`（共有設定ファイルが`m_LogViewportReconstruction: 0`であること）。EditMode 1/1 PASS。

### UB-002 HierarchyフォーカスでのFがScene Viewをフレーミングしない
- 発見: 2026-09-11 BH-20260911
- 対象Scene: Galaxy
- 対象機能: Frame Selected（F）
- Severity: Medium（Unity標準の基本操作。回避策はScene Viewをクリックしてから F、またはHierarchyダブルクリック）
- 状態: Verified
- 再現手順:
  1. Galaxy.unityを開く（Scene ViewはRadial・Omni Overlay表示の既定状態）
  2. Hierarchyで Universe/Lineup/Earth をクリック
  3. マウスをScene View上へ移動するが、クリックせずにFを押す（キーボードフォーカスはHierarchy）
- Expected: Unity標準と同様にScene ViewがEarthへフレーミングされる
- Actual: Scene Viewは移動しない（Logical位置 1.53e1 のまま）。`scene-navigation-state`で`focusedSceneView=0`
- 推定原因: Omniの論理F入口`FrameSelectionShortcut`／`OnBeforeSceneGui`は`EditorWindow.focusedWindow==sceneView`を必須にしている。Hierarchy側のFはUnity標準の`FrameSelected`経路でSceneViewの（仮想化されている）ネイティブpivotを動かすだけで、論理視点へ届かない。
- 関連ファイル: `Assets/Omni/Editor/Viewport/Logical/SceneViewViewportController.cs`
- 確定した原因（一時Debug.Logで実測）: Scene Viewにキーボードフォーカスがないとき、FはUnity標準のメインメニュー「Frame Selected in Window under Cursor」(`SceneView.FrameSelectedMenuItem`)が処理し、マウス下のウィンドウ→Hierarchyなら続けて`lastActiveSceneView`へ`ExecuteCommand "FrameSelected"`を`SendEvent`する。Hierarchyダブルクリックも`FrameLastActiveSceneView()`で同じコマンドを送る。Scene Viewでは`beforeSceneGui`／`duringSceneGui`の後の`CommandsGUI`がUnity標準`FrameSelected()`（float Bounds）を実行するが、自己中心Radialの仮想論理視点には反映されない。Omniの論理Fは「Scene Viewにフォーカスがある」ShortcutとHierarchyダブルクリック専用フック（`OnHierarchyItemGui`→delayCall）にしか接続されていなかった。
- 修正内容: `OnBeforeSceneGui`で`ExecuteCommand "FrameSelected"`を`FocusSelection`へ置き換え`Use()`する（`ShouldHandleFrameSelectedCommandForTesting`）。これで Hierarchy上のF／Edit>Frame Selected／Hierarchyダブルクリックが同一入口になる。二重フォーカスを避けるため、ダブルクリック専用フック（`hierarchyWindowItemByEntityIdOnGUI`登録・`OnHierarchyItemGui`・`s_HierarchyFocusPending`）を撤去。`FrameSelectedWithLock`とValidateCommandはUnity標準のまま。
- 検証方法: Galaxyで Hierarchy展開→Earthを1回クリック→マウスをHierarchy上に置いたままF → Logical 8.10e7/0/3.46e7へフレーミング、Earth輪郭が中央（実画面）。Marsダブルクリック→Marsへ1回だけフレーミング（二重適用なし）。2回目のFで距離が変わらないのはScene ViewフォーカスのFでも同じ（自己中心Radialの`FocusEditingSelection`は常に同じ距離）で回帰ではない。
- Regression test: `OmniApproachDriverTests.FrameSelectedCommandContract_ReplacesOnlyExecuteCommand`。`OmniApproachDriverTests` 22/22 PASS。

### UB-003 画面外の選択対象で不変条件違反の誤警告
- 発見: 2026-09-11 BH-20260911
- 対象Scene: Galaxy
- 対象機能: 選択輪郭 / `OmniInvariantMonitor`
- Severity: Low（誤警告。操作は可能だがConsole/ステータスバーに黄色警告が出て不具合に見える）
- 状態: Verified
- 再現手順:
  1. Galaxy.unityを開いた直後（Scene Viewは原点付近）
  2. Hierarchyで Earth をクリック（Earthは画面外）
- Expected: 画面外の対象は輪郭が描かれないのが正常なので警告は出ない
- Actual: `[Omni] 不変条件の破れ「Selection outline presented」を検出しました。 No outline segment reached the Scene View. target=Earth, segments=0`
- 推定原因: `OmniSelectionOutline.Draw`は描いた線分数だけを`NotifySelectionOutlinePresented`へ渡し、監視側は`segmentCount==0`を無条件にFailにしている。対象がビュー外・背後で「描けないのが正しい」場合を区別していない。
- 関連ファイル: `Assets/Omni/Editor/Viewport/OmniSelectionOutline.cs`、`Assets/Omni/Editor/Viewport/HighDensitySelectionOutline.cs`、`Assets/Omni/Editor/Diagnostics/OmniInvariantMonitor.cs`
- 修正内容: 輪郭描画（通常・高密度・Boundsフォールバック）が「頂点がカメラ前方へ1つでも投影できたか」を`projectable`として監視へ渡す（`OmniSelectionOutline.AnyProjectedVertex`）。姿勢解決・頂点変換の失敗は本物の欠落としてprojectable=trueのまま。監視は「0本かつ投影不能」をSkip、「0本かつ投影可能」をFailにし、重複抑止を（対象, 結果種別）で行う（Skip→Failの遷移を隠さない）。
- 検証方法: Galaxy再読込直後（Earthはカメラ背後）にHierarchyでEarthを選択しても警告が出ないことを確認。Earthへフォーカス後は輪郭が描かれる（実画面）。
- Regression test: `OmniInvariantMonitorTests.NotifySelectionOutlinePresented_UnprojectableTargetIsSkipped`（Skip／Skip後のFail／Pass）。16/16 PASS。

### UB-004 Overlay状態欄が「オーバーレイ非表示中」のまま更新されない
- 発見: 2026-09-11 BH-20260911
- 対象Scene: Galaxy
- 対象機能: Omni Overlay 状態欄（`BuildRadialStatusText`）
- Severity: Low（表示だけの不整合。ただし「ワープなし」と読めるため利用者はRadialが効いていないと誤解する）
- 状態: Verified
- 再現手順:
  1. Omni Overlayを非表示にする
  2. 非表示中に選択を変える（状態欄の再計算がdirtyになる）
  3. Overlayを再表示する（再コンパイル直後にも同じ順序が起きる）
- Expected: 状態欄が「中心 = このScene Viewカメラ / Curve: SmoothLinearLog S=…」
- Actual: 「標準描画（ワープなし・オーバーレイ非表示中）」のまま（`describe-radial-warp-state`は`overlayHidden=0`）
- 原因: 状態欄は`RefreshCoordinator`がdirtyのときだけ再計算される。`OverlayHidden`は通知の無い自動プロパティで、`OnCreated`／`OnDisplayedChanged`は書き換えるだけでdirtyにしない。非表示中に計算された文言が再表示後も残る。
- 関連ファイル: `Assets/Omni/Editor/Overlay/OmniSceneOverlay.cs`
- 修正内容: `CreatePanelContent`の戻り値を`m_PanelContent`に保持し、`OnCreated`／`OnDisplayedChanged`で`OverlayHidden`更新後に`RefreshCoordinator.MarkExternalStateDirty()`＋Repaint。
- 検証方法: Overlay非表示→Moon選択→再表示で状態欄が「Curve: SmoothLinearLog S=1.00e0」になることを実画面で確認。Galaxy再読込直後も正しい文言。
- Regression test: なし（Overlayインスタンス生成を伴い自動化が重い）。手動確認手順は上記。

<!-- テンプレート
### UB-XXX 題名
- 発見: 2026-09-11 BH-20260911
- 対象Scene:
- 対象機能:
- Severity:
- 状態:
- 症状:
- 再現手順:
  1.
- Expected:
- Actual:
- 推定原因:
- 関連ファイル:
- 修正内容:
- 検証方法:
- Regression test:
-->

### UB-005 自己中心RadialのFで不変条件違反の誤警告
- 発見: 2026-09-11 BH-20260911
- 対象Scene: Galaxy
- 対象機能: F（自己中心Radial Scene View）／`OmniInvariantMonitor`
- Severity: Low（誤警告。フォーカス自体は正しく動くが、Console／ステータスバーに黄色警告が出て不具合に見える）
- 状態: Verified（修正前後を同一手順・同一診断＋撮影で確認）
- 再現手順:
  1. Galaxy.unityを開く（既定の自己中心Radial）
  2. Hierarchyで Universe/Lineup/Earth を選択し、Scene Viewタブをクリックしてフォーカス
  3. Fを押す（またはHierarchyでダブルクリック）
- Expected: 警告なし（Fは意図した大移動）
- Actual: `不変条件の破れ「Stable without input」 Logical camera moved 49331921m with no input`、Hierarchy経由では`「Move within bound」 Logical camera moved 88130277m in one frame (bound 8m)`
- 推定原因: 監視は`NotifyFocusFrameApplied`を受けたフレームだけ移動を免除する。自己中心Radialの`FocusEditingSelection`（`SceneViewEditingNavigation.cs`）は視点を動かすのに通知しない。非自己中心の`FocusSelection`は通知している。
- 関連ファイル: `Assets/Omni/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`
- 修正内容: `FocusEditingSelection`の成功時に`OmniInvariantMonitor.NotifyFocusFrameApplied(view, Selection.activeGameObject, true, ...)`を呼ぶ。監視側の既存免除（Intentional F focus frame movement）が効くようになる。
- 状態更新: Verified。Editor再起動直後（不変条件ログの初回抑制がリセットされた状態）にGalaxyでEarth選択→Scene ViewタブでフォーカスしてF→Logical 8.10e7/0/3.46e7へ移動し、警告0件。
- 検証方法: 上記再現手順を再起動後の新規セッションで実施。
- 観察: Earthへフォーカスしても球が見えないのは、Fが現在の向き（Yaw 225°）を保つため視線がLineupの隣のNeptune（半径2.46e7m、視線との最短距離約2.19e7m）を貫くことによる正しい遮蔽。不具合ではない。
- 未確認の関連: 補助ボタン（15°回転・1段接近/後退・フォーカス前へ戻る）も通知していない。誤警告の実測はまだ無い。

### UB-006 自己中心RadialのOrbit／Panで「Move within bound」誤警告
- 発見: 2026-09-11 BH-20260911
- 対象Scene: Galaxy
- 対象機能: Alt+左ドラッグ（Trackball Orbit）、中ボタンドラッグ（Pan）／`OmniInvariantMonitor`
- Severity: Low（誤警告。操作は正常。Debug Overlayの不変条件欄に「Move within bound: 20回」、Console／ステータスバーに黄色警告）
- 状態: Verified
- 再現手順:
  1. Galaxyで Mars をHierarchyダブルクリック（Marsは約1e7m先）
  2. Scene ViewでAlt+左ドラッグ（右へ300px）→中ボタンドラッグ
- Expected: 警告なし
- Actual: `Logical camera moved 1532509m in one frame (bound 8m) 経路=PinnedToOrigin / 自己中心`、Debug Overlayで20回
- 原因: `EvaluateCameraMoveBounded`は旋回半径を「論理Eye⇔`snapshot.Pivot`」で測る。自己中心Radial（PinnedToOrigin）では物理Pivotが視点の直前（cameraDistance=1）にあり半径≈1m→上界8m。OmniのPan／Orbitはアンカー（Mars）基準で論理Eyeを直接書き換えるので、正当な移動が必ず超える。飛行・F・ホイールには免除があるがOrbit／Panには無かった。
- 関連ファイル: `Assets/Omni/Editor/Diagnostics/OmniInvariantMonitor.cs`、`Assets/Omni/Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs`
- 修正内容: 丸ごと免除はせず（Orbit中のテレポート検出＝R-11系の価値を残す）、ルーターがPan／Orbit成功フレームで「論理Eye⇔アンカー」距離を`NotifyGestureFrameApplied`で監視へ伝え、監視は`ResolveCameraMoveOrbitRadius`でPivot距離とアンカー距離の大きい方を旋回半径に使う。上界は半径×8のまま。
- 検証方法: Hierarchy全展開→Marsダブルクリック→Alt+左ドラッグ→中ボタンドラッグ→Debug Overlay「不変条件: 破れなし / Move within bound: OK」、Console警告0件（実画面）。
- Regression test: `OmniInvariantMonitorTests.ResolveCameraMoveOrbitRadius`（通知なし=Pivot距離、通知あり=アンカー距離で1.5e6m移動がOK、1e9m跳躍はFail）。17/17 PASS、`OmniApproachDriverTests` 22/22 PASS。

### UB-007 輪郭が描かれているのに「Selection outline presented」破れ（target=5m）
- 発見: 2026-09-11 BH-20260911
- 対象Scene: LogicalTransform（Build Settings先頭）
- 対象機能: 選択輪郭 / `OmniInvariantMonitor`
- Severity: Low
- 状態: Blocked（再現できず）
- 発生時の手順: Galaxyから`open-logical-transform-scene`→Hierarchy全展開→「5m」をダブルクリック（Scene Viewは原点付近、Trackball Orbitの傾き残り）。
- Actual: `No outline segment reached the Scene View. target=5m, segments=0, highDensity=False`（frame=8308、1回だけ）。直後の画面では輪郭は正しく描かれていた。
- 分かったこと: UB-003修正後もFailになるのは「投影可能なのに0本」の経路のみ。候補は(a)姿勢解決/頂点変換の失敗、(b)頂点は投影できたがシルエット辺が0本。
- 試したこと: 再コンパイル後に同手順を2回（5000m→5m、5m→5000m）行ったが再発せず。
- 残した診断（恒久）: 破れのcontextに`reason=pose-or-vertex-transform-failed`または`reason=projected-but-no-silhouette-edge(vertices, edges)`を出す（`OmniSelectionOutline.s_LastMissingOutlineReason`）。次に出たらこの理由で経路が確定する。
- 次に試すこと: Galaxy→LogicalTransformのシーン切替直後（Scene View状態が前シーンのまま）に初回選択する手順で再現を狙う。

### UB-008 再コンパイル直後の最初のHierarchyダブルクリックで移動せず「Viewport rebuild ... 拒否」
- 発見: 2026-09-11 BH-20260911
- 対象Scene: LogicalTransform
- 対象機能: Hierarchyダブルクリック（`FrameSelected`コマンド→論理F）
- Severity: Medium（発生すれば操作が効かずConsoleにログ。ただし再現率不明）
- 状態: Blocked（再現できず）
- 発生時の手順: 5000mへフォーカス中にスクリプト再コンパイル（refresh）→Hierarchyで5mをダブルクリック。
- Actual: Scene Viewは5000m付近のまま。選択は5mへ変わった。Console `[Omni] Viewport rebuild: |delta|=2354.08 delta=(-501.57, 2234.04, -546.99) bound=16.72 拒否（上限超過のため未適用）`。オーバーレイの「ピン留め中」表示が消えUnity座標＝Logical座標(5.02e2,-2.24e3,5.50e2)。2回目のダブルクリックは正常。
- 推定: 論理Fが実行されず（`FocusSelection`失敗または受付条件不成立）、Unity標準`CommandsGUI`の`FrameSelected()`が物理Pivotを5m方向へ約2354m動かし、`AbsorbViewportDelta`の移動上界で拒否された。拒否ログは`LogViewportReconstruction`設定に関係なく出る（`deltaRejected ||`）。
- 試したこと: 一時診断（FrameSelected受付条件・`FocusSelection`結果・`FocusEditingSelection`の失敗段階）を入れ、(1)再コンパイル直後に5000mダブルクリック、(2)`diagnostic-domain-reload`直後に5mダブルクリック（発生時と同順序）を実施。どちらも`virtual=True selfCentered=True focused=True`で正常。一時診断は撤去済み。
- 次に試すこと: 本物のスクリプト変更によるコンパイル（refresh）直後、Scene Viewを一度も再描画させずにダブルクリックする。発生時は`UsesVirtualViewport`・`TryBeginFocusKeyInvocationForTesting`・`FocusEditingSelection`の各戻り値を記録する。
- 追加の仮説（2026-09-12、コード読みのみ。**未検証**）: 論理視点の正本`ViewportState`はDomain reloadを跨いで保存されない。`SceneViewViewportController.Dispose`が`beforeAssemblyReload`で`States.Clear()`し、再生成時の`TryGetState`は`state.Pivot`を**`sceneView.pivot`（物理proxy）から再導出**する（`Assets/Omni/Editor/Viewport/Logical/SceneViewViewportController.cs`の`TryGetState`）。物理pivotは`PivotPinned`やObserverWarpedの圧縮でLogicalの1:1写しでないことがあるため、再コンパイル直後だけ論理正本と`cameraDistance`が実際の視点とずれ、`TryResolveCameraMoveBoundMetres`が返す上界が小さくなって最初のdeltaが拒否される、という筋が通る。発生時ログの`bound=16.72`に対し`|delta|=2354.08`という比もこれと矛盾しない。
- 決定実験（Editorが空き次第。ダブルクリックを使わずに切り分けられる）:
  1. Galaxyなど遠方の対象へフォーカスし、`Tools/Invoke-OmniOpenEditorCommand.ps1 scene-navigation-state`で論理カメラ位置を記録する
  2. `refresh`でDomain reloadを起こす（Console/relayログでリロード完了を確認）
  3. Scene Viewに触れずに再度`scene-navigation-state`を取り、論理カメラ位置を比較する
  - 一致すれば本仮説は**否定**（`States.Clear()`後も何らかの経路で正本が復元されている）。原点付近へ縮んでいれば、UB-008とは独立した「再コンパイルで論理視点が失われる」不具合として別IDで記録する。

### UB-009 最初からRadialのマテリアルがOmni Managerで「未生成」・スイッチ未選択になる
- 発見: 2026-09-11 BH-20260911（本体Omni）
- 対象Scene: EarthToMoon（Codex作業中）。同種の構成の全シーンに該当
- 対象機能: Omni Manager（マテリアル一覧、シーン概要、標準⇄対数スイッチ）
- Severity: Medium（誤表示。利用者は「未変換」と誤解し「生成」を押すと生成物からの二重生成になりうる。どちらのモードか分からない）
- 状態: Blocked（仕様判断）
- 再現手順: 本体でEarthToMoonを開く→Omni Overlay「Omni Manager を表示」→Managerのマテリアルタブ
- Actual: マテリアル10件すべて「未生成」＋「生成」ボタン、シーン概要「Omni 対応済 0」、ヘッダー「カメラ 1/1・マテリアル 0/0・VFX Native 0/0」、ラジオ2つとも非選択。Scene/GameはRadialで正しく描画中
- 原因（コードで確認）: EarthToMoonの.mat（`Assets/Scenes/Demo/Earth to Moon/Materials/*.mat`）はRadial注入済みシェーダー`Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader`を直接参照している。
  - `OmniSceneScanner`は「Generated配下でRadial注入済み」か「元マテリアルに生成版がある」場合だけOmni対応とする→どちらにも該当しない。
  - `RadialSceneState`は元⇄生成ペアのスロット（Applied/Unwarped/Applicable/Revertible）しか持たず、`RadialRenderingSwitch.State.IsFullyRadial`は`AppliedSlots>0`が必要→最初からRadialの枠だけのシーンは「混在」扱い。
- 仕様判断が必要な点: 「最初からRadial（ネイティブ）」マテリアルという第3分類を導入するか。導入する場合、(1)一覧で「Omni 対応済（ネイティブ）」表示・生成ボタン無効、(2)スイッチはネイティブ枠をRadial適用済みと数える、(3)「標準レンダリング」へ戻す際は戻し先が無いので対象外として警告する、の方針が妥当と考える。変換・復元系は過去に実データ破損（R-15）があるため、今回は変更していない。
- 関連ファイル: `Assets/Omni/Editor/Manager/OmniSceneScanner.cs`、`Assets/Omni/Editor/Manager/MaterialsTab.cs`、`Assets/Omni/Converter/RadialSceneMaterialState.cs`、`Assets/Omni/Editor/Manager/RadialRenderingSwitch.cs`

### UB-010 軸ギズモ切替アニメーションで「Stable without input」誤警告
- 発見: 2026-09-11 BH-20260911（本体Omni、EarthToMoon）
- 対象機能: Scene View右上/左上の軸ギズモ（Top/Right等）／`OmniInvariantMonitor`
- Severity: Low（切替自体は正常。Console初回警告とDebug Overlayの件数が増える）
- 状態: Blocked（設計判断）
- 再現手順: Scene Viewの軸ギズモの矢印（例: 赤X）をクリック → Debug Overlay「不変条件」の`Stable without input`がクリック1回で約12回増える（27→39）。`Move within bound`は増えない（初回の10.49mは一度きり＝比較基準が古かった可能性）
- 原因（コードで確認）: 軸ギズモのクリックはLMBなので`IsNativeViewportManipulationInput`の入力に数えない（通常の選択と区別するための意図的な設計）。その後Unity標準の回転アニメーションが入力イベント無しで十数フレーム続き、`EvaluateInputlessCameraStability`が各フレームを「入力なしの回転」と判定する。
- 修正の選択肢（いずれも挙動を変える危険があり未実施）:
  1. 監視の有限収束（`OmniInvariantCameraConvergenceState`、最大10 Repaint）へ「Unity標準の姿勢アニメーション」種別を追加。ただしアニメーションが10 Repaintを超えると「収束しなかった」という別の誤警告になる。
  2. アニメーション各フレームを`MarkNativeViewportInput`で入力扱いにする。ただし入力保留は次Layoutでpivot差分を利用者移動として吸収する契約に繋がるため、カメラ挙動が変わる危険。
  3. Unity内部`SceneView.m_Rotation`（AnimQuaternion）の`isAnimating`を参照。公開APIが無く内部依存になる。
- 次に試すこと: 軸ギズモのMouseDown（ギズモ矩形内のLMB）を監視専用の「姿勢アニメーション開始」通知として扱い、回転が止まるまで（上限は時間ベース）Skipする案を、監視側だけの変更で設計する。

### UB-011 シーンを切り替えてもOmni Managerのマテリアル／シェーダータブが前のシーンのまま
- 発見: 2026-09-11 BH-20260911（本体Omni）
- 対象Scene: EarthToMoon→Saturn（全シーン共通）
- 対象機能: Omni Manager（マテリアルタブのシーン概要・一覧、シェーダータブの「シーン使用中」一覧）
- Severity: Medium（別シーンの情報を表示し、上部スイッチだけ新シーンで同じウィンドウに2シーンの情報が混在する。誤った「生成」「適用」判断を招く）
- 状態: Verified
- 再現手順: Omni Managerを開いたまま、別シーンを開く（Projectでダブルクリック／自動化`open-*-scene`）
- Expected: 概要・一覧が新しいシーンの内容になる
- Actual（修正前）: 「シーン EarthToMoon / Renderer 1470 / マテリアル 10」のまま。上部は「カメラ 0/2・マテリアル 0/2」（Saturn）
- 原因: `OmniManagerWindow`のScene開閉・アクティブ変更ハンドラは上部スイッチの状態を無効化するだけで、タブの走査結果を更新しない。タブはGUI描画中に再走査しない契約（`OmniManagerHotPathTests.ManagerGui_DoesNotRescanTheActiveScene`）のため、明示「再スキャン」まで古いまま。
- 修正内容: `OmniManagerWindow`の`OnSceneOpened`／`OnSceneClosed`／`OnActiveSceneChanged`から`ScheduleSceneDependentTabRefresh`を呼び、`delayCall`で1回にまとめてGUI外で`MaterialsTab`／`ShadersTab`の`Refresh()`→上部スイッチをタブの最新スナップショットから再計算→Repaint。Play中・ウィンドウ破棄後は何もしない。GUI中に走査しない既存契約は維持。
- 検証方法: 本体Unityでコンパイル後（Manager=Saturn表示）、ProjectウィンドウでEarthToMoon.unityをダブルクリック→Managerが「EarthToMoon / Renderer 1470 / マテリアル 10」、上部「カメラ 1/1・マテリアル 0/0」へ更新（実画面）。
- Regression test: `OmniManagerHotPathTests.SceneChange_RefreshesSceneDependentTabsOutsideGui`（3ハンドラが予約を呼ぶ／delayCall経由／Play中除外／対象タブ）。`OmniManagerHotPathTests` 3/3 PASS。

### UB-012 Saturnのクレジット「VOICEVOX:九州そら」が豆腐表示
- 発見: 2026-09-11 BH-20260911（本体Omni、Saturn）
- 対象機能: TextMeshPro（`Saturn.unity`の`Voice Credit`、`m_text: "VOICEVOX:九州そら"`）
- Severity: Low（デモのクレジットが「VOICEVOX□□□□」と読めない。Consoleに欠落グリフ警告4件）
- 状態: Blocked（仕様判断：フォント追加／ライセンス）
- 原因: フォントが`Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset`（Latinのみ）。プロジェクトに日本語グリフを含むフォント（.ttf/.otf/TMP Font Asset）が1つも無い。
- 判断が必要な点: (a) 日本語フォント（例: Noto Sans JP、OFL）を追加してTMPフォールバックへ登録、(b) OSフォントを参照するDynamic OS Font Assetをフォールバックに登録、(c) 表記を英字化（VOICEVOXのクレジット表記規定に抵触する恐れがあり非推奨）。いずれもOmniのRadial TMP描画経路（TMPマテリアルのRadial化・BRG）でフォールバック用マテリアルが非Radialにならないか確認が必要。
- 関連ファイル: `Assets/Scenes/Saturn/Saturn.unity`、`Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF*.asset`

### UB-013 シーンを開き直すと「高精度ビューポートが無効です（Radial対象が1つもありません）」が出たまま消えない
- 発見: 2026-09-11 BH-20260911（本体Omni）
- 対象Scene: EarthToMoon（本体）。Scene Meshを全てScene BRGが所有するシーン全般
- 対象機能: Omni Overlay 状態欄（`OmniSceneOverlay.BuildPrecisionWarning`）／`RadialGlobalRenderSystem`の仮想ビューポートveto
- Severity: Medium（実際は高精度ビューポートが有効なのに「実座標圏の外は正しく描けません」と表示され、利用者は壊れていると誤解する。自然に消えない）
- 状態: Verified
- 検証方法（実画面、17:41）: 本体Editモード・EarthToMoonを開いた状態で、ProjectウィンドウのAssets > Scenes > Demo > Earth to Moon > EarthToMoon.unityをダブルクリック（Editor.logに`Opening scene 'Assets/Scenes/Demo/Earth to Moon/EarthToMoon.unity'`。テスト後にTest Runnerが戻した`Loaded scene`3回より後の行）。カメラ・マウスに一切触れず約5.5秒後に撮影→Overlayの警告行は空。Unity/Logical座標は開き直し前と同一値。同時点で`scene-brg-state`は`state=Active, residents=1470, culls=7`（新backend）、`scene-navigation-state`は`brgOwned=1470, warpExcluded=1470`、Legacy系0＝修正前に警告が残った条件と同じ。
  - 約1.5秒後の撮影はシーン再ロード前（Hierarchy未展開）で、開いた瞬間の一時表示の有無は未確認（BRG確定前のpending中の表示は仕様範囲）。
  - 修正前の再現は1回（Editモード、3秒以上残存）。修正を外したA/B再確認はしていない（原因はコードで確定、回帰テストが購読経路を固定）。
- 再現手順: 本体でEarthToMoonを開いた状態から、ProjectウィンドウでEarthToMoon.unityをダブルクリックして開き直す→Omni Overlayを見る（カメラは動かさない）
- Expected: BRGが所有権を確定した時点で警告が消える
- Actual: 「⚠ 高精度ビューポートが無効です（Radial対象が1つもありません）。実座標圏（視点）の外は正しく描けません。」が3秒以上たっても残る。この間`scene-brg-state`は`state=Active, residents=1470`、`scene-navigation-state`は`brgOwned=1470, warpExcluded=1470`で、BRG自体は正常。Scene Viewでホイールを1ノッチ回すと警告が消える（注: 本体UnityはTemp/__Backupscenes/0.backupの作成時刻から17:11:35に他者操作でPlayへ入っており、ホイール観察がPlay開始の前か後か未確定。Play開始でもScene再ロード・BRG再構築が起きるため、「ホイールで消えた」は確証ではない。根本原因はコードで確定済み。修正後の検証はEditモードでカメラを動かさずに行う）
- 原因（コードで確認）:
  1. 状態欄の再計算（`RefreshCoordinator.ApplyExternalStateRefresh`→`Refresh`→`BuildPrecisionWarning`）は`m_ExternalStateDirty`または視点スナップショットの変化があるRepaintでだけ行われ、実行後にdirtyを下ろす。
  2. `RefreshCoordinator`はSelection/Undo/ObjectChange/Focus/Scene開閉だけを購読し、**`RadialGlobalRenderSystem`のveto状態変化を受け取る経路が無い**。
  3. シーンを開くと`sceneOpened`で状態欄が再計算されるが、この時点ではScene BRGの再構築前でLegacy対象も0件なので`RefreshViewportVetoCache`が「Radial対象なし」を確定する。
  4. 直後にBRGの`TryRebuild`が所有権を確定して`RadialGlobalRenderSystem.MarkDirty()`→veto cacheは無効化され、Scene Viewの再描画も要求される。しかし状態欄のdirtyは立たないので`Refresh`は呼ばれず、古い警告文が残る。ホイールで視点が変わると初めて再計算されて消える。
- 修正方針: `RadialGlobalRenderSystem`がveto cacheを無効化したことをイベントで公開し、`RefreshCoordinator`がAttach中に購読して`MarkExternalStateDirty()`する。次のRepaintで状態欄が最新のvetoを読み直す（周期ポーリングやRepaintAllは足さない）。
- 関連ファイル: `Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs`、`Assets/Omni/Editor/Overlay/OmniSceneOverlay.cs`、`Assets/Omni/Runtime/BatchRendering/RadialSceneBatchRendererService.cs`（`TryRebuild`末尾の`MarkDirty`）
- 修正内容:
  - `RadialGlobalRenderSystem`: `internal static event Action ViewportVetoInvalidated`を追加し、`InvalidateViewportVetoCache()`（`MarkDirty`／target cache無効化／`ClearAll`の共通経路）の最後で発火。
  - `OmniSceneOverlay.RefreshCoordinator`: `Attach`で購読・`Detach`で解除し、既存の`OnExternalStateChanged`（＝`MarkExternalStateDirty`）へ流す。状態欄の再計算は従来どおり次のRepaintの`ProcessNaturalSceneGui`で1回だけ（周期更新・RepaintAllは追加していない。`SceneOverlaySource_HasNoPeriodicPollingOrIdleRepaintPump`の契約を維持）。
  - テスト用フック`OmniSceneOverlay.AttachForTests`／`DetachForTests`（既存の`...ForTests`と同形の委譲のみ）。
- Regression test: `OmniNavigatorOverlayTests.NaturalSceneGui_ViewportVetoInvalidationRefreshesExternalState`（veto無効化→次のSceneGUIで状態欄が1回だけ再計算／Detach後は通知を受けない）。修正前に失敗することはコード上自明（購読経路が無い）だが、実行では未確認。
- 検証状況（17:21）: 本体で`refresh`→ドメインリロード成功（relayログで確認、コンパイルエラーなし）。`run-editmode-tests:Omni.Editor.Manager.Tests.OmniNavigatorOverlayTests`は**実行できず**: 実行時に本体UnityがPlayモード中（EarthToMoon「自由カメラ / 浮遊」。本セッションは開始していない＝他セッションまたはユーザー操作）で、Test Runnerが`InvalidOperationException: This cannot be used during play mode.`（`SaveModifiedSceneTask`／`RestoreSceneSetupTask`）で中断。Playは止めていない。`Temp/OmniOpenEditorAutomation/active-test-request.txt`（要求ID `8e4857be342c4ae99c8625056962eaa1`）が残っているので、Play終了後に`abort-active-test-request:<ID>`で解放してから再実行する。→ 17:30:28にPlay終了（`0.backup`消滅で検知）、同IDの要求を`abort-active-test-request`で解放（`Aborted active test request 8e4857be…`）、同じテストを再実行。→ `OmniNavigatorOverlayTests` **9/9 PASS**（1.1秒。新規`NaturalSceneGui_ViewportVetoInvalidationRefreshesExternalState`、既存の`SceneOverlaySource_HasNoPeriodicPollingOrIdleRepaintPump`／`NaturalSceneGui_UnchangedSnapshotDoesNotRefreshOrRequestRepaint`を含む）。
- 副作用の確認（コード）: `InvalidateTargetCache`は`hierarchyChanged`等で頻繁に呼ばれるが、全走査は`EnsureTargetsCollected`がdirtyを下ろすまでの1回で、Radial描画もカメラごとに同関数を呼ぶため走査回数は増えない。増えるのはOverlay状態欄の文字列再計算（Repaintあたり最大1回）のみ。Runtimeビルドでは購読者が無くnullチェックのみ。
- 周辺の回帰テスト: `Omni.Logical.SceneViewViewportVetoTests` **3/3 PASS**（既存の`TryGetViewportVeto_ActiveBrgOnlyTarget_DoesNotReportEmptyScene`を含む）。`RadialBrgSceneMaterialCollectionTests`の`RadialGlobalRenderSystem.cs`文字列検査は`ApplyMaterialCompatibility`〜`HideRendererForCamera`区間のみで今回の変更区間外のため実行不要と判断。
  - 注意: 最初に`run-editmode-tests:Omni.Editor.Manager.Tests.SceneViewLogicalViewportVetoTests`で実行したら**0件実行（passed=0, failed=0）で成功扱い**になった。実クラスは`Omni.Logical.SceneViewViewportVetoTests`。フィルタ名が一致しないと0件で成功が返るので、結果の件数を必ず確認すること。

### UB-014 Overlay「設定」の15°回転ボタンで「Stable without input」の誤警告
- 発見: 2026-09-11 BH-20260911（本体Omni）
- 対象Scene: EarthToMoon（本体、全Scene共通）
- 対象機能: Omni Overlay「設定」の編集ナビゲーションボタン（左/右/上/下15°、1段近づく/離れる、フォーカス前の視点へ戻る）／`OmniInvariantMonitor`
- Severity: Low（操作自体は正常。Consoleとステータスバーに誤った不変条件違反が出て、利用者は壊れたと誤解する）
- 状態: Verified
- 検証方法（実画面、18:05〜18:10）: 修正をコンパイル後、Debug Overlayで「不変条件の記録をクリア」→「破れなし」を確認→「設定」を開き、左15°・右15°・上15°・1段近づく・1段離れるを1回ずつ（約1.8秒間隔）クリック→「デバッグ」を開いて撮影。結果は「不変条件: 破れなし」（Stable without input: OK／Move within bound: OK）。Editor.logの基準位置（52,081,085バイト）以降に不変条件の破れのログなし（ライセンス404のみ）。修正前は「右15°」1回で「Stable without input」が出ていた。
  - 回転3種は撮影で画面の向きが実際に変わったことを確認。下15°は右端で切れていて押していない。
- **残り項目の検証（2026-09-12、本体Omni、Scene Viewを一時的に最大化して実施）— 完了**:
  - **距離ボタンの実移動量**: `acceptance-state`の`sceneViewSize`で計測。「1段離れる」で 0.4047178328 → 0.4856617451 ＝ **ちょうど1.2倍**。「1段近づく」で 0.4047183692 へ戻る（誤差1.3ppm）。物理pivotは不変、論理pivotの変化は raw で±数百（1e-8 m未満）＝丸めのみ。Editor.logに不変条件の破れ **0件**。Console側の`cameraDistance`も 0.971324 → 0.809437（比1.2）で一致。
  - **「フォーカス前の視点へ戻る」**: Hierarchyで`Sunlight`を選択→Scene ViewでF（`sceneViewSize` 0.4047183692 → 0.015625、pivotが対象へ移動）→ボタンが**無効から有効に変わる**ことを撮影で確認→クリック。`size`・`pivot`・`rotation`が**Fの直前の値とビット単位で一致**して復元された。Editor.logに不変条件の破れ **0件**。
  - 補足: F直後に「論理Nearが編集尺度以上です。対象が消える場合は『自動論理Near』を有効にしてください。」の案内が出る（編集尺度が2.33e-10になるため）。これは仕様どおりの診断で、不具合ではない。
  - 補足: この検証中も`[Omni] TryMoveCamera`ログがConsoleへ出る。UB-001のとおり、共有設定ファイルは`m_LogViewportReconstruction: 0`だが**本体Unityがメモリ値1を保持しているため**で、再起動まで続く。設定ファイルは0のままであることを`git diff`で確認済み。
- 再現手順: Omni Overlay→「設定」を開く→「右15°」を1回クリック（17:52:23）
- Expected: 利用者が明示的に指示した視点変更なので、不変条件違反にならない
- Actual: カメラは注視点の周りに15°回る（正常）。同時にConsole・ステータスバーに「[Omni] 不変条件の破れ『Stable without input』を検出しました。」。Debug Overlay「⚠ Stable without input: 1回／初回 frame=4951／Rotation changed by 15° without input／経路=Native・自己中心／cameraDistance=0.218」。Move within boundはOK。操作前は「不変条件: 破れなし」
- 原因（コードで確認）:
  1. ボタンは`OmniEditingShortcuts.Execute`→`SceneViewViewportController.RotateEditingView`／`StepEditingDistance`／`ToggleEditingProjection`／`RestoreEditingView`（`SceneViewEditingNavigation.cs`）で、`LookAt(..., instant:true)`＋`TryMoveCamera`によりカメラ姿勢を即時に置き換える。
  2. 監視は`NoteEvent`でScene ViewのIMGUIイベント（MouseDown/Drag/Up/ScrollWheel/Key/Used）だけを入力とみなす。Overlay（UIElements）上のボタンクリックはScene ViewのIMGUIへ届かないので「入力なし」になる。
  3. Fフォーカス（UB-005で`NotifyFocusFrameApplied`）、ホイール接近（`NotifyApproachFrameApplied`）、Pan/Orbit（`NotifyGestureFrameApplied`）には「意図した操作」の通知があるが、編集ナビゲーションの経路には無い。→次のRepaintで前フレームと比べ「入力なしで15°回転」＝Fail。
  - ショートカットキー経由はKeyDownが入力として記録されるのでSkipになる。問題はOverlayボタン経由。
- 修正方針: 編集ナビゲーションの各公開関数が姿勢を置き換えた成功時に`OmniInvariantMonitor.NotifyCameraDiscontinuity`を呼ぶ。比較基準（前フレーム）だけを破棄し違反ラッチは残すので、次に確立した基準からの実際の無入力移動は引き続き検出される。`LookAt(..., instant:true)`なので収束待ちは不要。`NotifyFocusFrameApplied`はF専用の「Focus frame applied」も記録するため流用しない。`TryPlaceEditingView`内には置かない（Fの収束追跡`CameraConvergence.Begin(Focus)`を`ResetFrameHistory`が消す順序になり得るため）。
- 関連ファイル: `Assets/Omni/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`、`Assets/Omni/Editor/SceneViewNavigation/OmniEditingShortcuts.cs`、`Assets/Omni/Editor/Overlay/OmniSettingsOverlay.cs`、`Assets/Omni/Editor/Diagnostics/OmniInvariantMonitor.cs`
- 修正内容:
  - `SceneViewEditingNavigation.cs`: ファイル内専用の`NotifyEditingViewReplaced(view, operation)`（→`OmniInvariantMonitor.NotifyCameraDiscontinuity`）を追加し、`StepEditingDistance`（平行投影・透視の両経路）、`RotateEditingView`、`ToggleEditingProjection`、`RestoreEditingView`の成功時だけ呼ぶ。`TryPlaceEditingView`は変更しない。
  - `OmniInvariantMonitor.NotifyCameraDiscontinuity`のコメントに、Overlayの編集ナビゲーションも対象であることと理由を追記（動作は変更なし）。
- Regression test: 新規`Assets/Omni/Editor/Manager/Tests/Logical/SceneViewViewportControllerTests.cs`（ソース契約。`TryPlaceEditingView`は通知しない／`StepEditingDistance`は2経路で通知／`RotateEditingView`・`ToggleEditingProjection`・`RestoreEditingView`は通知／`NotifyEditingViewReplaced`は`NotifyCameraDiscontinuity`を使い`NotifyFocusFrameApplied`を使わない）。`OmniTestContractResolver.EditingNavigationSource`を追加。挙動テストにしなかった理由: モニタの比較基準は`private static`でテストから読めず、Scene Viewを実際に動かす既存フィクスチャ（`OmniSmallScaleNavigationTests`）はHEADでも6件失敗しているため。
- 検証状況: 18:00:20に`refresh`→18:03:07にドメインリロード・再接続（relayログ）、Editor.logに`error CS`なし＝コンパイル成功。回帰テスト`Omni.Logical.SceneViewViewportControllerTests` **6/6 PASS**（0.089秒）。`Omni.Editor.Manager.Tests.OmniInvariantMonitorTests` **17/17 PASS**（0.837秒）。実機での全ボタン確認は実行中（18:05:10、Editor.log基準52,081,085バイト）。

### UB-015 Play停止・Scene開閉でグリッドのキャッシュ再生が1 passも描けず、カメラを動かすまで欠落する
- 発見: 2026-09-12 BH-20260912（本体Omni。前セッションの「Play停止後にグリッドが消えた」観察をコードから追った過程で発見）
- 対象Scene: 全Scene（Scene ViewのGPU深度グリッド経路）
- 対象機能: `OmniEditorSpatialBoundary.DrawBoundaryGrid` の固定グリッドキャッシュ再生 ／ `OmniGridDepthRenderer`
- Severity: **Medium**（Play停止後、Galaxyで座標の基準になるグリッド線・境界キューブの辺・軸ラベルが**カメラを動かすまで消えたまま**になる。境界キューブの面だけ残るので「壊れた」ように見える）
- 状態: **Verified**（修正前後を同一手順・同一診断で実測して確定）
- 症状（実測）: 固定グリッドキャッシュは有効なままGPU Meshだけが破棄され、キャッシュ再生が1 passも描けない。キャッシュキーが変わらない限りこの状態が続き、グリッド線・境界キューブの辺・軸ラベルが描かれない。境界キューブの「面」だけは別経路なので残る。
- 再現手順（実測で確定）:
  1. Galaxy.unityを開き、Scene Viewのカメラを止めて固定グリッドキャッシュが再生に入るまで待つ（`grid-submission-state`で`fixedCacheHit=1`）
  2. Playを開始し、停止する
  3. **カメラに触れずに**`grid-submission-state`を読む
  - 修正前の実測値: `gridLines=86, fixedCacheHit=1, lineMeshVertices=0, visibleDrawn=0, occludedDrawn=0, immediateResult=0`。＝86本の線を描こうとしているのに**GPU Meshが空で1本も描かれていない**。8秒後・18秒後も同じ値で**持続する**。
  - 修正後の実測値（同一手順）: `fixedCacheHit=1, replayResubmits=1, lineMeshVertices=344, visibleDrawn=1, occludedDrawn=1, immediateResult=1`。10秒後も描画継続。
  - カメラを動かすと復活するのは、`FixedGridCache.Matches`が`worldToCameraMatrix`を比較するためキャッシュが外れ、完全提出へ戻るから。
  - 参考: 別Sceneを開く操作でも同じ再生失敗が起きる（`replayResubmits`が1増える）が、新Sceneの設定でキャッシュキーも変わる（グリッド線数が55→56など）ため後続Repaintで復帰し、持続症状にはならない。**同じSceneを開き直した場合は発生しない**。
- Expected: グリッド線・境界キューブの辺・ラベルは、Play開始/停止やScene開閉に関係なく毎Repaint描かれる
- Actual: キャッシュ再生が1 passも描けず、`RenderCached`の戻り値を呼び出し側が捨てているため完全提出へも戻らない。カメラを動かすまで欠落が続く
- 原因（コードで追跡し、診断カウンタで実測）:
  1. `OmniEditorSpatialBoundary`はCPU側の`FixedGridCache`（Scene ViewのCamera EntityId単位）に投影済みPrimitiveを溜める。キャッシュが完成していてキーが一致すると`completeGridCached=true`になり、**`Submit`を呼ばず**`RenderCached`で前回のGPU Meshを再生するだけにする。
  2. `OmniGridDepthRenderer`は`EditorSceneManager.sceneOpened`／`sceneClosed`で`DisposeAll()`を呼び、Mesh・Material・CommandBufferを破棄して`States`を空にする（GPU資源の解放としては正しい）。
  3. CPU側の`ClearFixedGridCaches`は`EditorApplication.quitting`と`AssemblyReloadEvents.beforeAssemblyReload`にしか繋がっていない。**Scene開閉ではCPUキャッシュだけが生き残る**。
  4. 次のRepaintで`DrawBoundaryGrid`冒頭の`OmniGridDepthRenderer.IsAvailable(sceneView)`が`GetOrCreate`経由で**空のMeshを持つ状態を作り直す**ため、キャッシュ再生側の`States.TryGetValue`は成功してしまう。
  5. `RenderCached`は`HasPendingFrame = Mesh.vertexCount>0 || GlyphMesh.vertexCount>0`を評価する。Meshは作り直されたばかりで頂点0なので`HasPendingFrame=false`となり、`RenderImmediate`が先頭のガードで`false`を返す。**1 passも描かれない**。
  6. 呼び出し側は`RenderCached`の戻り値を捨てているため、描けなかったことに気づかず完全提出へ戻らない。
  - 面だけ残るのは、`DrawBoundaryCubeFaces`がGPU深度グリッドのPrimitiveリストを経由せず実ワールド座標で即時描画しているため（`DrawBoundaryGrid`のコメントどおり）。
- 持続する条件: 「GPU状態が破棄される」だけでは足りず、「破棄後もCPUキャッシュのキーが一致し続ける」ことが要る。Play停止では同じSceneが復元されカメラも動かないためキーが一致し続け、**持続症状になる**。別Sceneを開いた場合はSceneごとの設定差でキーが変わるため1 Repaintで復帰する。前セッションがLogicalTransformで再現できなかったのは、この差と、当時はGalaxy以外で試していたため。
- 関連ファイル: `Assets/Omni/Editor/Viewport/OmniEditorSpatialBoundary.cs`、`Assets/Omni/Editor/Viewport/OmniGridDepthRenderer.cs`
- 修正内容（根本原因＝「CPUキャッシュがGPU Meshの寿命を前提にしている」を解消）:
  - `OmniGridDepthRenderer.RenderCached`の戻り値を`bool`から`OmniGridDepthReplayStatus`（`NotDrawn`／`Drawn`）へ変え、「1 passも描けなかった」ことを呼び出し側が判別できるようにした。頂点0で`RenderImmediate`を呼ばずに戻る経路では、前フレームの結果を成功と読み違えないよう`NotDrawn`を確定させる。
  - `RenderImmediate`に`LastAnyPassDrawn`を追加。既存の`LastVisibleDrawn`は「可視passを**全て**描けたか」なので、線Meshが空でglyphだけ描けたフレームでfalseになり、二重描画の判定には使えないため。
  - `OmniGridDepthRenderer.ShouldResubmitAfterReplay(status, lineCount, quadCount)`を追加。「描けなかった」かつ「描くPrimitiveがある」ときだけ再提出する（部分的にでも描けたときに戻すと二重描画、描くものが無いフレームで戻すと空Mesh再構築の繰り返しになる）。
  - `DrawBoundaryGrid`のキャッシュ経路が上記で判定し、再提出が必要なら**同じRepaintで**`Submit`＋`RenderImmediate`へ戻す。再生用Primitiveは既に`GpuGridLines`／`GpuGridQuads`へ展開済みなので、再導出も近似も行わない。復旧は1フレームで完了し、次フレーム以降は通常のキャッシュ再生に戻る（定常コストの増加なし）。
  - `s_LastFrameFixedGridCacheHit`は「GPU再生が成立したか」を返すよう合わせた。あわせて`s_GridReplayResubmitCount`（再生失敗からの復旧回数）を追加。復旧が1フレームで終わるため、カウンタが無いと外から観測できない。
  - CPUキャッシュ側の寿命は変えていない。グリッドの内容はカメラ行列と表示設定だけで決まりScene内容に依存しないため、Scene開閉でCPUキャッシュを捨てる必要はなく、GPU Meshを「いつでも再構築できる派生キャッシュ」として扱うのが最小の整合修正になる。
- 検証状況（2026-09-12、本体Omni、Scene Viewを一時的にShift+Spaceで最大化して実施）:
  - **コンパイル**: `refresh`→`Tundra build success`、基準位置以降に`error CS`なし。
  - **回帰テスト**: `run-editmode-tests:Omni.Editor.Manager.Tests.OmniGridDepthRendererTests` **9/9 PASS**。
  - **修正前に失敗することを実測**: 呼び出し側を修正前の形へ一時的に戻して`CachedGridReplayResultIsNotDiscarded`を実行し **passed=0, failed=1**。修正版へ戻して 9/9 PASS。
  - **Galaxyでの修正前後の実測（決定打）**: Galaxy.unityを開き`fixedCacheHit=1`を確認→Play開始→停止→カメラに触れず`grid-submission-state`。
    - 修正前: `gridLines=86, fixedCacheHit=1, lineMeshVertices=0, visibleDrawn=0, occludedDrawn=0, immediateResult=0`。+8秒、+18秒でも同値で**持続**。
    - 修正後（同一手順）: `fixedCacheHit=1, replayResubmits=1, lineMeshVertices=344, visibleDrawn=1, occludedDrawn=1, immediateResult=1`。+10秒でも描画継続。
  - **Scene開閉での実測**: 別Scene（LogicalTransform→LogicalOriginalTransform）を開くと`replayResubmits=1`＝再生失敗が起きる。ただしキャッシュキーも変わる（`gridLines` 55→56、`lineMeshVertices` 220→224）ため後続Repaintで復帰し、持続症状にはならない。同一Sceneの再オープンでは発火しない（`replayResubmits=0`）。
  - 経緯の注記: 最初はScene開閉だけで持続症状を再現しようとして失敗し、一度「持続症状は再現できない」と判断した。Galaxy＋Play停止で再測したところ持続することが確認できたため、Severityを Low から Medium へ戻した。
  - 後始末: EarthToMoon.unityを再オープンし、Scene Viewのpivot／rotation／size／Logical pivotが元の値と完全一致することを`acceptance-state`で確認。Shift+Spaceで最大化も解除し、レイアウトを撮影で確認。
  - 注意: 復元に使った`restore-acceptance-state`は`renderingMode: mixed-or-unreliable`で例外になる（Scene自体は例外前に開かれるため復元は成立する）。Consoleに残る`InvalidOperationException: Acceptance state rendering mode is not losslessly restorable`はこのQA操作由来で、製品不具合ではない。
- 周辺の回帰確認: `run-editmode-tests:Omni.Editor.Manager.Tests.OmniEditorSpatialBoundaryTests` **passed=54, failed=2**。失敗2件は`ResolveTrueBoundaryCameraPosition`（`1e40`）と`TryGetGridLineStride_ReturnsPowersOfTen`で、本ログの「変更前HEADでも同一失敗（回帰なし）」に記録済みの既知の`1e29`/`1e40`パース系。本修正による回帰ではない。
- Regression test: `Assets/Omni/Editor/Manager/Tests/OmniGridDepthRendererTests.cs` に3件追加（既存6件＋3件＝9件）。
  - `ShouldResubmitAfterReplay`（再提出判定の真理値表。修正前は判定自体が存在しない）
  - `RenderCached`（Scene Viewを解決できないとき`NotDrawn`を返す）
  - `CachedGridReplayResultIsNotDiscarded`（`OmniEditorSpatialBoundary`が`RenderCached`の戻り値を捨てず判定へ渡すソース契約。**修正前のコードで失敗することを実測済み**）
    - 当初は「行頭が`OmniGridDepthRenderer.RenderCached(`で始まる行が無いこと」で判定していたが、製品コードの折り返しを誤検出して失敗した。判定を「呼び出しの直前が`=`／`(`／`,`／`return`のいずれかで終わる＝戻り値が消費されている」へ変更し、行の折り返し位置に依存しないようにした。
  - 挙動テストにしなかった理由: 再現には実Scene View Camera・GPU Mesh・Repaintの3つが必要で、EditModeから再構成すると検証対象より足場の方が壊れやすい（`LogDepthSceneViewTests`が環境要因で失敗している前例がある）。代わりに実機で`replayResubmits`を観測した。

### UB-016 グリッドの軸ラベル（座標の目盛り）が表示されない
- 発見: 2026-09-12 BH-20260912（本体Omni。UB-015で追加した`grid-submission-state`で`gridQuads=0`が常態なことに気づいて発見）
- 対象Scene: 全Scene（EarthToMoon／Galaxy／LogicalTransform／LogicalOriginalTransformで`gridQuads=0`を確認）
- 対象機能: `OmniEditorSpatialBoundary.DrawFixedAxisLabels`／`DrawGuiLabel`／`ResolveGpuGridFont`
- Severity: Medium（座標の目盛りが読めない。グリッドだけでは「今どのスケールを見ているか」が分からず、Omniの中心機能である巨大スケール表示の意味が落ちる）
- 状態: Found
- 症状: Scene Viewのグリッドに軸ラベル（`1.00e3`などの座標値）が表示されない。実測したすべての撮影（EarthToMoon／Galaxy／LogicalTransform、静止時・カメラ移動直後とも）でラベルは0個だった。
- 再現手順:
  1. 任意のSceneをScene Viewで開く（Radial・Omni Overlay表示の既定状態）
  2. `Tools/Invoke-OmniOpenEditorCommand.ps1 grid-submission-state`を読む
  3. `labelRects`が正の値なのに`gridQuads=0`／`glyphMeshVertices=0`になる
- Expected: 軸に沿って座標値ラベルが表示される（`DrawFixedAxisLabels`が`labelStep`＝基準尺度×10^3ごとに配置する設計）
- Actual: 実測値 `gridLines=312, gridQuads=0, labelRects=12, gridFont=<null>, gridFontTexture=0, gridFontSize=10, glyphMeshVertices=0`。ラベル矩形は12個確定しているのに、GPU glyphは1つも作られていない。
- 原因（診断値で確定）:
  1. `ResolveGpuGridFont`は`EditorStyles.miniLabel.font`をフォントの正本にしている。**Unityの組み込みGUIStyleは`font`がnull**で、実際の描画では`GUI.skin.font`が使われる。実測でも`gridFont=<null>`／`gridFontTexture=0`。
  2. そのため`TryBuildGpuLabelGlyphs`は先頭のガード（`font == null || texture == null`）で必ずfalseを返し、`DrawGuiLabel`はIMGUIの`GUI.Label`へ縮退する。
  3. IMGUIの描画は即時実行で、固定グリッドキャッシュ（`FixedGridCache`）には**残らない**。キャッシュは`Lines`／`Quads`／`LabelRects`しか保持せず、`Quads`が空のままでも`MarkComplete`で「完全」と記録される。
  4. キャッシュ再生フレームでは`DrawBoundaryCubeEdges`→`DrawCoordinateAxes`→`DrawFixedAxisLabels`が呼ばれないため、ラベルは誰も描かない。Scene Viewは静止中にキャッシュ再生が続くので、画面には出ない。
  - UB-015と同じ「CPUフォールバックはキャッシュ再生できないのに、キャッシュが完全だと主張する」構造。原因は別（UB-015はGPU Meshの寿命、本件はフォント解決）。
- 関連ファイル: `Assets/Omni/Editor/Viewport/OmniEditorSpatialBoundary.cs`
- 検討して**採らなかった**修正（重要。再挑戦する人向け）: `ResolveGpuGridFont`で`GUI.skin.font`まで辿ってGPU glyph経路を有効化する案。実際に試すと`gridFont=Inter-Regular`／`gridQuads=477`となりラベルは出たが、**その経路は一度も実行されたことがなく、表示が壊れる**。
  1. 字送り倍率が誤っている。`glyphScale = labelRect.height / fontSize`は「行の高さ÷字の大きさ」で約1.3倍になり、字が横へ膨らんで`labelRect.xMax`を越え、`-4000`が`-400`（先頭の`-`が下端揃えで`.`に見えるため画面上は`.400`）に切れた。
  2. 縦位置がベースラインを無視して全glyphを矩形下端へ揃えている。`-`や`.`のような背の低い字がベースラインへ落ちる。実測メトリクス（size=10, Inter-Regular）は `0[adv=6,gw=8,gh=11,x=-1..7,y=-2..9]` / `-[adv=4,gw=6,gh=4,x=-1..5,y=1..5]` で、minY/maxYを使えば正しく置ける。
  3. 1と2を直して字送りを正しく（advance=6、glyフ幅8＝左右1pxのatlas余白込み）すると、今度は`TryBuildGpuLabelGlyphsWithOutline`が白いアウトラインを7回重ね描きするため、隣接する字のアウトラインが繋がって白い塊になり読めない。10px級のフォントにはアウトラインが重すぎる。
  → GPU glyph経路を有効化するには字送り・ベースライン・アウトラインの3点を作り直す必要がある。本セッションでは範囲を広げすぎるため**有効化しない**（`ResolveGpuGridFont`は元のまま、コメントで理由を残した）。
- 修正内容（採用。根本原因＝「再生できない描画を含むフレームをキャッシュが完全だと主張する」）:
  - `DrawGuiLabel`がIMGUI（`GUI.Label`）へ縮退したときに`s_GridLabelFellBackToImgui`を立てる（フラグはRepaint冒頭の`GpuGridLines.Clear()`と同じ場所でリセット）。
  - `ShouldMarkGridCacheComplete(useGpuGrid, hasCache, labelFellBackToImgui)`を追加し、`MarkComplete`はこの判定を通ったときだけ呼ぶ。IMGUIで描いたフレームは「完全」として記録しない。
  - 結果、ラベルがあるフレームでは`completeGridCached`が立たず、毎Repaintで消失線・境界キューブの辺・ラベルを描き直す。**高コストな固定グリッド生成（LogicalScalar）は`fixedGridCached`側で従来どおりキャッシュされる**ので、重い部分の再計算は起きない。
  - Repaintを自己駆動しない契約は変えていない（描く量が増えるだけで、追加のRepaintは要求しない）。
- 検証状況（2026-09-12、本体Omni、EarthToMoonでScene Viewを最大化して実施）:
  - 修正前: `gridQuads=0, labelRects=12, gridFont=<null>` で、撮影したすべてのフレームにラベルなし。
  - 修正後: `fixedCacheHit=0`（完全キャッシュを主張しなくなった）、`labelRects=12`。撮影で軸に沿って **`-4000` `-5000` `-6000` `-7000` `-8000` `-9000` `-11000`** が白フチ＋軸色で明瞭に表示され、静止したままでも消えないことを確認。
  - `run-editmode-tests:Omni.Editor.Manager.Tests.OmniEditorSpatialBoundaryTests` **passed=56, failed=2**。失敗2件は既知の`1e40`／グリッド刻み系（変更前HEADでも失敗、本ログ記録済み）。新規2件はPASS（54→56）。
  - `run-editmode-tests:Omni.Editor.Manager.Tests.OmniGridDepthRendererTests` **9/9 PASS**（UB-015の回帰なし）。
- Regression test: `Assets/Omni/Editor/Manager/Tests/OmniEditorSpatialBoundaryTests.cs` に2件追加。
  - `ShouldMarkGridCacheComplete`（判定の真理値表。IMGUI縮退時は完全と認めない）
  - `MarkCompleteIsGuardedByReplayability`（`MarkComplete`の呼び出しが必ず判定を経由するソース契約）

### QA基盤の追加（UB-015の実測のために追加。製品挙動は変えない）
- `Assets/Omni/Editor/Diagnostics/OmniSceneViewVerification.DescribeGridSubmissionState()`と自動化コマンド`grid-submission-state`を追加。グリッドがどの経路で描かれたか（GPU深度／CPUフォールバック、キャッシュ再生／完全提出）と、Mesh頂点数・描画結果・`replayResubmits`を1行で読める。
  - 出力例: `gridLines=56, gridQuads=0, fixedCacheHit=1, replayResubmits=0, gpuState=1, lineMeshVertices=224, glyphMeshVertices=0, pending=0, depthOcclusion=1, visibleDrawn=1, occludedDrawn=1, immediateResult=1`
  - グリッドにはGPU経路とCPUフォールバック（`DrawGuiSegment`の`s_UseGpuGrid`分岐）があり、**画面を見ただけではどちらを通ったか区別できない**。欠落・二重描画の切り分けにはこの値が要る。
- `Tools/Invoke-OmniOpenEditorCommand.ps1`のコマンド許可リストへ`grid-submission-state`を追加。

### 修正先の切替（16:30〜）
- worktreeのUnityが閉じられたため、以後の修正は本体`G:\Unity\6.5\Omni`へ直接行い、本体Unityで検証する（UB-011以降）。worktree`bughunt/20260911`は統合時点（スナップショット`45fb086c`）のまま。

### 本体Unityでのシーン切替について
- 本体Unityは統合前Codexが`Assets/Scenes/Demo/Earth to Moon/EarthToMoon.unity`（未保存変更なし）を開いていた。検証のため他シーンを開く場合は、終了時に`EarthToMoon.unity`を開き直して元に戻す。

## 操作ログ（探索した操作と結果）

| 時刻 | Scene | 操作 | 結果 |
|---|---|---|---|
| 12:10 | Galaxy | シーンを開く（自動化 open-galaxy-scene） | OK。Console Omni由来エラー0 |
| 12:15 | Galaxy | Hierarchy選択→HierarchyフォーカスでF | NG→UB-002 |
| 12:15 | Galaxy | 画面外のEarth選択 | 誤警告→UB-003 |
| 12:18 | Galaxy | Hierarchyダブルクリック（Earth） | OK（フォーカス）。ホイールでConsoleログ→UB-001 |
| 12:20 | Galaxy | ホイール後退3ノッチ | 移動OK。巨大球の箱状崩れ＝既知 |
| 12:25 | Galaxy | 再コンパイル後のOverlay状態欄 | NG→UB-004 |
| 13:10 | Galaxy | Scene ViewフォーカスでF（Earth）×2 | 移動OK、2回目も同距離（自己中心の仕様）。誤警告→UB-005 |
| 13:20 | Galaxy | Editor再起動 | Radial維持（R-17再発なし）、状態欄OK |
| 13:25 | Galaxy | Play開始／20秒再生／停止 | OK。Console 0件、sceneDirty=False、warpEnabled=True |
| 13:30 | Galaxy | Alt+左ドラッグOrbit／中ボタンPan／RMB見回し／RMB+W飛行 | 動作OK。Orbitで水平線が傾く＝Trackball仕様。誤警告→UB-006 |
| 13:32 | Galaxy | Scene内クリック／空クリック | 空クリックで透明なRingが選ばれる＝Unity標準と同じ |
| 13:50 | Galaxy | Inspector Logical位置Y編集→Ctrl+Z→Ctrl+Y | OK。値・表示・dirtyが一致 |
| 17時台 | EarthToMoon（本体） | ProjectウィンドウでEarthToMoon.unityをダブルクリックして開き直す | Omni Managerは更新OK（UB-011検証）。Overlayに「高精度ビューポートが無効です（Radial対象が1つもありません）」が残る→UB-013 |
| 17:11 | EarthToMoon（本体） | （他者操作）Playモード開始（`Temp/__Backupscenes/0.backup`作成時刻） | 本セッションは開始していない。Playは止めずに終了を待った |
| 17:21 | EarthToMoon（本体） | UB-013回帰テスト（`run-editmode-tests:...OmniNavigatorOverlayTests`） | Play中のためTest Runnerが`This cannot be used during play mode`で中断。Play終了後に要求を解放して再実行 |
| 17:41 | EarthToMoon（本体） | Projectウィンドウ（Assets > Scenes > Demo > Earth to Moon）でEarthToMoon.unityをダブルクリックして開き直し、カメラに触れず約5.5秒後に撮影 | Overlayの警告なし＝UB-013 Verified |
| 17:52 | EarthToMoon（本体） | Omni Overlay「設定」→「右15°」を1回クリック | カメラは正常に15°回転。Consoleに「不変条件の破れ『Stable without input』」→UB-014 |
| 18:06 | EarthToMoon（本体） | UB-014検証中、「デバッグ」を閉じるクリックが効かず、次のクリックが「カリングの使用」に当たりOFF | 誤操作（一時措置T-001）。18:07にONへ戻して撮影で確認 |
| 09-12 09:35 | EarthToMoon（本体） | 並行セッションのWebGL Player Buildがキャンセルされ、Editorがアイドルに。`refresh`→コンパイル成功 | 以後UB-015の検証を実施。ビルドターゲットはWeb（Windowsではない）のまま |
| 09-12 09:4x | EarthToMoon（本体） | Scene View上でShift+Spaceして最大化 | 元レイアウトはScene Viewが実表示100×110px程度で目視判定できないため。作業後にShift+Spaceで復元済み |
| 09-12 09:5x | LogicalTransform（本体） | `open-logical-transform-scene`（同じSceneの再オープン含む）＋`grid-submission-state` | 同一Sceneの再オープンでは`replayResubmits=0`＝UB-015は発火しない |
| 09-12 10:0x | LogicalTransform→LogicalOriginalTransform（本体） | 別Sceneを開いて`grid-submission-state` | **`replayResubmits=1`**＝キャッシュ再生が1 passも描けないRepaintを実測。UB-015の再現条件が「別Sceneを開くこと」だと確定 |
| 09-12 10:1x | LogicalOriginalTransform→LogicalTransform（本体） | 修正前コードで同手順＋撮影 | グリッドは描かれていた（`gridLines` 55→56、`lineMeshVertices` 220→224＝後続Repaintで完全再構築が走り復帰）。持続的な欠落は再現せず |
| 09-12 10:2x | EarthToMoon（本体） | `restore-acceptance-state`でSceneを復元→Shift+Spaceで最大化解除 | Scene View pivot／rotation／size／Logical pivotが元の値と完全一致。`renderingMode: mixed-or-unreliable`で例外は出るがSceneは復元される |
| 09-12 10:3x | Galaxy（本体） | Play開始→停止→カメラに触れず`grid-submission-state` | 修正前は`lineMeshVertices=0, visibleDrawn=0`が18秒後も持続、修正後は`344, 1`。UB-015の持続症状を確定 |
| 09-12 10:4x | EarthToMoon（本体） | Omni Overlay「設定」→「1段離れる」「1段近づく」 | `sceneViewSize`がちょうど1.2倍／元へ。不変条件の破れ0件（UB-014の残り項目） |
| 09-12 10:5x | EarthToMoon（本体） | Hierarchyでシーン可視性トグルを誤クリック | 誤操作（一時措置T-002）。同じアイコンを再クリックして復元、撮影で確認 |
| 09-12 10:5x | EarthToMoon（本体） | Hierarchyで`Sunlight`選択→Scene ViewでF→「フォーカス前の視点へ戻る」 | ボタンが無効→有効に変わり、クリックでsize／pivot／rotationがF直前の値とビット一致で復元。不変条件の破れ0件（UB-014の残り項目） |
| 09-12 11:0x | EarthToMoon（本体） | 最大化解除・Hierarchy折りたたみ・選択解除 | 撮影でレイアウト・Hierarchy・selectionCount=0・sceneDirty=Falseが作業前と一致することを確認 |
| 09-12 11:1x | EarthToMoon（本体） | Omni Overlay「設定」→グリッドX面トグルON/OFF | `gridLines` 313→625→313で正常動作。この計測中に`gridQuads=0`が常態なことに気づきUB-016発見 |
| 09-12 11:2x | EarthToMoon（本体） | 診断に`labelRects`／`gridFont`／`gridGlyph`を追加して計測 | `labelRects=12, gridQuads=0, gridFont=<null>` ＝ラベルは作られているがGPU経路に乗っていないことを確定 |
| 09-12 11:3x | EarthToMoon（本体） | GPU glyph経路の有効化を試行→表示が壊れることを確認して撤回 | 字送り倍率・ベースライン・アウトラインの3点が未完成。UB-016の「採らなかった修正」に記録 |
| 09-12 11:4x | EarthToMoon（本体） | キャッシュ完全性の判定を修正して撮影 | 軸に沿って`-4000`〜`-11000`が明瞭に表示され、静止しても消えないことを確認 |
| 09-12 12:0x | EarthToMoon（本体） | Overlay「Omni Manager を表示」→3タブを一巡→ウィンドウを閉じる | 新規不具合なし。UB-009が再現。Overlayチェックは閉じると自動でOFFへ同期 |
| 09-12 12:1x | EarthToMoon（本体） | `run-interaction-stage-tests` | 44件 PASS（UB-015／UB-016の回帰確認） |
| 09-12 12:2x | EarthToMoon（本体） | `run-logical-projection-regression-test` | **0件で成功**＝空のゲートを発見。全ゲートのテスト名を監査して22件の不一致を修正 |
| 09-12 12:3x | EarthToMoon（本体） | 修正後に各ゲートを再実行 | projection 1件／camera-combination 9件／comparison-brg 5件／overlay-brg 161件／galaxy-interaction 124件。いずれもシーンはEarthToMoonのまま、sceneDirty=False |
