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
| 検証側（`OmniVerification.Tests`）の名前指定 | `run-verification-tests:<完全修飾名>`（`run-editmode-tests:` はManager側のテスト専用。Scene単位の検証はこちらで1クラスずつ実行する） |
| Radial Shader 変換・Forward制約 | `run-shader-pipeline-validator-tests` |
| Shader Graph の変換できる範囲と契約（Cosmic の Graph と深度の確認用 Graph の変換、拒否する SubTarget、標準・DOTS バリアントのコンパイル） | `run-editmode-tests:Omni.Editor.Manager.Tests.GraphRadialContractTests` |
| Shader Graph の視線（View Direction などの差し替え、直せない使い方の判定と Sub Graph、写しの線・冪等・コンパイル、確認済みの表と解除） | `run-editmode-tests:Omni.Editor.Manager.Tests.GraphViewDirectionTests` |
| 自作 Shader の機械判定と AI 変換依頼（Manager の Shaders タブ）。判定器（J1〜J6／G1〜G5）、黙って未ワープになる書き方の検出、生成物のコンパイル検査、確認済みの表、プロンプトの組み立てと正本の目印、結果 JSON の検査、状態の表、退避と戻し、コーディネータと見張り（判定器を差し替えた環境。待ち時間は実際には待たない）、欄の文言、GUI の契約（描画中に判定しない、一覧の位置が動かない） | 名前空間 `Omni.Editor.Manager.Tests` のクラスを、`run-editmode-tests:<完全修飾名>` で1つずつ実行する: `OmniCustomShaderJudgeTests`、`OmniSilentWarpScannerTests`、`OmniGeneratedShaderCompileCheckTests`、`OmniCustomShaderConversionConfirmationsTests`、`OmniAiPromptSourceTests`、`OmniAiPromptBuilderTests`、`OmniAiConversionResultTests`、`OmniAiConversionStateTests`、`OmniAiConversionStoreTests`、`OmniAiConversionCoordinatorTests`、`OmniAiConversionWatcherTests`、`OmniAiConversionPanelTests`、`OmniAiConversionGuiContractTests`。フィルターは完全一致なので、前方一致では指定できない。`OmniAiConversionGuiContractTests` の2件は実際にウィンドウを描画するので、Editor を前面にして実行する。fixture は `Assets/Omni/Development/Tests/Fixtures/CustomShaders/`。実行件数か結果 XML の完全修飾名で、追加したテストが動いたことを確かめる |
| 標準 URP の Module Scene の撮影が、Scene BRG が引き受ける列（Lit 系、Unlit）を取りこぼさないこと（Shader の取り込み直後に撮る。更新を進めない同期版は Omni 列が 0 画素になることも確かめた） | `run-editmode-tests:Omni.Editor.Tests.OmniStandardUrpVerificationCaptureTests` |
| デモの Shader Graph が手書きシェーダーと同じ絵になること（Moon・Earth・Neptune・Jupiter・Saturn、空 Scene・時間 0・標準描画の画素比較。`Omni.CosmicScale.Tests` 全体と一緒に実行） | `Tools/Invoke-CosmicScale.ps1 test`（`CosmicScaleAutomation` の `test` リクエスト。失敗時の絵は `Temp/CosmicGraphRenderTests`） |
| Shader Graph の標準とRadialの一致（URP の Graph 5 本の Scene、近い群と遠い群の両方、Legacy の Renderer 経路。Scene BRG は除く） | `run-shader-graph-module-verification`（先に `build-shader-graph-module-verification`）、見本の撮影は `capture-shader-graph-samples` |
| 変換保証表の更新（開発専用、Unity 6000.6.4f1 だけ。読み込んだ Scene が1つで未保存の変更が無いときだけ動く。利用者と同じ門で生成し、比較 Scene（Module 17、Graph 5、VFX 16）を撮影・採点して、合格した系統の行・除外・files だけを `Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json` へ書く。書く前に、元と出力の閉包にある `Packages/` のファイルが、この Unity の組み込みパッケージの原本（`Resources/PackageManager/BuiltInPackages`）と同じことを確かめ、違えば書かない（埋め込みで直した `com.unity.render-pipelines.universal-config` などで作った表は、変更していないパッケージを使う利用者の環境で一致しないため。開発プロジェクトの古いテンプレート由来の埋め込み版（光源数 32）は削除済みで、組み込み版（光源数 256）を使う）。書いた後に表を読み直して生成し直し、除外以外が全て保証済みにならなければ前の表へ戻して失敗にする。SSAO・Decal Graph・VFX の `VFXBasicCubeOutput` は除外に理由を載せる） | `update-conversion-guarantees`（既定は `urp,graph`。`:urp`・`:graph` で片方だけ）、`update-conversion-guarantees:vfx`（Module ごとに Play Mode をまたぐので別に1回）。数十分かかるので `-TimeoutSeconds` を長くする。Module Scene と Graph／VFX の Scene は作り直さないので、古ければ先に `build-standard-urp-verification`・`build-shader-graph-module-verification`・`build-vfx-module-verification` を実行する。証跡は `TestResults/ConversionGuarantee/<RunId>/result.json`（Run ID は UTC の `yyyyMMdd-HHmmss`）。判定の置き場は `report-conversion-verdicts`（生成しない）で読む |
| Earth to Moon デモのテスト（`Omni.EarthToMoon.Tests`。演出計算、島、月面、大気、Scene生成、乗り物Bakeの固定GUIDでの作り直しと保存済みBake（Rides・カメラのPoseBake）が今の生成器と一致すること、Player受入の契約） | `run-earthtomoon-tests` |
| 惑星表面の共有部品のテスト（`Omni.PlanetSurface.Tests`。`Assets/Omni/Demos/PlanetSurface/`） | `run-planet-surface-tests`（BRG Shaderを生成した直後の1回目だけ `SurfaceUnboundBrgGpuTests.MissingDetailAttribute_BrgPreservesMeshNormal` が失敗することがある。`Docs/CurrentWork.md` RADIAL-GEN-002） |
| Earth to Moon デモの Windows Player（D3D12）の生成と受入 | `build-earthtomoon-windows[-baseline]`（`-baseline` は Forward+ 専用スコープを止める）、`node Tools/Invoke-EarthToMoonPlayer.mjs`（2026-09-30 の合格: 通し再生 p95 11.26 ms、p99 13.46 ms）。census は variant 予算（`OmniShaderBuildGuard`）を通らないので、census が通っても実ビルドの予算超過は分からない（`Docs/CurrentWork.md` SHADER-BUDGET-001）。census の後は `Library/PlayerDataCache` を census が消すので、そのまま実ビルドしてよい |
| 描画統合回帰の生成 | `build-rendering-regression` |
| 描画統合回帰の契約 | `run-rendering-regression-contract-tests` |
| 描画統合回帰Playerの生成（Windows D3D12。Sceneが使わないShaderのvariantはビルド中だけ外す） | `build-rendering-regression-windows`（数十分かかることがあり、呼び出し側の待ち時間を超えても Editor 内のビルドは続く。終了は `Logs/Editor.log` で判定する） |
| Shader variantの実測（生き残りキーワード。対象以外はコンパイルせず、記録後にビルドを打ち切る） | `probe-shader-variants`（TMP_SDF-URP Lit）、`probe-shader-variants:terrain`（URP Terrain/Litとそのfork）。出力は`TestResults/ShaderVariants/*.json` |
| 残すShaderの計算（回帰Player、EarthToMoon、SolarSystem。ビルドせずに理由別の内訳、旧規則との差、Sceneの理由で残るRadial以外のShaderの参照元を出す） | `report-shader-closure`（`TestResults/ShaderClosure/closure-report.txt`） |
| 開発用ビルドで実際にコンパイルへ回るShaderの数（間引きを有効にしたまま、Shader・Pass・stageごとの生き残りを数え、全部外してコンパイルさせずにビルドを最後まで進める。数分） | `probe-shader-variants:census:<対象>`。対象は `regression`、`earthtomoon`、`earthtomoon-baseline`、`solarsystem`、`solarsystem-baseline`（`-baseline`はForward+専用スコープ無効）。出力は`TestResults/ShaderCensus/<対象>/census.json`と`summary.txt`。Playerは`Temp/OmniShaderCensus/<対象>`へ出し、通常の出力を上書きしない（Shaderが無いので動かない）。ビルドの副作用（`Assets/Settings/PC/*.asset`、VFX生成物など）は通常のビルドと同じく残るので戻す。直前のPlayerビルドの工程別時間と収録したShaderの大きさは `report-last-build-steps`（`TestResults/BuildSteps/latest-build-steps.txt`） |
| Shader切替の履歴に残るMaterialのkeywordのうち、Shaderが宣言しないもの（切替中＝Radial有効で実行。`_EMISSION`のErrorログの調査に使った） | `report-material-keyword-mismatch`（`TestResults/MaterialKeywords/keyword-mismatch.txt`） |
| Shader keyword の方針の検査（`Docs/ShaderVariantPolicy.md`。fork と URP 原本の keyword 集合、手書き Shader の Budget） | `report-shader-keywords`（`TestResults/ShaderKeywords/keyword-report.txt`）、`run-editmode-tests:Omni.Editor.Manager.Tests.OmniShaderKeywordInventoryTests` |
| Checker Decal専用Sceneの生成（固定fixture `Decal.unity` と、開発環境の目視デモ `DecalOctaveDemo.unity` の両方） | `build-decal-verification` |
| Forward／Forward+ の照明の経路（通常の Renderer と素の BRG に、メイン・点・スポットの光と影が当たるか。標準の URP の制限の実証） | `build-forward-lighting-paths`（Scene の生成）、`capture-forward-lighting-paths`（撮影して採点。`Logs/OmniForwardLightingPaths/<RunId>/result.json`。GPU が要るので `-nographics` のバッチでは撮れない。Editor を前面にする） |
| Functions検証Sceneの共通操作と一覧 | `run-functions-verification-tests`、`build-functions-verification-list`、`install-verification-scene-controls` |
| 実旧床UV式の独立した比較デモ | `build-legacy-floor-uv-demo`（専用Shaderのみ）、`build-floor-uv-demo-scene`（永続Scene/材質/mesh）、`run-legacy-floor-uv-demo-tests` |
| DecalのView Scale不変性 | `run-decal-verification-tests` |
| BRG入力8件の実行順切分け | `run-decal-input-only-tests`（入力のみ8件）、`run-decal-surface-input-sequence`／`run-decal-checker-input-sequence`（各先行checker 8件＋入力8件）、`run-decal-preinput-without-demo`（先行20件＋入力8件）、`run-decal-preinput-with-persistent-demo`／`run-decal-preinput-with-legacy-demo`（各床デモ2件を追加して30件）、`run-decal-flooruv-input-sequence`（両床デモ4件＋入力8件）。全34件で過去に観測した履歴依存の調査用であり、個別の合格は全件の代用ではない。 |
| Terminal通常LitのUV校正 | `capture-terminal-lit-floor-calibration`（Step `0.01 → 1 → 0.1 → 0.01`、各Stepで6枚・計24枚を撮影。実材質の最終受入ではない） |
| 同一カメラ・材質・View ScaleでのBRG再構築前後の実描画 | `run-decal-brg-rebuild-test`（独立ID描画なし。`TestResults/DecalBrgRebuild`へ色・深度・カメラ別packet/culling記録） |
| Terminal実Game CameraのView Scale・Projector分離比較（RenderRequest） | `capture-terminal-decal-octave-isolation` |
| Terminalの自然Game ViewのView Scale往復撮影 | `capture-terminal-natural-gameview`（既存Game View RTを直接保存。RenderRequestなし） |
| Terminal自然Game Viewの床描画・色固定の証明 | `capture-terminal-natural-floor-proof`（同じMainCameraで `.01 / 1 / .01` の各StepをDepth観測OFF→ONの6自然フレームで撮る。ONでは同一revisionの実Camera raw depthと元床Meshの独立Picking/DepthOnlyを照合し、下41%・2px侵食・1万画素以上の固定床maskを作る。後続床mask欠落0、各OFF/ON・Step間・往復の床色差は平均RGB絶対差≤1/255かつ最大channel差≤8/255を要求。観測passの影響、Depth不一致、復元失敗は不合格。`TestResults/TerminalNaturalGameView/<RunId>/capture-report.json` と画像、深度診断を確認する） |
| Terminalの自然Game Viewでの影対照 | `capture-terminal-natural-shadow-control`（元の影／Light.shadows=None／復元の各3枚、計9枚） |
| Terminal実材質の部品別模様診断 | `capture-terminal-decal-decomposition`（床のみ → 床＋Mesh Decal Ring → 床＋寄与のあるProjector 1個） |
| 回帰用 VFX fixture 6資産の作り直し（開発環境のみ。作った `.vfx` をコミット） | `author-rendering-regression-vfx-fixtures` |
| 描画統合回帰 VFX 6資産の Radial のパッチ（無ければ取り込み直す） | `generate-rendering-regression-vfx`（6/6 Ready 必須） |
| 描画統合回帰 Play 状態 | `open-rendering-regression` → `enter-playmode` → `rendering-regression-state` |
| 描画統合回帰の証拠採取 | `capture-rendering-regression`（PNG/JSON。期待値未採点は `NotRun`） |
| 既存 Radial Shader の差分再生成 | `generate-stale-radial-shaders` |
| URP Lit の利用者向け生成経路の限定再生成 | `generate-radial-user-lit-sidecar`（既存GenerateでUser Litと共有HLSLを更新。製品Litの再生成とは別） |
| 生成 Shader のコンパイル診断 | `check-generated-shader-errors` |
| Logical投影・Camera別View Scale・選択ナビゲーション・Scene View境界 | `run-logical-projection-regression-test`（NearClipCameraState／RadialCameraViewScale／RadialStandardCulling／RadialViewScaleFeedback／NavigationSelectionTargetRegistry／設定元Cameraへの一回同期／Camera packet requirementsの合成とveto） |
| 段階Scene | `run-interaction-stage-tests` |
| BRG resident | `run-brg-resident-regression-tests` |
| Radial恒等（`RadialIdentityWarp`） | `run-editmode-tests:Omni.Editor.Manager.Tests.RadialIdentityWarpTests`（ワープ中のCameraで印のRenderer／Terrainだけが恒等の値・実Transform・native Boundsになり、隣の印の無い対象は対数のままであること。TerrainはpatchではなくTerrain本来の描画。Scene BRGから外れること） |
| Scene BRG sidecar準備・生成器 | `run-editmode-tests:Omni.Editor.Manager.Tests.RadialBrgSceneMaterialCollectionTests`（include先の入力struct、失敗時に先行sidecarを書き換えないこと、実SceneのGUID命名・Shader参照・Pass・Keyword・RenderQueue・Property・全PassのDOTS variant compile）、`run-editmode-tests:Omni.Editor.Manager.Tests.RadialSceneBrgPreparationStatusTests`（準備完了／準備中／失敗／Legacyで不要の分類）。`run-editmode-tests:Omni.Editor.Manager.Tests.RadialBrgTerrainInputRewriterTests`（Terrain入力変換と、Functions検証Scene 13〜16をLegacyとScene BRGで撮影し、03_Litを対照に可視形状・色・マゼンタ・BRG所有・SRP Batcher互換コードを比較。RadialCamera版は同じScene群を標準（RadialCamera無効）・Legacy対数・Scene BRG対数で撮り、BRGとLegacyの一致に加えて対数側で深度が実際に変わったことを確認する。結果は `TestResults/BrgTerrainInput/<時刻>/report.json`（RadialCamera版は `<時刻>-radial`）。検証対象Sceneが既に読み込まれていれば開かずに失敗する）。実Editorの状態は `scene-brg-preparation-status` で読み取り専用に確認し、検証Sceneは `open-scene-single:<path>`／`open-scene-additive:<path>` で開く（Singleは未保存Sceneがあれば中止）。Manager操作の受入はOS入力で行い、状態コマンドの結果と対応付ける。準備完了はBRGの描画受理を示さないため、ConsoleのBatchDrawCommand拒否とGPU画像を別に確認する。 |
| Scene BRGのObject MotionVectors | `open-scene-single:Assets/Omni/Core/Verification/Functions/Shaders/Modules/01_BakedLit.unity`、`enter-playmode`、`capture-brg-motion-vectors`、`exit-playmode`。Play中に、Scene BRGと標準URPの対照を、`RenderingRegression_ForwardRenderer` の無効化したCameraで1フレームずつ描く。物体をCameraの横方向へ動かして、URPのMotionVectorsを複製・同期で読み戻す。合格条件は、対照が期待値の±20%に入ること、BRGが所有されたうえで期待値の±20%に入ること、止まって5フレーム後のBRGが0であること。LegacyのRadialは、Play中の二次Cameraに写らないため参考値として記録する（`CurrentWork.md` の RENDER-BRG-MV-001）。検証中は対象以外のRendererを無効にし、対照と対象をLayer 29／30へ移す。Sceneは保存しない。結果は `TestResults/BrgMotionVectors/<時刻>/report.json` と速度画像。 |
| Play中の標準／対数切替（RadialCameraToggle） | `run-editmode-tests:Omni.Editor.Manager.Tests.RadialCameraToggleTests`（対象解決・enabledの書換え・通知の回数）。画面上のボタンとF8は、対数Sceneを開いて `enter-playmode`、`play-attach-radial-camera-toggle`（Play中だけ付与し、Play終了でSceneへ残らない）の後にOS入力で操作し、`radial-camera-toggle-state` で `radialEnabled`、Panelが受けたPointer操作（`pointerLog`）、ボタン中心で各Panelが拾う要素を確認する。外部入力のクリックがボタンへ届かない回があった（原因は未確定）ため、成否は `radialEnabled` だけでなく `pointerLog` の `down->omni-radial-camera-toggle click` で判定し、届かない場合はカーソルを一度別の位置へ動かしてから押し直す。描画差分はカメラに物体が写るScene（例: `DotsRadialResearchBase`）で撮影して比べる。 |
| Galaxy相互作用 | `run-galaxy-interaction-regression-tests`（Scene View の操作テスト。Galaxy 本体は2026-10-13に削除済みで、Scene は不要） |

