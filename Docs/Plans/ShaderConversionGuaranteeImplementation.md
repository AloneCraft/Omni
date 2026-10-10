# Shader 変換保証の実装計画

- 状態: 実施中（2026-10-07）。P0、P1、P2は済み。P4のうち「カタログの削除と切替時の生成への置換」は済み（P3の保証表より先に実施した。計画の順序とは違う）。Player Buildの準備（`OmniRadialBuildPreparation`）も済み（2026-10-08）。P3（変換規約と保証表）は実装し、6000.6.4f1 の表を記入した（2026-10-09。Gate は通過、取り込み試験の確認中）。P5 のうち Graph の遠い群の比較は実装した（TMP の比較 Scene は作らない。TMP の ShaderLab は変換不能の案内に留める）。P6 の手順は具体化した（[RadialGenerator.md](../RadialGenerator.md) の「版の運用」）。進捗と残りは`CurrentWork.md`のSHADER-CONVERT-001にあります。
- 計画との違い（2026-10-07）:
  - Module Sceneは22ではなく17（＋変換不能の負例1）。カタログを参照していたVerificationの29件は、Moduleの`_Omni`17件と`_ClosureOmni`3件、Lightingの`Omni*.mat`9件。
  - Lightingの`Omni*.mat`は削除せず、名前とGUIDを保ったままURP Litへ戻し、Radial版の候補として登録した（Scene・ベイクを作り直さないため）。実行中にURPとRadialを切り替えるLightingの検証のため、PlayとPlayer Buildでも比較スコープを当てる（ユーザー判断 2026-10-07）。
  - 全体切替の保護は、Scene範囲のHardBlockerに加え、Project範囲で比較用のMaterialを対象外にした。
- 方針と決定事項は [ShaderConversionGuarantee.md](ShaderConversionGuarantee.md) にあります。この文書は、それを実装する手順だけを書きます。
- 段階は、それぞれ単独でコミット・検証できる大きさに分けます。カタログは P4 まで残し、P3 までは今の動作を変えずに並走させます。
- 作業のたびに守る前提:
  - Unity Editor は同時に1つまでです。ビルドとテストは直列で行います。
  - 共有の Editor へ入れる C# は、先にオフラインでコンパイルして確かめます。
  - コンパイルの成否は、最新の `Tundra build success` が最新の `error CS` より後にあるかで判定します。

## カタログに依存しているコード（2026-10-04 の調査）

- 製品のコードは、`OmniShaderCatalogResolver`（`Assets/Omni/Core/Converter`）の5つの入口だけを通してカタログを使っています。`TryResolve`、`TryResolveSource`、`IsBundledOmniShader`、`TryResolveConflictingOmniName`、`Catalog` です。
  - 使っているのは次の12ファイルです。
    - `RadialMaterialPreparationService`、`RadialSourceResolver`、`RadialSceneMaterialState`、`RadialMaterialConverter`、`OmniMaterialShaderSwitchService`
    - `OmniShaderScanner`、`OmniMaterialScanner`、`OmniShaderDiagnosticWindow`
    - `OmniBuildShaderClosure`、`OmniShaderGenerator`、`HlslSidecarMaterializer`、`OmniGeneratedAssetPaths`
  - `Omni.Converter` は Editor 専用の asmdef です。Runtime の `OmniShaderCatalog` 型を使うのは、Resources に置いた目録だけです。
- 利用者の環境で変換するには、今は開発専用の場所にある次のものを製品へ移す必要があります。
  - `OmniSrpShaderBatchGenerator`: 変換する URP Shader の一覧
  - `OmniTerrainShaderClosureGenerator`: 1,176 行。Terrain の依存の閉包を作る
  - `OmniStandardUrpShaderManufacturer`: 指紋を取る処理
- 開発側でカタログを参照しているもの:
  - テスト 12 ファイル
  - `OmniStandardUrpShaderVerificationBuilder`、`OmniDistributionPackageBuilder`、`OmniShaderKeywordInventory`、`OmniRadialProductLayoutMigration`、`OmniSceneReferenceDiagnostics`、`LightingVerificationTerminalSsaoIsolation`、`OmniOpenEditorAutomation`

