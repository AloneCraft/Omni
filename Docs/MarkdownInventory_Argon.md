# Omni `.md` ファイル棚卸し・仕様台帳（Created by Gemini 4 Argon）

> **文書メタ情報（AI・人間レビュー用）**
> - **作成モデル**: Gemini 4 Argon (High)
> - **作成日時**: 2026-11-14
> - **ステータス**: 棚卸し・ユーザー仕様確認完了（質問1〜15確定済み／他AIレビュー・統廃合実行待機）
> - **対象リポジトリ**: `g:\Unity\6.6\Omni`（前提環境: Unity `6000.6.6f1`, URP `17.6.0`, Input System `1.20.0`）
> - **目的**:
>   1. `Omni/` 配下の全 `.md` ファイル（本体管理下 202 ファイル ＋ `.claude/worktrees/` 複製 191 ファイル）を漏れなく棚卸しする。
>   2. 現行の確定仕様（正本・不変条件・アーキテクチャ境界）と、計画・設計記録・検証証跡・履歴・陳腐化/矛盾箇所を明確に分離し、**Gemini 4 Argon が整理・策定した仕様台帳**として記録する。
>   3. 後続の他 AI によるレビュー・監査・文書統廃合・仕様検証の入力正本として使える構造にする。

---

## 1. 全体サマリ（ディレクトリ別ファイル数と位置づけ）

`.claude/worktrees/dazzling-shirley-975c39/`（191個の `.md` を含む作業ツリーの古い複製）および Unity パッケージキャッシュ（`Library/`, `Packages/`）を除いた、**Omni 本体ワークスペース内の `.md` ファイル総数は 202 ファイル**である。

| カテゴリ / パス領域 | 件数 | 役割・位置づけ | 他AIレビュー時の優先度 |
| --- | ---: | --- | --- |
| **1. ルート直下** (`/*.md`) | 5 | AI指示入口（`AGENTS.md`）、C#構文規約、公開README、CHANGELOG、商用ライセンス | **最高**（全体規約・入口） |
| **2. 配布・パッケージ・外部データ・ツール** (`Distribution/`, `Packaging/`, `ExternalData/`, `Tools/`) | 7 | GitHub Releases / UPM パッケージング仕様、受入ツール手順、外部アセット出典 | **高**（配布仕様の食い違い確認） |
| **3. 製品同梱ドキュメント・検証入口** (`Assets/Omni/Core/**`) | 11 | `com.omni.rendering` に同梱される利用者向け仕様・Shaderガイド・既知の挙動・Verification Hub案内 | **最高**（製品外部仕様の正本） |
| **4. 開発専用・実験用 README** (`Assets/Omni/Development/**`, `Experimental/**`) | 8 | 開発用測定（POM、フレーム比較、VGデモ）、Experimental（DotsRadial、VG）の局所説明書 | **中**（Experimental境界の確認） |
| **5. 開発ドキュメント正本** (`Docs/*.md`) | 20 | アーキテクチャ、普遍条件（Invariants）、Shader生成器、Scene View、検証導線、未解決事項（`CurrentWork.md`） | **最高**（内部・外部仕様の核） |
| **6. 機能・デモ設計・計画** (`Docs/Plans/*.md`) | 88 | 各デモ（EarthToMoon, SolarSystem, CosmicScale, Moon, Asteria）、VG/Nanite移行、BRG、深度等の設計・計画書 | **高**（実装済み正本と未実装案が混在） |
| **7. 直近リファクタリング・機能設計** (`Docs/refactoring-designs/*.md`) | 12 | 2026-11-01〜2026-11-14 の日付付き設計・実装・検証記録（Logical Timeline、VG共通化、交点方式、近傍切り出し等） | **最高**（直近の最新仕様変更の実態） |
| **8. 空間責務整理・履歴** (`Docs/SpatialRefactor/**`) | 25 | 2026-09〜10 の空間責務分離 Charter・State（6件）と Phase別検収 History（19件） | **低〜中**（完了済み履歴の扱い確認） |
| **9. URP アップグレード契約** (`Docs/URPUpgrade/*.md`) | 2 | URP更新時のRadial Lit照明契約、URP版ごとの例外知見と懸念事項 | **高**（URP版上げ時のガードレール） |
| **10. 検証証跡レポート** (`Docs/VerificationArtifacts/**`) | 24 | GrassIndirect、ReleaseScope、SceneBrgColor、SolarSystem、TerrainTree、VG の時点別検証README/Report | **低**（時点証跡、正本仕様ではない） |
| **合計（本体）** | **202** | （別途 `.claude/worktrees/dazzling-shirley-975c39/` に 191 ファイルのワークツリー残骸あり） | — |

---

## 2. Gemini 4 Argon による現行コア仕様の整理（他AIレビュー用ベースライン）

他のAIが各 `.md` ファイルやコードをレビューする際、以下の **確定済み現行仕様（2026-11-14 時点）** を基準（Baseline）として古い記述や矛盾を判定すること。

### 2.1 空間・数値表現の仕様（Logical）
- **正本**: `Logical` の `Scalar`、`Position3`、`Quaternion`、`Transform` の raw 値が位置・姿勢の唯一の正本であり、Unity の `Transform`（`float`）は有限な表示 Proxy に過ぎない。
- **固定小数点精度**:
  - 位置・長さ `Scalar`: **Q95.96**（192 bit、3 limb、範囲 ±3.96×10²⁸ m、分解能 2⁻⁹⁶ m ≈ 1.26×10⁻²⁹ m）。※旧 Q95.32（2 limb）の記述やテスト閾値（2⁻³²）が残っている箇所は陳腐化。
  - 回転成分 `RotationScalar`: **Q1.126**（128 bit、2 limb）。2026-11-14 に CPU 参照光線追跡用の `RotationScalar.TryToDouble` を追加。
- **安全境界**: `PhysicalSafety.Limit` は既定 **10,000 m**（一辺 20,000 m 四方）。描画経路は `Auto` 固定。

### 2.2 対数写像（Radial）と深度方式の仕様
- **写像曲線**: **Smooth Log のみ**（`F(d) = S * log2(1 + d * M / S)`、ここで `S = RadialSettings.RadialScale = 1` 固定）。
  - 旧 `ThresholdLinearLog`、`RadialMode`、`octaveStep`、`linearRadius`、`autoRadialScale` は **2026-10-04 に廃止済み**。調整可能なのは View Scale `M`（`Camera Near / Logical Near`）のみ。
- **奥行きの3方式＋近傍切り出し（2026-11-14 利用者確定の呼称）**:
  - ※「新方式」「今の方式」「旧方式」という相対呼称は禁止。以下の確定名称を使う：
  1. **交点方式**（Face Plane / `RadialFacePlane.hlsl`）: 頂点の物体座標位置と Logical 相対位置から、画素シェーダーで面と視線の交点を物体座標で求め奥行きを書く。`#pragma use_dxc` + `#pragma require barycentrics`（Direct3D 12・Vulkan で有効）。WebGPU 等の非対応環境ではビルド時に `OmniFacePlaneShaderStripper` が交点方式 SubShader を除去する。なお、一時導入された Geometry Shader による画面被覆（案A）は **2026-11-14 に撤去済み**。
  2. **奥行き対数補間**: 頂点位置を三角形内で補間し、画素で対数奥行きを計算して書く方式（2026-09-07〜）。barycentrics が使えない環境（WebGPU・Metal 等）や交点方式 SubShader 非対応時のフォールバック。
  3. **奥行き線形補間**: 写像後の頂点 Z を GPU が直線補間したまま使う初期方式。製品では使用せず、検証 Scene `D05` の比較列としてのみ残す。
  4. **近傍切り出し**（`OmniNearPatch` / `NearPatchClipper`）: 10⁵ m を超える長い三角形がカメラ近傍（既定 `Reach = 100 km`）を通る際、CPU が **double-double（約106 bit）** で切り出して小さな動的 Mesh を生成し、ラスタ被覆欠けを防ぐ仕組み（2026-11-14 実装、Scene View と GPU ピッカー選択にも対応）。

### 2.3 描画経路・照明・プラットフォーム境界
- **対応 URP Renderer**: `Forward` と `Forward+` のみ。`Deferred` / `Deferred+` / 独自 Renderer / 2D Renderer / DOTS (Entities Graphics) は 0.1 では **Fail Closed**（切替または Player Build を停止）。
- **対応ビルド対象（0.1）**:
  - 対応・受入済: Windows (`Direct3D 12`)、Web (`WebGPU` のみ・デモ受入済)。
  - 未検証（ビルドは止めない）: Windows (`D3D11`)、macOS (`Metal`)、Linux (`Vulkan`, `OpenGL Core`)、コンソール。
  - 非対応（Fail Closed）: Android / iOS / tvOS / visionOS、および Shader Model 4.5 未満（`WebGL 2`, `OpenGL ES 3.0`, macOS `OpenGL`）。
- **遠方ライト（2026-11-13〜14 実装）**: 安全域外の Point / Spot ライトは描画 Camera ごとに `RadialLightPresentation` で配置し、Camera の far をライト範囲まで拡張（上限超過時はカメラ位置減衰つきの平行光へ一時変換）。

---

## 3. カテゴリ別 `.md` ファイル棚卸し明細

### 3.1 ルート直下（5ファイル）

| ファイルパス | 最終更新 | 状態区分 | Argon による内容要約・レビュー指摘事項 |
| --- | --- | --- | --- |
| `AGENTS.md` | 2026-11-05 | **正本（AI指示）** | リポジトリのAI作業契約。`G:\ai\skills\ai_rules.md` へのルーティング、日本語応答義務、Omni固有デバッグ契約を定義。<br>**【要注意】** 2026-10-13 に削除された旧 `Galaxy` デモ/テスト（`Invoke-OmniGalaxyFull.ps1`, `run-galaxy-tests`, Galaxy StillCapture 等）への言及が行38・66・76・77・78・82・83に残存している（`CurrentWork.md` 行30でも利用者判断待ちとして記録済み）。 |
| `AI_SYNTAX_RULES.md` | 2026-10-04 | **正本（コード規約）** | UTF-8 without BOM、Allman 波括弧、1ファイル1公開型、ホットパスでの LINQ 禁止等の C# コーディング規約。現行実装と整合。 |
| `CHANGELOG.md` | 2026-10-15 | **正本（リリース）** | `## [Unreleased]` と `## [0.1.0]`（Initial release of Omni Core, Samples, and Demo project）を記載。`Packaging/validate_packages.py` の検査対象。 |
| `LICENSE.md` | 2026-10-25 | **正本（ライセンス）** | Omni Commercial License（Core 用の商用利用許諾契約）。 |
| `README.md` | 2026-11-07 | **正本（公開入口）** | GitHub リポジトリのトップ README。GitHub Releases からの3配布物（`Omni-<version>.tgz`, `Omni.Samples-<version>.tgz`, `Omni.Demo-<version>.zip`）の導入手順と `Packaging/` によるビルド手順を記載。 |

### 3.2 配布・パッケージ・外部データ・ツール（7ファイル）

