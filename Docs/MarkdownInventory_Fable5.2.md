# Omni 仕様の棚卸し（Claude Fable 5.2 による独立調査）

> - **作成**: Claude Fable 5.2（`claude-fable-5-2`）
> - **調査日**: 2026-11-14（17 時台 JST に開始）
> - **対象**: `G:\Unity\6.6\Omni`、ブランチ `0.1.0`、HEAD `947800fea`（未コミットの変更がある作業ツリーをそのまま読んだ）
> - **位置づけ**: `Docs/MarkdownInventory_Argon.md`（Gemini 4 Argon 作成）を**正解として扱わず**、同じ対象を独立に調べ直した記録。後で他の AI がレビューする前提で書く。
> - **この文書は途中保存を重ねて書いている**。下の「進み具合」に、どこまで終わったかを毎回書き足す。

## 0. 読み方と調べ方

### 0.1 この文書で使う区別

| 印 | 意味 |
| --- | --- |
| **確認済** | 文書の記述を、コード・設定ファイル・Git の記録で直接確かめた |
| **文書のみ** | 文書には書いてあるが、コードとの突き合わせはしていない |
| **食い違い** | 文書どうし、または文書とコードが合っていない（両方の場所を示す） |
| **未確認** | 調べていない、または調べる手段がなかった |

推測は「推測」と明記する。Argon の文書に書かれた「利用者が決めた」という記録は、調査の時点では裏づけを取れなかったので、本文では「Argon の記録」として扱っている。**その後、利用者本人が 13 項目すべて自分の決定だと答えた（2026-11-14、5.3 節）。** 本文の「裏づけを取れない」という書き方は調査時点のもので、決定そのものは確定として読むこと。

### 0.2 調べ方

1. `.md` の一覧は `git ls-files` で取り直した（Argon の件数は使っていない）。
2. 行数・最終コミット日・未コミット変更の有無・他文書からのリンク数は、スクリプトで機械的に数えた。
3. 仕様の中身は、文書を読んだうえで、対応するコード（`Assets/Omni/**`）・設定（`ProjectSettings/`、`Packages/manifest.json`、`Packaging/`）と突き合わせた。
4. テストや Unity Editor は動かしていない（読むだけの調査）。したがって「動作が正しいか」は判定していない。

### 0.3 進み具合（途中保存の記録）

| 順 | 終わったこと |
| --- | --- |
| 1 | 骨組みを保存。`.md` の数え直し（Git 追跡 201 件）まで完了 |
| 2 | 第 1 章（件数、作業ツリーの複製、用途不明フォルダ）を保存。全 `.md` のリンク切れ・識別子の実在確認を機械的に実施 |
| 3 | 第 2 章の前半（版、数値、写像、奥行き、対応環境、配布、生成物）を保存 |
| 4 | 第 2 章の後半（VG、影、Timeline、デモの範囲、検証 Scene）と第 3 章（食い違い）を保存 |
| 5 | 第 2 章に 2.16 節（製品 README と「既知の挙動」）を追加 |
| 6 | 第 4 章（201 件の台帳）、第 5 章（Argon との相違）、第 6 章（判断が要ること・未確認）を保存。**全章を一通り書き終えた**（2026-11-14 17:19 開始、17:37 JST 時点）。残りは 6.2 節に挙げた未確認の範囲 |
| 7 | 利用者に確認し、Argon の 13 項目がすべて利用者本人の決定だと分かった。0.1 節、2.7 節、A-13、5.3 節、6.1 節を書き直した |
| 8 | 利用者の回答（2026-11-14: Q-01 `.zip` の道具は不要、Q-06 Direct3D 12 だけ、Q-07 残す、Q-08 本線へ取り込む）を 6.1 節へ反映。枝 `vg-arch-stage1` を本線へ取り込み、結果を 6.1 節・1.2 節・2.11 節・U-04 に書いた |
| 9 | 利用者の 2 回目の回答（2026-11-14: Q-02 6.8f1 にする、Q-04 0.1 の前に Core へ、Q-05 Moon は外さず星と地平線を見せる、Q-06 Vulkan は動くなら対応）を 6.1 節へ反映。Q-01 の `demo-samples` の説明を足した |

---

## 1. ファイル数の数え直し

### 1.1 件数（確認済）

`git ls-files '*.md'` の結果は **201 件**。これに Git が無視している 1 件を足すと、Argon の言う「202 件」と合う。

| 場所 | 件数 | 行数の合計 | 備考 |
| --- | ---: | ---: | --- |
| ルート直下 | 5 | 310 | `AGENTS.md`、`AI_SYNTAX_RULES.md`、`CHANGELOG.md`、`LICENSE.md`、`README.md` |
| `Assets/Omni/Core/` | 11 | 1,395 | 製品に同梱する文書 10 件＋検証 Scene の案内 1 件 |
| `Assets/Omni/Development/` | 5 | 393 | 開発専用 |
| `Assets/Omni/Experimental/` | 3 | 223 | DotsRadial 2 件、VirtualGeometry 1 件 |
| `Distribution/` | 1 | 37 | |
| `Packaging/` | 2 | 120 | |
| `ExternalData/` | 2 | 96 | |
| `Tools/` | 1 | 69 | `Tools/SampleProjectAcceptance/README.md` だけが追跡対象 |
| `Docs/` 直下 | 20 | 5,026 | |
| `Docs/Plans/` | 88 | 12,117 | |
| `Docs/refactoring-designs/` | 12 | 2,120 | |
| `Docs/SpatialRefactor/` | 25 | 1,747 | うち `History/` が 19 件 |
| `Docs/URPUpgrade/` | 2 | 228 | |
| `Docs/VerificationArtifacts/` | 24 | 673 | |
| **Git 追跡の合計** | **201** | **24,554** | |

Git が追跡していないもの:

| ファイル | 状態 |
| --- | --- |
| `Tools/NativeDrawAdapters/Grass/README.md` | `.gitignore` の `/Tools/*` で無視されている。ディスクにはある（Argon の 202 件目） |
| `Docs/MarkdownInventory_Argon.md` | 未追跡（Argon の成果物） |
| `Docs/MarkdownInventory_Fable5.2.md` | 未追跡（この文書） |

未コミットの変更がある `.md` は 3 件（`Docs/Plans/CosmicScaleDesign.md`、`Docs/Plans/SolarSystemDesign.md`、`Docs/RadialGenerator.md`）。この調査では変更後の内容を読んでいる。

### 1.2 `.claude/worktrees/dazzling-shirley-975c39/`（確認済。Argon の説明と違う）

Argon は「古い作業ツリーの複製の残骸」と書いているが、実際は **Git に登録された正式な作業ツリー**である。

| 項目 | 事実 |
| --- | --- |
| 種類 | `git worktree list` に載っている作業ツリー。枝は `claude/dazzling-shirley-975c39`、先頭は `5d86c156d`（2026-11-11） |
| `.md` の数 | 191 件（`git -C … ls-files '*.md'`） |
| 未コミットの変更 | 0 件 |
| 本線 `0.1.0` との関係 | 枝の先頭は本線の祖先では**ない**。枝だけにあるコミットが 2 件（`ac8923bcc`、`5d86c156d`）。本線はそこから 103 コミット進んでいる |
| 2 件の中身が本線にあるか | ある。本線の `ca027037d`（2026-11-13、件名に「枝 claude/dazzling-shirley-975c39 の取り込み」）で取り込まれている。2 件が触った 14 ファイルのうち 11 件は本線と同一、残り 3 件（`OmniOpenEditorAutomation.cs`、`Docs/RadialGenerator.md`、`Docs/Verification.md`）は本線側でその後も更新が進んだもの |
| 追跡の扱い | `.gitignore` の `/.claude/` で本線からは無視されている |

したがって、片づけるなら単にフォルダを消すのではなく `git worktree remove` を使う。中身は本線に入っているので失われる作業は見つからなかったが、枝そのものを消すかどうかは利用者の判断。

同じリポジトリには、ほかに 2 つの作業ツリーが外に登録されている（`G:/Unity/6.6/OmniRadialProbe`＝切り離された `e83ba77ac`、`G:/Unity/6.6/OmniVgArch`＝枝 `vg-arch-stage1`）。Argon はこれに触れていない。中身は調べていない（**未確認**）。（**その後、2026-11-14 に本線へ取り込んだ**。6.1 節の「Q-08 の結果」）

### 1.3 ルート直下の用途不明フォルダ（確認済）

| フォルダ | 中身 | Git |
| --- | --- | --- |
| `$dest`、`${dest}` | 空（ファイル 0 件、2026-10-27 作成） | 追跡なし |
| `nocomp`、`off` | それぞれ `Logs/upm.log` が 1 件だけ（2026-10-21 作成） | 追跡なし |

4 つとも Git の追跡対象ではない。名前から、コマンドの変数が展開されなかった結果か、引数の取り違えでできたものと**推測**する（作った操作の記録は見つけていない）。

## 2. 仕様の棚卸し（コードと突き合わせた結果）

各項目は「文書がどう言っているか」「コードや設定でどう確かめたか」「判定」の順に書く。文書の正本は主に `Docs/OmniUniversalInvariants.md`（以下「普遍条件」）と `Docs/Architecture.md`（以下「全体設計」）。

### 2.1 前提環境の版（食い違い。Argon は見落としている）

| 項目 | 文書の記述 | 実際の設定 | 判定 |
| --- | --- | --- | --- |
| Unity Editor | `6000.6.6f1`（`AGENTS.md` 46 行、`Docs/README.md` 3 行、`Assets/Omni/Core/Documentation/README.md`、Argon の文書の冒頭） | `ProjectSettings/ProjectVersion.txt` は **`6000.6.8f1`**（2026-11-10 のコミット `efcc31ffe`「現在の作業状態を保存」で 6.6 から変更） | **食い違い** |
| URP | `17.6.0` | `Packages/manifest.json` と `packages-lock.json` とも `17.6.0` | 確認済 |
| Input System | `1.20.0`（`AGENTS.md`、`Docs/README.md`、製品 README） | `manifest.json` と `packages-lock.json` とも **`1.20.1`** | **食い違い** |
| 変換保証表が前提にする Unity | — | `OmniConversionGuaranteeUpdater.TargetUnityVersion = "6000.6.6f1"`、保証表 `OmniConversionGuarantees.json` の各行も `"unity": "6000.6.6f1"` | Editor は 6.8、保証表は 6.6 のまま。**食い違い**（保証の判定にどう効くかは未確認） |
| UPM パッケージが名乗る最低版 | `Packaging/README.md`「`minimumUnity` だけで決まる」 | `Packaging/packages.json` の `minimumUnity` は `6000.6.0f1` | 確認済 |

補足: 6.8 での作業記録は文書側にもある（`Distribution/README.md`「Unity 6000.6.8f1／URP 17.6.0 で…取り込みました」、`Docs/Plans/OmniUrp668ReleaseAcceptance.md` など 9 文書）。つまり「入口の文書だけが 6.6 のまま」という状態。

### 2.2 Logical の数値（確認済）

| 項目 | 文書の記述（普遍条件 9 行） | コード | 判定 |
| --- | --- | --- | --- |
| 位置・長さ `Scalar` | Q95.96、192 bit、3 limb | `Precision.cs`: `TotalBits = 192`、`FractionalBits = 96`、`LimbCount = 3` | 確認済 |
| 範囲と細かさ | ±3.96×10²⁸ m、2⁻⁹⁶ m ≈ 1.26×10⁻²⁹ m | 2⁹⁵ ≈ 3.96×10²⁸、2⁻⁹⁶ ≈ 1.26×10⁻²⁹（計算で一致） | 確認済 |
| 回転 `RotationScalar` | Q1.126、128 bit、2 limb | `IntRaw128.cs`: `TotalBits = 128`、`LimbCount = 2`。小数部は `Precision.RotationFractionalBits` | 桁数は確認済（126 という値そのものは未確認） |
| `RotationScalar.TryToDouble` | Argon が「2026-11-14 に追加」と記載 | `RotationScalar.cs` 328 行に実在 | 実在は確認済。追加日は未確認 |
| 安全域 | Argon が「既定 10,000 m」と記載 | `PhysicalSafety.DefaultLimit = 10000.0f`。コメントに「利用者が変える設定欄はありません（setter はテストが使います）」 | 確認済 |
| 安全域の動作の切替 | Argon が「描画経路は Auto 固定」と記載 | `PhysicalSafetyMode { Auto, ForceProxy }`。コメントに「設定 UI には出さず、既定は Auto（ForceProxy はテストが使います）」 | おおむね確認済（「固定」ではなく「既定で、UI に出さない」） |
| 旧 Q95.32 の読み込み | 「2 limb（旧 Q95.32）は同じ数値として読む」 | 未確認 | 文書のみ |