## P0: 決定性を確かめる（コードは変えない）

保証の仕組みが成り立つかを、最初に確かめます。

- 手順:
  1. 隔離した clone で `manufacture-standard-urp-shaders` を実行します。
  2. できた出力の指紋を、コミット済みの `StandardUrp.manifest.json` の `outputHash` と比べます。
  3. 同じ環境で2回実行して比べます。
  4. 改行（`.gitattributes` と core.autocrlf）、パスの区切り、ロケールで差が出ないかを見ます。
- 隔離した worktree で Library を複製する方法には、既知の落とし穴があります。
- 合格条件: Shader 18本、SSAO、HLSL 28本、Terrain の閉包の全てで、出力の指紋が一致すること。
- 不合格なら: 揺れの原因を突き止めて正規化を直します。直るまで P3 以降へは進みません。

## P1: 比較の基盤（列の印と比較スコープ）

カタログとは独立した段です。今ある不整合もここで解消します。

- 新しく作るもの:
  - `RadialComparisonColumn`（`Assets/Omni/Core/Verification/Runtime`、`OmniVerification.Runtime`）
    - 列の種類は `Urp`、`RadialIdentity`、`RadialLog`、`RadialLogBrg` の4つです。
  - `RadialComparisonScope`（`OmniVerification.Editor`、`IDisposable`）
    - `TerminalShadowIsolationRadialMaterials` を一般にしたものです。
    - Radial の列の Renderer だけを、`RadialMaterialPreparationService.TryEnsure` が `Assets/Radial` に作る Material へ差し替えます。
    - 比較の Camera に、保存しない RadialCamera を付けます。
    - 撮影中は Shader を同期でコンパイルします。
    - Dispose で全てを元に戻します。
- 移すもの:
  - `OmniStandardUrpShaderVerificationBuilder` の Module 22 Scene:
    - 全ての列が `_Source.mat` を参照する形にし、列の印を付けます。
    - `_Omni.mat`（29個）は削除します。
    - 撮影と採点は、名前ではなく印で列を探すようにします。
  - TerminalShadowIsolation:
    - `TerminalShadowIsolationRoute` は、列を共通の印へ移します。被写体、影を受ける床、影を落とす物は Terminal 側に残します。
  - Graph（`Functions/Shaders/Graphs`）と VFX（`Functions/Vfx/Modules`）の比較 Scene にも、列の印を付けます。
- 調べて直すもの:
  - Radial 版を用意すると、元の Terminal の Material が保存し直される件の原因を特定します。URP の Material 検証が値を書き換えている可能性を疑っていますが、まだ推測です。
  - 直した後、スコープの前後で元の `.mat` のバイト列が変わらないことをテストで固定します。
- 全体切替の拒否:
  - `OmniMaterialShaderSwitchService` の事前確認に、HardBlocker を足します。列の印を持つ Scene が範囲に入っていたら止めます。
  - 理由には「比較 Scene は比較スコープで表示する」と出します。
- テスト（EditMode）:
  - スコープの往復: Scene が未保存の状態にならないこと、元の `.mat` のバイト列が同じこと、URP の列の Material が変わらないこと。
  - 比較 Scene の構造: 全ての Radial の列に対応する URP の列があること、URP の列が Logical Transform の下に無いこと、恒等の列に `RadialIdentityWarp` があること。
  - 全体切替が、比較 Scene で止まること。
- Gate:
  - `build-standard-urp-verification` と各 Module の撮影で、マゼンタが 0 で、欠けや暗さの一覧が空であること。
  - `capture-lighting-terminal-shadow-isolation` で、列どうしの影の差が以前と同じく 0.2% 以内であること。
  - `run-shader-graph-module-verification` と `run-vfx-module-verification` が、以前と同じ結果であること。
  - `report-scene-references` で、比較 Scene の生成物への参照が 0 件であること。

## P2: 追跡済みの資産を標準状態へ戻し、参照 0 件を検査する