| ファイルパス | 最終更新 | 状態区分 | Argon による内容要約・レビュー指摘事項 |
| --- | --- | --- | --- |
| `Distribution/README.md` | 2026-11-09 | **正本（配布運用）** | 署名済み Core 受入品（`Distribution/<version>/`、Git管理外）の配置規則と、別配布サンプルの生成・静的検査方針を記載。 |
| `Packaging/DEMO-LICENSE.md` | 2026-10-25 | **正本（ライセンス）** | Omni Demo Non-Commercial License（Mars Express / OMEGA 等の非商用制限を含むデモ用ライセンス）。 |
| `Packaging/README.md` | 2026-11-10 | **正本（一部破損あり）** | `Packaging/` スクリプト群による Core / Samples / Demo の生成・署名・検証・リリース手順。<br>**【要修正（文書破損）】** 65行目が `- demo: Omni.Demo-<ver>.zip を展開したプロジェクトを開き、デモの S## リリースの手順` と途中で切れて見出しと結合しており、81行目にも ` Release ができる（不要なら Releases から削除する）。` という切り貼り残骸がある。 |
| `Tools/NativeDrawAdapters/Grass/README.md` | 2026-11-06 | **開発ツール説明書** | Grass（Indirect Draw）を Omni へ接続するローカル検証・生成・復元アダプターの手順書（Git管理外ローカルツール配下）。 |
| `Tools/SampleProjectAcceptance/README.md` | 2026-11-09 | **正本（受入ハーネス）** | `Tools/Invoke-OmniAcceptance.ps1` と SampleProjects を用いた配布パッケージ受入テストの手順書。Git管理対象の正式ハーネス文書。 |
| `ExternalData/Asteria/ColonyShip/README.md` | 2026-10-22 | **外部データ出典** | Asteria デモ用の移民船ハルカ（ColonyShip）モデルの出所メモ。 |
| `ExternalData/Asteria/ColonyShip/README_GameEngine.md` | 2026-10-15 | **外部データ仕様** | 相対論的移民船アセットのメッシュ・Legacy Animation・URP Lit マテリアル仕様書。 |

### 3.3 製品同梱ドキュメント・検証入口（`Assets/Omni/Core/**` 11ファイル）