### 2.3 対数の写像（確認済）

| 項目 | 文書の記述（全体設計 76〜81 行） | コード | 判定 |
| --- | --- | --- | --- |
| 曲線 | Smooth Log ひとつだけ。`F(d) = S·log2(1 + d·M/S)`、S = 1 固定 | `RadialSettingsTests.ProductHasNoCurveSelection`（225 行）が実在 | 再発防止のテストの実在を確認。式そのものは未確認 |
| 廃止した設定 | `ThresholdLinearLog`・`RadialMode`・`octaveStep`・`linearRadius`・`autoRadialScale` | Core の C# を検索し、設定としての実体は見つからない。`RadialMode` という文字列は残るが、別の意味（「いま対数表示か」を調べる関数 `RegisterRadialModeProbe`、シェーダー変数 `_RadialGlobal_Mode`） | 確認済 |
| 調整できるもの | View Scale M だけ（`RadialCamera.SetViewScale`） | 識別子の実在を確認 | 確認済（実在のみ） |

### 2.4 奥行きの作り方（確認済。Direct3D 11 に未整理の点あり）

呼び名は利用者が決めたもの（交点方式／奥行き対数補間／奥行き線形補間／近傍切り出し）をそのまま使う。

| 方式 | コードで確かめたこと |
| --- | --- |
| 交点方式 | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl`、変換器 `HlslRadialFacePlaneRewrite`（`#pragma use_dxc` と `#pragma require barycentrics` を付ける）、選択用 `RadialGpuPickerFacePlane.shader`、検証 Scene `D06_FacePlanePrecisionLimit.unity` が実在。使える環境の判定 `OmniFacePlaneCapability` は **Direct3D 12 と Vulkan だけ** |
| 交点方式を外すビルド処理 | `OmniFacePlaneShaderStripper`。コメントによると、WebGPU の Player で交点方式が選ばれて画面が真っ黒になった（2026-11-14、D07）ため、対応外の環境向けには variant を残さない |
| 奥行き対数補間 | 交点方式が使えない環境で Unity が次の SubShader として選ぶ（`OmniFacePlaneCapability` のコメント） |
| 近傍切り出し | `OmniNearPatch`（`m_Reach = 100000f`、つまり 100 km）、`OmniNearPatchSystem`（double-double、約 106 bit）、検証 Scene `D07_NearPatchSelection.unity` が実在 |
| Geometry Shader で覆う案 | 文書は「2026-11-14 に撤去」。コードにも `OMNI_FACE_PLANE_COVER_GEOMETRY`・`OmniFacePlaneNeedsCover` は残っていない |

**未整理の点（この調査で見つけた。推測を含む）**: 交点方式を「使える」と判定する側（`OmniFacePlaneCapability`）は Direct3D 12 と Vulkan だけだが、ビルドで variant を「残す」側（`OmniFacePlaneShaderStripper.SupportsFacePlane`）は `ShaderCompilerPlatform.D3D`、つまり **Direct3D 11 と 12 の両方**を残す（コメントにも「Direct3D 11/12・Vulkan」とある）。Direct3D 11 の Player でどちらの SubShader が選ばれるかは、文書にもコードのコメントにも書かれていない。WebGPU では「付けた条件が効かず交点方式が選ばれて真っ黒」だった前例があるので、同じことが Direct3D 11 で起きないかは**未検証**（全体設計の表でも Direct3D 11 は「未検証」）。

### 2.5 対応する描画方式とビルド対象（確認済）

| 項目 | 文書の記述 | コード | 判定 |
| --- | --- | --- | --- |
| URP の Renderer | Forward と Forward+ だけ。Deferred／Deferred+／独自／2D は Player ビルドを止める | `OmniForwardRenderingPathValidator`（`TryValidateBuildTargetRenderers`、`DescribeDevelopmentRenderers`）と同名のテストが実在 | 実在を確認。止まることの動作確認はしていない |
| Web | WebGPU だけのときに限り可 | `OmniBuildTargetCapabilityValidator` 38〜40 行: `BuildTarget.WebGL` で、既定の Graphics API を使うか WebGPU 以外を含むと不合格 | 確認済 |
| OpenGL ES 3.0 | 不可 | 同 51 行 | 確認済 |
| macOS の OpenGL | 不可 | 同 60 行 | 確認済 |
| Android／iOS／tvOS／visionOS | 不可 | 同 73〜76 行 | 確認済 |
| Windows（Direct3D 12） | 対応（受入済み） | 受入の記録は読んでいない | 文書のみ |
| DOTS／Entities Graphics | 0.1 では対象外、検出したら止める | `com.unity.entities` 6.6.0 と `com.unity.entities.graphics` 6.6.0 は `manifest.json` に入っている（開発用）。止める処理の動作は未確認 | 文書のみ |

### 2.6 遠くの光（実在のみ確認）

普遍条件 68 行（LIGHT-FAR-001）が挙げる `RadialLightPresentation`、`RadialCameraPhysicalOrigin`、`OmniValidator` は実在し、同名のテストもある。「Camera の far を光の届く範囲まで広げる」「届かないときは描く間だけ平行光にする」という動作は、コードの中身までは読んでいない（**文書のみ**）。

### 2.7 配布の形（食い違い。3 つの作り方が並んでいる）

コードと設定には、デモの配り方が **3 通り**実装されている。どれが正式かは文書どうしで食い違う。

| 作り方 | 何ができるか | 実体 | いまの状態（文書の記述） |
| --- | --- | --- | --- |
| A. Python `build_packages.py demo` | `Omni.Demo-<版>.zip`（Unity プロジェクト一式） | `Packaging/packages.json` の `demo`、上限 `demoZipMaxBytes = 2,000,000,000` | `Distribution/README.md`: 「従来の単体 Demo ZIP は…生成に失敗」「完全な ZIP の公開検査は未実施」「現在の Demo ZIP はこの導入方法の実証ではありません」 |
| B. Python `build_packages.py demo-samples` | `Omni.DemoSamples-<版>.tgz`（UPM パッケージ `com.omni.rendering.demo-samples`） | `packages.json` の `demoSample`、検査 `validate_demo_sample.py` | `Distribution/README.md`: 486,146,734 バイトで静的検査に合格、空のプロジェクトへの取り込みとコンパイルまで確認。「Scene の描画、Player、素材の再配布条件…は残っています」「`publish_accepted_release.py` はこの別パッケージを自動的に組み立てません」 |
| C. Editor のメニュー `Export Omni Package (UPM + Demos)` | `Omni-Demos-<版>.unitypackage` | `OmniDistributionPackageBuilder`（`DemosPath`、取り込み先 `Assets/Samples/Omni/0.1.0/Demos`） | 全体設計 16・47・48 行がこの形を説明 |

Core と Quick Start は 3 通りとも同じ（Core は `com.omni.rendering` の `.tgz`、Quick Start は別パッケージ `com.omni.rendering.samples` の Samples タブ）。

「デモは UPM の上限を超える」という説明について:

- 上限は Unity の決まりではなく、**このプロジェクトが自分で決めた値**（`OmniDistributionPackageBuilder.PackageSizeLimitBytes = 550 MiB`、`packages.json` の `tgzMaxBytes = 576,716,800` = 550 MiB）。
- `Distribution/README.md` の実測では、デモを UPM にしたもの（B）は約 486 MB で、**この上限に収まっている**。
- したがって「上限を超えるので UPM にしない」（`OmniDistributionPackageBuilder` のコメント、全体設計 47 行）は、いまの実測とは合っていない。`Packaging/README.md` 16 行は理由を「約 480 MB あり、プロジェクトとして開けることが目的」と書いており、こちらは上限を理由にしていない。

Argon は「利用者が C（`.unitypackage`）に決めた」と記録しており、利用者本人もそのとおりだと答えた（2026-11-14、5.3 節）。したがって **C が正式**で、A と B の記述と道具が直す対象になる。なお「UPM の上限が小さいため」という理由づけは上の実測と合わないので、文書に理由を書くなら別の書き方が要る。

リリースの流れ（確認済）: `.github/workflows/release.yml` はタグ・Unity の版・CHANGELOG の検査と Packaging の単体テストだけを行い、Unity は動かさない。配る Core は手元で署名した受入済みファイルそのもの（`Packaging/publish_accepted_release.py`）。

### 2.8 生成物と台帳（確認済。1 か所だけ食い違い）

| 項目 | 文書の記述 | コード・Git | 判定 |
| --- | --- | --- | --- |
| GUID の台帳の場所 | `ProjectSettings/Omni/Generated.manifest.json`。旧 `Assets/Radial/Generated.manifest.json` は初回だけ読む | `OmniGeneratedAssetPaths.GuidManifestPath` と `LegacyGuidManifestPath` | 確認済 |
| `Assets/Radial` は追跡しない | 普遍条件 79 行 | `.gitignore` | 確認済 |
| 追跡する生成物の例外 | 普遍条件 81 行: `Core/Generated/StandardUrp`、`Core/Verification/Generated`、`Development/Verification/Generated`、`Experimental/DotsRadial/Generated`、EarthToMoon のカメラのベイク | 追跡ファイル数は順に **0**、458、45、54。`Assets/Omni/Core/Generated` というフォルダ自体が無い | 1 件目だけ**食い違い**（古い記述） |
| 本体の置き場所に依存しない | `OmniProductPaths` を使う | 実在を確認 | 確認済（実在のみ） |

### 2.9 観測の結果は 3 通り（実在のみ確認）

普遍条件 97〜106 行の `Passed`／`Failed`／`Unavailable` と、判定の正本 `Omni.Editor.Diagnostics.OmniObservationPreconditions` は実在し、同名のテストもある。一方、`Docs/Verification.md` が挙げる `Tools/OmniObservationOutcome.ps1` はディスクに無い（第 3 章）。

### 2.10 Scene View・Picking・BRG（実在のみ確認）

普遍条件の「Picking と入力」「BRG とキャッシュ」の各項目が挙げる識別子は、83 個中 81 個がコードに実在する（見つからない 2 個は URP 側の変数 `_AdditionalLightsCount` と、ファイル名の一部 `DepthInvariance`）。個々の決まりが守られているかは、テストを動かしていないので判定していない。

### 2.11 Virtual Geometry（VG）と Virtual Shadow Maps（VSM）の置き場所（確認済。文書の位置づけと合っていない）

| 機能 | コードの置き場所 | 配布での扱い | 文書の位置づけ |
| --- | --- | --- | --- |
| VG | `Assets/Omni/Experimental/VirtualGeometry/`（本体 `Core` は Experimental を参照していない） | 本体パッケージには入らない。デモ用の定義（`packages.json` の `demoSample.supportRoots`）に VirtualGeometry・Streaming・Exploration が入る | 全体設計 17 行「配布予定（Experimental 扱い。API と動作環境は保証しない）」。製品同梱の文書（`Assets/Omni/Core/Documentation/`）には VG の記述が**無い** |
| VG を使うデモ | EarthToMoon・SolarSystem・CosmicScale・Moon の 4 つすべての asmdef が `Omni.Experimental.VirtualGeometry` を参照 | 公開する 3 デモは VG なしでは動かない | — |
| VSM | **`Assets/Omni/Core/Runtime/Render/VirtualShadows/`（8 ファイル）**。検証 Scene `Core/Verification/Functions/Lighting/VirtualShadows.unity` もある | **本体パッケージに入る** | 説明は `Docs/Plans/VirtualShadowMaps.md` だけ。製品同梱の文書には記述が**無い**。同文書は「全ての Scene で既定にするのは未確認の項目を確かめてから」「VG の地形はページへ影を落とさない（未実装）」「負荷は測っていない。Windows Player の受入も未実施」と書いている |

Argon は VSM を「実験実装・制限記録」と分類したうえで、「利用者が 0.1 の正式機能として完成させると決めた」と記録している。コードの事実としては、VSM はすでに本体に入っており、製品文書に説明が無い状態。

VG の全体整理（`Docs/Plans/VirtualGeometryArchitecture.md`）は**実装済みの説明ではなく計画**である: 冒頭に「状態: 合意済み（2026-10-21）、段階 0 を実施中」とあり、文書に出てくる識別子 198 個のうち 70 個（`CellAnchor`、`CellKey`、`CellSelector` など、整理後の名前）がいまのコードに無い。段階 1 の作業は別の作業ツリー `G:/Unity/6.6/OmniVgArch`（枝 `vg-arch-stage1`、2026-10-21）にあり、本線に無いコミットが 6 件、本線からは 560 コミット遅れている。Argon はこの文書を「最新かつ重要なアーキテクチャ整理文書」として入口への掲載を勧めているが、掲載するなら「計画であり、段階 1 は本線に入っていない」ことを併記する必要がある。（**その後、2026-11-14 に本線へ取り込んだ**。6.1 節の「Q-08 の結果」）