描画統合回帰の Case、Scene、結果状態と保証境界は [RenderingRegression.md](RenderingRegression.md) を参照します。`Unsupported` と `NotRun` は Passed に集約しません。

コマンド追加・削除時はこの表を更新する前に、実際のValidateScriptと自動化テストを照合します。

### Functions検証Sceneの共通操作と一覧

`Assets/Omni/Core/Verification/Functions/` の検証Sceneは、それぞれ単独で開いてScene ViewとPlayの両方で確認できます。入口は `Functions/FunctionsVerification.unity` です。一覧はFunctions配下を走査して作り（`build-functions-verification-list`）、Scene ViewのOverlayとInspectorからは各Sceneを開き、PlayではSceneをSingleで読み込みます。Sceneを追加・削除したら一覧を作り直します。一覧とフォルダの一致は `FunctionsVerificationLauncherBuilderTests` が検査します。

各Sceneの主Camera（自由飛行つきのCamera）には `OmniVerificationSceneControls` がちょうど1つあります。

- **Radial／標準の切替**: Edit ModeではScene Viewの「Omni Verification」OverlayとInspectorのボタン、Play中は画面左上のパネルから行います。RadialCameraの`enabled`だけを切り替えます（Edit ModeではUndo可能で、Sceneはdirtyになります）。有効にしたとき、Scene Viewが基準のRadialCameraを持っていなければそのCameraを選びます。RadialCameraの無いScene（`EarthToMoonStandardComparison`）は標準描画だけです。
- **Motion**: `OmniVerificationMotion` の対象をPlay中だけ左右へ往復させます。既定は停止で、停止すると開始位置へ戻します。Edit ModeではSceneを動かしません。対象を持つのはShader Module（元Shader／Omniの組）だけで、ほかのSceneは「none」です。
- **Motion Vectors**: URPのRendering Debuggerの `DebugFullScreenMode.MotionVector` を画面全体に出します。URPはこの表示だけではMotionVectorsを作らないため、表示中はそのCameraにMotion入力を要求する空のPassを積みます。Rendering DebuggerはEditorと開発ビルドにだけあります。
- **一覧へ戻る**: 一覧から開いたときだけ表示します。

Scene固有の操作（Bake／Captureなど）は、メニューではなく対象SceneのOverlayとInspectorに出します。Editorのstaticメソッドに `OmniVerificationSceneAction(scenePath, label)` を付けると登録され、`/` で終わるpathはそのフォルダ直下の全Sceneが対象です。`Tools/Omni/` 配下のメニューは検証・開発用途を含めて登録しません（`OmniEditorPolicyTests`）。全Lighting Sceneの一括Bakeなど複数Sceneにまたがる開発操作だけを `Window/Omni Development/` に置きます。Core・デモ（`Assets/Omni`）にある `Window/Omni Development/` の項目は、`#if OMNI_DEVELOPMENT` の中で登録します（2026-10-09 ユーザー判断: メニュー項目だけを開発プロジェクト限定にし、コードと生成器・自動化コマンドは配布に残す）。`OMNI_DEVELOPMENT` は開発プロジェクトの ProjectSettings（Scripting Define Symbols の `Standalone` と `WebGL`）だけが定義し、配布のパッケージ・デモのプロジェクトは定義しないので、利用者のメニューには出ません。Editor のコードは有効なビルドターゲットの定義でコンパイルされるため、ビルドする全プラットフォームに定義が要ります（無いターゲットへ切り替えるとメニューが消えます）。`[MenuItem(path, true)]` の有効判定が false を返すと項目は灰色になるだけで隠せないので、`#if` で属性ごと外します（アセンブリの versionDefines はパッケージ名とUnityの版しか見られず、ファイルの有無では定義できません）。メニューの関数が呼ぶ生成器と、`OmniOpenEditorAutomation` のコマンドはメニューを経由しないので、配布でも開発構成でも変わりません。囲み方は、`Packaging/validate_packages.py`（配布物の C#）、`Packaging/tests`（`Assets/Omni` の元ソース）、`Packaging/unity-validation`（導入したプロジェクトに `Window/Omni Development/` が登録されていないこと）、開発プロジェクトでは `OmniDevelopmentMenuTests`（定義の有無とメニューの登録）が検査します。