- 戻す対象は、P1 で扱った Verification 以外の 130 件です。
  - `Assets/Scenes` 87 件: 実施待ちの作業（Scene の Material を標準へ戻す）と同じものです。その作業の順序（CosmicScale の後）に合わせます。
  - `Assets/Omni/Demos` 17 件
  - `Assets/Omni/Development` 25 件
  - `UniversalRenderPipelineGlobalSettings` は P4 で扱います。
- 検査:
  - `OmniSceneReferenceDiagnostics` を、git が追跡する全ての資産へ広げます。対象は Scene、Prefab、Material、ScriptableObject、Settings です。
  - EditMode テスト `TrackedAssets_DoNotReferenceGeneratedRadialAssets` を足します。許可リストは、P4 までは GlobalSettings の1件だけにします。
- デモの案内:
  - Scene を開いたとき、RadialCamera が有効で Material が標準のままなら、Manager の上部と Scene View に「対数への切替が必要」と出します。
  - 自動では切り替えません。
- Gate:
  - 各デモを標準へ戻し、全体切替で対数へ切り替えた後の撮影が、戻す前と一致すること。物体の画素があることも確かめます。
  - 参照 0 件のテストが合格すること。

## P3: 変換規約と保証表（実装済み、6000.6.4f1 の表を記入済み、2026-10-09）

- 実装した物（現行の規則は [RadialGenerator.md](../RadialGenerator.md) の「変換保証」、Gate の手順は [Verification.md](../Verification.md) の Gate の表の「変換保証表の更新」の行）:
  - 指紋: `OmniFingerprintText`（改行と BOM の正規化、出力と約束の版は本体の根を `{omni}/` に置き換える）、`OmniLogicalKey`、`OmniSourceFingerprints`（ShaderLab の include の閉包は Manager の `OmniShaderLabClosureCollector` が登録）、`OmniRadialContractVersion`（`Runtime/Sharders` の HLSL と epoch）。
  - 規約: `OmniConversionRuleRegistry` に `Urp.17_6`（17本と SSAO）、`UrpGraph.17_6`（Graph 5本と Decal Graph）、`Vfx.17_6`、`Tmp.Ugui2_6`（原本は規約が持つ本文の指紋で見分ける）をコードで凍結した。
  - 判定: `OmniConversionGuarantee.RunGuarded` が `OmniShaderGenerator.Generate`／`GenerateSsao` を包み、その中でだけ判定を作る。VFX は `EvaluateVfxAssets`。変換不能の元には古い生成物を使わない。
  - 保証表: `OmniConversionGuaranteeTable`（壊れた表は全体を使わない）。同梱は空の有効な表。
  - 表示: `OmniConversionReport`（Console とビルドログ）、Manager の通知（`OmniConversionGuaranteeNotices`）。保証の意味（変換が再現すること。見た目の正しさの保証ではない、2026-10-09 のユーザー判断）を「検査のみ合格」の通知の本文と tooltip、Console の詳細、Shader Graph の視線の警告に添える。
  - 保証表の対象（2026-10-09 のユーザー判断）: いまは Unity 6000.6.4f1 と組み込みの `universal-config` の1環境だけ。複数のパッチ版は P6 の将来の対応。
  - 更新器: `OmniConversionGuaranteeUpdater`（`update-conversion-guarantees`、`report-conversion-verdicts`）。製造器を変えるのではなく新しく作った（製造器は P4 で削除済み）。
- 残り（Gate）:
  - `run-shader-pipeline-validator-tests` で、追加した9クラスが実行されて合格すること（結果 XML の完全修飾名で確かめる）。
  - `update-conversion-guarantees` と `update-conversion-guarantees:vfx` で保証表を埋め、除外以外の判定が全て `Guaranteed` になること。SSAO と Decal Graph は自動の採点器が無いので除外に載せる（「SSAO が Guaranteed」は満たさない）。VFX の `VFXBasicCubeOutput`（05_UnlitCube）も除外に載せる。
  - P1 の Gate を、もう一度全て通すこと。

## P4: 切替時の生成へ置き換え、カタログを削除する

