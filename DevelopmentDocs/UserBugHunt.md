# Omni ユーザー視点 Bug Hunt ログ

初めてOmniを触る利用者が、数分〜十数分の通常操作で遭遇する不具合を「発見→記録→再現→原因→修正→検証」で追跡する継続ログ。

- 開始: 2026-09-11 Session `BH-20260911`（Claude Code, omni-20）
- 作業場所: git worktree `G:\Unity\6.5\OmniBugHunt`（branch `bughunt/20260911`、基点 `3e98d36d`）
  - 理由: 本体 `G:\Unity\6.5\Omni` のUnity Editorは別セッション(Codex)がEarthToMoonのビルド・編集に使用中。自動化チャネル(`Temp/OmniOpenEditorAutomation/request.txt`)が単一スロットで衝突するため、別Unityインスタンスで検証する。
  - `Library/` と `.gitignore` 対象の `Assets/Omni/Core/Generated/*` は本体からrobocopyで複製した。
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
| T-004（09-15 15:47、解消済み） | UB-041の計測スクリプトが、利用者などに動かされた浮動ウィンドウ「ヒエラルキー」の古い座標のままクリックした。Scene Viewの何も無い所をクリックして選択が外れ（5m→なし）、Omni Overlay「RMB回転基準」のドロップダウンの位置をダブルクリックしてメニューが開いたままになり、Unityが自動化の要求に約3分応答しなかった（推定）。続くクリックでメニューは閉じた | 本セッションの誤操作（他セッション由来ではない）。クリック前の撮影を見る前に次の入力を送ったため | 撮影でRMB回転基準の値が「視点」のまま・Sceneは未変更（sceneDirty=False）を確認。外れた選択はSceneファイルに影響しない。以後は浮動ウィンドウの位置をクリックの直前にウィンドウの一覧で取り、想定と違えば中止する |
| T-003（09-15 14:29、未解消） | 利用者のレイアウト（Scene Viewのみ）に無いHierarchyを、Unity標準のCtrl+4で浮動ウィンドウとして開いた（UB-007の再現手順「Hierarchyで5mをダブルクリック」を、選択のAPI書き換えではなく実入力で行うため） | 本セッションの検証のための操作（他セッション由来ではない） | 検証の終了後に浮動ウィンドウ「ヒエラルキー」を閉じる（Sceneファイルは変わらない。レイアウトはUnityが保存するので閉じるまで残る） |
| T-002（09-12 10:5x、解消済み） | Hierarchyの「EarthToMoon」行でシーン可視性トグル（目アイコン）を誤って押し、シーンを非表示にした。フォールドアウト矢印を狙ったつもりが30px左の可視性トグルに当たった | 本セッションの誤操作（他セッション由来ではない） | 直後に同じ目アイコン（x=1682,y=140）を再クリックしてONへ戻し、マウスを離した状態の撮影で目アイコンが消えていること＝可視であることを、誤操作前の撮影と同一に見えることで確認済み。Sceneファイルは変わらない（SceneVisibilityはEditorのセッション状態） |
| T-001（18:06、解消済み） | Omni Debug「カリングの使用」を誤ってOFFにした。UB-014検証の「デバッグを閉じる→設定を開く」の1クリック目が、直前に押したクリアボタンへのフォーカスで消費されて「デバッグ」が閉じず、2クリック目が「デバッグ」内のトグル（y=323）に当たった | 本セッションの誤操作（他セッション由来ではない） | 18:07に同トグルを再クリックしてONへ戻し、撮影で✓と注意書きの消失を確認済み。値はSessionState（`Omni.Debug.UseCulling`）でファイルは変わらない。以後はOverlayのクリックを1回ごとに撮影して確認する |

## サマリー

| 項目 | 値 |
|---|---|
| 発見 | 60（UB-001〜UB-060。UB-059〜UB-060は2026-10-19のDecal表示QAで追加。UB-051〜UB-058は2026-10-13の実行枠QA-20261013-R2で追加。UB-024〜UB-040は2026-10-13に`qa/`から統合し、表と詳細節へ移した。`qa/`はBugの状態を持たない） |
| Fixed(Unverified) | 1（UB-046: 原文3件を修正しテスト11/11、実画面は未観測＝未検証項目20。UB-023は2026-10-13の統合でVerifiedへ変更し、詳細節に注記（d435ef04での検証、現行94515a40では未確認）。UB-017〜UB-022は09-15に確認しVerified |
| Verified | 55（UB-059、UB-060、UB-001〜UB-006、UB-009、UB-010、UB-011、UB-013〜UB-045（UB-046を除く）、UB-047〜UB-051、UB-052、UB-054、UB-055、UB-056、UB-057、UB-058。UB-009は2026-10-13に「Omni 対応済（ネイティブ）」の第3分類を実装し、実画面と自動テストで確認。UB-024〜UB-040とUB-050は2026-10-13の統合で追加（UB-024〜UB-040はqa/state.jsonの2026-09-15記録）。全て実画面または実機計測＋自動テストで確認。UB-044段2だけは単体テストのみ＝未検証項目17） |
| Blocked | 2（UB-007／UB-008：一度だけ発生し再現せず） |
| Closed | 2（UB-012：対象消滅。Saturnデモは48464b5cで削除済み、2026-10-13にユーザー判断。UB-053：Galaxy を削除して解消） |
| 未修正Bug | UB-007、UB-008（再現待ち）、UB-046（Fixed(Unverified)） |
| 最後に作業していたBug | **18:23時点: UB-049をVerified（標準描画の実機で、離れても警告なし・近づき切っても表面が欠けない）。自己中心Radialの実機は未実施。** **18:21時点: UB-049を修正しFixed(Unverified)（利用者の判断「当たった面まで」。途中でNear Clipで表面が消える問題と、余白内から離れる失敗を実機で見つけてテストで再現し修正。テスト26/26、ゲート130/44）。小球の修正後の実機確認は利用者の操作中のため待ち。`OmniSceneNavigationGestureRouter.cs`は`A58DC041…`。** **17:56時点: UB-049（ホイールの接近が対象の外接球＝境界ボックスの対角線の球で止まり、球では実表面の約27%手前で頭打ち）を発見・記録。どこまで近づけるかは製品の挙動の選択なので利用者に確認中。** **17:48時点: 標準描画の中ボタンPanは正常、Unity標準Panへの委譲は設計どおり（検証結果96）。** **17:41時点: 標準描画・上限で離れた姿勢でのAlt+左ドラッグ（Orbit）は正常（検証結果95）。その撮影でUB-048（離した後もNavigator行が"dragging"のまま）を発見・修正し、修正前15/1→16/16、ゲート130/44、実機で"completed"へ変わることを確認しVerified。`OmniSceneOverlay.cs`は`62740481…`。** **17:27時点: UB-047をVerified（実機で内側は警告なし、10,093m以降は警告あり）。** **17:22時点: UB-047（標準描画で実座標圏（視点）の内側なのに「floatで表現できません」と警告）を発見・修正。修正前8/1→9/9、ゲート130/44、実機で内側の警告が消えた。外側で警告が出ることの実機確認は利用者の操作中のため待ち。`SceneViewViewportController.cs`は`E088090A…`。** **17:09時点: 同じ対象でFを続けて押す切替を実機で確認し正常（検証結果93）。次は標準描画でホイールで上限2500mを超えて離れる操作を探索。** **17:05時点: UB-045をVerified（原文とja.poのずれ13件を修正、検出テストと未翻訳110件の許可リストを追加、修正前10/1→11/11、実出力で日本語を確認）。UB-046（`Transform.cs`の文言に完全修飾名）を修正しFixed(Unverified)。ja.poは`84806F76…`、`Transform.cs`は`FD20AB0E…`。** **16:50時点: UB-043をVerified（上限を超えるフレーミングで、標準描画は対象の中心を保つ。修正前23/1→25/25、ゲート130/44、実機で5000mのpivot=(0,0,5000)が2回とも同一）。状態バーの警告の出所を調べてUB-045（移動拒否の警告の翻訳漏れ）を発見・記録。`SceneViewViewportController.cs`は`F7E83B98…`。** **16:35時点: UB-044段2（標準描画で暴走deltaを棄却したときも物理pivotを正本へ戻す）を修正、単体テスト34/1→35/35・ゲート130/44。次はUB-043（上限を超えるフレーミングで中心を保つ）。** **16:30時点: UB-041（Verified、Focus収束待ちを時間基準に）・UB-044（Verified、標準描画のF／ダブルクリックを論理Fへ）・UB-042（Verified、論理Fの形へ置換）。残りはUB-044段2（暴走deltaの拒否時の一致）とUB-043（中心を保つ）。作業ツリーの`SceneViewViewportController.cs`は`0A013D13…`、`OmniInvariantMonitor.cs`は`9D2E164F…`、一時診断・一時テストは除去済み。** 以下は16:05時点の記録: **UB-041〜UB-044（2026-09-15 16:05時点）**: UB-042（標準描画のScene ViewのFが効かない）はVerified。UB-041（標準描画のフレーミング補間中の誤警告）は修正の試みが時間切れの別の誤警告になり未完了（試みは`scratchpad/SceneViewViewportController.with-ub041-attempt.cs`へ退避し、作業ツリーはUB-041修正前の版`CC6BEAAC…`、テストファイルは試みのテスト入りのままで2件失敗する状態）。計測で、Scene ViewのRepaintは約13〜22msごと、sizeの補間は遠→近で10 Repaint（約0.17秒）でも終わらず、pivotだけの補間は約0.48秒・約37 Repaintと分かった。UB-044（標準描画でフレーミングの大きな移動が拒否され論理位置が取り残される、High）の根本原因をコードで確定（A/BでUB-041の試みとは無関係）。UB-043は利用者の判断「対象の中心を保って近づく」。一時診断は除去済み（`OmniInvariantMonitor.cs`は`22744F7A…`に復元、Unityでの再コンパイルは未実施）。本体UnityのScene Viewは論理位置が約52mずれた状態。 それより前: UB-023（2026-09-15。位置欄の不正な入力で警告がすぐ消え、Consoleに誤った内容が出る不具合を修正。Enter確定・欄外クリック確定で警告が残ることは実機で確認。08:21の実機で「編集しても警告が消えない」欠陥を見つけ、警告行をその場で書き直す形に修正（単体テスト・ゲートまで）。修正後の実機確認は、利用者の操作中と並行セッションのQA実行（同じUnity、10:01〜13:57）のため本ログでは行っていない）。14:23に、誤って削除された本ログを利用者の指示で再構成した（検証結果87）。その前にUB-022、UB-021（いずれもVerified）。詳細は「2026-09-15 作業記録」節 |
| 次に行うべき操作 | **(17:05) 未検証項目17・20・21、新しい探索→片付け** 以下は16:50の記録: **(16:50) UB-045の範囲を確かめて直す（ja.poは並行セッションの未コミット差分があるので該当msgidだけ）→未検証項目17〜19→片付け（一時措置T-003の浮動ウィンドウ「ヒエラルキー」を閉じる、`EarthToMoonStandardComparison`を利用者が手動で開き直す）。** 以下は16:35までの手順（(A)は16:46に完了）: **(A) UB-044→UB-041→UB-043の順に直す**: 方針は「標準描画のF／FrameSelectedもOmniの論理フレーミング（正本を先に書き物理pivotを正本から作る経路。`DevelopmentDocs/SceneViewNavigation.md` 18行の近距離・全体の切替もこの経路の挙動）へ置き換える」。未確定の技術事項は、標準描画でpivotを一度に置きsizeだけ補間する方法（`sceneView.pivot`のsetterが補間を止めるかをEditModeテストで観測、または公開の`LookAtDirect`で補間なしにする）と、監視の収束待ちの上限を実測に基づく有限の値へ改めること。 **(B) 片付け**: 一時措置T-003（浮動ウィンドウ「ヒエラルキー」）を閉じる、`EarthToMoonStandardComparison`を手動で開き直す（利用者）、ずれた論理位置の復旧。 それより前の手順: 「2026-09-15 作業記録」節の**未検証項目**の順に実施: (1) **利用者の回答済み**: ハンドル回転は既に「ローカル」に戻っていた（操作不要、検証結果83）。キー入力・RadialCameraの一時選択・シーン切替はいずれも許可 (2) **分担の確認**: 並行セッションがBug Huntを`qa/`（`handoff.md`・`state.json`・`history.jsonl`、UB-023〜UB-036）で進めている。UB-023の実機確認はそちらでVERIFIED。本ログ側で採用するなら証跡`ub023-*.png`を確かめる。同じUnityを使うので、次の実機操作の前に並行セッションの実行枠が終わっていることを`qa/handoff.md`で確かめる（検証結果88） (3) シーン切替→UB-007（`open-logical-transform-scene`で初回選択）→UB-008（RadialCameraを含み自動化で開けるシーン。`EarthToMoonStandardComparison`とLogicalTransformにはRadialCameraが無い＝検証結果83）。`EarthToMoonStandardComparison`は自動化で開き直せないので最後に手動で戻す必要がある (4) 持ち越し: Omni Manager「放射を適用」と標準⇄対数切替（ユーザー承認待ち）、EarthToMoonデモ50〜55秒のガタつき（他AIの修正待ち）、UB-009／010／012、デモ／プロジェクト側のCS0618（並行セッションの担当）。※利用者がEditorを操作中はSendInputの実験を控える。Enter確定後のOverlayの欄は青枠でも文字入力を受けていないことがあり、文字キーはScene Viewのショートカットになり得る。QAスクリプトで「-」「.」は名前付きキー`minus`／`period` |

### 変更ファイル（このセッションでworktreeに加えたもの）
- `ProjectSettings/OmniEditorSettings.asset`（UB-001）
- `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`（UB-002）
- `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`（UB-005）
- `Assets/Omni/Core/Editor/Viewport/OmniSelectionOutline.cs`、`Assets/Omni/Core/Editor/Viewport/HighDensitySelectionOutline.cs`（UB-003、UB-007診断）
- `Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`（UB-003、UB-006、UB-007診断）
- `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（UB-004）
- `Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs`（UB-006）
- `Assets/_Project/Editor/OmniOpenEditorAutomation.cs`、`Tools/Invoke-OmniOpenEditorCommand.ps1`（QA用 `save-active-scene-copy`）
- `Tools/Invoke-OmniUserQaInput.ps1`（新規：実OS入力・撮影ツール）
- `DevelopmentDocs/UserBugHunt.md`（本ログ）

### 変更ファイル（16:30以降、本体`G:\Unity\6.5\Omni`へ直接加えたもの。未コミット）
- `Assets/Omni/Core/Editor/Manager/OmniManagerWindow.cs`（UB-011）
- `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs`（UB-013：`ViewportVetoInvalidated`イベントと発火1行のみ）
- `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（UB-013：購読・解除、`AttachForTests`／`DetachForTests`。同ファイルにはUB-004の変更も入っている）
- `Assets/Omni/Core/Editor/Manager/Tests/OmniManagerHotPathTests.cs`（UB-011テスト）
- `Assets/Omni/Core/Editor/Manager/Tests/OmniNavigatorOverlayTests.cs`（UB-013テスト）
- `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`（UB-014：`NotifyEditingViewReplaced`と4関数の成功時呼び出し。同ファイルにはUB-005の変更も入っている）
- `Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`（UB-014：`NotifyCameraDiscontinuity`のコメントのみ。同ファイルにはUB-003／UB-006の変更も入っている）
- `Assets/Omni/Core/Editor/Manager/Tests/Logical/SceneViewViewportControllerTests.cs`（新規、UB-014テスト。`.meta`はUnityが生成）
- `Assets/Omni/Core/Editor/Manager/Tests/OmniTestContractResolver.cs`（`EditingNavigationSource`定数、UB-014テスト用）
- `Assets/_Project/Editor/OmniOpenEditorAutomation.cs`（QA：回帰ゲートのテスト名22件を修正、`grid-submission-state`コマンド追加。同ファイルには`save-active-scene-copy`とCodexの未コミット変更も入っている）
- `Assets/Omni/Core/Editor/Viewport/OmniGridDepthRenderer.cs`（UB-015：`OmniGridDepthReplayStatus`、`RenderCached`の戻り値型、`ShouldResubmitAfterReplay`）
- `Assets/Omni/Core/Editor/Viewport/OmniEditorSpatialBoundary.cs`（UB-015：`DrawBoundaryGrid`のキャッシュ再生失敗時の再提出）
- `Assets/Omni/Core/Editor/Manager/Tests/OmniGridDepthRendererTests.cs`（UB-015テスト3件）
- `Assets/Omni/Core/Editor/Diagnostics/OmniSceneViewVerification.cs`（QA：`DescribeGridSubmissionState`）
- `Assets/Omni/Core/Editor/Manager/Tests/OmniEditorSpatialBoundaryTests.cs`（UB-016テスト2件）
- `Tools/Invoke-OmniOpenEditorCommand.ps1`（QA：`grid-submission-state`を許可リストへ追加）

### 追加・変更したRegression Test
- `Assets/Omni/Core/Editor/Manager/Tests/OmniEditorSettingsTests.cs`（新規）`LogViewportReconstruction`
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
- **このファイル（本体側）が以後の正本**。worktree側`DevelopmentDocs/UserBugHunt.md`は統合時点の写し。
- 本体のUnity（統合時にプロセスは起動中）はメモリ上の`LogViewportReconstruction=1`を保持しているため、UB-001を本体で有効にするには本体Unityの再起動が必要。再起動前にOmni設定を保存すると`ProjectSettings/OmniEditorSettings.asset`が`1`へ書き戻されるので、コミット前に`m_LogViewportReconstruction: 0`を確認すること。
- 以後の修正もworktreeで検証→対象ファイルの差分だけを本体へ`git apply`する。
- 16:23 worktreeのUnity（OmniBugHunt）は正常終了していた（レイアウト保存→シャットダウンのログ、クラッシュダンプなし）。以後は本体Omniの起動中Unityで検証を継続。本体Unityの再起動は権限判定で拒否されたため未実施（UB-001は本体再起動後に有効。それまでは本体Consoleに`[Omni] TryMoveCamera`等が出る）。
- 本体での検証: 統合後に本体Unityで`refresh`→コンパイル成功（Codexの未コミット変更と共存）。`OmniInvariantMonitorTests` 17/17、`OmniApproachDriverTests` 22/22、`OmniEditorSettingsTests` 1/1 PASS。
- 統合時点のスナップショット: worktreeで`git stash create`した`45fb086c5e67b56d296762f00251328ce3a8ea19`（ブランチ・stash一覧は不変）。追加修正の増分パッチは worktreeで `git diff 45fb086c -- <files>` で作る。

### QA基盤メモ
- 2026-09-11 17:4x: `Assets/_Project/Editor/OmniOpenEditorAutomation.cs`の`run-galaxy-interaction-regression-tests`が、存在しないテスト名`Omni.Editor.Manager.Tests.SceneViewLogicalViewportVetoTests.TryGetViewportVeto_ActiveBrgOnlyTarget_DoesNotReportEmptyScene`を指定していた。このテストは同コマンドで一度も実行されていなかった（他のテストは走るので全体の件数からは気づけない）。実在は`Omni.Logical.SceneViewViewportVetoTests`（`Assets/Omni/Core/Editor/Manager/Tests/Logical/SceneViewViewportVetoTests.cs`）。名前を修正した（本体、未コミット。同ファイルにはCodexの未コミット変更もある）。
  - 修正後: 17:43:35（relayログ）にドメインリロード＝コンパイル成功。`run-editmode-tests:Omni.Logical.SceneViewViewportVetoTests.TryGetViewportVeto_ActiveBrgOnlyTarget_DoesNotReportEmptyScene`で**1件実行・PASS**（完全名が実在テストと一致）。`run-galaxy-interaction-regression-tests`全体は重いので未実行。
- `run-editmode-tests:<名前>`はフィルタが一致しなくても**0件で成功**を返す。結果の件数を必ず確認する。
- 2026-09-12: **回帰ゲートのテスト名を全件監査し、22件の不一致を修正した**。`Assets/_Project/Editor/OmniOpenEditorAutomation.cs`のフィルタ文字列（完全修飾テスト名115件＋フィクスチャ25件）を、実在するnamespace／クラス／メソッドと突き合わせた結果、6コマンドが存在しない名前を指しており、その分のテストが**一度も実行されていなかった**。
  - 内訳(1) namespace誤り19件: `Omni.Editor.Manager.Tests.Logical<X>Tests` と書かれているが実在は `Omni.Logical.<X>Tests`（`NearClipCameraState` / `LinearReferenceMeshRendererSelfCenteredPicking`(9件) / `LinearReferenceMeshRendererBrgTargets` / `RenderProxyRegistry` / `TransformOwnership` / `TransformSync` / `RenderPose`）。`SceneViewLogicalRenderContextCacheTests`→`Omni.Logical.SceneViewRenderContextCacheTests`。
  - 内訳(2) メソッド改名3件: `OmniApproachDriverTests.FocusSelection_UsesChildLogicalBoundsAndRootChildSelectionToggleFarAndNear`→`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`、`OmniExternalInputBridgeTests.ValidateRequest_RightDragEndOutsideSceneView_RejectsRequest`→`..._AllowsCapturedRelativeDrag`、`OmniNavigationMathTests.SpaceLookIgnoreTermination_CompletesOnlyReleasedAppliedGesture`→`..._ContinuesWhileApplicationActive`。いずれも同じ対象を扱う後継テストへ対応付けた。
  - 影響コマンドと修正後の実行件数: `run-logical-projection-regression-test` **0件→1件 PASS**（このゲートは丸ごと空だった。CLAUDE.mdが日常ゲートとして推奨しているコマンド）、`run-camera-combination-regression-tests` 9件 PASS、`run-comparison-brg-target-tests` 5件 PASS、`run-overlay-brg-regression-tests` 161 PASS/2 FAIL（失敗は既知の`1e40`系のみ）、`run-galaxy-interaction-regression-tests` **124件 PASS**、`run-log-depth-tests`（外部入力ブリッジが要るため未実行）。 （2026-09-15追記: `f303c50b`でテストが置き換えられ解消。`OmniEditorSpatialBoundaryTests` 60/60 PASS）
  - 監査手順（再実行可能）: 自動化ファイルから`"..."` + `"..."`の連結を畳んで完全修飾名を抽出し、`Assets`配下の`class <X>Tests`と`public void/IEnumerator <Method>(`を索引して突き合わせる。監査後の再チェックで不一致0件を確認済み。
  - **教訓**: 「PASSした」だけでは不十分で、**件数が期待どおりかを見ないと空のゲートに気づけない**。前セッションで1件見つかった同種の問題は氷山の一角だった。
- 2026-09-12: **Omni ManagerはUnityメインウィンドウの外に別ウィンドウとして開く**（実測 (2520,810) 616x541、モニタは3440x1440の1枚）。`Tools/Invoke-OmniUserQaInput.ps1 -Action shot`はメインウィンドウ矩形しか撮らないため、Omni Managerは写らない。「開いたのに出てこない」と誤認しやすい。撮るときは`CopyFromScreen`でその矩形を直接撮る。ウィンドウ一覧は`EnumWindows`でUnityのPIDを絞ると出る。
- 2026-09-12: **Scene Viewのグリッド描画経路は画面から判別できない**。GPU深度経路とCPU(IMGUI)フォールバック、さらにキャッシュ再生と完全提出があり、見た目は同じになる。`grid-submission-state`の`fixedCacheHit`／`lineMeshVertices`／`visibleDrawn`／`labelRects`／`gridQuads`を先に読むこと（UB-015・UB-016はどちらもこれが無いと切り分けられなかった）。

### コミット状況
- worktreeブランチ`bughunt/20260911`は未コミット（ユーザーのコミット指示待ち）。本体`G:\Unity\6.5\Omni`へは何も変更していない。
- コミット時に**含めない**Unity自動変更: `.vscode/settings.json`、`Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF-Fallback.asset`（TMP動的アトラス。本体でも同様に変化している）、`ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json`、`OmniBugHunt.slnx`。コミットは上記「変更ファイル」＋テスト＋`.meta`をパス指定で行う。

## 2026-09-15 作業記録（Unity再起動後の再開。本体UnityはPlay中＝他セッションのため、Editor.log・レイアウトファイル・git履歴・コードのみで作業し、Editorは操作していない）

### 検証結果（観測で確認できたこと）

1. **Unityの再起動**: 本体Unityは PID 21404（2026-09-14 10:51起動）へ変わり、ビルドターゲットはWebからWindowsへ戻っていた。`editor-state`は`isPlaying=True`（他セッション）。
2. **UB-001は本体Unityで反映済み**: 再起動後の`Logs/Editor.log`で`[Omni] TryMoveCamera`**0件**、`[Omni] Wheel:`**0件**。同じ期間にカメラ移動は多数起きている（拒否ログ27件・不変条件ログが証拠）ので「操作が無かったから出ない」ではない。設定は`m_LogViewportReconstruction: 0`でコミット済み（`885a717f`）。
3. **09-12の変更はすべてコミット済み**: `ea350531 Recover Scene View grid cache state`（UB-015／UB-016の4ファイル、行数一致）、`885a717f`（UB-001）、`61115675 Expand Omni QA automation and diagnostics`（`grid-submission-state`とテスト名22件の修正）、`19e600c0`（本ログ）。作業ツリーで「M」と出る3ファイルは内容差分なし。
4. **UB-015／UB-016の修正は`a87a568a`（`OmniEditorSpatialBoundary.cs` +627/-255）の後もコード上は残っている**: `s_GridLabelFellBackToImgui`のリセット・設定、`ShouldMarkGridCacheComplete`によるガード、`ShouldResubmitAfterReplay`による再提出、`s_GridReplayResubmitCount`をすべて確認（コードの存在まで。実行時の確認は未検証項目1）。
5. **テスト名の再監査**: 自動化ファイルの完全修飾テスト名149件＋フィクスチャ26件を実在のnamespace／クラス／メソッドと突き合わせ、**不一致0件**。09-12以降に変わったゲートにも空ゲートの再発は無い。
6. **再起動後の拒否27件・不変条件の破れ45件の分類**: 拒否27件はすべて「拒否（上限超過のため未適用）」。ほぼ全件がテスト実行（`Executing IPrebuildSetup`）または検証用シーン（`LogDepthVerification`／`CameraCombinationVerification`／`OmniInteractionStages/S02・S03・S05`）を開いた直後で、`currentPivot=(0,0,20)`・`cameraDistance=40`や`(2809532,-1008643,495396)`はテストフィクスチャが実Scene Viewへ置く姿勢。＝自動検証が生きているScene Viewの姿勢を直接書き換えてViewportStateの基底と食い違わせたもので、ユーザー操作経路の不具合とは区別する。**テスト実行前の拒否は起動直後の548行目の1件だけ**（`|delta|=2473 bound=8 useVirtualViewport=True currentPivot=(-9.26,63.28,37.69) lastUnityPivot=(75.92,367.87,-2414.60) cameraDistance=0.54224`）。拒否の前後で論理ピボットの原点距離は不変（before=after=2443.64m）。
7. **保存レイアウトのScene Viewはアニメーション値が target≠value**: `UserSettings/Layouts/default-6000.dwlt`（Preferences側の写しも同内容）で、位置 `m_Value=(75.92449,367.87274,-2414.5957)`（Omniの正本姿勢）／`m_Target=(-9.264727,63.27682,37.687912)`（**548行目で拒否された`currentPivot`と完全一致**）。回転 `m_Target=(0.7208,0.0010,-0.0011,0.6932)`（仰角≒92.2°＝Omniの編集姿勢`(87.77,180.17,180)`と同じ向き）／`m_Value`は別の向き。サイズ `m_Target=0.2248`／`m_Value=0.01443`。
8. **その食い違いは再起動をまたいで残り続けている**: Editor.logに残るUserSettingsへのレイアウト保存は、各ログとも**起動時の読込直後の1回だけ**（今回528行目、前回`Editor-prev.log`2712行目）で、操作による保存行は無い。`.dwlt`の更新時刻09-14 11:03は起動完了時刻（10:51＋プロジェクト読込770秒≒11:03）と一致する。＝ファイルの内容は前回セッションから引き継いだ状態の再保存。前回セッションの起動時にも逆向きの食い違い（`Editor-prev.log`2731行目、`currentPivot=(75.92,367.87,-2414.60)`／`lastUnityPivot=(7.22,16.01,88.27)`、2528m拒否）が出ていた。
9. **否定した仮説・候補**:
   - 「製品コードのアニメーション付き`LookAt(..., instant:false)`が位置の目標値を残す」は否定。`TryRecenterPivot`・`FrameSelection`とも目標位置は原点で、直後に`CommitCameraState`（位置の確定）と回転の確定書き込みがある。残るのは意図的なサイズのアニメーションだけで、`OmniInvariantMonitor.NotifyFocusFrameApplied`が`CameraConvergence`で収束を追う設計（コメントに明記）。
   - QAの`restore-acceptance-state`（スナップショットのpivotへアニメーション付き`LookAt`）は、ディスク上のスナップショット14件のどれにも`(-9.26,63.28,37.69)`が無く、出どころの根拠なし。テストコードにもアニメーション付き`LookAt`は無い。
   - 「終了時にたまたまアニメーション途中だった」だけでは、検証結果8（再起動をまたいで残る）を説明できない。
10. **観測用QA診断のコンパイル**: `OmniSceneViewVerification.DescribeSceneViewAnimationState()`を含む`Omni.Editor.csproj`を、出力先をスクラッチへ逸らした単体`dotnet build`でビルドし**エラー0**。
11. **観測用QA診断はUnity上で動作する（Play停止後に実測）**: ユーザーがPlayを手動停止（02:07検知）→`refresh`で`Tundra build success`（基準位置41834537以降に`error CS`なし）→`sceneview-animation-state`が全項目の値を返した（`<unavailable>`なし）。**Play停止直後の基準値**: `pivot=(-35.97,-30.60,38.65) rotationEuler=(30.34,317.06,0) size=5.5617 cameraDistance=12.045`、位置・回転・サイズとも**value＝target・animating=0**、`omniLastUnityPivot`はpivotと一致（差0）、`omniPivotWritePath=None`。＝この時点のメモリ上には target≠value の食い違いは無い（Scene Viewの姿勢は他セッションの作業で09-14起動時とは別の場所にある）。
12. **UB-015／UB-016の回帰テストは`a87a568a`後も通る／既知の失敗2件は解消**: `run-editmode-tests:Omni.Editor.Manager.Tests.OmniGridDepthRendererTests` **9/9 PASS**、`...OmniEditorSpatialBoundaryTests` **60/60 PASS（failed=0）**。09-12時点は56 PASS/2 FAIL（`ResolveTrueBoundaryCameraPosition`／`TryGetGridLineStride_ReturnsPowersOfTen`）だったので、`f303c50b`のテスト置き換えで解消した（件数増はテスト追加分）。
13. **この2本のテスト実行はScene Viewのアニメーション値を変えない**: テスト直後の`sceneview-animation-state`はPlay停止直後の基準値（検証結果11）と全項目一致（value＝target、animating=0、`pivotMinusOmniBasis=0`）。※ログ上で姿勢を書き換えていたのは`LogDepthVerification`／`CameraCombinationVerification`等を開くテストで、この2本とは別。
14. **グリッドはGPU経路で描画されており、UB-015の再提出が働いている**: `grid-submission-state` = `gridLines=222, fixedCacheHit=1, replayResubmits=4, gpuState=1, lineMeshVertices=888, visibleDrawn=1, occludedDrawn=1`。`replayResubmits=4`はドメインリロード以降にキャッシュ再生が描けず同じRepaintで完全提出へ戻った回数（テストがシーンを開くため発生しうる）。
15. **軸ラベルの生成経路は`a87a568a`後も残っている（コードで確認）**: `a87a568a`は`DrawCoordinateAxes`の呼び出しを`DrawBoundaryCubeEdges`の内側から`DrawBoundaryGrid`内の直後（`if (!completeGridCached)`かつ`!SuppressBoundaryEdgesForTesting`の中）へ移しただけで、`DrawCoordinateAxes`→`DrawFixedAxisLabels`→`DrawGuiLabel`は到達可能。**推論**: 検証結果14は`fixedCacheHit=1`（完全キャッシュ）で、UB-016の修正によりIMGUIへ縮退したラベルを含むフレームは完全扱いにならず、`gridFont=<null>`でGPU glyph化もできないため、直前の再構築フレームで生成された軸ラベルは0個。＝今の視点（`pivot=(-35.97,-30.60,38.65)`、`cameraDistance=12.05`）では軸ラベルの位置が画面に入っていない可能性が高い。
16. **Play停止後のEditorの見た目（撮影で確認）**: Unityメインウィンドウは`(4,26)` 1788x1207へ変わり、レイアウトはGame（左）／Scene View（中央・大）／Hierarchy・Inspector（右）／Project・Console（下）。Scene Viewが大きいので最大化せずに実入力の操作ができる。**Omni Overlayは作り直されていた**（「RMB回転基準」「RadialCamera」「Scene Viewで探索」「Omni Manager」「操作・表示設定」「デバッグ」）。09-12の手順に出てくる「設定」節は、この版では名前も中身も変わっている可能性がある。Overlayの`Logical 位置=(-2.89e1,-2.45e1,3.10e1) 角度=(30.34,317.06,0)`は検証結果11の基準値と整合。
17. **「操作・表示設定」の中身（撮影で確認）**: 描画経路（Auto）、実座標圏（物体）1.00e4、グリッド（カメラ追従／基準10^n m／X・Y・Z面と色／グリッドを既定へ戻す）、独自ナビゲーション（自動速度の秒数10／予備速度1.00e1／飛行速度の段比率2／接近の縮小率「5%詰める（既定）」／接近の最小距離1.00e-6）。**09-12に使った編集ナビゲーションのボタン（左右上下15°・1段近づく／離れる・フォーカス前の視点へ戻る）は、表示範囲には無かった**（パネル下端より下へスクロールすればあるかは未確認）。
18. **私の入力が無い間にScene Viewの視点が変わった（事実のみ。原因は未確定）**: 「操作・表示設定」を開くクリック→マウス移動→撮影（撮影時のOverlayは`位置=(-2.89e1,-2.45e1,3.10e1) 角度=(30.34,317.06,0)`で基準値のまま）の後、次の`sceneview-animation-state`までの間に、`rotationEuler (30.34,317.06,0)→(15.91,2.78,0)`、`pivot (-35.97,-30.60,38.65)→(-28.32,-27.82,42.61)`、`omniPivotWritePath None→Native`へ変化。`size`／`cameraDistance`は不変、アニメーション値はtarget＝value、`pivotMinusOmniBasis=0`。本体Unityは並行セッションと共有しているため、別の操作者の可能性を含めて調査中。
19. **視点変化の切り分け（途中経過）**: (a) 基準位置41834537以降のEditor.logは、テスト2本（各回EarthToMoon再読込）と、不変条件の破れ**「Path stable while dragging」`Path switched mid-drag: None → Native`**の1件のみ＝監視はScene View上のドラッグ入力を検知している。(b) 自動化チャネル`Temp/OmniOpenEditorAutomation/`の更新は私の応答（02:12:13）だけで、他セッションからのリクエストは無い。(c) 約4秒後の再計測で`rotationEuler=(34.47,317.41,0)`、`pivot=(-35.61,-31.33,38.35)`へさらに変化（(30.34,317.06)→(15.91,2.78)→(34.47,317.41)と往復）。`size`／`cameraDistance`は不変、アニメーション値はtarget＝value。**仮説は2つ**: 私のSendInputのボタン状態の取り残しでマウス移動がドラッグ扱いになった／利用者または他セッションがUIで直接操作している。
20. **視点変化の原因は手動操作（確定）**: カーソル位置を1秒間隔で6回サンプリングした間、私のツールは入力していないのに`(2041,767)`（Unityウィンドウ外）→`(1206,661)`→`(1288,579)`→`(1288,588)`と移動（ボタンはサンプル時点では非押下）。撮影ではOverlayのグリッド面X・Y・Zがすべてチェック済みに変わっていた（直前の撮影はYのみで、私はX・Zを押していない）。＝視点の変化とグリッド面の切替はマシン前の利用者の操作で、不具合でも私のSendInputの取り残しでもない。
21. **「Path stable while dragging」の判定は初期値`None`を特別扱いしていない（コードで確認）**: `OmniInvariantMonitor.EvaluatePivotPathStableValues(dragging, previous, current)`は「`previous == current`ならPass／ドラッグ中でなければSkip／それ以外はFail（`Path switched mid-drag`）」の3分岐のみ。＝ドメインリロード直後、Omniが最初に物理ピボットを書く前に始めたドラッグでは`None → Native`が必ずFailになる（検証結果19(a)の1件と整合）。ただし`None`は「リロード直後の初期値」と、`SceneViewViewportController`821行目付近の「float有限範囲を超える正本を表現できず経路を未確定にした」状態の2つの意味で使われており、後者でのドラッグ中の`Native`への遷移は本物の経路切替でありうる。
22. **`PivotWritePath.None`のコメントは実装より古い／`None`直前値は未テスト（コードで確認）**: enum`SceneViewViewportController.PivotWritePath`のコメントは`None`＝「まだ一度も`ApplyViewportPhysicalState`が走っていません」だけだが、実装（821行目付近）は「float有限範囲を超える正本を表現できず、直前の有限proxyを残して経路を未確定にした」場合にも`None`を代入している。監視側は`HasPreviousPivotWritePath`（初期化でfalse、1671行目で判定、1768〜1774行目で更新）を持つ。既存テスト`OmniInvariantMonitorTests.EvaluatePivotPathStableValues`はNative→Native（Pass）、Native→PinnedToOrigin（ドラッグ中Fail／非ドラッグSkip）、Native→ObserverWarped（直接ジェスチャーはSkip、それ以外Fail）のみで、**`None`を直前値とするケースは無い**＝`None→Native`のFailはテストで意図された挙動ではない。
23. **利用者は引き続きマシンを操作中（02:15:56〜02:16:06のサンプリング）**: カーソルは`(2523,414)`→`(2512,360)`→`(2388,649)`→`(2975,649)`→`(2771,707)`→`(2530,687)`と移動し、大半はUnityウィンドウ外（x>1792）。ボタンはサンプル時点で非押下。
24. **監視は`None`を直前値として記録する（コードで確認）**: `OmniInvariantMonitor.CapturePreviousFrame`はViewportStateのスナップショットが取れれば`HasPreviousPivotWritePath=true`とし、`PreviousPivotWritePath=snapshot.PivotWritePath`を`None`でもそのまま記録する。`EvaluatePivotPathStableDuringDrag`のSkipは「スナップショット無し」「直前値無し」だけ。＝リロード後は「前フレーム=`None`（未適用）」が基準になり、ドラッグ中にOmniが初めて物理ピボットを書いた瞬間の`None→Native`が構造的にFailになる。`None`のもう1つの意味（821行目）は、Overlay非表示（標準描画）へ切り替えた際に正本がfloatで表せず経路を意図的に未確定にしたケースで、こちらからのドラッグ中の遷移は本物の経路変化でありうる。→ **UB-017として記録**。
25. **UB-017の修正の影響範囲（コードで確認・途中）**: `PivotWritePath`への代入は`SceneViewViewportController`の7か所（815／1914／2377／2869=Native、2898=ObserverWarped、2918=PinnedToOrigin、821=None）で、`None`を代入するのは821行目（Overlay非表示で正本が表現不能）だけ。比較は446／3954行目の`!= ObserverWarped`と4024行目の`== ObserverWarped`だけなので、`None`を「未適用」と「表現不能で未確定」に分けても影響しない。監視側の不変条件「座標一致」（`EvaluatePivotMirror`、1003行目の`switch`）はNative／ObserverWarped／PinnedToOrigin以外を**defaultで「The pivot has not been written yet」としてSkip**しており、監視は既に`None`を「未書き込み」と解釈している（821行目の「表現不能で未確定」の`None`にも同じ文言が出るので、2つ目の意味には文言が不正確）。`PivotWritePath`の参照は6ファイル67か所（制御19／監視20／`OmniSceneViewVerification`10／`OmniSceneNavigationGestureRouter`1／`OmniInvariantMonitorTests`12／`SceneViewRenderContextCacheTests`5）。テストは`OmniInvariantMonitorTests.EvaluatePivotPathStableValues`の1メソッド5ケース（スコープ区切り）で、`None`は未使用。
26. **利用者の状態（02:18:34〜02:18:41）**: カーソルはUnityウィンドウ外`(1968,1075)`付近でほぼ静止（数ピクセルの移動のみ）、ボタン非押下。＝マシンの前にはいるがUnityは操作していない様子。マウスを奪うSendInputは引き続き控える。
27. **`PivotWritePath`の残り参照（コードで確認）**: `OmniSceneViewVerification`は表示用の出力と`ToString() != "ObserverWarped"`の比較のみ、`OmniSceneNavigationGestureRouter`はコメントのみ、`SceneViewRenderContextCacheTests`は`ToString() == "ObserverWarped"`の比較と、リフレクションで`PivotWritePath`フィールドを扱う3か所（1136／1276／1812行目）。**`"None"`との比較はどこにも無い**。＝enumの**末尾**に値を追加すれば、既存値の整数も文字列比較も変わらないリフレクション3か所はフィールド値を**読んで**`ToString() == "ObserverWarped"`と比べるだけで、値を設定していない＝末尾追加で壊れない。。利用者のカーソルは02:20:32〜02:20:39に`(2034,1050)`で静止（Unityは操作していない様子）。
28. **UB-017の修正は単体ビルドでコンパイルが通る**: `dotnet build Omni.Editor.csproj`（出力先をスクラッチへ逸らす）で**エラー0**（警告79件は既存と同数）。制御側（`SceneViewViewportController.cs`）と監視側（`OmniInvariantMonitor.cs`）はこのcsprojに属する。テスト（`Omni.Manager.Tests`）はcsprojの循環参照で単体ビルドできないため、Unity側で確認する。
29. **利用者の状態（02:24:10〜02:24:16）**: カーソルは02:20以降`(2034,1050)`で静止（約4分）、ボタン非押下。＝Unityは操作していない。マウスを使わないUnity側のコンパイルとテストは実行する（SendInputは引き続き慎重に扱う）。
30. **UB-017の修正はUnityでコンパイルされ、監視のテストが通る**: `refresh`（基準位置41862603）→`*** Tundra build success (5.30 seconds), 35 items updated`→`Begin MonoManager ReloadAssembly`、`error CS`なし。`run-editmode-tests:Omni.Editor.Manager.Tests.OmniInvariantMonitorTests` **17/17 PASS**。※追加した2ケースは既存メソッド`EvaluatePivotPathStableValues`内のスコープなので、テスト件数は09-11と同じ17のまま。件数だけでは新しいアサーションが実行されたことを証明できないため、修正前に失敗することを別途実測する（未検証項目9）。
31. **UB-017の回帰テストは修正前に失敗し、修正後に通る（実測）**: ①実験前の結果XMLで`OmniInvariantMonitorTests.EvaluatePivotPathStableValues`はPassed。②監視ファイルをスクラッチへ退避（SHA256 `D380F6E9…DB44`）。③`if (previous == …PivotWritePath.None)`（ファイル中にちょうど1つ）を`if (false && …)`へ置き換えて旧挙動を再現→`refresh`で`Tundra build success (14 items)`。④そのテストだけ実行→**passed=0, failed=1**、メッセージ`Expected: True But was: False`（追加した`None→Native`ケースの`result.Ok`が旧挙動でfalse）＝新しいアサーションが実行されている。⑤退避ファイルで復元（SHA256一致）→`Tundra build success (14 items)`→再実行**passed=1**。
32. **UB-017の実機確認の前提条件を計測**: 復元後のコンパイルとテスト実行（ドメインリロードを伴う）の後、`sceneview-animation-state`で`omniPivotWritePath=None`（リロード後に一度も物理ピボットを書いていない）、位置・回転・サイズはvalue＝target、`pivotMinusOmniBasis=0`。利用者のカーソルは02:28:09〜02:28:15も`(2034,1050)`で静止（02:20以降約8分、Unityは操作していない）。
33. **どのドラッグが「直接ジェスチャー」か（コードで確認）**: `OmniSceneNavigationGestureRouter.ResolveGestureKind(button, alt)`は、中ボタン＝Pan（Altありは`None`）、Alt＋左＝Orbit、Alt＋右＝Dolly、**Altなしの左・右は`None`**。監視の`EvaluatePivotPathStableDuringDrag`はルーターがジェスチャーを所有している間（`IsGestureActive`）は`None`判定より前にSkipする。＝UB-017の実機確認には、ルーターを通らないドラッグが必要。右ボタンはSendInputの誤変換リスクがあるため、**ハンドツール（Q）＋Altなしの左ドラッグ（Unity純正のパン）**を使う。
34. **UB-017の実機確認（1回目）は前提が成立せず不成立**: カーソル静止を確認（`(2034,1050)`→同）→基準位置41933709→事前`omniPivotWritePath=None`→Scene View空き領域`(850,600)`をクリック→Q→左ドラッグ`(850,600)→(960,650)`。pivotは`(-35.504,-30.743,39.665)→(-37.101,-30.179,38.974)`とパンし回転は不変、**Editor.logの警告・拒否は0件**。ただし**ドラッグ後も`omniPivotWritePath=None`のまま**で、`pivotMinusOmniBasis=0`（基底だけ記録された）。＝誤警告の前提である「ドラッグ中の最初の物理ピボット書き込み（`None→Native`）」が起きていないので、この0件は修正の効果を示さない。逆向きドラッグ`(960,650)→(850,600)`でpivotは事前値とビット一致に戻り、W（ムーブツール）を送った。
35. **1回目が不成立だった理由と、誤警告が起きた状態（ログと自動化で確認）**: 現在のScene Viewは`describe-radial-warp-state` = `overlayHidden=0, exploreFromSceneView=1, sceneViewMode=Radial, selected=none, hasDriver=0, selfCentered=0`で、仮想ビューポートが働かず、ドラッグでは基底の記録だけが行われ書き込み経路は`None`のまま残る（検証結果34と整合）。一方、元の誤警告の直後の文脈は`Logical=(-28.885,-24.516,31.044) Unity=(-28.89,-24.52,31.04) 経路=Native / 自己中心`＝**自己中心Radial（仮想ビューポート有効）**の状態で起きていた。~~その後、利用者の手動操作でモードが変わったと考えられる（推測）~~ → **この推測は誤り（検証結果41で訂正）**。
36. **実機確認1回目の後始末は完了（撮影で確認）**: Q後のツールパレットはハンドツール選択、W後はムーブツール選択に戻っている。pivotは事前値とビット一致（検証結果34）。
37. **UB-017修正後の回帰ゲート**: `run-interaction-stage-tests` **44/44 PASS**。`run-galaxy-interaction-regression-tests` **129 PASS / 1 FAIL** — `Omni.Editor.Manager.Tests.OmniApproachDriverTests.FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`が`Expected: 10000000012 But was: 10000000000`（`OmniApproachDriverTests.cs:1024`）。09-12時点このゲートは124/124 PASSで、その後テストの追加（件数130）と他のコミット（`a87a568a`等）が入っている。ゲートの前後でシーン（`sceneDirty=False`）とScene Viewの姿勢は不変。
38. **`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`の失敗はUB-017と無関係（A/B実測）**: UB-017で変えた3ファイル（制御・監視・監視テスト）をスクラッチへ退避（SHA256 先頭`948CD7EDBD83`／`D380F6E9EF4A`／`6973819D5AFF`）→`git cat-file -p HEAD:<path>`で変更前の版を書き戻し→`Tundra build success (35 items)`→**(A) 同じテストが同じ内容で失敗**（`Expected: 10000000012 But was: 10000000000`、`OmniApproachDriverTests.cs:1024`）→退避ファイルで3つとも復元（SHA256一致）→`Tundra build success (35 items)`→(B) UB-017ありでもfailed=1。＝HEAD時点で既に失敗している。09-12にこのゲートは124/124 PASSだったので、その後の他のコミットで入った回帰の可能性が高い（**推測**）。1024行目は`firstFocus.Value.X`と`expectedFocus.Value.X`の比較で、期待`1e10+12`（子の論理Bounds中心）に対し実際`1e10`（ルートの位置）＝子のBoundsではなくルート位置へフォーカスしているように読める。
39. **失敗の読み解き（結果XMLとテストコードで確認、原因は仮説）**: (B)の失敗も同じアサーション（結果XML: `Expected: 10000000012 But was: 10000000000`、`OmniApproachDriverTests.cs:1024`）。テストはLogicalTransform `LocalPosition=(1e10,2e10,3e10)`の子にローカル位置`(12,-3,2)`のCubeを置き、`expectedFocus = OmniApproachDriver.TryResolveNavigationTarget(root).Position`（子を含むBounds中心）と`FocusSelection`後のフォーカスを比べる。`FocusSelection`は仮想ビューポートが有効ならナビゲーション目標をフォーカスにし、無効ならLogicalTransformのルート位置へフォーカスする分岐へ進む。実際の値がちょうどルート位置`1e10`なので、**テスト内で`UsesVirtualViewport`がfalseになり非仮想の分岐を通った**と推測する。ライブのEditorでも`hasDriver=0, selfCentered=0`で仮想ビューポートが働いておらずUB-017の実機確認が不成立だった（検証結果34・35）ことと同じ原因の可能性がある（**仮説**）。09-12以降にFフォーカス関連ファイルへ入ったコミットは`2a7bf5dc`（09-15 01:34 Add Scene View radial acceptance and verification assets）、`4a9bc57d`（RMB回転基準）、`3f6dfd9a`（UB-002）。`a87a568a`は`RadialGlobalRenderSystem`も変更している。
40. **仮想ビューポートの条件と`2a7bf5dc`の変更（コードとgitで確認）**: `SceneViewViewportController.UsesVirtualViewport` = `viewState.IsRadialSceneViewActive && RadialGlobalRenderSystem.SupportsSceneViewViewport()`（非正射投影のとき）。テストの`EnsureRadialViewportSupport()`はRadialマテリアルのCubeを作って後者だけを満たし、前者（`IsRadialSceneViewActive`）は整えていない。**`2a7bf5dc`（09-15 01:34 Add Scene View radial acceptance and verification assets）は`SceneViewViewportController`に`!viewState.ExploreFromSceneView`の条件を6か所追加**し、同じコミットで`OmniViewState`（+157行）、`OmniSceneOverlay`（+311行、「Scene Viewで探索」）、`WarpCameraSelection`（+235行）、`Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md`（新規）を変えている。ライブのEditorは`exploreFromSceneView=1, selfCentered=0`（検証結果35）。**仮説（絞り込み）**: 新しい「Scene Viewで探索」モードでは自己中心／仮想ビューポートの経路が無効になり、テストが前提とする分岐とUB-017の実機再現に必要な状態の両方が外れた。**製品の回帰か、意図した仕様変更にテストが追随していないだけかは、意図の文書を読むまで判断しない**。
41. **Scene View Radialの新しい設計と、失敗テスト・UB-017実機確認への影響（設計文書・コード・撮影で確認）**: `Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md`（`2a7bf5dc`で新規）によれば、Radial表示にはOverlayで設定元の`RadialCamera`を1台選ぶ必要があり、**未選択・失効・Overlay非表示のときはそのScene ViewだけUnity標準描画へ退避する**。「Scene Viewで探索」はON（既定）で圧縮基準＝Scene View自身、OFFで選択した実カメラ。コードも`OmniViewState.IsRadialSceneViewActive = !OverlayHidden && WarpCameraSelection.ResolveRadialCamera(this) != null`、`IsSelfCenteredRadialSceneViewActive = IsRadialSceneViewActive && ExploreFromSceneView`（`ExploreFromSceneView`既定true）。**利用者が操作する前（Play停止直後、`resume-layout.png`）の撮影で既にOverlayは「RadialCamera: RadialCameraを選択してください」「標準表示: RadialCameraを選択してください」**だった＝検証結果35の「利用者の操作でモードが変わった」は誤り。それでも誤警告の文脈は「経路=Native / 自己中心」だったので、**監視の文脈ラベルが新しい判定（RadialCamera必須）とずれている可能性**がある（未確認）。失敗テスト`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`は隠しScene ViewとRadialマテリアルのCubeを作るだけでRadialCameraを選択しておらず、新設計では標準表示扱い＝非仮想の分岐（ルート位置）が設計どおり。**製品の回帰ではなく、`2a7bf5dc`の設計変更にテストが追随していない可能性が高い**（仮説。更新済みの他テストの用意方法と照合して確かめる）。
42. **「テストが新設計に追随していない」仮説を支持する事実（gitとコードで確認）**: `2a7bf5dc`で更新されたテスト（`SceneViewRenderContextCacheTests`ほか）は、Radial表示を「CameraのGameObjectに`RadialCamera`を付ける→`viewState.WarpCameraOverride = そのCamera`→`viewState.ExploreFromSceneView = true`」で有効にしている（差分の追加行で確認）。一方`OmniApproachDriverTests.cs`の最終変更は`3f6dfd9a`（09-13、UB-002）で`2a7bf5dc`の更新対象に含まれておらず、未コミットの変更も無い（並行セッションと編集が衝突しない）。
43. **監視の文脈ラベル「自己中心」はRadialが有効かを見ていない（コードで確認）**: `OmniInvariantMonitor.BuildContext`は`centre = viewState.UseGameCameraAsWarpCenter ? "reference camera" : "self-centered"`で、`UseGameCameraAsWarpCenter`は`!ExploreFromSceneView`。RadialCameraが選ばれているか（`IsRadialSceneViewActive`）を見ないため、**標準表示へ退避している間も「自己中心」と表示される**。＝検証結果41の食い違いの説明がつき、**UB-017の元の誤警告は標準表示（RadialCamera未選択）の状態で起きていた**。私のハンドツールでのパンでは`None`のままだったのに対し、利用者の操作（視点を回していた）では`Native`になったのは、RMB見回しなど物理ピボットを直接書く別の経路を通ったためと考えられる（**仮説**）。ラベルが誤解を招く点は、診断表示の小さな不具合候補として記録する。
44. **失敗テストの修正前の基準と、揃えるべき用意方法（実測・コードで確認）**: `run-editmode-tests:Omni.Editor.Manager.Tests.OmniApproachDriverTests` **21 PASS / 1 FAIL**（失敗は`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`のみ、同じ`Expected: 10000000012 But was: 10000000000`）。`2a7bf5dc`後の`SceneViewRenderContextCacheTests.EnsureRadialViewportSupport`は「`viewState.OverlayHidden=false`→Radialマテリアルのキューブ→そのキューブに無効化した`Camera`と`RadialCamera`を付ける→`viewState.WarpCameraOverride`にそのCamera→`viewState.ExploreFromSceneView=true`→`MarkDirty`」。`OmniApproachDriverTests`で同名の補助処理を呼ぶのは4テスト（75行`CameraDistanceSafeCeilingOverrideForTesting_OnlyTightensProductLimit`／271行`ApplyApproachStep_RetreatBeyondCameraDistanceCeilingPushesPivotInstead`／367行`ApplyApproachStep_NormalDistanceKeepsPivotOnFocus`／974行の失敗テスト）で、367行のテストだけは自分で`m_RadialCameraObject`に`Camera`と`RadialCamera`を付けている。
45. **失敗テストは`2a7bf5dc`の設計変更に追随していなかっただけ（実測で確定）→テストを修正**: `OmniApproachDriverTests.EnsureRadialViewportSupport`を`2a7bf5dc`後の`SceneViewRenderContextCacheTests`と同じ形（`OverlayHidden=false`、Radialキューブに無効化した`Camera`と`RadialCamera`、`WarpCameraOverride`、`ExploreFromSceneView=true`）へ揃えた。`refresh`（基準位置42011969）→`Tundra build success (1.27 seconds), 5 items updated`→`run-editmode-tests:Omni.Editor.Manager.Tests.OmniApproachDriverTests` **22/22 PASS**（修正前21 PASS/1 FAIL）。補助処理を呼ぶ4テスト（`CameraDistanceSafeCeilingOverrideForTesting_OnlyTightensProductLimit`／`ApplyApproachStep_RetreatBeyondCameraDistanceCeilingPushesPivotInstead`／`ApplyApproachStep_NormalDistanceKeepsPivotOnFocus`／`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`）はすべてPassed。＝設計どおりRadialCameraを選ぶと仮想ビューポートの分岐を通り、子を含むBounds中心へフォーカスする。**製品の回帰ではない**。
46. **回帰ゲートは全件緑に戻った**: `run-galaxy-interaction-regression-tests` **130/130 PASS**（結果XMLのtest-case 130件、失敗0）。修正前は129 PASS/1 FAIL（検証結果37）。実行後も`scene=EarthToMoon, sceneDirty=False, selectionCount=0`。
47. **UB-018の修正前確認（コード・訳ファイルで確認）**: ラベルを組み立てるのは`OmniInvariantMonitor.cs`の1か所だけで、ラベル文字列を比べるテストは無い。`ja.po`に標準表示の既存訳`"Standard rendering (no warp)"`（357行）と`"Standard rendering (no warp; overlay is hidden)"`（360行）があり再利用できる。`OverlayHidden`／`IsRadialSceneViewActive`は`OmniViewState`の`internal`、`UseGameCameraAsWarpCenter`は`public`。
48. **UB-018を修正し、修正前Fail／修正後Passを計測**: `ResolveWarpCentreLabel(overlayHidden, radialActive, useGameCameraAsWarpCenter)`を追加し`BuildContext`から使用。単体ビルド`Omni.Editor.csproj` 0エラー→Unity`Tundra build success`（`error CS`なし）→`OmniInvariantMonitorTests` **18/18 PASS**（XMLで新テストPassed）。旧判定を一時注入すると**17 PASS / 1 FAIL**（`But was: "self-centered"`）、除去後**18/18 PASS**、一時コードの残存0件をgrepで確認。※途中、名前空間を誤った`run-editmode-tests:Omni.Editor.Tests.OmniInvariantMonitorTests`は**0件一致で成功扱い**になった（証拠にしていない。正しくは`Omni.Editor.Manager.Tests`）。
49. **UB-018修正後も回帰ゲートは緑、Editorは汚していない**: `run-galaxy-interaction-regression-tests` **130/130 PASS**。その後の`editor-state`は`isPlaying=False, isCompiling=False, scene=EarthToMoon, sceneDirty=False, selectionCount=0`。
50. **Editor.logの場所が変わっていた**: ユーザーフォルダ側（LOCALAPPDATA配下）の`Editor.log`は起動直後の5268バイトで止まっており、末尾に「Logs moved to project-relative Editor.log file」とある。コンパイル判定はプロジェクトの`Logs/Editor.log`で行う（本節のこれまでの基準位置もこちらの値）。
51. **今の視点でも格子線は描かれている／原点の水平面が見えないのは既定設定と姿勢で説明がつく（実測・撮影・コード）**: 02:52の`grid-submission-state`は`gridLines=143, visibleDrawn=1, lineMeshVertices=572, labelRects=0`（前回222から変化＝利用者の操作で視点が変わった）。02:53の`sceneview-animation-state`は`pivot=(-35.50,-30.74,39.66)`、回転`(32.33,324.76,3.08)`、距離12.04で、位置・回転・サイズとも value＝target、animating=0、`pivotMinusOmniBasis=0`（＝今はUB-008のtarget≠valueは残っていない）。ここから計算したカメラ位置`(-29.63,-24.30,31.35)`はOverlayの`Unity: (-2.96e1, -2.43e1, 3.14e1)`と一致し、視線は水平から2.3°〜62.3°下向き（縦画角60°と仮定）。コードでは`GridFollowsCamera`の既定がfalse（SessionState）で3平面は原点に固定（`TryGetGridPlaneCoordinate`）、平面ごとの表示は`GridShowPlaneYZ/XZ/XY`。＝カメラより上にあるY=0の水平面は視野に入らない。撮影`grid-view-0254.png`とその右側の拡大では、青・緑の面を横切る細い格子線が複数本見えた。軸ラベルは画面に無い（`labelRects=0`と一致）。
52. **CS0618（非推奨API）の警告がコンパイルのたびに出ている（Editor.logで確認。本日の自分の変更由来ではない）**: 基準位置42032635以降の3回のコンパイルで、`WarpCameraSelection.cs(95,38)/(96,46)`（`FindObjectsByType(FindObjectsInactive, FindObjectsSortMode)`、`2a7bf5dc`で追加・作業ツリーは未変更）、`OmniPerformancePlayerBuilder.cs(337,45)`（`PlayerSettings.GetScriptingBackend(BuildTargetGroup)`）、`EarthToMoonHud.cs(91,33)`・`EarthToMoonAutomation.cs`の5か所（`FindFirstObjectByType`／`FindObjectsSortMode`）。Consoleのステータスバーにも`WarpCameraSelection.cs(95,38)`の警告が表示されていた。リポジトリ内の非推奨でない書き方は`FindObjectsByType<T>()`／`FindObjectsByType<T>(FindObjectsInactive.X)`（例: `OmniCameraScanner.cs:22`）。本日変更したファイルには警告なし。※最初の検索は正規表現の誤り（`(95,38):`のコロンで一致しない）で0件になったので証拠にしていない。
53. **UB-018の修正後のラベルを実機ログで確認→Verified**: 利用者の操作中に自然に出た破れ（基準位置42032635以降でこの1件）の文脈が`経路=Native / 標準描画（ワープなし）`。RadialCamera未選択の状態と一致し、修正前なら「自己中心」と出ていた条件。
54. **その破れはOverlayの「角度」欄への数値入力による誤警告と判断→UB-019としてFound登録（ログ・計算・コード）**: 破れは`Stable without input`／`Rotation changed by 70.33° with no input`、Logical位置は02:53の姿勢のカメラ位置と一致。03:00:39の`sceneview-animation-state`は回転`(322,144,41.0000038)`・pivot`(-24.05,-16.89,23.67)`・`omniPivotWritePath=Native`で、Xだけ32.33→322の変化量が**70.33°**と一致。`OmniSceneOverlay`の`onRotationChanged`／`onPositionChanged`は`TryMoveCamera`を呼ぶだけで監視へ通知しない（UB-014の修正前と同じ形）。直前のログは自分のテスト後のEarthToMoon再読込とAsset Pipeline Refreshで、テスト実行中ではない。※利用者が実際に角度欄へ入力したかは本人に確認していない（値の一致からの推定）。
55. **UB-019を修正し、修正前Fail／修正後Passを計測**: `OmniSceneOverlay`の位置・角度欄の成功時に`NotifyCameraDiscontinuity`（比較基準だけ破棄、違反の記録は残す＝コードで確認）を呼ぶ形にした。新規`OmniSceneOverlayTests` **2/2 PASS**、修正前の形へ一時的に戻すと**1 PASS / 1 FAIL**（`Expected: 1 But was: 0`）、SHA256一致で復元後**2/2 PASS**。各コンパイルとも`Tundra build success`で`error CS`なし。
56. **UB-019を実機A/Bで確認（実OS入力）**: 回帰ゲート130/130 PASSの後、Overlayの角度X欄をダブルクリック→Ctrl+A→数字キー→Enterで変更。修正後（322→330）は破れ0件、修正前の形の一時コンパイル（330→338）では`Stable without input`／`Rotation changed by 8° with no input`が1件。しきい値0.01°。途中、ダブルクリックだけでは欄の文字が全選択されず「3322」になったので、確定前にCtrl+Aで選び直した（確定はしていない）。撮影は`ub019-*.png`。
57. **視点を実験前の値へ戻し、修正後の2回目の確認も破れ0件→UB-019をVerified**: 修正後のコードで角度X欄を338→322へ同じ手順で戻した。`Logs/Editor.log`の破れ0件、`TryMoveCamera`失敗0件。姿勢は回転`(322,144,41.0000114)`・pivot`(-24.0528069,-16.8860779,23.6732121)`で、実験前`(322,144,41.0000038)`・`(-24.0528069,-16.8860779,23.6732101)`との差は角度→四元数→角度の丸め（ビット一致ではない）。 実験後の`editor-state`は`isPlaying=False, scene=EarthToMoon, sceneDirty=False, selectionCount=0`（シーンは汚していない）。
58. **UB-019と同種の経路は他に見つからなかった（コード検索）／差分は変更行だけ（git）**: `Assets/Omni/Core/Editor`全体で姿勢を置き換える関数（`TryMoveCamera`／`TryPlaceEditingView`／`LookAt`／フォーカス・飛行系など、27ファイル125件）の呼び出し元を確認。製品コードはScene ViewのIMGUI入力で動くドライバ（自由飛行・接近・ジェスチャ・見回し）、キー入力の`OmniEditingShortcuts`（UB-014で通知済みの編集ナビゲーション経由）、本体、`OmniSceneOverlay`（今回の2か所）だけで、UIElementsのコールバックから通知せずに姿勢を置き換える経路は他に無い（検索した関数名の範囲での結論）。`git diff --numstat`で`OmniSceneOverlay.cs`は+24/-2、`--ignore-cr-at-eol`でも同じ＝改行コードだけの差分は無い。作業開始時にMだった`ProjectSettings/OmniEditorSettings.asset`は一覧から消えていた（自分は触っていない）。
59. **UB-019修正後の近傍ゲートも緑**: `run-interaction-stage-tests` **44/44 PASS**（入力を使わないゲート。利用者が03:19に操作中だったためSendInputの実験は見送り）。
60. **UB-016の軸ラベルは`a87a568a`後も実行時に生成・表示されている（実測・撮影、入力なし）**: 視点を回転`(322,144,41)`へ戻した状態で`grid-submission-state`は`labelRects=1, fixedCacheHit=0`（IMGUIへ縮退したラベルを含むフレームは完全キャッシュにしない＝UB-016の修正どおり）。同じ姿勢の03:09の撮影を切り抜くと、軸線の交点のすぐ右に白文字＋赤縁取りの「0」ラベルが見える。コードではラベルの刻みが基準スケールの1000倍で、カメラ座標付近の刻みの倍数だけを置くため、原点から数十mの視点では「0」だけになり、原点が画面外なら`labelRects=0`（検証結果14の視点）になる。**未確認**: 0以外の目盛りラベル（カメラが刻みの範囲まで離れたとき）。
61. **UB-008の候補だったアニメーション付き`LookAt`は、観測した目標値の直接の書き手ではない（コード・Unity同梱XML）**: 製品コードでアニメーションありの`LookAt`は`SceneViewViewportController.cs`の`TryRecenterPivot`（1609行）とフォーカスの枠決め（4540行）の2か所で、どちらも`LookAt(Vector3.zero, rotation, size, ortho, false)`。Unity同梱の`UnityEditor.CoreModule.xml`で5番目の引数は`instant`（falseでアニメーション）と確認。ただし目標の位置は原点になるはずで、UB-008の保存レイアウトの`m_Target=(-9.26,63.28,37.69)`とは合わない。また2か所とも仮想ビューポート（Radial有効）でだけ通るため、RadialCamera未選択の今の状態では操作実験で再現できない。
62. **Bug一覧と詳細の状態を全件照合し、UB-016の状態行の更新漏れを修正（文書）**: UB-001〜UB-019の一覧の状態と詳細の`- 状態:`行を比べ、食い違いはUB-016だけ（一覧Verified／詳細Found）。詳細には09-12の修正前（`gridQuads=0, labelRects=12`、撮影でラベルなし）・修正後（`fixedCacheHit=0`、撮影で`-4000`などのラベル表示）の実測と回帰テスト2件があるので、状態行をVerifiedへ直した。UB-012は理由の表記ゆれ（/と／）だけで状態は同じBlocked。
63. **UB-017の実機確認を標準表示のまま試す準備で、要求したドメインリロードが保留中（実測）**: 元の誤警告は標準表示で起きていた（検証結果43・UB-018）ので、RadialCameraを選ばずに「リロード直後（経路None）→ドラッグ中に経路確定」を起こす方針にした。03:31:47に利用者の無操作64.6秒を確認し、03:32:02に`diagnostic-domain-reload`（中身は`EditorUtility.RequestScriptReload`をdelayCallで呼ぶだけ）を要求したが、03:40:21でも`generation=134, requestedGeneration=135, completed=False`、Editor.logの増加0バイト。その間の前面ウィンドウはChromeで、Unityは`Responding=True`、`editor-state`は`isCompiling=False, isUpdating=False`。**仮説**: Unityが背面にある間はスクリプトリロードが保留され、次にUnityを前面にしたときに実行される（未確認）。利用者が継続して操作中（5分間の最大無操作23.8秒）のため、Unityを前面化してフォーカスを奪う操作とSendInputは行っていない。**影響**: 利用者が次にUnityへ戻ったとき、このリロード（数秒の待ち）が起きる可能性がある。データの変更は伴わない。
64. **Unityは不在中に再起動されていた／前回のUnityで出た破れ3件はテスト実行中のもの（ログ）**: 利用制限のリセット後、PID 21404は無く、PID 49604（06:22:51起動、EarthToMoonStandardComparison）に変わっていた。`Editor-prev.log`（09-15 05:51起動・06:22正常終了）に破れ3件（`Stable without input` 88.04m／`Move within bound` 88.04m／`座標一致` 42.31m）があるが、いずれも`Executing IPrebuildSetup ... TestRunBuilder`・`IgnoreFailingMessages`・`LogDepthVerification.unity`の開き直しの区間で、EditModeテストが姿勢を直接書く間に出たもの（検証結果13と同じ区間）。利用者操作の不具合とは判断しない（テスト名は未特定）。保留していたドメインリロードは、Unityが前面になった状態では約15秒で完了した（背面で保留されていたという仮説を支持）。自分の変更ファイルの差分行数と修正の目印は以前の記録と同じで、他者の変更は混ざっていない（`OmniOpenEditorAutomation.cs`の他の2行はテスト一覧への並行セッションの追加）。Alt+左ドラッグ（ルーター）は監視が`directGesture`でSkipするため、UB-017の確認には使えなかった。
65. **UB-017を実機A/Bで確認→Verified（実OS入力）**: 修正後の形で、`diagnostic-domain-reload`（Unity前面で約15秒で完了）直後の経路`None`からRMBドラッグ1回（ルーター外の`OmniSpaceLookDriver`＝`directGesture=false`で「経路不変」の判定を通る）→経路`Native`、破れ**0件**。`OmniInvariantMonitor.cs`の`None`直前値のSkipだけを`if (false && ...)`で一時的に無効化してコンパイル（リロードで経路`None`）→同じRMBドラッグ（逆向き）→`Path stable while dragging`／`Path switched mid-drag: None → Native`（`経路=Native / 標準描画（ワープなし）`）が**1件**、ステータスバーにも表示。退避ファイル（SHA256 `22744f7a…`）から復元。視点は逆向きのドラッグでドラッグ前の値にビット一致で戻った。コンテキストメニューは出ていない（撮影で確認）。
66. **実験で変えた視点を戻した／角度欄の入力でも誤警告なし（UB-019の実機確認3回目）**: Alt+ドラッグで変わった回転を、Overlayの角度欄（X・Y・Zの順にダブルクリック→撮影でフォーカス確認→Ctrl+A→0→撮影→Enter）で起動直後の`(0,0,0)`へ戻した。破れ0件・`TryMoveCamera`失敗0件。回転は一致したが、pivotは`(-29.6307812,-24.3003349,-222.684052)`→`(-29.855648,-24.334795,-222.657837)`で約0.23m違う（角度欄はEyeを保って回すため、Orbitで動いたEyeの差が残る）。シーンのデータではなくScene Viewの視点だけの差なので、位置欄の入力は行わず記録に留めた。
67. **UB-016の0以外の目盛りラベルも表示されている（撮影・実測、入力なし）**: UB-017の実験時の撮影を切り抜くと、Z軸（青）の端点付近に白縁取り＋軸色の「1000」「4000」「5000」が表示されていた。06:44:30の`grid-submission-state`は原点から約224m離れた視点で`labelRects=3, fixedCacheHit=0`。刻みは基準スケールの1000倍で、画面上で重なるラベルは`DrawGuiLabel`が捨てるため一部だけが残る（2000・3000が無いのは重なり除外によるという見立てで、個々の除外は未確認）。＝検証結果60で残した「0以外の目盛りラベル」の未確認は解消。
68. **UB-007の再現はシーン切替が必要なため見送り（自動化コマンドの確認）**: UB-007の次の手順は「Galaxy→LogicalTransformのシーン切替直後に初回選択」。本体Unityは今、並行セッションが変更中の`EarthToMoonStandardComparison`を開いており（`sceneDirty=False`）、文書の決まりでは検証後に元のシーンを開き直す必要があるが、自動化コマンドはシーンごとの専用コマンドだけで、`EarthToMoon`系を開くものが無い。UI操作で戻すのは確実でなく、他セッションの作業を壊す恐れがあるため、シーン切替は行わず利用者の判断を待つ。
69. **UB-020として登録（Omniパッケージ内の非推奨API警告、ログ・コード・Unity同梱XML）**: 現在のUnity（06:22起動）の`Logs/Editor.log`でCS0618は`WarpCameraSelection.cs(95,38)`／`(96,46)`だけ（各4件）。以前のログには`OmniPerformancePlayerBuilder.cs(337,45)`もあった。2ファイルとも他者の未コミット変更は無い（`git status`）。置き換え先の`GetScriptingBackend(NamedBuildTarget)`は`UnityEditor.CoreModule.xml` 40974行に存在し、`FindObjectsByType<T>(FindObjectsInactive)`はリポジトリ内に使用例がある。デモ／プロジェクト側の同種の警告は対象外（並行セッションの担当）。
70. **UB-020を修正→Verified（コンパイル・テスト・撮影）**: `WarpCameraSelection`は`FindObjectsByType<RadialCamera>(FindObjectsInactive.Include)`、`OmniPerformancePlayerBuilder`は`GetScriptingBackend(NamedBuildTarget.Standalone)`へ置き換え。単体ビルド`Omni.Editor` 0エラー（警告79→77）、`Omni.Manager` 0エラー・0警告。Unityコンパイル（基準位置277399）で`error CS`なし・**CS0618が全体で0件**。`run-galaxy-interaction-regression-tests` **130/130**、`WarpCameraSelectionTests` **16/16**。修正後の撮影でステータスバーの警告表示が消えた。`editor-state`は`sceneDirty=False`。デモ／プロジェクト側（`EarthToMoonHud`・`EarthToMoonAutomation`）の同種の警告は対象外のまま。
71. **探索（E1ホイール接近・E2未選択のF・E3位置欄への巨大値）とUB-021の発見（実入力・ログ・コード）**: E1はpivot zが約0.37m前進、破れ0件で正常。E2は視点不変・ログなしで正常（Unity標準と同じ）。Overlayの状態行「Navigator: ready」などが英語なのは、`ja.po`で英語のまま登録された意図的な表示（2238〜2254行）。E3で位置Zに`1e12`を確定すると、標準描画のままUnityのpivotもz≈1e12へ移動（標準描画ではクランプしない設計＝`SceneViewViewportController.cs` 822〜823行）、Overlayは「⚠ ピン留め中」「⚠ この位置はfloatで表現できません」を表示、ConsoleにはUnityの赤いエラー「Screen position out of view frustum」が再描画ごとに出た（設計どおりの限界として観察に留める）。同時にX/Yが表示の3桁値へ丸められていた＝**UB-021**としてFound登録。また「ピン留め中」の表示は`!IsPositionRepresentable`（floatで表現できるか）だけで決まり、標準描画では実際にはピン留めしていない（`omniPivotPinned=0`、Unity座標も1.00e12）ので、表示が実状態とずれている可能性がある（未登録の候補。UB-021の後で調べる）。
72. **UB-021を修正→Verified（単体テスト・実機・回帰ゲート）**: `onPositionChanged`を`TryResolveEditedPosition`（編集した欄だけ入力文字列を解析し、残り2軸は欄の全精度`Value`を使う）へ変更。`OmniSceneOverlayTests` 3/3、修正前の形では`TryResolveEditedPosition`が`But was: "-29.8999999999…"`で失敗、SHA256一致で復元後3/3。実機では位置Xに`-29.855648`→位置Yに`-24.334795`を確定してもXが丸められずに残った（破れ0件）。回帰ゲート130/130。途中、QAスクリプトで「-」「.」を1文字キーとして送ると`[char]`の値でVK_INSERT／VK_DELETEになることに気づき、名前付きキー`minus`／`period`を追加した（日本語コメントを入れたらWindows PowerShell 5.1がBOMなしUTF-8をANSIとして読んで行が壊れたので、コメントはASCIIにした）。1e12にいた間、Unityの「Screen position out of view frustum」エラーが88件出たが、視点を戻すと止まった。
73. **探索で動かした視点を元に戻した／UB-021の実機確認2回目**: 修正後のコードで位置Z欄に`-223.288086`を確定し、pivotが探索開始時と同じ`(-29.855648, -24.334795, -222.288086)`・回転`(0,0,0)`へ戻った。Z欄の確定でもX/Y（3桁で表せない値）は丸められずに残った。破れ0件・赤いエラー0件、`editor-state`は`sceneDirty=False, selectionCount=0`。
74. **候補(B)をUB-022として登録（撮影・実測・コード）**: E3の撮影では「⚠ ピン留め中」だったが、同時刻の`omniPivotPinned=0`・Unity pivot `z=9.99999996E+11`。注記の判定は`!IsPositionRepresentable`だけで、`PivotPinned`のdocは標準描画（非仮想ビューポート）に「ピン留めという概念自体が存在しない」と明記。`IsPositionRepresentable`は同じOverlayのfloat警告（1152行）にも使われており、そちらの判定は正しい。この注記を固定するテストは無い。
75. **UB-022を修正→Verified（単体テスト・実機・回帰ゲート）**: 注記を実際のピン留め状態（`PivotPinned`）で決める形にし、`OmniSceneOverlayTests` 4/4（修正前の形では`BuildCoordinateContent`が失敗、復元後4/4）。実機では標準描画で位置Z=`1e12`にしても「⚠ ピン留め中」が出ず、float警告だけが出た。同じ操作でX/Yは全精度のまま（UB-021の実機確認3回目）。Zを`-223.288086`へ戻して探索前の視点に復帰、回帰ゲート130/130。
76. **探索E4でUB-023を発見（実入力・ログ・コード）**: 位置X欄に`abc`を確定すると、Consoleに「[Omni] TryMoveCamera failed. target=(0, 0, 0)」、Overlayには警告が残らず、欄は元の値へ戻った（視点は不変）。`onPositionChanged`（963〜983行）は失敗時に警告を書いた後`delayCall += Refresh`を登録し、`Refresh`（941行）が`precisionLabel`を`BuildPrecisionWarning`で上書きする。Editor.logが大きく増えていたのは、UB-022の実機確認で1e12にいた間の「Screen position out of view frustum」152件（スタックトレース付き）とマテリアルの取り込みで、新しい異常ではない。
77. **UB-023を修正（単体テスト・一部実機）、利用者の操作再開で実機確認を中断**: 修正と修正前Fail／修正後Passは計測済み（詳細はUB-023）。実機ではまずFocusIn版で「Enter確定後に警告が消える」が残り、推測で直さず一時計測ログ（`[UB023-DIAG]`、計測後に退避ファイルから復元して除去、リロード後の出力0件を確認）で、Enter確定後に欄へのFocusInが再発して入力エラーを消していることを観測し、`InputEvent`で消す形へ変更した。欄の外をクリックして確定した場合は警告が残ることを撮影で確認。`InputEvent`版のEnter経路を実機で確かめようとしたところ、07:37に自分の入力ではない操作（RMB回転基準が「視点」へ変わり、視点も移動）があり、利用者がUnityを操作中と判断してSendInputを止めた。計測ログによるEditor.logの増加（`Refresh keeps error` 238件）は計測の副作用。探索で動かした視点は利用者の操作で上書きされたため、戻していない。位置X欄には自分のダブルクリックでフォーカスが残っている。
78. **UB-023のEnter確定経路を実機で確認／確認中にツール設定が変わった可能性（未確定）**: 利用者の無操作132秒を待ち、`abc`→Enterで警告が2秒後も残ることを確認（FocusIn版では消えていた）。続けて「編集で消える」ことを見るため`x`を1文字送ったが、欄に入った形跡が無く警告も残った。直後にツールバーのハンドル回転が「ローカル」（07:19の撮影）から「グリッド」に変わっているのに気づいた。Unity標準では`x`がハンドル回転の切替ショートカットなので、欄が文字入力を受けていなかった`x`が切替として処理された可能性があるが、07:37以降に利用者もUnityを操作しているため断定できない。推測で戻さず、キー入力を止めて利用者へ報告する。**QAの教訓**: Enterで確定した後の欄は青枠でも文字入力を受けていないことがある。文字キーを送る前に、欄をダブルクリックし直して編集状態を撮影で確かめる（文字キーはScene Viewのショートカットになり得る）。
79. **入力を使わない確認**: Unity同梱XMLで`PivotRotation`の選択肢は`Custom`／`Global`／`Grid`／`Local`の4つ。切替の順序は記載が無く、ハンドル回転が「ローカル→グリッド」になったのが自分の`x`か利用者の操作かは未確定のまま（レジストリにも該当する保存値は見つからなかった）。回帰ゲート`run-interaction-stage-tests` **44/44 PASS**（UB-021〜UB-023の修正後）。
80. **全EditModeテスト（マイルストーン）: 1433件中1407 PASS／24 FAIL／2 Skip。本日の変更に由来する失敗は0件（ログ・git・A/B）**: フィルターなし`run-editmode-tests`（07:45〜07:52、383秒。自動化スクリプトは既定の180秒で待ちをやめたが、Unity側は最後まで実行し、元のシーン`EarthToMoonStandardComparison`・`sceneDirty=False`へ戻った）。本日追加・更新したテストは全PASS。失敗24件のうち8件は本日変更したシンボルを参照せず、`OmniEditorPolicyTests`の2件は並行セッションの未追跡`OmniRadialGeneratedContractMigrator.cs`（Testingメニュー）とコミット済み`OmniEditorSettings.cs`（`FormerlySerializedAs`）が原因。残る16件（`LogDepthSceneViewTests` 7、`OmniSmallScaleNavigationTests` 9）は、UB-020で変えた`WarpCameraSelection.cs`をHEAD版へ一時的に戻しても同じテストが失敗し、修正版での単独実行とも失敗の顔ぶれが一致（`OmniSmallScaleNavigationTests`は単独で22件＝実行順に依存、`LogDepthSceneViewTests`は外部入力の応答待ちで揺れる）。これらは既存の失敗・並行セッション由来としてBug Huntの修正対象外。結果は`full-editmode-0752.xml`・`full-editmode-0752-failures.txt`に保存。
81. **UB-023と同じ原因の角度欄も修正（単体テスト、入力なし）**: `coordinateInputError`で位置・角度の入力エラーを共有し、角度欄の失敗でも警告が残る形にした。修正前Failは一時コードを使わず、テストだけを先に更新して直す前の製品コードで実行（4 PASS / 1 FAIL: `Refresh`が`coordinateInputError`を使っていない）→製品コードを直して5/5 PASS。単体ビルド0エラー、Unityコンパイルで`error CS`なし・変更ファイルの警告0件。 回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。
82. **同じ形の箇所は他に見つからない／文書の状態は整合（コード検索・文書照合）**: `Assets/Omni/Core/Editor`のテスト以外で、`.text =`の直後に「⚠」の警告文を書く箇所を走査して0件（位置・角度欄は`ResolvePrecisionLabel`経由に直したため該当しない。検索の形の範囲での結論）。Bug一覧と詳細の状態はUB-001〜UB-023の23件で不一致0件。
83. **利用者の回答と再開時の状態（撮影・コード・シーンファイル）**: 回答はハンドル回転を「ローカル」へ戻す／キー入力を許可／UB-008でRadialCameraの一時選択を許可／UB-007でシーン切替を許可。再開後、キー・クリックを一度も送る前の撮影（`r1-handle.png`、08:17）でハンドル回転は既に「ローカル」だったため、戻す操作は不要だった（「グリッド」への変化の原因は引き続き未確定）。Radialの仮想ビューポートは`OmniViewState.IsRadialSceneViewActive`（Overlay表示かつ有効なRadialCameraを選択）で決まり、`RadialCamera.cs`のGUIDを含むシーンファイルに`EarthToMoonStandardComparison.unity`と`LogicalTransform.unity`は無い（`Galaxy.unity`・`LogicalOriginalTransform.unity`・`RadialTransformVerification.unity`などにはある）。このためUB-008は今のシーンでは試せず、順序を「UB-023→シーン切替→UB-007→UB-008」に変えた。09-11のUB-008発生時（LogicalTransform）に仮想ビューポートが有効だった理由は記録が無く未確認。
84. **UB-023の「編集で警告が消える」が効かない欠陥を実機で発見（実入力・コード）**: 利用者の無操作120秒を確認し、位置X欄を編集状態にしてから`abc`→Enterで警告が残ることを再現した後、欄をダブルクリックし直して編集状態を撮影で確かめ、Ctrl+A→`a`を送った。欄は「a」になったが警告は約35秒後も残った（`u23d-edit.png`／`u23d-edit-wait.png`）。`RefreshCoordinator`（`OmniSceneOverlay.cs` 129〜290行）は座標の`Refresh`を、カメラ座標が変わったRepaintでしか呼ばない。`InputEvent`の処理は入力エラーを消すだけで警告行を書き直さないため、視点が止まっている間は画面に残る。Editor.logに新しい行は0件（視点も不変）。途中の1回はダブルクリックが「Logical:」ラベルに当たったが、警告行の2行分だけ欄が下がっていたためで、製品の不具合ではない。
85. **UB-023の追加修正（単体テスト・ゲート、実機は未確認）**: `ClearCoordinateInputError()`を追加し、位置・角度欄の`InputEvent`から呼ぶ形にした。テストだけ先に更新して修正前の製品コードで4 PASS / 1 FAIL（`BuildCoordinateContent`、82行）→修正後5/5 PASS。Unityコンパイルは修正前・修正後とも`error CS`なし、変更ファイルの警告0件。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。ゲート後も`sceneDirty=False`・`selectionCount=0`。直後に利用者の入力（最終入力から16ms）を観測したため、実機確認は無操作60秒を待ってから行う。
86. **並行セッションによるOverlayの変更と、変更後のテスト（git・コード・結果XML）**: 10:39〜10:41に自分以外の変更が`OmniSceneOverlay.cs`（角度欄を`FloatField`→`DoubleField`、`onRotationChanged`は`ChangeEvent<double>`で`TryResolveEditedRotation`を使い、`1e39`などは回転を作る前に拒否してConsoleに出さない。コメントでUB-024と表記）と`OmniSceneOverlayTests.cs`（`RotationInput_ValidatesOriginalRangeBeforeCreatingQuaternion`と`TryResolveEditedRotation_*`2件を追加）に入った。**本ログの成果ではない**。自分の`ClearCoordinateInputError`（定義と位置・角度欄の`InputEvent`2か所）は残っている。最新のコンパイルは`Tundra build success`で`error CS`0件。11:32の実行は他の要求が実行中のため開始されず（中断はしなかった）、11:33の再実行で`OmniSceneOverlayTests` **8/8 PASS**。応答に「TestResults.xmlから復元」とあったため、結果XMLの開始時刻`02:33:31Z`（JST 11:33:31、依頼の直後）とテスト名8件を確かめ、他の実行結果の読み直しでないことを確認した。
87. **本ログの削除と再構成（git・ファイル履歴）**: 09:22のコミット`d435ef04`（「docs: 現行ドキュメントを統合・圧縮」）で本ファイルが削除され、未解決の5件だけが`DevelopmentDocs/CurrentWork.md`へ要約された。利用者によると誤って削除したもので、09:40にコミットから復元された。ただし復元された内容はコミット`19e600c0`（09-13、UB-016まで）と同じblob `76907c2e…`で、09-15の追記は含まれず、コミット・stash・VS Codeのローカル履歴にも無かった。14:2x、利用者の指示「覚えている限りの記録を入れておいて」を受け、Claude Codeのファイル履歴に残っていた08:06:58の版（`@v6`）へ、08:27のUB-023詳細の編集と08:28の一括更新（11か所、すべて1件ずつ一致）を当て直して書き戻した。09:40の版にだけあった8行は、すべて08:06の版で意図して更新した行（サマリー表4行、UB-016の状態行、追記した3行）で、内容の欠落は無いことを行ごとに照合した。09:40の版は`scratchpad/UserBugHunt.v7-restored-0940.md`へ退避した。08:28より後（本項〜検証結果88）は、計測ログ`measurements-20260915.txt`から書き起こした。
88. **並行セッションのQA実行と、本ログの実機操作の停止（qa/handoff.md）**: 並行セッションは実行枠`QA-20260915-1001`（10:01〜13:57、`TIMEBOX_ENDED`）で同じ本体Unity（PID 49604、`EarthToMoonStandardComparison`）を使い、UB-023を「実OS入力で再編集／正常入力で警告が即時消去」としてVERIFIED、UB-024〜UB-036もVERIFIEDと記録している（`qa/state.json`にも`ClearCoordinateInputError`の記載あり）。UB-017〜UB-022は`qa/`に記載が無い。11:3xにこれを知った時点で、自分の実機入力・シーン切替・テスト実行が相手の計測を汚す恐れがあるため、利用者の許可を得ていたUB-023の修正後の実機確認・UB-007のシーン切替・UB-008のRadialCamera選択はいずれも行わず止めた。利用者の回答後の実入力は、UB-023の確認（08:18〜08:21）までで、シーン・選択・ハンドル回転は変えていない（`sceneDirty=False`、`selectionCount=0`）。
89. **UB-043の修正と確認（単体テスト・ゲート・実機）**: `FrameSelection`の標準描画だけ、上限を超えたときpivotを対象の中心に保つ形にした（詳細はUB-043）。修正前23/1（中心からのずれ2001.28m）→修正後25/25、周辺テスト・ゲートは全PASS。実機は16:44に利用者の無操作（idleMs=929859）を確かめ、ゲートで折りたたまれたHierarchyを実OSクリックで展開してから、「5000m」→「5m」→「5000m」をダブルクリック。2回の5000mはどちらもpivot=(0,0,5000)・cameraDistance=2500で同一、`pivotMinusOmniBasis=0`、警告・例外0件。
90. **状態バーの警告の出所とUB-045の発見（Editor.log・git）**: UB-043の撮影の状態バーに`[Omni] Viewport rebuild: |delta|=3.02593E+06 … 拒否（上限超過のため未適用）`が出ていた。Editor.logでは基準9947170以降875行目で、計測開始の基準10021943より前、TestRunnerの`IPrebuildSetup`と結果XML保存の間＝16:43のテスト実行中の出力。内容は`useVirtualViewport=True`・`lastUnityPivot=(0,0,0)`・`currentPivot=(2809532,-1008643,495396)`で、暴走差分を与えるテストが意図して起こす棄却（棄却は設定に関わらず`LogWarning`）。実操作由来ではない。ただしこの警告の原文`Pivot distance from origin`とja.poのmsgid`LogicalPivot distance from origin`が一致せず、訳されずに出ていたためUB-045として記録した（原文は`a49f0afd`、09-09で変わった）。作業ツリーのja.poには未コミットの差分（6行）があるが、このmsgidには触れていない。
91. **UB-045／UB-046の修正と確認（テスト・ゲート・実出力）**: 原文とja.poのずれを検出するテストと、今は訳されていない110件の許可リストを先に追加し、修正前10/1（検出13件）→修正後11/11。ja.poの10項目のmsgidと訳、`Transform.cs`の3文言を直した。回帰は全PASS。実出力の警告で「原点からのPivot距離」と訳されて出ることを確認。並行セッションのja.poの差分3か所は残っている。
92. **旧名が残るコメント（コード）**: `OmniSceneViewVerification.cs` 1051行のXMLコメントに旧名`TryMoveLogicalCamera`が残る。並行セッションが変更中のファイルなので触っていない。
93. **同じ対象でFを続けて押したときの切替（実機、UB-043の修正後）**: 5000mを選択しScene ViewでFを3回（17:07〜17:08）。1回目は全体表示のまま（cameraDistance=2500、書き込み経路None→Native）、2回目は近距離（1905.26m＝半径1000mの外側約905m、size=879.75）、3回目は全体表示へ戻る。3回ともpivotは球の中心(0,0,5000)で正本と一致、警告・例外0件。近距離の撮影`ftoggle-2.png`で球が画面中央に大きく写り、Near Clipで欠けていない。`DevelopmentDocs/SceneViewNavigation.md` 18行の「近距離・全体表示の切替」どおりで、不具合ではない。**注意（QA）**: 直前の17:05の1回目は、17:03の回帰ゲートが選択を解除していたため「選択なしのF」になり視点が動かなかった（`editor-state`で`selectionCount=0`を確認）。ゲートの後はHierarchyの展開と選択をやり直してから実機操作する。
94. **標準描画でホイールで上限を超えて離れる（実機）とUB-047の発見**: 全体表示（cameraDistance=2500）からDelta=-120を1ノッチ×3・8ノッチ（17:09〜17:10）。sizeとcameraDistanceは上限のまま、pivotが視線の後ろ向き（(-0.811,0.014,0.584)＝回転から求めた向きと一致）へ1ノッチ約128m→149m→174mと動き、Eyeが遠ざかる。正本と毎回一致、警告・例外0件、撮影`wheelout-after.png`で球は中央のまま小さくなる＝ズームアウトとして正常。ただし同じ撮影でOverlayに「⚠ この位置はfloatで表現できません（実座標圏（視点）の外）」が出た（Unity:(-4.79e3, 8.26e1, 8.45e3)＝原点から約9713m）。UB-047として記録した。
95. **標準描画・上限で離れた姿勢でのAlt+左ドラッグ（Orbit）とUB-048の発見（実機）**: 利用者の無操作60秒を確かめてから（17:30:14）、(600,900)→(800,900)→(600,900)。右へのドラッグでpivotは不変のまま回転(0.80,125.71,1.36)→(352.51,146.49,12.08)、戻すと回転は開始値へ戻りpivotの差は約0.0005m以下。正本と毎回一致、Omniの警告・例外0件、撮影`altorbit-right.png`で回転後の視点が正しく描かれ、約11kmでfloat警告は正しく出る＝Orbitそのものは正常。ただし2枚の撮影（離して約3秒後）ともOverlayが「Navigator: Orbit: logical pivot (dragging)」のままで、UB-048として記録した。
96. **標準描画での中ボタンドラッグ（Pan）（実機・コード）**: 利用者の無操作60秒を確かめてから（17:42:34）、(600,900)→(800,900)→(600,900)。右へ200pxでpivotが約470.6m、視点の右向きの逆（世界をつかんで引く向き）へ動き、回転は不変、戻すと約0.0003m以内で開始値へ戻る。正本と毎回一致、Omniの警告・例外0件、撮影`mmbpan-forward.png`・`mmbpan-back.png`で球が横へ動いて戻る＝Panは正常。Navigator行は直前のOrbitの「(completed)」のままだったが、`ResolvePanPolicy`（382〜404行）は標準描画（Radial・対数正投影・自己中心のいずれでもない）で`UnityNative`を返し、中ボタンのPanはUnity標準のスクリーンXY Panへ委譲される設計（367〜376行）。Navigator行は「Omniが処理した直近の操作」の診断なので、委譲したPanで変わらないのは設計どおりで、Bugとしない。
97. **標準描画で球へホイールで近づく（実機）とUB-049の発見**: 利用者の無操作を確かめてから、カーソルを球の上(890,640)に置きDelta=+120を5ノッチ×12回（17:46〜17:48）。size・cameraDistanceは上限のまま、pivotとEyeが視線方向へ動き、表面までの距離は6153→3244→1896→1271→982→848→786m、続く30ノッチでは5ノッチごとの移動が28.8→13.3→6.2→2.9→1.3→0.6mと半減し、中心から約1733m（表面の約733m手前）へ収束した。正本と毎回一致、警告・例外0件、撮影`wheelin-end.png`・`wheelin2-end.png`で欠けなし。1733≈1000×√3で、コード（`TryResolveRendererEnvelope`）が対象を境界ボックスの外接球として扱うことと一致。UB-049として記録した。
98. **UB-049の修正（テスト・実機、18:00〜18:20）**: 利用者の判断「当たった面まで」に沿って、カーソル下の対象へのホイール接近を、当たった面の点を中心・Near余白×2を直径とする小球へ向ける形にした。途中で(1)面が近すぎてNear Clipで表面が消える、(2)余白内から離れる最初のホイールが失敗して警告が出る、の2つを実機で見つけ、テストで再現してから直した（詳細はUB-049）。回帰は全PASS。
99. **UB-049の小球の修正後の実機（18:21）**: 余白内から離れても警告が出ず、近づき切っても表面が欠けないことを確認し、UB-049をVerifiedとした（標準描画）。

### 未検証項目（理由と次の手順）

1. ~~UB-016（軸ラベル）の`a87a568a`後の実行時動作~~ → **解決**（検証結果60: `labelRects=1`と撮影の「0」ラベル。0以外の目盛りラベルも検証結果67で確認）。以下は当時の記録: **UB-016（軸ラベル）の`a87a568a`後の実行時動作**: テストは通り（検証結果12）、グリッド本体の描画とUB-015の再提出も確認済み（検証結果14）。ただし今の視点では`labelRects=0`（09-12のEarthToMoon姿勢では12）で、ラベルが「今の視点では画面に無いだけ」か「生成されなくなった」か区別できない。次: ラベルが画面に入るはずの視点（原点付近の軸が見える姿勢）で`grid-submission-state`の`labelRects>0`と`fixedCacheHit=0`、撮影でラベル表示を確認する。 （09-15追記: 生成経路はコード上残存＝検証結果15。「画面に入っていないだけ」は推論なので、実画面での確認は残す）
2. ~~`f303c50b`で既知の失敗2件が解消したか~~ → **解決**（検証結果12、60/60 PASS）。
3. ~~自動化コマンド`sceneview-animation-state`のコンパイルと出力~~ → **解決**（検証結果11）。
4. **UB-008: 位置の目標値`(-9.26,63.28,37.69)`を書いた経路と、target≠valueが再起動をまたいで残る理由**。未確認のUnity内部の挙動（非アニメーション時の`value`読み出しが`m_Value`と`m_Target`のどちらを返すか、`pivot`のsetterがtargetも揃えるか）は推測で決めない。次: `sceneview-animation-state`で、Play終了直後→F→ホイール接近→Hierarchyダブルクリック→軸ギズモの各操作の後に値を読み、どの操作でtarget≠valueが生じ／解消するかを特定する。 （09-15追記: アニメーション付き`LookAt`の2か所は目標が原点になるので直接の書き手ではない＝検証結果61。操作実験はRadial有効（RadialCameraを選択）の状態で行う必要があり、利用者のScene View設定を変えるため**利用者の確認待ち**）
5. **UB-008の起動時ケースの利用者への影響**: 確認できているのは起動直後のConsole警告1件と、論理ピボットが保たれていること（検証結果6）まで。その後の最初の入力（F・ダブルクリック等）が効かなくなるか（UB-008の元の症状）は未確認。
6. **起動時のシーン読込順（`EarthToMoon`の直後に`LogDepthVerification`）が食い違いに関わる**という見立ては仮説のまま。
7. ~~今の視点でScene Viewにグリッド線が見えない~~ → **解決（不具合ではない）**: 格子線は描かれており、原点の水平面が見えないのは既定（原点固定）とカメラ姿勢で説明がつく（検証結果51）。以下は当時の記録: 撮影では境界キューブの面と辺だけで格子線が見えない一方、診断は`gridLines=222, visibleDrawn=1`。仮説: カメラが`y≈-24.5`で水平面(Y=0)の下から下向きに見ているため、XZ格子が視野に入っていない（表示中の面は境界キューブの下面・側面）。次: 水平面が視野に入る視点で格子線が描かれることを撮影で確認し、見えなければUB-015／UB-016系の回帰として調べる。
8. ~~検証結果18・19の視点変化の原因~~ → **解決**（検証結果20: 手動操作）。**利用者がEditorを操作している間は、SendInputを使う実験（未検証項目1・4）を控える**（入力の衝突と計測の汚染を避けるため）。 02:16時点でも利用者のカーソル移動を観測（検証結果23）したため、SendInputの実験は引き続き控えている。 02:56:58にも利用者の入力を観測（3秒でカーソルが(1902,906)→(2981,807)、最終入力からの経過0ms）したため、UB-016の視点移動・UB-008の操作実験は見送り、入力を使わない確認だけ進めている。
9. ~~UB-017の実機確認~~ → **解決**（検証結果65で実機A/B、Verified）。以下は当時の記録: **UB-017の実機確認（前提状態の再現待ち）**: 修正・コンパイル・回帰テスト（修正前Fail／修正後Pass）は完了（検証結果28・30・31）。実機では1回目が不成立（検証結果34）で、誤警告は自己中心Radial（仮想ビューポート有効）の状態で起きていた（検証結果35）。次: 自己中心Radialの状態でドメインリロード→ルーターを通らないドラッグ→警告が出ないことを確認する。現在のScene ViewはRadialCamera未選択で標準表示（検証結果41）。自己中心で再現するにはRadialCameraを選択する必要があり、これは利用者のScene View設定（Scene Viewごとに保存）を変える操作なので、確認なしには行わない。また誤警告時の文脈ラベル「自己中心」が新しい判定とずれている可能性（検証結果41）も併せて確認する。 （09-15追記: 元の誤警告は標準表示で起きていた＝検証結果43。標準表示のままでも、物理ピボットを直接書くドラッグ（RMB見回し等）なら再現できる可能性がある。ただしSendInputの右ボタンには既知の誤変換リスクがあるため、手段を検討してから行う） （09-15追記2: 標準表示のままでも試せると判断し、ドメインリロードを要求したがUnityが背面のため保留中＝検証結果63。次: 利用者の無操作が続くときに、リロード完了→`sceneview-animation-state`で経路None→Scene View上でAlt+左ドラッグ（ルーター経由のOrbit）→経路の変化とEditor.logの破れを確認）
10. ~~`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`の失敗がUB-017の変更によるものか~~ → **無関係と確定**（検証結果38）。
11. ~~`FocusSelection_UsesChildBoundsAndRootChildSelectionKeepsFrame`の失敗は古いテストか製品の回帰か~~ → **解決**: テストが`2a7bf5dc`の設計変更に追随していなかっただけで、補助処理を新設計の形へ揃えて22/22 PASS（検証結果45）。回帰ゲート`run-galaxy-interaction-regression-tests`も130/130 PASS（検証結果46）。
12. ~~UB-018の実機表示~~ → **解決**（検証結果53）。以下は当時の記録:  修正・コンパイル・修正前Fail／修正後Pass・回帰ゲートは完了（検証結果47〜49）。未確認なのは、実際に不変条件の破れが出たときにConsoleの文脈が「標準描画（ワープなし）」になること。破れを意図的に起こす安全な手段が無いので、次に自然に破れが出たとき（またはUB-017の実機確認時）に併せて確認する。
13. 09-12からの持ち越し: Omni Manager「放射を適用」と標準⇄対数切替（マテリアルを書き換えるため**ユーザー承認待ち**）、EarthToMoonデモ50〜55秒のガタつき（他AIの修正待ち）、UB-009／UB-010／UB-012（仕様・設計判断待ち）、UB-007（再現待ち）。
14. ~~UB-019の制御下での再現と修正~~ → **解決**（検証結果55〜57でVerified）。以下は当時の記録:  ログ・計算・コードで原因を特定したが、利用者が操作中のため、自分でOverlayの角度欄に入力して再現する実験は未実施。次: UB-014と同じ形（各入力の成功時に`NotifyCameraDiscontinuity`）で修正→回帰テスト→利用者の操作が止んだら角度欄の入力で破れが出ないことを実機で確認。
15. **UB-023の修正後の実機確認（編集で警告がすぐ消える）と角度欄の警告**: 本ログでは未実施。並行セッションが`qa/handoff.md`でVERIFIEDと記録している（検証結果88）。本ログで採用するには、証跡`TestResults/UserBugHunt/20260915/ub023-*.png`・`ub024-*.png`が`ClearCoordinateInputError`入りの版で撮られたことを確かめる。
16. **UB-007（シーン切替後の初回選択）とUB-008（RadialCamera選択での操作実験）**: 利用者の許可は得たが、並行セッションのQA実行と重なったため未実施（検証結果88）。UB-008を試せるのはRadialCameraを含むシーンだけで、`EarthToMoonStandardComparison`とLogicalTransformには無い（検証結果83）。`EarthToMoonStandardComparison`は自動化で開き直せないので、実施後は手動で戻す必要がある。
17. **UB-044段2（暴走差分を棄却したとき標準描画でも物理pivotを正本へ戻す）の実機確認**: 単体テスト`RunawayDelta_StandardViewport_RejectedAndPhysicalPivotReturnsToCanonical`だけ。実操作で暴走差分を安全に起こす手段が無いので、自然に出たときに`sceneview-animation-state`の`pivotMinusOmniBasis`で確かめる。
18. ~~UB-043のScene ViewのFキーでの実機確認~~ → **解決**（16:54の実機でpivot=(0,0,5000)、ダブルクリックと同一。UB-043の「残る影響」を参照）。
19. ~~UB-045の範囲~~ → **解決**（照合でずれ13件・未翻訳110件を特定、ずれは修正、検出テストを追加＝検証結果91）。
20. **UB-046の実画面での表示**: 親にLogical Transformが無いオブジェクトへLogical Transformを追加したときの確認ダイアログ、Transformを別経路で書き換えたときの警告など。シーンを変える操作なので未実施。使い捨てのシーンで行い、終わったら破棄する。
23. **UB-049: 自己中心Radialでの実機**: 標準描画の実機は18:21に確認済み（離れても警告なし、近づき切っても表面が見える）。自己中心Radial（RadialCameraを選び「Scene Viewで探索」）では、画面のレイの向き＝論理空間の向きという前提と、Near（`RadialFixedCameraNearClip`、自動Nearで下がる）の余白が実機で成り立つかを確かめていない。RadialCameraを含むシーンと利用者のScene View設定の変更が要る。
22. ~~UB-047: 標準描画で10,000mの外へ出たときに警告が出ること（実機）~~ → **解決**（17:26、約10,093m・10,859mで警告が出た）。
21. **一度も訳されていない110件の訳**: 許可リスト`OmniL10nUntranslatedSourceLiterals.txt`。訳文を書く作業（文言の選択を含む）で、Bugの修正とは分けた。訳を足したら許可リストから消す。

### 保存された記録

- **本ログ** `DevelopmentDocs/UserBugHunt.md`: この節（2026-09-15作業記録）。09-12分はUB-014〜UB-016の各詳細、「QA基盤メモ」（テスト名監査・Omni Managerの撮影・グリッド描画経路）、「操作ログ」に記録済み。
- **根拠の抜粋** `TestResults/UserBugHunt/20260915/`（Editor.logは次回再起動でローテーションされ行番号が無効になり、`.dwlt`は起動のたびに上書きされるため保存した。**`TestResults/`は`.gitignore`対象なのでローカルのみ**で、コミットされない。主要な値は本節に転記済み）:
  - `editor-log-startup-rejection.txt`（`Logs/Editor.log` 500〜560行: シーン読込→レイアウト読込・保存→548行目の起動時拒否）
  - `editor-prev-log-startup-rejection.txt`（`Logs/Editor-prev.log` 2695〜2740行: 前回起動時の逆向きの拒否）
  - `layout-sceneview-animated-values.txt`（`UserSettings/Layouts/default-6000.dwlt` 1385〜1470行: Scene Viewの`m_Target`／`m_Value`）
  - `editor-log-rejection-invariant-timeline.txt`（拒否27件・不変条件の破れ45件と、各直前のテスト／シーン／リロードの目印。72件）
  - `measurements-20260915.txt`（Play停止後に実行した自動化コマンドの生出力を実行順に追記: `sceneview-animation-state`、テスト結果、`grid-submission-state`、`editor-state`。UB-018の修正前Fail／修正後Pass、グリッド確認、CS0618の内訳も追記。利用者の指示で説明はすべて日本語、コマンドの生出力はそのまま）
  - `ub017-std-before-0634.png`（再起動後のUnityの全体、実験前）、`ub017-std-after-rmb.png`（修正後のRMB見回しの後）、`ub017-ab-after-rmb.png`（修正前の形でのRMB見回しの後、ステータスバーに警告）
  - `ub016-origin-label-crop.png`（`ub019-before-0309.png`の860,500〜1000,590を4倍: 軸線の交点の「0」ラベル）
  - `ub016-nonzero-label-crop.png`（UB-017実験時の撮影2枚から、Z軸端点付近の「1000」「4000」「5000」ラベルを6倍に拡大）
  - `ub020-after-statusbar.png`／`ub020-statusbar-crop.png`（UB-020修正後のウィンドウ全体と、ステータスバーの切り抜き：警告なし）
  - `full-editmode-0752.xml`／`full-editmode-0752-failures.txt`（全EditModeテストの結果XMLと、失敗24件のメッセージ一覧）
  - `e1-after-wheel.png`／`e2-after-f.png`（探索E1・E2後）、`e3-*.png`（位置Zへ1e12を入力する手順と結果：ピン留め表示・赤いエラー）、`e3r-*.png`（Zを戻す手順）、`u21-*.png`（UB-021の実機確認：X・Y欄の入力）、`u22-*.png`／`u22r-*.png`（UB-022の実機確認：位置Z=1e12で注記なし、Zを戻す手順）、`e4-*.png`（探索E4: 位置Xに`abc`）、`u23-*.png`（UB-023修正後の実機：Enter確定・欄外クリック確定）、`diag-*.png`（一時計測ログ中の撮影、`diag-blur.png`で警告が残る）、`u23b-xdclick.png`（利用者の操作再開に気づいた撮影）、`r1-full.png`／`r1-handle.png`（再開時のウィンドウ全体とハンドル回転「ローカル」）、`u23d-*.png`（UB-023の「編集で警告が消える」の実機確認: Enter後に警告が残る、フォーカスだけでは消えない、`a`を入力しても消えない、ラベルに当たったダブルクリック）
  - `ub019-before-0309.png`（UB-019実機確認前のウィンドウ全体）、`ub019-dclick.png`／`ub019-key3.png`／`ub019-ctrla.png`／`ub019-typed330.png`／`ub019-after330.png`（修正後の入力手順）、`ub019-ab-dclick.png`／`ub019-ab-typed338.png`（修正前の形でのA/B）、`ub019-restore-dclick.png`／`ub019-restore-typed322.png`（視点を戻す手順）。いずれもOverlay座標欄の切り抜き（ウィンドウ座標1108,380〜1436,520）
  - `u43fix-after-dclick-5000m-1.png`／`u43fix-after-dclick-5m.png`／`u43fix-after-dclick-5000m-2.png`（UB-043修正後の実機: 5000m→5m→5000mのダブルクリック後のウィンドウ全体。1枚目の状態バーの警告は16:43のテスト実行由来＝検証結果90）。Hierarchyの展開前後の撮影`u43-hier-*.png`と計測スクリプト`measure-ub043.ps1`・修正スクリプト`fix_ub043.py`はscratchpad
  - `grid-view-0254.png`（02:54のUnityウィンドウ全体の撮影: Overlayが標準表示、格子線、ステータスバーのCS0618警告）、`grid-right-crop.png`（その右側1050,520〜1550,900を2倍に拡大: 面を横切る格子線）
- **コード（本日追加、未コミット）**: `Assets/Omni/Core/Editor/Diagnostics/OmniSceneViewVerification.cs`（`DescribeSceneViewAnimationState`と補助メソッド）、`Assets/_Project/Editor/OmniOpenEditorAutomation.cs`（`sceneview-animation-state`）、`Tools/Invoke-OmniOpenEditorCommand.ps1`（許可リスト）。製品挙動は変えない読み取り専用のQAコード。 追加（UB-017）: `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`（`PivotWritePath.Unrepresentable`）、`Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`（`None`直前値のSkip、座標一致の明示case）、`Assets/Omni/Core/Editor/Manager/Tests/OmniInvariantMonitorTests.cs`（2ケース）。追加（古いテストの修正）: `Assets/Omni/Core/Editor/Manager/Tests/OmniApproachDriverTests.cs`（`EnsureRadialViewportSupport`を新設計の用意方法へ）。追加（UB-018）: `Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`（`ResolveWarpCentreLabel`）、`Assets/Omni/Core/Editor/Manager/Tests/OmniInvariantMonitorTests.cs`（`ResolveWarpCentreLabel`テスト）。追加（UB-019）: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（位置・角度欄の成功時に`NotifyLogicalPoseFieldApplied`）、`Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`（`NotifyCameraDiscontinuity`の説明コメント）、新規`Assets/Omni/Core/Editor/Manager/Tests/OmniSceneOverlayTests.cs`（`.meta`はUnityが生成）、`Assets/Omni/Core/Editor/Manager/Tests/OmniTestContractResolver.cs`（`SceneOverlaySource`）。追加（UB-020）: `Assets/Omni/Core/Editor/SceneViewRadial/Logical/WarpCameraSelection.cs`（非推奨でない`FindObjectsByType`）、`Assets/Omni/Core/Editor/Manager/Performance/OmniPerformancePlayerBuilder.cs`（`NamedBuildTarget`）。追加（UB-021）: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（`TryResolveEditedPosition`、旧`TryCreatePosition`削除）、`Assets/Omni/Core/Editor/Manager/Tests/OmniSceneOverlayTests.cs`（`TryResolveEditedPosition`テスト、切り出し目印の更新）。QA基盤: `Tools/Invoke-OmniUserQaInput.ps1`（名前付きキー`minus`／`period`）。追加（UB-022）: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（`ResolvePinnedNote`、実際のピン留め状態で注記）、`Assets/Omni/Core/Editor/Manager/Tests/OmniSceneOverlayTests.cs`（`ResolvePinnedNote`テスト、UB-022スコープ）。追加（UB-023）: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（`coordinateInputError`（旧`positionInputError`）、`ResolvePrecisionLabel`、解析失敗と移動失敗の分離、`InputEvent`で消去）、`Assets/Omni/Core/Editor/Manager/Tests/OmniSceneOverlayTests.cs`（`ResolvePrecisionLabel`テスト、UB-023スコープ）。追加（UB-023の続き）: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（`ClearCoordinateInputError`、位置・角度欄の`InputEvent`から呼ぶ）、`Assets/Omni/Core/Editor/Manager/Tests/OmniSceneOverlayTests.cs`（`ClearCoordinateInputError`のスコープ、`InputEvent`スコープの更新）。 追加（UB-043）: `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`（`TryResolveStandardFrameOutsideExcess`、`FrameSelection`の標準描画の超過分）、`Assets/Omni/Core/Editor/Manager/Tests/OmniApproachDriverTests.cs`（`FocusSelection_StandardViewportOverCeilingKeepsTargetCentre`、`TryResolveStandardFrameOutsideExcess`）。 追加（UB-045／UB-046）: `Assets/Omni/Core/Localization/ja.po`（10項目のmsgidと訳。同ファイルには並行セッションの未コミット差分3か所もある＝コミット時は分けて扱う）、`Assets/Omni/Core/Runtime/Logical/Transform.cs`（3文言）、`Assets/Omni/Core/Editor/Manager/Tests/OmniL10nTests.cs`（`Tr_SourceLiteralsHaveJapaneseCatalogEntries`と補助関数）、新規`Assets/Omni/Core/Editor/Manager/Tests/OmniL10nUntranslatedSourceLiterals.txt`（`.meta`はUnityが生成）。 追加（UB-047）: `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`（`IsPositionRepresentable`の標準描画の分岐とコメント）、`Assets/Omni/Core/Editor/Manager/Tests/Logical/SceneViewViewportControllerTests.cs`（`IsPositionRepresentable`）。 追加（UB-048）: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`（`SceneViewSnapshot`の診断文字列。同ファイルにはUB-004・UB-013・UB-019・UB-021〜UB-023と並行セッションの変更もある）、`Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs`（テスト補助2関数）、`Assets/Omni/Core/Editor/Manager/Tests/OmniNavigatorOverlayTests.cs`（`NaturalSceneGui_NavigationDiagnosticChangeRefreshesStatusOnce`）。 追加（UB-049）: `Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs`（`ResolveWheelApproachAnchor`・`ResolveWheelPointerDirection`・`PointerDirectionMatchesLogical`・`ResolveWheelNearClipClearance`・`RouterState.WheelApproachAnchor`。同ファイルにUB-048のテスト補助もある）、`Assets/Omni/Core/Editor/SceneViewNavigation/OmniApproachDriver.cs`（`TryResolvePointerSurfacePoint`）、`Assets/Omni/Core/Editor/Overlay/Logical/LinearReferenceMeshRenderer.cs`（2関数をinternal）、`Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`（定数をinternal。同ファイルにUB-043・UB-047等の変更もある）、`Assets/Omni/Core/Editor/Manager/Tests/OmniApproachDriverTests.cs`（`ResolveWheelApproachAnchor`）。
- **メモリ**（`C:/Users/kazuh/.claude/projects/g--Unity-6-5-Omni/memory/`）: `unity-sceneview-layout-animated-pose.md`（新規。検証結果7・8と未確定点を区別して記録）、索引`MEMORY.md`に1行追加。09-12分の`omni-grid-submission-diagnostic.md`・`omni-manager-window-offscreen.md`は既存。 09-15追加: `bughunt-logs-in-japanese.md`（利用者の指示「ログは日本語で出して」）を新規、`omni-bughunt-worktree.md`にOverlayの数値欄への入力手順（Ctrl+A）と、破れのログが種類ごとに初回1件だけ出る点を追記。 08:28: 同ファイルに「警告行で欄が約15px下がる」「.ps1は`-ExecutionPolicy Bypass`で呼ぶ」を追記。 14:23: 本ファイルの再構成に使ったもの＝Claude Codeのファイル履歴`~/.claude/file-history/385e5e3c-b923-4b46-9be5-681e8e62681c/e018820a272e1667@v6`（08:06:58）、scratchpadの`doc_update_ub023.py`・`reconstruct_dryrun.py`・`doc_update_after0828.py`、退避した09:40の版`UserBugHunt.v7-restored-0940.md`（SHA256 `A7A9D0E8…`）。scratchpadはセッション限りの一時領域。 17:23: `omni-bughunt-worktree.md`の「回帰ゲートで選択が外れる」の行に、F・フレーミングの実機確認はゲートの後に選び直し`selectionCount`で確かめる旨を追記（検証結果93の無効だった1回目から）。

## Bug一覧

| ID | Severity | 状態 | Scene | 機能 | 症状（要約） |
|---|---|---|---|---|---|
| UB-060 | Medium | Verified | Decal.unity／DecalOctaveDemo（Scene View 比較表示、対数表示） | `LinearReferenceMeshRenderer` の Decal 重ね描き、`OmniSceneViewSceneRecovery`、`HighDensitySelectionOutline` | 変形前の Decal が出たり出なかったりする。受け手の選択に `Renderer.bounds` を使っていたが、Radial はカメラごとに保守Boundsへ書き換えるため物理と食い違った |
| UB-059 | Medium | Verified | EditModeテスト（Decal Projector の素材が変換できない Scene） | `RadialRenderingSwitch`（対数切替） | 変換できない Decal 素材は診断表示のまま切替が続き、Decal だけ変換前・ほかは変換後の混在が起きた |
| UB-058 | Medium | Verified | EditModeテスト（Omni Manager） | `OmniMaterialShaderSwitchServiceTests`（Built-in粒子のURP更新と診断の台帳）、`OmniManagerSceneRefreshTests`（未対応Materialの診断件数）、試験用資産 `LegacyDiffuse.mat` | 2026-10-13 の実行でManager系のテスト5件が失敗した。原因は製品コードではなく、(a) 試験用の「変換できないMaterial」が組み込みLegacy DiffuseからURP Simple Litへ書き換わっていたこと（2件）、(b) 組み込みのParticle Materialを取る関数の取り違え（3件）。修正後 45/45 と 13/13 |
| UB-057 | Low | Verified | 全Scene（日本語設定） | Omni 設定 Overlay の説明文（`OmniSettingsOverlay.cs`）／日本語辞書 `ja.po` | 自由飛行の速度の説明文が、`ja.po` の見出し（msgid）と1文字（`.` と `,`）違うため訳が当たらず、日本語設定でも英語のまま表示される。`OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries` が失敗していた |
| UB-056 | Medium | Verified | InteractionStages S03_BoundaryComposition（段階受入、Unity経路） | `InteractionStageBoundaryGpu`（境界の面と辺の一致） | 「Unity boundary face 0 does not coincide with its edge within 1px: measured=2」。原因は製品のずれではなく、外部screen captureの画像に写る Omni Overlay と浮いたウィンドウが面を隠すこと。診断中だけ Overlay を折りたたむ修正で6面すべて max=1px |
| UB-055 | Medium | Verified | InteractionStages S03（段階受入） | `OmniSceneViewVerification` の境界検証の入口（現在は `RunBoundaryVerificationOnLoadedStage`。加算ロードは廃止） | 段階受入がS03を単独で開いた後に、境界検証が同じSceneを加算ロードして `SetActiveScene` を呼ぶと、既にactiveなSceneではfalseが返り「Could not activate additively loaded S03」で失敗した。復元側も同様に失敗した |
| UB-054 | Medium | Verified | InteractionStages S00_StandardPrimitive（段階受入） | `InteractionStageFocusGpu`（`ActiveCameraResolver.Resolve()`） | 段階受入のS00の外部入力GPU検証が「部品SceneにScene Viewの設定元となるRadialCameraが無い」で失敗する。起動・Scene切替・復元は成功している |
| UB-053 | Medium | Closed（Galaxy削除で解消） | 検証基盤（Galaxy Scene） | `open-galaxy-scene`、段階受入 `Invoke-OmniInteractionStageAcceptance.ps1`（S00〜S05） | `Assets/Omni/Development/Legacy/Galaxy/Galaxy.unity` がツリーに無く、`open-galaxy-scene` が「Galaxy Scene is missing」で止まる。段階受入は Galaxy から始める契約のため、S00〜S05 を実行できない |
| UB-052 | Medium | Verified | LogDepthVerification（比較表示、観察者） | Scene View 比較表示（客観）／画像テスト `BothNoneHidesLegacy…`・`RadialCameraSelectionIsSeparated…` の前提（論理 Eye） | 観察者の画像が背景だけになりテスト2件が失敗する。原因は None の抑止ではなく、テストが論理 Eye を置かず（LookAtDirect は動かさない）、契約どおり `E` が基準カメラから離れると Radial 側が視野外になること。論理 Eye の明示配置・復元と、中央の赤の確認で修正（製品コードは変更なし） |
| UB-051 | Medium | Verified | 自己中心Radialの透視（512m表面） | Scene Viewのホバー対象（`OmniSceneHover`）／中ボタンパン | 中ボタンのパンが終わった後、ホバー対象が空のままになる（待ちを最大1秒に延ばしても戻らない）。パン自体の位置合わせは1px以内で合格している |
| UB-050 | High | Verified | 全Scene（CosmicScale・CosmicHierarchyで観測） | Scene View 視点の画角同期（`SceneViewViewportController.SyncFieldOfView`）／Omni Overlayの透視・平行投影の欄 | 基準カメラへ視点を合わせると画角が3°以下になり、Unityが透視のまま平行投影で描く。Overlayが平行投影用の欄を出し、Scene Viewに天体が写らなくなる。合わせるたびに設定が小さくなって戻れない |
| UB-049 | Medium | Verified | LogicalTransform（標準描画、RadialCamera未選択）。Rendererを持つ対象すべて | ホイールの接近（`OmniApproachDriver.ResolveAnchoredApproachEye`）／対象の直径（`TryResolveRendererEnvelope`） | 半径1000mの球にカーソルを合わせてホイールで近づくと、実際の表面の約730m手前（半径の約27%）で接近が止まり、それ以上近づけない。対象の大きさを境界ボックスの8頂点を包む球（球なら√3倍）で扱っているため |
| UB-048 | Low | Verified | LogicalTransform（標準描画、RadialCamera未選択）。全Scene共通の表示 | Omni Overlayの「Navigator:」行（`BuildNavigationStatus`）／`OmniSceneNavigationGestureRouter`の診断 | Alt+左ドラッグ（Orbit）を終えてマウスを離しても、Overlayが「Navigator: Orbit: logical pivot (dragging)」のまま残り、操作が続いているように見える（視点を動かすまで更新されない） |
| UB-047 | Low | Verified | LogicalTransform（標準描画、RadialCamera未選択） | Omni Overlayの状態欄（`BuildPrecisionWarning`／`IsPositionRepresentable`） | 標準描画で原点から約9.7km（実座標圏（視点）10,000mの内側）にいるのに「⚠ この位置はfloatで表現できません（実座標圏（視点）の外）」と警告される。判定が「pivotまでの距離＋カメラ距離」という仮想ビューポートのピン留め条件で、標準描画の実際（ピン留めしない、カメラも10,000m内）と合わない |
| UB-046 | Low | Fixed(Unverified) | 全Scene（コードで確認） | `Omni.Logical.Transform`の警告・確認ダイアログの原文 | 利用者向けの3つの文言に`global::UnityEngine.Transform`／`Omni.Logical.Transform`というコード上の完全修飾名が入り、英語表示では「the Inspector's Logical global::UnityEngine.Transform」のような壊れた文になる。日本語設定ではja.poと一致しないため訳されず、その壊れた英文が出る |
| UB-045 | Low | Verified | 全Scene（16:43のテスト実行中の警告で観測） | 日本語化（`Assets/Omni/Core/Localization/ja.po`）／`[Omni] Viewport rebuild`警告 | 移動の差分が上界を超えて拒否されたときの警告が、日本語設定でも訳されず英語の原文のまま出る（`Pivot distance from origin: …`。ja.poのmsgidは古い`LogicalPivot distance from origin`のまま）。照合で同様の翻訳漏れが計129件（原文の変更に未追随13件、未翻訳116件） |
| UB-044 | High | Verified | LogicalTransform（標準描画、RadialCamera未選択） | `SceneViewViewportController.AbsorbViewportDelta`（標準描画）／フレーミング | 標準描画でHierarchyダブルクリック等のUnity標準のフレーミングが物理pivotを一度に大きく動かすと、差分が移動上界で拒否されて論理（正本）位置が取り残され、Overlayの論理位置が実際のカメラと数十m食い違ったまま積み上がる |
| UB-043 | Medium | Verified | LogicalTransform（標準描画、RadialCamera未選択） | フレーミング（F／Hierarchyダブルクリック）／`ClampCameraDistance` | 標準描画で大きな対象（5000m、半径1000m）をフレーミングすると、カメラ距離が上限2500mで縮められ、対象が画面中央に来ず、到着点も実行ごとに数百m変わる |
| UB-042 | High | Verified | 全Scene（LogicalTransformで観測。標準描画＝RadialCamera未選択） | Scene ViewのFキー／`Omni/Frame Logical Selection` | 標準描画のScene ViewでFを押しても、選択対象へフレーミングされず視点が一切動かない（Unity標準のFより先にOmniのショートカットが実行され、何もせず戻る） |
| UB-041 | Low | Verified | LogicalTransform（標準描画、RadialCamera未選択） | Hierarchyダブルクリック（FrameSelected）／`OmniInvariantMonitor` | 標準描画でHierarchyの対象をダブルクリックすると、Scene Viewは正しく対象へ寄るが、Consoleに不変条件の破れ「Stable without input」（入力なしで0.114m移動）が出る |
| UB-040 | Medium | Verified | 通常Mesh（A_Front_Click_1 ほか） | 選択輪郭（`OmniSelectionOutline`） | 投影できるが辺が0本の通常Meshを選ぶと、選択輪郭が完全に消える |
| UB-039 | Low | Verified | LogDepth実入力テストのfixture | 不変条件モニタ（Console） | fixtureで視点を置き換えるたびに「Stable without input」「Move within bound」を誤警告する |
| UB-038 | High | Verified | 外部入力（通常RMB、SendInput） | 段階同期・実入力ブリッジ | 通常RMBの実入力の段階同期がUnityのネイティブclutchと相互待ちになり、180秒で止まる。失敗後の再試行も停止する |
| UB-037 | Medium | Verified | LegacyとBRGの比較表示（テスト） | 画像比較（前面色） | LegacyとBRGの前面色比較が1pxのラスタ境界差を変換不一致として誤検出する |
| UB-036 | High | Verified | 比較表示（Standard/Radial/Both 選択） | Picker・SceneVisibility | 比較表示で隠した対象をPickerが候補から除外する（候補12件すべて除外）。利用者が隠した対象をOmniが復元し得る |
| UB-035 | Medium | Verified | LogDepth実入力テスト（Alt+RMB境界） | テスト契約 | 実入力テストがactive SceneのRadial設定と失効したWarpCamera期待へ暗黙に依存し、単独実行で失敗する |
| UB-034 | High | Verified | 自己中心Scene View（Radialアンカー） | Near clip・Scene Viewごとの精度 | 論理Nearがhardware floatのnearから再構成され、精度を失う（L(0.3)が0.300000011…になる） |
| UB-033 | Medium | Verified | 透視⇄平行投影の切替 | 投影・Logical距離 | 透視から平行投影へ往復すると、float view.sizeから論理距離を再構成して距離が1量子ずれる |
| UB-032 | Medium | Verified | 最小尺度のDollyとボタンOrbit | Navigation・Logical精度 | Dollyが係数を先に量子化して距離を下方丸めし、ボタンOrbitが24回転で1量子ずつドリフトする |
| UB-031 | High | Verified | 巨大原点のnano Focus | Logical精度・Focus | 編集Envelopeの中心計算（min+max）が中間和でoverflowし、FocusSelectionが失敗する |
| UB-030 | Medium | Verified | SmallScale Navigationテスト（fixture） | テスト契約 | fixtureが現行の自己中心Radial有効条件を満たさず、30件中22件が別経路を検証して失敗する |
| UB-029 | Medium | Verified | TMP URP ShaderGraph（フォールバックGlyph） | ShaderGraph・TextMeshPro | Lit/Unlit TMP ShaderGraphが必須のMaterialプロパティを欠き、Glyph生成でConsole Errorが出る |
| UB-028 | Medium | Verified | 128-bit Logical境界値（EditMode契約） | Logical精度・Overlay | Q95.32で表現できない境界値と、サブナノ表示の二重量子化（233 pmが0.250 nmと表示）が残る |
| UB-027 | Low | Verified | 広範囲の再コンパイル | Console警告 | 重複using・Galaxy廃止API・未使用フィールドの警告8件が出る |
| UB-026 | Medium | Verified | 販売用Editor Policy | EditorPolicy・Serialization | 販売用Policyに反するデバッグメニュー2件と旧互換属性18件が製品コードに再導入されていた |
| UB-025 | Low | Verified | EarthToMoon（HUD・自動化） | Console（Unity 6.5 API） | Object検索のAPIがCS0618警告を7件出す |
| UB-024 | Medium | Verified | 全Scene（Overlayの角度欄） | Overlay角度欄・Console | 角度欄に1e39やNaNを確定すると、視点を大きく回転させたり、Quaternion.Eulerのassertionと警告がConsoleに出る |
| UB-023 | Low | Verified（注記: d435ef04 で確認。現行 94515a40 では未確認） | 全Scene（EarthToMoonStandardComparisonで観測） | Omni Overlayの論理「位置」欄 | 位置欄に解析できない文字列（例: `abc`）を確定すると、画面の警告「位置を移動できませんでした」は次の更新ですぐ消えて見えず、欄は黙って元の値へ戻る。Consoleには移動を試みていないのに「[Omni] TryMoveCamera failed. target=(0, 0, 0)」と実際と違う内容が出る |
| UB-022 | Low | Verified | 全Scene（EarthToMoonStandardComparisonで観測） | Omni Overlayの「Unity:」座標行 | 標準描画（RadialCamera未選択）でfloatの安全域外へ移動すると、実際にはピン留めしていない（Unity座標も実値のまま）のに「⚠ ピン留め中（実位置はLogicalを参照）」と表示され、状態を取り違える |
| UB-021 | Medium | Verified | 全Scene（EarthToMoonStandardComparisonで観測） | Omni Overlayの論理「位置」欄 | 位置のうち1軸（例: Z）だけを入力して確定すると、入力していない残り2軸が表示用の3桁の値へ丸められてカメラが動く（論理座標の精度が失われる。大きな座標ほど大きく動く） |
| UB-020 | Low | Verified | 全Scene（Editorのスクリプトコンパイル時） | Omniパッケージのエディタコード（`WarpCameraSelection`／`OmniPerformancePlayerBuilder`） | コンパイルのたびにConsoleとステータスバーへCS0618（非推奨API）の警告が出る。Omniを使う人には、自分のコードの問題なのかOmniの問題なのか分からない警告が常に見える |
| UB-019 | Low | Verified | 全Scene（EarthToMoonで観測） | Omni Overlayの論理「位置」「角度」の数値入力／不変条件モニタ | Overlayの「角度」（または「位置」）欄に数値を入力して視点を変えると、利用者の指示した変更なのに「不変条件の破れ『Stable without input』」がConsoleとステータスバーに出る |
| UB-018 | Low | Verified | 全Scene（EarthToMoonで観測） | 不変条件モニタの警告に付く文脈（圧縮中心のラベル） | RadialCameraが未選択でScene Viewが標準表示へ退避している間も、不変条件の警告の文脈に「自己中心」と表示され、利用者が状態を取り違える |
| UB-017 | Low | Verified | 全Scene（EarthToMoonで観測） | 不変条件モニタ「Path stable while dragging」 | ドメインリロード（Play停止・再コンパイル）直後にScene Viewをドラッグすると、正常な操作なのに「不変条件の破れ『Path stable while dragging』 Path switched mid-drag: None → Native」がConsoleとステータスバーに出る |
| UB-016 | Medium | Verified | 全Scene（EarthToMoon／Galaxy／LogicalTransformで確認） | Scene View グリッドの軸ラベル（座標の目盛り） | グリッドの軸ラベルが表示されない。ラベルは毎Repaint 12個生成されているのに、GPU glyph化が必ず失敗してIMGUIへ縮退し、キャッシュ再生フレームでは誰も描かない |
| UB-015 | Medium | Verified | 全Scene（Galaxyで実測） | Scene View グリッド／境界キューブの辺・ラベル（GPU深度描画） | Play停止後、カメラを動かすまでグリッド線・境界キューブの辺・軸ラベルが描かれない（境界キューブの面だけ残る） |
| UB-001 | Medium | Verified | 全Scene（Galaxyで確認） | Console / Scene View操作 | ホイール1ノッチ・F・視点変更ごとに`[Omni] TryMoveCamera`/`[Omni] Wheel`/`[Omni] Viewport rebuild`の長文診断ログがConsoleへ出る |
| UB-002 | Medium | Verified | Galaxy | Frame Selected (F) | Hierarchyでオブジェクトを選び、Hierarchyにフォーカスがある状態でFを押してもScene Viewが対象へ移動しない（ダブルクリックは動く） |
| UB-003 | Low | Verified | Galaxy | 選択輪郭 / 不変条件モニタ | 画面外の対象を選んだだけで「不変条件の破れ『Selection outline presented』」警告がConsoleとステータスバーに出る |
| UB-004 | Low | Verified | Galaxy | Omni Overlay 状態表示 | Overlay表示中・Radial有効なのに状態欄が「標準描画（ワープなし・オーバーレイ非表示中）」のまま更新されない（再コンパイル後、Overlay表示切替後も継続） |
| UB-014 | Low | Verified | EarthToMoon（本体、全Scene共通） | Omni Overlay「設定」の編集ナビゲーションボタン／不変条件モニタ | 「右15°」などのボタンで視点を回すと、正常に回るのにConsoleとステータスバーに「不変条件の破れ『Stable without input』」が出る |
| UB-013 | Medium | Verified | EarthToMoon（本体、全Scene共通） | Omni Overlay 状態欄（高精度ビューポート警告） | シーンを開き直すと、BRGが全Rendererを正常に所有した後も「⚠ 高精度ビューポートが無効です（Radial対象が1つもありません）」が出たまま消えない。カメラを動かすと消える |
| UB-012 | Low | Closed（対象消滅: Saturnデモは48464b5cで削除済み、クレジット文字列はAssetsに無い。2026-10-13にユーザー判断） | Saturn（本体） | TMPテキスト（Voice Credit） | Game View右下のクレジット「VOICEVOX:九州そら」が「VOICEVOX□□□□」と豆腐表示になり、Consoleに欠落グリフ警告が4件出る |
| UB-011 | Medium | Verified | EarthToMoon→Saturn（本体） | Omni Manager マテリアルタブ | シーンを切り替えてもマテリアルタブのシーン概要・一覧が前のシーン（EarthToMoon）のまま。上部のスイッチ集計だけ新シーン（Saturn）に更新され、同一ウィンドウ内で2シーンの情報が混在する |
| UB-010 | Low | Verified | EarthToMoon（本体） | Scene View 軸ギズモ（Top/Right等）／不変条件モニタ | 軸ギズモの矢印をクリックすると、Unity標準の軸切替アニメーションの各フレームが「Stable without input（入力なしで回転）」として数えられ警告される（X軸1回で27→39回） |
| UB-009 | Medium | Verified（第3分類「Omni 対応済（ネイティブ）」を導入。2026-10-13） | EarthToMoon（本体） | Omni Manager マテリアル一覧／標準⇄対数スイッチ | Radial化済みシェーダーを直接使うマテリアル（Scene外の独自.mat）が「未生成」10件・「Omni 対応済 0」と表示され、実際はRadial描画中なのに「標準レンダリング／対数レンダリング」のどちらのラジオも未選択になる |
| UB-008 | Medium | Blocked（再現できず） | LogicalTransform | Hierarchyダブルクリック／F（再コンパイル直後） | スクリプト再コンパイル直後の最初のHierarchyダブルクリックでScene Viewが対象へ移動せず、Consoleに`[Omni] Viewport rebuild ... 拒否（上限超過のため未適用）`が出る。2回目以降は動く |
| UB-007 | Low | Blocked（再現できず） | LogicalTransform | 選択輪郭 / 不変条件モニタ | Hierarchyで「5m」をダブルクリックすると、輪郭は正しく描かれているのに「Selection outline presented」破れ（target=5m, segments=0）が1回記録・警告される |
| UB-006 | Low | Verified | Galaxy | Alt+LMB Trackball Orbit（自己中心Radial）/ 不変条件モニタ | 遠方の天体（Mars）を選んでAlt+左ドラッグでOrbitすると「不変条件の破れ『Move within bound』 moved 1.53e6m in one frame (bound 8m)」が出る |
| UB-005 | Low | Verified | Galaxy | F（自己中心Radial）/ 不変条件モニタ | 遠方の天体へF・ダブルクリックでフォーカスすると「不変条件の破れ『Move within bound』／『Stable without input』」警告がConsoleとステータスバーに出る |

## 既知・対象外として扱った観察

- 2026-09-15 17:42: デモ／プロジェクト側の警告`Assets\Scenes\Cockpit\Scripts\Boids\Boids.cs(34,38): warning UAC1001`（`laserSystem_ep`が`[Serializable]`なしでシリアライズ対象外）が状態バーに出た。Editor.logでは今回のセッションの5530行目からコンパイルのたびに52回出ている既存の警告で、`Boids.cs`は作業ツリーで変更なし（最終コミット`2a519b69`、09-06）。Omniパッケージの変更で増えたものではないため、Bugとして登録しない（CS0618などデモ側の警告と同じく並行セッション／プロジェクト側の担当）。
| 観察 | 判断 | 根拠 |
|---|---|---|
| Galaxy操作後にScene `Galaxy*`がdirty、Earthの名前が`f`に変わっていた | **テスト手順の誤り（製品不具合ではない）**。選択済みHierarchy項目の再クリックでUnity標準のリネームが始まり、続けて送ったFキーが名前として入力された。名前はInspectorで`Earth`へ戻した | `save-active-scene-copy`で保存したメモリ上Sceneとディスクの差分で確認。Hierarchy操作テストでは「選択済み項目を再クリックしない」 |
| メモリ上のMain Camera（RadialCamera＋Logical Transform）のUnity Transformが`(0,0,0)`、ディスクは`(46384740, 50455616, 286148000)` | 観察のみ（Logicalが正本でUnity Transformはカメラ相対proxyという設計どおりと判断）。dirty化の原因ではない。保存するとScene差分が出る点は将来の改善候補 | 同上の差分。Undo履歴にもTransform変更は無い |
| Galaxyの星空（何も描かれていない場所）をクリックすると`Pair_EarthSaturn/Saturn/Ring`が選択され、画面下に巨大な選択輪郭が出る | Unity標準と同じ（Pickingはテクスチャα無視でメッシュに当たる）。ほぼ透明な環の外周部に当たった。製品不具合ではない。ただし初見では「空クリックで何か選ばれた」と感じる | 選択後のHierarchy/Inspector（Ring）と輪郭の形状 |
| Alt+左ドラッグ（水平）でOrbitすると水平線が約17.6°傾く | 設計どおり（Trackball Orbit、`m_TrackballOrbitEnabled: 1`）。Unity標準のターンテーブル型Orbitに慣れた利用者には違和感。仕様判断のため変更しない | `4643dd73 選択オブジェクト固定Trackball Orbitを実装` |
| Play停止直後、原点付近の視点でScene Viewのグリッド線が一時的に消えていた（Galaxy） | **UB-015として確定・修正済み**（2026-09-12）。GalaxyでPlay→停止し、カメラに触れずに`grid-submission-state`を読むと、修正前は`fixedCacheHit=1, lineMeshVertices=0, visibleDrawn=0`が18秒後も持続＝86本の線が1本も描かれていなかった。修正後は同一手順で`lineMeshVertices=344, visibleDrawn=1`。詳細はUB-015へ移した。LogicalTransformで再現しなかったのは、Sceneごとの設定差でキャッシュキーが変わり1 Repaintで復帰するため | UB-015の修正前後の`grid-submission-state`実測 |
| Build Settings先頭のLogicalTransformでPlayすると「'5000m' はLogicalTransform配下ですが、マテリアルがRadialに非対応のためRadialカメラでは非表示です」警告が出て、Game Viewから5000mの球が消える（Scene View編集時は表示） | 仕様どおりの診断（`RadialGlobalRenderSystem` `NonRadialRendererHidden`）。球はURPパッケージ既定`Lit.mat`のままで、Radial版`Assets/Omni/Core/Generated/Packages/.../Lit.mat`は生成済みだがSceneへ未適用。Scene Viewで見えるのは10000m安全圏内を標準描画する経路のため。**改善候補（仕様判断）**: 同梱サンプルを変換済み状態で保存する／初回に「Radial化」を促すUI。製品仕様の変更になるため今回は変更しない | Console警告、Scene YAMLのマテリアルGUID `31321ba1…`＝URP `Lit.mat` |
| EarthToMoon（本体、Codex作業中）Play→HUD「再生 / 一時停止」で、右上が「本編 / 一時停止」なのに再生中に見えた | **読み違い（不具合ではない）**。HUDは0.1秒ごとに`PlayableDirector.state`から表示を更新しており、再現試験3回（自動開始前クリック・後クリック・連続トグル）で表示と時間の進行は常に一致。13.8秒の2枚は同じ一時停止時点を撮っていた | `h-a*`〜`h-r*`の表示と時刻の連続サンプル、`EarthToMoonHud.Update` |
| EarthToMoon HUD右上の文字（OMNI/0.1、本編/自動移動、NASA+PROCEDURAL）が明るい空を背景にするとほぼ読めない | 見た目の軽微な課題（Codex作業中デモ。今回は変更しない） | 再生8〜11秒の切り抜き |
| 自動化が一切応答しなくなった（CPU 0%、`Responding=True`） | **QA手順の問題**。Win32メインメニューを開いてEscを1回送っただけではメニューバーが選択モードに残り、Editorのupdateが止まる。Escをもう1回送ると即復帰 | CPUサンプリング0.00秒→2回目Esc後2.58秒/2秒、自動化応答再開 |
| Omni Managerの3タブ（マテリアル／シェーダー／ベイク）をEarthToMoonで一巡した | **新規不具合なし**。マテリアルタブはUB-009がそのまま再現（10件すべて「未生成」、Omni 対応済 0、標準/対数ラジオがどちらも未選択）。シェーダータブは`Lit.shader`が「生成済」使用数1470で、マテリアル側の使用数合計（994+125+76+27+152+57+36+1+1+1=1470）と一致。ベイクタブは「『EarthToMoon』はまだベイクされていません。」の案内のみ。破壊的ボタン（放射を適用／生成／ベイク）は押していない | 2026-09-12のOmni Manager撮影3枚 |
| Omni Manager表示のON/OFFとOverlayチェックボックスの同期 | 正常。ウィンドウのXで閉じるとOverlayの「Omni Manager を表示」も自動でOFFになる（撮影で確認）。状態のズレなし | 同上 |
| Galaxyで木星/土星級の巨大球に近いと、球が角ばった箱状に崩れて見える | 既知の仕様上の限界。今回は修正しない | `DevelopmentDocs/対数(Radial)ビューで巨大な球のper-vertexワープが崩れて見える根本原因と、却下済みの誤仮説.md`。剛体アンカーワープは間隔精度とのトレードオフでユーザーが取り消し済み |
| コンパイルのたびにCS0618（非推奨API）の警告が出て、Consoleのステータスバーに`WarpCameraSelection.cs(95,38)`の警告が表示される（2026-09-15） | **観察として記録、今回は直さない**。Unity 6.5で非推奨になったAPI（`FindObjectsSortMode`付き`FindObjectsByType`、`FindFirstObjectByType`、`PlayerSettings.GetScriptingBackend(BuildTargetGroup)`）の置き換えで、動作の誤りではない。対象は並行セッションのファイル（`2a7bf5dc`の`WarpCameraSelection.cs`、EarthToMoonのHUD／自動化）を含み、`FindFirstObjectByType`は置き換え先の意味（どの1件を返すか）の確認が要るため、無関係な変更を混ぜない。**改善候補**: 非推奨APIの一括移行 | 検証結果52（Editor.logのコンパイル出力、撮影`grid-view-0254.png`のステータスバー） |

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
- 関連ファイル: `ProjectSettings/OmniEditorSettings.asset`、`Assets/Omni/Core/Editor/State/OmniEditorSettings.cs`
- 修正内容: 共有設定`ProjectSettings/OmniEditorSettings.asset`の`m_LogViewportReconstruction`を`0`へ戻した（コード既定値と一致）。
- 検証方法: `OmniEditorSettings`は`ScriptableSingleton`でドメインリロード後もメモリ値（1）を保持するため、ファイル修正だけではログが止まらないことを実機で確認済み。Editor再起動後にGalaxyでホイール・Fを行いConsoleに`[Omni] TryMoveCamera`/`Wheel`/`Viewport rebuild`が出ないことを確認する。
- 注意: 再起動前に何かOmni設定を変更すると`Save(true)`でメモリ値1がファイルへ書き戻される。コミット前にファイルが`0`であることを確認する。
- Regression test: `Assets/Omni/Core/Editor/Manager/Tests/OmniEditorSettingsTests.cs` `LogViewportReconstruction`（共有設定ファイルが`m_LogViewportReconstruction: 0`であること）。EditMode 1/1 PASS。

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
- 関連ファイル: `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`
- 確定した原因（一時Debug.Logで実測）: Scene Viewにキーボードフォーカスがないとき、FはUnity標準のメインメニュー「Frame Selected in Window under Cursor」(`SceneView.FrameSelectedMenuItem`)が処理し、マウス下のウィンドウ→Hierarchyなら続けて`lastActiveSceneView`へ`ExecuteCommand "FrameSelected"`を`SendEvent`する。Hierarchyダブルクリックも`FrameLastActiveSceneView()`で同じコマンドを送る。Scene Viewでは`beforeSceneGui`／`duringSceneGui`の後の`CommandsGUI`がUnity標準`FrameSelected()`（float Bounds）を実行するが、自己中心Radialの仮想論理視点には反映されない。Omniの論理Fは「Scene Viewにフォーカスがある」ShortcutとHierarchyダブルクリック専用フック（`OnHierarchyItemGui`→delayCall）にしか接続されていなかった。
- 修正内容: `OnBeforeSceneGui`で`ExecuteCommand "FrameSelected"`を`FocusSelection`へ置き換え`Use()`する（`ShouldHandleFrameSelectedCommandForTesting`）。これで Hierarchy上のF／Edit>Frame Selected／Hierarchyダブルクリックが同一入口になる。二重フォーカスを避けるため、ダブルクリック専用フック（`hierarchyWindowItemByEntityIdOnGUI`登録・`OnHierarchyItemGui`・`s_HierarchyFocusPending`）を撤去。`FrameSelectedWithLock`とValidateCommandはUnity標準のまま。
- 検証方法: Galaxyで Hierarchy展開→Earthを1回クリック→マウスをHierarchy上に置いたままF → Logical 8.10e7/0/3.46e7へフレーミング、Earth輪郭が中央（実画面）。Marsダブルクリック→Marsへ1回だけフレーミング（二重適用なし）。2回目のFで距離が変わらないのはScene ViewフォーカスのFでも同じ（自己中心Radialの`FocusEditingSelection`は常に同じ距離）で回帰ではない（当時の記述。2026-09-22 以降は遠／近を交互に切り替え、2026-10-10 以降は近いフレームを遠いフレームの距離で頭打ちにするので、2回目のFで距離が変わらないのは小さい対象だけ）。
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
- 関連ファイル: `Assets/Omni/Core/Editor/Viewport/OmniSelectionOutline.cs`、`Assets/Omni/Core/Editor/Viewport/HighDensitySelectionOutline.cs`、`Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`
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
- 関連ファイル: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`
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
- 関連ファイル: `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`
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
- 関連ファイル: `Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`、`Assets/Omni/Core/Editor/SceneViewNavigation/OmniSceneNavigationGestureRouter.cs`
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
- 次に試すこと: Galaxy→LogicalTransformのシーン切替直後（Scene View状態が前シーンのまま）に初回選択する手順で再現を狙う。 （09-15: 本体Unityが並行セッションのシーンを開いており、自動化で開き直せないためシーン切替を見送り、利用者の判断待ち＝「2026-09-15 作業記録」節の検証結果68）
- 09-15 14:31の試行（利用者の許可を得て実施）: `open-galaxy-scene`→`open-logical-transform-scene`→Hierarchy（Ctrl+4で一時表示）全展開→「5m」をダブルクリック（切替後の初回選択）。直前のリロード以降「Selection outline presented」は0件の状態で行ったが、破れは出ず輪郭は描かれた＝再現せず（撮影`u7-after-dclick.png`）。代わりにUB-041を発見。※並行セッションのUB-040（`qa/state.json`、VERIFIED）は`projected-but-no-silhouette-edge`の経路に外接矩形の輪郭を足しており、本Bugの候補(b)と同じ経路の可能性がある（関連の記録のみで、本Bugが直ったとは判断していない）。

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
- 追加の仮説（2026-09-12、コード読みのみ。**未検証**）: 論理視点の正本`ViewportState`はDomain reloadを跨いで保存されない。`SceneViewViewportController.Dispose`が`beforeAssemblyReload`で`States.Clear()`し、再生成時の`TryGetState`は`state.Pivot`を**`sceneView.pivot`（物理proxy）から再導出**する（`Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`の`TryGetState`）。物理pivotは`PivotPinned`やObserverWarpedの圧縮でLogicalの1:1写しでないことがあるため、再コンパイル直後だけ論理正本と`cameraDistance`が実際の視点とずれ、`TryResolveCameraMoveBoundMetres`が返す上界が小さくなって最初のdeltaが拒否される、という筋が通る。発生時ログの`bound=16.72`に対し`|delta|=2354.08`という比もこれと矛盾しない。
- 決定実験（Editorが空き次第。ダブルクリックを使わずに切り分けられる）:
  1. Galaxyなど遠方の対象へフォーカスし、`Tools/Invoke-OmniOpenEditorCommand.ps1 scene-navigation-state`で論理カメラ位置を記録する
  2. `refresh`でDomain reloadを起こす（Console/relayログでリロード完了を確認）
  3. Scene Viewに触れずに再度`scene-navigation-state`を取り、論理カメラ位置を比較する
  - 一致すれば本仮説は**否定**（`States.Clear()`後も何らかの経路で正本が復元されている）。原点付近へ縮んでいれば、UB-008とは独立した「再コンパイルで論理視点が失われる」不具合として別IDで記録する。

- **2026-09-15の再評価**: 起動直後に同じ署名の拒否（`|delta|=2473 bound=8 useVirtualViewport=True`）がテスト実行前に1件出ており、その`currentPivot`は保存レイアウトのScene Viewの位置アニメーション目標値`m_Target=(-9.264727,63.27682,37.687912)`と完全一致した。レイアウトの位置・回転・サイズは target≠value のまま再起動をまたいで残っている。これにより09-12の「決定実験（`scene-navigation-state`→`refresh`→比較）」より直接的な観測が可能になったため、今後は`sceneview-animation-state`で操作ごとに target／value を読む実験に置き換える。09-12の追加の仮説（再生成時に`sceneView.pivot`から再導出するため食い違う）は、「Unityが復元した姿勢そのものがアニメーション途中の値」という事実で補われた（再導出自体は食い違いの原因として未確認）。根拠と未確定点は「2026-09-15 作業記録」節の検証結果6〜9・未検証項目4〜6。

### UB-009 最初からRadialのマテリアルがOmni Managerで「未生成」・スイッチ未選択になる
- 発見: 2026-09-11 BH-20260911（本体Omni）
- 対象Scene: EarthToMoon（Codex作業中）。同種の構成の全シーンに該当
- 対象機能: Omni Manager（マテリアル一覧、シーン概要、標準⇄対数スイッチ）
- Severity: Medium（誤表示。利用者は「未変換」と誤解し「生成」を押すと生成物からの二重生成になりうる。どちらのモードか分からない）
- 状態: Verified（2026-10-13。2026-10-13 にユーザーが「第3分類を導入する」を選択し、同日に実装して実画面・自動テストで確認）
- 決定: 第3分類「最初からRadial（ネイティブ）」を導入する。一覧は「Omni 対応済（ネイティブ）」と表示し生成ボタンは無効にする。スイッチはネイティブ枠をRadial適用済みと数える。「標準レンダリングへ戻す」は戻し先が無いため対象外として警告する。変換・復元の処理は実データ破損（R-15）の前例があるため、実装時は慎重に検証する。
- 修正内容（表示・判定だけ。Materialの変換・復元の処理は変えていない）: (1) `MaterialEntry.IsNativeRadial` を追加し、台帳にも標準版にも対応しないRadial専用Shaderの Material に立てる。(2) 一覧と詳細の「現在のShader状態」を「Omni 対応済（ネイティブ）」と表示（`MaterialsTab.GetCurrentShaderStateLabel`）。(3) `MaterialRenderingComposition.NativeMaterials` を追加し、標準判定からはネイティブを除く（`IsFullyStandard` は、ネイティブ以外の対象が全て標準のときだけ真）。(4) `RadialRenderingSwitch.State.HasSwitchTargets` にネイティブ枠を含め、ネイティブだけのSceneでスイッチが非選択にならないようにした。ヘッダーの「対応済み」の数にもネイティブを含める（`OmniManagerWindow.DescribeState`）。(5) ネイティブがあるとき「標準へ戻す先が無く、標準への切替の対象外」の警告を通知に出す。(6) 状態キャッシュの比較に `NativeRadialSlots` を加えた（`RadialSwitchStateCache`）
- 検証（実画面、実OS入力。専用の一時Scene `Assets/Omni/Development/Tests/Ub009Temp/Ub009Native.unity`: ネイティブ=`Omni/RadialGlobalLit` の Material 1つ、標準=`Universal Render Pipeline/Lit` の Material 1つ。確認後に削除済み）: 開いた直後は標準レンダリングが選択され「現在: 標準」、一覧は「Omni 対応済（ネイティブ）」（緑）、ヘッダーは「マテリアル 1/2」、警告通知あり。「対数レンダリング」へ切替（続行）すると「現在: 対数」、カメラ 1/1・マテリアル 2/2、標準側の Material だけが `Omni/Radial/…Lit` へ変わり、ネイティブ側の .mat は切替の前後でバイト一致（SHA-256先頭16桁 `D37034C23252E912`）。「標準レンダリング」へ戻すと標準側が `Universal Render Pipeline/Lit` に戻り（Shader GUID `933532a4…`）、ネイティブ側の .mat は往復後も一致。警告なし・続行ダイアログなしで戻った
- 検証（自動テスト）: `MaterialRenderingCompositionTests` 23/23（足した8件を含む）、`RadialRenderingSwitchVfxStateTests` 14/14（足した5件を含む）、`OmniProjectScopeClassificationTests`（`ProjectScan_FlagsRadialOnlyShaderAsNativeRadial_AndOtherMaterialsAreNotFlagged` を足した）、`RadialSwitchStateCache` 8/8、カメラ無しScene 3/3、`OmniL10nTests` 12/12、`OmniManagerHotPathTests` 6/6、資格判定5/5、往復6/6、通知レイアウト9/9・安定性4/4。証跡: `TestResults/UserBugHunt/20261013/ub009-*.png`
- Regression test: `MaterialRenderingCompositionTests.NativeRadialOnly_SelectsOnlyLogarithmic`、`…NativeRadialIsNotCountedAsStandard`、`RadialRenderingSwitchVfxStateTests.NativeOnlyCameraLessScene_HasSwitchTargets_AndIsFullyRadialAndFullyUnity` ほか
- 未確認: 発見時のEarthToMoonの10件が現在も同じ構成かは再確認していない（確認は一時Sceneで行った）。「プロジェクト全体」範囲でネイティブだけのときのラジオの選択、カメラが全て無効でネイティブだけのScene、Built-in／Variantを経由するネイティブの分析経路は、実画面では見ていない（単体テストの範囲）
- 再現手順: 本体でEarthToMoonを開く→Omni Overlay「Omni Manager を表示」→Managerのマテリアルタブ
- Actual: マテリアル10件すべて「未生成」＋「生成」ボタン、シーン概要「Omni 対応済 0」、ヘッダー「カメラ 1/1・マテリアル 0/0・VFX Native 0/0」、ラジオ2つとも非選択。Scene/GameはRadialで正しく描画中
- 原因（コードで確認）: EarthToMoonの.mat（`Assets/Scenes/Demo/Earth to Moon/Materials/*.mat`）はRadial注入済みシェーダー`Assets/Omni/Core/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader`を直接参照している。
  - `OmniSceneScanner`は「Generated配下でRadial注入済み」か「元マテリアルに生成版がある」場合だけOmni対応とする→どちらにも該当しない。
  - `RadialSceneState`は元⇄生成ペアのスロット（Applied/Unwarped/Applicable/Revertible）しか持たず、`RadialRenderingSwitch.State.IsFullyRadial`は`AppliedSlots>0`が必要→最初からRadialの枠だけのシーンは「混在」扱い。
- 仕様判断が必要な点: 「最初からRadial（ネイティブ）」マテリアルという第3分類を導入するか。導入する場合、(1)一覧で「Omni 対応済（ネイティブ）」表示・生成ボタン無効、(2)スイッチはネイティブ枠をRadial適用済みと数える、(3)「標準レンダリング」へ戻す際は戻し先が無いので対象外として警告する、の方針が妥当と考える。変換・復元系は過去に実データ破損（R-15）があるため、今回は変更していない。
- 関連ファイル: `Assets/Omni/Core/Editor/Manager/OmniSceneScanner.cs`、`Assets/Omni/Core/Editor/Manager/MaterialsTab.cs`、`Assets/Omni/Core/Converter/RadialSceneMaterialState.cs`、`Assets/Omni/Core/Editor/Manager/RadialRenderingSwitch.cs`

### UB-010 軸ギズモ切替アニメーションで「Stable without input」誤警告
- 発見: 2026-09-11 BH-20260911（本体Omni、EarthToMoon）
- 対象機能: Scene View右上/左上の軸ギズモ（Top/Right等）／`OmniInvariantMonitor`
- Severity: Low（切替自体は正常。Console初回警告とDebug Overlayの件数が増える）
- 状態: Verified（2026-10-13。実機のクリック10回で警告0件。2026-10-13 にユーザーが「監視側だけで設計する」を選択）
- 決定: 監視側だけで設計する。軸ギズモのMouseDown（ギズモ矩形内のLMB）を「姿勢アニメーション開始」として監視に通知し、回転が止まるまで時間上限付きで入力なし判定をSkipする。カメラの挙動は変えない。Unity内部のisAnimatingは使わない。
- 実測（2026-10-13）: 軸ギズモは `SceneView` の Overlay（`id=Orientation`、型 `SceneOrientationGizmo`）。クリックはこの Overlay の IMGUI（約100×116）内で処理され、Scene View 本体の IMGUI のイベントには出ない。このため、既存の Scene View パネルの UI Toolkit の `PointerDownEvent`（`OmniSceneViewSelectionInput`）で検出する
- 修正前の再現（実機、実OS入力）: ギズモの X の円錐を1回クリックすると、View が Right へ回り、Console の警告が0→1（「Stable without input」、`Rotation changed by 2.38° with no input`）
- 修正内容: (1) `OmniInvariantCameraConvergenceKind.GizmoAnimation` を追加し、Focus と同じく経過時間で打ち切る（上限2.0秒、回数の上限600）。(2) `OmniInvariantMonitor.NotifyOrientationGizmoAnimationStarted(SceneView)` が、そのViewだけの収束待ちを始める。(3) `OmniSceneViewSelectionInput.OnPointerDown` が、左クリックの対象が `Orientation` Overlay の子孫なら通知する。(4) 診断用に `OrientationGizmoNotifyCount` を追加。カメラの挙動は変えていない
- 検証: 修正後、実OS入力で、直交の状態で6回（上・右・下・左・上・右）、透視へ切り替えて（ラベルをクリック）4回、計10回のクリックで、すべて通知が働き（0→14）、View が実際に回り、警告は0件、ログの「Stable without input」も増えない。`OmniInvariantMonitorTests` 21/21（足した2件を含む）、`OmniL10nTests` 12/12、`OmniManagerHotPathTests` 6/6、`OmniInteractionTestSceneContractTests` 43/43、`OmniSceneOverlayTests` 7/7、`OmniNavigatorOverlayTests` 17/17、短時間Gate 54/114/142
- Regression test: `OmniInvariantMonitorTests.CameraConvergence_GizmoAnimationSettlesAfterRotationStopsAndFailsAfterTimeLimit`、`CameraConvergenceGate_GizmoAnimationSkipsWhileSettlingAndFailsWithSecondsOnTimeout`（実入力の検証は手動の手順。自動化はしていない）
- 未確認: 実際の操作で、アニメーションが2秒を超える重いScene。ギズモをクリックした直後に別の操作を始めた場合（既存の収束のキャンセル規則に従う）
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
- 原因（2026-09-18再評価）: Scene通知からの再走査自体は追加済みだったが、一回限りの`delayCall`はSingle切替のScene集合が確定する前にも実行され得た。その場合、旧Sceneの一覧を再び確定スナップショットとして保持した。GUI描画中に再走査しない契約は正しいため維持する。
- 修正内容（2026-09-18）: `sceneOpened`／`sceneClosed`／`activeSceneChanged`を世代付き要求へ集約し、ロード済みSceneのhandle・path・load状態が2 Editor更新連続して一致した後だけ、GUI外で`MaterialsTab`／`ShadersTab`／`BakeTab`と上部状態を更新する。待機中は旧一覧と更新中表示を維持し、コンパイル・Asset Database更新・Play遷移中は延期する。ウィンドウ破棄・Domain Reloadでは保留を解除する。
- 検証方法: Managerを開いたままSingleとAdditiveで検証Sceneを切り替え、対象Scene名、Material一覧、使用数、上部状態が同じロード済みScene集合へ収束することを確認する。
- Regression test: `OmniManagerSceneRefreshTests`（安定待機、Single置換、Additive合算／除去、検索・フィルター・選択、破棄）と`OmniManagerHotPathTests.SceneChange_RefreshesSceneDependentTabsOutsideGui`（GUI外更新契約）。

### UB-012 Saturnのクレジット「VOICEVOX:九州そら」が豆腐表示
- 発見: 2026-09-11 BH-20260911（本体Omni、Saturn）
- 対象機能: TextMeshPro（`Saturn.unity`の`Voice Credit`、`m_text: "VOICEVOX:九州そら"`）
- Severity: Low（デモのクレジットが「VOICEVOX□□□□」と読めない。Consoleに欠落グリフ警告4件）
- 状態: Closed（対象消滅。Saturnデモは48464b5cで削除済みで、クレジット文字列はAssetsに無い。2026-10-13にユーザー判断。以下は削除前の記録）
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
- 関連ファイル: `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs`、`Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`、`Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchRendererService.cs`（`TryRebuild`末尾の`MarkDirty`）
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
- 関連ファイル: `Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`、`Assets/Omni/Core/Editor/SceneViewNavigation/OmniEditingShortcuts.cs`、`Assets/Omni/Core/Editor/Overlay/OmniSettingsOverlay.cs`、`Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`
- 修正内容:
  - `SceneViewEditingNavigation.cs`: ファイル内専用の`NotifyEditingViewReplaced(view, operation)`（→`OmniInvariantMonitor.NotifyCameraDiscontinuity`）を追加し、`StepEditingDistance`（平行投影・透視の両経路）、`RotateEditingView`、`ToggleEditingProjection`、`RestoreEditingView`の成功時だけ呼ぶ。`TryPlaceEditingView`は変更しない。
  - `OmniInvariantMonitor.NotifyCameraDiscontinuity`のコメントに、Overlayの編集ナビゲーションも対象であることと理由を追記（動作は変更なし）。
- Regression test: 新規`Assets/Omni/Core/Editor/Manager/Tests/Logical/SceneViewViewportControllerTests.cs`（ソース契約。`TryPlaceEditingView`は通知しない／`StepEditingDistance`は2経路で通知／`RotateEditingView`・`ToggleEditingProjection`・`RestoreEditingView`は通知／`NotifyEditingViewReplaced`は`NotifyCameraDiscontinuity`を使い`NotifyFocusFrameApplied`を使わない）。`OmniTestContractResolver.EditingNavigationSource`を追加。挙動テストにしなかった理由: モニタの比較基準は`private static`でテストから読めず、Scene Viewを実際に動かす既存フィクスチャ（`OmniSmallScaleNavigationTests`）はHEADでも6件失敗しているため。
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
- 関連ファイル: `Assets/Omni/Core/Editor/Viewport/OmniEditorSpatialBoundary.cs`、`Assets/Omni/Core/Editor/Viewport/OmniGridDepthRenderer.cs`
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
- Regression test: `Assets/Omni/Core/Editor/Manager/Tests/OmniGridDepthRendererTests.cs` に3件追加（既存6件＋3件＝9件）。
  - `ShouldResubmitAfterReplay`（再提出判定の真理値表。修正前は判定自体が存在しない）
  - `RenderCached`（Scene Viewを解決できないとき`NotDrawn`を返す）
  - `CachedGridReplayResultIsNotDiscarded`（`OmniEditorSpatialBoundary`が`RenderCached`の戻り値を捨てず判定へ渡すソース契約。**修正前のコードで失敗することを実測済み**）
    - 当初は「行頭が`OmniGridDepthRenderer.RenderCached(`で始まる行が無いこと」で判定していたが、製品コードの折り返しを誤検出して失敗した。判定を「呼び出しの直前が`=`／`(`／`,`／`return`のいずれかで終わる＝戻り値が消費されている」へ変更し、行の折り返し位置に依存しないようにした。
  - 挙動テストにしなかった理由: 再現には実Scene View Camera・GPU Mesh・Repaintの3つが必要で、EditModeから再構成すると検証対象より足場の方が壊れやすい（`LogDepthSceneViewTests`が環境要因で失敗している前例がある）。代わりに実機で`replayResubmits`を観測した。

### UB-055 段階受入の S03 で、既にactiveな Scene への SetActiveScene が false を返し、境界検証が始まらない
- 発見: 2026-10-13 QA-20261013-R2（UB-054 の修正後、段階受入が S03 まで進んだ際）
- 対象機能: `OmniSceneViewVerification` の境界検証の入口（当時の `RunBoundaryVerificationPreservingActiveScene`。S03 を加算ロードして active にし、終了時に元の active Scene へ戻していた）
- Severity: Medium（検証基盤の問題。S03 の境界検証が始まらない）
- 状態: Verified
- 再現手順（修正前）: 段階受入。S03 を単独で開いた後の `verify-sceneview:InteractionStageBoundaryGpu` が「Could not activate additively loaded S03_BoundaryComposition」で失敗し、復元も「Could not restore the original active Scene」で失敗する
- 原因: 段階受入は S03 を単独で開いてから検証する。当時の関数は同じ S03 を「加算ロードして active にする」前提だったが、S03 は既に読み込まれ active のため、`SceneManager.SetActiveScene` が false を返した（元の active Scene と S03 が同一）
- 修正内容（当時）: 既に active なら成功として扱う `EnsureActiveScene` を追加し、3 か所の `SetActiveScene` を置き換えた
- 現在の挙動（観測の前提ゲートで置き換え）: 加算ロードの経路そのものを廃止した。他の Scene が読み込まれたままの外部撮影は観測として無効なためである。境界検証の入口 `RunBoundaryVerificationOnLoadedStage` は Scene を開閉せず、S03 が単独で読み込まれ active であることを前提にする。S03 以外では `UnsupportedScene`、S03 と他の Scene が一緒に読み込まれていれば `ExtraSceneLoaded` の Unavailable で、検証を始めずに終わる。`EnsureActiveScene` と契約テスト `BoundaryScenarioFilter_PreservesDirtyActiveSceneWithAdditiveStage` は削除した
- Regression test（現在）: `OmniInteractionTestSceneContractTests.BoundaryVerification_OutsideS03_CompletesUnavailableWithoutLoadingScenes`（S03 以外で Scene を開閉せず Unavailable）、`…BoundaryVerification_S03WithAnotherSceneLoaded_IsUnavailable`（S03 と他の Scene で `ExtraSceneLoaded`）
- 検証（当時の修正）: 修正後、S03 の境界検証が実際に走り（`Legacy.Alignment…` の撮影まで進んだ）、活性化の失敗は出ない。`run-interaction-stage-tests` 54/54。なお、`SetActiveScene` が既に active な Scene で false を返すこと自体は、直接は測っていない（修正後に先へ進んだことによる確認）。現在の入口での段階受入 S03 の実行は未実施
- 証跡: `TestResults/GalaxyFull/r2-20261013-stages-d/interaction-stages.json`（修正前）、`…-stages-g/`（修正後）

### UB-060 変形前の Decal が出たり出なかったりする（Renderer.bounds は物理の範囲ではない）
- 発見: 2026-10-19（Decal の3状態×3ビューの行列試験 `DecalMatrixTests` を作って確認）
- 対象機能: Scene View 比較表示の変形前（Standard Shading）に重ねる Decal（`LinearReferenceMeshRenderer.SynchronizeStandardDecalOverlays`）
- Severity: Medium
- 状態: Verified（2026-10-19）
- 観測（Fact）: Decal.unity の Forward で、変換後・対数表示・Scene View の変形前だけ Decal 画素が 0 になる回があった（同じ組で Forward+ と DecalOctaveDemo は出る）。出ない回の判定時の記録は、受け手の `Renderer.bounds` が中心 (0, 14.85, -8.44)、実際の床は原点の 12×0×12、Decal の範囲は原点で交差せず重ね描き 0 件。
- 原因（確定）: 受け手の選択に `Renderer.bounds` を使っていた。Radial は描画するカメラごとに `RadialRendererBoundsRegistry` で Renderer.bounds を保守Boundsへ書き換えるため、直前に描いたカメラ次第で物理と食い違い、重ね描きが出たり出なかったりした。否定済みの仮説: Forward 固有、Shader キャッシュが古い（記憶と今の判定は一致していた）。
- 修正内容: 元 Mesh の bounds を持ち主の Transform で変換した物理 Bounds を `RadialPhysicalBounds`（Core/Runtime/Render）として作り、重ね描きの受け手選択、Scene View の視点復帰の可視判定（`OmniSceneViewSceneRecovery`）、選択輪郭の詳細度（`HighDensitySelectionOutline`）で使う。
- 検証: 修正前は `StandardShading_ShowsDecalWhenRendererBoundsAreNotPhysical` が失敗（受け手は物理で交わるのに重ね描き 0 件）。修正後、行列11件、比較表示6件、Decal 検証32件、入力6件、BRG再構築2件、床UV4件、契約246件が合格。G: でも同じ試験で確認。
- Regression test: `DecalMatrixTests`（3状態×3ビュー、Forward/Forward+、Manager切替/Scene切替）、`DecalComparisonSceneViewTests.StandardShading_ShowsDecalWhenRendererBoundsAreNotPhysical`、`RadialPhysicalBoundsTests`（製品コードが `Renderer.bounds` を物理判定に使い直さない静的検査）、`RadialPhysicalBoundsConsumersTests`（視点復帰の可視判定と輪郭の詳細度。修正を外すと4件とも失敗することを確認）
- `RadialGlobalRenderSystem.TryBuildSharedTransientWorldBounds` の `renderer.bounds` は、描画の終わりに元へ戻される値の読みで問題なし（既存の `RadialSharedUnityTransformFastPathTests` 23件が、元の範囲への復元を確認）。

### UB-059 変換できない Decal 素材のまま対数へ切り替わり、変換前と変換後が混在する
- 発見: 2026-10-19（`DecalMixedStateTests` を作って確認）
- 対象機能: `RadialRenderingSwitch.TrySwitch`（対数）
- Severity: Medium
- 状態: Verified（2026-10-19）
- 観測（Fact）: 変換できない Decal 素材があると、切替は Succeeded=false（診断表示、`CompletedWithConversionErrors`）だが巻き戻らず、床などほかの素材は変換済みのまま、Decal だけ変換前の Shader が残った。
- 原因（確定）: 変換できない素材は全素材共通で診断表示にして続行する設計だった。変換前の Decal Graph は対数の深度で位置がずれるため、Decal では混在が許されない。
- 修正内容: 診断項目に Decal Projector の素材があれば、Scene を変える前に切替を失敗にする（`DescribeUnconvertibleDecalMaterials`）。Decal 以外の素材の診断表示は従来どおり。ユーザー判断（2026-10-19）「混ざる状態は作らせない」。
- 検証: 修正前 `DecalMixedStateTests` が「失敗した切替が Decal を巻き戻していない」で失敗、修正後に合格。切替関係の既存試験10クラスも合格（OmniP5）。
- Regression test: `DecalMixedStateTests.SwitchToLogarithmic_FailsAndRollsBack_WhenTheDecalMaterialCannotBeConverted`
- 実プロジェクトの Decal Graph: URP 標準と Package Samples、Garden、Oasis、Terminal、SharedAssets の12本は全て Radial 版へ変換でき、Decal Projector の契約を満たす（`DecalGraphCorpusConversionTests`）。変換できない例は、試験が Graph の affects* を全て false にして作為的に作ったものだけ。

### UB-058 Omni Manager のテスト5件が失敗する（Built-in粒子のURP更新、診断件数）
- 発見: 2026-10-13 QA-20261013-R2（UB-009 の確認で Manager 系のテストを流した際）
- 対象機能: `OmniMaterialShaderSwitchServiceTests`、`OmniManagerSceneRefreshTests`
- Severity: Medium（テスト失敗のみ。製品コードの誤動作ではない）
- 状態: Verified（2026-10-13）
- 観測（Fact）: `OmniMaterialShaderSwitchServiceTests` の3件が失敗した（`Analyze_BuiltInParticleMaterialIsPlannedThroughUrpUpgradeNotDiagnostic`、`Apply_BuiltInParticleMaterialUpgradesManagedCopyAndKeepsOriginalUntouched`、`ReconcileLedger_ReleasesDiagnosticOnlyWhenItsCauseIsResolvedThenConvertsAgain`）。`OmniManagerSceneRefreshTests` は13件中2件が失敗した（`UnsupportedMaterialSharedByRenderers_CountsMaterialsAndSlotsSeparately` が期待5・実際2、`UnsupportedModule_ShowsThreeDiagnosticsWithoutRollbackAndStandardRestores` が期待3・実際2）
- 原因（確定。作業ツリーの差分ではなく、HEADのままで再現）:
  - `OmniMaterialShaderSwitchServiceTests` 3件: テストが `Resources.GetBuiltinResource<Material>("Default-ParticleSystem.mat")` で取っていたが、6000.6.4f1 では null（実機で確認）。この Material は `AssetDatabase.GetBuiltinExtraResource<Material>` で取れる（Shader は `Particles/Standard Unlit`）。3件とも null を渡して失敗していた
  - `OmniManagerSceneRefreshTests` 2件: 試験用の「変換できない Material」`Assets/Omni/Core/Verification/Functions/Shaders/Materials/Unsupported/LegacyDiffuse.mat` が、コミット f31862e6 で組み込みの Legacy Shaders/Diffuse から URP Simple Lit（package の SimpleLit、GUID 8d2bb70c…）へ書き換わっていた。Simple Lit は変換できるので、診断の件数が3→2、スロットが5→2になる。失敗するテストは途中で終わり元へ戻さないため、実行後は作業ツリーの同ファイルが Radial の Simple Lit 参照へ変わって残る
  - 当初「他セッションの未コミット変更（OmniVersionSupport系）が原因」と推測したが、それは誤りだった（A/B比較で否定）
- 修正内容: (1) 3テストの取得関数を `AssetDatabase.GetBuiltinExtraResource` に変更。(2) `LegacyDiffuse.mat` の Shader 参照を f31862e6 の1つ前の状態（組み込み Legacy Diffuse）へ戻した。(3) `OmniManagerSceneRefreshTests` に `AssertUnsupportedFixtureStillLegacy` を足し、見本の Shader が変わったときに原因が分かる失敗にした
- 検証: 修正前 `OmniMaterialShaderSwitchServiceTests` 42/45（失敗3）、`OmniManagerSceneRefreshTests` 11/13（失敗2）。修正後 45/45 と 13/13。見本を HEAD の状態（URP Simple Lit）へ戻すと、足した確認が「Expected: Legacy Shaders/Diffuse But was: Universal Render Pipeline/Simple Lit」で2件とも失敗することを確認。実行後に `LegacyDiffuse.mat` が書き換わらないことも確認（最終実行の前後で組み込み参照のまま）
- Regression test: `OmniManagerSceneRefreshTests.UnsupportedModule_ShowsThreeDiagnosticsWithoutRollbackAndStandardRestores`、`…UnsupportedMaterialSharedByRenderers_CountsMaterialsAndSlotsSeparately`（`AssertUnsupportedFixtureStillLegacy`）、`OmniMaterialShaderSwitchServiceTests` の粒子3件
- 未確認: f31862e6 が見本を書き換えた経緯（手動か、自動のURP更新の副作用か。Simple Lit の全プロパティが書き込まれており、Materialを URP へ更新した結果に見える）は特定していない。同じコミットで `Verification/Functions/Shaders` 配下に変わった資産はこの1ファイルだけ（git diff で確認）

### UB-057 日本語辞書の見出しがソースの原文と1文字違い、説明文が訳されない
- 発見: 2026-10-13 QA-20261013-R2（UB-010 の関連テストを実行した際。`OmniL10nTests` の 1 件失敗）
- 対象機能: `OmniSettingsOverlay.cs` の飛行速度の説明文（`OmniL10n.Tr`）、`Assets/Omni/Core/Localization~/ja.po`
- Severity: Low（日本語設定でも、その説明文だけが英語のまま）
- 状態: Verified
- 原因: 6eaade48（ホイール接近と自由飛行の調整）の説明文で、ソースは `per notch, so it slows down`（カンマ）、`ja.po` の msgid は `per notch. so it slows down`（ピリオド）。見出しが一致しないため、訳が当たらない
- 修正内容: 原文が正なので、`ja.po` の msgid をソースに合わせた（`.` → `,`）。訳文は変えていない
- 検証: 修正前 `OmniL10nTests` 11/12（`Tr_SourceLiteralsHaveJapaneseCatalogEntries` が失敗）→ 修正後 12/12
- Regression test: `OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`（既存）

### UB-056 段階受入の S03 で、Unity 経路の境界の面と辺が 2px ずれる
- 発見: 2026-10-13 QA-20261013-R2（UB-055 の修正後、段階受入 S03 を実行した際）
- 対象機能: `InteractionStageBoundaryGpu`（境界の面と辺の一致の検証、許容 1px）
- Severity: Medium（検証基盤の問題。製品の描画のずれではなかった）
- 状態: Verified（2026-10-13。原因は外部screen captureの画像に写る Omni Overlay と浮いたウィンドウによる遮蔽。診断中だけ Overlay を折りたたむ修正で、3つの条件で合格）
- 事実（失敗時）: 「Unity boundary face 0 does not coincide with its edge within 1px: measured=2, boundaryPixels=310」。経路は `Unity`、カメラ位置 (30000, 30000, 30000)。`measured=2` は、最初に1pxを超えた境界画素の値で打ち切った値であり、全体の最大ではない
- 原因（画像の解析で確定）: `Unity` 経路はOSの screen capture で撮るため、Scene View の中の Omni Overlay Panel や、Scene View に重なる浮いたウィンドウも画像に写る。同じ測定を画像から再現（面の差分の最大連結成分の縁から、辺の画素までの最短距離。許容1px）すると、失敗した面の「遠い境界画素」は、面の縁ではなく、Overlay Panel の右の縁（x=434。図の幅 638）や浮いたウィンドウ（Omni Manager、x=699）の縁に沿った直線上にあった。Panel が面の一部を隠し、面の見える縁が Panel の縁になるため「辺と一致しない」と判定される。この Overlay は、位置が実座標圏の外のとき警告が加わって高くなり、狭い Scene View（648×788）では面と重なった
- 測定の結果（修正前、画像からの再計算）: 元の失敗（非最大化 638×738、Overlay 展開）は面2だけ max=1 で、面0・1・3・4・5 が max=34〜57。最大化＋Manager を開いた状態は面0・5 が max=1、面1〜4 が x=699 の線上で max=73〜100。最大化＋Manager を閉じて Overlay 展開の状態は面0・2 が max=1、面1（max=18）と面3（max=7）が x=434 の線上（面4・5 は別プロセスが前面を奪い、撮影が途中で止まり未測定）。遮蔽に重なる面だけが外れる
- 修正内容: `InteractionStageBoundaryGpu` の診断中だけ、Omni Overlay（`Omni.SceneOverlay`）を折りたたみ（`collapsed=true`）、終了時に元の状態へ戻す。表示（displayed）とナビゲーターの操作ゲートは変えない。さらに、測定が失敗したときの文面へ、Scene View に重なる浮いたウィンドウ（`floatingWindowsOverSceneView`）を足し、遮蔽かずれかを失敗の文面だけで切り分けられるようにした
- 検証: 修正後、Overlay を展開した状態から S03 の `verify-sceneview:InteractionStageBoundaryGpu` を実行して合格（Unity alignment: PASS, max=1px、6面すべて max=1）。条件は (a) 最大化した Scene View（1546×1056）、(b) 元のレイアウト（647×738、非最大化）の2通り。実行後に Overlay は展開状態へ戻る。`run-interaction-stage-tests` 54/54、`run-logical-projection-regression-test` 114/114。Omni Manager（浮いたウィンドウ）は検証前に閉じた（私が開いたもの）。Omni Light Probe Space の浮いたウィンドウ（別セッションのもの）は閉じていないが、この視点では面に重ならず合格した
- 未確認: 浮いたウィンドウが面と重なる場合は引き続き失敗する（閉じる・動かす操作は他セッションのウィンドウに触れるため自動化しない。失敗の文面で気づける）。段階受入の S00〜S05 を通しで流す確認はしていない（S03 だけ）
- 証跡: `TestResults/GalaxyFull/r2-20261013-stages-g/interaction-stages.json`（修正前の失敗）

### UB-054 段階受入の S00 で、Scene View の設定元となる RadialCamera が見つからず失敗する
- 発見: 2026-10-13 QA-20261013-R2（UB-053 の解消後、段階受入 `Invoke-OmniInteractionStageAcceptance.ps1` を初めて実行した際）
- 対象機能: `InteractionStageFocusGpu`（`state.WarpCameraOverride = ActiveCameraResolver.Resolve()` が null）
- Severity: Medium（段階受入の S00〜S05 の外部入力GPU検証が最初の段で止まる。検証基盤の問題で、製品の挙動は未確認）
- 状態: Verified（2026-10-13。修正後、段階受入の S00、S01、S02 の外部入力GPU検証が成功。S03 以降は UB-055、UB-056）
- 原因（観測で確定）: S00 と S01 の部品 Scene は RadialCamera を保存していない。Radial が記録された作業状態から始めた頃は、Scene 切替時の自動付与（`OmniRenderingModeSceneProcessor`）で補われていた。描画方式が `Standard`（`ProjectSettings/Omni/RenderingMode.json`）の現在は付かず、`ActiveCameraResolver.Resolve()` が null を返していた
- 修正内容: 設定元が無いときだけ、メインカメラへ保存されない RadialCamera（`HideFlags.DontSaveInEditor`）を付ける補助 `InteractionStageCameraSource.ResolveOrAttach()` を追加し、S00/S01 を使う `InteractionStageFocusGpu` と `InteractionStageGizmoGpu` が使うようにした。`Boundary`／`SpaceLook` は、RadialCamera を保存した Scene を対象にするため変更していない
- 再現手順（修正前）: 現在開いている Scene を起点に `Tools/Invoke-OmniInteractionStageAcceptance.ps1 -RunId <任意>`。`open-interaction-stage-s00`、`scene-brg-legacy`、Scene の安定確認までは成功し、`external-input-gpu`（S00_StandardPrimitive）で「The fixture has no scene RadialCamera to supply Scene View settings.」になる
- 事実: 終了時の復元は成功した（`restoreFailure` は空）。同じ文言は `InteractionStageBoundaryGpu`、`GizmoGpu`、`SpaceLookGpu` にもある。2026-09-14 には S00 の結果が残っている（`TestResults/GalaxyFull/20260914T…-U08-S00_StandardPrimitive-…`）ため、以前は通っていた
- 否定された仮説: 「2026-10-12 の自動付与 RadialCamera の探し方の変更（84c5f3c5）で見つからなくなった」（S00/S01 の Scene ファイルに RadialCamera の保存が無いことが、原因として十分だった）
- 証跡: `TestResults/GalaxyFull/r2-20261013-stages-b/interaction-stages.json`（修正前）、`…-stages-g/interaction-stages.json`（修正後。S00、S01、S02 が成功）

### UB-053 Galaxy の Scene が無く、段階受入（S00〜S05）と open-galaxy-scene を実行できない
- 発見: 2026-10-13 QA-20261013-R2（段階受入を実行した際）
- 対象機能: `OmniOpenEditorAutomation.OpenGalaxySceneForVerification`（`Assets/Omni/Development/Legacy/Galaxy/Galaxy.unity` を開く）、`Tools/Invoke-OmniInteractionStageAcceptance.ps1`（Galaxy から始めて元の作業状態へ復元する契約）
- Severity: Medium（Galaxy を使う検証導線の入口が塞がっている。製品の挙動ではなく検証基盤の問題）
- 状態: Closed（2026-10-13 にユーザーが「Galaxy は他の Scene が上位互換のため削除」と判断。Galaxy を削除し、段階受入の起点を「今開いている Scene」へ変えて解消）
- 解消の内容: `Assets/Omni/Development/Legacy/Galaxy`、中間Scene `GalaxyIntermediate`（S06〜S10A）、`Galaxy*ContractTests` 等のテスト4件、`OmniGalaxyIntermediateSceneBuilder`、Galaxy専用の自動化コマンドを削除した。他の Scene が使う材質2つと画像2つ（`GalaxyStars.mat`、`GalaxyMoon.mat`、`8k_stars_milky_way.jpg`、`8k_moon.jpg`）は `Assets/Omni/Development/Scenes/Shared/` へ移した（GUID は不変）。Core の Player ビルダーの S06〜S10A の対応表も外した。段階受入スクリプト（`Tools/`、ローカル専用）は、開始時の Scene を記録して最後に戻す形に変えた
- 影響の確認: 削除した107件のGUIDを、残りの全アセットで検索して参照0件。コンパイル成功（最新の Tundra 成功が最新の error CS より後）。`run-interaction-stage-tests` 54/54、`run-logical-projection-regression-test` 114/114、`run-galaxy-interaction-regression-tests` 142/142（削除前と同じ件数）。`OmniPerformancePlayerBuilderTests` 6、`RadialBrgSceneMaterialCollectionTests` 41、`OmniPerformanceBenchmarkRunnerTests` 22、`OmniOpenEditorAutomationTests` 90、`OmniGpuImageMetricsTests` 4 が全件成功。移した材質を使う4つの開発用Scene（`LogicalTransform`、`LogicalOriginalTransform`、`RadialTransformVerification`、`Scale`）は、開いて Missing 0件。段階受入は起動し、S00 の Scene 切替まで成功した（その先の失敗は UB-054）
- 削除で失われるもの: `run-galaxy-tests`（42件）、中間Scene S06〜S10A、Galaxy の Play／Still 撮影コマンド（`play-galaxy`、`verify-galaxy`）、`build-galaxy-scene` など
- 再現手順: `Invoke-OmniOpenEditorCommand.ps1 -Command open-galaxy-scene`。応答は「open-galaxy-scene skipped: Galaxy Scene is missing.」。段階受入は「must start from Galaxy」で失敗する
- 事実: 該当パスに `Galaxy.unity` は無く、追跡もされていない。履歴では、2026-09-17 のアセット再編（`b034357c`、`bb430878`）で `Assets/Scenes/Galaxy/Galaxy.unity` から移動され、その後 `Assets/Development/Acceptance/Galaxy/Galaxy.unity` の削除が記録されている。`build-galaxy-scene` という生成コマンドはあるが、実行すると追跡外のアセットが増える
- 影響しないもの: `run-galaxy-tests`（42/42）、`run-galaxy-interaction-regression-tests`（142/142）は Galaxy の Scene なしで成功する
- 判断が必要な点: (a) `build-galaxy-scene` で Galaxy.unity を再生成して検証導線を維持する、(b) 段階受入の開始 Scene を Galaxy 以外（例: 現存する Scene）へ変える、(c) 現状のまま段階受入は使わない
- 証跡: `TestResults/GalaxyFull/r2-20261013-stages/interaction-stages.json`

### UB-051 中ボタンのパンが終わった後、ホバー対象が空のままになる
- 発見: 2026-10-13 QA-20261013-R2（`LogDepthSceneViewTests` クラス全体を現在版で実行した際の失敗の分類）
- 対象機能: `OmniSceneHover`（パン終了後の再判定）、`OmniSceneNavigationGestureRouter`（パン開始時の `Pin`、終了時の `Unpin`）
- Severity: Medium（Scene View のホバー輪郭が、パンの後に出ない）
- 状態: Verified（2026-10-13、実入力テスト2/2 成功。ホバーの位置が古いままになる点を直した。パン中にポインター移動が届かない理由そのものは未特定）
- 再現手順: ホスト経由で1件だけ実行する。`Tools/Invoke-OmniGalaxyExternalInput.ps1 -Command run-editmode-tests:Omni.Editor.Manager.Tests.LogDepthSceneViewTests.Demo_ExternalPointerHoverAndSurfacePanSynchronize512mSurface`。4回続けて失敗した。クラス全体をホスト無しで流すと、外部入力の応答がタイムアウトして別の失敗になるため、判断の根拠にならない（実行方法の問題）
- Expected: パン完了後、ホバー対象が元の対象になる（`OmniSceneHover.TryGetTarget` が true）
- Actual: 失敗位置は `LogDepthSceneViewTests.cs` の中ボタンパン検証の最後の確認（`TryGetTarget`、2660行）。その前のパン位置の誤差1px以内の確認は通過している
- 事実: 最後の合格は 2026-10-10（`DevelopmentDocs/CurrentWork.md` に、15回連続合格の記録がある）。それ以降に関係するコミットは 04bdd3e4（外部ObserverのMMB Pan）、6eaade48（ホイール接近と自由飛行）、e4d2176d（アセット再編）。`OmniSceneHover.cs` 自体は 2026-10-02 以降、中身を変えていない
- 否定された仮説（1回目の試行）: 「テストがパン後に固定3フレームだけ待つため、静止後の再判定（0.12秒）に間に合わない」。待ちを再判定が起きるまで最大1秒にして実行しても、同じ位置で失敗した（試験の変更は元に戻した）
- 観測（2回目の試行、失敗時に内部状態を出力。2026-10-13）: `gestureActive=False`、`wheelBurst=False`、`spaceLook=False`、`flightWasFlying=False`、`overlayVisible=True`、`PointerOverSceneCanvas=True`、`Pinned=False`、`Invalidated=False`、`RefreshPending=False`、`Target=null`、`Status=Miss`、`PointerPosition=(773, 538)`
- 否定された仮説（2回目の試行）: 「パン終了後に `PointerOverSceneCanvas` が false のまま」（True だった）、「再判定が `IsNavigating` で止まり続ける」（操作中の条件はすべて False、`RefreshPending` も False）、「`Pin` が解除されない」（`Pinned=False`）。つまり、再判定は済んでおり、その結果が `Miss`（ポインター位置に対象なし）だった
- 事実: 状態の `PointerPosition=(773, 538)` は、外部入力の要求の開始位置（`screenX=774`、`screenY=675` から Scene View の原点 (1, 137) を引いた値）と一致する。パンの終了位置には更新されていない。パンでは対象がカーソルに追従して動くため、古い位置には対象がない
- 事実: ポインター位置を更新するのは `OmniSceneViewSelectionInput.UpdateHover`（UI Toolkit のポインター移動イベント）の 1 か所だけ。パン中の相対ポインター捕捉（`UsesRelativePointerCapture`）の判定は、最近のコミットでは変わっていない
- 現在の仮説（未検証）: パン中、UI Toolkit のポインター移動イベントが `UpdateHover` に届かず、`PointerPosition` が開始位置のまま。解除後の再判定が古い位置で `Miss` になる。2026-10-10 には合格していたため、イベントの届き方が 04bdd3e4 または 6eaade48 の前後で変わった可能性がある
- 観測（3回目の試行）: パン中に `TrackPointer` が呼ばれた回数は 2 回で、最終位置は開始位置のまま（`PointerPosition=(773, 538)`）。パンの終了位置はホバーに届いていない
- 原因（観測で確定）: パンの間はポインター移動が UI Toolkit から届かず、ホバーが持つポインター位置が開始位置のまま残る。パン完了後の再判定（`Unpin`）は、その古い位置で行われるため、対象が既に動いた後の位置で `Miss` になる。なお、イベントが届かなくなった理由（04bdd3e4 または 6eaade48 との関係）は未特定
- 修正内容: パンの完了（`MouseUp`）の時、ルーターが持つ終了位置を `OmniSceneHover.Unpin(sceneView, endMousePosition)` へ渡し、再判定が終了位置で行われるようにした（`OmniSceneNavigationGestureRouter.CompleteGesture`、`OmniSceneHover.Unpin`）。キャンセル時は位置を渡さない（従来どおり）。診断として `OmniSceneHover.TrackPointerCount` を追加した
- 検証: 修正前は同じテストが4回続けて失敗。修正後は、ホスト経由で `Demo_ExternalPointerHoverAndSurfacePanSynchronize512mSurface` が2回続けて成功。関連: `Demo_SelfCenteredRadialPerspectivePanSynchronizes512mSurface`、`Demo_OrthographicPanSynchronizesSurfaceAndSuppressesAltMiddle`、`ExternalObserverMiddlePan_SynchronizesPivotWithCursor`（修正後は5回中4回成功。最初の1回だけ失敗し、続く4回は成功したため散発とみなすが、失敗時のメッセージは取れていない）。`run-interaction-stage-tests` 54/54、`run-logical-projection-regression-test` 114/114、`run-galaxy-interaction-regression-tests` 142/142
- 未確認: 実際の手動のパンでも、操作後にホバー輪郭が戻るか（実機の目視は未実施）。パン中に UI Toolkit のポインター移動が届かない理由
- Regression test: `LogDepthSceneViewTests.Demo_ExternalPointerHoverAndSurfacePanSynchronize512mSurface`（失敗時に `DescribeHoverForDiagnostics` で内部状態を出す）
- 証跡: `TestResults/UserBugHunt/20261013/logdepth-class-full-r2.xml`

### UB-052 観察者（比較表示）の画像テスト2件が、論理 Eye の位置しだいで背景だけの画像になり失敗する
- 発見: 2026-10-13 QA-20261013-R2（`LogDepthSceneViewTests` クラス全体の失敗の分類）。当初の題は「標準表示を None にすると、Radial 表示も描画されず…」だったが、原因は None ではなかった
- 対象機能: Scene View の比較表示（客観、`ExploreFromSceneView=false`）の Radial 側、画像テストの前提（論理 Eye）と対象確認 `AssertColoredTargetPixels`
- Severity: Medium（テストの前提の欠陥。製品の描画は契約どおり）
- 状態: Verified（2026-10-13。テスト側の修正。製品コードは変えていない）
- 対象テスト: `Demo_ReferenceCameraComparison_BothNoneHidesLegacyWithoutHierarchyMutation`（a）、`Demo_RadialCameraSelectionIsSeparatedInGpuSceneView`（b）
- 再現手順（修正前）: 単体で実行する（`run-editmode-tests:Omni.Editor.Manager.Tests.LogDepthSceneViewTests.<名前>`）。開始時の論理 Eye が基準カメラ（原点）から数百m以上離れていると、(a) は最初の撮影（`comparison-legacy-normal.png`）、(b) は観察者の撮影（`selection-observer-before.png`）で対象画素が 0 になり失敗する。探索ON（自己中心、同じ Standard=None／Radial=Shading）の2枚は写る
- 原因（実測で確定）: (a)(b) は `LookAtDirect` だけで Scene View の姿勢を作り、Omni の論理 Eye を置かない。`LookAtDirect` は Unity 側の pivot を動かすだけで、1フレームの上限（`8×max(1,旋回半径,cameraDistance)`）を超える差分は棄却される（`SceneViewViewportController.cs:4744-4745`）ため、論理 Eye は前のテストや操作が残した位置のままになる。比較表示（客観）の Radial 側は `F(P−C)−(E−C)`（基準カメラ `C` の近傍へ畳んだ世界を、視点 `E` から線形に見る。`DevelopmentDocs/RadialComparisonDisplay.md` の契約）なので、`E` が `C` から離れると対象が視野外か1画素未満になり、背景だけの画像になる。探索ON は eye=中心で `E` に依らず写る。兄弟のテストは 38170edd で論理 Eye を明示している
- 実測（同じ HEAD、同じ Editor、未改造の (a)(b)。残す論理 Eye だけを変えた）: Eye=(0,0,0) では (a)(b) とも合格。Eye=(0,0,−2885) では (a) が対象画素 0、(b) が観察者画像で対象画素 0（行879）で失敗し、UB-052 の署名と一致した
- 実測（掃引、`E=C+(0,0,−d)`、(a) の条件。Main Camera の `M`≈1、Scene View 1546×1076、Legacy、彩度の高い画素数）: d=0 で 348,203、14.64 で 32,843、50 で 4,344、100 で 1,193、300 で 147、1000 で 14、2885 で 0。探索ON（自己中心）は `E=(0,0,−2885)` でも 35,007
- 実測（開始時の Eye は状態依存）: 起動直後の Editor で (a) の条件を作ると、論理 Eye は (1, −3.14, −49.99)（`|E−C|`=50m）で、対象画素 4,319（500以上）。同じ Editor で Eye を (0,0,−2885) に残すと 0 になる。同じテスト、同じ HEAD で合否が開始時の Eye だけで決まる
- 否定（コードと実測）: (1) cde6a036 の None の抑止。抑止フラグは `comparisonMode && RadialDisplayMode != Shading` の1か所だけで決まり（`SceneViewViewportController.cs:615-619`）、`StandardDisplayMode` は式に入らない。失敗した撮影は Radial=Shading で、実測でも `suppress=False`、`ctx.active=True`、`comparison=True`。(2) fixture。Material は4つとも `Omni/RadialGlobalLit`（Radial 専用）で、描画方式 Standard の影響を受けない。(3) 「Editor が背面で再描画されない」（1回目の試行で否定済み）
- 修正（`LogDepthSceneViewTests.cs`、製品コードは変えていない）: (1) `PlaceLogicalEyeAtOrigin` を足し、(a)(b) の `LookAtDirect` の直後に、論理 Eye を原点・正面へ明示する（`TryMoveCamera(Position3.Zero, identity, preferObserverWarped: true)` と `NotifyCameraDiscontinuity`。兄弟のテストと同じ配置）。(2) (a)(b) が開始時の論理 Eye を記録し、終了時に復元する（兄弟のテストと同様。別のテストへ Eye を残さない）。(3) `AssertIntendedTargetAtCenter` を足し、画面中央の9×9画素が赤（`A_Front_Click_1`）であることを (a) の通常画像、(b) の探索ON2枚と観察者画像で確認する（Eye を原点に置いて撮った合格画像4枚で 81/81、閾値は60。観察者の動かした後の画像は 0）。遠方の巨大な箱だけが写った画像を通さないため。修正前の `AssertColoredTargetPixels` は探索ONの画像を遠方の2つの箱（約1.7万画素）だけで通していた
- 検証（修正後、同じ Editor）: 開始時の論理 Eye が (0,0,−2885)（遠い）の状態から、(a)(b) が各々合格。(0,0,0) の状態からも合格。いずれも、テスト後に論理 Eye が開始時の値へ戻ることを確認（`(0,0,−2885)`→`(0,0,−2885)`、`(0,0,0)`→`(0,0,0)`）。修正前は同じ遠い状態から両方失敗
- Regression test: `Demo_ReferenceCameraComparison_BothNoneHidesLegacyWithoutHierarchyMutation`、`Demo_RadialCameraSelectionIsSeparatedInGpuSceneView`（`AssertIntendedTargetAtCenter`、`PlaceLogicalEyeAtOrigin`）
- Docs: `DevelopmentDocs/RadialComparisonDisplay.md` の座標と投影の契約に、`E` が `C` から離れると Radial 側の見かけが急に小さくなること（実測値）と、検証では論理 Eye を明示することを追記した
- 履歴の訂正（結果 XML で確認）: 「(b) は 2026-09-15 12:13 に合格」は `G:\Unity\6.5\Omni`（Unity 6.5）の実行だった。Unity 6.6 の合格は 2026-09-17 12:00Z と 15:42Z。(a) は cde6a036 で新規追加され、合格の記録が無い
- 未確定（結論には影響しない）: (1) 失敗が 2026-09-22 から始まった理由。40ea0b27（観察者の視点 E を圧縮しない契約）が契機か、開始時の Eye の状態が変わっただけかは、過去コミットでの未改造実行をしていないので確定していない。`DevelopmentDocs/CurrentWork.md:117` の「2026-10-05 合格（1/1）」は証跡が無く、この見立てと矛盾しうる未確認の記録。(2) 兄弟の `Demo_ReferenceCameraComparison_SelectsStandardAndRadial` は外部入力が要るため今回は実行していない（過去の XML に合格の記録は無い）。(3) 別件の疑い: `SceneViewViewportController.TryResolveObserverModeGizmoPivot`、`RadialCullingBoundsBuilder`、`DevelopmentDocs/SceneViewNavigation.md:29` が、40ea0b27 の前の契約（`F(E−C)` で視点も圧縮）の記述のまま残っている可能性（静的調査での指摘。実害は未確認）
- 証跡: `TestResults/UserBugHunt/20261013/logdepth-class-full-r2.xml`（修正前の失敗）、撮影画像 `Temp/OmniLogDepthVerification/`（修正後の合格時）と `Temp/Ub052Diag/`（掃引の画像、一時）、`TestResults/EditModeFull/20260917-205840-editmode/TestResults.xml`・`TestResults/HierarchyFocus/20260918/ManagerEditModeFull.xml`（6.6 の合格）、`TestResults/UserBugHunt/20260915/logdepth-class-before-fix.xml`（6.5 の合格）

### UB-050 透視のScene Viewなのに、Overlayが平行投影用の欄を出し、Scene Viewに何も写らない
- 発見: 2026-10-05（ユーザー報告。CosmicHierarchyを開いたScene ViewのOmni Overlayに「対数グリッド」「データ型 Logic」が出て、RadialCamera・視点の欄が消え、Scene Viewが空）
- 対象Scene: 全Scene（CosmicScale・CosmicHierarchyで観測）
- 対象機能: `SceneViewViewportController.SyncFieldOfView`（基準カメラへ視点を合わせる）、`OmniSceneOverlay`の透視・平行投影の欄の切替、`ResolveRenderContext`
- Severity: High（Overlayから視点モードを戻せず、Radialの仮想論理視点も使われないため、遠い座標では何も写らない。状態はレイアウトに保存されて残る）
- 状態: Verified（2026-10-05、単体テスト、実機）
- 観測（`sceneview-animation-state`に投影と画角の項目を追加して読んだ値）: `orthographic=0`（Persp、`m_Ortho`の切替アニメーションは停止）なのに`cameraOrthographic=1`、画角の設定`settingsFieldOfView=0.52`、`camera.fieldOfView=60`、Unity側のピボットはfloatのx=−7.15e20（`omniPivotPinned=0`）。Unityの定数は`SceneView.kOrthoThresholdAngle=3`（UnityEditor.CoreModule.dllのメタデータで確認）。
- 原因（観測とコードで確定）: (1) 基準カメラ（CosmicScaleの鉄原子の段の望遠、縦約1°）へ視点を合わせると、`SyncFieldOfView`がその画角を`cameraSettings.fieldOfView`へ写し、3°以下になる。(2) Unityは画角が3°以下だと、Scene Viewの指定が透視のままカメラを平行投影で描く。(3) Overlay（`IsOrthographic`）とRadialの描画文脈（`ResolveRenderContext`）は`camera.orthographic`で判断するため、平行投影用の欄を出し、仮想論理視点を使わず、floatのピボットのまま描いて何も写らない。(4) カメラが平行投影の間は`camera.fieldOfView`が古い60°のままなので、補正の倍率がずれ、合わせるたびに設定が小さくなって抜け出せない（実測: 0.52°→0.0077°）。
- 修正内容: `SceneViewCameraSyncMath.TrySolvePerspectiveSetting`で、望みの画角と書く値を透視を保つ下限（`MinimumPerspectiveFieldOfView`=4°）以上にし、カメラが平行投影の間は古い画角から倍率を求めない。保存済みの壊れた状態は、Layoutのたびに`RepairImplicitOrthographicFieldOfView`が検出（透視の指定・平行投影のカメラ・画角が下限未満）して既定の60°へ戻し、理由をConsoleへ一度記録する。
- 検証方法: `SceneViewCameraSyncTests` **7/7 PASS**（新テスト`TrySolvePerspectiveSetting_KeepsTheSceneViewPerspective`、`IsImplicitlyOrthographic_OnlyForPerspectiveWithTooSmallFieldOfView`）。実機: 修正の反映で設定0.0077°→60°、`cameraOrthographic=0`、Overlayに透視用の欄が戻り、Scene Viewに天体が写った。CosmicScaleのu=0（主カメラ0.98°）で「設定元カメラへ視点を合わせる」→設定4°・透視のまま、u=3（50°）→カメラの画角50°。
- 残り: Scene Viewの幅が狭い（約410画素）と、Overlayの右端（警告文・位置欄）が切れる（別の問題、未対応）。
- Regression test: `SceneViewCameraSyncTests.TrySolvePerspectiveSetting_KeepsTheSceneViewPerspective`、`IsImplicitlyOrthographic_OnlyForPerspectiveWithTooSmallFieldOfView`

### UB-049 ホイールで大きな球へ近づくと、実際の表面の約27%手前（半径1000mなら約730m）で止まる
- 発見: 2026-09-15 17:48（標準描画で球へホイールで近づく探索）
- 対象Scene: LogicalTransform（標準描画、RadialCamera未選択）。Rendererを持つ対象すべて（Radialの有無に関係なく同じ直径を使う）
- 対象機能: Wheel／Alt+右ドラッグの接近（`OmniApproachDriver.ResolveAnchoredApproachEye`）、対象の直径（`OmniApproachDriver.TryResolveNavigationTarget`→`TryResolveRendererEnvelope`）。Fの近距離表示も同じ直径を使う
- Severity: Medium（操作はできるが、大きな天体・地形の表面へホイールで降りられない。地球規模の球なら表面の約1,700km手前で止まる）
- 状態: Verified（2026-09-15 18:21。修正前Fail／修正後Pass、標準描画の実機A/B。自己中心Radialの実機は未実施＝未検証項目23）
- 再現手順（実OS入力）: LogicalTransformで「5000m」の球（中心(0,0,5000)、半径1000m）が画面に大きく写る姿勢にし、カーソルを球の上に置いてホイールを奥へ60ノッチ回す
- Expected（未確定）: カーソルの下の面へ、設定の「接近の最小距離」（既定1.00e-6）程度まで近づける
- Actual: 中心から約1733mへ等比で収束し、実際の表面の約733m手前で止まる（5ノッチごとの移動が約0.46倍ずつ小さくなる）。Navigatorは「Wheel: pointer hit 5000m (wheel)」
- 原因（コードで確定）: 接近の「表面距離」は`2×|Eye−対象の中心|−対象の直径`（`ResolveAnchoredApproachEye`、373〜379行）。対象の直径は`TryResolveRendererEnvelope`がRendererのローカルBoundsの8頂点を包む球として求める（726行のコメント「全体を囲む球を返します」）。Unityの球（Bounds 1×1×1、scale 2000）では直径2000×√3≈3464m、半径1732mになり、接近はこの外接球の表面へ漸近する。「pointer hit」のアンカーでも、当たった点ではなく対象の中心と直径を使う（`OmniNavigationAnchorResolver.cs` 268行）
- 設計意図（コード）: 675〜676行「Transform自身のScaleだけを半径にすると、複数Rendererを持つPrefabでDolly基準が一部の見た目を貫通します」＝どの形でも見た目を突き抜けないための保守的な包み。既存テスト`OmniApproachDriverTests.TryResolveNavigationTarget`は外接球か実形状かを固定していない。`DevelopmentDocs/SceneViewNavigation.md`のWheelの説明（19行）にも、どこまで近づけるかの定義は無い
- 決定（2026-09-15 18:00、利用者の判断）: (b)「当たった面まで近づける」。カーソルが対象に当たっているとき（pointer hit）のホイールだけ、実際に当たった面までの距離で近づく。選択対象への接近・F・Alt+右ドラッグのDolly・Overlayの接近ボタンは今の外接球のまま。ピッキングが使えないときは今の挙動。（1回目の選択は利用者の中断で取り消し、使い勝手の違い＝球・地形・塔・箱、F／Dolly／ボタンへの影響、ピッキング不可時、計算量を説明してから再度確認した）
- 仕様の判断が要る点: (a) 今のまま外接球で止める（どの形でも突き抜けないが、球や丸い地形では表面のかなり手前で止まる）(b) カーソルで当たったとき（pointer hit）は、実際に当たった面までの距離で近づく（見えている面の手前まで行ける。選択対象の接近やFは今のまま）(c) 対象の包みをより近い形（例: メッシュ頂点の外接球）に変える（全操作に効くが計算が増え、箱の角などで貫通しないかの確認が要る）
- 修正内容（技術判断）: ホイールのセッション開始時に一度だけ、カーソル下の対象（PointerHit）のアンカーを「実際に当たった面の点を中心、Near面の余白×2を直径とする小さな球」の接近用アンカーへ置き換える（`OmniSceneNavigationGestureRouter.ResolveWheelApproachAnchor`、`RouterState.WheelApproachAnchor`）。当たった点は新しい`OmniApproachDriver.TryResolvePointerSurfacePoint`で、Logical Eyeからのカメラ相対頂点（`OmniSelectionOutline.TryFillCameraRelativeVertices`、radial:false）とMesh三角形の交差から求める（遠方でも精度を保つ）。余白はNear Clip×`NearFrameMinimumNearClipClearanceRatio`（4.0、Fの近距離表示と同じ比。標準描画は`StandardSceneViewNearClip`既定0.01m→0.04m、仮想ビューポートは`RadialFixedCameraNearClip`→0.03125m）。対象は標準描画と自己中心Radial（画面のレイの向き＝論理空間の向き）。基準カメラのRadial・正投影・選択やPivotのアンカー・Orbit・Dolly・Fは変えない。元のアンカー（中心と外接球）はOrbit・表示・セッション継続の比較に使うので残す。再利用のため`LinearReferenceMeshRenderer.GetOrCacheMeshData`・`TryIntersectTriangle`と`SceneViewViewportController.NearFrameMinimumNearClipClearanceRatio`をprivate→internal（中身は変えない）
- 修正の途中で見つけて直した問題: (1) 当たった点そのもの（直径0）へ近づけた版では、実機で面まで約0.003mまで近づき、標準描画の固定Near（0.01m）より面が近くなって表面が消えた（`ub049fix2-end.png`、約1.5mでは描かれる）。(2) 余白だけ引いた点へ近づけ「余白より近ければその場で止める」とした版では、実機で余白より近い位置から離れる最初のホイールが`wheel-projection … DistanceResolutionFailure`で失敗し、Unity標準操作へ戻る警告が出た（接近点＝Eye・直径0からは後退の段を解けない）。どちらも、当たった点を余白半径の小球として扱う形で解消した
- 検証方法: 各段階でテストを先に足して修正前Failを確認。(i) 外接球の問題: `OmniApproachDriverTests.ResolveWheelApproachAnchor`が修正前25/1（中心から1732.0508m＝1000×√3で停止）→実装後26/26。(ii) Near余白: 「近づき切った後も面まで0.039〜0.06m残る」「余白より近ければ動かない」を足して25/1（面の数µm手前まで行き、打ち直したレイが裏面1976.96mに当たった）→26/26。(iii) 離脱: 「余白より近い位置から1ノッチ離れられる」を足して25/1（663行で失敗）→小球の修正後26/26。Unityコンパイル`error CS`0件、変更ファイルの警告0件、`OmniNavigationMathTests` 90/90、`LinearReferenceMeshRendererSelfCenteredPickingTests` 35/35（結果XMLの開始時刻とテスト名で新しい実行と確認）、`SceneViewRenderContextCacheTests` 35/35、`SceneViewViewportControllerTests` 9/9、`OmniNavigatorOverlayTests` 16/16、回帰ゲート130/130・44/44。**実機**: 修正前（17:46〜17:48）は中心から約1733mで頭打ち、修正後（18:07〜18:08、直径0の版）は同じ操作で中心から約998mまで近づいた（`ub049fix-end.png`で表面が画面を埋める）。余白の版（18:15）で近づき切っても表面が見え続ける（`ub049near-in-end.png`）ことを確認
- 小球の修正後の実機（18:21、利用者の無操作60秒を確認）: 余白内（18:15に近づき切った位置）からホイールで5ノッチ×2離れても`wheel-projection`の警告は出ず（増えたEditor.logはAsset Pipelineとライセンス照会の2行だけ）、面から等比で遠ざかった。続けて5ノッチ×10近づくと等比で収束し、撮影`ub049sphere-in-end.png`で表面が画面を埋めたまま欠けない。正本と毎回一致、警告・例外0件。面の近くでは1ノッチの移動が面までの距離に比例するため、離れるにも近づいたときと同じくらいのノッチ数が要る（倍率で動くズームの性質で接近と対称。不具合としない）
- 残る確認: 自己中心Radialでの実機（未検証項目23）
- Regression test: `OmniApproachDriverTests.ResolveWheelApproachAnchor`（当たった面の余白手前まで近づく／余白より近ければ近づかない・1ノッチで離れられる／向きが論理と不一致・選択アンカー・レイが外れる ではアンカーを変えない）

### UB-048 Alt+左ドラッグを終えてもOverlayの「Navigator:」行が「dragging」のまま残る
- 発見: 2026-09-15 17:30（標準描画でのOrbitの探索の撮影）
- 対象Scene: LogicalTransform（標準描画、RadialCamera未選択）。Overlayの表示の仕組みは全Scene共通
- 対象機能: `OmniSceneOverlay`の「Navigator:」行（`BuildNavigationStatus`、962行）／`OmniSceneNavigationGestureRouter.SetDiagnostic`・`CompleteGesture`
- Severity: Low（操作は正常に終わる。ただし状態表示が「ドラッグ中」のまま残り、入力が取り残されたように見えて利用者を迷わせる）
- 状態: Verified（2026-09-15 17:39、修正前Fail／修正後Pass、回帰ゲート、実機A/B）
- 再現手順（実OS入力）: Scene View内でAlt+左ドラッグ（例: (600,900)→(800,900)）してマウスを離し、そのまま数秒待つ
- Expected: マウスを離した後は、操作の終了（ルーターが設定する"completed"）を示す表示になる
- Actual: 離してから約3秒後の撮影2枚（`altorbit-right.png`・`altorbit-back.png`）とも「Navigator: Orbit: logical pivot (dragging)」。視点は完全に止まっている（Animating=0）
- 原因（コードで確定）: ルーターはMouseDownで"started"、MouseDragで"dragging"、MouseUpで`CompleteGesture`（712・727行→2235行）が"completed"を`SetDiagnostic`する。Overlayの「Navigator:」行は`BuildCoordinateContent`の座標の再描画（962行）でだけ書かれ、この再描画は`ProcessNaturalSceneGui`（212〜222行）でカメラの座標が変わったときだけ走る。MouseUpでは視点が動かないので再描画されず、最後のMouseDragで書いた"dragging"が残る。外部状態のdirty（Selection・Undo・フォーカス等、155〜165行）にナビゲーションの終了は含まれず、`GestureInputObserved`もMouseDown・MouseDragでだけ発火する
- 関連: 既存テスト`OmniNavigatorOverlayTests.NaturalSceneGui_PositionProjectionAndDirtyStateRefreshExactlyOnce`は「変化があったときだけ1回再描画する」ことを固定している（直すときもこの性能上の約束は保つ）。UB-013（状態欄が再計算されない）と同じ仕組みの別の表れ
- 修正内容（技術判断）: Overlayの再描画判定`SceneViewSnapshot`にルーターの直近ナビゲーション診断（`TryGetDiagnostics`の文字列）を持たせ、`CoordinateEquals`で序数比較する。視点が動かなくても診断が変われば座標の再描画（「Navigator:」行を書く）が1回だけ走る。変化が無いRepaintでは再描画しない約束は保つ（`OmniSceneOverlay.cs` SHA256 `1671D96A…`→`62740481…`、退避`scratchpad/OmniSceneOverlay.before-ub048.cs`）。テスト補助として`OmniSceneNavigationGestureRouter`に`SetDiagnosticForTesting`・`RemoveStateForTesting`を追加（実入力なしで診断だけを変えるため。製品の動作は変えない）
- 検証方法: テストと補助だけ先に追加して修正前の製品コードで`OmniNavigatorOverlayTests` **15 PASS / 1 FAIL**（`NaturalSceneGui_NavigationDiagnosticChangeRefreshesStatusOnce`、388行: 診断を"dragging"にしても表示は"Navigator: ready"のまま）→修正後**16/16 PASS**。Unityコンパイル`error CS`0件、変更ファイルの警告0件。`OmniSceneOverlayTests` 8/8、`OmniSettingsOverlayTests` 12/12、`OmniDebugOverlayTests` 7/7、回帰ゲート`run-galaxy-interaction-regression-tests` **130/130**（1回目の応答に"Recovered from TestResults.xml after a domain reload."が付いたため単独で再実行し、結果XMLの開始時刻が依頼直後であることを確認）、`run-interaction-stage-tests` **44/44**。**実機A/B（実OS入力、利用者の無操作を確認）**: 同じAlt+左ドラッグ（(600,900)→(800,900)→(600,900)）で、修正前（17:30）は離して約3秒後の撮影2枚とも「(dragging)」、修正後（17:39）は2枚とも「Navigator: Orbit: logical pivot (completed)」（`ub048fix-right.png`・`ub048fix-back.png`）。回転と戻り、正本との一致、警告・例外0件は修正前と同じ
- Regression test: `OmniNavigatorOverlayTests.NaturalSceneGui_NavigationDiagnosticChangeRefreshesStatusOnce`（視点を動かさず診断を"dragging"→"completed"へ変えると表示が追随し、座標の再描画は変化1回につき1回）

### UB-047 標準描画で実座標圏（視点）の内側なのに「この位置はfloatで表現できません」と警告される
- 発見: 2026-09-15 17:10（標準描画でホイールで離れる探索の撮影）
- 対象Scene: LogicalTransform（標準描画、RadialCamera未選択）。原点から数kmの範囲で起きる全Scene共通の判定
- 対象機能: `OmniSceneOverlay.BuildPrecisionWarning`（1279行）→`SceneViewViewportController.IsPositionRepresentable`（893行）→`TryResolveNativeGizmoPivot`（2643行）
- Severity: Low（描画・操作は正常。ただし利用者に「floatで表せない／Radialでしか正しく描けない」と誤った状態を伝え、不具合を疑わせる）
- 状態: Verified（2026-09-15 17:26。修正前Fail／修正後Pass、実機で内側（約9,713m）の誤警告が消え、外側（約10,093m以降）では警告が出ることを確認）
- 再現手順（実OS入力）: LogicalTransformで「5000m」を選んでFで全体表示（pivot=(0,0,5000)、cameraDistance=2500）→Scene View内でホイールを手前へ11ノッチ（1＋1＋1＋8）
- Expected: カメラ位置（Overlayの「Unity:」行、約9713m）もpivot（約7514m）も標準モードの実座標圏（視点）10,000m（設定の説明「標準モードは常に10,000mです」）の内側なので、警告は出ない
- Actual: `pivot=(-2764.49,47.61,6987.48)`、`cameraDistance=2500`、`omniPivotPinned=0`（物理ピボットは論理位置どおり）のとき、Overlayに「⚠ この位置はfloatで表現できません（実座標圏（視点）の外）。対数(Radial) Scene Viewでのみ正しく表示されます。」が出続ける（撮影`wheelout-after.png`・`floatwarn-now.png`、17:10・17:11）
- 分かったこと（コード・計算）: `TryResolveNativeGizmoPivot`は「|pivot|＋|カメラのオフセット|」が上限を超えると失敗する（7514.6＋2500＝10014.6＞10000）。これは仮想ビューポートで物理ピボットを原点へピン留めするかの条件で、設定の説明（ja.po 195行「これを超えると物理ピボットが原点へ固定されます」）と一致する。一方、標準描画の書き込み（`TryResolveUnityPivotFrom`、1947行）には距離の上限が無く、ピン留めしない（UB-022で記録した「標準描画にはピン留めの概念が無い」とも一致）。`IsPositionRepresentable`のコメント（885行）も「falseのとき物理ピボットを原点へピン留めする」で、標準描画では成り立たない
- 分かったこと（テスト・文書）: 既存テスト`SceneViewRenderContextCacheTests.TryRecenterPivot_WithinSafeZoneNeverPinsAndTracksBothCoordinates`はRadial（仮想ビューポート）だけを確認する。Docsに実座標圏（視点）の定義は無い（grep）
- 過去の判断との関係: 検証結果74（UB-022）の「float警告の判定は正しい」はUnity pivot z=1e12（10,000mを大きく超える）のときの判断で、今回の境界の内側の帯には当てはまらない
- 決定（2026-09-15 17:14、技術判断）: 仮想ビューポートの判定（ピン留めと同じ条件）は変えない。標準描画では、Overlayの「Unity:」行に出すカメラ位置（警告文の「この位置」）で10,000mと比べる
- 修正内容: `IsPositionRepresentable`で、基準カメラ（Observer）の判定の後、標準描画（`!UsesVirtualViewport`）では`TryGetCameraPosition`の原点からの長さが`ResolveCameraPivotFloatLimit`（標準10,000m）を超えないかで返す。仮想ビューポートは従来どおり`TryResolveNativeGizmoPivot`。要約コメントを「実座標圏（視点）の内側で表現できるか」に、「falseのときピン留め」の説明を仮想ビューポートに限定した（`SceneViewViewportController.cs` SHA256 `F7E83B98…`→`E088090A…`、退避`scratchpad/SceneViewViewportController.before-ub047.cs`）。呼び出し元の`BuildPrecisionWarning`は変えていない
- 検証方法: テストだけ先に追加して修正前の製品コードで`Omni.Logical.SceneViewViewportControllerTests` **8 PASS / 1 FAIL**（`IsPositionRepresentable`、150行: カメラ約9713mで`false`。前提の`TryMoveCamera`成功・cameraDistance＞2000は通過）→修正後**9/9 PASS**。Unityコンパイル`error CS`0件、変更ファイルの警告0件。`SceneViewRenderContextCacheTests` 35/35（Radialの`TryRecenterPivot_WithinSafeZoneNeverPinsAndTracksBothCoordinates`を含む）、`OmniSceneOverlayTests` 8/8、`OmniApproachDriverTests` 25/25、`OmniL10nTests` 11/11、回帰ゲート130/130・44/44。**実機（入力なし、17:20）**: テストとリロードの後も同じ姿勢（pivot=(-2764.49,47.61,6987.48)、cameraDistance=2500）で、Overlayは「Unity: (-4.79e3, 8.26e1, 8.45e3)」の直後が「Navigator: ready」になり警告の行が消えた（撮影`ub047fix-after-9713m.png`。修正前の同じ姿勢は`wheelout-after.png`・`floatwarn-now.png`）
- 外側の確認（実機、17:25〜17:26）: 17:21は利用者の操作（最終入力から約10秒）を検出して中止し、無操作60秒を待ってから、ホイールを1ノッチずつ3回離した。カメラは約10,093m→10,475m→10,859m（pivotと視線から計算）で、撮影`ub047fix-wheel-1.png`（Unity: (-5.13e3, 8.84e1, 8.69e3)）・`ub047fix-wheel-3.png`（(-5.81e3, 1.00e2, 9.17e3)）の両方で警告が出た。正本と毎回一致、Omniの警告・例外0件（増えたEditor.logはAsset Pipelineの更新とUnityのライセンス照会の2行だけ）
- Regression test: `Omni.Logical.SceneViewViewportControllerTests.IsPositionRepresentable`（標準描画でカメラが内側・|pivot|＋カメラ距離が上限超えの帯でtrue、外側でfalse）

### UB-046 `Omni.Logical.Transform`の警告・確認ダイアログの文言にコード上の完全修飾名が入り、文が壊れる
- 発見: 2026-09-15 16:58（UB-045の範囲を調べる途中、コードで確認）
- 対象Scene: 全Scene（`Omni.Logical.Transform`を使うオブジェクト）
- 対象機能: `Assets/Omni/Core/Runtime/Logical/Transform.cs`の`OmniL10n.Tr`原文3件（876〜879行: Transformが別経路で書き換えられた警告、1478〜1480行: 親にLogical Transformが無いときの確認ダイアログ、1859〜1863行: 実座標圏（物体）外でUnity Transformを動かしたときの警告）
- Severity: Low（意味はおおよそ読めるが、利用者向けの文にコードの名前空間が混ざり、1859〜1863行は「the Inspector's Logical global::UnityEngine.Transform」と文として壊れている。確認ダイアログは利用者が必ず読む）
- 状態: Fixed(Unverified)（2026-09-15 17:02。コード・テストで確認、実画面のダイアログ・警告は未観測）
- 再現手順: 英語設定で、親に`Omni.Logical.Transform`が無いオブジェクトへ`Omni.Logical.Transform`を追加する（1478行の確認ダイアログ）。日本語設定でも、原文がja.poと一致しないので同じ英文が出る（UB-045の仕組み）
- Expected: 同じファイルの他の文言（1249・1262・1271・1330行の「LogicalTransform」「Transform」）と同じ呼び方の、読める文。日本語設定ではja.poの訳（1850・1865・1877行）が出る
- Actual（コード）: 「The parent object has no Omni.Logical.Transform.\nAttach Omni.Logical.Transform up to the root?」、「'{0}''s global::UnityEngine.Transform was modified … Omni.Logical.Transform must be the sole writer of the global::UnityEngine.Transform.」、「… the Unity global::UnityEngine.Transform is not the source of truth … via the Inspector's Logical global::UnityEngine.Transform.」
- 分かったこと（git）: 3件とも`a49f0afd`（09-09、591ファイルの変更）で今の文言になった。ja.poは同じコミットで変わっていない。仮説: 型名の一括置換が文字列リテラルの中まで及んだ
- 修正内容: 3文言（7行）を、同じファイルの他の文言とja.poのmsgid（1850・1865・1877行）と同じ「LogicalTransform」「Transform」「Logical Transform」へ戻した（`Transform.cs` SHA256 `27C834AA…`→`FD20AB0E…`、退避`scratchpad/Transform.before-ub046.cs`）。コードの型名・処理は変えていない
- 検証方法: UB-045と同じテスト`OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`が修正前に3件とも検出（10 PASS / 1 FAIL）→修正後11/11。Unityコンパイル`error CS`0件、`Transform.cs`の警告0件、回帰ゲート130/130・44/44
- 残る確認: 実画面での表示（親にLogical Transformが無いオブジェクトへ追加したときの確認ダイアログなど）。シーンを変える操作なので未実施（未検証項目20）
- Regression test: `OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`（Tr原文がja.poにあること＝完全修飾名が入って原文が変われば検出される）

### UB-045 移動拒否の警告「[Omni] Viewport rebuild」が日本語設定でも訳されず英語で出る
- 発見: 2026-09-15 16:47（UB-043の実機確認後、状態バーの警告の出所を調べる途中）
- 対象Scene: 全Scene（16:43のテスト実行中の警告で観測）
- 対象機能: `SceneViewViewportController.LogViewportReconstructionJump`（1686行の`OmniL10n.Tr`）／`Assets/Omni/Core/Localization/ja.po`
- Severity: Low（警告の意味は英語でも読める。ただし日本語UIの中でこの警告だけ英語になり、翻訳漏れに見える。移動の拒否は利用者が不具合を疑う場面（UB-008）で出る）
- 状態: Verified（2026-09-15 17:03、テストの修正前Fail／修正後Pass、実出力で日本語を確認。一度も訳されていない110件は別の作業として残す）
- 再現手順: 移動の差分が上界を超えて拒否される状況（例: `SceneViewRenderContextCacheTests`の暴走差分のケースを実行）で、日本語設定のEditor.log／Consoleの警告を見る
- Expected: ja.poにある訳のとおり`原点からのLogicalPivot距離: before=…m → after=…m`で出る
- Actual: `Pivot distance from origin: before=0m → after=0m`と原文のまま出る（Editor.log 基準9947170以降875〜880行。`拒否（上限超過のため未適用）`は別の`Tr`なので訳される）
- 分かったこと（git・コード）: コードの原文は`Pivot distance from origin`、ja.poのmsgid（1337行・3120行）は`LogicalPivot distance from origin`で一致しない。`OmniL10n.Tr`は訳が無いと原文を返す。原文は`a49f0afd`（09-09「Logical 128-bit移行とSaturn精度モデルを実装」）で変わり、ja.poは追随していない。作業ツリーのja.poには未コミットの差分（6行、本ログの成果ではない）があるが、このmsgidには触れていない
- 範囲（2026-09-15 16:55、読み取りのみのスクリプト`scan_l10n_missing.py`で照合）: `Tests`を除く`Assets/Omni`の`.cs`で、`OmniL10n.Tr`／`TrCtx`（第2引数）／`TrContent`に渡す文字列リテラル939件のうち**129件がja.poに無い**。うち**13件は原文が変わってja.poが追随していない**もの（近いmsgidあり: `TryMoveLogicalCamera`→`TryMoveCamera`の3件、`LogicalPivot`→`Pivot`、`LogicalNearClip`→`NearClip`、`Decal Projector {2}`の追加、`{0:G4}`→`{0}`、`Transform.cs`の3件は原文に`Omni.Logical.Transform`／`global::UnityEngine.Transform`という完全修飾名が混入、ほか）。**116件は一度も訳されていない**（`OmniInvariantMonitor.cs` 40件＝不変条件名「Stable without input」等を含む、`HlslRewriteRules.cs` 15件、`OmniShaderPipelineValidator.cs` 10件など27ファイル）
- 分かったこと（テスト）: `OmniL10nTests`の10テストは切替・フォールバック・書式の確認で、原文とmsgidのずれを検出するテストは無い
- 並行セッションとの関係（git）: 作業ツリーのja.poの未コミット差分（3か所）は、向き変更の警告の新文言、`SCALESPACE_`→`OMNI_`、`[ScaleSpace]`→`[Omni]`で、並行セッションもmsgidの追随を行っている。`qa/`には記載が無い。ja.poの最終書き込みは10:39:55、`qa/`の最終更新は13:59で、今は編集されていない（2回の照合でmsgid件数が1099→1103に変わったのは`msgctxt`の扱いを直した解析の変更による）
- 決定（2026-09-15 16:58、技術判断）: 原文が変わってja.poが追随していない13件のうち、`Transform.cs`の3件は原文側が壊れているのでUB-046として原文を直す（直せばja.poと一致する）。残り10件は、ja.poのmsgidを今の原文へ合わせ、原文の内容が変わった分（例: `Decal Projector {2}`の追加）だけ訳も直す。一度も訳されていない116件は訳文を新しく書く別の作業なので、この修正に含めない。ja.poの並行セッションの差分3か所には触れない
- 分かったこと（未使用msgidの照合）: ja.poのmsgid 1102件のうち343件はコード中のどの文字列リテラルとも一致しない（変数・属性などで渡すものを含むと考えられる）。「使われないmsgidが無い」ことをテストにするのは誤検出が多く適さない
- 根本原因: `a49f0afd`（09-09）で原文（`TryMoveLogicalCamera`→`TryMoveCamera`、`LogicalPivot`→`Pivot`、`LogicalGeneration`→`Generation`など）が変わったが、ja.poのmsgidは直されず、`OmniL10n.Tr`が一致する訳を見つけられず原文を返していた。原文とja.poのずれを検出するテストが無かった
- 修正内容: ja.poの10項目のmsgidを今の原文へ合わせ、内容が変わった分だけ訳も直した（`Decal Projector {2}件`・`: {0}`の追加、`{0:G4}`→`{0}`、`TryMoveCamera`、`NearClip*`、`原点からのPivot距離`、`Generation={6}`）。`Transform.cs`の3件はUB-046として原文側を直した。並行セッションのja.poの差分3か所は残した（git diffで確認）。ja.po SHA256 `3AC47A56…`→`84806F76…`、退避`scratchpad/ja.before-ub045.po`
- 再発防止: テスト`OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`を追加。`Tests`を除く`Assets/Omni`の`.cs`で`OmniL10n.Tr`／`TrContent`の第1引数・`TrCtx`の第2引数の文字列リテラル（`+`連結を結合、エスケープのまま）が、ja.poのmsgidか許可リスト`Assets/Omni/Core/Editor/Manager/Tests/OmniL10nUntranslatedSourceLiterals.txt`（今は一度も訳されていない110件）にあることを確かめる。原文を変えてja.poを直し忘れた場合と、新しい原文を訳さずに足した場合に失敗する。訳を足したら許可リストから消す
- 検証方法: テストと許可リストだけ先に追加して、修正前のja.po・製品コードで`OmniL10nTests` **10 PASS / 1 FAIL**（検出13件＝Pythonの照合と同じ）→修正後**11/11 PASS**。Unityコンパイル`error CS`0件、変更ファイルの警告0件。`OmniSceneOverlayTests` 8/8、回帰ゲート`run-galaxy-interaction-regression-tests` **130/130**、`run-interaction-stage-tests` **44/44**、`SceneViewRenderContextCacheTests` 35/35。**実出力**: 同じテストが意図して出す棄却の警告で、修正前（16:43）は`Pivot distance from origin: before=0m → after=0m`と原文のままだった行が、修正後（17:03）は`原点からのPivot距離: before=0m → after=0m`と訳されて出た
- 残る影響: 一度も訳されていない110件（`OmniInvariantMonitor.cs`の不変条件名「Stable without input」など）は、日本語設定でも英語で出る。訳文を新しく書く作業で、本Bugの修正には含めていない（許可リストに明示）
- Regression test: `OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`

### UB-044 標準描画でフレーミングの大きな移動が拒否され、論理位置がカメラから取り残される
- 発見: 2026-09-15 15:56〜16:00（UB-041の補間の長さの計測中）
- 対象Scene: LogicalTransform（標準描画、RadialCamera未選択）
- 対象機能: `SceneViewViewportController.AbsorbViewportDelta`の標準描画の分岐と、Unity標準のフレーミング（HierarchyのF／ダブルクリック）
- Severity: High（座標の正本であるLogicalの位置が、実際のカメラ位置と食い違ったまま残る。Overlayの論理位置の表示・位置欄の入力・論理基準の操作が誤った位置から計算され得る）
- 状態: Verified（2026-09-15 16:19、報告の手順で。16:34に段2（暴走deltaを拒否したときの一致）も単体テストで確認）
- 再現手順（2回、UB-041の修正の有無で同じ）: 5mをフレーミングした姿勢（pivot=(0,0,5)、size=0.866）から、Hierarchyで「5000m」をダブルクリック→「5m」をダブルクリック
- Expected: 標準描画ではLogical位置とUnity位置が一致したまま（ピン留めしていない）
- Actual: 5000mのダブルクリックで物理pivotが一度に(0,0,5)→(0,0,5000)へ動き、Consoleに「[Omni] Viewport rebuild: |delta|=4995 … bound=15.0043 拒否（上限超過のため未適用）」。続く5mへの補間中にも「|delta|=31.34（修正前の版）／36.66（試みの版）… 拒否」と「Stable without input」（Logical camera moved 13.2m／11.3m with no input）。撮影ではOverlayの「Unity: (-1.52e0, 2.62e-2, 6.09e0)」に対し論理位置Zが-3.47e1（15:56）→-4.59e1（16:00）と食い違いが広がった（`u41m2-after.png`）
- 根本原因（コードで確定、観測と一致）: `AbsorbViewportDelta`は1フレームの移動上界（`TryResolveCameraMoveBoundMetres`、cameraDistance 1.88のとき約15m）を超える差分を拒否し、正本`state.Pivot`を動かさない（4176〜4202行）。仮想ビューポートではその後`ApplyViewportPhysicalState`で物理pivotを正本から書き戻すので表示と正本は一致したままだが、標準描画の分岐（4224〜4229行）は`RecordViewBasis(state, currentPivot, …)`で動いた後の物理pivotを次の比較基準にするだけで書き戻さない。拒否した分は二度と正本に入らず、食い違いが残り、跳ぶたびに積み上がる。上界のコメントの想定は「Native速度の抑止漏れによる数百万m規模の暴走delta」へのバックストップで、標準描画のUnity標準のフレーミングの正当な大きな移動は想定されていない
- A/B: UB-041の修正の試み入りの版（15:56）とUB-041修正前の版（`CC6BEAAC…`、16:00）で同じ手順・同じ拒否・同じ食い違い＝UB-041の試みとは無関係で、修正前からある
- 関連: UB-008（再コンパイル直後の最初のHierarchyダブルクリックで同じ署名の「Viewport rebuild … 拒否」）の原因の候補。UB-041（同じ補間中の誤警告）、UB-043（大きな対象のフレーミング）。※この実行では5000mのフレーミングでsizeが変わらずpivotだけが動いた（15:54はsizeも補間された）。BRGが5m・5000mを所有していた（`scene-navigation-state` brgOwned=2）ためUnity標準のBoundsが変わった可能性（未確認）
- 分かったこと（一時テストで観測、16:08）: 隠しSceneViewで補間ありの`LookAt`の直後に`sceneView.pivot`のsetterを呼ぶと、位置の補間だけが止まり値と目標がそろい、sizeの補間は続いた。同じpivotで`LookAt`すると位置は補間せずsizeだけ補間した。sizeのsetterはsizeの補間を止めた（Unity同梱XMLには`value`／`target`の説明しか無く、setterが補間を止めるかは書かれていないため観測で確認。一時テストは削除済み）。＝標準描画でも「正本を先に書き、pivotをsetterで一度に置き、同じpivotでsizeだけ補間する」フレーミングができ、補間中にpivotが動かないので本Bugの拒否が起きない。
- 現在の状態: 本体UnityのScene Viewは論理位置が実際のカメラから約52mずれている（未復旧）
- 修正内容（2026-09-15、段1）: 標準描画のF（`FrameSelectionShortcut`）とHierarchyのF／ダブルクリック（`OnBeforeSceneGui`の`ExecuteCommand "FrameSelected"`）も、Unity標準のフレーミングではなくOmniの論理F（`FocusSelection`）へ通す。`FocusSelection`のnavigation target（Rendererの外形／LogicalTransform）の経路から`UsesVirtualViewport`の条件を外し、`FrameSelection`の最後を「仮想ビューポートは従来の`LookAt(Vector3.zero, …)`、標準描画は`CommitCameraState`でpivotを正本から一度に置いてから`LookAt(sceneView.pivot, …, newSize, …, false)`でsizeだけ補間」に分けた。根拠: 一時テストで、pivotのsetterは位置の補間だけを止めsizeの補間は続くことを観測（上記）。これで補間中にpivotが動かず、`AbsorbViewportDelta`の拒否が起きない。仕様（`DevelopmentDocs/SceneViewNavigation.md` 18行の「同じ対象への繰返しは近距離・全体表示の切替」）もこの経路の挙動
- 検証方法: テストだけ先に追加して修正前の製品コード（`CC6BEAAC…`）で`SceneViewViewportControllerTests` **6 PASS / 2 FAIL**（`FrameSelectionShortcut`: `sceneView.FrameSelected()`が残る、`OnBeforeSceneGui`: `UsesVirtualViewport`の条件が残る）、`OmniApproachDriverTests` **22 PASS / 1 FAIL**（標準描画で`FrameSelection`を通らずフレーミング対象がnull）→修正後（`0A013D13…`）**8/8**・**23/23**。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130**、`run-interaction-stage-tests` **44/44**、`OmniSmallScaleNavigationTests` **30/30**、`error CS`なし・変更ファイルの警告0件。**実機A/B（同じ手順）**: 修正前（16:00）は「Viewport rebuild … |delta|=4995 … 拒否」と論理Z -45.9（Unity Z 6.09）→修正後（16:19）はViewport rebuild 0件、Overlayの論理位置とUnity位置が一致（5000m→5mの後 Unity=(-0.773, 0.0133, 5.56)＝論理、撮影`u44fix2-overlay-after.png`）
- 修正内容（段2、2026-09-15 16:33）: `AbsorbViewportDelta`の標準描画の分岐で、差分を棄却したときは`TryResolveUnityPivotFrom(state.Pivot)`→`WritePhysicalPivot`で物理pivotを正本の写しへ戻す（基準も記録される）。棄却していないときは従来どおり`RecordViewBasis`。仮想ビューポートが`ApplyViewportPhysicalState`で書き戻すのと同じく「物理ピボットは常に正本の写し」を保つ。
- 検証方法（段2）: テストだけ先に追加して修正前（`0A013D13…`）で`SceneViewRenderContextCacheTests` **34 PASS / 1 FAIL**（標準描画で約300万mの暴走deltaを棄却した後、物理pivot=(2809532, -1008643, 495396)が正本(0,0,0)から約302万m取り残された）→修正後（`F2A8C60E…`）**35/35**。`SceneViewViewportControllerTests` 8/8、`OmniApproachDriverTests` 23/23、`OmniInvariantMonitorTests` 19/19、`OmniSmallScaleNavigationTests` 30/30、回帰ゲート**130/130**・**44/44**、`error CS`なし・変更ファイルの警告0件。実機で暴走deltaを安全に起こす手段が無いため、段2の実機は未確認。
- 残る課題: (1) 上限を超えるフレーミングでpivotを視線の後ろへ逃がすため大きな対象が中心に来ない（UB-043、利用者の判断は中心を保つ） (2) 段2の実機での確認（暴走deltaを再現する安全な手段が無い）
- Regression test: `SceneViewViewportControllerTests.FrameSelectionShortcut`（標準描画でreturnする条件・`sceneView.FrameSelected()`・`UsesVirtualViewport`を含まず`FocusSelection`を呼ぶ）、`SceneViewViewportControllerTests.OnBeforeSceneGui`（FrameSelectedコマンドは`UsesVirtualViewport`の条件なしで`FocusSelection`）、`OmniApproachDriverTests.FocusSelection_StandardViewportFramesTargetAndKeepsPhysicalPivotOnCanonical`（標準描画で`FrameSelection`を通り、物理pivotが正本の写し）、`SceneViewRenderContextCacheTests.RunawayDelta_StandardViewport_RejectedAndPhysicalPivotReturnsToCanonical`（段2: 標準描画で暴走deltaを棄却しても正本は動かず、物理pivotが正本の写しへ戻る）

### UB-043 標準描画で大きな対象をフレーミングすると中心に来ず、到着点が毎回変わる
- 発見: 2026-09-15 15:05〜15:07（UB-041の修正の実機確認中）
- 対象Scene: LogicalTransform（標準描画、RadialCamera未選択）
- 対象機能: Unity標準のフレーミング（Scene ViewのF、HierarchyのF／ダブルクリック）と`SceneViewViewportController.ClampCameraDistance`
- Severity: Medium（大きな対象へFで寄っても対象が画面の端に寄り、同じ操作でも毎回違う位置に着く。操作はできる）
- 状態: Verified（2026-09-15 16:46、単体テストの修正前Fail／修正後Pass、回帰ゲート、実機A/B）
- 再現手順（3回観測、出発はいずれも5mをフレーミングした同じ姿勢 pivot=(0,0,5)・size=0.866）: Hierarchyで「5000m」をダブルクリック
- Expected: 選択した球（中心(0,0,5000)、半径1000m）が画面中央に来て、同じ操作なら同じ位置に着く
- Actual: フレーミング後のpivotは14:39（UB-041修正前）(-158.03, 2.72, 3310.45)、15:05（修正後）(-114.53, 1.97, 3248.76)、15:07（修正後）(-215.56, 3.71, 3514.08)で、いずれも中心から1.5〜1.8km離れ、互いに最大約280m違う。cameraDistanceは3回ともちょうど2500、sizeは1154.37。撮影では球が画面の左端に写る（`u41-after-dclick-5000m.png`、`u41fix-after-dclick-5000m.png`、`u41fix-repeat-5000m.png`）
- 分かったこと（コードと計算）: 標準描画のカメラ距離の上限`ResolveCameraDistanceSafeCeiling`は`FloatLimit` 10000m×`CameraDistanceLimitRatio` 0.25＝2500m。`TryResolveCameraDistanceClamp`は距離が2500×1.01を超えるとsizeを縮め、Eyeを保つよう論理Pivotを「超えた距離ぶん手前」へ動かす。`ClampCameraDistance`（Layoutごと）が標準描画では`WritePhysicalPivot`（`sceneView.pivot`のsetter）でpivotを書き直す。Unityの補間の途中のEyeから補正するため、到着点が補間のどの時点で上限を超えたかで変わる。上限そのものは、ホイールでsizeが9.9e8まで育って表現不能→原点ピン留めの連鎖を起こした不具合への対策として意図された設計（コード中のコメント）
- 否定された仮説: 「補間と上限の書き直しが競合して補間が長引き、UB-041の修正が時間切れになる」は、上限にかからない方向でも時間切れが起きたため否定（UB-041の詳細を参照）。本Bugは中心に来ない・到着点が変わることに限る
- 決定（2026-09-15、利用者の判断）: 上限にかかるフレーミングでは「対象の中心をpivotに保ち、距離だけ上限まで近づける」。ホイールのズームアウトなど同じ上限を通る他の経路への影響は、コードとテストを読んで範囲を決める。
- 仕様の判断が要った点（利用者が(b)を選択）: 上限にかかるフレーミングで (a) 今のまま「Eyeを保って距離だけ縮める」（中心に来ない）(b)「対象の中心をpivotに保ち、距離だけ上限まで近づける」（中心に来るが対象が画面からはみ出す）(c) その他（上限を超える対象だけ補間なしで一度に置く等）のどれにするか
- 根本原因（2026-09-15 16:40、テストで確定）: UB-044の修正後、標準描画のフレーミングは論理F（`FrameSelection`）を通る。`FrameSelection`は望む距離が上限`safeCeiling`（2500m）を超えると、距離を上限へ縮めたうえで、超過分（望む距離−上限）だけ論理pivotを視線の後ろ（`viewBackward`）へずらしていた。これは仮想ビューポートでEyeを望む位置に保つための処理で、標準描画ではpivotが対象の中心から超過分だけ離れる（テストの半径1000m・中心(0,0,5000)の球で中心からのずれ2001.28m）。UB-044の修正前に到着点が毎回違ったのは、Unity標準の補間の途中から`ClampCameraDistance`が補正していたため（上の「分かったこと」）
- 修正内容: `FrameSelection`で上限を超えたとき、仮想ビューポートは従来どおり超過分全体をpivotのずらし量にする。標準描画は新しい`TryResolveStandardFrameOutsideExcess(diameter, safeCeiling)`で、「半径＋Near Clipの余白（`RadialFixedCameraNearClip`×`NearFrameMinimumNearClipClearanceRatio`＝0.03125m）」が上限を超える分だけを返す。通常は0で、pivotは対象の中心のまま距離だけ上限2500mになる。上限が半径より小さい巨大な対象だけ、カメラが対象の内側に入らない最小の分pivotを後ろへ逃がす。共通の`OmniNavigationMath.TryResolveCappedApproachDistance`とホイール接近は変えていない（`SceneViewViewportController.cs` SHA256 `F2A8C60E…`→`F7E83B98…`、退避`scratchpad/SceneViewViewportController.before-ub043.cs`）
- 検証方法: テストだけ先に追加して修正前の製品コードで`OmniApproachDriverTests` **23 PASS / 1 FAIL**（`FocusSelection_StandardViewportOverCeilingKeepsTargetCentre`: 中心からのずれ2001.28m、許容0.001m）→修正後**25/25 PASS**（ヘルパーのテスト`TryResolveStandardFrameOutsideExcess`を追加）。Unityコンパイル`error CS`0件、変更ファイルの警告0件。`OmniNavigationMathTests` 90/90、`Omni.Logical.SceneViewViewportControllerTests` 8/8、`Omni.Logical.SceneViewRenderContextCacheTests` 35/35、`OmniInvariantMonitorTests` 19/19、回帰ゲート`run-galaxy-interaction-regression-tests` **130/130**、`run-interaction-stage-tests` **44/44**。**実機（実OS入力、利用者の無操作を確認、16:45〜16:46）**: 修正前と同じ手順（5mをフレーミングした姿勢からHierarchyで「5000m」をダブルクリック）で、修正前はpivotが中心から1.5〜1.8km離れ毎回違ったのに対し、修正後は2回（間に5mへ戻す）ともpivot=(0,0,5000)・size=1154.37・cameraDistance=2500で同一。正本の写し`omniLastUnityPivot`と一致（`pivotMinusOmniBasis=0`）、補間は5秒以内に完了。撮影`u43fix-after-dclick-5000m-1.png`で球全体が画面中央に写る。計測中にEditor.logは増えず、警告・例外0件
- 残る影響: 距離は上限2500mのままなので、半径が大きい対象ほど画面からはみ出す（利用者が選んだ(b)の既知の結果）。Scene ViewのFキー（`FrameSelectionShortcut`→`FocusSelection`）も同じ`FrameSelection`を通り、16:54の実機（5mの姿勢→Hierarchyで5000mを1回クリック→Scene Viewのタブ→F）でダブルクリックと同じpivot=(0,0,5000)・size=1154.37・cameraDistance=2500、正本と一致、警告・例外0件を確認（撮影`u43fix-after-f-5000m.png`）
- Regression test: `OmniApproachDriverTests.FocusSelection_StandardViewportOverCeilingKeepsTargetCentre`（標準描画で上限を超える球のpivotが中心から0.001m未満）、`OmniApproachDriverTests.TryResolveStandardFrameOutsideExcess`（上限＞半径＋余白で0、上限＜半径で外に出る分、直径0で失敗）
- 関連: UB-041（補間中の誤警告）、UB-042（標準描画のF）、UB-044（標準描画のフレーミングを論理Fへ）

### UB-042 標準描画のScene ViewでFキーが効かない
- 発見: 2026-09-15 14:43（UB-041の影響範囲を確かめる途中）。14:51に一時診断で経路を確定
- 対象Scene: 全Scene（LogicalTransformで観測）。RadialCamera未選択の標準描画のScene View
- 対象機能: Scene ViewのFキー（`SceneViewViewportController.FrameSelectionShortcut`、`[Shortcut("Omni/Frame Logical Selection", typeof(SceneView), KeyCode.F)]`）
- Severity: High（Unityで最も基本的な視点操作が、既定の標準描画では常に効かない。Hierarchy上のFやダブルクリックでは動くので回避はできる）
- 状態: Verified（2026-09-15 14:58、単体テストの修正前Fail／修正後Pass、回帰ゲート、実機A/B）
- 再現手順（実OS入力、2回）:
  1. RadialCameraを選ばない標準描画のScene ViewでLogicalTransformを開き、Hierarchyで「5m」を選択
  2. Scene Viewのタブをクリックしてフォーカスし、Fを押す
- Expected: 選択対象（5m）へフレーミングする（`DevelopmentDocs/SceneViewNavigation.md` 18行「FまたはHierarchyダブルクリック｜選択対象をフレーミングします」。Radialに限る記述は無い）
- Actual: 視点が一切動かない。F前後の`sceneview-animation-state`は完全に一致（pivot=(-158.03, 2.72, 3310.45)、size=1154.37、cameraDistance=2500）。Consoleにも何も出ない（撮影`u41-after-f.png`・`u41-diag-after-f.png`）
- 分かったこと（観測）: 一時診断で、Fに割り当てられた修飾キーなしのショートカットは`Omni/Frame Logical Selection`（Scene View文脈）と、Unity標準の全体ショートカット`Main Menu/Edit/Frame Selected in Window under Cursor`など（プロファイルDefault）。Scene Viewにフォーカスがあるとき、Fは`ShortcutController.HandleKeyEvent`→`Trigger.ExecuteShortcut`からOmniの`FrameSelectionShortcut`だけを実行した（`context=SceneView focused=SceneView virtual=False`）。この関数は`!UsesVirtualViewport(sceneView)`で何もせず戻るため、Unity標準のフレーミングも行われない
- 分かったこと（git）: この条件は導入時（`b71c597a`、08-31、旧`SceneViewLogicalViewportController.FrameLogicalSelectionShortcut`）からある＝標準描画のFは導入時から効かなかった可能性が高い（当時の実機の記録は未確認）。契約テスト`OmniNavigationMathTests`はショートカットの位置を目印に使うだけで、この条件は固定していない
- 仮説（未検証）: Omniの文脈付きショートカットが同じFの全体ショートカットより優先されるので、Omniが標準描画でもFを処理する（例: 論理Fへ任せる、またはUnity標準の`sceneView.FrameSelected()`相当を行う）必要がある。どちらにするかは、標準描画の`FocusSelection`の経路（非仮想でも`CommitCameraState`で正本から物理ピボットを作る）とUB-041（標準描画のフレーミング補間中の誤警告）の直し方と合わせて決める
- 一時診断: `SceneViewViewportController.cs`の`FrameSelectionShortcut`先頭へのログ1行と、一時ファイル`Assets/Omni/Core/Editor/Diagnostics/Ub041TempShortcutProbe.cs`。計測後に退避ファイル（SHA256 `7B5B1A12…`）から戻し、一時ファイルを削除した
- 修正内容: `FrameSelectionShortcut`の前提条件（フォーカス・テキスト編集・hotControl・飛行・テキスト入力）はそのままにし、標準描画（`!UsesVirtualViewport`）では何もせず戻る代わりに`sceneView.FrameSelected()`（Unity標準のフレーミング）を行う。**※UB-044の修正（16:15）で、標準描画でもUnity標準ではなく論理F（`FocusSelection`）を呼ぶ形に置き換えた（Fが効くことは保たれ、16:19の実機で5000m→5mのフレーミングを確認）。**仮想ビューポートでは従来どおり`TryBeginFocusKeyInvocationForTesting`→`FocusSelection`（論理F）。標準描画でHierarchyのF／ダブルクリックが通るUnity標準のフレーミングと同じ結果にそろえた（一時診断で除去を確認した後、SHA256 `7B5B1A12…`の版に対して修正）
- 検証方法: テストだけ先に追加して修正前の製品コードで`SceneViewViewportControllerTests` **6 PASS / 1 FAIL**（`FrameSelectionShortcut`、103行: 標準描画でreturnする条件が残っている）→修正後**7/7 PASS**。Unityコンパイルで`error CS`なし、変更ファイルの警告0件。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**、`run-interaction-stage-tests` **44/44 PASS**。**実機A/B（実OS入力、利用者の無操作を確認）**: 同じ手順（Hierarchyで5m選択→Scene Viewのタブ→F）で、修正前（14:43・14:51）は視点が一切動かず、修正後（14:58）は5mへフレーミング（pivot=(0,0,5)、size=0.866、cameraDistance=1.8755＝Hierarchyダブルクリックで5mをフレーミングしたときと同じ値、撮影`u42-after-f.png`）
- 残る影響: 修正後のScene ViewのFでも、UB-041の誤警告「Stable without input」（入力なしで83.9m移動、経路=None）が出る。UB-041として別に直す
- Regression test: `SceneViewViewportControllerTests.FrameSelectionShortcut`（標準描画でreturnする条件を含まない／`if (!UsesVirtualViewport(sceneView))`の後に`sceneView.FrameSelected();`／論理Fの`FocusSelection(sceneView);`はその後）

### UB-041 標準描画でHierarchyダブルクリックのフレーミング中に「Stable without input」誤警告
- 発見: 2026-09-15 14:31（UB-007の再現手順の途中）
- 対象Scene: LogicalTransform（Galaxyから切り替えた直後。RadialCamera未選択の標準描画、経路Native）
- 対象機能: Hierarchyのダブルクリック（Unity標準の"FrameSelected"コマンド）／`OmniInvariantMonitor.EvaluateInputlessCameraStability`
- Severity: Low（視点の移動・選択・輪郭は正常。ただし利用者が最初に行う基本操作でConsoleに黄色の警告が出て、不具合と誤解させる）
- 状態: Verified（2026-09-15 16:29、単体テストの修正前Fail／修正後Pass、回帰ゲート、実機A/B）
- 番号: 並行セッションの`qa/state.json`がUB-024〜UB-040を使っているため、重ならないUB-041とした
- 再現手順（2回とも再現）:
  1. `open-galaxy-scene`→`open-logical-transform-scene`
  2. Hierarchy（利用者のレイアウトに無いのでCtrl+4で一時表示）を全展開
  3. Camera配下の「5m」をダブルクリック
- Expected: 対象へのフレーミングは利用者の操作による移動なので、不変条件の破れにしない
- Actual: Scene Viewは5m（pivot=(0,0,5)、size 0.4617→0.8660、回転は不変）へ寄り、選択輪郭も表示された（撮影`u7-after-dclick.png`）。Consoleに「[Omni] 不変条件の破れ「Stable without input」を検出しました。」「Logical camera moved 0.1142…m with no input」「Logical=(-0.0016, 0.0062, 0.1499)」「経路=Native / 標準描画（ワープなし）」「cameraDistance=1.016 / 飛行中=False / frame=15」。破れの位置は出発点（z≈0.039）と到着点（z≈6.09）の途中。直前のリロード以降で初めての「Stable without input」。
- 2回目（14:39、`diagnostic-domain-reload`で初回ログの記録を空にした後、対象を5000mに変更）: 同じ破れ「Logical camera moved 460.0555…m with no input」「Logical=(-179.61, 3.09, 430.27)」「経路=None / 標準描画（ワープなし）」「cameraDistance=221.2 / frame=46」。最終姿勢はpivot=(-158.03, 2.72, 3310.45)、size=1154.37、cameraDistance=2500、回転不変、補間終了（撮影`u41-after-dclick-5000m.png`）。視点・選択・輪郭は期待どおりで、誤っているのは監視の判定だけ。※リロードの要求はUnityが背面の間は保留され、QAスクリプトの`focus`（前面化のみ）の直後に完了した。
- 分かったこと（コード）: "FrameSelected"を論理F（`FocusSelection`。`NotifyFocusFrameApplied`で監視の収束待ちを始める）へ置き換えるのは`UsesVirtualViewport`のときだけ（`SceneViewViewportController.cs` 333〜346行、Scene View内のFショートカットも414行で同じ条件）。標準描画ではUnity標準のCommandsGUIが補間付きでフレーミングし、監視への通知が無い。監視の入力判定`IsNativeViewportManipulationInput`（2817行）が数えるのはRMB／MMB／Alt+LMBのドラッグとホイールだけ。
- 影響範囲（14:58、実機）: UB-042の修正後、Scene ViewのF（標準描画）でも同じ破れが出た（「Logical camera moved 83.925…m with no input」「経路=None / 標準描画（ワープなし）」「cameraDistance=2459 / frame=15」）。修正前はScene ViewのFがそもそも効かなかった（UB-042）。
- 仮説（未検証）: 補間の途中フレームが「入力なしの移動」と判定される。UB-010（軸ギズモの補間、通知が一切無い）と同じ種類だが、こちらは"FrameSelected"コマンドという受け口がOmni側にある。
- 修正の試み（2026-09-15 15:01〜15:07、未完了）: 標準描画でOmniが受けるフレーミング操作（Scene ViewのF＝UB-042修正後の経路、HierarchyのF／ダブルクリックの`ExecuteCommand "FrameSelected"`）を補助関数`FrameSelectedInStandardView`へまとめ、`sceneView.FrameSelected()`が成功したときだけ`NotifyFocusFrameApplied`で監視のFocus収束待ち（最大10 Repaint）を始める形にした（コマンド経路は成功時に`Use`してCommandsGUIの二重実行を防ぐ）。テストだけ先に更新して修正前の製品コードで`SceneViewViewportControllerTests` **6 PASS / 2 FAIL**→修正後**8/8 PASS**、`OmniApproachDriverTests` **22/22**、回帰ゲート**130/130**・**44/44**、`error CS`なし・変更ファイルの警告0件。
- 実機の結果: 1回目（15:05、5m→5000mのダブルクリック）は破れ0件。**2回目（15:07、同じ操作）は「Stable without input」の内容が「Scene View camera did not converge after Focus within 10 Repaints」（Logical=(-424.84, 7.32, 935.03)、cameraDistance=495.4、frame=25）に置き換わった**＝補間が10 Repaintより長く、誤警告が別の誤警告に変わっただけ。修正は未完了（収束待ちの上限を増やすのは症状隠しなのでしない）。
- 補間が長引く原因（実機で絞り込み）: 当初は「標準描画のカメラ距離の上限2500m（UB-043）の書き直しが補間と競合する」と推測したが、**否定された**。15:15に上限にかからない方向（5000m→5m、距離は縮む）のダブルクリックで同じ時間切れ（Logical=(-422.86, 7.28, 937.24)、cameraDistance=471.1、frame=68）が起き、15:07の時間切れもほぼ同じ位置で前半の5000m→5mだったと考えられる。一方、上限にかかる15:05の5m→5000mは0件。＝Unity標準のフレーミングの補間そのものが遠→近で10 Repaintより長い。※15:13の1回目はダブルクリックが単クリック扱い（浮動ウィンドウの前面化に1回目のクリックが使われた）でフレーミングされず、Hierarchyにフォーカスがある状態の再試行でフレーミングされた（修正による回帰ではない）。
- 決定（2026-09-15、利用者の指摘「誤警告が出るならそれを直すべき」を受けて）: 下の選択肢はいずれも誤警告を直す方法で違いは実装だけなので、技術判断で(1)系にする。公開APIだけで、監視のFocusの収束待ちの上限をRepaint 10回から、実測したUnity標準のフレーミングの補間の長さに基づく有限の上限へ改める（無期限のSkipにはしない）。上限の値は一時診断で遠→近・近→遠の補間を計測してから決める。
- 修正内容（2026-09-15 16:26、最終）: UB-044の修正で標準描画のフレーミングもOmniの論理F（`NotifyFocusFrameApplied`でFocusの収束待ちを始める経路）を通るようになった。そのうえで監視`OmniInvariantCameraConvergenceState`のFocusの収束待ちだけ、上限をRepaint回数から「開始からの経過時間`FocusMaximumSettlingSeconds`=2.0秒」に改めた（時刻が進まない場合に備えて回数の上限`FocusMaximumObservedRepaints`=600も併用し、無期限にはしない。Lifecycleは従来の10 Repaint）。`Begin(kind, nowSeconds)`／`Observe(hasComparison, stable, nowSeconds)`で時刻を受け取り、呼び出し元は`EditorApplication.timeSinceStartup`を渡す。Focusの時間切れの説明は「… within {1} seconds」。根拠: 一時診断の計測でScene ViewのRepaintは約13〜22msごと、Unity標準の補間はpivotだけで約0.48秒・約37 Repaint、sizeの遠→近は10 Repaint（約0.17秒）でも終わらなかった（2.0秒は約4倍の余裕）。当初の試み（標準描画で`sceneView.FrameSelected()`の後に通知し10 Repaintのまま）は時間切れの別の誤警告になったため取り下げた
- 検証方法: テストだけ先に更新して修正前（段A: 時刻を受け取るが挙動は変えない入口だけ）で`OmniInvariantMonitorTests` **17 PASS / 2 FAIL**（`CameraConvergence_FocusKeepsSettlingForAnimationDurationAndFailsAfterTimeLimit`: 10 RepaintでTimedOut、`CameraConvergenceGate_SettlesWithoutHidingTimeout`: 説明が「10 Repaints」）→修正後**19/19**。`SceneViewViewportControllerTests` 8/8、`OmniApproachDriverTests` 23/23、回帰ゲート**130/130**・**44/44**、`error CS`なし・変更ファイルの警告0件。**実機A/B（同じ手順: Hierarchyで5000m→5m）**: 修正前（16:19）は「Scene View camera did not converge after Focus within 10 Repaints」→修正後（16:29）はEditor.logの増加0バイト（did not converge・Stable without input・Viewport rebuild・例外いずれも0件）、Overlayの論理位置とUnity位置が一致、ステータスバーの警告なし（撮影`u41fix-r2-overlay-after.png`、`u41m2-after.png`）
- Regression test: `OmniInvariantMonitorTests.CameraConvergence_FocusKeepsSettlingForAnimationDurationAndFailsAfterTimeLimit`（Focusは15msごと40 Repaint動いても時間内ならSettling・2回安定でSettled／2.0秒超でTimedOut／時刻が進まなくても600回でTimedOut）、`CameraConvergenceGate_SettlesWithoutHidingTimeout`（Focusの時間切れは「seconds」、Lifecycleは「10 Repaints」）
- 直し方の選択肢（設計の判断が要る、UB-010と重なる）: (1) Focusの収束待ちの上限をRepaint回数ではなく時間で決める (2) Unity内部の補間状態（`m_Position`／`m_Size`の`isAnimating`、公開APIではない）を参照して補間中はSkipする (3) 標準描画のフレーミングを補間なしにする（公開の`SceneView.FrameSelected`は引数なしと`FrameSelected(bool lockView)`だけで補間なしの指定が無いので、Boundsとsizeを自前で計算して`LookAt(…, instant: true)`にする必要がある）。現在の作業ツリーには上記の未完了の修正が入っている（`scratchpad/SceneViewViewportController.before-ub041fix.cs`、SHA256 `CC6BEAAC…`が修正前）

### UB-024 Overlay角度入力のオーバーフローと非有限値が視点変更・Console汚染を起こす
- 発見: QA-20260915-1001の実行中（2026-09-15）。qa/state.json の記録を2026-10-13に統合
- 対象機能: Overlayの角度欄（`onRotationChanged`）、Quaternion生成
- Severity: Medium
- 状態: Verified
- 観測: 角度Xに1e39を確定すると3.402823e38へ飽和し、拒否されずScene Viewを大きく回転させた。NaNを確定するとUIでは拒否されたが、Quaternion.Euler(NaN)のassertionと「TryMoveCamera failed」がConsoleに出た
- 原因（仮説）: onRotationChangedが有限性と表現範囲を検証する前にQuaternion.Eulerを呼んでいる。FloatFieldが入力文字列1e39をfloat.MaxValueへ飽和させる
- 修正: 入力をDoubleFieldで保持し、Quaternion生成の前にdoubleの有限性とfloat表現範囲を検証
- 検証: 修正前は OmniSceneOverlayTests 5/6 通過、修正後は 8/8 通過。Galaxy相互作用回帰 130/130。修正後の実入力（1e39、NaN）は視点不変で、Editor.log差分のassertion・警告・例外・C#エラーは0件
- 証跡: TestResults/UserBugHunt/20260915/ub024-after-fix-1e39-rejected.png、ub024-after-fix-nan-rejected.png
- 次の条件: 完了。関連回帰で再発を監視する

### UB-025 Unity 6.5でEarthToMoonのObject検索APIがCS0618警告を7件出す
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: EarthToMoonHud.cs、EarthToMoonAutomation.cs（Object検索API）
- Severity: Low
- 状態: Verified
- 観測: 修正前のコンパイルで、EarthToMoonHud.cs と EarthToMoonAutomation.cs から CS0618 が7件出た
- 修正: FindAnyObjectByType、または順序非依存の FindObjectsByType へ移行。複数Sceneでは対象Sceneで明示的に絞る
- 検証: 修正後のコンパイルは Tundra 成功、error CS 0、warning CS 0。run-planet-surface-tests 151/151
- 証跡: TestResults/UserBugHunt/20260915/planet-surface-after-console-warning-fix.xml、Logs/Editor.log
- 次の条件: 完了。Unity API更新時のコンパイル警告を継続して監視する

### UB-026 販売用Editor Policyに反するデバッグメニュー2件と旧互換属性18件が製品コードへ再導入された
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: EditorPolicy、Serialization、ShaderGeneration、BRG
- Severity: Medium
- 状態: Verified
- 観測: 修正前の OmniEditorPolicyTests は 2/4。Tools/Omni/Testing メニュー2件と FormerlySerializedAs を検出した。Policy は旧互換属性より前から存在し、現行の Asset・Scene・Prefab で旧シリアライズキーは0件だった
- 修正: メニュー属性だけを削除し、内部保守APIは維持。移行済みの旧互換属性18件を削除
- 検証: Policy 4/4、命名契約 6/6、設定 1/1、Shader Patcher 21/21、Shader Validator 42/42、BRG回帰 56/56
- 証跡: TestResults/UserBugHunt/20260915/editor-policy-before-fix.xml、editor-policy-after-fix.xml、Logs/Editor.log
- 次の条件: 完了。販売用Policyテストで再発を監視する

### UB-027 広範囲の再コンパイルで重複using・Galaxy廃止API・未使用フィールドの警告8種が出る
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: Console（Galaxy、PlanetSurface、LogicalRuntime）
- Severity: Low
- 状態: Verified
- 観測: 広範囲のコンパイルで CS0105 が4件、Galaxy の CS0618 が3件、PlanetSurfaceLod の CS0414 が1件出た
- 修正: 重複 using を削除。Galaxy の依存解決を同一Scene内の順序非依存検索へ移行。常にfalseへ代入され読まれない旧 lock フィールドを削除
- 検証: 修正後の Tundra 成功、warning CS 0、error CS 0、Exception 0。関連の回帰は run-galaxy-interaction-regression-tests と run-planet-surface-tests（件数の記録はない）
- 証跡: Logs/Editor.log
- 次の条件: 完了。次回の全再コンパイルで警告0を再確認する

### UB-028 128-bit Logical移行後の表現不能な境界値とサブナノ表示歪みがEditMode契約に残る
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: Logical精度、Overlay、SceneView、Culling、テスト契約
- Severity: Medium
- 状態: Verified
- 観測: Q95.32 の表現範囲は最大約3.96e28 m、最小量子は2^-32 m。1e29・1e40・2.5e-12 m は表現できない。選択輪郭・Culling・設定のテストが、128-bit 移行前の境界値を保持して失敗していた。最小量子をナノメートル定数で割ると二重に量子化され、約233 pmが0.250 nmと表示された
- 修正: サブナノ自動表示を Logical 正本の十進桁から SI 接頭辞へ整形し、正負とも233 pmを保持
- 検証: 設定 10/10、選択輪郭 22/22、Culling 9/9、長さ書式 10/10。最新の Tundra 成功は過去の warning より後で、最新区間に C# エラー・警告はない
- 証跡: TestResults/UserBugHunt/20260915/full-editmode-0752.xml、culling-debug-before-fix.xml、length-format-after-fix.xml、settings-clipping-after-fix.xml、selection-outline-after-fix.xml、culling-debug-after-fix.xml、Logs/Editor.log
- 次の条件: 完了。残る全EditMode失敗を同じ現行精度契約で分類する

### UB-029 TMP URP ShaderGraphがフォールバックGlyph生成の必須Materialプロパティを欠く
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: TextMeshPro、ShaderGraph、Material、Generator
- Severity: Medium
- 状態: Verified
- 観測: ShaderGraphDedicatedHarnessTests が 7/8 で、TMPのフォールバック生成時に _TextureWidth 欠落の Console Error を再現した。TMP_MaterialManager は、_GradientScale を持つ Distance Field Shader で _TextureWidth・_TextureHeight・_WeightNormal・_WeightBold を無条件に取得する。Lit/Unlit の TMP ShaderGraph は _GradientScale を持つが、上の4件と _FaceDilate を持たなかった
- 修正: Lit/Unlit 両 Graph に TMP 互換の非表示プロパティ5件を追加。専用 Harness で必須6件を明示的に検証
- 検証: TMP Focused Harness 1/1、Shader Pipeline Validator 42/42。修正後の Editor.log 差分で Error・Warning・Exception・_TextureWidth 欠落・Shader error は0件
- 証跡: TestResults/UserBugHunt/20260915/shadergraph-harness-current.xml、shadergraph-tmp-after-fix.xml、shader-pipeline-validator-after-tmp-fix.xml、Logs/Editor.log
- 次の条件: 完了。最終受入時に専用 Harness 全8件を長時間枠で再実行する

### UB-030 SmallScale Navigationテストfixtureが現行の自己中心Radial有効条件を満たさず別経路を検証する
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: テスト契約、SceneView、Radial
- Severity: Medium
- 状態: Verified
- 観測: 現行の自己中心 Radial Scene View は、Overlay表示、設定元 RadialCamera、ExploreFromSceneView を必要とする。旧 fixture は SceneViewMode だけを設定し、30件中22件が失敗した
- 修正: 専用の RadialCamera と現行の状態を fixture へ設定。Q95.32 で表現できない 1e30 を 1e28 へ更新。Bounds 0.01m の固定値と Near を Radial カーブへ結ぶ旧 assert を、hardware near と per-view logical clip の現行契約へ更新
- 検証: 修正後は SmallScale 全30件が成功（UB-031 の記録）
- 証跡: TestResults/UserBugHunt/20260915/small-scale-current.xml、small-scale-final.xml
- 次の条件: 完了。Scene View の有効条件を変えるときは fixture と製品経路を同じ変更で更新する

### UB-031 巨大原点の編集Envelope中心計算が数学的結果は範囲内でも中間和でoverflowする
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: Logical精度、SceneView、Focus
- Severity: High
- 状態: Verified
- 観測: 1e28付近の nano 対象で、(min+max)/4 の min+max の中間値が Q95.32 の範囲を超え、FocusSelection が失敗した
- 修正: 同値の min+(max-min)/2 を倍座標内で先に求めてから2で除算し、中間値を区間内に限定
- 検証: 巨大原点の nano Focus、投影、GPU、Picking を含む SmallScale 全30件が成功
- 証跡: TestResults/UserBugHunt/20260915/small-scale-after-setup-fix.xml、small-scale-final.xml
- 次の条件: 完了。範囲境界の補間では端点の和を作らない

### UB-032 最小尺度のDollyとボタンOrbitが係数先行丸め・残差未使用で距離を累積変化させる
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: SceneView、Navigation、Logical精度
- Severity: Medium
- 状態: Verified
- 観測: 透視 Dolly は 1/1.2f を先に Q95.32 へ変換し、9量子の距離を最近接8量子ではなく7量子へ下方丸めした。ボタン Orbit はドラッグ Orbit の連続相対位置と丸め残差を使わず、24回転で1量子ずつドリフトした
- 修正: Dolly を整数比 5/6・6/5 の積商へ変更。ボタン Orbit を既存の OrbitPresentation 経路へ統合
- 検証: IncrementalOrbit と Dolly を含む SmallScale 全30件が成功
- 証跡: TestResults/UserBugHunt/20260915/small-scale-after-overflow-fix.xml、small-scale-after-navigation-fix.xml、small-scale-final.xml
- 次の条件: 完了。極小尺度の比率操作は係数を先に float/Q 値へ丸めない

### UB-033 透視から平行投影への往復がfloat view.sizeから論理距離を再構成して1量子ずれる
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: SceneView、Projection、Logical精度
- Severity: Medium
- 状態: Verified
- 観測: nano Focus 後の投影往復で距離が9量子から10量子へ変わった。根本原因は、平行投影の float view.size から Logical 距離を再構成していたこと
- 修正: 平行投影中にズームされていない場合は、切替前の Logical 透視距離を復元。ズーム時は従来どおり size から新しい距離を導出
- 検証: 補助 Projection と Unity 標準の投影 toggle を含む SmallScale 全30件が成功
- 証跡: TestResults/UserBugHunt/20260915/small-scale-after-overflow-fix.xml、small-scale-final.xml
- 次の条件: 完了。投影境界の float 表示値を Logical 正本の無変更の往復に使わない

### UB-034 自己中心Scene Viewの論理Nearがhardware float nearから再構成されper-view精度を失う
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: SceneView、NearClip、ViewIsolation、Radial
- Severity: High
- 状態: Verified
- 観測: RadialGlobalEditorAnchor は Scene View の camera.nearClipPlane の float から EffectiveNearClip を作り、OmniViewState.NearClip を伝播していなかった。L(0.3) は 0.300000000046566… だが、アンカーは float 0.3 由来の 0.300000011920928… になった
- 修正: hardware near と logical near を別引数に分離し、Scene View ごとの Q95.32 Near をアンカーへ直接設定
- 検証: SmallScale 30/30、WarpCameraSelection 16/16、RadialCullingBoundsBuilder 12/12
- 証跡: TestResults/UserBugHunt/20260915/small-scale-after-navigation-fix.xml、small-scale-final.xml、warp-camera-selection-after-near-fix.xml、radial-culling-bounds-after-small-scale-fix.xml、Logs/Editor.log
- 次の条件: 完了。hardware clip と logical clip を暗黙に相互変換しない

### UB-035 LogDepth実入力テストがactive SceneのRadial設定と失効したWarpCamera期待へ依存する
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: LogDepth、テスト契約、SceneView、外部入力
- Severity: Medium
- 状態: Verified
- 観測: Alt+RMB 境界テストは active Scene 内の RadialCamera へ暗黙に依存し、単独実行で設定元を解決できなかった。自己中心状態の期待が、現行の明示 WarpCamera override 契約と矛盾していた
- 修正: 専用の disabled RadialCamera を fixture 内に作り、設定と破棄をテスト所有へ変更
- 検証: 実OS入力で Alt+RMB 境界 1/1、自己中心 MMB Pan 1/1
- 証跡: TestResults/UserBugHunt/20260915/logdepth-alt-right-boundary.xml、logdepth-self-centered-pan.xml
- 次の条件: 完了。単独実行テストは active Scene の資産へ暗黙依存させない

### UB-036 比較表示のSceneVisibility隠蔽をPickerが候補除外し、利用者隠蔽もOmni所有として復元し得る
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: SceneVisibility、Picking、比較表示（ComparisonMode）、Sceneライフサイクル
- Severity: High
- 状態: Verified
- 観測: 実 Scene で Picker の候補12件がすべて SceneVisibility hidden として除外され、NoCandidates になった。12件は比較表示の LinearReferenceMeshRenderer 自身が隠した対象だった
- 修正: Omni が所有する隠蔽は Picker の候補として許可。利用者が既に隠した対象は Omni の所有へ追加しない。sceneUnloaded は対象の破棄後で遅いため、sceneClosing で所有する隠蔽を復元
- 検証: Legacy/BRG の Standard/Radial/Both の選択比較を実入力で 1/1 成功
- 関連ファイル: `Assets/Omni/Editor/Overlay/Logical/LinearReferenceMeshRenderer.cs`、`Assets/Omni/Editor/Overlay/OmniSelfCenteredRadialGpuPicker.cs`
- 証跡: TestResults/UserBugHunt/20260915/logdepth-reference-comparison.xml
- 次の条件: 完了。利用者の隠蔽と Omni の一時隠蔽の所有権を混同しない

### UB-037 LegacyとBRGの前面色比較が1px境界差を変換不一致として誤検出する
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: BRG、Rendering、画像比較、テスト契約
- Severity: Medium
- 状態: Verified
- 観測: Legacy と BRG は照明ノイズが異なるが、CPU/GPU の objectToWorld 行列は一致した。色クラス差は 1px 安定域で122点、2px で15点、3px で0点で、ラスタ境界だけに局在した
- 修正: 両画像で前面色が存在する3px安定内部だけを比較する契約へ変更
- 検証: BRG resident 回帰 56/56、実 Scene 比較テストが成功
- 証跡: TestResults/UserBugHunt/20260915/logdepth-brg-comparison-diagnostics.txt、Logs/Editor.log
- 次の条件: 完了。画像比較の前に、対象の描画と stable interior を別々に確認する

### UB-038 通常RMB実入力の段階同期がUnity native clutchと相互待ちし、失敗後の再試行も停止する
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: 外部入力（SendInput）、SceneView、自動化、RMB
- Severity: High
- 状態: Verified
- 観測: 修正前は MouseDrag ごとの観測待ちで Unity の update が止まり、NUnit の180秒上限を超えた。失敗後も要求が残り、次の再試行が pending 例外になる経路があった
- 修正: MouseDown と最初の managed MouseDrag だけを確認し、残りの入力は有限のペーシングで MouseUp まで完走させる。失敗時は要求を解放し、MouseUp 後に Unity を再前面化して Escape で回復する。MouseClick の Up の瞬間だけ foreground=0 でも Unity の座標所有と SendInput の受理を満たせば許容し、別アプリの非0ハンドルは拒否する
- 検証: 入力ブリッジ 47/47、実OS入力の総合 1/1 が人手なしで成功
- 証跡: TestResults/UserBugHunt/20260915/logdepth-real-rmb-timeout-before-fix.xml、logdepth-real-sceneview-final.xml、logdepth-real-rmb-events-final.txt、logdepth-real-final-input-response-final.json、external-input-bridge-final.xml
- 次の条件: 完了。外部ホストは Unity の modal clutch 中に全 Drag 段階の同期を要求しない

### UB-039 LogDepth fixtureの意図的な視点置換を不変条件モニタが無入力の移動として警告する
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: Console、不変条件モニタ、LogDepth、テストfixture
- Severity: Low
- 状態: Verified
- 観測: TryMoveCamera による fixture の配置後に「Stable without input」と「Move within bound」が毎回出た。モニタには不連続通知の契約 NotifyCameraDiscontinuity が既にあったが、呼ばれていなかった
- 修正: 配置直後に、対象 View だけの前フレーム比較の基準を破棄する通知を追加
- 検証: 同じ実OS入力テストで、両警告は0件になった
- 証跡: TestResults/UserBugHunt/20260915/logdepth-real-sceneview-final.xml、Logs/Editor.log
- 次の条件: 完了。fixture・復元・UI の直接置換では不連続通知を同時に行う

### UB-040 投影可能だがシルエット辺0本の通常Mesh選択で輪郭が完全に消える
- 発見: QA-20260915-1001の実行中（2026-09-15）
- 対象機能: 選択輪郭（SelectionOutline）、SceneView、Console、Projection
- Severity: Medium
- 状態: Verified
- 観測: A_Front_Click_1（vertices=24、edges=18）で、投影はできるがシルエット辺が0本の状態を再現し、輪郭が完全に消えた。高密度輪郭には外接矩形の fallback があったが、通常輪郭にはなかった
- 修正: 有効な有限投影点の外接矩形を4辺で描く fallback を、通常輪郭へ追加
- 検証: 選択輪郭 24/24、実OS入力の総合 1/1。Selection outline presented 警告は0件
- 関連ファイル: `Assets/Omni/Editor/Viewport/OmniSelectionOutline.cs`
- 証跡: TestResults/UserBugHunt/20260915/logdepth-real-sceneview-final.xml、selection-outline-final.xml
- 次の条件: 完了。厳密なシルエットが0でも投影可能な選択対象の提示を失わない

### UB-023 位置欄の不正な入力で、警告がすぐ消え、Consoleには誤った内容が出る
- 発見: 2026-09-15（探索E4: 位置X欄に`abc`を確定）
- 対象Scene: 全Scene（EarthToMoonStandardComparisonで観測）
- 対象機能: `OmniSceneOverlay.BuildCoordinateContent`の`onPositionChanged`と`Refresh`
- Severity: Low（視点は動かずデータも壊れない。ただし入力が受け付けられなかった理由が画面に残らず、Consoleの内容は「原点への移動に失敗した」と誤読させる）
- 状態: Verified（qa/state.json の 2026-09-15 記録。証跡は `TestResults/UserBugHunt/20260915/ub023-*.png`。検証は d435ef04 のもので、現行 94515a40 では未確認。2026-10-13 の統合で Fixed(Unverified) から変更。以下の本文は確認の経緯として残す）
- 再現手順（09-15に実入力で観測）:
  1. Omni Overlayの位置X欄をダブルクリック→Ctrl+A→`abc`→Enter
  2. Overlayの警告行とConsoleを見る
- Expected: 入力を受け付けなかったことが画面に分かる形で残り、Consoleに出すなら内容が実際と一致する
- Actual: Overlayに警告行は表示されず（撮影`e4-after-invalid.png`）、X欄は元の値`-2.985564…`へ戻った。Consoleは「[Omni] TryMoveCamera failed. target=(0, 0, 0)」。pivotは不変。
- 原因（コードで確定）: `onPositionChanged`は解析失敗も移動失敗も同じ`else`分岐で、`precisionLabel.text`に警告を書いた直後に`EditorApplication.delayCall += Refresh`を登録する。`Refresh`は`precisionLabel.text = BuildPrecisionWarning(sceneView)`（通常は空文字）で上書きするため、警告は次のEditor更新で消える。ログは解析失敗でも`TryMoveCamera failed`と出し、`target`は初期値の`Position3.Zero`のまま。修正前の`TryCreatePosition`の時代から同じ分岐（UB-021の修正で変わった箇所ではない）。
- 関連ファイル: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`
- 同じ原因の箇所（2026-09-15、コードで確認→修正済み・実機未確認）: 角度欄の`onRotationChanged`も失敗時に警告を書いた後`delayCall += Refresh`を登録し、`Refresh`が警告行を上書きしていた。保持する入力エラーを位置・角度で共有する`coordinateInputError`に改め（旧`positionInputError`）、角度の失敗で保持・成功で消去、角度欄の`InputEvent`でも消去するようにした。テストだけを先に更新して直す前のコードで実行すると`OmniSceneOverlayTests` 4 PASS / 1 FAIL、製品コードを直すと5/5 PASS。角度欄は解析失敗が無く失敗は実際の移動失敗なので、ログ「TryMoveCamera failed while changing rotation」は従来どおり（当時）。※09-15 10:39以降、並行セッションの変更（コード中のコメントでUB-024と表記）で角度欄は`DoubleField`＋`TryResolveEditedRotation`になり、`1e39`などは回転を作る前に拒否され、Consoleには出さず警告だけ出す。この変更で上の「ログは従来どおり」は古くなった（検証結果86）。
- 修正内容（2026-09-15）: 入力エラーを`coordinateInputError`（当初は`positionInputError`。角度欄の修正で位置・角度の共有に改名）に保持し、`Refresh`は`ResolvePrecisionLabel(coordinateInputError, BuildPrecisionWarning(sceneView))`で警告行を作り直す（入力エラーが先、精度警告が後）。`onPositionChanged`は`resolved`（解析成功）と`moved`を分け、「[Omni] TryMoveCamera failed」は実際に移動を試みて失敗したときだけ記録する。入力エラーは確定に成功したとき、または位置・角度欄の文字を編集し始めたとき（`InputEvent`→`ClearCoordinateInputError()`。警告行もその場で書き直す）に消す。新しい訳文は増やしていない（`ja.po`は変更なし）。※最初は位置欄の`FocusInEvent`で消していたが、実機の一時計測ログで「Enterで確定した直後にUIElementsが欄へフォーカスを入れ直し、保持した直後の入力エラーを消す」ことを確認したため`InputEvent`へ変更した。
- 検証方法: 単体ビルド`Omni.Editor` 0エラー・0警告、Unityコンパイルで`error CS`なし・変更ファイルの警告0件、`OmniSceneOverlayTests` **5/5 PASS**。修正前Failの計測: `Refresh`を修正前の`precisionLabel.text = BuildPrecisionWarning(sceneView)`へ一時的に戻す→**4 PASS / 1 FAIL**（`BuildCoordinateContent`）→SHA256一致で復元→5/5。**実機（実OS入力）**: ログの誤りは解消（`abc`をEnterで確定しても「TryMoveCamera failed」0件、視点不変）。一時計測ログで経路を観測: FocusIn版ではEnter確定後に`FocusIn clears error (had=True)`で警告が消え、欄の外をクリックして確定すると`Refresh keeps error`で警告「⚠ 位置を移動できませんでした（有限のLogical十進数または科学表記を入力してください）。」が2秒後も表示された（撮影`diag-blur.png`）。`InputEvent`版へ変更後の再コンパイル・テスト5/5までは確認済み。**実機（InputEvent版、07:40、利用者の無操作132秒を待ってから）**: `abc`をEnterで確定して2秒後も警告行が残った（`u23c-after-enter.png`、FocusIn版では消えていた＝実機A/B）、「TryMoveCamera failed」0件、視点不変。**実機（08:18〜08:21、利用者の許可と無操作120秒を確認してから）**: 欄をダブルクリックして編集状態（青枠・全精度・キャレット）を撮影で確かめてから`abc`→Enter→2秒後も警告が残った（`u23d-after-enter.png`、再現）。欄にフォーカスが入っただけでは警告は消えない（`u23d-xdclick4.png`）。**ところがCtrl+A→`a`で欄に文字が入っても、約35秒後まで警告が残った**（`u23d-edit.png`／`u23d-edit-wait.png`）。原因（コードで確定、観測と一致）: `InputEvent`の処理は`coordinateInputError`をnullにするだけで警告行を書き直さず、警告行を書き直す`Refresh`は`RefreshCoordinator`がカメラ座標の変わった描画（Repaintかつ`SceneViewSnapshot.CoordinateEquals`が偽）でしか呼ばないため、視点が止まっている間は警告が残り続けた。修正: 局所関数`ClearCoordinateInputError()`（入力エラーがあるときだけnullにして`precisionLabel.text`を`ResolvePrecisionLabel`で書き直す）を追加し、位置・角度欄の`InputEvent`から呼ぶ。テストだけ先に更新して修正前の製品コードで**4 PASS / 1 FAIL**（`BuildCoordinateContent`、82行）→修正後**5/5 PASS**、Unityコンパイルで`error CS`なし・変更ファイルの警告0件、回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。**未確認**: 修正後に文字を打った直後に警告が消えること（`InputEvent`が位置欄に届いていることも、これで確かめる）と、角度欄の警告の実機確認。※途中、警告行が2行出た分だけ欄が約15px下がり、元の座標のダブルクリックが「Logical:」ラベルに当たって欄のフォーカスが外れた（QA側の座標のずれで、製品の不具合ではない）。
- Regression test: `OmniSceneOverlayTests.ResolvePrecisionLabel`（空／精度警告のみ／入力エラーのみ／両方）と、`BuildCoordinateContent`のUB-023スコープ（`Refresh`が`ResolvePrecisionLabel`を使う／「TryMoveCamera failed」は`if (resolved)`の中／位置・角度欄の`InputEvent`は`ClearCoordinateInputError()`を呼び`FocusInEvent`を使わない／`ClearCoordinateInputError`は入力エラーを消して警告行を書き直す）。

### UB-022 標準描画でピン留めしていないのに「⚠ ピン留め中」と表示される
- 発見: 2026-09-15（探索E3: 位置Zに`1e12`を確定したときの撮影で、Unity座標が`1.00e12`のままなのに「ピン留め中」と出ていたことから）
- 対象Scene: 全Scene（EarthToMoonStandardComparisonで観測）
- 対象機能: `OmniSceneOverlay.BuildCoordinateContent`の`Refresh`（「Unity:」行の注記）
- Severity: Low（操作には影響しない。ただし「ピン留め中＝Unity座標は原点近傍の仮の値」という説明と画面の値（1.00e12）が食い違い、利用者やサポートが状態を誤解する。同じ行の下に出る「⚠ この位置はfloatで表現できません」は正しい）
- 状態: Verified（2026-09-15、単体テストの修正前Fail／修正後Pass、実機、回帰ゲート）
- 再現手順（09-15に実入力で観測）:
  1. RadialCameraを選ばない（標準描画）Scene ViewでOmni Overlayを表示する
  2. 位置欄にfloatの安全域外の値（例: Z=`1e12`）を入力して確定する
  3. Overlayの「Unity:」行と`sceneview-animation-state`の`omniPivotPinned`を見る
- Expected: 標準描画ではピン留めしないので「ピン留め中」は出ない（floatで表現できない旨の警告だけ出る）。Radial（仮想ビューポート）で実際にピン留めしたときだけ出る
- Actual: 「Unity: (-2.99e1, -2.43e1, 1.00e12) ⚠ ピン留め中（実位置はLogicalを参照）」。そのときの`omniPivotPinned=0`、`omniPivotWritePath=Native`、Unityのpivotは`z=9.99999996E+11`（ピン留めならUnity座標は原点近傍になる）
- 原因（コードで確定）: 注記の判定が`bool pinned = !SceneViewViewportController.IsPositionRepresentable(sceneView)`（floatで表せるか）だけで、実際のピン留め状態（`ViewportState.PivotPinned`）を見ていない。`PivotPinned`のdocは「非仮想ビューポートの分岐では……ピン留めという概念自体が存在しません」とし、`PivotPinned=true`を立てるのは仮想ビューポート側の`PinnedToOrigin`の分岐だけ。既存テスト（`SceneViewRenderContextCacheTests.cs:2012`）が「表せない＝ピン留め」とみなすのはRadial（仮想ビューポート）の文脈に限られる。
- 関連ファイル: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`、`Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`
- 修正内容（2026-09-15）: 「Unity:」行の注記を`TryGetViewportStateSnapshot(sceneView, out snapshot) && snapshot.PivotPinned`（実際のピン留め状態）で決め、文言は新しい`ResolvePinnedNote(bool pivotPinned)`（if/else）で作る。floatで表せない旨の警告（`BuildPrecisionWarning`の`IsPositionRepresentable`）は変更しない。
- 検証方法: 単体ビルド`Omni.Editor` 0エラー・0警告、Unityコンパイル（基準位置807276）で`error CS`なし・変更ファイルの警告0件、`OmniSceneOverlayTests` **4/4 PASS**。修正前Failの計測: 判定を`!IsPositionRepresentable(sceneView)`へ一時的に戻す→**3 PASS / 1 FAIL**（`BuildCoordinateContent`: `Expected: String containing "TryGetViewportStateSnapshot("`）→SHA256一致で復元→**4/4 PASS**。**実機（実OS入力）**: 標準描画のまま位置Zに`1e12`を確定→「Unity: (-2.99e1, -2.43e1, 1.00e12)」に「⚠ ピン留め中」が出ず、「⚠ この位置はfloatで表現できません」は出る（`omniPivotPinned=0`）。直後にZを`-223.288086`へ戻し、pivotが探索前と同じ値に戻った（その間Unityの赤いエラー152件、戻すと停止）。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。
- Regression test: `OmniSceneOverlayTests.ResolvePinnedNote`（true→注記、false→空）と、`BuildCoordinateContent`のUB-022スコープ（注記の判定区間が`TryGetViewportStateSnapshot`・`.PivotPinned`・`ResolvePinnedNote(pivotPinned)`を含み、`IsPositionRepresentable`を含まない）。修正前Fail／修正後Passを計測済み。

### UB-021 Overlayの位置欄で1軸だけ確定すると、残り2軸が3桁の表示値へ丸められる
- 発見: 2026-09-15（探索E3: 位置Z欄に安全域外の値を入力したときに、X/Yも動いていたことから）
- 対象Scene: 全Scene（EarthToMoonStandardComparisonで観測）
- 対象機能: `OmniSceneOverlay.BuildCoordinateContent`の`onPositionChanged`／`OmniScientificLengthField`
- Severity: Medium（利用者は入力した軸しか変えていないつもりなのに、論理座標の正本が表示の3桁へ丸められて視点が動く。原点から離れるほど移動量が大きく、例えば座標1.23456789e9 mなら「1.23e9」へ丸められ約4.6e6 m動く。Omniの不変条件「Logicalのraw値を早期に失わない」に反する）
- 状態: Verified（2026-09-15、単体テストの修正前Fail／修正後Pass、実機、回帰ゲート）
- 再現手順（09-15に実入力で観測）:
  1. Scene Viewのカメラを、3桁で表せない座標に置く（観測時は論理Eye≈(-29.855648, -24.334795, -223.288086)）
  2. Omni Overlayの位置Z欄をダブルクリック→Ctrl+A→値を入力→Enter
  3. `sceneview-animation-state`のpivot（またはOverlayの位置）を見る
- Expected: 入力したZだけが変わり、X/Yは元の値のまま
- Actual: pivot X -29.855648→-29.8999996（＝-29.9）、Y -24.334795→-24.2999992（＝-24.3）。いずれも位置欄の通常表示「-2.99e1」「-2.43e1」の値
- 原因（コードで確定）: `OmniScientificLengthField`は全精度の値を`Value`（`m_Value`）に持つが、`TextField`の文字列`value`はフォーカスが無いと`ShowCompactValue`（`OmniLengthFormat.FormatOverlay`＝3桁の科学表記）に置き換わる。`onPositionChanged`は`TryCreatePosition(positionX.value, positionY.value, positionZ.value)`で3欄の**文字列**を解析し直すため、入力していない2軸が3桁の表示文字列から作り直される。833行のコメント「全精度の10進文字列で編集します」とも食い違う。
- 関連ファイル: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`、`Assets/Omni/Core/Editor/Overlay/OmniScientificLengthField.cs`
- 修正内容（2026-09-15）: `onPositionChanged`を`TryResolveEditedPosition(change.target, change.newValue, positionX, positionY, positionZ, out target)`へ変更。編集した欄（`ChangeEvent`の`target`）だけ入力文字列を`OmniLengthFormat.TryParseOverlay`で解析し、残り2軸は欄が保持する全精度の`Value`を使う。解析できない入力や3欄以外からの通知は`false`で、従来どおり「位置を移動できませんでした」の警告になる。旧`TryCreatePosition(string,string,string)`（呼び出し元はこの1か所）は削除。単体ビルド`Omni.Editor` 0エラー、Unityコンパイル（基準位置708230）`Tundra build success`・変更ファイルの警告0件。
- 検証方法: `OmniSceneOverlayTests` **3/3 PASS**（新テスト`TryResolveEditedPosition`を含む）。修正前Failの計測: `TryResolveEditedPosition`の未編集2軸を欄の文字列（`.value`）から解析する形へ一時的に戻してコンパイル→**2 PASS / 1 FAIL**（`Expected: "-29.85564800002612173557281494140625" But was: "-29.8999999999068677425384521484375"`＝実機で見た丸めと同じ）→SHA256一致で復元→**3/3 PASS**。**実機（実OS入力）**: 位置X欄に`-29.855648`を確定（X欄の通常表示は「-2.99e1」）→位置Y欄に`-24.334795`を確定→pivot`(-29.855648, -24.334795, -222)`で、Xは丸められずに残った（修正前は同じ経路のZ欄確定でX/Yが-29.9／-24.3へ丸まっていた）。破れ0件・`TryMoveCamera`失敗0件。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。
- Regression test: `OmniSceneOverlayTests.TryResolveEditedPosition`（前提: 欄の文字列は短縮表示／Z欄だけ確定するとX/Yは全精度のまま／X欄を確定するとY/Zは全精度のまま／解析不能・対象外の通知はfalse）。修正前Fail／修正後Passを計測済み。

### UB-020 コンパイルのたびにOmniパッケージのコードがCS0618（非推奨API）警告を出す
- 発見: 2026-09-15（検証結果52で観察として記録。利用者の確認なしで進められる項目として再評価し、Omniパッケージ内の2ファイルを対象に登録）
- 対象Scene: 全Scene（Editorのスクリプトコンパイル時）
- 対象機能: `Assets/Omni/Core/Editor/SceneViewRadial/Logical/WarpCameraSelection.cs`（RadialCameraの候補一覧）、`Assets/Omni/Core/Editor/Manager/Performance/OmniPerformancePlayerBuilder.cs`（性能計測用Playerビルドの前提確認）
- Severity: Low（動作は正しい。ただしConsoleのステータスバーに常に黄色い警告が出て、利用者は自分の問題か判別できない）
- 状態: Verified（2026-09-15、コンパイル出力のCS0618が0件、既存テスト、ステータスバーの撮影）
- 再現手順: `Omni.Editor`を再コンパイルする（任意のスクリプト変更→`refresh`）→ `Logs/Editor.log`とConsoleを見る
- Expected: Omniパッケージのコードからは警告が出ない
- Actual: `WarpCameraSelection.cs(95,38)`／`(96,46)`: `'Object.FindObjectsByType<T>(FindObjectsInactive, FindObjectsSortMode)' is obsolete`／`'FindObjectsSortMode' is obsolete`（06:22起動後の3回のコンパイルで各4件）。以前のログでは`OmniPerformancePlayerBuilder.cs(337,45)`: `'PlayerSettings.GetScriptingBackend(BuildTargetGroup)' is obsolete: 'Use GetScriptingBackend(NamedBuildTarget...'`も出ていた。
- 原因（コードとUnity同梱XMLで確認）: Unity 6.5で非推奨になったオーバーロードを使っている。`WarpCameraSelection.BuildChoices`は`FindObjectsByType<RadialCamera>(FindObjectsInactive.Include, FindObjectsSortMode.None)`（`2a7bf5dc`で追加）、`OmniPerformancePlayerBuilder`は`PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone)`。置き換え先の`FindObjectsByType<T>(FindObjectsInactive)`はリポジトリ内で既に使用例があり（`OmniPerformanceBenchmarkRunner.cs:412`ほか）、`GetScriptingBackend(NamedBuildTarget)`は`UnityEditor.CoreModule.xml`に存在する。
- 対象外: `Assets/Scenes/Demo/Earth to Moon/`・`Assets/_Project/Editor/EarthToMoon/`の同種の警告はデモ／プロジェクト側（並行セッションの担当）なので今回は触らない。`FindFirstObjectByType`の置き換えは返す1件の意味の確認が要る。
- 関連ファイル: 上の2ファイル
- 修正内容（2026-09-15）: `WarpCameraSelection.BuildChoices`を`Object.FindObjectsByType<RadialCamera>(FindObjectsInactive.Include)`へ（候補の順序は直後の`SortByInitialSelectionOrder`で決めるので取得順に依存しない旨をコメント）。`OmniPerformancePlayerBuilder`を`PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone)`へ（`using`を増やさないため完全修飾）。
- 検証方法: 単体ビルド`Omni.Editor.csproj` 0エラー（警告79→77、`WarpCameraSelection`の行なし）、`Omni.Manager.csproj` 0エラー・0警告。Unityコンパイル（基準位置277399）で`Tundra build success`、`error CS`なし、**基準以降のCS0618は全体で0件**（修正前は`Omni.Editor`のコンパイルごとに2件）。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。`WarpCameraSelectionTests` **16/16 PASS**（候補の順序を確かめる`InitialSelection_UsesPriorityThenRootDistanceThenHierarchyOrder`などを含む）。修正後の撮影でUnityのステータスバーに警告が出ていない（修正前の撮影には`WarpCameraSelection.cs(95,38): warning CS0618`が表示されていた）。
- Regression test: 追加しない（検証は「コンパイル出力に警告が出ないこと」で行う。呼び出しの文字列を探すだけのテストは価値が低く壊れやすい）。既存の`WarpCameraSelectionTests`で候補一覧の振る舞いを確認する。

### UB-019 Overlayの「角度」「位置」欄への数値入力で「Stable without input」の誤警告
- 発見: 2026-09-15（UB-018の実機確認のためEditor.logを見ていて、利用者の操作中に出た破れを発見）
- 対象Scene: 全Scene（EarthToMoonで観測）
- 対象機能: Omni Overlayの論理「位置」「角度」の入力欄（`OmniSceneOverlay.cs`の`onPositionChanged`／`onRotationChanged`）／`OmniInvariantMonitor`
- Severity: Low（視点の変更自体は正常。Consoleとステータスバーに誤った不変条件違反が出て、利用者は壊れたと誤解する。UB-014と同じ種類）
- 状態: Verified（2026-09-15、単体テストの修正前Fail／修正後Pass、回帰ゲート、実機A/B）
- 再現手順（2026-09-15に制御下で再現済み。実OS入力で、修正前の形の一時コンパイルに対して実施）:
  1. Scene ViewのOmni Overlayで「角度」のX欄に数値を入力して確定する（観測時は32.33→322）
  2. Consoleを見る
- Expected: 利用者が明示的に指示した視点変更なので、不変条件違反にならない
- Actual: `[Omni] 不変条件の破れ「Stable without input」を検出しました。 Rotation changed by 70.33° with no input`（`Logical=(-29.63, -24.30, 31.35)`、`経路=Native / 標準描画（ワープなし）`、`frame=118`）
- 根拠:
  1. 破れのLogical位置は02:53に読んだ姿勢から計算したカメラ位置`(-29.632,-24.302,31.352)`と一致＝その姿勢から変わった瞬間の破れ。
  2. 03:00:39の回転は`(322,144,41.0000038)`という切りの良い値（ドラッグでは出にくい）。02:53の回転`(32.33,324.76,3.08)`からXだけを322へ変えた角度を計算すると**70.33°**で破れの値と一致（Yだけ→179.24°、Zだけ→37.92°、全部→178.75°）。
  3. コード: `onRotationChanged`／`onPositionChanged`は`SceneViewViewportController.TryMoveCamera`で姿勢を直接置き換え、`OmniInvariantMonitor`へ何も通知しない。`NotifyCameraDiscontinuity`を呼ぶのはUB-014で直した編集ナビゲーション（`SceneViewEditingNavigation.cs`）とGalaxyWheelGpuだけ。
- 原因（実機A/Bで確定）: Overlay（UIElements）の入力はScene ViewのIMGUI入力として監視に記録されず、UB-014と同じく次のRepaintで「入力なしの回転」と判定される。
- 関連ファイル: `Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs`、`Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`、`Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs`（UB-014の同種の修正）
- 修正内容（2026-09-15）: UB-014と同じ形にした。`OmniSceneOverlay.BuildCoordinateContent`の`onPositionChanged`／`onRotationChanged`で、`TryMoveCamera`が成功したときだけファイル内専用の`NotifyLogicalPoseFieldApplied(sceneView, "Position"/"Rotation")`を呼び、`OmniInvariantMonitor.NotifyCameraDiscontinuity`で**そのViewの比較基準だけ**を破棄する（違反の記録は残るので、次に確立した基準からの本当の無入力移動は引き続き検出される）。失敗時は姿勢が変わらないので通知しない。`TryMoveCamera`自体には通知を入れない（多くの経路が使うため、本物の異常まで隠す）。`NotifyCameraDiscontinuity`の説明コメントに対象として追記。
- 検証方法: 単体ビルド`Omni.Editor.csproj` 0エラー→`refresh`→`Tundra build success`（`Logs/Editor.log`基準位置42114556以降、`error CS`なし、変更ファイルの警告0件）→`run-editmode-tests:Omni.Editor.Manager.Tests.OmniSceneOverlayTests` **2/2 PASS**（結果XMLで2件ともPassed）。修正前Failの計測: `OmniSceneOverlay.cs`を退避（SHA256 `7cb62aff…`）し、2つの欄の処理だけ修正前の`if (!moved)`へ戻してコンパイル→**1 PASS / 1 FAIL**（`BuildCoordinateContent`: `Expected: 1 But was: 0`）→退避ファイルを書き戻しSHA256一致を確認→再コンパイル→**2/2 PASS**。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。**実機A/B（実OS入力: 角度X欄をダブルクリック→Ctrl+A→数字キー→Enter）**: 修正後は322→330で`Logs/Editor.log`の破れ**0件**、修正前の形を一時コンパイルして330→338を同じ手順で行うと`Stable without input`／`Rotation changed by 8° with no input`（`経路=Native / 標準描画（ワープなし）`）が**1件**。しきい値は0.01°（`InputlessRotationToleranceDegrees`）で8°は十分に破れる大きさ。Enterのキー入力は監視の「入力」に数えられていない（数えられていれば修正前でも出ない）ので、修正後の0件は修正の効果と判断。各一時コードはSHA256一致で復元。 最後に修正後のコードで338→322へ同じ手順で戻し、破れ**0件**（2回目の確認）。視点は実験前とほぼ一致（回転Zで約7.6e-6°、pivot zで約2e-6 mの丸め差。ビット一致ではない）。
- Regression test: 新規`Assets/Omni/Core/Editor/Manager/Tests/OmniSceneOverlayTests.cs`（UB-014の`SceneViewViewportControllerTests`と同じソース契約テスト。`BuildCoordinateContent`: 位置・角度欄それぞれで通知が1回だけ、`if (moved)`の成功側にあり`else`の失敗側に無い／`NotifyLogicalPoseFieldApplied`: `NotifyCameraDiscontinuity`を使い`NotifyFocusFrameApplied`を使わない）。`OmniTestContractResolver.SceneOverlaySource`を追加。修正前Fail／修正後Passを計測済み。

### UB-018 標準表示へ退避している間も、不変条件の警告の文脈に「自己中心」と表示される
- 発見: 2026-09-15（UB-017の調査中。誤警告の文脈が「経路=Native / 自己中心」だったのに、同時刻の撮影ではOverlayが「RadialCameraを選択してください」＝標準表示だったことの食い違いから）
- 対象Scene: 全Scene（EarthToMoonで観測）
- 対象機能: `OmniInvariantMonitor.BuildContext`（不変条件の破れをConsoleへ出すときに付ける周辺状態の文字列）
- Severity: Low（操作や描画には影響しない。警告を読んで原因を調べる人が「自己中心Radialで起きた」と誤解し、調べる場所を誤る。実際に本セッションでもこの表示を根拠に一度誤った推測をした＝検証結果35の訂正）
- 状態: Verified（2026-09-15、実機ログで確認）
- 再現手順:
  1. Scene ViewのOmni Overlayで`RadialCamera`を未選択にする（標準表示へ退避）
  2. 何らかの不変条件の破れを起こす（例: ドメインリロード直後のドラッグでUB-017）
  3. Consoleの警告の文脈を見る
- Expected: 標準表示であることが分かる表示（例:「標準表示」）。Radial有効時だけ「自己中心」／「基準カメラ」
- Actual: `経路=Native / 自己中心`（実機ログで観測）
- 原因（コードで確定）: `BuildContext`は`centre = viewState.UseGameCameraAsWarpCenter ? "reference camera" : "self-centered"`で、`UseGameCameraAsWarpCenter`は`!ExploreFromSceneView`。`2a7bf5dc`でScene View RadialはRadialCameraの選択が必須（`IsRadialSceneViewActive = !OverlayHidden && ResolveRadialCamera != null`）になったが、ラベルはこの判定を見ておらず、探索ON（既定）なら標準表示でも「自己中心」になる。
- 関連ファイル: `Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`、`Assets/Omni/Core/Editor/State/OmniViewState.cs`、`Assets/Omni/Core/Localization/ja.po`
- 修正前の確認（2026-09-15）: ラベルを組み立てているのは`OmniInvariantMonitor.cs`の1か所（1763〜1764行）だけで、`"self-centered"`／`"reference camera"`／「自己中心」／「基準カメラ」を比べるテストは無い。`Assets/Omni/Core/Localization/ja.po`には`"self-centered"`→「自己中心」、`"reference camera"`→「基準カメラ」に加え、標準表示を表す既存の訳`"Standard rendering (no warp)"`→「標準描画（ワープなし）」と`"Standard rendering (no warp; overlay is hidden)"`→「標準描画（ワープなし・オーバーレイ非表示中）」があり、新しい訳を足さずに再利用できる。
- 修正内容（2026-09-15）: ラベルの決定を`OmniInvariantMonitor.ResolveWarpCentreLabel(overlayHidden, radialActive, useGameCameraAsWarpCenter)`へ切り出し、Overlay非表示なら「標準描画（ワープなし・オーバーレイ非表示中）」、それ以外でRadialが無効（RadialCamera未選択・失効）なら「標準描画（ワープなし）」、Radialが有効なときだけ「基準カメラ」／「自己中心」を返す。`BuildContext`は`viewState.OverlayHidden`・`viewState.IsRadialSceneViewActive`・`viewState.UseGameCameraAsWarpCenter`を渡して使う。両分岐を検証できるよう三項ではなく`if/else`で書いた（`AI_SYNTAX_RULES.md`）。
- 検証方法: `refresh`→`Tundra build success`（`Logs/Editor.log`基準位置42032635以降、`error CS`なし）→`run-editmode-tests:Omni.Editor.Manager.Tests.OmniInvariantMonitorTests` **18/18 PASS**（結果XMLで`ResolveWarpCentreLabel` Passed）。修正前Failの計測: 補助メソッドの先頭に旧判定（探索設定だけで決める）を一時的に入れてコンパイル→**17 PASS / 1 FAIL**（`Expected: "Standard rendering (no warp; overlay is hidden)" But was: "self-centered"`）→一時コードを削除して再コンパイル→**18/18 PASS**。回帰ゲート`run-galaxy-interaction-regression-tests` **130/130 PASS**。**実機確認**: 修正後、利用者の操作中に自然に発生した破れ（UB-019）の文脈が`経路=Native / 標準描画（ワープなし）`だった（`Logs/Editor.log`、RadialCamera未選択の状態と一致）。
- Regression test: `OmniInvariantMonitorTests.ResolveWarpCentreLabel`（非表示／未選択／自己中心／基準カメラの4ケース。期待値も`OmniL10n.Tr`で作りロケールに依存しない）。修正前Fail／修正後Passを計測済み。

### UB-017 ドメインリロード直後のドラッグで「Path stable while dragging」の誤警告
- 発見: 2026-09-15（本体Omni。利用者がPlayを手動停止→私の`refresh`とテスト実行の直後に、利用者がScene Viewをドラッグした際にEditor.logへ出た1件から、コードを追って仕組みを確定）
- 対象Scene: 全Scene（EarthToMoonで観測）
- 対象機能: `OmniInvariantMonitor`の不変条件`PivotPathStableDuringDrag`（「Path stable while dragging」）／`SceneViewViewportController.PivotWritePath`
- Severity: Low（操作は正常。Console・ステータスバーに黄色の「不変条件の破れ」が出て、初見の利用者には壊れたように見える。UB-003／005／006／014と同系統の誤警告）
- 状態: Verified（2026-09-15、実機A/B: Unity再起動後の標準表示で、ドメインリロード直後のRMB見回し。修正前の形は「Path switched mid-drag: None → Native」1件、修正後は0件。「2026-09-15 作業記録」節の検証結果64・65）
- 症状（実機ログ）: `[Omni] 不変条件の破れ「Path stable while dragging」を検出しました。` `Path switched mid-drag: None → Native`。撮影ではステータスバーにも同じ警告が出ていた。
- 再現手順（想定。統制した再現は未実施）:
  1. Play停止または再コンパイル（ドメインリロード）を行う
  2. Omniがまだ物理ピボットを書いていない状態で、Scene Viewをドラッグ（視点操作）する
- Expected: 正常な視点操作なので警告は出ない（「経路の切替」ではなく、未適用からの最初の確立にすぎない）
- Actual: `None → Native`が「ドラッグ中の経路切替」としてFailになり、警告が出る
- 原因（コードで確定）:
  1. `PivotWritePath.None`は、リロード後に`ApplyViewportPhysicalState`が一度も走っていない状態の初期値。
  2. `OmniInvariantMonitor.CapturePreviousFrame`はスナップショットが取れれば`None`も直前値として記録し、`HasPreviousPivotWritePath=true`にする。
  3. `EvaluatePivotPathStableValues`は「同じならPass／ドラッグ中でなければSkip／それ以外はFail」の3分岐で、`None`を特別扱いしない。
  4. よって、ドラッグ中にOmniが初めて物理ピボットを書いた瞬間（`None→Native`）が必ずFailになる。
  - 既存テスト`OmniInvariantMonitorTests.EvaluatePivotPathStableValues`は`None`を直前値とするケースを持たない（意図された挙動ではない）。
- 修正時の注意（症状隠しにしないため）: `None`は`SceneViewViewportController`821行目付近でも使われ、Overlay非表示（標準描画）へ切り替えた際に正本がfloatで表せず経路を意図的に未確定にした状態を表す。enumのコメントはこの2つ目の意味を書いておらず、実装より古い。`None`からの遷移を一律にSkipすると、この未確定状態からのドラッグ中の本物の経路変化を隠す。**「未適用」と「表現不能で未確定」を区別し、未適用からの確立だけを除外する**方針。
- 関連ファイル: `Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`、`Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs`、`Assets/Omni/Core/Editor/Manager/Tests/OmniInvariantMonitorTests.cs`
- 修正内容（2026-09-15実装、**未コンパイル・未検証**）:
  - `SceneViewViewportController.PivotWritePath`の**末尾**に`Unrepresentable`を追加（既存値の整数を変えない）。Overlay非表示へ切り替えたときに正本がfloatで表現できない分岐（旧821行目）は`None`ではなく`Unrepresentable`を代入する。enumのremarks（「3分岐だけが設定」）を実装に合わせて更新。
  - `OmniInvariantMonitor.EvaluatePivotPathStableValues`: `previous == current`のPassの直後に、`previous == None`（未適用）ならSkip（`No pivot write path had been established yet: {0} → {1}`）を追加。`Unrepresentable`からのドラッグ中の変化は従来どおりFail。
  - `OmniInvariantMonitor.EvaluatePivotMirror`（座標一致）: `Unrepresentable`の明示caseを追加し、default（`The pivot has not been written yet`）と区別した理由でSkip（`The canonical pivot cannot be represented as a float proxy`）。挙動はSkipのまま、文言だけ正確にする。
  - 新しい文言は`Assets/Omni/Core/Localization/ja.po`に訳を追加していない。`OmniL10n.Tr`は訳が無ければ英語原文を返し（`Assets/Omni/Core/Runtime/Localization/OmniL10n.cs`）、翻訳の網羅性を強制するテストも無い（`OmniL10nTests`）。周囲の監視メッセージも英語のまま表示されている運用に合わせた。
- 検証状況（2026-09-15）: 単体ビルドでエラー0（検証結果28）、Unityでコンパイル成功と`OmniInvariantMonitorTests` 17/17 PASS（検証結果30）、**回帰テストが修正前に失敗し修正後に通ることを実測**（検証結果31）。**実機での確認（リロード直後のドラッグで警告が出ないこと）は未実施**。
- Regression test: `Assets/Omni/Core/Editor/Manager/Tests/OmniInvariantMonitorTests.cs`の`EvaluatePivotPathStableValues`に2ケース追加（`None→Native`はドラッグ中でもSkipで詳細に`established`を含む／`Unrepresentable→Native`はドラッグ中Failで`mid-drag`を含む）。17/17 PASS、修正前に失敗することを実測済み（検証結果31）。

### UB-016 グリッドの軸ラベル（座標の目盛り）が表示されない
- 発見: 2026-09-12 BH-20260912（本体Omni。UB-015で追加した`grid-submission-state`で`gridQuads=0`が常態なことに気づいて発見）
- 対象Scene: 全Scene（EarthToMoon／Galaxy／LogicalTransform／LogicalOriginalTransformで`gridQuads=0`を確認）
- 対象機能: `OmniEditorSpatialBoundary.DrawFixedAxisLabels`／`DrawGuiLabel`／`ResolveGpuGridFont`
- Severity: Medium（座標の目盛りが読めない。グリッドだけでは「今どのスケールを見ているか」が分からず、Omniの中心機能である巨大スケール表示の意味が落ちる）
- 状態: Verified（2026-09-12の「検証状況」の修正前後の実測と回帰テストによる。一覧はVerifiedだったが、この状態行だけ更新漏れでFoundのままだったのを09-15に修正）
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
- 関連ファイル: `Assets/Omni/Core/Editor/Viewport/OmniEditorSpatialBoundary.cs`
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
  - `run-editmode-tests:Omni.Editor.Manager.Tests.OmniEditorSpatialBoundaryTests` **passed=56, failed=2**。失敗2件は既知の`1e40`／グリッド刻み系（変更前HEADでも失敗、本ログ記録済み）。新規2件はPASS（54→56）。 （2026-09-15追記: `f303c50b`でテストが置き換えられ解消。`OmniEditorSpatialBoundaryTests` 60/60 PASS）
  - `run-editmode-tests:Omni.Editor.Manager.Tests.OmniGridDepthRendererTests` **9/9 PASS**（UB-015の回帰なし）。
- Regression test: `Assets/Omni/Core/Editor/Manager/Tests/OmniEditorSpatialBoundaryTests.cs` に2件追加。
  - `ShouldMarkGridCacheComplete`（判定の真理値表。IMGUI縮退時は完全と認めない）
  - `MarkCompleteIsGuardedByReplayability`（`MarkComplete`の呼び出しが必ず判定を経由するソース契約）
- 2026-09-15の実行時確認（`a87a568a`後）: 原点が画面に入る姿勢で`labelRects=1, fixedCacheHit=0`、撮影で「0」ラベルの表示を確認（「2026-09-15 作業記録」節の検証結果60）。 0以外の目盛りラベル（「1000」「4000」「5000」、`labelRects=3`）も撮影で確認（検証結果67）。

### QA基盤の追加（UB-015の実測のために追加。製品挙動は変えない）
- `Assets/Omni/Core/Editor/Diagnostics/OmniSceneViewVerification.DescribeGridSubmissionState()`と自動化コマンド`grid-submission-state`を追加。グリッドがどの経路で描かれたか（GPU深度／CPUフォールバック、キャッシュ再生／完全提出）と、Mesh頂点数・描画結果・`replayResubmits`を1行で読める。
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

## 2026-09-21 追補: 巨大座標の Scene View frustum error

上記71・72・76のfrustum errorを一律に「設計上の限界」とした判断は、今回の再現条件には適用しない。描画物のないCameraでも、巨大位置で投影行列を明示代入すると `TryGetCullingParameters` が同じエラーを出し、同じ位置・near/farの自動投影では発生しなかった。Scene Viewだけ明示投影へ切り替えていた処理を修正し、自動投影を維持したままReset後に一時near/farを同期する。Logical raw、Native pivot、near/farの要求値は維持する。Grid offset移動では解消しなかったため、その試行実装は撤回した。

実Windows RMB受入ではfrustum、`IsFinite(distanceForSort)`、`IsFinite(distanceAlongView)` を別々に計数する。後者2件の過去ログには個別stackがないため、同じ根本原因だったと断定しない。証跡は `TestResults/SceneSweep/Interactions/<Scene>/<RunId>/result.json` と同じrunの入力JSON・画像へ保存する。