共通操作の配線は、各生成器（Decal、Depth、Lighting、Rendering Regression、Standard URP Module）が主Cameraを作るときに行います。既存Sceneへは `install-verification-scene-controls`（メニュー `Window/Omni Development/Verification/Install Verification Scene Controls` は開発プロジェクトの `OMNI_DEVELOPMENT` でだけ表示。コマンドはメニューに依存しません）が明示カタログの主Cameraへ冪等に追加します。回帰は `run-functions-verification-tests` で確認します。

### 床UVの実旧式との比較

`Decal Octave Demo` ウィンドウ下段の「床 UV デモを開く」は、投影比較とは別の `Assets/Omni/Development/Scenes/FloorUvDemo.unity`（開発環境だけ）を開きます。「現在の床 UV 補正」と「実旧式の床 UV 補間」を選び、`0.01 → 1 → 0.01` を比較します。投影ProjectorはOFF、対数形状・深度はONのままです。同じ橙／青16×16 checkerと粗い2三角形の平面で、実旧式のUV補間誤差を見やすくします。Terminal元meshや旧Projector復元の完全再現ではありません。

床だけを既存のBRG除外指定でNative/Legacyへ固定し、全体backendは変更しません。現在式／旧式の材質とquadは永続assetなので、式とStepの変更はUndoでき、そのままScene保存・再読込みできます。窓を閉じても設定は戻りません。Play中、Projector有効、未知の材質/Shader/meshなど前提外の状態では切替を拒否します。

初回生成・再生成は、別Sceneを開いた状態で下段の明示生成ボタン、または `build-floor-uv-demo-scene` を使います。開いているFloorUvDemo、未命名Scene、未保存の元DecalOctaveDemo・生成assetがあれば停止します。元Sceneをリロードせず、active Scene・dirty・Lightmap配列とmodeを保持します。再生成は専用出力を更新しGUIDを維持します。途中失敗時は既存の専用Scene本文を復旧しますが、全生成assetをまとめたトランザクションではありません。

検証専用Shaderは現在の共通Litを複製し、UV/Lightmap UVの頂点側乗算とfragment側除算だけを逆適用します。元Shaderと製品HLSLは変更せず、指定アンカーの欠損・重複は失敗とします。出力のsource SHA/GUIDと旧版根拠は専用 `provenance.json` に記録します。`run-legacy-floor-uv-demo-tests` は生成契約、保存コピーの再読込み、一時診断床と永続デモそれぞれの新旧6撮影を検査します。初回の実床色と深度から固定した領域を維持し、深度欠落0・同Stepの新旧深度一致・両式の往復復帰を要求します。結果は `TestResults/DecalLegacyFloorUv/<RunId>/historical-uv.json` です。

### Decal 系3シーンの対応

名前が似ているので取り違えないでください。3つとも同じ生成器（`DecalVerificationSceneBuilder`）が作り、Camera・Receiver・Projector の名前は共通ですが、Hierarchy のルート名が違います。

| Scene | 場所 | ルート名 | 目的 | 配布 |
|---|---|---|---|---|
| `Decal.unity` | `Assets/Omni/Core/Verification/Functions/` | `Decal Fixture` | 自動検証の固定fixture。cyan／magenta 64×64 の投影checker（`run-decal-*` が使う） | 配布する |
| `DecalOctaveDemo.unity` | `Assets/Omni/Development/Scenes/` | `Decal Octave Demo` | 目視デモ。Terminal と同じ Decal Graph の橙／青 16×16。`Decal Octave Demo` ウィンドウが操作する | 開発環境だけ |
| `FloorUvDemo.unity` | `Assets/Omni/Development/Scenes/` | `Floor UV Demo` | 床UV補間の新旧比較。`DecalOctaveDemo` の複製で、床と材質だけが違う（Projector は OFF） | 開発環境だけ |

`Decal.unity` と `DecalOctaveDemo.unity` は、1つに統合しません。テストが別アセット・別GUIDを要求し（固定fixtureへ目視デモの材質を入れない）、Terminal の Decal Graph は配布物に入れられないためです。

### DecalのView Scale比較

目視確認は `Window > Omni Development > Verification > Decal Octave Demo` を開きます。「目視デモを開く（DecalOctaveDemo、Terminal 橙／青）」で `Assets/Omni/Development/Scenes/DecalOctaveDemo.unity`（開発環境だけ）を開き、Terminal本体と同じ元Decal Graphを通常変換した橙／青16×16 checkerを表示します。床は赤／緑で、投影範囲には位置比較用の固定枠があります。View Scale M `1 / 0.1 / 0.01` と投影材質を切り替えます。対数対応OFFは未変換の元Graphによる負例で、旧不具合の完全再現とは異なり、投影領域の変化や消失も起こり得ます。Scene参照だけをUndo付きで変更し、材質assetは変更しません。ウィンドウを閉じてもDemo Sceneの設定は自動復元しません。目視デモを保存しても、自動受入用の `Functions/Decal.unity` の固定64×64 fixtureは変わりません。

`build-decal-verification` は配布する `Assets/Omni/Core/Verification/Functions/Decal.unity` の固定fixtureと、開発環境の `DecalOctaveDemo.unity`（ルート名 `Decal Octave Demo`）の目視デモを生成します。不透明なcyan／magentaの64×64投影checker、赤／緑の64×64床checker、Terminal Graph用の橙／青16×16 checkerは別資産です。デモが未生成の場合はウィンドウの初回Openでもこの生成を行います。通常のUI切替と異なり、生成操作は両検証Scene・生成材質を更新します。元Sceneを加算生成後に復元し、LightmapSettingsの配列・modeと既存GUIDを保持します。生成対象Sceneが既に開いている場合は保存済みEdit Modeを要求し、他の未保存Sceneはリロードしません。URP Litの床へURP DecalProjectorを投影するfixtureで、VFX Decalとは別の検証です。

`run-decal-verification-tests` は設定済みのDBuffer経路をForward／Forward+、Legacy／BRG、原点／Terminalと同じroot平行移動 `(74, 364, -2419)` で描画します。床checkerと投影checkerを別々に測り、RadialのView Scale M `1 / 10 / 100` の色分類と位置を比較します。M が大きい領域は `Checker_RemainsDrawnWhenViewScaleIsLarge`（M = 2^10 / 2^30 / 2^60 / 2^70、Forward+、原点／Terminal、Legacy／BRG）が、投影checkerが M=1 と同じ位置に描かれ続けることを、床だけの対照（Projector無効）つきで測ります（輝度は床の変化と比べます。床だけでも M が大きいほど輝度が下がるため）。Scene View の客観（視点 E が写像中心 C から離れた比較表示）は、Omni.Manager.Tests の `DecalComparisonSceneViewTests.ObserverEye_KeepsDecalOnItsFootprint`（`run-editmode-tests:<完全修飾名>`）が、E を C から 0 / 1 / 3 / 8 m ずらし（M = 2^7、M = 1）、足跡の境界を C# 側の写像で画素へ写した予測多角形の内側を投影checkerが埋め、外へはみ出さないことを測ります（E = C は予測自体の自己検証）。Legacyの投影checkerにはStandard比較も含みます。GPU ID maskに加えて両色が十分に描かれたことを確認し、結果を `TestResults/DecalSurfaceOctave/<RunId>/` と `TestResults/DecalOctave/<RunId>/` に保存します。

`run-decal-demo-tests` はデモ生成時のLightmap/未保存Scene/GUID保持、Terminal checker資産、Terminal位置・Forward+・BRGの7フレーム比較を絞って実行します。設定変更後にEditor更新を1回跨ぎ、変換済み `.01→1→.01`、未変換の同往復、変換済みへ復帰を撮影し、独立ID描画は全本描画の保存後に行います。自然Game ViewのRT読取りとは異なり、各フレームのSingleCameraRequestです。未変換側が消える場合は、床の実深度・下地checkerの存在・対応版へ戻した一致を確認した上で「投影欠落」と記録します。「旧バグの滑り再現」や「背景画像の一致」と同一視しません。結果は `TestResults/DecalTerminalGraphChecker/<RunId>/result.json` です。

加算生成を行う前に、開いている未命名Sceneは一度保存してください。未命名Sceneがある場合は生成資産を更新する前に理由付きで停止します。既存の保存先がある別Sceneの未保存変更は、生成時に保存・破棄しません。投影欠落の色評価では最初の画像からcheckerの評価領域を固定し、固定枠は色の分母に含めません。実深度の存在確認は独立IDの内部全体で維持します。

Terminal本体は専用Sceneの合格だけで受け入れません。保存済み `TerminalScene.unity` を同一Game Camera／BRGで開き、`capture-terminal-decal-octave-isolation` で `0.01 → 1 → 0.01` を撮影します。Projectorを全て一時的に無効化して床との差を分離し、Projector有効時の下半画面への寄与が不足するとコマンドは失敗します。出力は `TestResults/TerminalDecalOctave/<RunId>/` です。Scene View、Player、Screen Space Decal、VFX Decalの受入へは一般化しません。

`capture-terminal-decal-decomposition` は最初にopaque床候補を列挙し、各候補単体と全sceneの実カメラ深度が下41%で一致する面積から前景床を選びます。一致面積10000画素以上かつ一意な最大候補を要求し、32候補を超える場合や曖昧な場合は未検証として停止します。元の材質・ライト・後処理と実MainCameraを保ち、カメラのレイヤーフィルターとProjectorの一時的な有効状態で床のみ、床＋Mesh Decal Ring、床＋床への寄与が確認できたProjector 1個を分離します。Renderer.enabledとBRGの登録数を維持し、対象外RendererのGameObjectを一時的な未使用レイヤーへ移します。非表示物体の影は残り得るため、物体自体を無効化した照明条件と同一とは扱いません。各段階で `0.01 → 1 → 0.01` を撮影し、床だけの実カメラ深度から固定した画素範囲、描画存在、Camera別のカリング状態、BRG世代を確認します。結果は `TestResults/TerminalForegroundDecomposition/<RunId>/decomposition.json` と各PNG／EXRです。RGB差は模様の変化を調べる入口であり、UV滑りや最終受入の証明ではありません。切替後は元のレイヤー／camera mask／Projector／Stepへ戻します。

`capture-terminal-natural-gameview` は既存のGame Viewをそのまま使い、実MainCameraの新しいRadial packet（Camera Component Entity ID、frame revision、Step）と描画context完了を照合した後、通常描画のRTを保存します。カメラ姿勢、Logical位置、画角、BRG世代、材質を変えず `.01 → 1 → .01` を撮影し、元Stepとdirty状態を復元確認します。結果は `TestResults/TerminalNaturalGameView/<RunId>/capture-report.json` とPNGです。RTが一意でない場合や30秒以内に対応フレームを得られない場合は失敗とし、撮影成立を画像の模様不変性の合格とは扱いません。