### 2.12 Streaming と Exploration（実在のみ確認）

`Docs/Plans/StreamingRuntime.md` が挙げる識別子は 72 個すべて実在する。置き場所は `Assets/Omni/Experimental/Streaming/`、文書自身が「状態: Experimental」と書いている。`.otp` 形式や不変条件 I1〜I4 の中身は読んでいない（**文書のみ**）。

### 2.13 Logical の Timeline（一部だけ実装。確認済）

`Docs/refactoring-designs/20261110-2207-logical-timeline.md` が挙げる識別子 118 個のうち 27 個が無い。

- **ある**: `LogicalTimelineClock`、`LogicalTimelineDriver`、`LogicalTimelineTrack`、`LogicalTimelineClip`、`LogicalTimelineSinkRelay`、`LogicalPath`（`Assets/Omni/Core/Runtime/Sequencer/`）。
- **無い**: `LogicalAnimationTrack`、`LogicalAnimationClip`、`LogicalAnimationMixer`、`LogicalPathTrack`、`LogicalPathClip`、`ILogicalInterpolator` など。文書の「B. LogicalTransform のキーフレーム（段 6.5）」に当たる部分。

つまり段 6.5（キーフレーム編集）は未実装。Argon は「利用者が段 7 まですべて実施と決めた」と記録しているが、これは今後の予定であって現状ではない。なお `LogicalTimelineDriver.cs` と CosmicScale の Timeline 関連には未コミットの変更がある（作業中）。

### 2.14 デモの範囲（確認済）

| デモ | 置き場所 | Scene |
| --- | --- | --- |
| EarthToMoon | `Assets/Omni/Demos/EarthToMoon/` | `EarthToMoon.unity` |
| SolarSystem | `Assets/Omni/Demos/SolarSystem/` | `SolarSystem.unity` |
| CosmicScale | `Assets/Omni/Demos/CosmicScale/` | `CosmicScale.unity`、`CosmicHierarchy.unity`、`CosmicEvents.unity` |
| Moon | `Assets/Omni/Demos/Moon/` | `Moon.unity`、`Moon2.unity`。`Demos` の下にあるので、デモの配布定義（収録元が `Assets/Omni/Demos` 全体）に**入る** |
| Asteria | `Assets/Omni/Development/Asteria/` | `Asteria.unity`。`Development` の下なので配布に**入らない** |

`CHANGELOG.md` の 0.1.0 と `README.md` は、デモを「EarthToMoon、SolarSystem、CosmicScale」の 3 つと書いている。Moon は名前が挙がらないが、フォルダごと配布物に入る（EarthToMoon などが月の標高データと部品を共有するため、と全体設計 108 行にある）。「Moon を単体のデモとして見せるかどうか」は文書からは決まらない。

### 2.15 検証 Scene の番号（確認済。Argon の記述と違う）

`Assets/Omni/Core/Verification/Functions/` にあるのは、Depth が **D02〜D07**（D01 は無い）、Basics が B01〜B05、Lighting が L01〜L03 と `ForwardLightingPaths`・`Lightmaps`・`RealtimeShadows`・`ReflectionProbes`・`VirtualShadows`。`Docs/RenderingRegression.md` 5 行によると、D01 は改名されて `Hub.unity` になった。Argon は「D01〜D07」と書いている。

### 2.16 製品に同梱する README と「既知の挙動」の約束（全文を読んで確認）

`Assets/Omni/Core/Documentation/README.md`（利用者が最初に読む文書）:

| 行 | 約束 | 確かめたこと | 判定 |
| --- | --- | --- | --- |
| 15 | 最低版は `6000.6.0f1`。「開発と検証は `6000.6.6f1`」 | 最低版は `packages.json` の `minimumUnity` と一致。開発の版は `6000.6.8f1` | 後半が**食い違い**（F-01） |
| 16〜20 | URP 17.6.0、Input System 1.20.0、Timeline 6.6.0、VFX Graph 17.6.0、Cinemachine 6.6.0 | `manifest.json`: URP・Timeline・VFX Graph・Cinemachine は一致。Input System は 1.20.1 | Input System だけ**食い違い** |
| 26 | 対応範囲より新しい版では起動時に `[Omni]` の警告を 1 回出す | `Assets/Omni/Core/Converter/Guarantees/OmniVersionSupport.cs` が実在。`CHANGELOG.md` も同じ内容 | 実在のみ確認 |
| 32〜38 | ビルド対象の表 | 全体設計の表、`OmniBuildTargetCapabilityValidator` と一致（2.5 節） | 確認済 |
| 44 | variant の上限は 1 つの Pass・stage あたり 8,192 | `OmniShaderBuildPolicy.PerStageLimit = 8192` | 確認済 |
| 56 | フォルダ `Localization` | 実際のフォルダ名は `Localization~`（`packages.json` の `roots` も同じ） | **食い違い**（軽、F-15） |
| 60 | デモのプロジェクトには「`EarthToMoon`、`SolarSystem`、`CosmicScale`、`Moon` の各 Scene」が入る | 配布定義の収録元は `Assets/Omni/Demos` 全体（2.14 節） | 確認済。Moon の Scene が入ることは、この文書には書いてある |
| 111 | 公開デモの Scene は 5 つ（EarthToMoon、SolarSystem、CosmicScale の 3 Scene） | 5 つとも実在 | 確認済 |
| 115 | ビルドの前に `Omni.Editor.Build.OmniRadialBuildPreparation.Prepare()` を呼ぶ。引数は省略できる | `Prepare(IReadOnlyList<string> scenePaths = null)` が実在 | 確認済 |
| 121 | GUID の台帳は `ProjectSettings/Omni/Generated.manifest.json` | 2.8 節 | 確認済 |

`Assets/Omni/Core/Documentation/KnownBehaviours.md` は 16 項目（描画・照明 5、表示されない・変わらない 4、操作・状態 4、環境・対象外 3）。挙げている識別子 6 個（`RadialSceneBatchRendererService.RequestRebuild` など）はすべて実在する。内容は普遍条件と矛盾しない（1 番＝普遍条件 66 行、2 番＝21 行、3 番＝30〜32 行と 66 行、14 番＝24 行、15 番＝21 行、16 番＝25 行）。直すべき点は D-08（4 番に近傍切り出しと WebGPU の扱いが無い）と F-14（1 番の確認した版）。8 番「Shader 名で判定して SpeedTree を一括描画から外す」が、`Docs/Plans/SceneBrgDirectDrawFallback.md`（描けない Material を自動で 1 つずつ描きへ回す設計）の実装後もそのままなのかは**未確認**。

本体の検証 Scene がデモや実験フォルダの資産を参照していないか（全体設計 46 行の決まり）は、名前に Moon を含む `Functions/Shaders/EarthToMoonStandardComparison.unity` の 1 つだけを調べ、参照している GUID 15 個の中にデモ・実験フォルダの資産は無かった。ほかの Scene は調べていない。

## 3. 文書どうし・文書とコードの食い違い

重さの目安: **重**＝利用者や AI を誤った行動へ導く／配布物に関わる、**中**＝読む人が迷う、**軽**＝体裁。番号は後のレビューで指せるように付けた。

### 3.1 文書とコード・設定の食い違い

| 番号 | 重さ | 場所 | 文書の記述 | 実際 |
| --- | --- | --- | --- | --- |
| F-01 | 重 | `AGENTS.md` 46 行、`Docs/README.md` 3 行、`Assets/Omni/Core/Documentation/README.md` | 前提は Unity `6000.6.6f1`、Input System `1.20.0` | `ProjectVersion.txt` は `6000.6.8f1`、Input System は `1.20.1`（2.1 節） |
| F-02 | 重 | `AGENTS.md` 38・67・76〜78・82〜83 行（Argon は 66 行と書いているが、実ファイルでは 67 行） | Galaxy 総合受入は `Tools/Invoke-OmniGalaxyFull.ps1`、段階 Scene で切り分け、`run-galaxy-interaction-regression-tests` など | 旧 Galaxy の Scene は 2026-10-13 の `8a7870280` で削除済み（`Assets/Omni/Development/Legacy/` にあるのは `PlanetTour` と `Saturn` だけ）。`Invoke-OmniGalaxyFull.ps1` はディスクにあるが Git の追跡外で、存在しない Scene と Player を前提にしている。`OmniOpenEditorAutomation.cs` には `open-galaxy-scene`・`open-galaxy-stage-*`（約 38 か所）が残り、開く先の Scene は無い。一方 `run-galaxy-interaction-regression-tests` はコードに実在する現役のコマンド。本体 `Assets/Omni/Core/Editor/Diagnostics/` にも `GalaxyAcceptanceStateContract.cs`・`GalaxyWheelGpu.cs` という名前のファイルが残っている（**本体パッケージに入る**）。`Docs/CurrentWork.md` 30 行が同じことを未解決として記録済み |
| F-03 | 重 | 普遍条件 81 行 | 追跡する生成物の例外に `Assets/Omni/Core/Generated/StandardUrp` | そのフォルダは無く、追跡ファイルも 0 件 |
| F-04 | 中 | 全体設計 33・48 行 | `Assets/Omni/Development/Distribution/PackageStandIns` | 無い（あるのは `PackageSamples` と `UrpPackageSamples`）。`Packaging/README.md` 26 行は「差し替える Scene が無く空」と書いている |
| F-05 | 中 | `Docs/Verification.md` 382 行 | 共通の `Tools/OmniObservationOutcome.ps1` で応答を読む | ディスクに無い。同じ行が挙げる `Tools/Invoke-OmniGalaxyExternalInput.ps1` も旧 Galaxy のもの |
| F-06 | 中 | `Docs/README.md` 41 行 | DOTS の切替は「設計・未実装」 | 当の `Docs/Plans/DotsRadialDevelopmentSwitch.md` は「状態: 実装済み（2026-10-07）」。挙げている識別子も 34 個中 33 個が実在 |
| F-07 | 中 | `Docs/CurrentWork.md` 5〜11 行 | 長い三角形の不具合は「未修正」、交点の計算は「試作（採用していない）」 | 交点方式は変換器に入り（`HlslRadialFacePlaneRewrite`）、設計記録は「EarthToMoon の 250・254・257 秒で、材質を替えずに」確かめたと書いている |
| F-08 | 中 | `Docs/CurrentWork.md` 913 行以降 | 配布の分割は「未コミット」 | `Packaging/` と `.github/workflows/release.yml` はコミット済み |
| F-09 | 中 | `Docs/Plans/EarthToMoonDesign.md`（最終コミット 2026-11-13） | `EarthToMoonCraterField`、`EarthToMoonMoonHeightSource`、`LayeredSurfaceHeightSource` など（7・15・32・100・123〜128 行で現行の説明として使われている） | 識別子 201 個中 27 個が無い。2026-11-12 の PlanetSurface 解体で消えた名前。105 行だけは「2026-11-12 から…は無い」と直してあり、同じ文書の中で新旧が混ざっている。`Assets/Omni/Demos/PlanetSurface` など実在しないパスも 4 件 |
| F-10 | 中 | `Docs/Plans/EarthToMoonQualityGate.md` 冒頭 | 「Logical 座標、Radial 表示、Planet Surface を用いて」 | PlanetSurface は 2026-11-12 に解体（全体設計 108 行） |
| F-11 | 中 | `Docs/Plans/CosmicEventsDesign.md` | `Tools/Invoke-CosmicEvents.ps1` | ディスクに無い |
| F-12 | 中 | `Docs/URPUpgrade/UrpVersionNotes.md` | `Tools/build_matrix.md` | ディスクに無い |
| F-13 | — | （取り下げ）`Docs/VirtualGeometryUsage.md` の `IPlanarHeightField`・`SetHeightField` | コードに無いので疑ったが、120 行が「使われないため 2026-10-21 に削除した」と説明している | 食い違いではない。「コードに無い名前」は削除の説明として出てくる場合があるので、第 4 章の数は目安として読むこと |
| F-14 | 軽 | `Assets/Omni/Core/Documentation/KnownBehaviours.md` 1 番 | 確認した版が「Unity 6000.6.4f1」 | 時点の記録としては正しいが、いまの版は 6.8 |
| F-15 | 軽 | `Assets/Omni/Core/Documentation/README.md` 56 行 | パッケージのフォルダ `Localization` | 実際は `Localization~` |

### 3.2 文書どうしの食い違い

