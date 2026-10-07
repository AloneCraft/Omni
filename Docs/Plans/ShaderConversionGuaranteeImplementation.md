# Shader 変換保証の実装計画

- 状態: 実施中（2026-10-07）。P0、P1、P2は済み。P4のうち「カタログの削除と切替時の生成への置換」は済み（P3の保証表より先に実施した。計画の順序とは違う）。Player Buildの準備（`OmniRadialBuildPreparation`）も済み（2026-10-08）。保証表（P3）、P5、P6は未実施。進捗と残りは`CurrentWork.md`のSHADER-CONVERT-001にあります。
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

- 製品のコードは、`OmniShaderCatalogResolver`（`Assets/Omni/Converter`）の5つの入口だけを通してカタログを使っています。`TryResolve`、`TryResolveSource`、`IsBundledOmniShader`、`TryResolveConflictingOmniName`、`Catalog` です。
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
  - `RadialComparisonColumn`（`Assets/Omni/Verification/Runtime`、`OmniVerification.Runtime`）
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
  - `Assets/Omni/Demo` 17 件
  - `Assets/Development` 25 件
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

## P3: 変換規約と保証表の骨格（カタログと並走）

- 新しく作る型（Editor、製品）:
  - `OmniConversionFamily`: `UrpShaderLab`、`UrpShaderGraph`、`Vfx`、`Tmp`
  - `IOmniConversionRule`: Id、系統、版、扱える元の範囲（指紋の集合とパッケージの版の範囲）、アンカー、出力の形式の版、変換
  - `OmniConversionRuleRegistry`: 系統ごとの規約の一覧、規約の選び方、引退した規約の扱い
  - `OmniSourceFingerprint`: include の閉包の指紋。改行を正規化して取ります。製造器と Terrain の閉包にある指紋の処理を1つにまとめます
  - `OmniRadialContractVersion`: `Assets/Omni/Runtime/Sharders` の HLSL から作る指紋。VFX の custom dependency と同じ作り方です
  - `OmniConversionGuaranteeTable`: 製品の Editor 用の JSON。置き場所は `Assets/Omni/Converter/Guarantees/` で、Resources には置きません
  - `OmniConversionVerdict`: `Guaranteed`、`ValidatedOnly`、`Unconvertible` と、その理由
- 最初に作る規約:
  - `Urp.17_6`: 手書き Shader 17本、Decal Graph、SSAO、Terrain の閉包
    - 今の `OmniShaderGenerator` の製品向けの生成を包みます。
    - `OmniSrpShaderBatchGenerator` の一覧と、`OmniTerrainShaderClosureGenerator` を製品へ移します。
  - `UrpGraph.17_6`: URP 同梱の Graph 5本。今の一般の注入器を包みます。
  - `Vfx.17_6`: 今のパッチ（schema 7）を包みます。指紋の対象は、VFX パッケージの Shader の雛形と patcher の schema です。
  - `Tmp.Ugui2_6`: TMP の原本の Shader
    - 原本の指紋は、ugui パッケージの `TMP Essential Resources.unitypackage` から取れます。
    - 判定には、保証表に記録した指紋を使います。
- 判定の表示:
  - Manager の上部、Console、ビルドログに出します。
  - 「検査のみ合格」と「変換不能」では、版、使った規約、指紋が違うファイルを示します。
- この段では、判定を記録するだけにします（並走）。変換は今までどおりカタログを使い、各 Shader の判定を Console に出すだけです。
- 製造器を、保証表を更新する道具へ変えます。
  - `OmniStandardUrpShaderManufacturer` を、Development の `OmniConversionGuaranteeUpdater` にします。
  - 流れ: 規約で変換する → P1 のスコープで比較 Scene を撮影し、採点する → 合格した行の（元の指紋、規約の版、約束の版）から、出力の指紋と Run ID を保証表へ書く。
- テスト:
  - 指紋の正規化（改行の違いで同じ値になること）
  - 規約の選び方（指紋が一致、版の範囲内、範囲より新しい、引退した規約しか合わない）
  - 部分変換をしないこと（アンカーが1つでも合わなければ変換不能）
  - 保証表の読み込みと、壊れた表は Fail Closed になること
- Gate:
  - 今の環境で、URP 18本、SSAO、Graph 5本、VFX の各出力の判定が全て `Guaranteed` になること。保証表は、ここで撮影した Run ID で埋めます。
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
  - `Assets/Omni/Radial/Universal Render Pipeline`、`Assets/Omni/Radial/Hlsl`、`Assets/Omni/Radial/Resources`
  - `Assets/Omni/Radial/Diagnostics/UnsupportedConversion.shader` は Omni が自分で書いた Shader なので、残します。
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

## P5: TMP と Graph の保証を広げる

- 新しく作るもの:
  - TMP の比較 Scene（`Functions/Shaders/Tmp`）: TMP_SDF 系の ShaderLab と、TMP の URP 用 Graph（Lit と Unlit）を対象にします。
  - Graph の比較 Scene に、遠くの物体（対数で縮める群）を足します。
- 保証表の更新器で撮影し、Run ID を付けて保証表へ載せます。
- 引退した TMP の版では、変換不能の診断表示に、TMP Essential Resources を取り込み直す案内を出します。
- Gate:
  - TMP と Graph の比較 Scene が `Guaranteed` になること
  - 指紋を変えた TMP の Shader（利用者が書き換えた場合を模したもの）が、利用者の自作 Shader と同じ扱い（保証なし、警告なし）になること

## P6: 版の運用（下位互換）

- 次の Unity の版が出たときに初めて具体化する段です。ここでは手順を決めておきます。
- 新しい版への対応:
  1. 隔離したプロジェクトで、一番新しい規約で変換します。前方互換の経路です。
  2. アンカーが合わなければ、新しい規約（例: `Urp.17_7`）を足します。古い規約は凍結したまま残します。
  3. 比較 Scene で検証し、保証表に追記します。
- Version Defines: 2つ目の版の規約を足すとき、版で有無が変わる internal API（VFX、Shader Graph）を asmdef の Version Defines か反射の境界の中に閉じ込めます。サポート中の全てのエディタで、コンパイルの Gate を通します。
- 引退:
  - Unity 公式のサポートが終わった版の URP と VFX の規約は、`retired` にします。
  - サポート中のどのエディタにも入っていない ugui の TMP の規約も、`retired` にします。
  - 引退した規約しか合わない元は、変換不能になります。
- Omni の約束（`Assets/Omni/Runtime/Sharders`）を変えたとき:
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
