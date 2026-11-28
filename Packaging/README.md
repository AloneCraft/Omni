# Packaging

Omni の配布物（GitHub Releases 用）を作り、検査するスクリプトです。Release は手元で `publish_accepted_release.py` が作り、CI（`.github/workflows/release.yml`）はタグなどの検査だけを行います。Python 3.9 以降の標準ライブラリだけで動きます（Windows、Linux）。

## 配布物

| 配布物 | 中身 | 作るもの |
| --- | --- | --- |
| `Omni-<ver>.tgz` | **Core**。UPM パッケージ `com.omni.rendering`（`Assets/Omni/Core` の `Runtime`、`Editor`、`Converter`、`Localization~`、`Documentation`、`RadialDiagnostics`、`Verification`） | `build_packages.py core` |
| `Omni.Experimental-<ver>.tgz` | **Experimental**。UPM パッケージ `com.omni.rendering.experimental`（正式サポート外）。Core と同じバージョンに依存し、`Assets/Omni/Experimental/Core` の仕組み（Exploration、Nature、PcgWfc、VirtualGeometry、VirtualObject）と、`Samples~/Void`・`Samples~/Dots`（デモ）を持つ。`Experimental/Development` は入れない。Entities 系は無くてもコンパイルエラーにならない（asmdef の `versionDefines` と `defineConstraints`） | `build_packages.py experimental` |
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
- デモの資産を使う検証 Scene を、Core では代わりの Scene に差し替える仕組み（`packages.json` の `standIns`）は、いまは差し替える Scene が無く空。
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

Unity 6.3 以降の Package Manager は、tarball パッケージの署名を確認する。署名の無い `.tgz` には警告（Signature Missing）が出る。本体だけが必要な場合は `Window > Omni Development > Export Omni Core (Signed UPM)`、デモも必要な場合は `Export Omni Package (UPM + Demos)` を使う。どちらも本体に同じ方法で署名する（`Client.Pack`）。

- **組織ID**: このディレクトリの `packages.json` の `signingOrganizationId`（Unity Cloud Dashboard の Organization ID）。署名する組織を変えるときは、この1行だけを変える。メニューは、毎回その値と置き場所をログに出し、前回の署名と組織が違うときは確認する。
- **前提**: Unity Hub から起動した Editor に、その組織のメンバーとしてサインインしていること。Hub を使わないバッチの Editor には、署名に要る UPM のトークンが無いので署名できない（自動化コマンド `export-omni-package` は、これまでどおり**署名しない**。結果の末尾が `signed=false`）。
- **CLI で Core のみ署名**: Hub から対象プロジェクトを開き、同じチェックアウトで `pwsh -File .\Packaging\Export-OmniSignedCore.ps1` を実行する。認証済み Editor が署名し、署名済み tgz・マニフェストのパスと SHA-256 を CLI に返す。出力は `TestResults/Distribution/cli/<要求ID>/` に分離する。認証がない場合、既定出力先に保存された前回の署名組織と異なる場合、署名中の場合はエラーで返る。CLI は既定で900秒応答を待つ。待ち時間を超えても Editor が受理した署名は継続し得るため、再実行前にエラーに示される要求IDの応答と出力を確認する。
- **メニューから実行したとき**: 署名に失敗すると今回の出力を削除し、理由と対処をログとダイアログに表示する。成功するとエクスプローラーが署名済み tgz を選択し、ダイアログとコンソールに出力先を表示する。
- **出力**: メニューの出力先は `TestResults/Distribution/`。メニューと CLI のどちらも、署名済みを `com.omni.rendering-<ver>.tgz`、照合用の署名前ファイルを `….unsigned.tgz` として保存する。`Omni-<ver>.package-manifest.json` に `signed`、`signingOrganizationId`、`unsignedPackageSha256` が入り、`packageSha256` は署名後の値になる。
- **署名後の検証**: 署名した tgz の全ファイルの内容（sha256）が、署名前と一致し、署名のファイル（`.attestation.p7m`）がちょうど1つ増えただけであることを確かめる。`Samples~` や `Localization~` などが落ちていれば失敗にする。例外は `package.json` だけで、`Client.Pack` が整形し直したうえで、最上位の末尾に git の情報（`repository` の `url`・`type`・`revision`。プロジェクトの git から Unity が自動で付ける）を足す（2026-10-13 実測）。この「整形し直しと末尾への追加」だけを許し、既存の値の変更・削除や途中への挿入は失敗にする。署名に失敗した tgz は `Temp/OmniSign/last-rejected-signed.tgz` に残る（原因の調査用）。
- **署名したら**: Package Manager の作成者欄に、組織名が出る（`package.json` には個人名を入れない: `author` は禁止）。
- **Release へ載せる Core**: 受入に合格した署名済み出力そのもの。`Distribution/<ver>/` に置き（git に入れない）、下の「リリースの手順」で手元から載せる（2026-11-07 決定）。