部品別診断の追加対照では、既存3段階の後に全Projectorを無効にし、同じBRG世代のまま `Light.shadows = None` と元の影設定でそれぞれ `.01 → 1 → .01` を比較します。変更する照明入力はリアルタイム影設定だけで、baked shadowは除去しません。影設定とLightのdirty状態を例外時も復元・照合します。影を無効にして差が消えても製品の修正完了とは扱わず、UVと影の原因を分ける対照に限定します。

`capture-terminal-natural-shadow-control` は同じ影の対照を、元のTerminal全体を表示した自然Game Viewで行います。元設定・影なし・元設定へ復元の順にそれぞれ `.01 → 1 → .01` を撮影します。Light.shadows以外のLight設定は変更せず、各フレームのLight状態と同じBRG世代を検査し、例外時も元値・serialized設定・dirtyを照合します。通常撮影同様に `TestResults/TerminalNaturalGameView` へ記録し、実際に床が描かれたかは画像を独立に確認します。即時RenderRequestの成功や背景一致をこの自然描画の合格根拠にしません。

`Tools/Invoke-OmniDecalGate.ps1 -Command <command>` は対象Gateの応答、実装のSHA-256、今回の結果XMLを `TestResults/DecalAcceptance/<RunId>/` に保存します。テストGateは現在の要求より古いXMLを拒否し、追加されたDecalテストの完全修飾名と成功件数も確認します。captureコマンドの終了成功は撮影完了を意味し、模様の不変性が合格したことを意味しません。

床入力の回帰にはNormal、Alpha、static Lightmapも含めます。対象床以外を無効化した入力fixtureでは、実カメラの不透明床Depthから固定maskを作り、最初の赤／緑checkerが実描画されていることも必須とします。AlphaはForward・DepthNormals・DepthOnlyの穴の一致を、LightmapはUV0と異なるUV1／STのcheckerを測ります。BRGのdynamic Lightmap供給とは別の検証です。反復する床入力8件だけは容量節約のためHDR・Depth・Normalsをメモリ上で測定し、PNG・JSON・数値結果を保存してEXRを省略します。各Runの`evidence-policy.txt`に明記し、他の詳細撮影は従来どおりEXRを保存します。Shader診断の`IsPassCompiled`は撮影外のkeyword状態に対する問い合わせであり、URPがPass内で使用した全variantの準備完了を直接証明しません。

`run-decal-brg-input-diagnostic` は同一コンパイルの4ケースで公式描画要求の入口だけを交互に切り替えます。これは `run-decal-verification-tests` の本体ケースから分離した診断Gateです。全ケースをForward+・原点・BRGに固定し、描画前のresident GPU読み戻しと独立ID footprint描画は無効にします。実選択はテスト出力および各shader-before/after JSONの`captureRequest`へ保存します。一般のSurfaceInputs検証はSingleCameraRequestを維持します。この比較だけで描画要求入口やフレーム終了処理を原因と断定せず、各条件の色・深度・法線が実描画されているかを個別に確認します。

通常Lit校正は各Stepでblack／white／gray／UV ramp／U shift／V shiftを撮影し、最後に保存済みCamera snapshotによる独立ID・深度の床maskを作ります。最低gain、全強信号領域のgray応答、既知UV shiftが成立しない場合は`diagnostic-not-passed`を維持します。Step間比較には共通maskと最初のStepで固定した有効maskの両方を使います。結果は`TestResults/TerminalLitFloorCalibration/<RunId>/calibration.json`。材質・Projector・Renderer・後処理・Step等は復元します。この校正だけから、Mesh Decal、Projector、実材質の最終合格を宣言してはいけません。

Editorを使えない間は、次のオフライン検証を利用できます。どちらもAssetsを変更せず、Unityへコマンドを送信しません。

- `Tools/Invoke-OmniDecalInjectorOfflineTests.ps1`: 実InjectorをUnityログだけのstubとともにコンパイルし、Graphのコピーに対してAlpha値・接続の保持、再注入の冪等性、未対応構造の拒否を確認します。結果は `TestResults/DecalInjectorOffline/<RunId>/result.json`。Shader import、AssetDatabaseの復旧、GUID参照、GPU描画はこの結果では保証しません。
- `python -B Tools/Measure-OmniDecalCaptures.py <保存済みTerminalDecalOctaveディレクトリ> --output <結果JSON>`: EXR/PNGの上下方向を確認し、法線で抽出した水平面の内部についてProjector有効／無効の差と往復差を集計します。入力画像のSHA-256も保存します。対応する入力は既存isolationコマンドの非圧縮float RGBA EXRとReinhardプレビューPNGです。物体IDによる床の確定やUV出力の検証を代替しません。

BRG所有Rendererを独立のID／DepthOnly passで測る場合、元RendererのMPBが本描画と同じとは限りません。撮影時のRadial frameとLogical poseから描画条件を再構成し、カメラ行列と深度規約も照合する必要があります。色の`half`出力とfloatのCamera Depthを比較する場合は、実際の量子化誤差を記録してから許容差を判断します。空maskや精度不一致を、単に閾値を緩めて合格にしません。

### 外部編集とStandard URP Module

複数のC#、テスト、asmdefを外部から変更する場合は、`begin-external-edit-batch`が返したtokenを保持し、編集完了時に`end-external-edit-batch:<token>`を1回だけ実行します。通常の`refresh`はAssetDatabaseによる変更検出へ委譲し、強制コンパイルは`diagnostic-force-script-compilation`だけで明示します。応答の`assetRefreshes`、`compilationRequests`、`tundraCompletions`が1編集バッチにつき各1回を超えた場合は合格にしません。

Standard URP ShaderのModule Scene（`Functions/Shaders/Modules`。カタログの手書きShader 17組と、変換できないShaderの負例1つ）は `build-standard-urp-verification` で作り直し、各Sceneの主Cameraで撮影します。各Sceneは左からURP本来のShader、Radial恒等、Radial対数の3列で、3列は同じ色の材質を使います（見比べのため。明るさの差は描画の差として読みます）。Radial恒等は対数と同じOmni Materialに `RadialIdentityWarp` を付けた物（TerrainはTerrainに、Explicit PassのModuleは恒等の値のMaterialPropertyBlockで描く）です。URPの列はScene BRGから外し（`RadialSceneBatchRendererExclusion`。Scene BRGはMaterialのRadial版で描くため）、URPのRendererのまま描きます。ライト、影を受ける床、主Camera（RadialCamera、自由飛行、共通操作）と往復対象を持ちます。Sceneの説明と3列の見出し（URP／Radial identity／Radial log）は主Cameraの共通操作（`OmniVerificationSceneControls`）が持ち、Play中は画面上に、Edit ModeではScene Viewに出します（3D文字の資産は使いません）。撮影では床を隠し、Shaderを同期コンパイルにして（通常のRendererにしか効かない）、撮影の前にEditorを2回以上更新し、保留中のShaderコンパイルが無くなるまで待ちます（Scene BRGのdraw commandは、Shaderが使えるようになった直後はEditorが更新するまで描かれず、同じ更新の中で何度描いても変わらない。待たないと、BRGが引き受けるModule（Baked／Complex／Simple Lit、Lit、Unlit）のOmni列が0画素になる。待つのは `build-standard-urp-verification`（`OmniStandardUrpShaderVerificationBuilder.BuildRoutine`）、`CaptureModuleSceneRoutine`、変換保証表の更新器が使う採点（`ScoreModulesForGuaranteeRoutine`）。上限180秒を越えたら止める。更新を進めない同期の `Build()`、Overlayの `Capture Module`、`ScoreModulesForGuarantee`（呼び出し元の無い同期版）は待たないので、Domain Reloadやshaderの取り込みの直後は列が欠けることがある。`CurrentWork.md` SHADER-VERIFY-BRG-001）。Radial有効と標準の両方で3列の画素数と平均輝度を `TestResults/ShaderVerification/Modules.json` に記録します（列の境界は、3列の固定位置を撮影画像の縦横比（640x360）で投影した中点。撮影の前のCameraの縦横比はGame Viewの大きさで変わるので使わない）。背景は撮影中だけ中間の灰色にし、黒く描かれた物体と描かれていない物体を区別します。同じフレームで、Radial恒等に比べてRadial対数が欠ける／暗くなるModuleは `radialOmniMissing`／`radialOmniDark`（対数写像だけの影響）、URPに比べてRadial恒等が欠ける／暗くなるModuleは `radialIdentityMissing`／`radialIdentityDark`（生成Shaderの忠実度）としてコマンド結果に出します（合否判定は変えていません）。Builderは開始時のScene setupを成功・失敗の両方で復元し、開始前にdirty Sceneがある場合は実行しません。Build Settingsは書き換えません（正本は先頭の製品デモと、Terminalが実行時に読み込むTerminal・Cockpit・Oasis・Gardenの4 Scene）。先頭が有効な製品デモでなければ生成を始めずに止まります。Module Sceneは生成スタンプ（`ModuleGenerationStamp`）が現行なら作り直しません。材質や配置の生成規則を変えたらスタンプを上げます。

開いているModule Sceneの切り分けには次の開発用コマンドを使います（結果は文字列で返り、Sceneは保存しません）。`diagnose-module:<variant>` は名札と床を隠して3列の画素数と輝度を測ります（`baseline`／`albedo`／`no-shadow`／`standard`／`source-shader`／`four-layers`）。`floor`系は床を残し、Terrainを無効にした撮影との差で各列の「Terrain面の画素数」（床より明るくなった画素）を数え、描画直前（beginCameraRendering）のTerrainごとのShaderとMPBの値も出します（`floor`／`floor-no-priming`／`floor-game-size`／`floor-hdr`／`floor-size:<幅>x<高さ>`／`floor-offset:<dy>`／`floor-diag:<診断Mask>`／`floor-swap`。画像は `TestResults/ModuleDiagnostics/`）。実画面のGame Viewを撮る前には `repaint-all-views` で描き直しを要求します。`diagnose-shadow:<radial|standard>[-swap]` は床の影と物体の重心を3列で比べ、`-swap` で両端（URPとRadial対数）の材質を入れ替えて差が材質と位置のどちらに付くかを区別します（Scene BRGは材質の写しで描くので、入れ替えは `scene-brg-legacy` にしてから行います）。`diagnose-assertions:<none|radial-off|名前の一部>` はPlay中に指定物を無効にして、`Logs/Editor.log` に出る `IsFinite(distance` のアサーションを120フレーム数えます（Unityのネイティブアサーションは `Application.logMessageReceived` に届きません）。

### Radialの生成物と保存状態の確認

保存するSceneは元の資産だけを参照します（`RadialGenerator.md`）。次の開発用コマンドで確かめます（Sceneは保存しません）。