| 番号 | 重さ | 内容 |
| --- | --- | --- |
| D-01 | 重 | **デモの配り方**が 3 通りに書かれている（2.7 節）。`.unitypackage` 派: 全体設計 16・47・48 行、`Docs/Verification.md` 321〜324 行、`Docs/CurrentWork.md` 915 行（「判断（ユーザー、2026-10-07）」と明記）。プロジェクトの `.zip` 派: `README.md`、`CHANGELOG.md` の 0.1.0、`Packaging/README.md`、製品 README 11 行、Quick Start の README、普遍条件 86 行。UPM の別パッケージ派: `Distribution/README.md`（2026-11-09〜10）。時系列では `.unitypackage`（10-07）→ `.zip`（10-08、GitHub Releases 用）→ 別パッケージ（11-09、Asset Store を見据えた切り分け）の順に足されており、前のものを取り下げた記述はどこにも無い |
| D-02 | 重 | **CI が Unity で検査するか**。`README.md` 54〜65 行は「Unity での検査に Secrets が必要」「Secrets がある場合、Unity での検査は必須」。`Packaging/README.md` 3・79 行は「CI はタグなどの検査だけ」「`validate-unity` は行わない」。実際の `release.yml` に Unity を動かす手順は無い（2.7 節）。`README.md` 側と、`Packaging/README.md` 83〜85 行の「Secrets」の節が古い |
| D-03 | 重 | `Packaging/README.md` の**本文が壊れている**。65 行が「デモの S## リリースの手順」と文の途中で見出しにつながり、81 行に「 Release ができる（不要なら Releases から削除する）。」という切れ端が残る。Argon の指摘 1 と同じ事実を確認した |
| D-04 | 中 | 全体設計 48 行の文が崩れている: 「`Assets/Omni/Core` から UPM の `.tgz`、`Assets/Omni/Demos`（`com.omni.rendering`）とデモの `.unitypackage`」（パッケージ名とフォルダの対応が入れ替わっている） |
| D-05 | 中 | `Docs/CurrentWork.md` は冒頭で「未解決事項だけを置きます」と宣言しているが、見出し 90 個のうち 30 個に「解決」「修正済み」「記録」などの印が付いている |
| D-06 | 中 | `Docs/Verification.md` は「正本」だが、497 行以降（実行記録、Terminal SSAO 切り分け、Terminal 性能計測）は特定の日の作業記録 |
| D-07 | 中 | 方式の呼び名。利用者が決めた呼び名（交点方式／奥行き対数補間／奥行き線形補間／近傍切り出し）に対し、`Docs/RadialGenerator.md` 208 行に「新方式」「今の写し」、`Docs/refactoring-designs/20261113-1500-radial-face-plane-depth.md` に「旧方式 1」「旧方式 2」「今の製品」が残る |
| D-08 | 中 | `KnownBehaviours.md` 4 番は交点方式（2026-11-13）までは反映済みだが、近傍切り出し（2026-11-14）と、WebGPU などでは奥行き対数補間になることに触れていない。「長さ 10⁹ m 以上の柱を傾けたもの（近づくと被覆が壊れ…）分割してください」は、近傍切り出しの導入後も当てはまるのか未確認 |
| D-09 | 軽 | `Assets/Omni/Core/Documentation/SceneViewRadialOverlay.md` のリンク 4 本が切れている（`../../../Docs/…` は `Assets/Docs/…` を指す。正しくは 1 段多い）。そもそも製品に同梱する文書から開発用の `Docs/` へのリンクは、利用者の環境では開けない |
| D-10 | 軽 | `Docs/README.md` の「読む順序」に載っていない `Docs/` 直下の文書: `CoreAcceptance.md`（本文では触れている）、`VirtualGeometryUsage.md`、`SolarSystemLiveVerification.md`、`ExternalVerificationProjects.md`、`UserBugHunt.md`。`Docs/URPUpgrade/` と `Docs/refactoring-designs/` と `Docs/SpatialRefactor/` も表には無い |

### 3.3 文書に書かれていないコードの事実

| 番号 | 内容 |
| --- | --- |
| U-01 | VSM が本体（`Core/Runtime/Render/VirtualShadows`）に入っているのに、製品同梱の文書に説明が無い（2.11 節） |
| U-02 | 交点方式の variant は Direct3D 11 向けにも残るが、使える判定は Direct3D 12 と Vulkan だけ（2.4 節） |
| U-03 | 変換保証表の対象は `6000.6.6f1` のまま、Editor は `6000.6.8f1`（2.1 節） |
| U-04 | 作業ツリーが本線のほかに 3 つ登録されている（1.2 節）。うち `vg-arch-stage1` には本線に無いコミットが 6 件ある（**その後、2026-11-14 に本線へ取り込んだ**。6.1 節の「Q-08 の結果」） |
| U-05 | 版ごとの変換器の仕組みが、すでに本体に一部入っている: `Assets/Omni/Core/Editor/VersionedConversion/`（6 ファイル）と `Assets/Omni/Core/Editor/Manager/Radial/6.6.8f1/`（8 ファイル）。説明は `Docs/Plans/VersionedConverterIsolation.md` だけで、同文書は「未認定の `6.6.8f1` 候補 adapter を直接呼ぶ」と書いている。同文書 16 行の「Main の `ProjectVersion.txt` は `6000.6.6f1`」は古い |
| U-06 | 2026-11-10〜14 に入った機能は、**正本（普遍条件・全体設計）と製品同梱の文書にほとんど書かれていない**。語ごとの出現を数えた結果: 「交点方式」「奥行き対数補間」「`OmniNearPatch`」は検証 Scene の案内（`Core/Verification/README.md`）にだけあり、普遍条件・`KnownBehaviours.md`・製品 README には 0 回。「近傍切り出し」は `Docs/refactoring-designs/` の外に出てこない。`LogicalTimeline`、`OmniReferenceTracer`、`PlanetCraterField` は `Docs/` 直下と製品文書に 0 回。`RadialLightPresentation` だけが普遍条件に入っている。つまり、これらの仕様を書いているのは実質 `Docs/refactoring-designs/` だけ |

## 4. 文書ごとの台帳

表の列の意味:

- **行**・**最終コミット**: `wc -l` と `git log -1 --format=%cs`（ファイルの更新時刻ではなく、最後にコミットされた日）。
- **言及元**: そのファイル名を本文に含む、ほかの追跡中の `.md` の数（リンクでも、ただの文字でも数える。`README.md` のように同じ名前が多いものは、親フォルダ名つきで数えた）。
- **無い名前**: 本文の `` ` `` で囲まれた部分から取り出した識別子（大文字 2 つ以上の語、または `_` を含む語）のうち、`Assets/Omni`・`Tools`・`Packaging`・`ProjectSettings`・`Packages` のテキストに 1 度も出てこないものの数／調べた数。Unity・URP・UE5 側の名前、削除の説明として出てくる名前、ほかの文書の名前も「無い」に数えるので、**古さの目安**であって誤りの数ではない。
- **無いパス**: 本文の `` ` `` で囲まれた `Assets/`・`Docs/`・`Tools/` などで始まるパスのうち、ディスクに無いものの数。
- **区分**: 冒頭の記述と上の指標からこの調査が付けたもの。現行の決まり／現行の手順／設計と経過（実装済みの設計に実施記録が書き足されたもの）／計画・途中（未実装や途中を含む）／調査・計測／作業の台帳／完了した作業の履歴／時点の証跡／権利・出典／引き継ぎ。
- **読んだ範囲**: 全文／一部（見出しと該当箇所）／冒頭（最初の 2 行）／題名（題名と機械的な指標だけ）。「題名」「冒頭」の行の区分は、中身を読んだ判断ではない。

### 4.1 ルート直下・配布・外部データ・ツール

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `AGENTS.md` | 84 | 2026-11-10 | 8 | 1/16 | — | 現行の決まり | 全文 | F-01、F-02 |
| `AI_SYNTAX_RULES.md` | 113 | 2026-08-04 | 1 | 13/14 | — | 現行の決まり | 題名 |  |
| `CHANGELOG.md` | 18 | 2026-10-14 | 1 | 0/1 | — | 現行の決まり | 全文 | 0.1.0 はデモを「Unity プロジェクト」と書く（D-01） |
| `Distribution/README.md` | 37 | 2026-11-10 | 1 | 0/3 | — | 現行の手順 | 全文 | 配布方針と 2026-11-09〜10 の確認記録が同じ文書にある。D-01 |
| `ExternalData/Asteria/ColonyShip/README.md` | 8 | 2026-10-22 | 0 | 1/6 | — | 権利・出典 | 題名 |  |
| `ExternalData/Asteria/ColonyShip/README_GameEngine.md` | 88 | 2026-10-15 | 1 | 8/22 | 1 | 権利・出典 | 題名 | 元の資産の説明書。挙げている `Assets/RelativisticColonyShip/…` はこのプロジェクトに無い |
| `LICENSE.md` | 30 | 2026-11-09 | 6 | — | — | 権利・出典 | 題名 |  |
| `Packaging/DEMO-LICENSE.md` | 29 | 2026-11-09 | 3 | 0/1 | — | 権利・出典 | 題名 |  |
| `Packaging/README.md` | 91 | 2026-11-10 | 4 | 4/19 | 1 | 現行の手順 | 全文 | D-02、D-03（本文が壊れている） |
| `README.md` | 65 | 2026-11-07 | 36 | 4/6 | — | 現行の手順 | 全文 | D-01、D-02。リリース一覧へのリンク `../../releases` は GitHub 上でだけ有効 |
| `Tools/SampleProjectAcceptance/README.md` | 69 | 2026-11-09 | 0 | 0/22 | 3 | 現行の手順 | 題名 |  |

### 4.2 `Assets/Omni/` の下

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `Core/Documentation/CustomShaderAiPrompt.md` | 220 | 2026-10-11 | 4 | 0/47 | 4 | 現行の決まり | 題名 |  |
| `Core/Documentation/CustomShaderGuide.md` | 312 | 2026-11-13 | 6 | 0/105 | 1 | 現行の決まり | 題名 |  |
| `Core/Documentation/KnownBehaviours.md` | 193 | 2026-11-13 | 6 | 0/6 | — | 現行の決まり | 全文 | D-08、F-14。2.16 節 |
| `Core/Documentation/Licenses/com.unity.render-pipelines.universal-LICENSE.md` | 6 | 2026-10-11 | 0 | — | — | 権利・出典 | 題名 |  |
| `Core/Documentation/README.md` | 125 | 2026-11-12 | 3 | 0/12 | 2 | 現行の決まり | 全文 | F-01、F-15、D-01。2.16 節 |
| `Core/Documentation/SceneViewRadialOverlay.md` | 30 | 2026-10-15 | 4 | 0/4 | — | 現行の決まり | 題名 | D-09（リンク 4 本が切れている） |
| `Core/Documentation/ShaderAndMaterialWorkflow.md` | 195 | 2026-11-13 | 7 | 0/60 | 1 | 現行の決まり | 題名 |  |
| `Core/Documentation/ShaderApi.md` | 37 | 2026-10-14 | 6 | 3/39 | — | 現行の決まり | 題名 |  |
| `Core/Documentation/ShaderGraphSamples.md` | 89 | 2026-10-11 | 2 | 0/24 | — | 現行の決まり | 題名 |  |
| `Core/Documentation/Third-Party Notices.md` | 80 | 2026-11-12 | 3 | 0/22 | — | 権利・出典 | 題名 |  |
| `Core/Verification/README.md` | 108 | 2026-11-14 | 8 | 0/44 | 1 | 現行の手順 | 題名 | 2.15 節 |
| `Development/DemoAuthoring/CosmicScale/GuideSources/SOURCES.md` | 38 | 2026-10-11 | 2 | 0/7 | — | 権利・出典 | 題名 |  |
| `Development/Distribution/PackageSamples/QuickStart/README.md` | 18 | 2026-11-10 | 0 | 0/2 | 1 | 現行の決まり | 一部 | 配布するサンプルの本文（英語）。デモは `Omni.Demo-<version>.zip` と書く（D-01） |
| `Development/ParallaxMeasure/README.md` | 97 | 2026-10-19 | 1 | 1/18 | — | 調査・計測 | 題名 |  |
| `Development/Verification/RenderComparison.md` | 29 | 2026-11-10 | 0 | 0/1 | — | 現行の手順 | 題名 |  |
| `Development/VirtualGeometry/README.md` | 211 | 2026-11-10 | 9 | 9/117 | 1 | 調査・計測 | 題名 |  |
| `Experimental/DotsRadial/README.md` | 87 | 2026-10-11 | 0 | 0/27 | 1 | 現行の手順 | 題名 |  |
| `Experimental/DotsRadial/SceneDesign.md` | 62 | 2026-10-11 | 0 | 0/11 | — | 設計と経過 | 題名 |  |
| `Experimental/VirtualGeometry/README.md` | 74 | 2026-11-09 | 8 | 4/106 | — | 設計と経過 | 題名 |  |

