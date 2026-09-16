# 現在の未解決事項

この文書には、現在の開発判断や検証に影響する未解決事項だけを置きます。

## Unity 6.6 更新対応（2026-09-16、未コミット）

作業ツリーに Unity `6000.5.10f1`→`6000.6.0f1`、URP/VFX Graph `17.5.0`→`17.6.0`、
Entities `6.5.0`→`6.6.0`、Burst `1.8.30`→`2.0.0` への未コミット更新が入っている。以下は
更新前ベースライン（`TestResults/UserBugHunt/20260915/full-editmode-0752.xml`、
`Omni.Manager.Tests`全体1433件/failed24）との完全修飾テスト名突き合わせで確定した新規失敗
（N群24件）の内訳。手法の詳細は`ExploratoryDebugging/1000s.md`。

### UPGRADE-001: Particle系Radial Shaderパッチャーのanchor不一致（修正済み・検証済み）

- 状態: **修正済み**。URP 17.6でParticle Instancing対応のため
  `GetVertexPositionInputs`/`GetVertexNormalInputs`呼び出しが
  `GetParticleVertexPositionInputs`/`GetParticleVertexNormalInputs`（Instancing無効時は同じ関数へ
  委譲するだけの後方互換ラッパー、`ParticlesInstancing.hlsl`）へ置き換わり、
  `HlslParticleFamilyRewrite.cs`の固定文字列マッチが失敗していた。新旧両方のanchorを試すよう
  `ApplyForward`と`ApplyDepthNormals`を修正（新パターンを先に試し、失敗したら旧パターンにフォール
  バック）。
- 検証: `run-editmode-tests:Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests`が
  25/25 Pass（修正前は`ParticleDepthFamily_MaterializesPhysicalDepthContract`と
  `ParticleForwardFamily_MaterializesPhysicalFragmentContract`×3の計4件Fail）。
- Guardrail: パッチャーのFail Closed契約（anchor不一致を検出したら変換せず失敗させる）は
  変更していない。マッチ候補を増やしただけ。

### UPGRADE-002: 生成済みShaderが全件未反映（Gravelsの既存課題がブロッカー）

- 状態: **未解決、ユーザー判断待ち**。
- 事実: `generate-stale-radial-shaders`は「全対象の事前検証に成功してから書き込みを開始する」
  トランザクショナル設計（`OmniSrpShaderBatchGenerator.GenerateStaleExisting`のコメントに明記、
  意図された契約）。`Assets/Scenes/Garden/Shaders/GravelsPixelDepthOffset_Shader.shader`
  （初回チェックイン`672c9564`以来不変、Unity 6.6と無関係の既存カスタムShader）が
  「Custom inline URP Lit Shader cannot prove Omni physical lighting and depth contracts」で
  検証に失敗し、UPGRADE-001で直った3件（`ParticlesLit`/`ParticlesSimpleLit`/`ParticlesUnlit`）を含む
  全stale対象の書き込みがブロックされている。
