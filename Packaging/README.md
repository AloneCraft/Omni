# Packaging

Omni の配布物（GitHub Releases 用）を作り、検査するスクリプトです。GitHub Actions（`.github/workflows/release.yml`）もローカルも、同じスクリプトを使います。Python 3.9 以降の標準ライブラリだけで動きます（Windows、Linux）。

## 配布物

| 配布物 | 中身 | 作るもの |
| --- | --- | --- |
| `Omni-<ver>.tgz` | **Core**。UPM パッケージ `com.omni.rendering`（`Assets/Omni/Core` の `Runtime`、`Editor`、`Converter`、`Resources`、`Localization~`、`Documentation`、`Radial/Diagnostics`、`Verification`） | `build_packages.py core` |
| `Omni.Samples-<ver>.tgz` | **Samples**。UPM パッケージ `com.omni.rendering.samples`。Core と同じバージョンに依存し、`Samples~/QuickStart` を持つ（Package Manager の Samples タブで取り込む） | `build_packages.py samples` |
| `Omni.Demo-<ver>.zip` | **デモのプロジェクト**。`Assets/Samples/Omni/<ver>/Demos`（EarthToMoon、SolarSystem、CosmicScale）、`Packages`（Core の `.tgz` を同梱して `file:` で参照）、`ProjectSettings`（URP の設定） | `build_packages.py demo` |

構成の理由:

- Core に Samples を入れない: Samples は Core と別のバージョンで更新できる。Core は Asset Store 版にもそのまま使える（Samples とデモは、Asset Store では別の形で出せる）。
- デモを UPM にしない: 約 480 MB あり、Scene・シェーダー・設定をそろえた「プロジェクト」として開けることが目的のため。
- Unity Package Manager は `https` の `.tgz` を manifest に書いて入れられない（`file:` かレジストリか Git のみ）。そのため、Release からダウンロードして `Add package from tarball` で入れる。デモのプロジェクトは `.tgz` を `Packages` に同梱している。

## 設計の元

- `packages.json`: パッケージ名、収録範囲、依存、対応する Unity の最低版、禁止するパス、サイズの上限。**配布物の定義はここだけ**に置く。バージョンはここに書かない。
- バージョンは **Git のタグだけ**から決まる（`v0.1.0` → `0.1.0`）。`package.json` の version、ファイル名、Release の版が全てこれに一致する。タグの形式が違えば失敗する。
- 依存のバージョンは、リポジトリの `Packages/manifest.json` から取る。
- 対応する Unity の最低版（`package.json` の `unity`／`unityRelease`）は、`packages.json` の `minimumUnity`（例: `6000.6.0f1` → `6000.6`／`0f1`）だけで決まり、開発環境の `ProjectSettings/ProjectVersion.txt` を上げても変わらない（無い・形式が違えば失敗する）。デモのプロジェクトの版と Unity での検査の版は、開発環境の `ProjectVersion.txt` に従う。
- 本文の読み替え: デモの全ての本文と、本体の文書・保存された資産パスの `Assets/Omni/Demos` は取り込み先へ、`Assets/Omni/Core` は `Packages/com.omni.rendering` へ変える。本体の C#・シェーダーは置き場所に依存しない書き方（`OmniProductPaths`、相対 include）にしてあるので触らない。
- デモの資産を使う検証 Scene（`MoonSurfaceVerification`）は、Core では `Assets/Omni/Development/Distribution/PackageStandIns` の代わりの Scene に差し替える（GUID は本体のまま）。代わりの Scene と Quick Start は、Unity で `build-package-sample-scenes`（`OmniPackageSampleBuilder`）が作る。
- 開発メニュー: Core とデモの `Window/Omni Development/...` の `[MenuItem]` は `#if OMNI_DEVELOPMENT` の中で登録する。シンボルは開発プロジェクトの ProjectSettings（Scripting Define Symbols の `Standalone` と `WebGL`）だけが定義するので、配布の Core とデモのプロジェクトでは利用者のメニューに出ない（コードは配布に残る）。`validate_packages.py` が配布物の C# を、`Packaging/tests` が `Assets/Omni` の元ソースを検査し、Unity での検査が導入したプロジェクトの登録を確かめる。
- 出力は再現できる（時刻・所有者を固定）。同じ入力から同じバイト列ができる。

## ローカルで作る

```bash
git lfs pull --include="Assets/Omni/**"           # Git LFS の実体が必要（ポインタが残っていると失敗する）
python Packaging/build_packages.py all --version 0.1.0 --out dist
python Packaging/validate_packages.py --dir dist --version 0.1.0
python -m unittest discover -s Packaging/tests
```

`--tag v0.1.0` でも指定できる（Actions は `GITHUB_REF_NAME` を使う）。Unity エディターの中から作る場合は、メニュー `Window > Omni Development > Export Omni Package (UPM + Demos)` が同じ収録範囲を書き出す（Unity の AssetDatabase で依存の閉包も検査する。`Assets/Omni/Development/Tools/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs`）。

## 署名（Package Manager の「Signature Missing」を消す）

Unity 6.3 以降の Package Manager は、tarball パッケージの署名を確認する。署名の無い `.tgz` には警告（Signature Missing）が出る。署名は、メニュー `Window > Omni Development > Export Omni Package (UPM + Demos)` が、本体の tgz に付ける（`Client.Pack`）。