### 4.3 `Docs/` 直下

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `Architecture.md` | 117 | 2026-11-12 | 8 | 2/56 | 1 | 現行の決まり | 全文 | F-04、D-01、D-04。入口に掲載 |
| `CoreAcceptance.md` | 134 | 2026-11-11 | 7 | 0/23 | — | 現行の手順 | 題名 | 名前 23 個すべて実在。入口に掲載 |
| `CurrentWork.md` | 1092 | 2026-11-14 | 22 | 89/792 | 7 | 作業の台帳 | 一部 | F-07、F-08、D-05。入口に掲載 |
| `ExternalVerificationProjects.md` | 66 | 2026-10-11 | 1 | 2/21 | — | 現行の手順 | 題名 |  |
| `GitWorkflow.md` | 76 | 2026-10-13 | 1 | 1/7 | — | 現行の手順 | 題名 | 入口に掲載 |
| `LogicalNearClip仕様.md` | 43 | 2026-09-27 | 5 | 0/2 | — | 現行の決まり | 題名 | 入口に掲載 |
| `OmniUniversalInvariants.md` | 113 | 2026-11-14 | 31 | 2/83 | 2 | 現行の決まり | 全文 | F-03、D-01。名前 83 個中 81 個が実在。入口に掲載 |
| `README.md` | 70 | 2026-11-12 | 6 | 0/11 | — | 現行の決まり | 全文 | F-01、F-06、D-10。入口に掲載 |
| `RadialComparisonDisplay.md` | 46 | 2026-10-19 | 6 | 0/28 | — | 現行の決まり | 題名 | 入口に掲載 |
| `RadialGenerator.md` | 307 | 2026-11-13 | 16 | 9/354 | 2 | 現行の決まり | 一部 | 未コミットの変更あり。D-07。入口に掲載 |
| `RadialObserverCamera.md` | 50 | 2026-10-11 | 2 | 0/28 | — | 現行の決まり | 題名 | 入口に掲載 |
| `RenderingRegression.md` | 184 | 2026-10-18 | 4 | 1/63 | — | 現行の決まり | 題名 | 入口に掲載 |
| `SceneViewNavigation.md` | 84 | 2026-11-09 | 6 | 0/18 | — | 現行の決まり | 題名 | 入口に掲載 |
| `ShaderVariantPolicy.md` | 231 | 2026-10-11 | 5 | 10/92 | 1 | 現行の決まり | 題名 | 無い名前の多くは URP 側の名前。入口に掲載 |
| `SolarMarsDust.md` | 19 | 2026-11-11 | 3 | 0/4 | — | 現行の決まり | 題名 | 入口に掲載 |
| `SolarSystemLiveVerification.md` | 134 | 2026-11-12 | 0 | 7/39 | — | 現行の手順 | 題名 | 手順と過去の記録が同じ文書にある |
| `UserBugHunt.md` | 1454 | 2026-10-19 | 2 | 54/614 | 31 | 作業の台帳 | 題名 | 2026-10-19 で止まった調査記録。実在しないパス 31 件 |
| `Verification.md` | 579 | 2026-11-14 | 30 | 25/438 | 6 | 現行の手順 | 一部 | F-05、D-01、D-06。入口に掲載 |
| `VirtualGeometryUsage.md` | 206 | 2026-11-13 | 7 | 3/102 | — | 現行の手順 | 一部 |  |
| `論理数値の式入力と共通Math.md` | 21 | 2026-10-07 | 1 | 0/5 | — | 現行の決まり | 題名 | 入口に掲載 |

### 4.4 `Docs/URPUpgrade/`

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `RadialLitLightingContract.md` | 90 | 2026-11-10 | 2 | 0/27 | — | 現行の決まり | 題名 |  |
| `UrpVersionNotes.md` | 138 | 2026-11-09 | 1 | 4/67 | 1 | 現行の決まり | 一部 | F-12 |

### 4.5 `Docs/refactoring-designs/`

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `20261101-gas-fractal-volume.md` | 27 | 2026-11-10 | 1 | — | — | 設計と経過 | 題名 |  |
| `20261110-2207-logical-timeline.md` | 344 | 2026-11-12 | 3 | 27/118 | — | 計画・途中 | 一部 | 2.13 節。段 6.5 は未実装 |
| `20261112-1136-planet-surface-to-vg-heights.md` | 438 | 2026-11-14 | 5 | 25/111 | 7 | 設計と経過 | 題名 | 無い名前の多くは解体した旧名（経過の説明として出てくる） |
| `20261112-1700-planet-surface-color-shared.md` | 94 | 2026-11-12 | 1 | 1/30 | — | 設計と経過 | 題名 |  |
| `20261112-1830-shared-lunar-craters.md` | 116 | 2026-11-12 | 0 | 3/32 | — | 設計と経過 | 題名 |  |
| `20261113-1500-radial-face-plane-depth.md` | 199 | 2026-11-14 | 4 | 3/86 | — | 設計と経過 | 一部 | D-07。未決事項に未チェックが 1 つ残る（第 1 弾の対象） |
| `20261113-1642-logical-far-lights.md` | 242 | 2026-11-14 | 1 | 9/74 | — | 設計と経過 | 題名 |  |
| `20261113-2000-face-plane-mesh-space-precision.md` | 170 | 2026-11-14 | 3 | 0/36 | — | 設計と経過 | 題名 |  |
| `20261114-0100-omni-basics-comparison-scenes.md` | 106 | 2026-11-14 | 0 | 1/17 | — | 設計と経過 | 題名 |  |
| `20261114-0130-long-triangle-near-camera-coverage.md` | 130 | 2026-11-14 | 2 | 3/21 | — | 完了した作業の履歴 | 題名 | 同じ日に取り下げた案（Geometry Shader の覆い）の記録 |
| `20261114-0400-cpu-near-patch-long-triangles.md` | 153 | 2026-11-14 | 3 | 6/51 | — | 設計と経過 | 一部 |  |
| `20261114-1400-verification-reference-column.md` | 101 | 2026-11-13 | 3 | 0/21 | — | 設計と経過 | 題名 |  |