## Unity での検査

Unity を使う検査は、配布物を実際にプロジェクトへ入れて、`Packaging/unity-validation` の EditMode テストを走らせる。

```bash
python Packaging/make_validation_project.py packages --dist dist --version 0.1.0 --out work/validate-packages
Unity -batchmode -projectPath work/validate-packages -runTests -testPlatform EditMode \
      -assemblyNames Omni.PackageValidation.Tests -testResults work/result.xml
```

- `packages`: 空のプロジェクトに Core と Experimental と Samples の `.tgz` を `file:` 依存で入れる（`Add package from tarball` と同じ解決）。テストは、コンパイルエラーが無いこと、Package Manager が `com.omni.rendering` をバージョンつきで認識すること、Omni のアセンブリが読み込めること、Hub の Scene が開けること、開発メニュー（`Window/Omni Development/`）が登録されていないこと（`DevelopmentMenusAreNotRegistered`）、Samples の依存と一覧、`Quick Start` の取り込みを確かめる。
- `demo`: `Omni.Demo-<ver>.zip` を展開したプロジェクトを開き、デモの S## リリースの手順

CI では Core を作らない。配る Core は、受入に合格した署名済みの tgz そのものである（作り直すと受入の証拠と別のファイルになる）。

1. 署名済みの tgz、書き出しの記録、受取証を `Distribution/<ver>/` に置き、正式受入とリリース判定まで済ませる（[Docs/CoreAcceptance.md](../Docs/CoreAcceptance.md)）。
2. 受取証のコミットから Core の元ファイル（`Assets/Omni/Core`、`Packaging/packages.json`）を変えていないコミットにタグを付けて push する。CI（`.github/workflows/release.yml`）がタグ・Unity の版・CHANGELOG・Packaging の単体テストを検査する。
3. 手元で `python -B Packaging/publish_accepted_release.py --tag v<ver> --scope <scope.json> --results <results> --catalog <コーパスの samples.json>` を実行する（何もアップロードしない試運転）。
   - リリース判定（`verdict.py`）が releasable でなければ止まる。
   - タグと受取証のコミットで Core の元ファイルが違えば止まる。
   - タグを別の場所へ `git worktree` で取り出し（LFS は手元のキャッシュから `Assets/Omni/**`）、Samples と Demo を作る。Demo には受入品の Core を入れる。
   - `validate_packages.py` で3つを検査し、`SHA256SUMS.txt` と説明文を作る。
4. 同じ命令に `--create-draft` を付けると、下書きの Release を作って4つのファイルを載せる。GitHub で中身を確かめる。
5. `--publish` を付けると、下書きのファイルが手元で組んだものと一致することを確かめてから公開する。

`validate-unity`（Unity での CI 検査）は行わない。Unity での確認は、受入の clean import（R10）と UI の1回確認（R11）で行う。説明文の「Validation」はその前提で書く。

 Release ができる（不要なら Releases から削除する）。

### Secrets

Unity のライセンスは Secrets に置く（コミットしない）。`UNITY_LICENSE`（Personal の `.ulf`）または `UNITY_SERIAL`（Plus／Pro）と、`UNITY_EMAIL`、`UNITY_PASSWORD`。値はログへ出さず、環境変数でだけ渡す。

## Asset Store へ移すとき

- `Packaging/packages.json` の `core` の収録範囲が、そのまま Asset Store 用の `.unitypackage` の元になる（パッケージ名・`package.json` の形はそのまま使える）。
- Asset Store 用と別配布サンプルを分ける場合は、`samples`／`demo` の収録定義に加え、コード・アセンブリ・素材・ライセンスの依存関係を整理する。`Samples~` に置くだけではパッケージから分離されない。別配布サンプルは Omni 導入済みプロジェクトへの追加と実動作を確認する。現行 Demo の切り分けと依存関係の検証は未完了である（[配布方針](../Distribution/README.md)）。
- Asset Store の審査は、外部由来の資産と Unity の同梱サンプルを嫌う。`validate_packages.py` と `OmniDistributionPackageBuilder` は、取り込んだサンプルの複製・個人名・外部の資産を検査している。