- **組織ID**: このディレクトリの `packages.json` の `signingOrganizationId`（Unity Cloud Dashboard の Organization ID）。署名する組織を変えるときは、この1行だけを変える。メニューは、毎回その値と置き場所をログに出し、前回の署名と組織が違うときは確認する。
- **前提**: Unity Hub から起動した Editor に、その組織のメンバーとしてサインインしていること。Hub を使わないバッチの Editor には、署名に要る UPM のトークンが無いので署名できない（自動化コマンド `export-omni-package` は、これまでどおり**署名しない**。結果の末尾が `signed=false`）。
- **署名できなかったとき**: tgz・デモ・マニフェストの出力を**全て消して**エラーにする（理由と対処はログとダイアログに出る）。
- **成功したとき**: 出力先と署名の結果を示すダイアログが出る（「出力先のフォルダを開く」で Explorer が開く）。コンソールにも `Omni package signed: … signed=true org=…` を出す。
- **出力**: 署名した tgz が `TestResults/Distribution/com.omni.rendering-<ver>.tgz`、署名前の tgz が同じ場所の `….unsigned.tgz`。`Omni-<ver>.package-manifest.json` に `signed`、`signingOrganizationId`、`unsignedPackageSha256` が入り、`packageSha256` は署名後の値になる。
- **署名後の検証**: 署名した tgz の全ファイルの内容（sha256）が、署名前と一致し、署名のファイル（`.attestation.p7m`）がちょうど1つ増えただけであることを確かめる。`Samples~` や `Localization~` などが落ちていれば失敗にする。例外は `package.json` だけで、`Client.Pack` が整形し直したうえで、最上位の末尾に git の情報（`repository` の `url`・`type`・`revision`。プロジェクトの git から Unity が自動で付ける）を足す（2026-10-13 実測）。この「整形し直しと末尾への追加」だけを許し、既存の値の変更・削除や途中への挿入は失敗にする。署名に失敗した tgz は `Temp/OmniSign/last-rejected-signed.tgz` に残る（原因の調査用）。
- **署名したら**: Package Manager の作成者欄に、組織名が出る（`package.json` には個人名を入れない: `author` は禁止）。
- **GitHub Actions のリリース**（Python 製）は署名しない。署名つきを Release へ載せる場合は、メニューの出力を使う（別の判断事項）。

## Unity での検査

Unity を使う検査は、配布物を実際にプロジェクトへ入れて、`Packaging/unity-validation` の EditMode テストを走らせる。

```bash
python Packaging/make_validation_project.py packages --dist dist --version 0.1.0 --out work/validate-packages
Unity -batchmode -projectPath work/validate-packages -runTests -testPlatform EditMode \
      -assemblyNames Omni.PackageValidation.Tests -testResults work/result.xml
```

- `packages`: 空のプロジェクトに Core と Samples の `.tgz` を `file:` 依存で入れる（`Add package from tarball` と同じ解決）。テストは、コンパイルエラーが無いこと、Package Manager が `com.omni.rendering` をバージョンつきで認識すること、Omni のアセンブリが読み込めること、Hub の Scene が開けること、開発メニュー（`Window/Omni Development/`）が登録されていないこと（`DevelopmentMenusAreNotRegistered`）、Samples の依存と一覧、`Quick Start` の取り込みを確かめる。
- `demo`: `Omni.Demo-<ver>.zip` を展開したプロジェクトを開き、デモの Scene が missing script なしで開けることを確かめる。

## GitHub Actions

タグ（`v*`）の push だけで動く。

```
validate ─ build ─┬─ validate-static ─┐
                  └─ validate-unity ──┴─ release（タグの push のときだけ）
```

- `validate`: タグの形式、Unity のバージョン（最低版が開発環境の版より新しくないこと）、正式版なら CHANGELOG の節、同じタグの Release が無いこと、Packaging の単体テスト。
- `build`: Git LFS は `Assets/Omni/**` だけを取り（帯域の節約）、`build_packages.py all` で3つを作る。
- `validate-static`: `validate_packages.py`（構造、JSON、名前とバージョンの一致、禁止パス、LFS ポインタ、個人名、`.meta` と GUID、asmdef の参照、開発メニューが `#if OMNI_DEVELOPMENT` の外で登録されていないこと、Samples の依存、デモが Unity プロジェクトの形であること）。
- `validate-unity`: 上の「Unity での検査」を `game-ci/unity-test-runner` で `packages` と `demo` の2つ実行する。ライセンスの Secrets がある場合だけ実行し（ある場合は必須）、無い場合は行わずに、Release の説明に「CI の Unity 検査は省略した」と明記する。
- `release`: すべて通ったときだけ、下書きの Release に全ての配布物を載せてから公開する。失敗したら下書きを消す（空の Release を残さない）。権限 `contents: write` はこの job だけ。

`workflow_dispatch`（手動）は配布物を作って検査するだけで、Release は作らない。試験用のタグ（例: `v0.0.0-test`）で動かすと、プレリリースの Release ができる（不要なら Releases から削除する）。

### Secrets

Unity のライセンスは Secrets に置く（コミットしない）。`UNITY_LICENSE`（Personal の `.ulf`）または `UNITY_SERIAL`（Plus／Pro）と、`UNITY_EMAIL`、`UNITY_PASSWORD`。値はログへ出さず、環境変数でだけ渡す。

## Asset Store へ移すとき

- `Packaging/packages.json` の `core` の収録範囲が、そのまま Asset Store 用の `.unitypackage` の元になる（パッケージ名・`package.json` の形はそのまま使える）。
- Asset Store では Samples とデモを別の配布物にする場合、`samples`／`demo` の定義を変えるだけで済む。
- Asset Store の審査は、外部由来の資産と Unity の同梱サンプルを嫌う。`validate_packages.py` と `OmniDistributionPackageBuilder` は、取り込んだサンプルの複製・個人名・外部の資産を検査している。