### 4.6 `Docs/Plans/`

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `AcceptanceIterationReduction.md` | 48 | 2026-11-09 | 0 | — | — | 計画・途中 | 冒頭 | 受入を速くする計画の実装記録。製品仕様ではない |
| `AsteriaBlackHole.md` | 552 | 2026-10-15 | 2 | 2/59 | — | 計画・途中 | 冒頭 | 設定と数値の設計（Asteria は配布対象外） |
| `AsteriaBlenderKit.md` | 415 | 2026-10-29 | 5 | 6/115 | — | 設計と経過 | 冒頭 |  |
| `AsteriaCityGeneration.md` | 320 | 2026-10-15 | 2 | 0/41 | — | 設計と経過 | 冒頭 |  |
| `AsteriaContentDelivery.md` | 92 | 2026-10-29 | 2 | 1/31 | — | 計画・途中 | 冒頭 | 冒頭に「第 1 段(声)は動作確認済み、残りは未実装」 |
| `AsteriaDesign.md` | 130 | 2026-11-12 | 4 | 2/61 | 1 | 設計と経過 | 冒頭 | 入口に掲載 |
| `AsteriaNightStreet.md` | 744 | 2026-11-10 | 2 | 29/287 | 3 | 計画・途中 | 冒頭 | 冒頭に「計画と実装の途中（2026-10-24 更新）」 |
| `AsteriaOrbitalMining.md` | 244 | 2026-10-10 | 2 | 0/3 | — | 計画・途中 | 冒頭 | 設定の設計 |
| `AsteriaStreetActors.md` | 28 | 2026-10-29 | 1 | 2/8 | — | 設計と経過 | 冒頭 |  |
| `AsteriaStreetKit.md` | 622 | 2026-11-10 | 0 | 32/118 | 1 | 計画・途中 | 冒頭 | 冒頭に「契約の案（2026-10-24 作成）」 |
| `AsteriaVirtualObject.md` | 275 | 2026-10-24 | 5 | 2/137 | — | 設計と経過 | 冒頭 |  |
| `BackgroundOpsIsolatedRenderAdapter.md` | 113 | 2026-11-10 | 0 | 8/15 | — | 調査・計測 | 冒頭 | 開発基盤の検証記録。製品仕様ではない |
| `BrgMaterialFollow.md` | 67 | 2026-10-19 | 0 | 0/31 | — | 調査・計測 | 冒頭 | 冒頭に「調査と実測のみ。製品コードは変更していない」 |
| `CodexBackgroundOperations.md` | 225 | 2026-11-10 | 0 | 11/22 | — | 計画・途中 | 冒頭 | Omni の外（共通基盤の repository）の計画 |
| `CodexBackgroundOperationsMailboxEnrollment.md` | 48 | 2026-11-10 | 0 | 0/1 | — | 計画・途中 | 冒頭 | 同上 |
| `CosmicEventsDesign.md` | 163 | 2026-11-11 | 0 | 0/38 | 1 | 設計と経過 | 冒頭 | 公開デモの 3 つ目の Scene。F-11 |
| `CosmicHierarchyDesign.md` | 150 | 2026-11-11 | 1 | 0/76 | — | 設計と経過 | 冒頭 | 入口に掲載 |
| `CosmicNebula3D.md` | 119 | 2026-10-11 | 2 | 0/23 | — | 設計と経過 | 冒頭 |  |
| `CosmicScaleDesign.md` | 197 | 2026-11-11 | 5 | 5/253 | — | 設計と経過 | 冒頭 | 未コミットの変更あり。入口に掲載 |
| `DotsRadialDevelopmentSwitch.md` | 86 | 2026-10-11 | 3 | 1/34 | — | 設計と経過 | 冒頭 | 冒頭に「実装済み（2026-10-07）」。F-06。入口に掲載 |
| `EarthToMoonDesign.md` | 221 | 2026-11-13 | 4 | 27/201 | 4 | 設計と経過 | 冒頭 | F-09。入口に掲載 |
| `EarthToMoonQualityGate.md` | 20 | 2026-11-12 | 1 | 0/1 | — | 現行の決まり | 冒頭 | F-10。入口に掲載 |
| `ForwardShaderTestOwnership.md` | 86 | 2026-09-16 | 2 | 1/26 | — | 現行の決まり | 冒頭 | 入口に掲載 |
| `GasGiantInteriorRendering.md` | 11 | 2026-11-10 | 1 | — | — | 設計と経過 | 冒頭 | 11 行。設計の本体は refactoring-designs 側 |
| `GrassIndirectDrawConversion.md` | 284 | 2026-11-10 | 3 | 1/68 | — | 計画・途中 | 冒頭 | 対象の Grass はこのリポジトリの外（SampleProjects） |
| `Logical192.md` | 23 | 2026-10-09 | 1 | 2/8 | — | 作業の台帳 | 冒頭 | 実装済み。残りは Player での前後比較（未実施） |
| `MoonDesign.md` | 342 | 2026-11-12 | 12 | 4/161 | — | 設計と経過 | 冒頭 | 冒頭に「実装中 (2026-10-19)」。入口に掲載 |
| `MoonGenericMeshMigration.md` | 136 | 2026-10-29 | 1 | 4/12 | — | 設計と経過 | 冒頭 |  |
| `OmniEntitiesGraphicsIntegration.md` | 25 | 2026-09-16 | 1 | 0/2 | — | 計画・途中 | 冒頭 | 後続作業（RENDER-EG-001） |
| `OmniRenderCacheCoherencyArchitecture.md` | 28 | 2026-09-15 | 2 | 0/1 | — | 現行の決まり | 冒頭 | 普遍条件が正本として指す。入口に掲載 |
| `OmniUrp668ReleaseAcceptance.md` | 626 | 2026-11-14 | 2 | 33/113 | 1 | 作業の台帳 | 冒頭 | 受入の実行記録が積み上がった台帳 |
| `OmniWindowMenuInventory.md` | 87 | 2026-11-11 | 0 | 0/10 | — | 設計と経過 | 冒頭 |  |
| `PomSpike.md` | 126 | 2026-10-19 | 1 | 4/25 | — | 調査・計測 | 冒頭 |  |
| `RadialCoverageExpansion.md` | 135 | 2026-11-10 | 0 | 2/18 | — | 計画・途中 | 冒頭 |  |
| `RadialDepthAudit.md` | 98 | 2026-11-09 | 1 | 2/74 | — | 調査・計測 | 冒頭 | 普遍条件が参照 |
| `RadialDepthUnification.md` | 51 | 2026-11-10 | 3 | 0/2 | — | 設計と経過 | 冒頭 | 普遍条件が参照 |
| `RadialPerspectiveRasterParity.md` | 53 | 2026-11-10 | 0 | — | — | 調査・計測 | 冒頭 |  |
| `RadialPhysicalShadowProjection.md` | 73 | 2026-11-10 | 2 | 4/23 | — | 調査・計測 | 冒頭 |  |
| `RenderingRegressionMigration.md` | 36 | 2026-10-10 | 1 | 1/2 | — | 現行の決まり | 冒頭 | 冒頭に「この表は削除判断の正本」。入口に掲載 |
| `SaturnIceSharedRendering.md` | 80 | 2026-11-10 | 1 | 0/7 | — | 設計と経過 | 冒頭 |  |
| `SaturnRingDistanceRendering.md` | 103 | 2026-11-12 | 4 | 0/20 | — | 設計と経過 | 冒頭 | 入口に掲載 |
| `SaturnVgPrepassSelection.md` | 187 | 2026-11-10 | 0 | 6/8 | — | 設計と経過 | 冒頭 | 冒頭に「設計記録。土星に限定した経路を実装」 |
| `SceneBrgDirectDrawFallback.md` | 77 | 2026-11-10 | 1 | 1/38 | — | 設計と経過 | 冒頭 |  |
| `ShaderConversionGuarantee.md` | 161 | 2026-11-09 | 2 | 2/28 | 1 | 設計と経過 | 冒頭 | 冒頭に「一部実装」「現行の仕様は RadialGenerator.md」 |
| `SolarCatalogTreeViewRefactoring.md` | 40 | 2026-10-30 | 0 | — | — | 設計と経過 | 冒頭 |  |
| `SolarCatalogVirtualization.md` | 28 | 2026-10-28 | 0 | 0/1 | — | 設計と経過 | 冒頭 |  |
| `SolarMeshConservativeRasterDepth.md` | 66 | 2026-10-28 | 3 | 3/7 | — | 設計と経過 | 冒頭 | 普遍条件が参照 |
| `SolarSurfacePredictiveStreaming.md` | 43 | 2026-11-09 | 4 | — | — | 設計と経過 | 冒頭 |  |
| `SolarSystemBurstCloseRangeFrames.md` | 49 | 2026-11-10 | 1 | 1/3 | — | 調査・計測 | 冒頭 |  |
| `SolarSystemCaptureReadback.md` | 13 | 2026-10-28 | 1 | — | — | 現行の決まり | 冒頭 | 13 行の決まり |
| `SolarSystemContinuousExploration.md` | 34 | 2026-11-12 | 4 | 0/4 | — | 設計と経過 | 冒頭 |  |
| `SolarSystemDesign.md` | 166 | 2026-11-12 | 2 | 4/163 | 2 | 設計と経過 | 冒頭 | 未コミットの変更あり。入口に掲載 |
| `SolarSystemJobsBurstFinalVerification.md` | 68 | 2026-11-10 | 4 | 0/2 | — | 調査・計測 | 冒頭 |  |
| `SolarSystemProgressiveExploration.md` | 47 | 2026-11-12 | 2 | 0/11 | — | 調査・計測 | 冒頭 | 冒頭に「2026-10-31 の過去結果で、現在の候補の受入を示さない」 |
| `SolarSystemScalableExploration.md` | 120 | 2026-11-10 | 5 | 1/11 | — | 設計と経過 | 冒頭 | 全体設計が仕様として参照 |
| `SolarSystemSelectionPrewarm.md` | 78 | 2026-11-09 | 3 | 3/12 | — | 設計と経過 | 冒頭 |  |
| `SolarSystemStreamingFrameStalls.md` | 91 | 2026-11-10 | 4 | 0/3 | — | 調査・計測 | 冒頭 |  |
| `SolarSystemSurfaceCoverage.md` | 95 | 2026-10-28 | 3 | 1/8 | — | 設計と経過 | 冒頭 |  |
| `SolarSystemSurfaceData.md` | 141 | 2026-11-09 | 2 | 1/35 | — | 現行の決まり | 冒頭 | データの出典と利用条件 |
| `SolarSystemTerrainJobsBurst.md` | 184 | 2026-11-10 | 2 | 3/14 | — | 調査・計測 | 冒頭 |  |
| `SolarSystemTourPacing.md` | 51 | 2026-11-12 | 4 | — | — | 設計と経過 | 冒頭 |  |
| `SolarSystemVisibleHeightBounds.md` | 79 | 2026-11-10 | 3 | 0/4 | — | 設計と経過 | 冒頭 |  |
| `StreamingRuntime.md` | 105 | 2026-11-11 | 7 | 0/72 | — | 現行の決まり | 冒頭 | 冒頭に「状態: Experimental」。名前 72 個すべて実在 |
| `StreamingSpike.md` | 167 | 2026-10-19 | 2 | 3/23 | — | 調査・計測 | 冒頭 |  |
| `TerrainTreeMaterialDiagnostics.md` | 55 | 2026-11-10 | 0 | 6/18 | — | 調査・計測 | 冒頭 | 冒頭に「修正候補を限定検証中」 |
| `VersionedConverterIsolation.md` | 107 | 2026-11-10 | 2 | 2/30 | — | 計画・途中 | 冒頭 |  |
| `VirtualGeometryArchitecture.md` | 302 | 2026-11-12 | 0 | 70/198 | — | 計画・途中 | 冒頭 | 2.11 節。計画であり、整理後の名前はまだコードに無い |
| `VirtualGeometryArchiveConnections.md` | 102 | 2026-11-10 | 4 | 1/25 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryCommonClusterContract.md` | 41 | 2026-10-28 | 4 | 2/8 | — | 現行の決まり | 冒頭 |  |
| `VirtualGeometryGeomorphContinuity.md` | 103 | 2026-11-10 | 3 | 1/18 | — | 調査・計測 | 冒頭 |  |
| `VirtualGeometryGpuDrawRecords.md` | 70 | 2026-11-10 | 3 | 0/14 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryGpuGeometryProducer.md` | 76 | 2026-11-10 | 2 | 0/13 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryGpuHeightGeneration.md` | 119 | 2026-11-10 | 3 | 0/14 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryGpuPriority.md` | 71 | 2026-11-10 | 1 | 0/10 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryGpuSelection.md` | 140 | 2026-11-10 | 2 | 0/16 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryGpuSlotLifetime.md` | 121 | 2026-11-10 | 4 | 0/10 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryIndexedTerrain.md` | 210 | 2026-11-10 | 5 | 0/25 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryLodBudget.md` | 32 | 2026-11-10 | 1 | 0/9 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryMigrationOfflineHandoff.md` | 104 | 2026-11-10 | 0 | 0/20 | — | 引き継ぎ | 冒頭 | 2026-10-25 の中断時の受け渡し |
| `VirtualGeometryNaniteMigration.md` | 434 | 2026-11-10 | 12 | 8/83 | — | 設計と経過 | 冒頭 | 多くの VG 文書の親。入口に掲載 |
| `VirtualGeometryNaniteMigration_CodexPrompt.md` | 55 | 2026-11-10 | 0 | 3/61 | — | 引き継ぎ | 冒頭 | 別の AI に貼るための指示文（2026-10-25） |
| `VirtualGeometryNaniteTechniques.md` | 103 | 2026-11-10 | 3 | 12/36 | — | 調査・計測 | 冒頭 | 無い名前は UE5 側の名前 |
| `VirtualGeometryPackedTerrain.md` | 79 | 2026-11-10 | 2 | 0/11 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryRemainingWork.md` | 55 | 2026-10-21 | 2 | 0/23 | — | 作業の台帳 | 冒頭 | 2026-10-20 時点 |
| `VirtualGeometrySelectionRedesign.md` | 68 | 2026-11-10 | 1 | 2/9 | — | 計画・途中 | 冒頭 | 設計メモ |
| `VirtualGeometrySharedVertexConnections.md` | 68 | 2026-11-10 | 2 | 2/19 | — | 設計と経過 | 冒頭 |  |
| `VirtualGeometryTerrainMigration.md` | 125 | 2026-10-21 | 3 | 14/65 | — | 計画・途中 | 冒頭 | 「廃止の対象」に挙げた `PlanetHeightTerrainSource` は今も使われている |
| `VirtualShadowMaps.md` | 105 | 2026-11-12 | 0 | 2/38 | — | 設計と経過 | 冒頭 | 2.11 節。コードは本体にある |

### 4.7 `Docs/SpatialRefactor/`

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `CameraProjectionOwnership.md` | 32 | 2026-09-27 | 3 | — | — | 現行の決まり | 題名 |  |
| `Charter.md` | 131 | 2026-09-27 | 5 | 2/6 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-FinalAudit/Completion.md` | 38 | 2026-09-27 | 2 | 4/11 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-LogicalHierarchyCharacterization/Completion.md` | 53 | 2026-09-27 | 2 | 2/17 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-LogicalHierarchyOwnership/Completion.md` | 56 | 2026-09-27 | 3 | 2/12 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase01/lighting-findings.md` | 70 | 2026-09-27 | 0 | — | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase01/logical-radial-findings.md` | 101 | 2026-09-27 | 0 | 1/46 | 3 | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase02/Completion.md` | 45 | 2026-09-27 | 0 | 3/11 | 1 | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase02/ExecutionTask.md` | 102 | 2026-09-27 | 1 | 3/19 | 5 | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase02/Resume.md` | 29 | 2026-09-27 | 1 | 2/3 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase02/final-review.md` | 85 | 2026-09-27 | 0 | — | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase02/review-before.md` | 48 | 2026-09-27 | 1 | — | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase02/review-resume.md` | 114 | 2026-09-27 | 0 | 0/1 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase03/Completion.md` | 63 | 2026-09-27 | 1 | 1/6 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase03/ExecutionTask.md` | 50 | 2026-09-27 | 1 | 3/14 | 1 | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase04/Completion.md` | 64 | 2026-09-27 | 2 | 0/1 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase04/ExecutionTask.md` | 34 | 2026-09-27 | 0 | 2/4 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-Phase04/projection-review.md` | 75 | 2026-09-27 | 1 | — | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-ProjectionOwnership/Completion.md` | 49 | 2026-09-27 | 3 | — | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-ProxyClassificationOwnership/Completion.md` | 56 | 2026-09-27 | 3 | 2/11 | — | 完了した作業の履歴 | 題名 |  |
| `History/20260927-SettingsAuthoring/Completion.md` | 43 | 2026-09-27 | 3 | 2/10 | — | 完了した作業の履歴 | 題名 |  |
| `LogicalHierarchyOwnership.md` | 42 | 2026-09-27 | 4 | 2/17 | — | 現行の決まり | 題名 |  |
| `NextTask.md` | 33 | 2026-09-27 | 8 | 8/9 | — | 完了した作業の履歴 | 題名 | 完了の宣言と再開の条件 |
| `SettingsAuthoringOwnership.md` | 29 | 2026-10-04 | 3 | 1/20 | — | 現行の決まり | 題名 |  |
| `State.md` | 305 | 2026-10-11 | 11 | 11/89 | — | 完了した作業の履歴 | 題名 | 2026-10 時点の状態の記録 |

### 4.8 `Docs/VerificationArtifacts/`