- `report-scene-references`: ロード済みSceneの切れた参照（Missing）、生成物（`Assets/Radial`）への参照、Omni Shaderの材質参照を数えます。Scene名の後ろの `*` は未保存、`{…}` は少数のRootの名前です。
- `report-rendering-switch-state`: 統合切替の判定に使う状態（有効なRadialCamera、適用済み・未ワープ・診断・Radialネイティブ等のスロット数、解決できない元Material）を返します。事後検証で失敗した理由の切り分けに使います。
- `discard-active-scene-changes`: アクティブSceneの未保存の変更を捨てて開き直します。Radialへの切替を保存せずに確かめた後に使います。
- `open-empty-scene`／`discard-scenes-open-empty`: 空の新規Sceneだけを開きます。後者は未保存の変更を捨てます。既存Sceneの状態に依存するテストを、何も開いていない状態から実行するときに使います。
- `remove-active-scene-roots:<名前>[|children]`: アクティブSceneから名前が一致するRootを消します（既定では子を持つRootを残す）。保存済みSceneに残ったテストの残骸の掃除用です。
- `resave-asset:<path>`: Assetを変更せずに保存し直します。Unity／URPの保存時の自動更新だけで出る差分を、Omniの処理による差分と区別します。

Radial状態を前提にするテストは、Sceneを開いた直後に `RadialLoadedScenesScope.Enter(scene)` で切り替え、finallyで `Dispose` して標準へ戻します（共有のテスト補助asmdef `Omni.TestSupport`（`Assets/Omni/Development/Tests/EditMode/TestSupport/`）にあり、`Omni.Manager.Tests`と`OmniVerification.Tests`が参照します。同じ置き場に `SceneViewTestSupport.CaptureSceneView`／`Find<T>` もあります）。切替はMaterialのShaderをその場で差し替えるため、戻さないと追跡中のMaterialがRadialのまま残ります。対象Sceneを渡し、テストランナーの既定Scene（Main CameraとDirectional Light）にRadialCameraを足してdirtyにしないようにします。

## 配布物の書き出しと受入

GitHub Releases への配布は、`Packaging/`（Python のスクリプト。`Packaging/README.md`）と `.github/workflows/release.yml` が行う。タグ `vX.Y.Z` の push で、Core（`Omni-<ver>.tgz`）、Samples（`Omni.Samples-<ver>.tgz`、`com.omni.rendering.samples`）、デモのプロジェクト（`Omni.Demo-<ver>.zip`）を作り、構造の検査と Unity での検査（Package Manager での導入、コンパイル、Samples の取り込み、デモのプロジェクトを開く）が全部通ったときだけ Release を作る。以下の Unity エディター内の書き出しは、同じ収録範囲を AssetDatabase の依存の閉包つきで確かめるための手動の道で、`Packaging/packages.json` と収録範囲を揃えてある（2026-10-08、ファイル一覧と本文は同一で、`package.json` だけが `repository` などで異なる）。

配布物は2つで、メニュー `Window/Omni Development/Export Omni Package (UPM + Demos)`（自動化コマンド `export-omni-package` は同じ書き出しを**署名なし**で行う）が `TestResults/Distribution/` に書く（2026-10-08 ユーザー判断で、1つの `.unitypackage` から分けた）。

- `com.omni.rendering-0.1.0.tgz`: UPM のパッケージ（表示名 Omni、パッケージ名 `com.omni.rendering`、個人名は入れない）。`Assets/Omni/Core` の `Converter`・`Documentation`・`Editor`・`Radial/Diagnostics`・`Localization`・`Resources`・`Runtime`・`Verification` と、`Samples~/QuickStart`（Samples タブの使い方の例）を含む。依存は `package.json` に書く（URP、Input System、Timeline、VFX Graph、Cinemachine、uGUI。Entities／Entities Graphics は任意）。
- `Omni-Demos-0.1.0.unitypackage`: デモ（`Assets/Omni/Demos` 全体: EarthToMoon、SolarSystem、CosmicScale、共有部品の PlanetSurface と Materials）。取り込み先は `Assets/Samples/Omni/0.1.0/Demos`。UPM の上限（550 MB）を超えるため別にする。

メニューは、書き出しのあと本体の `.tgz` に Unity の署名（`Client.Pack`）を付ける（Package Manager の「Signature Missing」を消す）。組織IDは `Packaging/packages.json` の `signingOrganizationId`、前提は Unity Hub から起動した Editor にその組織のメンバーとしてサインインしていること。署名できなければ、tgz・デモ・マニフェストを全て消して失敗にする。署名後は、全ファイルの内容が署名前と一致し、署名のファイルがちょうど1つ増えただけかを検証する。詳細は `Packaging/README.md` の「署名」。

書き出しの前後に `OmniDistributionPackageBuilder` が検査する。違反があれば `Omni-0.1.0.dependency-violations.txt` に一覧を書き、出力した2つのファイルを消して止まる（検査に通らなかった配布物を残さない）。