- 生成先: `Assets/Radial/Standard/`（追跡しない）。
  - Shader と Graph は、URP パッケージからの相対パスを保って置きます。HLSL は `Assets/Radial/Standard/Hlsl/` に置きます。
  - Shader 名は今と同じ `Omni/Radial/com.unity.render-pipelines.universal/...` にします。名前の衝突検査をそのまま使えるようにするためです。
  - GUID は固定しません。`Generated.manifest.json` で保ちます。
- `OmniShaderCatalogResolver`:
  - 5つの入口は残し、裏側を Resources の目録から生成済みの対応表へ替えます。対応表は `Assets/Radial/Standard/OmniStandardRadialRegistry.asset` です。
  - 対応表を引くだけの処理にし、生成はしません。
- 生成の入口: `OmniStandardRadialProvisioner.TryEnsure(sources)`
  - `RadialMaterialPreparationService` の今の失敗（「The installed URP Shader is not present in the shipped Omni catalog」）を、この呼び出しに置き換えます。
  - 規約を選び、閉包ごと生成し、判定を記録します。
  - 呼ばれるのは、対数への切替の準備の段と、Player ビルドの前だけです。
- Player ビルド:
  - `BuildPlayerWindow.RegisterBuildPlayerHandler` で、通常のビルドの前に足りない物を生成します。
  - CI 用とデモのビルダー用に、公開のメソッド `OmniRadialBuildPreparation.Prepare()` を用意します。
  - `IPreprocessBuildWithReport` の検査は Fail Closed にします。生成物が足りなければ、ビルドを止めます。
  - `OmniBuildShaderClosure` から目録への依存を外し、Scene が実際に使う Shader だけを残します。
- SSAO:
  - `OmniSsaoResourceAdapter` の、`6000.6.0f1`／`17.6.0` との完全一致の検査をやめ、規約の判定に替えます。
  - 対数への切替で生成した SSAO を接続し、標準へ戻すときに URP 原本へ戻します。
  - 自己修復: エディタ起動時（`InitializeOnLoad`）と切替の前に、存在しない生成物を指していれば URP 原本へ戻し、Console に出します。他者の値は上書きせず、警告します。
  - `UniversalRenderPipelineGlobalSettings.asset` は、URP 原本の SSAO の状態でコミットします。参照 0 件のテストの許可リストを空にします。
- 削除するもの:
  - `Assets/Omni/Core/Radial/Universal Render Pipeline`、`Assets/Omni/Core/Radial/Hlsl`、`Assets/Omni/Core/Radial/Resources`
  - `Assets/Omni/Core/Radial/Diagnostics/UnsupportedConversion.shader` は Omni が自分で書いた Shader なので、残します。
  - Runtime の `OmniShaderCatalog` 型は、使う所が無くなれば削除します。
- 直すもの:
  - `OmniDistributionPackageBuilder` の必須パスと件数の検査
  - `Third-Party Notices`（URP 由来のファイルを同梱しなくなる）
  - テスト 12 ファイル
  - `OmniOpenEditorAutomation` の `manufacture-standard-urp-shaders` を、保証表の更新に替えます。
- 文書を直すもの: `RadialGenerator.md`、`ShaderAndMaterialWorkflow.md`、`Verification.md`、`ShaderVariantPolicy.md`（目録の行）、`CurrentWork.md`（SHADER-PREP-001、SHADER-CONVERT-001）。方針の文書（`ShaderConversionGuarantee.md`）からは、実装した部分を消します。
- Gate:
  - EditMode: `RadialMaterialPreparationServiceTests`、`OmniMaterialShaderSwitchServiceTests`、`RadialMaterialRoundTripTests`、`OmniBuildShaderClosureTests`、`UrpShaderCoverageTests`、`ShaderPatcherCorpusTests`、`HlslSidecarMaterializerTests`、参照 0 件のテスト
  - 全体切替の往復（標準 → 対数 → 標準）で、Material と GlobalSettings が元に戻ること
  - `Assets/Radial` を消してから起動すること: 自己修復が働き、標準描画の SSAO が壊れないこと。その後の切替で生成し直すこと
  - P1 の比較 Scene の Gate を全て通すこと（Terrain と Scene BRG の sidecar を含む）
  - マイルストーンの受入:
    - 新しい URP テンプレートのプロジェクトに配布物をクリーンにインポートし、切替と Player ビルドを行う
    - デモの実 Player ビルドと受入
    - census で、SHADER-PREP-001 の用意の時間が減ったことを測る