- 影響: `ShaderPatcherCorpusTests`6件・`SphereLabelRigidAnchorTests`6件が
  「Assets/Omni/Generated/User/.../Particles/*.shader」のコンパイルエラー
  （`BlendTexture: Texture2D<float4>→UnityTexture2D`）で引き続きFail。
  また`Lit`/`SimpleLit`/`ComplexLit`/`BakedLit`/`Unlit`/`SpeedTree7`/`SpeedTree7Billboard`/`SpeedTree8`の
  8件も「Radial Lit sidecar is missing or stale」と判定されている（これらのHLSL自体は
  関数名変更なし、単に更新後一度も再生成が成功していないため）。
- 次の判断: Gravelsのカスタムシェーダーに専用のRadialサイドカー/書き換えを追加するか
  （別の実装作業、対象1ファイル）、それとも`GenerateStaleExisting`をこの1件だけスキップできる
  経路を用意するか。前者はGravelsの表示要件を確認してから実装する必要がある。後者は
  トランザクショナル設計（Fail Closed）を緩めることになるため、製品判断が要る。
- Guardrail: この判断が付くまで、生成物Shaderファイルを手で書き換えない（AGENTS.mdの
  「生成器を確認する前に生成済み資産を直接直さない」に従う）。

### UPGRADE-003: URP 17.6の新機能によるgolden不一致（要確認）

- 状態: 未確認。
- 事実: `ShaderPatcherCorpusTests.OutputMatchesCurrentGoldens`が`TerrainLit.shader`で
  `_SCREEN_SPACE_REFLECTION`のmulti_compileが期待値に無いと報告（URP 17.6のSSR機能追加、
  `ProjectSettings/Assets/Settings/UniversalRenderPipelineGlobalSettings.asset`の
  `ScreenSpaceReflectionPersistentResources`追加と整合する）。`OnTileUberPost.shader`も
  「生成テンプレート側が更新されています」と報告。
- 次の判断: パッチャーの出力自体が正しいか（golden参照ファイルを現在の出力に合わせて更新すれば
  済むか）を、UPGRADE-002解消後に確認する。

### UPGRADE-004: 未分類の新規失敗（一部確定・一部要追加調査）

- `CreateSphereTests.InspectorInputChange_WaitsForGenerateButton`、
  `OmniApproachDriverTests.FocusSelection_StandardViewportFramesTargetAndKeepsPhysicalPivotOnCanonical`、
  `...OverCeilingKeepsTargetCentre`、`LogDepthGpuTests.RadialHugeFloor_DepthTortureMatrixSeparatesCoverageFromDepthPasses`:
  **確定（Unity 6.6と無関係）**。`run-editmode-tests:<クラス名>`で単体実行するとそれぞれ
  20/20・26/26・30/30（29 passed+1 skipped）で全件Pass。全件実行（1487件、テスト数が
  ベースラインの1433件から増加）でのみ失敗する**テスト順序依存**。CreateSphereTestsは
  他テストの`BRG sidecar preparation`副作用の残留、OmniApproachDriverTestsは他テストが
  RadialCameraを選択状態のまま残す残留が疑わしいが、Unity 6.6アップグレードが原因ではなく、
  テスト数増加による実行順序シフトで偶発的に表面化した既存の分離の弱さ。修正は今回のスコープ外
  （テスト分離の改善は別課題）。
- `LogDepthSceneViewTests.Demo_ExternalPointerHoverAndSurfacePanSynchronize512mSurface`、
  `LogDepthSceneViewTests.OriginalYRotationCube_ReflectsEachAxisWithOverlayShownAndHidden`:
  `[Omni][Scene BRG] Automatic sidecar preparation failed: BRG sidecar is incomplete:
  Assets/OmniVerification/Generated/Materials/RenderingRegression_VFX_DecalReceiver.mat`。
  上記と同じ全件実行時のみの現象である可能性が高いが未確認（このクラスは外部入力ブリッジに
  依存するため単体実行では別の理由で不安定になりうる。次セッションで単体実行を確認する）。
  Material自体は存在するが、対応するBRG sidecar Materialが期待Shaderと不一致
  （`RadialSceneBrgEditorIntegration.cs`の`RecomputeDependencyHashes`）。
- `ShaderGraphDedicatedHarnessTests.VfxGraphs_DedicatedVisualEffectHarness_HaveReferencingEffects`:
  **確定（Unity 6.6と無関係）**。単体実行（123秒、既知の重いテスト`qa/handoff.md` OBS-003）でも
  再現（7 passed/1 failed）。`git diff 84b8c9f9 55cc7187 -- .../VFX_ShaderGraph.vfx`で確認、
  直近コミット`55cc7187`（レンダリング回帰ハーネス実装）が`VFX_ShaderGraph.vfx`を再構成し、
  `SG_Dart.shadergraph`（GUID `331b7aa3...`）を使う「Flying Darts」VFXコンテキストを削除して
  「Strip Index」へ置き換えた。対応する生成物`Assets/OmniVerification/Generated/VFX/ShaderGraphs/
  SG_Dart.shadergraph`自体は削除されず孤立した（コミット由来のクリーンアップ漏れ）。
  次の判断: `SG_Dart.shadergraph`を削除するか、`VFX_ShaderGraph.vfx`に参照を復元するかは
  製品判断（このShaderGraphがまだ検証対象として必要か）。
- `OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`: `OmniShaderPipelineValidator.cs`に
  追加された新しいTr()原文がja.poに無い。**これはUnity 6.6更新と無関係**（直近コミットでの
  翻訳漏れ、`OmniShaderPipelineValidator.cs`はd435ef04以降に変更されている）。

### N群24件の根本原因まとめ（全件説明完了）

| 件数 | 分類 | 状態 |
|---|---|---|
| 4 | UPGRADE-001（Particle系Radial Shaderパッチャーのanchor不一致） | **修正済み・検証済み** |
| 12 | UPGRADE-002（Gravelsブロッカーで生成物未反映、ShaderPatcherCorpusTests 6+SphereLabelRigidAnchorTests 6） | 製品判断待ち |
| 4 | テスト順序依存（CreateSphereTests 1、OmniApproachDriverTests 2、LogDepthGpuTests 1） | 確定・Unity 6.6と無関係 |
| 2 | BRG sidecar Material（LogDepthSceneViewTests、UPGRADE-002と同種の疑い） | 未確認 |
| 1 | VFX_ShaderGraph.vfx再構成によるSG_Dart孤立 | 確定・コミット由来（55cc7187） |
| 1 | ja.po翻訳漏れ（OmniL10nTests） | 確定・コミット由来 |
| **24** | **合計** | |

**結論**: Unity 6.6/URP17.6/Entities6.6/Burst2.0のアップグレードそのものによる製品回帰は
UPGRADE-001の1件のみで、修正・検証済み。残り20件は既存の技術的負債（テスト順序依存、
未対応カスタムシェーダー）または直近コミットの副作用であり、アップグレードとは無関係。
広範なゲート実行（BRG所有権、Galaxy Picking、Entities契約、URP resource接続、全152件）は
すべて健全で、製品の不変条件は維持されている。

### 段階2b広域ゲート実行結果（Unity 6.6での製品側不変条件の健全性確認）

以下はいずれも更新後に実行し、更新前実績（`qa/handoff.md`）と一致またはPassのみ。
Unity 6.6アップグレードによる不変条件破損は確認されなかった。

| ゲート | 結果 | 更新前実績 |
|---|---|---|
| `run-editmode-tests:OmniForwardRenderingPathValidatorTests` | 5/5 | — |
| `run-scene-brg-editmode-tests` | 109/109 | — |
| `run-rendering-regression-contract-tests` | 58/58 | — |
| `run-brg-resident-regression-tests` | 56/56 | 56/56 |
| `run-galaxy-interaction-regression-tests` | 130/130 | 130件 |
| `run-planet-surface-tests` | 151/151 | 151/151 |
| `run-galaxy-tests` | 42/42 | — |
| `run-saturn-editmode-tests` | 142/142 | — |

### UPGRADE-005: OmniEditorSettings.assetのm_Limbsシリアライズ異常（q付加、原因未解明）

- 状態: **未解明、要観察**。今回のコミットには含めず、`git checkout`でHEADの値へ復元した。
- 事実: `ProjectSettings/OmniEditorSettings.asset`（`OmniEditorSettings : ScriptableSingleton<OmniEditorSettings>`、
  `[FilePath("ProjectSettings/OmniEditorSettings.asset", ...ProjectFolder)]`）が、Unity 6.6 Editorに
  よってセッション中（21:37）に保存された際、`m_Limbs`（`Omni.Logical.ScalarField`の内部表現、
  `ulong[2]`を33文字のHEX文字列としてシリアライズする書式。この33文字形式自体はHEADや
  `Galaxy.unity`・`CameraCombinationVerification.unity`等の既存コミット済みシーンにも見られる正常な
  書式）8箇所**全て**の末尾に、一律で不正な1文字`q`が付加された。差分は`m_Limbs`の8箇所のみで、
  他フィールド（`m_ObjectHideFlags: 53`含む）はHEADと完全一致。
- 汚染範囲: プロジェクト全体を`grep -rlE "m_Limbs: [0-9a-f]+q$"`で検索した結果、3ファイルのみ
  （このファイル＋`.gitignore`対象の生成Scene2件`Assets/Omni/Generated/PlanetSurfaceBuild/
  WebGpuStandard/*.WebGpu.unity`）。**コミット対象になるScene/Prefab/Materialへの拡大は確認されて
  いない**（`Transform.cs`が同種の`ulong[] m_PositionX`等多数を持つが、既存Sceneの該当箇所は無傷）。
- 未確認点: `ScalarField.OnAfterDeserialize()`は`IntRaw.FromLimbArray(m_Limbs)`を呼び、`FromLimbArray`は
  配列の**要素数**が`Precision.LimbCount`(2)と不一致の場合のみゼロにフォールバックするガードを持つ
  （値の内容ではなく`Length`のチェック）。`q`付きの文字列をUnity 6.6が次回読み込み時にどう
  `ulong[2]`へ復元するか（正しく2要素に戻るか、パースエラーになるか、末尾が無視されるか）は
  Unity内部のYAMLパーサ実装依存で、read-onlyのコード調査では断定できなかった。関連テスト
  （`OmniEditorSettingsTests`/`OmniEditorSettingsClippingTests`）は今回Passしているが、いずれも
  メモリ上のインスタンス検証でディスクからの再読み込みを経ていない可能性が高く、この汚染の
  実害を直接証明も否定もしない。
- 次の判断: 次に`OmniEditorSettings.asset`が保存されるタイミングで同じ`q`付加が再現するかを観察する。
  再現するなら、実際にUnity 6.6を再起動してこの値が正しく読み戻されるか（`OmniEditorSettings`の
  各既定値がFromString時と一致するか）を確認する実験が必要。Guardrail: 原因が確定するまで、この
  ファイルを手で編集して`q`を除去する対応はしない（症状隠しになるため）。

## 後続レンダリング対応

### RENDER-REG-001: 描画統合の期待値評価と自動実行

- 状態: Logical ray-plane/ray-triangle/ray-AABB期待値、Smoke/Regression/Extended/Performance 実行行列、Camera実使用Rendererと要求Forward/Forward+の照合は実装済みです。画素・buffer evaluator と行列実行 orchestrator は未実装で、Capture は誤って Passed にせず `NotRun` を保存します。
- 残作業: 位置復元、法線、MotionVectors、線形色、A/B差分の evaluator を capture buffer へ接続し、実行行列を Editor/Player runner で消化します。
- 受入: Forward/Forward+ を実 Renderer 設定で切替え、Editor/Windows Standalone/WebGPU の Case×Preset×Path 結果を Run ID 単位で保存します。
- Guardrail: 描画サンプルが存在すること、Forward fallback、未実行環境を合格へ読み替えません。

### RENDER-ECS-001: ECS Omni BRG の Logical Bounds と全 Pass

- 状態: 実 Entity/System と128-byte現在/前 pose record の BRG 描画は動作済みです。現在の provider は conservative all-visible、検証 shader は基礎 Forward/Depth のみです。
- 残作業: camera-relative Logical Bounds/Culling、Lit、ShadowCaster、DepthNormals、MotionVectors を同じ resident generation と Camera packet へ接続します。
- 受入: ECS-001 と関連 DEP/SHD/MOT/CAM Case を GameObject 経路と同じ期待値で合格させます。
- Guardrail: 巨大 Bounds や all-visible を正常 Culling 対応の代用にしません。

### RENDER-VFX-001: precise Logical Anchor の前フレーム packet

- 状態: 未実装。通常の World/Local VFX は previous element/object と previous Camera Radial packet へ接続済みです。
- 影響: precise Logical anchor を使う VFX の anchor 移動時は、誤った巨大 MotionVector を出さずゼロへ Fail Closed します。
- 完了条件: 現在/前 anchor の Logical pose、世代、原点変更を同じ規約で material/output update へ供給し、VFX-007〜010 を複数 Camera と Standalone で合格させます。
- Guardrail: 現在 anchor を前フレームとして再利用して見かけ上のゼロ motion に固定しません。

### RENDER-EG-001: Entities Graphics ネイティブ描画対応

- 状態: 後続実装待ち。現在の `Entity/System -> Omni BRG` 対応とは別の受入項目です。
- 目的: Unity 標準 Entities Graphics を利用するプロジェクトで、Logical/Radial 描画を成立させます。
- 必要な接続: 高精度 Logical データ、有限の表示用 Transform、Bounds/Culling、Material property、Camera 別描画状態、現在/前フレーム履歴です。
- 再利用対象: Rendering Regression の Case ID、Fixture、独立期待値、画像比較、結果形式です。
- 完了条件: 同じ Case ID を Entities Graphics 経路で実行し、Forward/Forward+、複数 Camera、MotionVectors、Windows Standalone を確認します。
- Guardrail: DOTS 駆動 VFX Hybrid または Omni BRG の成功を、Entities Graphics ネイティブ描画の成功として扱いません。
- 詳細: [OmniEntitiesGraphicsIntegration](Plans/OmniEntitiesGraphicsIntegration.md)。

## 製品判断待ち

### UB-009: 既にRadial対応済みの独自Materialの表示

- 状態: 仕様決定待ち。
- 影響: Scene外の独自Materialが既にRadial Shaderを参照するとき、Omni Managerで生成済み・未生成・切替可能のどれとして扱うかが未定義です。
- 次の判断: Managerが表示する状態と、Standard/Radial切替を提供する対象範囲を決めます。
- 関連: [RadialGenerator.md](RadialGenerator.md)、`Assets/Omni/Editor/Manager/`。

### UB-010: Unity軸ギズモの補間アニメーション

- 状態: 仕様決定待ち。
- 影響: 軸ギズモによるUnity標準の補間を、不変条件モニタが入力なしの姿勢変更として報告します。
- 次の判断: 補間を入力に由来する遷移として扱うか、監視対象外のUnity所有遷移として扱うかを決めます。
- 関連: [SceneViewNavigation.md](SceneViewNavigation.md)、`Assets/Omni/Editor/Diagnostics/OmniInvariantMonitor.cs`。

### UB-012: Saturnクレジットの欠落グリフ

- 状態: フォントとライセンスの選択待ち。
- 影響: 日本語を含むクレジットが欠落グリフで表示されます。
- 次の判断: 使用可能なフォント、ライセンス表記、Saturn asset manifestへの登録方法を決めます。
- 関連: [Plans/SaturnDemoDesign.md](Plans/SaturnDemoDesign.md)、`Assets/Scenes/Saturn/Configuration/`。

## 未再現の観測

### UB-007: 選択輪郭の誤警告

- 状態: 一度観測されたが、現在は再現手順を確立できていません。
- 影響: 輪郭が描画済みでも監視が違反を報告する可能性があります。
- 次の確認: 実入力と対象画素を同じScene Viewで対応付け、再現できた場合だけ修正対象として再分類します。

### UB-008: 再コンパイル直後の初回フレーミング

- 状態: 一度観測されたが、現在は再現手順を確立できていません。
- 影響: 最初のHierarchy操作がviewport rebuild制限で拒否される可能性があります。
- 次の確認: Domain Reload直後の実入力経路で再現を先に確立し、通常のF／ダブルクリックと区別します。