- 依存の閉包: 本体は本体と package と組込み資源だけに依存する（デモへの依存は違反）。サンプルは本体＋サンプル、デモは本体＋デモに閉じる。asmdef の参照も同じ。
- 取り込み資産: 導入済み package の `Samples~` や TMP Essentials と同じ GUID の資産が無いこと。
- 標準状態: 配布する YAML 資産が `Assets/Radial` の生成物を参照せず、解決できない GUID も持たないこと。
- 個人名・利用者のフォルダ（`kazuh`、`C:\Users\`、`D:\Unity` など）が、書き出す本文に無いこと。
- 大きさ: `.tgz` が 550 MB 以下であること。

置き場所に依存しない書き方（本体の `Assets/Omni/Core` の直書きを持たない）:

- C# は `OmniProductPaths`（`Runtime/Core/OmniProductPaths.cs`）で本体の根を1か所で解決する。開発プロジェクトでは `Assets/Omni/Core`、package では `Packages/com.omni.rendering`。デモの根は `OmniProductPaths.DemoRoot`（開発では `Assets/Omni/Demos`、利用者では取り込み先）。属性の引数は定数なので、本体の置き場所に依存する値は「本体の根からの相対パス」で渡す（`OmniVerificationSceneAction`）。
- 本体のシェーダーの include は、含むファイルからの相対パス。生成するシェーダーの include は `OmniProductPaths.Combine` で書く。
- 書き出しの本文の読み替え: デモの全ての本文（C#、HLSL、Shader、Scene など）と本体の文書・保存された資産パスの `Assets/Omni/Demos` を取り込み先へ、それ以外の `Assets/Omni/Core` を `Packages/com.omni.rendering` へ変える。本体の C#・シェーダー・翻訳カタログは触らない。

デモの資産に依存する検証 Scene は、本体だけで動く小さな代わりに置き換えてある。

- GraphSamples（BlackHole／Nebula／Star／Planet）: 手書き列（デモのシェーダー）と `CosmicGraphSampleGlobals` を外した3列。球は組込み、体積プロファイルと月の画像（1024×512）は `Verification/Generated/GraphSamples` の複製。生成器 `GraphSampleSceneBuilder`（`build-shader-graph-sample-scenes`）。
- EarthToMoonStandardComparison: スカイボックスの参照を外した。
- MoonSurfaceVerification: 配布物では `Assets/Omni/Development/Distribution/PackageStandIns/MoonSurfaceVerification.unity`（地面と岩だけの Scene）に差し替える（GUID は本体の Scene のまま）。開発では本物（PlanetSurface デモの資産を使う）を使い続ける。作成は `build-package-sample-scenes`。

受入の手順:

1. 書き出し（署名を付けて配布するときはメニュー、署名なしの確認なら `export-omni-package`）を実行し、違反が 0 で2つのファイルができることを確かめる。`Tools/Test-OmniUnityPackage.ps1` が、tgz とデモの中身をマニフェストと突き合わせる（署名つきなら署名のファイルと、署名前の複製も確かめる）。
2. マイルストーンでは `Tools/Invoke-OmniCleanImportAcceptance.ps1` を実行する。Unity 同梱の URP テンプレート（`com.unity.template.urp-blank`）から、Unity Hub と同じ `-createProject ... -cloneFromTemplate` で新規プロジェクトを作り、`.tgz` を `file:` 依存で入れ、続けてデモの `.unitypackage` を取り込む（`-SkipDemos` で本体だけを試せる）。コンパイル、missing の検査、Hub の Smoke、SolarSystem デモの Smoke を行う。
   - 構成: 必須（URP、Input System、Timeline、VFX Graph、Cinemachine）は `.tgz` の依存で入る。`-WithEntities` で Entities／Entities Graphics を足す。`-WithPlayer` で Hub を含む Windows Player を作って Smoke を自動実行する。
   - 合格の条件: コンパイルエラーが 0。`Packages/com.omni.rendering` と `Assets/Samples/Omni/0.1.0/Demos` の Scene・Prefab・asset・Material に missing script／reference が 0。Shader エラーが 0。Hub の Smoke に Failed が無い（Entities が無い環境の経路は理由付きの Unsupported）。
   - 結果は `TestResults/CleanImport/<RunId>-<構成>/` の `clean-import.json`、各段のログ、`scan.txt`、`smoke.json`。
   - 検査コード（`Tools/CleanImportCheck`）は試験用プロジェクトにだけ置き、Omni の型へは反射で触れる（Omni の assembly がコンパイルに失敗しても検査コードは動く）。Smoke は購入者と同じく Hub を開いて Play へ入る。Smoke だけはウィンドウのある Editor で実行する（batchmode では VFX Graph の粒子がシミュレーションされても描かれず、VFX 系と ECS-002 の描画サンプルが 0 になる）。
   - 自分が動かす Unity を増やす前に、メモリ使用率を確かめる（80% 未満で起動可、90% 超で止めて解放）。

## Omni導入前の状態へ戻す（デバッグ用）

`Window/Omni Development/Debug/Clean Project to Pre-Omni State…` は、購入者が初めて導入する状態を再現するための開発用メニューです（`Assets/Omni/Development/Tools/Editor/ProjectMaintenance`、製品には含めない）。

- 「確認」で、戻すMaterialの数（`OmniMaterialShaderSwitchService.RevertAll` のdry run）、URPのCamera MotionVectors resourceの接続状態、削除するパスとサイズ、`Assets/Radial` のGUIDを参照している資産（削除後に参照が切れる）を表示します。確認するまで実行できません。
- 実行すると、Editor内ではOmniが書き換えた既存資産だけを戻します。MaterialのShaderを `RevertAll` で、URPのresourceを `OmniUniversalRendererResourceInstaller.RestoreDefault` で戻します。どちらかが失敗したら何も消しません。
- ファイルの削除は、Editorの終了後に外部のPowerShellで行います。Editor内で `Assets/Radial` を消すと、Scene BRGの自動準備などが生成物をすぐ作り直すためです。スクリプトは、Unity本体と同じプロジェクトのAssetImportWorkerの終了を最大300秒待ってから消します。記録は `%TEMP%\OmniProjectClean-<時刻>.log` に残ります。
- 削除対象は、プロジェクトのルート直下の許可リストだけです。
  - 既定: `Assets/Radial`（と `.meta`）、`ProjectSettings/Omni`、`Library`、`Temp`、`obj`、ルート直下の `*.csproj`／`*.sln`／`*.slnx`
  - 任意: `Logs`、`TestResults`
  - `Assets/Omni`（同梱の正本）、`UserSettings`、ルートの外、リンクとジャンクションは拒否します（`OmniProjectCleanerTests`）。
- GUIDの対応表（`Generated.manifest.json`）も消えるため、作り直したRadial資産のGUIDは変わります。実行前に現状をコミットしてください。戻すときは `git restore` と `git clean` を使います。`Assets/Radial` と `Generated.manifest.json` は追跡しない生成物なので（`RadialGenerator.md`）、Gitからは戻らず、統合切替で作り直されます。
- 共有Editorを終了させるため、自動化コマンドは用意していません。実行は利用者の明示操作だけで行います。Windows Editorのみ対応です。

## 段階Sceneと総合受入

`Tools/Invoke-OmniInteractionStageAcceptance.ps1` はS00〜S05を順に実行し、Logical、Radial、境界合成、Cache、BRGの最初の失敗層を切り分けます。S06以降のGalaxy累積fixtureと深度fixtureの役割は [Assets/Omni/Core/Verification/README.md](../Assets/Omni/Core/Verification/README.md) を参照してください。

Galaxyの最終受入は `Tools/Invoke-OmniGalaxyFull.ps1` を使用します。1回の実行は1つのRun IDに対応し、正本manifestは `TestResults/GalaxyFull/<RunId>/galaxy-full.json` です。結果XML、GPU Capture、Playerログ、性能JSONは同じRun IDに対応付けます。失敗を同じRun ID内で自動再試行して成功扱いにしません。

## 表示・ライフサイクルの確認

- Standard/Radial、Legacy/BRG、Depth/Shadow/Culling/Pickingを、対象の仕様に必要な組合せで確認します。
- 複数Camera、A→B→A、Scene Reload、Domain Reload、Scene View複数化、明示的Camera置換では、View Entity IDとScene世代ごとに状態を分離して確認します。
- Still Capture等の状態復元は、先に`SetActive`を終え、最後に親から順にLogical raw値を復元します。見た目だけでは精度保持を証明できません。
- Acceptance stateは全Scene ViewのView Entity ID、Logical pivot、rotation、size、投影、Radial状態とScene setupを同じsnapshotへ保存します。Scene setup、描画backend、各ViewのLogical raw値、Selectionの順で復元し、dirty Sceneを含む開始状態は変更を失わないよう専有セッション要求として拒否します。
- URP Render Objectsが（有効で、Layer MaskがNothingでない）Override Material／Shaderを適用する場合、その上書きpassはScene BRGが描く物体も描き直すので、DOTS variantとinstance ID初期化を満たす必要があり、Radial投影を使うときはOmni Radial BRG投影契約も満たす必要があります。Editor有効化・Player Build・製品RendererData監査は同じvalidator（`OmniRenderObjectsBrgCompatibilityValidator`）でFail Closedします。
  - Shader Graphの上書きは、BRG sidecarと同じ基準で判定します（Radial契約の宣言、`isSupported`、上書きpassのvertexに`DOTS_INSTANCING_ON`。`ShaderUtil.GetPassKeywords`で確認）。Radial化していないGraphは非互換として理由を出します。統合切替は、有効なURP資産のRender Objectsの上書きMaterialもSceneのMaterialと一緒にRadialへ切り替え、標準で戻します。
  - Editorの自動準備だけは、読み込み済みSceneに有効なRadialCameraが無いとき、Radial投影契約を要求せずDOTS variantとinstance IDだけを要求します（標準ではRadial投影を使わないため）。その状態でRadialCameraが有効になったら、描画前にRadial投影まで要求して検査し直し、通らなければScene BRGを止めます（Play中は`RadialCamera.Enabled`、Edit ModeはInspector等のプロパティ変更）。
  - 対数を使うPlayer Build（ビルドするSceneのどれかに有効なRadialCameraがある等。判定は`OmniBuildRadialScope`、`RadialGenerator.md`の「Player Build の関与範囲」）の`RadialSceneBrgBuildValidator`と、製品RendererData監査は、常にRadial投影まで要求します（そのPlayerのScene BRGはBuild SceneのMeshRendererを描きます）。対数を使わないPlayer BuildにはOmniは関与せず（Render Objectsの検査、sidecarとmanifestの準備、Sceneへのmanifestの埋め込みをしない。2026-10-09のユーザー判断）、そのPlayerはScene BRGを使わずUnityのMeshRendererで描きます。Player Buildは、Editorで今選んでいる品質レベルの資産だけでなく、ビルドに入るURP資産（対象プラットフォームの品質レベルが参照する資産と既定の資産）の全Rendererを検査し、拒否文に非互換の全件（Renderer・Feature・Material・Shaderのパス、Layer）と直し方（上書きpassを契約に合わせる／featureを無効にするかLayer MaskをNothingにする）を並べます。UnityはIPreprocessBuildWithReportの1つが失敗しても残りを呼ぶため、Render Objectsの検査とsidecar manifestの準備は同じ型の中で順に行い、Render Objectsで止めたビルドではmanifestの準備（全sidecarの生成）をしません。
- 既知のDX12 upload buffer警告は、発生条件、GPU画像、GCへの影響を記録して製品回帰と検証基盤・Unity環境の問題を分離します。

## Light Probe空間診断

Light Probe空間診断は、表示Rootに付けた `Omni Light Probe Space` のInspectorの「Validate」から実行します。Validateは読むだけでSceneを変更しません。Componentがまだ無いSceneでは、問題を検出したときに開く自動通知のウィンドウが入口になります。どちらも同じ表示部品（`OmniLightProbeSpaceReportView`）を使います。以前の `Tools/Omni/Lighting/Validate Light Probe Space…` メニューは廃止しました。診断は、Radial Scene BRGが実際に補間へ渡すsample位置をProbe範囲と比較します。通常world空間で整合するSceneにはComponentを要求せず、単一の移動済み表示Rootを原点焼成空間へ戻すことで全sampleが整合すると証明できた場合だけ、対象Root、Renderer数、修復前後のsample範囲を表示します。追加は確認後のUndo可能な1操作で行い、Sceneをdirtyにしますが自動保存しません。

自動通知のキャンセルは永続的な無視指定ではありません。同じfingerprintの連続表示だけをEditorセッション内で抑止し、InspectorのValidateは常に現在状態を再解析します。推定不一致はEditor／Build警告に留め、`OmniLightProbeSpaceRequirement` が保存されたRootについてだけ、Space欠落、baked root不一致、別Scene参照、非有限変換をPlayer Build時にFail Closedとします。

## APVとLight Probeの共通最小Scene

`AdaptiveProbeVolumes.unity` は同じ球と表示RootにAPVのProbe Volume、LegacyのLight Probe Group、および両空間契約を配置します。URP assetのLight Probe System設定により描画時はどちらか一方を選びます。移動済みRootのLegacy補間はScene BRG経路で検証し、通常MeshRendererだけの比較で保証しません。

`AdaptiveProbeVolumes.unity` を開き、Scene Viewの「Omni Verification」Overlay（または主CameraのInspector）の `Bake Legacy Light Probes` と `Bake Adaptive Probe Volumes` で各データを保存した後、`Capture Shared APV and Light Probe Comparison` を実行します。LegacyベイクはGPUがあるEditorで行い、`-nographics`を使いません。このコマンドは同じ球をLegacy A0、APV B、Legacy A1の順でStandard／Radial CameraからHDR・Depth・Normal・GPU ID maskへ撮影し、APV時のみ表示Rootの平行移動を加えて公式worldOffsetの追従を確認します。RenderTexture要求ではURPが通常CameraのVolume更新を省くため、検証コードが要求中だけCamera固有stackを構成・復元し、実描画時のBaking SetとworldOffsetも確認します。結果は `TestResults/AdaptiveProbeComparison/<RunId>/summary.txt` と同じRun IDの画像・指標ファイルへ保存します。Light ProbeとAPVの色差、および既存のStandard/Radial色差は情報として記録し、同値の合格条件にはしません。

暖色・寒色のGI Source(点光源2灯)は `LightmapBakeType.Baked` で、APVとLegacy Light Probeへ位置で変わる色付きの間接光を焼きます。Realtimeのままだと両方に一様な環境光しか入らず、Legacy/APV比較とworldOffset追従は中身のない一致になります(2026-09-25まで、ビルダーがベイク結果の `Light.bakingOutput` だけを書いていたため保存済みSceneはRealtimeでした)。`install-moving-apv-witness`(`Install Shared APV and Light Probe Fixture`)が保存済みSceneを冪等に移行し、変更したときは `rebakeRequired=True` を返すので、Legacy Light ProbeとAPVをベイクし直します。比較撮影はGI SourceがBakedでなければ失敗します。

同じ球の `LightingVerificationApvWitnessMotion` は、Play中に暖色側・寒色側へ動かし、Standard/Radial Cameraを切り替えるUIです。`capture-moving-apv-comparison` はAPV段で球を暖色側・寒色側へ置いて撮り、GPU ID mask内の平均色の暖色から寒色への変化(R−Bの差)がStandardとRadialの両方で0.01を超えることを要求します(`apvMotion.indirectLightVariation=PASS`)。GI SourceはBakedなので、動的な球はAPVだけで照らされ、この変化はAPVの間接光です。

物理表面の比較(`ComparePhysicalSurface`/`ComparePhysicalInputs`)は、標本点を撮影時に記録したView/Projection行列で投影します。撮影後のCameraは描画先を元へ戻すため、`Camera.WorldToViewportPoint` はGame Viewのaspectで投影し、画面中央から外れた球の標本が0件になりました。

既知の問題: 同じビルダーの誤りで、保存済み `Lightmaps.unity` の平行光源は意図(Mixed)と異なりRealtimeのままです。ビルダーは修正済みなので、Sceneを作り直してベイクし直すまで、Lightmap検証の結果は平行光源の焼き込みを含みません。

配布するLightmapとReflection ProbeのSceneは、開発用のURP資産（`Assets/Settings/PC/PC_High.asset`）を参照せず、有効なURP資産で描きます（`requiredPipelineAsset`は空）。`capture-lighting-lightmap`／`capture-lighting-reflection`は有効なURP資産を切り替えず、`LightingVerificationController.TryValidateActivePipeline`で必要な設定（LightmapはLight Probe GroupsとMixed Lighting、Reflection ProbeはBlendingとBox Projection）を確かめ、足りなければ撮影を止めます。開発環境では品質レベル「PC High」（PC_High）が有効な状態で撮ります。`Lightmaps.unity`の`feature`は2026-09-30まで2（TerminalLighting）で保存されていて、Lightmapの撮影は「Controllerが見つからない」で止まっていました（`CurrentWork.md`のLIGHT-CAPTURE-001）。

## 実行記録

### Scene View RMB描画エラー

`verify-sceneview:SceneCameraCullingProbe` はpreview Cameraの原点/巨大位置と自動/明示投影を比較する診断であり、製品受入ではない。`verify-sceneview:ProductSceneInteractionSmoke.HugeNative` はStandard・巨大Logical eye・報告時姿勢・cameraDistance約100で実Windows RMBを検証し、元の設定と視点へ復元する。経路名Nativeは修正前fixtureの名称であり、合格条件をその書込み方式に限定しない。

`ProductSceneInteractionSmoke.StaticOrigin`／`.StaticHuge` は静止比較。`.Variant.Origin`、`.Variant.HugeRadial`、`.Variant.HugeOrthographic`、`.Variant.HugeHiddenOverlay`、`.Variant.FlightMouseFirst`、`.Variant.FlightKeyFirst`、`.Variant.MultipleViews` は対応する実入力回帰で、HugeRadialは既存の設定元選択を必要とする。入力runは `Tools/Invoke-OmniGalaxyExternalInput.ps1 -Command verify-sceneview:<scenario>` から実行する。

各runの `TestResults/SceneSweep/Interactions/<Scene>/<RunId>/result.json` が正本。`progress.json` は途中経過であり合格証拠ではない。HEAD、対象ソースの開始・終了ハッシュ、View／Camera ID、Layoutごとのeye・pivot・offset・入力状態、入力要求／応答、ログ範囲を同じRun IDへ保存する。Consoleは消去しない。

`nativeMotion` はUnity標準飛行が計算した速度・使用済み時間と、同じLayout前後のpivotを記録する。`SceneNavigationInput.deltaTime` のgetterは時計を進めるため、計測にも使用しない。Unityの内部メンバーを解決できなければ`nativeMotionCapability=Unavailable`として記録し、例外や再解決を毎Repaintで繰り返さない。Overlay非表示のNative表示では、確認済みのnative並進をLogicalへ一度だけ積算してから表示用pivotへ書く。Camera置換、別所有者によるpivot／姿勢変更、非有限値は採用せず、Camera設定の速度・加速・イージングは変更しない。

3種類の描画エラーに加え、破棄済みCameraのMissingReference、`SceneViewMotion.SetInputVector` のNRE、その他のError／Assert／Exceptionをworker threadも含めて捕捉する。合否は入力完了・画像取得・状態復元後に確定する。Omni入力には適用済みDragと完了診断、Unity標準入力にはbridge成功・MouseDown・3回以上のDrag・MouseUpを要求し、途中で入力所有者が変われば失敗とする。Overlayの公開表示値だけから入力所有者を推定しない。RMB単独は取得済みLogical eyeのraw一致、RMB+Wは姿勢不変のLayout間での前進、両者ともclutch解放とScene cleanを要求する。並進はLogical差分吸収後に観測し、回転丸めだけによる最終eyeの変化を移動成功とみなさない。前提不足・入力証拠不足・製品不変条件・復元失敗は`acceptance`内で分離する。

通常RMBスモークはcanvas内の120物理pixel経路を探索し、Windowsの絶対座標SendInputで3段階に分けて送信する。各段階の実カーソル位置が要求点から1pixelを超えて逸脱した試行は失敗とする。相対mouse countを物理pixelと同一視せず、OSのマウス加速設定は変更しない。境界外へ出て戻る専用Alt+RMB試験の相対入力とは区別する。`.Variant.FlightKeyFirst.AtOrigin.HiddenOverlay`／`.Variant.FlightMouseFirst.AtOrigin.HiddenOverlay` で、Unity標準飛行を原点付近と巨大座標で比較できる。

表示した検証用Viewは作成側がEntity IDと所有マーカーを持ち、Cameraだけを破棄せず`Close()`で閉じる。表示済みEditorWindowに`DestroyImmediate()`だけを使うと、破棄されたScene View／CameraへのIMGUI呼出しがhost側へ残り得るため、EditMode fixtureのTearDownにも同じ規則を適用する。復元が例外になっても他の後始末を継続する。閉鎖後は最大30 Editor updateで所有View消滅、既存Camera生存、3回連続Repaintで新規エラーなし、元のeye・姿勢・投影・Overlay選択・Selectionの復元を確認する。Reload／終了で収束確認を完了できない試行は不合格として保存する。非表示のテスト用ScriptableObjectをOS入力先には選ばない。

`.Variant.Origin.HiddenOverlay`、`.Variant.MultipleViews.HiddenOverlay`、`.Variant.FlightMouseFirst.HiddenOverlay`、`.Variant.FlightKeyFirst.HiddenOverlay` は各操作をUnity標準入力経路で行う。`verify-sceneview:ProductSceneInteractionSmoke.LifecycleState` は全Viewの読み取り専用インベントリを返す。Radial選択や正投影のfixtureが成立しない場合は未実施とし、別条件の成功で置き換えない。Camera帰属のないログは特定Cameraへ断定せず、timelineと照合する。背景だけのPNGを製品Renderer／BRG／Pickingの合格証拠にはしない。

`.Variant.HugeOrthographic` と `.Variant.HugeOrthographic.HiddenOverlay` は正投影RMBの同じeye固定契約を、それぞれOmni／Unity標準入力で検証する。`SceneViewRotationContractTests` は透視／正投影、原点／巨大位置のEditorイベント配送とOrbitコア境界を確認し、`run-camera-combination-regression-tests` に含める。このEditMode試験はAlt＋LMBの実OS入力を代替しない。

`verify-sceneview:SceneViewInputLifecycleProbe.CloseKeyFirst`／`.CloseMouseFirst`／`.CameraRecreateKeyFirst`／`.CameraRecreateMouseFirst` は、所有する検証用Viewへ実Windows RMB＋Dと3回のDragを送り、押下中のGUI終了境界で通常の`Close()`またはScene Viewの`OnDisable`／`OnEnable`を実行する。OSの閉じるボタン操作やDomain Reload試験とは区別する。`TestResults/RmbLifecycle/<RunId>/result.json` に所有View／Cameraの変化、既存Viewへの移動漏れ、入力解放、3回のRepaint、6種類のエラーと復元状態を保存する。浮動ウィンドウは同一Unityプロセス所有のrootと開始時foregroundを確認し、閉鎖後に消滅したHWNDを再照合して偽失敗にしない。

記録には、実行対象、入力条件、現在のrevision、テスト名またはRun ID、結果、未検証項目を残します。固定の過去件数や性能値を閾値にせず、必要な性能目標は対象デモの受入仕様で定めます。

## Terminal SSAO切り分け

`capture-terminal-ssao-comparison` は、ロード済みTerminalSceneのMainCamera設定と現在の描画backendを使い、専用CameraからRenderTextureへOn→Off→Onを取得します。非同期実行の状態は `TestResults/TerminalSsao/latest-isolation.txt`、各Runの条件・指標は `summary.txt` に保存します。コマンドの受付成功や `CAPTURED` は見た目の合格を意味しません。

元のSSAOと同じshaderを保持した複製Featureを、専用Cameraの同期Render中だけ実行時RendererのSSAO枠へ接続します。共有Renderer asset、Pipeline、BRG backendを切り替えません。元Featureとの対照、On復帰、旧URP shaderによる異常再現、Off同士の対照を記録します。検証用slotはURP 17.6のfield契約が一致しない場合に停止します。

出力は1440×520の固定画角で、球・ロゴ、地面の影、左右の奥壁、影外の床を固定ROIとして記録します。球のBall群、台座のStand群、接地床Rendererは、本描画と同じCaptureのCamera行列とRadial情報で個別のGPU ID mask PNGへ描き、各ROI内の物理mesh交点と本描画raw Depthが同じ画素で一致した場合だけ描画証拠にします。接地影ROI内には床の一致画素も要求します。Depth/NormalまたはCamera行列が変わる比較は失敗し、背景だけの一致を合格にしません。EXRはHDR RenderTextureの値を保持し、PNGはCameraのPostProcess済み値をsRGB化します。

比較サンプルは専用CameraのTAA履歴を公開APIでリセットし、jitter位相と履歴条件を揃えます。したがって、この比較はTAAの定常収束やReload直後の全フレームを検証するものではありません。Scene View、Player、他スケール・他backendの成功へ一般化しません。

個別回帰はコマンド末尾の `-standard`、`-radial-one`、`-legacy` で実行します。Standardは専用CameraにRadialCameraを付けず、radial-oneは専用CameraのView Scale（M）だけを1に固定します（写像の S は常に 1）。legacyはこの回帰Runの間だけbackendをLegacyへ変更し、終了・例外・Reloadの後始末で元に戻します。主たるSSAO単独比較とbackend回帰を同一Runの結果として混ぜません。

`capture-terminal-ssao-comparison-ball-reduction` は、ロード済みTerminalの球から前面、ロゴ、真鍮球の元meshとmaterialを、一時的な所有Additive Sceneへ複製して順に描画します。表示Proxyの`Renderer.bounds`を物理位置とみなさず、mesh境界と`RenderPose`から相対配置を求めます。未使用layerで元Sceneの描画を除外し、Cameraの`scene`は通常製品経路と同じdefaultにします。一時Scene、専用Camera、複製materialは結果保存後に破棄し、元Sceneのdirty状態とbackendを復元します。

この分離比較は、固定SH・単一ライトでNative URP Lit、Omni Standard、Radial octave 1／0.01のSSAO On/Offを実描画ロゴの深度差マスクで測り、床と遮蔽物の陽性対照も要求します。反射On/Offは別の一軸比較です。元Sceneの焼成Cubemapを一時Custom Reflection Probeへ参照複製し、物理相対位置とbox設定を保つ診断も行います。ただし元SceneのProbeが選択へ混入した場合は`reflectionProbeVerdict=FAIL_CLOSED_SOURCE_SCENE_PROBE_MIXTURE`と記録し、その反射条件を合格扱いにしません。固定SH・単一ライトは元Sceneのベイク照明を再現せず、分離SceneはLegacy Renderer経路なので、ロゴ輝度をTerminal本体のBRG反射受入値とはみなしません。`Camera.scene`にAdditive Sceneを直接指定したRadial陽性対照はSSAOが作用しない診断条件であり、通常Camera条件の合格へ混ぜません。

`run-lighting-verification-tests` には、所有する非表示Scene Viewの`SingleCameraRequest`で球・台座・床のGPU ID、物理mesh交点と本描画Depth、SSAO On→Off→Onの色・Depth・Normalを照合するGateも含みます。非表示Viewでは通常RepaintによるCamera姿勢同期が起きないため、このテストが所有するCameraだけにScene Viewの論理姿勢を反映します。可視Scene ViewのOS入力、Game View、Playerの受入へ一般化しません。

SSAO導入・Reloadの確認では共有resource参照だけでなく、実行中Featureが保持するshaderとAAO PassのMaterialも検査します。URPの`Create()`は非nullのshader cacheを再取得しないため、Rendererの再生成だけを再接続の証拠にしません。`SingleCameraRequest`の専用Volume stackは要求終了時に元へ戻し、初回の共有stackがnullならURP既定stackへ復帰させます。次の通常Cameraがpost-process depth判定で失敗しないことを限定回帰で確認します。

初回フレームの診断は、隔離Editorの `LightingVerificationSceneBuilder.CaptureTerminalSsaoTemporalBatch` に `-omniTerminalSsaoTemporalIsolated` と `-omniTerminalSsaoTemporalCase=current|standard|radial-one|current-no-taa` を指定して実行します。`-quit` は指定せず、診断側が終了します。`TestResults/TerminalSsao/latest-temporal.txt` とRun別の `summary.txt`、frame 0/1/2/4/8/16のHDR画像、SSAO On–Off差分を確認します。専用Cameraを2台使い、元Scene・Camera・Featureは保存せず復元します。`current-no-taa` は専用CameraだけでTAAを無効にする原因切り分け用対照であり、製品設定を変更しません。起動時のコンパイルを越える復帰は回数と時間を制限し、撮影中のReloadは失敗として止めます。この出力はReload後の実Scene ViewやPlayerの見た目を受け入れた証拠ではありません。

## Terminal性能計測

`Tools/Invoke-OmniTerminalPerformance.ps1` は `Assets/Scenes/Terminal/TerminalScene.unity` のScene View性能を固定条件で採取します。開始前に未保存Scene、compile失敗、相対出力パスを拒否し、`TestResults/TerminalPerformance/<RunId>/` へmanifest、環境、workspace fingerprint、Profiler `.data`、summary、frames、markers、allocations、条件スクリーンショットを保存します。計測前に、Scene canvas上のRenderer画素と空背景画素のOSスクリーン座標を確認し、`RendererScreenX/Y` と `BackgroundScreenX/Y` へ渡します。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File Tools/Invoke-OmniTerminalPerformance.ps1 `
  -RendererScreenX 1200 -RendererScreenY 600 `
  -BackgroundScreenX 1700 -BackgroundScreenY 800
```