## P5: TMP と Graph の保証を広げる（Graph の遠い群は実装済み、TMP は作らない）

- 済み（2026-10-09）: Graph の比較 Scene の遠い群（対数で縮める群）を、「描かれている」から標準 ↔ Radial の比較へ上げた（5/5）。比較の明るさの比は、最も明るい画素の上位 0.1% を除き、輝度に下限 0.05 を置く（`VfxModuleVerification.Compare`）。
- 決定（2026-10-09、既定案）: TMP の保証表の行は作らない。TMP の ShaderLab（`TextMeshPro/` の Shader）は変換不能の案内（TMP_SDF-URP Lit／Unlit の Shader Graph を使うか、代わりの Shader を登録する）に留める。TMP の Graph の比較 Scene は、必要になったときに作る。
- 当初の計画（TMP の行を作る場合の内容）:
  - TMP の比較 Scene（`Functions/Shaders/Tmp`）: TMP_SDF 系の ShaderLab と、TMP の URP 用 Graph（Lit と Unlit）を対象にします。
- 保証表の更新器で撮影し、Run ID を付けて保証表へ載せます。
- 引退した TMP の版では、変換不能の診断表示に、TMP Essential Resources を取り込み直す案内を出します。
- Gate:
  - TMP と Graph の比較 Scene が `Guaranteed` になること
  - 指紋を変えた TMP の Shader（利用者が書き換えた場合を模したもの）が、利用者の自作 Shader と同じ扱い（保証なし、警告なし）になること

## P6: 版の運用（下位互換）

- 手順は具体化した（2026-10-09）。現行の規則は [RadialGenerator.md](../RadialGenerator.md) の「版の運用」にある（公式のサポート期間、6.6.0〜6.6.4 の実例、手順）。ここには当初の計画を残す。
- 新しい版への対応:
  1. 隔離したプロジェクトで、一番新しい規約で変換します。前方互換の経路です。
  2. アンカーが合わなければ、新しい規約（例: `Urp.17_7`）を足します。古い規約は凍結したまま残します。
  3. 比較 Scene で検証し、保証表に追記します。
- Version Defines: 2つ目の版の規約を足すとき、版で有無が変わる internal API（VFX、Shader Graph）を asmdef の Version Defines か反射の境界の中に閉じ込めます。サポート中の全てのエディタで、コンパイルの Gate を通します。
- 引退:
  - Unity 公式のサポートが終わった版の URP と VFX の規約は、`retired` にします。
  - サポート中のどのエディタにも入っていない ugui の TMP の規約も、`retired` にします。
  - 引退した規約しか合わない元は、変換不能になります。
- Omni の約束（`Assets/Omni/Core/Runtime/Sharders`）を変えたとき:
  - 保証表の全ての行が「検査のみ合格」に下がります。
  - サポート中の全ての版で、保証表を作り直します。Editor は同時に1つなので、直列で行います。

## 段の依存関係

```
P0 ─┬─> P3 ─> P4 ─> P5 ─> P6
P1 ─┤
P2 ─┘
```

- P0、P1、P2 は互いに独立していて、どの順でも進められます。
- P3 の保証表を埋めるには、P1 の比較スコープが要ります。
- P4（カタログの削除）には、P0〜P3 が全て揃っている必要があります。

## 確認が必要な事項

- VFX のパッチは、今は取り込みのたびに全ての VFX へ当てています（`RadialVfxImportHook`）。決定 3（生成は対数への切替時だけ）との関係を決める必要があります。
  - パッチは `Assets/Radial` にファイルを作らず、Radial のカメラでだけ効きます。そのため、この計画では今のまま取り込み時に当てる前提にしています。