| ファイル | 行 | 最終コミット | 言及元 | 無い名前 | 無いパス | 区分 | 読んだ範囲 | 気づき |
| --- | ---: | --- | ---: | ---: | ---: | --- | --- | --- |
| `GrassIndirect/20261105-actual-huge16/README.md` | 15 | 2026-11-09 | 0 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `GrassIndirect/20261105-culling-observation08/README.md` | 7 | 2026-11-10 | 0 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `GrassIndirect/20261105-depth-input11/README.md` | 11 | 2026-11-09 | 0 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `GrassIndirect/20261105-direct-clip06-07/README.md` | 14 | 2026-11-10 | 1 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `GrassIndirect/20261105-native-baseline05/README.md` | 14 | 2026-11-10 | 1 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `GrassIndirect/20261105-resource-anchor12/README.md` | 7 | 2026-11-09 | 0 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `ReleaseScope/20261109-signed-package-aa9af167/README.md` | 10 | 2026-11-10 | 0 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SceneBrgColor/20261104-edge13/README.md` | 43 | 2026-11-10 | 1 | — | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SceneBrgColor/20261104-edge28/README.md` | 29 | 2026-11-09 | 0 | 1/4 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SceneBrgColor/20261104-edge31/README.md` | 21 | 2026-11-10 | 0 | 1/4 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SceneBrgColor/20261104-edge34/README.md` | 22 | 2026-11-10 | 0 | 1/4 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SceneBrgColor/20261104/README.md` | 93 | 2026-11-09 | 2 | 3/22 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SceneBrgColor/20261105-product-split-01/README.md` | 43 | 2026-11-10 | 5 | 3/6 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SceneBrgColor/20261106-product-latest-38/README.md` | 30 | 2026-11-10 | 1 | 1/4 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SolarSystem/20261031-progressive-exploration/README.md` | 15 | 2026-11-10 | 1 | 0/2 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SolarSystem/20261101-burst-comparison/README.md` | 15 | 2026-11-10 | 1 | 0/2 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `SolarSystem/20261101-streaming-decision/README.md` | 8 | 2026-11-10 | 2 | 0/4 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `TerrainTree/20261106-authored-layer-51/README.md` | 9 | 2026-11-09 | 1 | 2/2 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `TerrainTree/20261106-mesh-lod-48/README.md` | 15 | 2026-11-09 | 0 | 1/4 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `TerrainTree/20261106-shadow-control-50/README.md` | 15 | 2026-11-09 | 1 | 1/1 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `VirtualGeometry/20261026-archive-grid-comparison/README.md` | 10 | 2026-11-10 | 2 | 0/2 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `VirtualGeometry/20261026-archive-grid-comparison/Report.md` | 112 | 2026-11-10 | 0 | 0/32 | — | 時点の証跡 | 題名 |  |
| `VirtualGeometry/20261026-connected-archives/README.md` | 9 | 2026-11-10 | 1 | 0/2 | — | 時点の証跡 | 題名 | 入口に掲載 |
| `VirtualGeometry/20261026-connected-archives/Report.md` | 106 | 2026-11-10 | 0 | 1/7 | — | 時点の証跡 | 題名 |  |

### 4.9 区分ごとの件数

| 区分 | 件数 |
| --- | ---: |
| 設計と経過 | 57 |
| 現行の決まり | 37 |
| 時点の証跡 | 24 |
| 完了した作業の履歴 | 23 |
| 調査・計測 | 17 |
| 計画・途中 | 16 |
| 現行の手順 | 13 |
| 権利・出典 | 7 |
| 作業の台帳 | 5 |
| 引き継ぎ | 2 |
| **合計** | **201** |

### 4.10 機械的な指標で目立つもの

大きい順（上位 8 件）: `Docs/UserBugHunt.md`（382 KB）、`Docs/Plans/OmniUrp668ReleaseAcceptance.md`（284 KB）、`Docs/CurrentWork.md`（268 KB）、`Docs/Plans/AsteriaNightStreet.md`（201 KB）、`Docs/Verification.md`（163 KB）、`Docs/Plans/CosmicScaleDesign.md`（112 KB）、`Docs/Plans/AsteriaBlackHole.md`（94 KB）、`Docs/RadialGenerator.md`（92 KB）。

`Docs/` の下で、ほかのどの `.md` からも名前を挙げられていないもの（履歴と証跡を除く、21 件）: `Plans/AcceptanceIterationReduction.md`、`Plans/AsteriaStreetKit.md`、`Plans/BackgroundOpsIsolatedRenderAdapter.md`、`Plans/BrgMaterialFollow.md`、`Plans/CodexBackgroundOperations.md`、`Plans/CodexBackgroundOperationsMailboxEnrollment.md`、`Plans/CosmicEventsDesign.md`、`Plans/OmniWindowMenuInventory.md`、`Plans/RadialCoverageExpansion.md`、`Plans/RadialPerspectiveRasterParity.md`、`Plans/SaturnVgPrepassSelection.md`、`Plans/SolarCatalogTreeViewRefactoring.md`、`Plans/SolarCatalogVirtualization.md`、`Plans/TerrainTreeMaterialDiagnostics.md`、`Plans/VirtualGeometryArchitecture.md`、`Plans/VirtualGeometryMigrationOfflineHandoff.md`、`Plans/VirtualGeometryNaniteMigration_CodexPrompt.md`、`Plans/VirtualShadowMaps.md`、`SolarSystemLiveVerification.md`、`refactoring-designs/20261112-1830-shared-lunar-craters.md`、`refactoring-designs/20261114-0100-omni-basics-comparison-scenes.md`。

## 5. Argon の棚卸しとの相違

### 5.1 同じ事実を確認できたもの

| Argon の記述 | この調査の結果 |
| --- | --- |
| `.md` は本体 202 件、区分ごとの件数 | 一致（Git 追跡 201 件＋無視されている 1 件）。Argon の表に漏れ・余分は無い |
| `Docs/Plans/` は 88 件 | 一致 |
| Q95.96／Q1.126、安全域 10,000 m、Smooth Log だけ、廃止した設定 | 一致（2.2・2.3 節） |
| 交点方式・近傍切り出しの実体、Geometry Shader の覆いは撤去 | 一致（2.4 節） |
| 対応する Renderer とビルド対象 | 一致（2.5 節） |
| 指摘 1: `Packaging/README.md` の破損 | 一致（D-03） |
| 指摘 2: デモの配り方の説明が 3 系統 | 事実は一致（D-01）。結論は 5.3 節を参照 |
| 指摘 3: 旧 Galaxy の名残 | 一致（F-02）。行番号 1 か所と、本体に残る Galaxy 名のファイルは 5.2 節 |
| 指摘 4: 入口の索引に載っていない文書 | おおむね一致（D-10） |
| 指摘 5: 呼び名の残り、`CurrentWork.md` 冒頭、`KnownBehaviours.md` | 一致（D-07、F-07、D-08）。行番号は 207 ではなく 208 |
| 指摘 6: `CurrentWork.md`・`UserBugHunt.md` の肥大 | 一致（D-05、4.10 節） |
| 指摘 7: 未コミットの `.md` は 3 件 | 一致。差分は 3 件合わせて 4 行の追加と 3 行の削除 |

### 5.2 Argon の記述が事実と違う、または不正確なもの

| 番号 | Argon の記述 | 事実 | 根拠 |
| --- | --- | --- | --- |
| A-01 | 前提環境は Unity `6000.6.6f1`、Input System `1.20.0` | `6000.6.8f1`、`1.20.1`。入口の文書の古い記述をそのまま写している | 2.1 節 |
| A-02 | `.claude/worktrees/…` は「作業ツリーの古い複製」「残骸」 | Git に登録された作業ツリー。枝のコミット 2 件は別のコミットとして本線に取り込み済み。ほかに 2 つの作業ツリーがあることに触れていない | 1.2 節 |
| A-03 | 各表の「最終更新」 | Git の最終コミット日ではなく、ファイルの更新時刻とみられる。202 件中 119 件が最終コミット日と違う（Argon の方が新しい 47 件、古い 72 件）。ファイルの更新時刻はチェックアウトや改行の変換でも変わるので、「いつ内容が変わったか」の根拠にならない。例: `AI_SYNTAX_RULES.md` は Argon 2026-10-04、最終コミット 2026-08-04 | 第 4 章 |
| A-04 | `Docs/Plans/BackgroundOpsIsolatedRenderAdapter.md` は 224 行 | 113 行（すぐ下の `CodexBackgroundOperations.md` が 225 行なので、取り違えとみられる）。ほかに履歴 2 件が 1 行ずれ | `wc -l` |
| A-05 | 小見出し「(D) …（20ファイル）」「(F) …（17ファイル）」 | 表に並んでいるのは (D) 22 件、(F) 20 件。合計の 88 は合っている | Argon の表を数えた |
| A-06 | `AGENTS.md` の Galaxy は「行 38・66・76…」 | 66 ではなく 67 | `grep -n` |
| A-07 | `DotsRadialDevelopmentSwitch.md` は「設計（未実装・ver0.2 向け）」 | 文書の冒頭は「状態: 実装済み（2026-10-07）」。0.1 の製品で DOTS を対象外にして止めること（これは実装済み）と、開発環境での切替とを混同している。入口の古い説明（F-06）を写したとみられる | F-06 |
| A-08 | `VirtualGeometryArchitecture.md` は「最新かつ重要なアーキテクチャ整理文書」「総合設計」 | 2026-10-21 に合意した**計画**で、整理後の名前の多くはコードに無い。段階 1 は本線に入っていない枝にある | 2.11 節 |
| A-09 | 検証 Scene は「D01〜D07」 | D02〜D07。D01 は `Hub.unity` に改名済み | 2.15 節 |
| A-10 | `VirtualShadowMaps.md` は「実験実装・制限記録」 | コードは本体 `Core` に入っており、配布物に含まれる | 2.11 節 |
| A-11 | 大きいデモは「UPM はサイズ上限が小さいため」`.unitypackage` | 上限 550 MiB はこのプロジェクトが決めた値で、デモを UPM にしたものは約 486 MB でその中に収まっている | 2.7 節 |
| A-12 | 交点方式が使えない環境では「ビルド時に除去」 | Direct3D 11 向けは除去されない（使える判定は Direct3D 12 と Vulkan だけ） | 2.4 節 |
| A-13 | —（取り下げ）文書の冒頭「ステータス: 棚卸し・ユーザー仕様確認完了」 | 調査の時点では、13 項目の裏づけがリポジトリの中に 1 番しか無かったので疑った。その後、利用者本人が 13 項目すべて自分の決定だと答えたので、Argon の記録は正しい | 5.3 節 |

### 5.3 Argon が「利用者が決めた」と記録している 13 項目について

**利用者の回答（2026-11-14、この調査の中で確認）: 13 項目はすべて利用者本人が決めたもの。** 4 つの組（配布・整理の 1・2・3・12、描画の機能の 4・7・8、0.1 の範囲の 5・6・11、先送り・維持の 9・10・13）に分けて「決めていないものはどれか」を尋ね、どの組も「決めていた」「自分で決めた」という回答だった。したがって Argon の第 6 章の 13 項目は確定した決定として扱う。

下の表は、決定を疑うものではなく、**決定どおりに進めるときに、リポジトリの事実とぶつかる点・先に決めておく必要がある点**である。

| Argon の項目 | リポジトリの事実とぶつかる点・補足 |
| --- | --- |
| 1. 大きいデモは `.unitypackage` | `Docs/CurrentWork.md` 915 行に「判断（ユーザー、2026-10-07）」として同じ内容の記録がある。ただしその後に `.zip`（10-08）と UPM の別パッケージ（11-09）が足され、`CHANGELOG.md`・`README.md`・製品 README・配布するサンプルの README は `.zip` と書いている。リリースの道具（`publish_accepted_release.py`）が作るのも `.zip`。`.unitypackage` に統一するなら、文書だけでなくリリースの道具と配布するサンプルの本文も変える必要がある。理由づけ（上限）は A-11 のとおり |
| 2. 旧 Galaxy の整理 | `CurrentWork.md` 30 行の方針と同じ。消す対象に、本体の `Core/Editor/Diagnostics/Galaxy*.cs` と、`Invoke-OmniGalaxyFull.ps1` に `open-galaxy-scene` が含まれることを検査するテスト（`OmniOpenEditorAutomationTests.cs`）が入る。`run-galaxy-interaction-regression-tests` の名前を変えるなら、`AGENTS.md` 77 行と許可リストも同時に変わる |
| 3. 履歴・完了文書を統合して削除 | U-06 のとおり、交点方式・近傍切り出し・Logical の Timeline・正解の見本の仕様は、いま `Docs/refactoring-designs/` にしか書かれていない。先に正本へ移さないと、仕様の記述そのものが作業ツリーから消える。`Docs/VerificationArtifacts/` には `.md` 以外の証跡（`.json` など）もあり、`Distribution/README.md` や受入の台帳がリンクしている。共通規約（`AI_RULES.md` の「文書の置き換え」）は「監査・復旧に必要な証跡…は先に保全する」としている |
| 4. 長い三角形は Direct3D 12・Vulkan で完了、ほかは既知の挙動に書く | コードの判定と合う。`KnownBehaviours.md` はまだその内容になっていない（D-08）。Direct3D 11 の扱いは決まっていない（2.4 節） |
| 5. Logical の Timeline は段 7 まで実施 | 現状は段 6.5 が未実装（2.13 節） |
| 6. 公開デモは 3 つ。Asteria と Moon は非公開 | Asteria は `Development` の下で配布に入らない。Moon は `Demos` の下にあり、Scene（`Moon.unity`・`Moon2.unity`）ごと配布物に入る（2.14 節）。「非公開」にするなら Scene を外すか、入ることを認めるかの整理が要る |
| 7. VSM を 0.1 の正式機能にする | コードはすでに本体にある。製品文書に説明が無く、設計文書は未了の項目を挙げている（2.11 節） |
| 8. VG を 0.1 の正式機能にする | いまの置き場所は `Assets/Omni/Experimental/VirtualGeometry/`、名前空間も `Omni.Experimental.VirtualGeometry`。本体パッケージには入らず、デモ側の配布定義に入る。「正式」にするなら、置き場所・名前・どのパッケージに入れるかを決める必要がある。整理の計画（`VirtualGeometryArchitecture.md`）の段階 1 は本線に無い |
| 9. 版ごとの変換器の分離は 0.2 以降 | すでに本体に一部入っている（U-05）。`AGENTS.md` の受入の決まり（`-Profile UnityUpgrade` で「変換器の自動選択とコンパイル境界を確認」）もこの仕組みを前提にしている。「0.2 に回す」なら、入っている分を残すのか外すのかが未定 |
| 10. Quick Start はコミット済みの資産を正とする | 確かめていない |
| 11. Grass の間接描画を 0.1 の完了対象に含める | 対象の Grass はこのリポジトリの外（SampleProjects）。接続用の `Tools/NativeDrawAdapters/Grass/` は `.gitignore` で無視されるローカル専用の場所。0.1 に含めるなら、追跡する場所へ移す必要がある |
| 12. 作業ツリーと用途不明フォルダの削除 | 1.2・1.3 節。作業ツリーは `git worktree remove` で外す。外にある 2 つ（`OmniRadialProbe`・`OmniVgArch`）は対象に入っていない |
| 13. DOTS は 0.1 では止める。開発基盤の文書は残す | 普遍条件 25 行と合う |

## 6. 利用者の判断が要ること・確かめられなかったこと

### 6.1 利用者の判断が要ること

13 項目の決定そのものは確定した（5.3 節）。残っているのは、決定に含まれていない細部と、この調査で新しく見つかった点である。

| 番号 | 判断が要ること | 関係する節 |
| --- | --- | --- |
| Q-01 | （決定済み、2026-11-14）大きいデモは `.unitypackage` で配る。**`.zip` を作る道具は要らない**（`publish_accepted_release.py` のデモの部分、`build_packages.py demo`、`packages.json` の `demo` と `demoZipMaxBytes`、関係する文書の記述が外す対象）。残る判断は、UPM の別パッケージ（`demo-samples`）を外すかどうか。利用者から「`demo-samples` とは何か」と聞かれたので、2026-11-14 に説明した（下の「Q-01 の `demo-samples` とは」） | 2.7、D-01、5.3 の 1 |
| Q-02 | （決定済み、2026-11-14）前提の版を `6000.6.8f1`・Input System `1.20.1` に書き直し、変換保証表を 6.8f1 で作り直す。実施済み（文書 6 件を書き直し、保証表を 6.8f1 で作り直した。`Docs/CurrentWork.md` の「Unity 6000.6.8f1 を前提にする」） | 2.1、F-01、U-03 |
| Q-03 | （解決）Argon が記録した 13 項目は、すべて利用者本人の決定（2026-11-14 に確認） | 5.3 |
| Q-04 | （決定済み、2026-11-14）VG（と、VG が頼る Streaming）を **0.1 の前に Core へ入れる**。製品の文書に「VG の API は変わることがある」と書く。名前の整理（約 70 個）を 0.1 の前に終えることは求めない、と読んだ（この読み方は確認していない）。**2026-11-14 に移した**（`Assets/Omni/Core/VirtualGeometry`・`Assets/Omni/Core/Streaming`、asmdef は `Omni.VirtualGeometry.*`。`Docs/Plans/VirtualGeometryArchitecture.md` の「Core への移動」）。**2026-11-17 に取り消した**: 本体は小さく保ち、VG・Streaming・VO・木と草は `Assets/Omni/Experimental` の試験段階の部品に戻した（配布と版は 1 つのまま。`Docs/Architecture.md` の「層と組み合わせ」） | 2.11、5.3 の 7・8 |
| Q-05 | （決定済み、2026-11-14）`Moon` の Scene は配布物から**外さない**。あわせて、背景に星を表示する。周回の視点は、地面だけで画面が埋まらず、少しは地平線（と空）が見えるようにする（実施済み。あわせて周回を Logical の Timeline へ移し、HUD を PanelRenderer にした。`Docs/Plans/MoonDesign.md` の「星空・地平線・Timeline・HUD」） | 2.14、5.3 の 6 |
| Q-06 | （決定済み、2026-11-14）交点方式は **Direct3D 12**。Direct3D 11 は対象にしない（いま build に残している Direct3D 11 向けの variant が外す対象）。**Vulkan は、Direct3D 12 と同じく交点方式が動くなら対応する**。いまのコードは Vulkan も使える側に数えているが、Vulkan の Player で交点方式が実際に動くかは確かめていない | 2.4、U-02 |
| Q-07 | （決定済み、2026-11-14）すでに本体に入っている版ごとの変換器の部品は**残す**。外す理由は見つからなかった（下の「Q-07 の根拠」） | U-05、5.3 の 9 |
| Q-08 | （実施済み、2026-11-14）枝 `vg-arch-stage1` を本線 `0.1.0` へ取り込んだ（コミット `a7298bd2c`。経過は下の「Q-08 の結果」）。作業ツリー 3 つと枝そのものは消していない | 1.2、U-04 |

**Q-01 の `demo-samples` とは**: デモ（EarthToMoon、SolarSystem、CosmicScale など `Assets/Omni/Demos` の全部）を、VG・Streaming・Exploration の部品と一緒に、UPM のパッケージ（`com.omni.rendering.demo-samples`、`.tgz`）にしたもの。Omni 本体を入れたプロジェクトで Package Manager から入れ、Samples タブから自分のプロジェクトへ取り込む。作り方は `build_packages.py demo-samples`、中身の定義は `packages.json` の `demoSample`。実測は約 486 MB で、静的な検査と、空のプロジェクトへの取り込みとコンパイルまでは確かめてある（`Distribution/README.md`）。決めた正式の配り方（`.unitypackage`、2.7 節の C）と役割が重なる。外せば、配り方は Core（`.tgz`）、Quick Start（`.tgz`）、デモ（`.unitypackage`）の 3 つになる。


**Q-04 への意見（VG を Core に入れてよいか）**: 入れてよい。ただし組み立ての単位（asmdef）は分けたままにする。

- 入れてよい根拠（確認済）: VG の本体（`Omni.Experimental.VirtualGeometry.Runtime`）が頼っているのは Core の `Radial.Runtime` と Unity のパッケージだけで、Core の側は VG を使っていない（一方通行）。VG はすでに Core にある VSM を使っている。公開する 3 つのデモはどれも VG が無いと動かない。VG が要る Unity のパッケージ（Visual Effect Graph、Burst、Collections）は、Core がすでに頼っているか、URP 経由で入る。
- 一緒に動かすもの: VG の Streaming の部分（`Omni.Experimental.VirtualGeometry.Streaming`）は `Experimental/Streaming` の 3 つの asmdef に頼っているので、Streaming も一緒に入れる必要がある。テストと計測台は `Development/VirtualGeometry` のままでよい。
- 注意点: 名前空間が揃っていない（`VirtualizedGeometry`、`VirtualGeometry.World`、`Omni.VirtualObject`、`VirtualGeometry.Streaming`）。全体整理の計画（`Docs/Plans/VirtualGeometryArchitecture.md`）は段階 1 までしか済んでおらず、この先で約 70 個の名前を変える予定になっている。正式機能として出すなら、名前の整理を 0.1 の前に済ませるか、「VG の API は変わることがある」と製品の文書に書くかを決める必要がある。製品に同梱する文書には、いま VG の説明が無い。
- 置き場所を動かす作業（`Experimental/VirtualGeometry` → `Core` の下、`packages.json` の `core.roots` と `demoSample.supportRoots` の書き換え）は、名前の整理と同じ時期にまとめるのが手戻りが少ない。

**Q-07 の根拠（版ごとの変換器を外す理由はあるか）**: 無い。外すと変換器が動かなくなる。

- `Assets/Omni/Core/Editor/Manager/Radial/6.6.8f1/` には、変換器の本体そのもの（`OmniShaderPatcher.cs` 1,551 行、`OmniFixedFunctionShaderConversion.cs` 963 行、`RadialPipelineProfile.cs`、`VersionedShaderConverter.cs`）が入っている。同じファイルはほかの場所に無い。
- `Assets/Omni/Core/Editor/VersionedConversion/` は `Omni.Manager` の asmdef が参照しており、`OmniShaderGenerator`・`OmniMaterialScanner`・`OmniShaderPipelineValidator` などが使っている。
- 残す場合に直すのは文書だけ: 説明が `Docs/Plans/VersionedConverterIsolation.md` にしか無く、同文書は入っている部品を「未認定の候補」と呼び、前提の版も古い（U-05）。

**Q-08 の結果（枝の取り込み）**:

- 枝は 2026-10-21 に本線から分かれ、その後に本線側で VG を変えたコミットが 31 件あった。そのまま取り込むと 10 ファイルが食い違い、食い違わなかった箇所でも、枝が消した・名前を変えた部品を本線の新しいコードが使っていた。別フォルダ（`G:/Unity/6.6/OmniVgArch`、枝 `merge/vg-arch-stage1`）で合わせてから、本線を早送りで進めた。
- 合わせ方は `Docs/Plans/VirtualGeometryArchitecture.md` の「本線への取り込み（2026-11-14）」に書いた。要点は、本線の動作は変えないこと、枝が「使われていない」として消した部品のうち本線が後から使い始めたもの（`SkipDraw`、`OnCellDrawn`、`RequestRegeneration`、`MoonDefinition.DrawSlots`）は残したこと。
- 確かめたこと: Unity を使わない C# のコンパイル（エラー 0）、開いている Editor でのコンパイル成功、VG の EditMode テスト 983 件中 982 件合格・不合格 0・対象外 1。
- 確かめていないこと: Windows と WebGPU の Player の受入、デモの Play。
- 作業ツリーの今の状態: `OmniVgArch` は枝 `merge/vg-arch-stage1`（本線の先頭と同じコミット）に切り替えてある。枝 `vg-arch-stage1` は残っている（取り込み済み）。`.claude/worktrees/dazzling-shirley-975c39` と `OmniRadialProbe` は触っていない（中身は本線に入っている、1.2 節）。
- 取り込みの後に見たこと: VG のテストを流している間（20:41 ごろ）に、作業フォルダで未コミットだった Oasis・Terminal の材質 37 個が、コミット済みの内容に戻った。取り込み（早送り）が触るファイルではない。Editor の記録では、外から書き換えられたファイルとして読み込み直されている。誰が戻したかは特定していない（同じ作業フォルダで別のセッションがコミットを続けていた）。


### 6.2 この調査で確かめていないこと

- テスト・Unity Editor・Player は動かしていない。「文書の決まりどおりに動くか」は判定していない。
- 中身を読んだ文書は一部だけ。第 4 章の「読んだ範囲」が「題名」「冒頭」の行（201 件中 182 件。全文 10 件、一部 9 件）は、機械的な指標と題名・冒頭 2 行だけで区分している。とくに `Docs/Plans/` の個々の設計が実装と合っているかは見ていない。
- `Docs/Verification.md`（579 行）と `Docs/RadialGenerator.md`（307 行）は、見出しと検索に当たった箇所しか読んでいない。変換保証の決まりと Gate の一覧の中身は未確認。
- `Docs/CurrentWork.md` の 90 項目それぞれが、いま本当に未解決か解決済みかは見ていない（見出しの印だけを数えた）。
- 遠くの光、Scene View・Picking・BRG、Streaming は、名前の実在だけを確かめた。
- `Tools/` はほとんどが Git の追跡外で、ディスクにあるかどうかだけを見た。別の PC やクリーンな取得では無い。
- 外にある作業ツリー 2 つの中身。
- `Assets/Radial`（生成物）と `TestResults/`（実行結果）は見ていない。

### 6.3 再現に使ったもの

機械的な集計は、次のスクリプトと結果を `D:\CodexTemp\OmniMdInventory\` に残してある（一時置き場なので、要るなら別の場所へ移すこと）。

- `scan.py` → `scan.json`・`scan.tsv`: リンク切れ、実在しないパス、コードに無い識別子。
- `meta.tsv`: 行数、大きさ、最終コミット日、未コミットの変更。
- `ledger.py`: 第 4 章の表の生成と、Argon の表との行数・日付の比較。