正式条件は120 warmup＋600 sampleを3回、正順・逆順・正順で実行します。`SV-04`だけはOverlayを表示したまま計測セッション限定hover停止を使用し、終了、例外、Play Mode遷移、Domain Reloadで通常値へ復元します。`SV-07`は3軸Grid平面だけを停止します。開始・終了のworkspace fingerprintが異なるrunは無効です。

Scene View hover原因を`CONFIRMED`とするには、`SV-03`が`SV-01`より3回ともP50またはP95で1 ms以上かつ15%以上悪化し、`SV-04`で差の80%以上が回復し、専用marker合計がMain Thread差の70%以上を説明する必要があります。修正後は`SV-03`と`SV-01`のP50/P95差を1 ms未満または10%未満とし、修正後P95へ15%または1 msの大きい方を回帰guard bandとして設定します。Standaloneは同じrevisionの`build-performance:Terminal`で生成したWindows 64-bit Development IL2CPP Playerだけを比較対象にします。

Scene View hoverの現行構造では、`Omni.SceneView.Hover.Refresh`は静止中のポインター移動1回あたりごく小さく、視点・Sceneが変わった後の最初の1回だけ全画面IDフレームの描画を含みます。輪郭用の対象単体マスクの描画も同じ`Omni.SceneView.HoverMask.Render`で計測されます。`Omni.SceneView.Pick.Readback`はポインター判定が画素を要求したときだけ現れ、輪郭だけのフレーム更新には現れません。視点操作中（Orbit／Dolly／RMB回転・飛行／Wheel連続入力）は`Hover.Refresh`と`HoverMask.Render`が止まり、Panだけが対象固定の輪郭のため、視点が変わるたびに対象1個分の`HoverMask.Render`を発生させます（全画面IDフレームは描き直しません）。GardenSceneのようにRendererが数千ある場面で、操作中のフレーム時間に`Hover.Refresh`が現れていないこと、静止後の`Hover.Refresh`が1回であることを、Overlay表示のProfiler記録で確認します。診断値は`OmniSceneHover.RefreshCount`（判定回数）と`OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount`（IDフレームの描き直し回数）と`OutlineMaskBuildCount`（輪郭用マスクの描き直し回数）です。