| ファイルパス | 最終更新 | 状態区分 | Argon による内容要約・レビュー指摘事項 |
| --- | --- | --- | --- |
| `Assets/Omni/Core/Documentation/README.md` | 2026-11-12 | **正本（製品マニュアル）** | パッケージ購入者・利用者向けの総合入口。導入、対応環境（Unity 6000.6.6f1, URP 17.6.0）、ビルド対象、チュートリアル、Verification Hub、各デモ（EarthToMoon, SolarSystem, CosmicScale 3シーン）の説明。 |
| `Assets/Omni/Core/Documentation/KnownBehaviours.md` | 2026-11-13 | **正本（製品FAQ/制限）** | 利用者向けの既知の挙動16項目（Forwardの点光源制限、Deferredビルド停止、巨大な1枚の面による遮蔽、巨大な球の角張り、DOTS非対応など）。<br>**【レビュー観点】** 2026-11-13〜14 の遠方点光源対応（`RadialLightPresentation`）や近傍切り出し（`OmniNearPatch`）・交点方式との整合性を再確認する価値あり。 |
| `Assets/Omni/Core/Documentation/ShaderAndMaterialWorkflow.md` | 2026-11-13 | **正本（製品運用）** | Omni Manager による標準／対数の一括切替、変換保証の3段階、Material台帳、独自Shader/Graph/VFX、Scene BRG準備・ベイク最適化の説明。 |
| `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | 2026-11-13 | **正本（Shader作成）** | 自作 HLSL Shader / Shader Graph を対数描画に対応させるための詳細ガイド、機械判定の仕組み、AI変換依頼機能の説明。 |
| `Assets/Omni/Core/Documentation/CustomShaderAiPrompt.md` | 2026-10-15 | **正本（AI変換テンプレート）** | Omni Manager が外部AIへ自作ShaderのOmni対応書き換えを依頼する際に使用するシステムプロンプト正本。 |
| `Assets/Omni/Core/Documentation/ShaderApi.md` | 2026-10-15 | **正本（公開HLSL契約）** | `ExternalDrawPaths.Register` と公開 HLSL include（`RadialInject.hlsl` 等）の API 契約。 |
| `Assets/Omni/Core/Documentation/ShaderGraphSamples.md` | 2026-10-15 | **正本（Graph見本）** | Shader Graph サンプル一覧と、物体 Graph / Fullscreen Graph における深度出力の制限説明。 |
| `Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md` | 2026-10-15 | **正本（UI操作）** | Scene View の Radial Overlay の利用者向け操作説明。 |
| `Assets/Omni/Core/Documentation/Third-Party Notices.md` | 2026-11-12 | **正本（権利表記）** | Unity URP、NASA LOLA/LROC、GEBCO、Poly Haven、JPL/NAIF 等のサードパーティ権利表記。 |
| `Assets/Omni/Core/Documentation/Licenses/com.unity.render-pipelines.universal-LICENSE.md` | 2026-10-15 | **正本（ライセンス）** | URP 由来の fork シェーダーに対する Unity Companion License 表記。 |
| `Assets/Omni/Core/Verification/README.md` | 2026-11-14 | **正本（検証Scene案内）** | `Verification/Hub.unity` および機能別検証 Scene（D01〜D07、基礎比較 B01〜B05 等）の操作・見方。2026-11-14 の CPU 参照見本列・D07 追加まで反映済み。 |

### 3.4 開発専用・実験用 README（`Assets/Omni/Development/**`, `Experimental/**` 8ファイル）

| ファイルパス | 最終更新 | 状態区分 | Argon による内容要約・レビュー指摘事項 |
| --- | --- | --- | --- |
| `Assets/Omni/Development/DemoAuthoring/CosmicScale/GuideSources/SOURCES.md` | 2026-10-15 | **開発用資料** | CosmicScale デモのガイド画像の出典記録（配布対象外）。 |
| `Assets/Omni/Development/Distribution/PackageSamples/QuickStart/README.md` | 2026-11-10 | **配布サンプル原本** | `com.omni.rendering.samples` の QuickStart サンプルに含まれる README 原本。<br>**【要注意】** `Docs/Plans/OmniWindowMenuInventory.md` 行74で指摘されている通り、`OmniPackageSampleBuilder` がコード内から生成する旧文面とこのコミット済みファイルのどちらを正とするかの未決事項に関連。 |
| `Assets/Omni/Development/ParallaxMeasure/README.md` | 2026-10-18 | **開発用測定記録** | POM（視差オクルージョンマッピング）相当の視差測定ツールの使い方と2026-10-18測定結果。 |
| `Assets/Omni/Development/Verification/RenderComparison.md` | 2026-11-10 | **開発用ツール仕様** | 標準と対数のフレーム比較ツールの構成と確認範囲。 |
| `Assets/Omni/Development/VirtualGeometry/README.md` | 2026-10-30 | **開発用VG説明書** | 開発用 Virtual Geometry デモ・計測台（R0〜R3、UE5.8 Nanite比較）の説明書。 |
| `Assets/Omni/Experimental/DotsRadial/README.md` | 2026-10-15 | **実験用（非配布）** | DOTS Radial Research Base の操作・生成・制約説明書（0.1では非配布）。 |
| `Assets/Omni/Experimental/DotsRadial/SceneDesign.md` | 2026-10-15 | **実験用設計（非配布）** | DOTS Radial Research Base のシーン構成・負荷軸・合格境界の設計書。 |
| `Assets/Omni/Experimental/VirtualGeometry/README.md` | 2026-10-26 | **実験用（配布予定）** | Experimental Virtual Geometry パッケージの内部構成・ストリーミング接続・動作条件。より新しい全体整理は `Docs/VirtualGeometryUsage.md` (2026-11-13) と `Docs/Plans/VirtualGeometryArchitecture.md` (2026-11-12) にあるため、記述の差分に注意。 |

### 3.5 開発ドキュメント正本（`Docs/*.md` 20ファイル）

`Docs/` 直下は開発・設計・検証・運用の正本群であるが、一部に作業ログや巨大化したバグ調査記録が混在している。

| ファイルパス | 最終更新 | 行数 | 状態区分 | Argon による内容要約・レビュー指摘事項 |
| --- | --- | ---: | --- | --- |
| `Docs/README.md` | 2026-11-12 | 70 | **正本（開発入口）** | 開発ドキュメントの索引・Scene配置一覧・VG/Nanite移行中の用語規約・情報の優先順位を定義。<br>**【レビュー観点】** `Docs/Plans/` 88件のうち14件、`Docs/refactoring-designs/` 12件のうち1件のみが表からリンクされており、直近（2026-11-10〜14）の重要設計（Logical Timeline、交点方式、遠方ライト、近傍切り出し、参照見本列）が「読む順序」表に未登録。 |
| `Docs/Architecture.md` | 2026-11-12 | 117 | **正本（全体設計）** | フォルダ構成、モジュール責務、データフロー、描画経路（Smooth Log `S=1` 固定、`RadialIdentityWarp`、Terrain patch、照明Space Component）、対応プラットフォーム、HUD Tooltip（`OmniHudTooltip`）を定義。<br>**【要注意（矛盾）】** 行16・47で「デモは別の unitypackage で配る」と記載されているが、`README.md` / `Packaging/README.md` / `OmniUniversalInvariants.md` 行86では「デモは `Omni.Demo-<version>.zip`（Unityプロジェクト）として配る」となっており食い違っている（`CurrentWork.md` 行31に記録あり）。 |
| `Docs/OmniUniversalInvariants.md` | 2026-11-14 | 113 | **正本（普遍不変条件）** | 座標（Q95.96 / Q1.126）、描画・照明（`OmniRadialResolveFragmentDepth`、Forward/Forward+限定、varyingの物理clip-W補間、Light/Reflection Probe/APV、SSAO/ScreenSpaceShadows/MotionVectors/OmniMotionBlur、遠方ライト `LIGHT-FAR-001`）、Picking、BRG、生成物、Reload、観測の3値（`Passed`/`Failed`/`Unavailable`）を定義する最重要文書。 |
| `Docs/Verification.md` | 2026-11-14 | 579 | **正本（検証・Gate）** | MCP接続制御、メモリ目安、証拠の原則、段階別検証規約、通常のGate、Functions検証Scene一覧、配布物の書き出しと受入、観測の前提ゲート、実OS入力確認等を網羅。<br>**【レビュー観点】** 後半（行386以降）に過去の個別実行記録（Scene View RMBエラー、Terminal SSAO切り分け、性能計測）が残っており、正本規約と過去ログの分離余地がある。 |
| `Docs/CoreAcceptance.md` | 2026-11-11 | 134 | **正本（Core受入）** | クリーン取得からの配布 Core 受入手順（`Invoke-OmniAcceptance.ps1 -Profile OmniRelease / UnityUpgrade`）、段階的工程（環境→代表シェーダーと復元→小規模描画→全サンプル・Player）、受取証とリリース判定を定義。 |
| `Docs/RadialGenerator.md` | 2026-11-13 | 307 | **正本（Shader生成器）** | ShaderLab / HLSL / ShaderGraph / VFX の Radial 変換経路、命名契約、変換保証表、自作Shaderの機械判定とAI変換依頼、交点方式（FacePlane）SubShader生成、Scene BRG sidecar を定義。<br>**【未コミット変更あり】** 現在 working tree で Radial 無効 Camera 時の `OmniRadialInvariantObjectClip`（`precise`）に関する記述位置の整理差分がある。また行207に「新方式」「今の方式」という相対呼称が残っており、2026-11-14 確定の「交点方式」「奥行き対数補間」への統一対象。 |
| `Docs/RenderingRegression.md` | 2026-10-18 | 184 | **正本（描画統合回帰）** | `Omni_RenderingRegression` の対象・不変条件、スケールと Case、VFX Graph / ECS→Omni BRG / VFX Hybrid の境界と実行手順。 |
| `Docs/ShaderVariantPolicy.md` | 2026-10-15 | 231 | **正本（Variant規約）** | Shader Variant 増加構造、品質・能力・内容の4層分担、Pass/stageあたり上限 8,192 の Budget、Strip の位置づけと自動検査。 |
| `Docs/SceneViewNavigation.md` | 2026-10-29 | 84 | **正本（Scene View操作）** | Scene View の状態所有、条件付き復帰、操作、飛行キー参照リース、フォーカス対象とBounds、Pickingと選択、有限収束監視の仕様。 |
| `Docs/LogicalNearClip仕様.md` | 2026-10-04 | 43 | **正本（Near Clip契約）** | 論理 Near、Unity projection clip plane、CPU culling 条件の責務分離と変換順序。 |
| `Docs/RadialComparisonDisplay.md` | 2026-10-19 | 46 | **正本（比較表示契約）** | Scene View における Standard / Radial 比較表示の対象・座標・投影・None表示・負荷上限の契約。 |
| `Docs/RadialObserverCamera.md` | 2026-10-15 | 50 | **正本（観察カメラ仕様）** | Game / Player で Radial 圧縮後の世界を俯瞰する `RadialObserverCamera` / `RadialObserverRig` の構成・枠取り・レイアウト仕様。 |
| `Docs/VirtualGeometryUsage.md` | 2026-11-13 | 206 | **正本（VG/VO利用案内）** | Virtual Geometry（VG: ビルド済みメッシュ・平面/球の実行時地形・高さ部品）と Virtual Object（VO）の使い方・前提・コマンドの引き継ぎ文書。 |
| `Docs/論理数値の式入力と共通Math.md` | 2026-10-15 | 21 | **正本（式入力仕様）** | Inspector 等での論理数値の式入力契約と共通 Math の仕様。 |
| `Docs/SolarMarsDust.md` | 2026-11-10 | 19 | **正本（個別機能）** | SolarSystem デモの火星の砂塵 VFX 構成・再生成・検証手順。 |
| `Docs/SolarSystemLiveVerification.md` | 2026-11-12 | 134 | **検証手順・記録** | 共有 Editor での SolarSystem 地表検証、8惑星連続探索、ツアー計測、Job/Burst 比較手順と記録。 |
| `Docs/ExternalVerificationProjects.md` | 2026-10-15 | 66 | **正本（外部検証導入）** | URP 3D Sample（Terminal, Cockpit, Oasis, Garden）等の外部検証プロジェクト導入契約。 |
| `Docs/GitWorkflow.md` | 2026-10-15 | 76 | **正本（Git運用ルール）** | 作業前後・コミット前の確認と、テスト・ビルドによる副作用ファイルの戻し方。 |
| `Docs/CurrentWork.md` | 2026-11-14 | 1,092 | **未解決事項・作業台帳** | 現在の未解決事項を置く台帳だが、**解決済み・完了済みの過去案件（2026-09〜10のUPGRADE群、解決済みRENDER-*等）が大量に残存**しており約275 KB（1,092行）に肥大化している。<br>**【要注意】** 冒頭の `RADIAL-LONG-TRIANGLE-DEPTH-001`（2026-11-13、未修正）は、その後 2026-11-13〜14 に `refactoring-designs/` にて交点方式・物体座標精度・近傍切り出し（`OmniNearPatch`）として実装が進んでいるため、最新状態との同期が必要。 |
| `Docs/UserBugHunt.md` | 2026-10-19 | 1,454 | **履歴（QA調査ログ）** | 2026-09〜10 のユーザー視点 Bug Hunt（UB-001〜UB-060）の巨大作業ログ（約391 KB）。`Docs/README.md` からはリンクされておらず、現在は履歴（Archive）相当。 |

### 3.6 直近リファクタリング・機能設計（`Docs/refactoring-designs/*.md` 12ファイル）

2026-11-01〜2026-11-14 に作成された最新の機能設計・リファクタリング仕様群。すべて実装・検証結果まで記録されているが、`Docs/README.md` の索引には `20261112-1136-planet-surface-to-vg-heights.md` の1件しか載っていないため、正本索引への接続または正本（`RadialGenerator.md`, `OmniUniversalInvariants.md` 等）への統合確認が重要である。

| ファイルパス | 最終更新 | 行数 | 他文書からの参照数 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | --- | --- |
| `Docs/refactoring-designs/20261101-gas-fractal-volume.md` | 2026-11-01 | 27 | 1 | **実装済（合意済）** | 土星内部のフラクタル体積描画への移行設計。`Docs/Plans/GasGiantInteriorRendering.md` から参照。 |
| `Docs/refactoring-designs/20261110-2207-logical-timeline.md` | 2026-11-12 | 344 | 3 | **一部実装（段7まで実施決定）** | Logical 座標の Timeline（`LogicalTimelineClock`, `LogicalTimelineDriver`, `LogicalTransform` キーフレーム編集）設計。CosmicScale への適用は実装済み（現在 working tree に `CosmicScaleTimelineAuthoring.cs` 等の未コミット変更あり）。**【2026-11-14 ユーザー決定】** Moon・EarthToMoon への拡張、段6.5（`LogicalAnimationTrack` キーフレーム編集）、段7（文書更新）まで全て実施対象とする。 |
| `Docs/refactoring-designs/20261112-1136-planet-surface-to-vg-heights.md` | 2026-11-14 | 438 | 5 | **実装済（合意済・正本級）** | 旧 `PlanetSurface` を解体し、天体高さ部品を VG（`IPlanetHeightProvider`、重ね書き層、接地、常駐粗い層）へ一本化した設計と実施記録。`Architecture.md` からも参照。 |
| `Docs/refactoring-designs/20261112-1700-planet-surface-color-shared.md` | 2026-11-12 | 94 | 1 | **実装済（合意済）** | 月面の色タイル（`VGSampleCellTile`）と色ゆらぎ（`VGApplyColorNoise`）を VG の共通部品（`PlanetSurfaceColor.hlsl`, `PlanetNoiseColorSource.cs`）に統合し3デモで共有。 |
| `Docs/refactoring-designs/20261112-1830-shared-lunar-craters.md` | 2026-11-12 | 116 | 0 | **実装済（合意済・未参照）** | 月のクレーター（`PlanetCraterField`, `PlanetCraterHeightProvider`, `PlanetCraters.hlsl`, `BodySurfaceProfiles.Moon.Craters`）を VG 共通部品化し3デモで共有。他文書からのリンクが 0 件のため `Docs/README.md` または `VirtualGeometryUsage.md` からの参照追加を推奨。 |
| `Docs/refactoring-designs/20261113-1500-radial-face-plane-depth.md` | 2026-11-14 | 199 | 4 | **実装済（合意済・正本級）** | **交点方式**（Face Plane: 画素で面と視線の交点から奥行き・照明位置・模様を作る）の基本設計と段階1・2（変換器 `HlslRadialFacePlaneRewrite` への組込み、D05 検証）の記録。 |
| `Docs/refactoring-designs/20261113-1642-logical-far-lights.md` | 2026-11-14 | 242 | 1 | **実装済（合意済・正本級）** | 原点から遠い場所の Point / Spot ライトを `RadialLightPresentation` と `RadialCameraPhysicalOrigin` でカメラ基準に配置し、Camera far 拡張＋平行光近似で照らす設計（`LIGHT-FAR-001`）。 |
| `Docs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md` | 2026-11-14 | 170 | 2 | **実装済（合意済）** | 交点方式で Logical の巨大倍率（10⁹〜10¹⁸ m）がかかった長い物でも精度を保つため、視点の物体座標を `FacePlaneEyeObject`（float×2）で渡し物体座標で交点を求める設計と D06 検証。 |
| `Docs/refactoring-designs/20261114-0100-omni-basics-comparison-scenes.md` | 2026-11-14 | 106 | 0 | **実装済（合意済・未参照）** | Omni の基礎比較 Scene `B01`〜`B05`（`BasicsComparisonSceneBuilder`）と照明サンプル `L01`〜`L03` の設計・観測記録。DX12 逆Z float では B01・B03 の標準列も崩れなかった事実を記録。 |
| `Docs/refactoring-designs/20261114-0130-long-triangle-near-camera-coverage.md` | 2026-11-14 | 130 | 2 | **履歴（案A撤去済）** | 長い三角形のカメラ近傍ラスタ被覆欠けに対する案A（Geometry Shader で画面を覆う四角形を出す）の設計・実装と、**同日中に案B（CPU `OmniNearPatch`）へ置き換えて撤去した経緯**を記録。 |
| `Docs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md` | 2026-11-14 | 153 | 3 | **実装済（合意済・正本級）** | **近傍切り出し**（案B: `OmniNearPatch` / `NearPatchClipper`）の設計と実装記録。CPU の **double-double（約106 bit）** でカメラ近傍（既定 100 km）の長い三角形を切り出し、Geometry Shader 覆いを撤去。Scene View・GPU ピッカー選択・D07 実入力・WebGPU（`OmniFacePlaneShaderStripper`）確認まで記載。WebGPU での奥行き対数補間時の元三角形崩れ消去は未設計の残課題として明記。 |
| `Docs/refactoring-designs/20261114-1400-verification-reference-column.md` | 2026-11-13 | 101 | 3 | **実装済（合意済・正本級）** | 比較検証 Scene（D05, D06, B01〜B05）の右端に、CPU が double 光線追跡で描く「正解の見本」列（`OmniReferenceTracer`, `OmniReferenceView`, `OmniReferenceColumn`）を追加する設計と実装結果。 |

### 3.7 URP アップグレード契約（`Docs/URPUpgrade/*.md` 2ファイル）

| ファイルパス | 最終更新 | 行数 | 状態区分 | Argon による内容要約・レビュー指摘事項 |
| --- | --- | ---: | --- | --- |
| `Docs/URPUpgrade/RadialLitLightingContract.md` | 2026-11-04 | 90 | **正本（URP更新契約）** | URP 更新時に維持すべき Radial Lit 照明契約、正本と派生物の境界、更新手順と合否判断基準。 |
| `Docs/URPUpgrade/UrpVersionNotes.md` | 2026-11-04 | 138 | **正本（URP版別知見）** | URP 17.3（Unity 6000.3）、URP 17.6（Unity 6000.6）、将来の URP 17.7（Unity 7.0）における内部実装の差異・例外知見・版上げ時の確認表。`OmniUniversalInvariants.md` から参照。 |

### 3.8 空間責務整理・履歴（`Docs/SpatialRefactor/**` 25ファイル）

2026-09-27〜2026-10-15 に行われた Logical / Radial / Camera Projection / Proxy 分類 / Settings 転写の空間責務分離リファクタリング文書群。

| ファイルパス | 最終更新 | 行数 | 状態区分 | Argon による内容要約・レビュー指摘事項 |
| --- | --- | ---: | --- | --- |
| `Docs/SpatialRefactor/Charter.md` | 2026-10-04 | 131 | **完了済 Charter** | 空間責務整理の適用範囲、最終目的、全フェーズ共通規約、互換性確認対象、完了判定。 |
| `Docs/SpatialRefactor/State.md` | 2026-10-15 | 305 | **完了時点の状態記録** | Phase 01〜04 完了時点（2026-10-15）の採用判断、依存と責務、空間変換表、試験結果と保留事項。<br>**【レビュー観点】** 2026-10-15 時点のスナップショットであり、現行の普遍条件は `Docs/OmniUniversalInvariants.md` が正本。 |
| `Docs/SpatialRefactor/NextTask.md` | 2026-10-04 | 33 | **完了・再開条件** | 空間責務整理の完了宣言と、将来再開する場合の条件・保存済み検証の扱い。 |
| `Docs/SpatialRefactor/CameraProjectionOwnership.md` | 2026-10-04 | 32 | **個別責務契約** | Camera 投影状態の所有境界、適用と復元の契約、回帰テスト入口。 |
| `Docs/SpatialRefactor/LogicalHierarchyOwnership.md` | 2026-10-04 | 42 | **個別責務契約** | Logical の階層・proxy 分類と収集結果の通知契約、購読寿命、検証入口。 |
| `Docs/SpatialRefactor/SettingsAuthoringOwnership.md` | 2026-10-15 | 29 | **個別責務契約** | Radial 設定の Component 転写契約と Scene View anchor の順序。 |
| `Docs/SpatialRefactor/History/20260927-FinalAudit/Completion.md` | 2026-10-04 | 38 | **履歴（Archive）** | 空間責務整理の最終監査完了記録。 |
| `Docs/SpatialRefactor/History/20260927-LogicalHierarchyCharacterization/Completion.md` | 2026-10-04 | 53 | **履歴（Archive）** | Logical 階層通知の characterization 検収記録。 |
| `Docs/SpatialRefactor/History/20260927-LogicalHierarchyOwnership/Completion.md` | 2026-10-04 | 56 | **履歴（Archive）** | Logical 階層通知の所有分離検収記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase01/lighting-findings.md` | 2026-10-04 | 70 | **履歴（Archive）** | Phase 01 照明責務の読み取り調査記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase01/logical-radial-findings.md` | 2026-10-04 | 101 | **履歴（Archive）** | Phase 01 Logical / Radial 初回責務調査記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase02/Completion.md` | 2026-10-04 | 45 | **履歴（Archive）** | Phase 02 投影数値契約の所有移動完了記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase02/ExecutionTask.md` | 2026-10-04 | 102 | **履歴（Archive）** | Phase 02 実行タスク指示書。 |
| `Docs/SpatialRefactor/History/20260927-Phase02/final-review.md` | 2026-10-04 | 86 | **履歴（Archive）** | Phase 02 適用後・独立最終レビュー記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase02/Resume.md` | 2026-10-04 | 29 | **履歴（Archive）** | Phase 02 中断時の再開情報メモ。 |
| `Docs/SpatialRefactor/History/20260927-Phase02/review-before.md` | 2026-10-04 | 48 | **履歴（Archive）** | Phase 02 実移行前の独立レビュー記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase02/review-resume.md` | 2026-10-04 | 114 | **履歴（Archive）** | Phase 02 再開時レビュー記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase03/Completion.md` | 2026-10-04 | 63 | **履歴（Archive）** | Phase 03 照明位置契約の回帰完了記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase03/ExecutionTask.md` | 2026-10-04 | 50 | **履歴（Archive）** | Phase 03 実行タスク指示書。 |
| `Docs/SpatialRefactor/History/20260927-Phase04/Completion.md` | 2026-10-04 | 64 | **履歴（Archive）** | Phase 04 空間責務境界の最終検収完了記録。 |
| `Docs/SpatialRefactor/History/20260927-Phase04/ExecutionTask.md` | 2026-10-04 | 34 | **履歴（Archive）** | Phase 04 実行タスク指示書。 |
| `Docs/SpatialRefactor/History/20260927-Phase04/projection-review.md` | 2026-10-04 | 76 | **履歴（Archive）** | Phase 04 投影数値契約・Phase 02 証跡の独立検収記録。 |
| `Docs/SpatialRefactor/History/20260927-ProjectionOwnership/Completion.md` | 2026-10-04 | 49 | **履歴（Archive）** | Camera 投影状態の所有分離検収記録。 |
| `Docs/SpatialRefactor/History/20260927-ProxyClassificationOwnership/Completion.md` | 2026-10-04 | 56 | **履歴（Archive）** | Proxy 分類通知の所有分離検収記録。 |
| `Docs/SpatialRefactor/History/20260927-SettingsAuthoring/Completion.md` | 2026-10-04 | 43 | **履歴（Archive）** | Settings 転写の所有分離検収記録。 |

### 3.9 検証証跡レポート（`Docs/VerificationArtifacts/**` 24ファイル）

特定の検証 Run・実験・候補パッケージに対する時点証跡の README / Report 群（計24件）。現行仕様の正本ではなく、対応する設計書（`GrassIndirectDrawConversion.md`, `OmniUrp668ReleaseAcceptance.md`, `TerrainTreeMaterialDiagnostics.md`, `VirtualGeometryArchiveConnections.md` 等）の根拠証跡として保持されている。

| サブフォルダ / ファイルパス | 最終更新 | 行数 | 状態区分 | Argon による内容要約 |
| --- | --- | ---: | --- | --- |
| `Docs/VerificationArtifacts/GrassIndirect/20261105-actual-huge16/README.md` | 2026-11-05 | 15 | **時点証跡** | Grass の実 Scene 共通 1e21 静止描画の境界確認。 |
| `Docs/VerificationArtifacts/GrassIndirect/20261105-culling-observation08/README.md` | 2026-11-10 | 7 | **時点証跡** | Grass の欠落段階の観測。 |
| `Docs/VerificationArtifacts/GrassIndirect/20261105-depth-input11/README.md` | 2026-11-05 | 11 | **時点証跡** | Grass の Compute 入力深度の整合確認（隔離近距離）。 |
| `Docs/VerificationArtifacts/GrassIndirect/20261105-direct-clip06-07/README.md` | 2026-11-05 | 14 | **時点証跡（不採用）** | Grass 頂点 HLSL の直接変更実験（部分効果のため製品不採用）。 |
| `Docs/VerificationArtifacts/GrassIndirect/20261105-native-baseline05/README.md` | 2026-11-05 | 14 | **時点証跡** | Grass の通常描画基準（2026-11-05）。 |
| `Docs/VerificationArtifacts/GrassIndirect/20261105-resource-anchor12/README.md` | 2026-11-05 | 7 | **時点証跡** | Grass の明示資源登録と Logical アンカー確認。 |
| `Docs/VerificationArtifacts/ReleaseScope/20261109-signed-package-aa9af167/README.md` | 2026-11-10 | 10 | **時点証跡** | 署名済み候補 `aa9af167` のサンプル組立と隔離導入記録。 |
| `Docs/VerificationArtifacts/SceneBrgColor/20261104/README.md` | 2026-11-04 | 93 | **時点証跡** | 標準／Omni の色と影の修正・4条件比較（2026-11-04）。 |
| `Docs/VerificationArtifacts/SceneBrgColor/20261104-edge13/README.md` | 2026-11-10 | 43 | **時点証跡** | 木の色・影・巨大座標の実描画確認。 |
| `Docs/VerificationArtifacts/SceneBrgColor/20261104-edge28/README.md` | 2026-11-04 | 29 | **時点証跡** | SpeedTree の影用投影を分離した候補の4条件確認。 |
| `Docs/VerificationArtifacts/SceneBrgColor/20261104-edge31/README.md` | 2026-11-04 | 21 | **時点証跡** | SpeedTree の影用投影を分離し深度を直接復元した候補確認。 |
| `Docs/VerificationArtifacts/SceneBrgColor/20261104-edge34/README.md` | 2026-11-04 | 22 | **時点証跡** | SpeedTree の影と葉の輪郭の比較。 |
| `Docs/VerificationArtifacts/SceneBrgColor/20261105-product-split-01/README.md` | 2026-11-10 | 43 | **時点証跡** | 製品 Core の標準／Omni 4条件の描画確認。 |
| `Docs/VerificationArtifacts/SceneBrgColor/20261106-product-latest-38/README.md` | 2026-11-06 | 30 | **時点証跡** | 最新候補 Core の4条件描画確認。 |
| `Docs/VerificationArtifacts/SolarSystem/20261031-progressive-exploration/README.md` | 2026-11-10 | 15 | **時点証跡** | SolarSystem 段階的探索の過去観測（2026-10-31）。 |
| `Docs/VerificationArtifacts/SolarSystem/20261101-burst-comparison/README.md` | 2026-11-10 | 15 | **時点証跡** | SolarSystem Jobs＋Burst の過去比較（2026-11-01）。 |
| `Docs/VerificationArtifacts/SolarSystem/20261101-streaming-decision/README.md` | 2026-11-10 | 8 | **時点証跡** | SolarSystem ローカル I/O と既定 backend の判断（2026-11-01）。 |
| `Docs/VerificationArtifacts/TerrainTree/20261106-authored-layer-51/README.md` | 2026-11-06 | 9 | **時点証跡** | 実 TerrainLayer を使う地面と木の比較。 |
| `Docs/VerificationArtifacts/TerrainTree/20261106-mesh-lod-48/README.md` | 2026-11-06 | 15 | **時点証跡** | Terrain に配置した木の距離と巨大座標確認。 |
| `Docs/VerificationArtifacts/TerrainTree/20261106-shadow-control-50/README.md` | 2026-11-06 | 15 | **時点証跡** | Terrain の木と影の対照確認。 |
| `Docs/VerificationArtifacts/VirtualGeometry/20261026-archive-grid-comparison/README.md` | 2026-11-10 | 10 | **時点証跡** | 惑星格子と独立 archive の CPU 比較 README。 |
| `Docs/VerificationArtifacts/VirtualGeometry/20261026-archive-grid-comparison/Report.md` | 2026-11-10 | 112 | **時点証跡レポート** | 惑星用格子と汎用 archive の境界接続比較の詳細レポート。 |
| `Docs/VerificationArtifacts/VirtualGeometry/20261026-connected-archives/README.md` | 2026-11-10 | 9 | **時点証跡** | 独立 archive 接続の CPU 契約 README。 |
| `Docs/VerificationArtifacts/VirtualGeometry/20261026-connected-archives/Report.md` | 2026-11-10 | 106 | **時点証跡レポート** | 独立汎用メッシュ archive 接続の CPU 完了報告。 |

### 3.10 機能・デモ設計・計画（`Docs/Plans/*.md` 全88ファイル）

`Docs/Plans/` には 88 ファイルが存在するが、`Docs/README.md` の「読む順序」からリンクされているのは 14 ファイルのみであり、残りの 74 ファイルは個別サブ計画・スパイク・段階移行メモ・過去作業の引き継ぎプロンプト等として混在している。以下、領域別に全 88 ファイルを分類・棚卸しする。

#### (A) Asteria デモ関連（10ファイル）

| ファイルパス | 最終更新 | 行数 | 他参照 | README掲載 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | :---: | --- | --- |
| `Docs/Plans/AsteriaDesign.md` | 2026-11-12 | 130 | 4 | ○ | **正本（デモ全体設計）** | 人工惑星 Asteria デモの全体設計。範囲、段階（M0〜）、世界の正本、VG地表描画（2026-10-15）、移民船を定義。 |
| `Docs/Plans/AsteriaBlackHole.md` | 2026-10-15 | 552 | 2 | — | **詳細設計（一部未決あり）** | 巨大ブラックホール環境と発電文明の物理・視覚統合設計。円盤外縁（20〜30 Rs vs 78 Rs外）やコロナ硬放射の扱い等に未決事項あり。 |
| `Docs/Plans/AsteriaBlenderKit.md` | 2026-10-29 | 415 | 5 | — | **実装済（キット規約）** | Blender 基礎メッシュ＋基準テクスチャキットと容量ティアの仕様、都市建物外装への統合、M1・M2 検証記録。 |
| `Docs/Plans/AsteriaCityGeneration.md` | 2026-10-15 | 320 | 2 | — | **実装済（都市生成仕様）** | L1〜L4 の都市生成階層・形状文法と Python 基準実装から C#（`AsteriaCity*`）への移植・一致検証仕様。 |
| `Docs/Plans/AsteriaContentDelivery.md` | 2026-10-29 | 92 | 2 | — | **実装済（配信仕様）** | Addressables による Asteria コンテンツ配信設計と StreamingAssets（`.otp`）との分担。 |
| `Docs/Plans/AsteriaNightStreet.md` | 2026-10-27 | 744 | 2 | — | **進行中計画（未決あり）** | 夜の地上街路計画。Blender 目標画、技術方式、WebGPU BC圧縮や web ティア解像度等の未確認事項を記載。 |
| `Docs/Plans/AsteriaOrbitalMining.md` | 2026-10-06 | 244 | 2 | — | **草案（判断待ち）** | 軌道角運動量の採掘に関する物理・工学・宇宙考古学設定の草案。§9 にユーザー判断待ち項目あり。 |
| `Docs/Plans/AsteriaStreetActors.md` | 2026-10-29 | 28 | 1 | — | **実装契約・検証境界** | Asteria Street の Android / Mech アクターの実装契約と受入境界。 |
| `Docs/Plans/AsteriaStreetKit.md` | 2026-10-24 | 622 | 0 | — | **詳細契約（未参照）** | 夜の通りの Blender キット部品一覧・寸法・LOD・頂点規約・発光帯メタデータの詳細契約。`AsteriaBlenderKit.md` 等からリンクされていないため参照接続を推奨。 |
| `Docs/Plans/AsteriaVirtualObject.md` | 2026-10-23 | 275 | 5 | — | **設計・実装記録** | Asteria Virtual Object（VO）の定義、不変条件、R1〜R3 階層、移民船・着陸艇・リング・都市詳細への適用記録。 |

#### (B) Cosmic Scale / Hierarchy / Events デモ関連（4ファイル）

| ファイルパス | 最終更新 | 行数 | 他参照 | README掲載 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | :---: | --- | --- |
| `Docs/Plans/CosmicScaleDesign.md` | 2026-11-11 | 197 | 5 | ○ | **正本（デモ設計・未コミット変更あり）** | 陽子から観測可能な宇宙までの45段比較デモの設計。現在 working tree で `Timeline/CosmicScaleAutoplay.playable` と `build-autoplay-timeline` に関する追記差分あり。 |
| `Docs/Plans/CosmicHierarchyDesign.md` | 2026-11-11 | 150 | 1 | ○ | **正本（デモ設計）** | 2つ目の Scene（月→地球→太陽→いて座A*→局所銀河群→…→観測可能な宇宙→ブラックホール自由落下）の設計と受入結果。 |
| `Docs/Plans/CosmicEventsDesign.md` | 2026-11-11 | 163 | 0 | — | **正本（デモ設計・README未掲載）** | 3つ目の Scene（ミリ秒パルサーから億年の銀河衝突までの宇宙イベント図鑑）の設計。<br>**【要修正】** 公開デモの1つ（`Assets/Omni/Core/Documentation/README.md` 行110に記載）だが、`Docs/README.md` の「読む順序」表から漏れている。 |
| `Docs/Plans/CosmicNebula3D.md` | 2026-10-15 | 119 | 2 | — | **個別計画（星雲立体化）** | CosmicScale における星雲の3D体積・星配置の計画と検証項目。 |

#### (C) Earth to Moon / Moon デモ・Streaming 関連（6ファイル）

| ファイルパス | 最終更新 | 行数 | 他参照 | README掲載 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | :---: | --- | --- |
| `Docs/Plans/EarthToMoonDesign.md` | 2026-11-13 | 221 | 4 | ○ | **正本（デモ設計）** | Earth to Moon デモの全体設計（構成、地上アンカーの島、海、大気、雲、歩行モード P10、月面の足元 VG、WebGPU/DX12 Player受入）。 |
| `Docs/Plans/EarthToMoonQualityGate.md` | 2026-11-12 | 20 | 1 | ○ | **正本（デモ検証仕様）** | Earth to Moon デモの受入確認項目と影経路等の既知の制限。 |
| `Docs/Plans/MoonDesign.md` | 2026-11-12 | 342 | 12 | — | **正本（デモ設計・README表外）** | Moon デモ（月データのストリーミング、地面 POM、1 cm 接近、WebGPU 公開）の正本設計書。`CurrentWork.md` 等から12箇所参照されているが `Docs/README.md` の表には単独行がない。 |
| `Docs/Plans/MoonGenericMeshMigration.md` | 2026-10-29 | 136 | 1 | — | **移行設計・記録** | Moon2 の汎用メッシュ VG 化と視点の揺れ修正、色要求・ローカル pack 永続化の設計と実装記録。 |
| `Docs/Plans/StreamingRuntime.md` | 2026-11-10 | 105 | 7 | — | **正本（Streaming仕様）** | `Omni.Streaming` ランタイム、`.otp` コンテナ形式 v1.0、不変条件 I1〜I4、`StreamingInspector` 試験台の仕様正本。`Architecture.md` から参照。 |
| `Docs/Plans/StreamingSpike.md` | 2026-10-19 | 167 | 2 | — | **実測スパイク記録** | WebGPU（ブラウザ）上の HTTP Range (206)、同時要求数、IndexedDB (`FS.syncfs`)、GitHub Pages 実測のスパイク記録。 |

#### (D) Solar System / Saturn デモ関連（20ファイル）

Solar System デモに関しては、正本 `SolarSystemDesign.md` のほかに、2026-10-25〜11-12 の個別改善タスクごとに 19 個の計画・検証ファイルが細分化して作られている。

| ファイルパス | 最終更新 | 行数 | 他参照 | README掲載 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | :---: | --- | --- |
| `Docs/Plans/SolarSystemDesign.md` | 2026-11-12 | 166 | 2 | ○ | **正本（デモ設計・未コミット変更あり）** | Solar System デモ（32天体＋小天体、暦、自転、照明、地表VG、操作）の総合設計。現在 working tree に微修正差分あり。 |
| `Docs/Plans/SaturnRingDistanceRendering.md` | 2026-11-11 | 103 | 4 | ○ | **正本（土星の輪仕様）** | 土星の輪の距離別描画（VG・2D粒・透過テクスチャと連続反射、浅い視線角接続）の仕様と実装記録。 |
| `Docs/Plans/SaturnIceSharedRendering.md` | 2026-10-31 | 80 | 1 | — | **個別設計（実装済）** | 土星の環の氷表現をデモ間で共有する設計と3距離間の位置一致仕様。 |
| `Docs/Plans/SaturnVgPrepassSelection.md` | 2026-10-30 | 187 | 0 | — | **個別設計（限定実装・未参照）** | VG generic provider の選択共有と prepass 設計案（土星専用 opt-in として実装）。 |
| `Docs/Plans/GasGiantInteriorRendering.md` | 2026-11-02 | 11 | 1 | — | **短い検証方針メモ** | ガス惑星のフラクタル体積内部の検証基準メモ（実設計は `refactoring-designs/20261101-gas-fractal-volume.md`）。統合候補。 |
| `Docs/Plans/SolarCatalogTreeViewRefactoring.md` | 2026-10-30 | 40 | 0 | — | **実装済記録（未参照）** | 太陽系カタログ UI の TreeView 移行設計と検証結果。 |
| `Docs/Plans/SolarCatalogVirtualization.md` | 2026-10-28 | 28 | 0 | — | **実装済記録（未参照）** | SolarSystem 天体一覧 UI の仮想化設計。 |
| `Docs/Plans/SolarMeshConservativeRasterDepth.md` | 2026-10-28 | 66 | 3 | — | **正本補助（保守的深度）** | 実形状地表の近平面による描画欠落を修正する保守的 raster 深度（`_OmniRadialConservativeDepth`）の仕様。`OmniUniversalInvariants.md` から参照。 |
| `Docs/Plans/SolarSurfacePredictiveStreaming.md` | 2026-10-31 | 43 | 4 | — | **実装済（先読み探索）** | 元データの画素サイズと先読み生成に合わせた地表探索仕様。 |
| `Docs/Plans/SolarSystemBurstCloseRangeFrames.md` | 2026-11-01 | 49 | 1 | — | **中間調査・改善記録** | Job＋Burst の近接 frame 改善（同期 I/O の有界化）。後続は `SolarSystemStreamingFrameStalls.md`。 |
| `Docs/Plans/SolarSystemCaptureReadback.md` | 2026-10-28 | 13 | 1 | — | **断片メモ（13行）** | キャプチャと選択マテリアル lease 保持の短い契約メモ。`SolarSystemDesign.md` 等への統合候補。 |
| `Docs/Plans/SolarSystemContinuousExploration.md` | 2026-11-12 | 34 | 4 | — | **実装済（連続探索）** | SolarSystem の8惑星連続探索・ワンカット計測の設計。 |
| `Docs/Plans/SolarSystemJobsBurstFinalVerification.md` | 2026-11-01 | 68 | 4 | — | **比較検証記録** | Job＋Burst 最終版の全8惑星比較検証と採用判定記録。 |
| `Docs/Plans/SolarSystemProgressiveExploration.md` | 2026-11-11 | 47 | 2 | — | **実装済（段階的探索）** | 接地点を確保した段階的探索とローカル I/O・backend 判断。 |
| `Docs/Plans/SolarSystemScalableExploration.md` | 2026-11-10 | 120 | 5 | — | **正本補助（Exploration基盤）** | `Omni.Exploration.Core` 共通 UI・全カタログ探索・分割配信・小天体近景描画境界の仕様。`Architecture.md` から参照。 |
| `Docs/Plans/SolarSystemSelectionPrewarm.md` | 2026-10-31 | 78 | 3 | — | **実装済（先行準備）** | 天体選択直後の先行準備（prewarm）仕様。 |
| `Docs/Plans/SolarSystemStreamingFrameStalls.md` | 2026-11-01 | 91 | 4 | — | **改善・最終判定記録** | 近接 frame 悪化の切り分け（P0〜P3）と既定経路の最終採用判定記録。 |
| `Docs/Plans/SolarSystemSurfaceCoverage.md` | 2026-10-28 | 95 | 3 | — | **実装済（27天体地表）** | 固体27天体の地表データ接続設計。 |
| `Docs/Plans/SolarSystemSurfaceData.md` | 2026-10-25 | 141 | 2 | — | **データ仕様・出典** | M2 地表データ（月・水星・火星等）の元データ、利用条件、陰影除去（反射率化）の仕様。 |
| `Docs/Plans/SolarSystemTerrainJobsBurst.md` | 2026-11-01 | 184 | 2 | — | **実装・計測記録** | 地形生成の Unity Job System＋Burst 実装計画と採否評価記録。 |
| `Docs/Plans/SolarSystemTourPacing.md` | 2026-11-12 | 51 | 4 | — | **実装済（ツアー改善）** | ツアーの停滞解消とテンポ改善設計。 |
| `Docs/Plans/SolarSystemVisibleHeightBounds.md` | 2026-10-31 | 79 | 3 | — | **実装済（標高範囲限定）** | 局所的な標高範囲による生成範囲の限定と要求評価・pool 割当重複削減。 |

#### (E) Virtual Geometry (VG) / Nanite 移行・VSM 関連（22ファイル）

VG（Cell 単位からクラスタ単位・GPU 駆動への移行、および汎用メッシュ archive 接続）に関する設計・ステージ分割文書群。全体整理は `VirtualGeometryArchitecture.md` (2026-11-12) と `Docs/VirtualGeometryUsage.md` (2026-11-13) が最新。

| ファイルパス | 最終更新 | 行数 | 他参照 | README掲載 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | :---: | --- | --- |
| `Docs/Plans/VirtualGeometryNaniteMigration.md` | 2026-10-26 | 434 | 12 | ○ | **正本（移行基本設計）** | VG の地形をクラスタ単位へ移行する承認済み基本設計（E2 実装、geomorph 検証中）。多くの VG サブ文書の親文書。 |
| `Docs/Plans/VirtualGeometryArchitecture.md` | 2026-11-12 | 302 | 0 | — | **総合設計（README未掲載）** | VG・VO・Streaming のアーキテクチャ整理設計書（2026-11-12 更新）。<br>**【要修正】** 最新かつ重要なアーキテクチャ整理文書だが他文書からの参照が 0 件のため、`Docs/README.md` への掲載を推奨。 |
| `Docs/Plans/VirtualGeometryArchiveConnections.md` | 2026-11-10 | 102 | 4 | — | **実装済（CPU契約・スカート維持）** | 独立メッシュ archive の接続契約、惑星格子経路との比較とスカートの扱い。 |
| `Docs/Plans/VirtualGeometrySharedVertexConnections.md` | 2026-11-10 | 68 | 2 | — | **実装・計測記録** | 汎用 VG の共有頂点とインデックスによる領域接続仕様と GPU/CPU 計測結果。 |
| `Docs/Plans/VirtualGeometryCommonClusterContract.md` | 2026-10-28 | 41 | 4 | — | **共通クラスタ契約** | 地形とビルド済みメッシュの共通クラスタ境界と段階別不変条件。 |
| `Docs/Plans/VirtualGeometryIndexedTerrain.md` | 2026-10-29 | 210 | 5 | — | **段階3実装設計・記録** | VG 地形の共有インデックス描画、クラスタ粒度への接続、GPU 描画カウンタ接続の実装記録。 |
| `Docs/Plans/VirtualGeometryPackedTerrain.md` | 2026-10-26 | 79 | 2 | — | **段階3/6データ契約** | VG 地形頂点の 12 B 圧縮形式、継ぎ目・接地、live pool 接続仕様。 |
| `Docs/Plans/VirtualGeometryGeomorphContinuity.md` | 2026-10-25 | 103 | 3 | — | **検証・課題記録** | VG geomorph の交点と継ぎ目の連続性（3階層が集まる角の反例、オフライン参照実験と非定数高さ検証）。 |
| `Docs/Plans/VirtualGeometryGpuSelection.md` | 2026-10-26 | 140 | 2 | — | **GPU選択設計（一部未了）** | VG の GPU 選択（実 snapshot と選択 round、常駐表差分更新、アンカー相対位置精度）。全階層 controller と実場面受入は残課題。 |
| `Docs/Plans/VirtualGeometryGpuPriority.md` | 2026-10-26 | 71 | 1 | — | **実装済（誤差優先採用）** | GPU 選択 round における誤差優先採用仕様。 |
| `Docs/Plans/VirtualGeometryGpuHeightGeneration.md` | 2026-10-26 | 119 | 3 | — | **GPU高さ生成詳細** | VG の GPU 高さ生成、ストリーミング格子と GPU 係数の接続、有限値判定保証。 |
| `Docs/Plans/VirtualGeometryGpuGeometryProducer.md` | 2026-10-26 | 76 | 2 | — | **GPU差分供給設計** | 実 Layer から GPU 描画 geometry への差分供給仕様。 |
| `Docs/Plans/VirtualGeometryGpuDrawRecords.md` | 2026-10-26 | 70 | 3 | — | **GPU描画record接続** | GPU 選択から共有 index 描画 record および寿命追跡への接続仕様。 |
| `Docs/Plans/VirtualGeometryGpuSlotLifetime.md` | 2026-10-26 | 121 | 4 | — | **GPU slot寿命契約** | GPU 描画と slot 退避の寿命契約、pool 所有者・end-context dispatcher の仕様。 |
| `Docs/Plans/VirtualGeometryLodBudget.md` | 2026-10-25 | 32 | 1 | — | **予算閾値契約** | VG の予算に応じた閾値倍率と反応速度の設定契約。 |
| `Docs/Plans/VirtualGeometryNaniteTechniques.md` | 2026-10-27 | 103 | 3 | — | **技法対照・比較記録** | UE5 Nanite の技法と VG の対応（採用した技法、不採用技法、UE 5.8 との同条件計測比較）。 |
| `Docs/Plans/VirtualGeometryTerrainMigration.md` | 2026-10-21 | 125 | 3 | — | **R4移植記録（S1/S2完了）** | 地形（S1 平面・S2 球）を VG メッシュ経路へ移植した設計と実施結果。 |
| `Docs/Plans/VirtualGeometryRemainingWork.md` | 2026-10-21 | 55 | 2 | — | **時点進捗メモ（2026-10-20）** | 2026-10-20 時点の実装済み項目と未実装判断の記録。 |
| `Docs/Plans/VirtualGeometrySelectionRedesign.md` | 2026-10-27 | 68 | 1 | — | **設計メモ（未実装）** | VG の階層選択高速化の設計メモ（試作と再計測記録、未採用・未実装）。 |
| `Docs/Plans/VirtualGeometryMigrationOfflineHandoff.md` | 2026-10-26 | 104 | 0 | — | **作業引き継ぎ記録（履歴候補）** | 2026-10-26 オフライン作業の受け渡し記録。現在は履歴（Archive）相当。 |
| `Docs/Plans/VirtualGeometryNaniteMigration_CodexPrompt.md` | 2026-10-25 | 55 | 0 | — | **AI引き継ぎプロンプト（削除/履歴候補）** | 2026-10-25 時点の「未コミット作業ツリー」を前提とした Codex 向け一時引き継ぎプロンプト。`user_global` 第12項（「既に価値のない作業ログ」は通常 docs から削除または archive 分離）の対象候補。 |
| `Docs/Plans/VirtualShadowMaps.md` | 2026-11-12 | 105 | 0 | — | **実験実装・制限記録（未参照）** | 主光源の仮想シャドウマップ（VSM）初版設計と検証 Scene での確認結果。VG 地形の影未接続や動く枠でのページ陳腐化等の未解決点を記載。 |

#### (F) Radial 深度・Shader・BRG・Lighting・Logical・Core 基盤関連（17ファイル）

| ファイルパス | 最終更新 | 行数 | 他参照 | README掲載 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | :---: | --- | --- |
| `Docs/Plans/ForwardShaderTestOwnership.md` | 2026-10-04 | 86 | 2 | ○ | **正本（テスト責務）** | Forward Shader テストと Rendering Regression の責務分担（Keep / Transfer / Merge / Drop）と移管 Gate。 |
| `Docs/Plans/DotsRadialDevelopmentSwitch.md` | 2026-10-15 | 86 | 3 | ○ | **設計（未実装・ver0.2向け）** | 開発環境での DOTS の対数切替設計（0.1 では非対応・Fail Closed、ver0.2 の本体）。 |
| `Docs/Plans/OmniRenderCacheCoherencyArchitecture.md` | 2026-10-04 | 28 | 2 | ○ | **正本（キャッシュ所有権）** | 描画キャッシュと BRG の正本、version stamp、lease、resident slot と generation のライフサイクル契約。 |
| `Docs/Plans/RenderingRegressionMigration.md` | 2026-10-15 | 36 | 1 | ○ | **正本（旧Scene削除Gate）** | 描画統合回帰への移行表と旧専用 Scene（D02〜D04 等）の削除 Gate。 |
| `Docs/Plans/OmniUrp668ReleaseAcceptance.md` | 2026-11-12 | 626 | 2 | — | **リリース受入台帳（29サンプル）** | Omni URP 初回リリースの受入表（機能別現在地、29サンプルの母集団と実行履歴、リリース判断）。 |
| `Docs/Plans/OmniWindowMenuInventory.md` | 2026-11-11 | 87 | 0 | — | **実装済（Menu Inventory仕様）** | `Window > Omni Development > Menu Inventory` による開発ツール集約、Quick Start / SolarSystem の Scene View チュートリアル案内仕様。 |
| `Docs/Plans/VersionedConverterIsolation.md` | 2026-11-09 | 107 | 2 | — | **提案設計（一部実装・受入前）** | Unity / URP 版別変換器の独立化、コンパイル境界、安全停止、`Radial/<Unity版>/` 配置の設計。 |
| `Docs/Plans/ShaderConversionGuarantee.md` | 2026-11-04 | 161 | 2 | — | **実装済（変換保証仕様）** | 同梱カタログを廃止し変換方式と変換保証表へ移行した設計。正本仕様は `Docs/RadialGenerator.md` に統合済み。 |
| `Docs/Plans/RadialDepthUnification.md` | 2026-10-30 | 51 | 3 | — | **正本補助（深度Core統合）** | object 位置からの fragment 深度を Core の `OmniRadialResolveFragmentDepth` 等へ集約した設計。`OmniUniversalInvariants.md` から参照。 |
| `Docs/Plans/RadialDepthAudit.md` | 2026-10-30 | 98 | 1 | — | **正本補助（深度監査一覧）** | 全 Shader の深度書込みと互換 API の対象監査表。`OmniUniversalInvariants.md` から参照。 |
| `Docs/Plans/RadialPerspectiveRasterParity.md` | 2026-11-04 | 53 | 0 | — | **調査設計（後に交点方式へ発展）** | 自己中心透視投影で標準のラスタ位置を維持する調査案。その後の `refactoring-designs/20261113-1500-radial-face-plane-depth.md`（交点方式）の先駆文書。 |
| `Docs/Plans/RadialPhysicalShadowProjection.md` | 2026-11-05 | 73 | 2 | — | **候補検証記録（影の物理投影）** | 物理投影で影を生成し Radial のクリップと深度を維持する候補（SpeedTree 等の影分離）の検証記録。 |
| `Docs/Plans/RadialCoverageExpansion.md` | 2026-10-31 | 135 | 0 | — | **作業設計（描画経路拡張）** | 固定パッケージ `f953` 観察に基づく Radial 描画経路の追加対応設計。 |
| `Docs/Plans/GrassIndirectDrawConversion.md` | 2026-11-10 | 284 | 3 | — | **作業中設計（Grass間接描画）** | Grass 間接描画（Compute culling + Indirect Draw）を正規変換へ統合する設計と隔離検証記録。 |
| `Docs/Plans/TerrainTreeMaterialDiagnostics.md` | 2026-11-06 | 55 | 0 | — | **調査・設計記録（Terrain木診断）** | Terrain の木の Material 診断と C# 観察記録。 |
| `Docs/Plans/SceneBrgDirectDrawFallback.md` | 2026-11-06 | 77 | 1 | — | **設計・実験記録（BRG個別描画振分）** | Scene BRG で描けない対象を自動で Direct Draw（1つずつ描き）へ振り分ける設計と少数 variant 実験。 |
| `Docs/Plans/BrgMaterialFollow.md` | 2026-10-19 | 67 | 0 | — | **調査記録（BRG Material追従）** | Scene BRG が Material の変更に追従しない件のコード確認と Editor D3D12 実測記録。 |
| `Docs/Plans/PomSpike.md` | 2026-10-19 | 126 | 1 | — | **実測スパイク記録（POM）** | Radial 下での視差オクルージョンマッピング（POM）成立性と負荷の実測スパイク記録。 |
| `Docs/Plans/Logical192.md` | 2026-10-15 | 23 | 1 | — | **実装済（残: 速度計測）** | Logical の 192 bit（Q95.96）化の適用済み最適化と、残る Player フレーム時間計測手順。 |
| `Docs/Plans/OmniEntitiesGraphicsIntegration.md` | 2026-10-04 | 25 | 1 | — | **将来統合計画（ver0.2向け）** | Omni Entities Graphics 後続統合の位置づけと受入条件。 |

#### (G) 開発ハーネス・受入・バックグラウンド操作（BGO）関連（4ファイル）

| ファイルパス | 最終更新 | 行数 | 他参照 | README掲載 | 状態区分 | Argon による仕様要約・レビュー指摘事項 |
| --- | --- | ---: | ---: | :---: | --- | --- |
| `Docs/Plans/AcceptanceIterationReduction.md` | 2026-11-07 | 48 | 0 | — | **進行中設計（受入高速化）** | 受入開始から判定完了までの経過時間を短縮するキャッシュ付き複製・差分再利用の実装設計と Outline サンプルパイロット結果。 |
| `Docs/Plans/BackgroundOpsIsolatedRenderAdapter.md` | 2026-11-07 | 224 | 0 | — | **候補設計・検証記録（BGO）** | BackgroundOps（BGO）の隔離描画アダプター候補設計と予約修正・実 Unity 確認記録。 |
| `Docs/Plans/CodexBackgroundOperations.md` | 2026-10-26 | 225 | 0 | — | **基盤計画（BGO排他制御）** | Codex 汎用バックグラウンド操作・プロセス間排他制御の計画案（マシン共通ルール `G:\AI\Skills\instructions\CodexBackgroundOperations.md` の元計画）。 |
| `Docs/Plans/CodexBackgroundOperationsMailboxEnrollment.md` | 2026-10-26 | 48 | 0 | — | **基盤追加設計（Mailbox）** | 独立チャット用 mailbox 登録の追加設計・承認案。 |

---

## 4. ワークツリー残骸（`.claude/worktrees/`）および未追跡ディレクトリの観測事実

1. **`.claude/worktrees/dazzling-shirley-975c39/`（191個の `.md` ファイル）**:
   - リポジトリ内の `.claude/worktrees/dazzling-shirley-975c39/` に、2026-11-10〜12 頃までの古い作業ツリー複製が残存している。
   - ここには本体から 2026-11-12 に解体・削除された `ExternalData/PlanetSurface/IMPLEMENTATION.md` を含む 191 個の `.md` ファイルが存在する。
   - **レビュー・検索時の注意**: リポジトリルートから単純に `*.md` を再帰検索すると、この worktree 内の古い `.md` がヒットして現行仕様と混同されるリスクがあるため、検索対象から `.claude/` を除外するか、不要な worktree であれば整理を検討すること。
2. **ルート直下の空/一時ディレクトリ群**:
   - ルート直下に `$dest`, `${dest}`, `nocomp`, `off` といった作業コマンドの展開ミスまたは一時出力とみられるディレクトリが存在している（`.md` ファイルは含まないが、環境整理時の確認対象）。

---

## 5. 他 AI レビューに向けた Gemini 4 Argon の重要監査指摘（優先確認リスト）

後続のレビューを担当する AI エージェントは、以下の **7つの具体的課題（Fact に基づく不整合・破損・未接続・肥大化）** を優先して監査・判断すること。

### 指摘1: 【文書破損】`Packaging/README.md` の途中切れ・見出し結合（即時修正推奨）
- **事実**: `Packaging/README.md` の 65 行目が `- demo: Omni.Demo-<ver>.zip を展開したプロジェクトを開き、デモの S## リリースの手順` となっており、文の途中で切れたまま `## リリースの手順` 見出しと結合している。さらに 81 行目に ` Release ができる（不要なら Releases から削除する）。` という切り서き残骸が浮いている。
- **推奨対応**: `git log -p Packaging/README.md` で元の文面（「デモの Scene が開けること、コンパイルエラーが無いことを確かめる」等）を照合し、見出しの改行と欠落文を復元する。

### 指摘2: 【仕様記述の衝突】デモ配布形式に関する3系統の説明（✅ 2026-11-14 ユーザー回答により方針確定）
- **事実**:
  - `Docs/Architecture.md`（行16・47）および `OmniDistributionPackageBuilder.cs`（行19〜22）では、Core 本体は UPM（`com.omni.rendering`）、Demos は UPM のサイズ上限を超えるため「別の `.unitypackage`（`Assets/Samples/Omni/<version>/Demos` へ取り込む）で配る」と記述されている。
  - 一方、`README.md`（行13・32）、`Packaging/README.md`（行11・16）、`Assets/Omni/Core/Documentation/README.md`（行11・60）、`Docs/OmniUniversalInvariants.md`（行86）では、Quick Start サンプルは UPM の `Samples` タブ、大規模デモは **Unity プロジェクト `Omni.Demo-<version>.zip` として配布する**と記述されている。
  - さらに `Packaging/packages.json`（`demoSample`）と `Distribution/README.md` では、大規模デモも UPM パッケージ `com.omni.rendering.demo-samples`（`Omni.DemoSamples-<version>.tgz`、約486 MB）として試行されていた。
- **【確定仕様（2026-11-14 ユーザー決定 / Argon 記録）】**:
  1. **Omni 本体（Core）**: UPM パッケージ（`.tgz` / `com.omni.rendering`）。
  2. **小さいサンプル（Quick Start 等）**: Package Manager の `Samples` タブ（UPM の Sample 機能）からダウンロード・インポートする形式。
  3. **容量の大きいデモ群（EarthToMoon, SolarSystem, CosmicScale 等）**: UPM はサイズ上限が小さいため、大きなデモは UPM ではなく **`.unitypackage` 形式**（`Architecture.md` および `OmniDistributionPackageBuilder.cs` の設計通り、`Assets/Samples/Omni/<version>/Demos` へ取り込む形式）を正本仕様とする。
  - これにより、`README.md` / `Packaging/README.md` / `Core/Documentation/README.md` / `OmniUniversalInvariants.md` にある「Unity プロジェクト `Omni.Demo-<version>.zip` で配る」や巨大 `.tgz` デモの記述は、上記の **「Core + 軽量 Sample は UPM（Samplesタブ）、大型デモは `.unitypackage`」** へ統一する対象となる。

### 指摘3: 【廃止済み資産の残存】`AGENTS.md` 等に残る旧 `Galaxy` への言及（✅ 2026-11-14 ユーザー回答により方針確定）
- **事実**: 旧 `Galaxy` デモ（`Legacy/Galaxy`、中間シーン `S06〜S10A`）および `run-galaxy-tests` は **2026-10-13（コミット `8a787028`）で削除済み** だが、`AGENTS.md` のデバッグ契約（行38・66・76・77・78・82・83）に `Galaxy StillCapture`、`Invoke-OmniGalaxyFull.ps1`、`TestResults/GalaxyFull/<RunId>/galaxy-full.json` 等の記述が残っている。また `OmniOpenEditorAutomation.cs` や `Tools/Invoke-OmniOpenEditorCommand.ps1` にも `open-galaxy-scene` 等の死んだコマンドが残存している（なお `run-galaxy-interaction-regression-tests` は名前だけ残っている現役の Scene View 操作テスト）。
- **【確定仕様（2026-11-14 ユーザー決定 / Argon 記録）】**:
  - **`AGENTS.md` やドキュメント・自動化コードから、削除済みの旧 `Galaxy` への言及や死んだコマンド（`open-galaxy-scene`, `open-galaxy-stage-*`, `Invoke-OmniGalaxyFull.ps1` 等）をすべて削除・整理する。**
  - 現役の Scene View 操作回帰テスト（現 `run-galaxy-interaction-regression-tests`）は、実態に合う説明・名称へ整える。

### 指摘4: 【正本索引の未更新】`Docs/README.md` から漏れている最新正本・重要設計書
- **事実**: `Docs/README.md` の「読む順序」表に、以下の重要文書が登録されていない：
  1. `Docs/Plans/CosmicEventsDesign.md`（公開デモ CosmicScale の3つ目の Scene の設計書）
  2. `Docs/Plans/MoonDesign.md`（Moon デモ・月面ストリーミングの設計書）
  3. `Docs/Plans/StreamingRuntime.md`（`Omni.Streaming` と `.otp` 形式の正本仕様）
  4. `Docs/Plans/VirtualGeometryArchitecture.md`（VG・VO・Streaming の全体整理設計書）
  5. `Docs/VirtualGeometryUsage.md`（VG と VO の使い方・引き継ぎ正本）
  6. `Docs/refactoring-designs/` の 2026-11-10〜14 の重要仕様群：
     - `20261110-2207-logical-timeline.md`（Logical Timeline）
     - `20261112-1700-planet-surface-color-shared.md` ＆ `20261112-1830-shared-lunar-craters.md`（VG 月面色・クレーター共通部品）
     - `20261113-1500-radial-face-plane-depth.md` ＆ `20261113-2000-face-plane-mesh-space-precision.md`（交点方式と物体座標精度）
     - `20261113-1642-logical-far-lights.md`（遠方点光源・スポットライト `RadialLightPresentation`）
     - `20261114-0100-omni-basics-comparison-scenes.md`（基礎比較 Scene B01〜B05、照明 L01〜L03）
     - `20261114-0400-cpu-near-patch-long-triangles.md`（近傍切り出し `OmniNearPatch`・double-double クリップ・Geometry Shader 撤去）
     - `20261114-1400-verification-reference-column.md`（CPU double 光線追跡による「正解の見本」列）
  7. `Docs/URPUpgrade/RadialLitLightingContract.md` ＆ `UrpVersionNotes.md`

### 指摘5: 【用語・状態の同期漏れ】2026-11-13〜14 の最新変更と既存文書の差分（✅ 2026-11-14 ユーザー回答により方針確定）
- **事実**:
  1. **深度方式の呼称統一**: 2026-11-14（コミット `2c8510080`, `25209f59a`）で利用者が決定した **「交点方式」「奥行き対数補間」「奥行き線形補間」「近傍切り出し」** に対し、`Docs/RadialGenerator.md` 行207にはまだ「長い三角形の奥行き（新方式、面と視線の交点）」「今の方式」という相対呼称が残っている。
  2. **`Docs/CurrentWork.md` 冒頭の記述**: 行5〜11の `RADIAL-LONG-TRIANGLE-DEPTH-001`（2026-11-13、未修正）は「試作（採用していない）」のままになっているが、実際には 2026-11-13〜14 に交点方式（`HlslRadialFacePlaneRewrite`）および近傍切り出し（`OmniNearPatch`）が製品コードへ実装済みである。
  3. **`Assets/Omni/Core/Documentation/KnownBehaviours.md`**: 利用者向け既知の挙動の「1. Forward のとき、点光源・スポットライトとその影が当たらない」「4. とても大きな 1 枚の面が、近くの物体を覆う」について、2026-11-13〜14 の遠方ライト対応・交点方式・近傍切り出し（`OmniNearPatch`）の反映が必要。
- **【確定仕様（2026-11-14 ユーザー決定 / Argon 記録）】**:
  - **長い三角形の描画は、0.1 では Direct3D 12・Vulkan（交点方式＋近傍切り出し `OmniNearPatch`）での解決をもって完了とする。**
  - **WebGPU・Metal（奥行き対数補間）における長大三角形の近傍ラスタ崩れ（元の長い三角形が空全体を塗る現象）は、0.1 では `Assets/Omni/Core/Documentation/KnownBehaviours.md`（既知の挙動）に記載する制限事項とする。**

### 指摘6: 【肥大化と履歴混在】`Docs/CurrentWork.md`・`Docs/UserBugHunt.md`・`Docs/Plans/` の整理方針（✅ 2026-11-14 ユーザー回答により方針確定）
- **事実**:
  - `Docs/CurrentWork.md` は「現在の開発判断や検証に影響する未解決事項だけを置きます」と宣言しているが、解決済みの過去項目が大量に残っており 1,092 行（275 KB）に達している。
  - `Docs/UserBugHunt.md`（1,454 行、391 KB）や `Docs/Plans/VirtualGeometryNaniteMigration_CodexPrompt.md`、`Docs/Plans/VirtualGeometryMigrationOfflineHandoff.md` は過去のセッションの作業ログ・引き継ぎプロンプトである。
  - `Docs/Plans/` 内の SolarSystem 系（20件）や VG 系（22件）の細分化された短文計画書（11〜50行程度の断片メモ）も多数が実装完了済みである。
- **【確定仕様（2026-11-14 ユーザー決定 / Argon 記録）】**:
  - **有効な仕様・不変条件・再発防止知見を対応する正本（`OmniUniversalInvariants.md`, `Architecture.md`, `RadialGenerator.md`, 各デモ `*Design.md`, `VirtualGeometryArchitecture.md` 等）へ引き継いだ上で、解決済みの作業ログ・旧引き継ぎプロンプト・完了済み一時計画書は作業ツリーから削除する（Git 履歴で復元可能とし、`Docs/` には現在有効な仕様と未解決事項だけを残す）。**
  - **`Docs/refactoring-designs/`（12件）、`Docs/SpatialRefactor/`（25件）、`Docs/VerificationArtifacts/`（24件）もすべて同じ原則を適用し、現行仕様・不変条件・未解決事項を正本へ統合した上で、役割を終えた日時付き設計メモ・過去 Phase 履歴・過去 Run 証跡は作業ツリーから削除する。**

### 指摘7: 【現在の Working Tree の未コミット変更との整合】
- **事実**: 棚卸し時点（2026-11-14 16:00 JST、HEAD `947800fea`）で、以下の `.md` ファイルに未コミットの変更が存在する：
  - `Docs/Plans/CosmicScaleDesign.md`: `Timeline/CosmicScaleAutoplay.playable`（44クリップ、338.4秒）と `build-autoplay-timeline` の説明追加。
  - `Docs/Plans/SolarSystemDesign.md`: 軽微な記述更新。
  - `Docs/RadialGenerator.md`: Radial 無効 Camera 時の `OmniRadialInvariantObjectClip`（`precise`）の段落移動。
- **注意**: 他 AI がレビューや編集を行う際は、`AI_RULES.md` の「既存ファイルとユーザーの変更を保護すること」に従い、これら working tree の変更を上書き・破棄しないこと。

---

## 6. ユーザー確認済みの仕様確定事項（2026-11-14 対話記録）

後続の他 AI レビューおよび文書統合・整理作業では、以下のユーザー決定事項を確定仕様として扱うこと。

1. **配布形態（質問1・2）**:
   - **Omni 本体（Core）**: UPM パッケージ（`.tgz` / `com.omni.rendering`）。
   - **軽量サンプル（Quick Start 等）**: Package Manager の `Samples` タブ（UPM の Sample 機能）からダウンロード・インポートする形式。
   - **容量の大きいデモ群（EarthToMoon, SolarSystem, CosmicScale）**: UPM のサイズ上限を超えるため、**`.unitypackage` 形式**（`Assets/Samples/Omni/<version>/Demos` へ取り込む）を正本とする。
2. **旧 `Galaxy` 残骸の整理（質問3）**:
   - `AGENTS.md`・ドキュメント・自動化コードから、削除済みの旧 `Galaxy` への言及や死んだコマンド（`open-galaxy-scene`, `open-galaxy-stage-*`, `Invoke-OmniGalaxyFull.ps1` 等）をすべて削除・整理する。
   - 現役の Scene View 操作回帰テスト（現 `run-galaxy-interaction-regression-tests`）は、実態に合う説明・名称へ整える。
3. **履歴・完了済み文書の統廃合（質問4・5）**:
   - `Docs/` 直下（`CurrentWork.md`, `UserBugHunt.md`）、`Docs/Plans/`、`Docs/refactoring-designs/`（12件）、`Docs/SpatialRefactor/`（25件）、`Docs/VerificationArtifacts/`（24件）すべてに対し、**有効な仕様・不変条件・再発防止知見・未解決事項を正本へ統合した上で、役割を終えた過去ログ・一時設計メモ・引き継ぎプロンプト・過去 Phase 履歴・過去 Run 証跡は作業ツリーから削除する**（復元は Git 履歴に委ねる）。
4. **長い三角形の描画完了範囲（質問6）**:
   - 0.1 では **Direct3D 12・Vulkan（交点方式＋近傍切り出し `OmniNearPatch`）での解決をもって完了**とする。
   - WebGPU・Metal（奥行き対数補間）で残る「元の長い三角形が空全体を塗るラスタ崩れ」は、0.1 では `KnownBehaviours.md`（既知の挙動）に記載する制限事項とする。
5. **Logical Timeline の実装範囲（質問7）**:
   - [20261110-2207-logical-timeline.md](Docs/refactoring-designs/20261110-2207-logical-timeline.md) の**段7まで（Moon・EarthToMoon への拡張、段6.5 の `LogicalAnimationTrack` によるキーフレーム・カーブ編集・録画、段7の文書更新）すべてを必須の実装対象**とする。
6. **0.1 の公開デモ範囲（質問8）**:
   - 0.1 の公開対象デモは **`EarthToMoon`・`SolarSystem`・`CosmicScale`（3シーン）の3デモのみ**とし、`Asteria`（10ファイル）と `Moon` 単体デモは開発中・非公開枠（0.2 以降または別枠）として位置づける（ただし `Moon` の共有基盤部品を `EarthToMoon` 等が使う構成は維持）。
7. **仮想シャドウマップ（VSM）（質問9）**:
   - [VirtualShadowMaps.md](Docs/Plans/VirtualShadowMaps.md) は **0.1 の正式機能として完成させる**（VG 地形がページへ影を落とす接続、動く天体枠への格子固定、負荷計測・Windows Player 受入を含め、未了事項を `CurrentWork.md` の残課題として引き継ぐ）。
8. **Virtual Geometry（VG）（質問10）**:
   - VG は Experimental 扱いではなく **0.1 の正式機能として完成させる**（GPU 選択の全面移行・全階層 controller 接続、汎用メッシュのスカート撤去と水密接続を含む）。これに伴い `Architecture.md` 等の「Experimental（非保証）」記述も 0.1 正式機能に合わせて見直す対象とする。
9. **Unity / URP 版別変換器の独立化（質問11）**:
   - 0.1 は **Unity 6000.6（URP 17.6）単一版対応で確定**とし、[VersionedConverterIsolation.md](Docs/Plans/VersionedConverterIsolation.md)（版別変換器の独立化）は **0.2 以降**（将来の Unity / URP アップグレード対応時）に回す。
10. **Quick Start サンプルの正本（質問12）**:
   - **コミット済みの Quick Start 資産（Scene View 案内入り README や設定済みマテリアル）を正**とし、「初期状態に戻す」ビルダー側をコミット済みの内容に合わせて更新する（[OmniWindowMenuInventory.md](Docs/Plans/OmniWindowMenuInventory.md) 行74の未決解消）。
11. **Grass 間接描画対応（質問13）**:
   - [GrassIndirectDrawConversion.md](Docs/Plans/GrassIndirectDrawConversion.md) の残工程（通常の `OmniManagerWindow` への接続、複数 root 同時適用制限の解消または合意、認定環境台帳の整備、実 Unity での import / domain reload / 描画 / Player 受入）を **0.1 の完了対象に含める**。
12. **ワークツリー残骸・ルート直下の生成残骸ディレクトリ整理（質問14）**:
   - `.claude/worktrees/dazzling-shirley-975c39/`（古い重複 `.md` 191件を含む）およびルート直下の意図しないディレクトリ（`$dest`、`${dest}`、`nocomp`、`off`）は、いずれも **クリーンアップ（削除）対象** とし、安全確認の上で整理する。
13. **DOTS の 0.1 境界および開発ハーネス文書の維持（質問15）**:
   - **DOTS / Entities Graphics** は [OmniUniversalInvariants.md](Docs/OmniUniversalInvariants.md) および [DotsRadialDevelopmentSwitch.md](Docs/Plans/DotsRadialDevelopmentSwitch.md) の現行方針どおり **0.1 製品では Fail Closed（0.2 以降対応、開発環境のみ試験切替）** で確定する。
   - [AcceptanceIterationReduction.md](Docs/Plans/AcceptanceIterationReduction.md) や [BackgroundOpsIsolatedRenderAdapter.md](Docs/Plans/BackgroundOpsIsolatedRenderAdapter.md) 等の開発・受入自動化基盤文書は、製品仕様とは分離された **内部開発ハーネス文書として維持** する。

---

> **記録状態**: 質問1〜15の仕様確認はすべて完了し、本ファイルに保存済み。次は他 AI による仕様レビュー、または確定方針に基づくドキュメント統廃合・コード／残骸整理へ進む段階。