## 開発用Playerビルドのshader間引き

回帰Player、EarthToMoon、SolarSystemの3つのビルダーだけが、ビルドの間だけ共通の仕組み（`OmniBuildShaderScope`、`Assets/Omni/Core/Editor/Build/`）でShader variantを外します。製品のPlayer Buildには適用しません（利用者のコードが実行時に探すShaderを落とす危険があるため）。各ビルダーは、対象Sceneと、理由つきで追加で残すShaderだけを渡します。

- 残すShaderは`OmniBuildShaderClosure`が資産のパスと理由で求めます（名前は表示用）。理由は次のとおりです。
  - `scene`: Sceneをプレビューで開き、部品が実際に持つ資産への参照（prefabの上書きを反映した値）と、Sceneの直接の依存（skybox、Lighting DataなどScene自体の設定。置いたprefabの資産は除く）を起点に、`AssetDatabase.GetDependencies`で辿ったShader。Sceneファイルから全部辿ると、Scene側で上書きして使っていないprefabの元の値（例: Radialへ切り替えた回帰のTerrainの、元のURP `TerrainLit.mat`）まで数えてしまうため。prefabとの接続（`m_CorrespondingSourceObject`など）は辿らない。Sceneを開けないときはSceneファイルから全部辿る（fail-closed）。
  - `pipeline`: 対象ビルドの品質レベルが参照するURP資産とRenderer Data（2D Rendererは除く。Sceneが参照していれば`scene`）が直接持つShaderと、そのMaterial以外の資源（RendererのPostProcessDataなど）が直接持つShader（Materialは辿らない。既定Material経由でLitなどが戻るため）。URPグローバル設定は、Playerに入る設定（`IRenderPipelineGraphicsSettings.isAvailableInPlayerBuild`）だけを読む。設定stripper（`IRenderPipelineGraphicsSettingsStripper<T>`）を持つ型は、UnityがビルドのデータでPlayerに入れるかを決めるので再現せず残す。Editor専用の設定（`UniversalRenderPipelineEditorShaders`のSpeedTree・Autodesk Interactive、`PostProcessData.ShaderResources`の既定値の写しなど）はRuntimeアセンブリの型でも読まない。さらに、Playerに入っても使わない設定を読まない: 2D Rendererの資源（対象ビルドのURP資産に2D Rendererが無いとき）と、Terrain細部・草のShader（`SkipTerrainDetailShadersWhenNoDetails`で、どのTerrainにも細部が無いとき）。
  - `project-settings`: `ProjectSettings/GraphicsSettings.asset`と`VFXManager.asset`が直接持つShader。
  - `brg-sidecar`: SceneのMaterialに対応するBRG sidecar MaterialのShader。
  - `dependency` / `usepass` / `fallback`: 残すShaderのShaderLab本文の宣言を辿ったもの。`Dependency`は名前だけを読み、`Shader.GetDependency`で解決します（例: URP Terrainの`AddPassShader`／`BaseMapShader`／`BaseMapGenShader`）。Shader Graphの生成Shaderは本文が読めないので、Fallbackは固定の内部Shaderを残します。
  - `runtime-lookup`: 実行時に`Shader.Find`で探すShader。探すコードを持つアセンブリ自身が`[assembly: OmniRuntimeShaderLookup("名前", "理由")]`で宣言し、`OmniRuntimeShaderLookups`が読み込み済みのアセンブリから集めます（製品が検証などの他アセンブリのShader名を持たないため）。コード中の`Shader.Find("...")`の文字列が、そのファイルのアセンブリの宣言に含まれることは、テスト（`OmniRuntimeShaderLookupsTests`）が検査します。
  - `extra`: ビルダーが理由つきで足したShader。
- 回帰Playerだけ、ビルドするSceneの全Terrainの`TerrainLayer`が4以下のとき、Terrain Shaderの`AddPassShader`（層が5以上のときだけ使う追加Pass用Shader。URP原本とRadial forkの両方）を残しません（`OmniBuildShaderRequest.SkipTerrainAddPassWhenLayersUpToFour`。Sceneを開いて層の数を読み、Terrainが無い、または5層以上が1つでもあれば残す）。層を実行時に足すSceneでは使えません。回帰の固定物は層が0です（`report-shader-closure`で、Add Passが2個外れることを確認済み）。
- 3つのビルダーは、どのTerrainにも細部（detail prototype）が無いとき、Terrain細部・草のShader（URPグローバル設定の`UniversalRenderPipelineRuntimeTerrainShaders`）を残しません（`OmniBuildShaderRequest.SkipTerrainDetailShadersWhenNoDetails`。Terrainが無いときも残さない）。Terrainや細部を実行時に足すSceneでは使えません。
- 目録（元 ↔ Radialの対応）の対応先は残しません（2026-09-29の判断。以前の`catalog-pair`を廃止）。目録で元とRadialを切り替えるのはEditor専用の`Omni.Converter`だけで、Playerには切り替えが無いためです。URP原本のShaderも、Sceneが実際に使えば`scene`で残るので、URP標準のTerrainを使うSceneは壊れません。なお目録（`Assets/Omni/Core/Radial/Resources/OmniShaderCatalog.asset`）はResourcesにあり、目録の全Shaderを収録の正本としてPlayerへ入れます。開発用ビルドでは、残す集合に無いものはvariantを空にするのでコンパイルされません。
- 版が合わないとき: 目録の`UnityVersion`／`UrpVersion`が今のUnity／URPと一致しない、または目録が無いときは、**何も外さずに**警告を出します（除外は最適化であり、正しさの条件ではないためビルドは止めません）。目録はこの判定にだけ使います。
- `Hidden/`の扱い: どの理由にも当たらない`Hidden/`のShaderは、`StripUnclassifiedHidden`がfalse（`OmniBuildShaderRequest`の既定）のとき外さずにログへ出します。3つのビルダーはすべてtrueです。回帰Playerは、前回のビルドでコンパイルされた`Hidden/`の109個のうち107個が理由を持ち、残る2個（`Hidden/Omni/EditorGridDepth`、`Hidden/VoxelizeShader`）がEditor専用であることを`report-shader-closure`で確認しました。デモ（2026-09-30）は、censusで理由なしに残っていた9個が、Terrainの無いSceneでのURP原本のTerrainと細部・草、Editor専用の2個、Shader GraphのFallbackだけであることを確認しました。同じ判断で、デモが手書きで残していたURP Lit/Unlit、Radial Unlit、`Custom/StencilOnly`もやめました（Playerに変換が無く、実行時に既定の材質を使うコードも無い。使うならSceneか`runtime-lookup`の理由で残る）。
- デモ（EarthToMoon、SolarSystem）は、ビルドの間だけ URP 資産の Forward の Renderer を Forward+ にします（`OmniForwardPlusOnlyBuildScope`。カメラが Forward の Renderer を使う Scene では止まり、終わったら元の設定へ戻して保存します。戻すときは Renderer を資産パスから読み直し、戻せない Renderer があれば、戻せた分を戻してから LogError と例外でビルドを失敗させます。CosmicScale の preloadedAssets の戻しも同じ作り）。回帰 Player は Forward と Forward+ の両方を検証するので使いません。
- 外した数と、残した理由別の数は、ビルドの最後にログへ出ます。長いビルドは呼び出し側の待ち時間（1,800秒）を超えても、Editor内では続きます。完了は`Logs/Editor.log`の`Build Finished`で判定します。
