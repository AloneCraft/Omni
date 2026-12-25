# Packaging

Omni の配布物（GitHub Releases 用）を作り、検査するツールです。Release は手元で `publish_accepted_release.py` が作ります。Core の未署名パッケージ、Timeline、Experimental、旧 Samples の生成、タグ検査、リリース説明文、Unity 検証プロジェクトの準備には .NET 10 の Developer CLI を使います。

## 配布物

| ファイル | 用途 |
| --- | --- |
| `Omni-<ver>.tgz` | 標準 Camera 用 Core と Quick Start。本体単独の検証プロジェクトは `release prepare-validation core` で作る。 |
| `Omni.Timeline-<ver>.tgz` | 同じ版の Core と Unity Timeline に依存する正式な任意連携。 |
| `Omni-Demos-<ver>.unitypackage` | 既存プロジェクトへ大型シーンを追加する。配布元の GUID と非商用ライセンスを保持。 |
| `Omni.Experimental-<ver>.tgz` | 任意の実験的機能。 |
| `Omni.Samples-<ver>.tgz`、`Omni.Demo-<ver>.zip` | 従来のサンプル取得方法。比較シーンは Core からも取り込める。 |

Unity Editor と Python の各書き出し物の対象を照合する。利用者向けの手順は [インストール](../Documentation/ja/01_QuickStart/install.md)、対応系列と受入は [Core の受入](../DevelopmentDocs/CoreAcceptance.md)を参照。

## 設計の元

- `packages.json`: パッケージ名、収録範囲、依存、対応する Unity の最低版、禁止するパス、サイズの上限。**配布物の定義はここだけ**に置く。バージョンはここに書かない。
- バージョンは **Git のタグだけ**から決まる（`v0.1.0` → `0.1.0`）。`package.json` の version、ファイル名、Release の版が全てこれに一致する。タグの形式が違えば失敗する。
- 依存のバージョンは、リポジトリの `Packages/manifest.json` から取る。
- 対応する Unity の最低版（`package.json` の `unity`／`unityRelease`）は、`packages.json` の `minimumUnity`（例: `6000.6.0f1` → `6000.6`／`0f1`）だけで決まり、開発環境の `ProjectSettings/ProjectVersion.txt` を上げても変わらない（無い・形式が違えば失敗する）。デモのプロジェクトの版と Unity での検査の版は、開発環境の `ProjectVersion.txt` に従う。
- 本文の読み替え: デモの全ての本文と、本体の文書・保存された資産パスの `Assets/Omni/Demos` は取り込み先へ、`Assets/Omni/Core` は `Packages/com.alonecraft.omni` へ変える。本体の C#・シェーダーは置き場所に依存しない書き方（`OmniProductPaths`、相対 include）にしてあるので触らない。
- デモの資産を使う検証 Scene を、Core では代わりの Scene に差し替える仕組み（`packages.json` の `standIns`）は、いまは差し替える Scene が無く空。
- 開発ウィンドウは配布範囲外の `Assets/Developer/Editor` に置く。`Window → Omni Developer` は開発プロジェクトでの再表示用。個別の開発操作はウィンドウの各タブから呼び出す。導入試験では配布先の Editor に開発メニューが登録されていないことを確認する。
- 出力は再現できる（時刻・所有者を固定）。同じ入力から同じバイト列ができる。

## ローカルで作る

```bash
git lfs pull --include="Assets/Omni/**"           # Git LFS の実体が必要（ポインタが残っていると失敗する）
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build all --version 0.1.0 --out dist
python Packaging/validate_packages.py --dir dist --version 0.1.0
python -m unittest discover -s Packaging/tests
```

`--tag v0.1.0` でも指定できる（Actions は `GITHUB_REF_NAME` を使う）。Unity から作る場合は **Window → Omni Developer → 配布 → Omni 本体とデモを書き出す** を使う。Unity の AssetDatabase で依存の閉包も検査する。

未署名の Core、Timeline、Experimental、旧 Samples の `.tgz` を単体で書き出す場合は、次のコマンドを使います。アーカイブのタイムスタンプは `--epoch` または `SOURCE_DATE_EPOCH` で指定できます。

```powershell
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build core --version 0.1.0 --out dist
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build timeline --version 0.1.0 --out dist
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build experimental --version 0.1.0 --out dist
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build samples --version 0.1.0 --out dist
```

既に書き出した配布物の一覧と SHA-256 は `release manifest` で作ります。`--archive <ファイル>` を配布順に指定すると、`--out` に `release-manifest.json` と `SHA256SUMS.txt` が生成されます。

デモのインポート用ファイルは `release build demo-unitypackage --version 0.1.0 --out dist` で書き出します。Unity プロジェクト一式の ZIP は `release build demo` を使い、`--core-tgz` と `--experimental-tgz` で同梱するファイルを指定します。対応する Timeline の `.tgz` は先に同じ出力先へ書き出します。

デモ ZIP の Graphics／Quality 設定は `demo-project/Assets/Settings` に同梱する URP アセットを参照します。テンプレート内で参照GUIDが解決できなければ ZIP の生成を停止します。

デモ ZIP の月面は、既定の Forward+ Renderer に含まれる Virtual Geometry Feature と、`Assets/StreamingAssets/MoonPacks` に同梱する高さ・色のデータを使います。配布用の Unity Editor で `-batchmode -nographics -projectPath <project> -executeMethod Omni.Moon.Editor.MoonAlbedoPackBuilder.BuildAllCommandLine -moonPackOutput=<dir>` を実行し、各6面のOTPを生成してください。`release build demo` と `release build all` は `--moon-packs <dir>` に指定した12ファイルを同梱します。省略時は製造元の `Assets/StreamingAssets/MoonPacks` を読みます。ファイルが足りない場合は生成を停止します。

## 署名（Package Manager の「Signature Missing」を消す）

Unity 6.3 以降の Package Manager は、tarball パッケージの署名を確認する。署名の無い `.tgz` には警告（Signature Missing）が出る。**Omni Developer → 配布** で本体だけが必要な場合は「Omni 本体のみを書き出す」、デモも必要な場合は「Omni 本体とデモを書き出す」を使う。どちらも `Client.Pack` で本体に署名する。

- 配布タブには、検査中、署名中、完了、停止理由を表示する。「出力先を開く」で `TestResults/Distribution` を開く。
- **組織ID**: このディレクトリの `packages.json` の `signingOrganizationId`（Unity Cloud Dashboard の Organization ID）。署名する組織を変えるときは、この1行だけを変える。メニューは、毎回その値と置き場所をログに出し、前回の署名と組織が違うときは確認する。
- **前提**: Unity Hub から起動した Editor に、その組織のメンバーとしてサインインしていること。Hub を使わないバッチの Editor には、署名に要る UPM のトークンが無いので署名できない（自動化コマンド `export-omni-package` は、これまでどおり**署名しない**。結果の末尾が `signed=false`）。
- **CLI で Core のみ署名**: Hub から対象プロジェクトを開き、同じチェックアウトで `pwsh -File .\Packaging\Export-OmniSignedCore.ps1` を実行する。認証済み Editor が署名し、署名済み tgz・マニフェストのパスと SHA-256 を CLI に返す。出力は `TestResults/Distribution/cli/<要求ID>/` に分離する。認証がない場合、既定出力先に保存された前回の署名組織と異なる場合、署名中の場合はエラーで返る。CLI は既定で900秒応答を待つ。待ち時間を超えても Editor が受理した署名は継続し得るため、再実行前にエラーに示される要求IDの応答と出力を確認する。
- **メニューから実行したとき**: 署名に失敗すると今回の出力を削除し、理由と対処をログとダイアログに表示する。成功するとエクスプローラーが署名済み tgz を選択し、ダイアログとコンソールに出力先を表示する。
- **出力**: メニューの出力先は `TestResults/Distribution/`。メニューと CLI のどちらも、署名済みを `com.alonecraft.omni-<ver>.tgz`、照合用の署名前ファイルを `….unsigned.tgz` として保存する。`Omni-<ver>.package-manifest.json` に `signed`、`signingOrganizationId`、`unsignedPackageSha256` が入り、`packageSha256` は署名後の値になる。
- **署名後の検証**: 署名した tgz の全ファイルの内容（sha256）が、署名前と一致し、署名のファイル（`.attestation.p7m`）がちょうど1つ増えただけであることを確かめる。`Samples~` や `Localization~` などが落ちていれば失敗にする。例外は `package.json` だけで、`Client.Pack` が整形し直したうえで、最上位の末尾に git の情報（`repository` の `url`・`type`・`revision`。プロジェクトの git から Unity が自動で付ける）を足す（2026-10-13 実測）。この「整形し直しと末尾への追加」だけを許し、既存の値の変更・削除や途中への挿入は失敗にする。署名に失敗した tgz は `Temp/OmniSign/last-rejected-signed.tgz` に残る（原因の調査用）。
- **署名したら**: Package Manager の作成者欄に、組織名が出る（`package.json` の `author` は `packages.json` の `publisherName` だけ。個人名は入れない）。
- **Release へ載せる Core**: 受入に合格した署名済み出力そのもの。`Distribution/<ver>/` に置き（git に入れない）、下の「リリースの手順」で手元から載せる（2026-11-07 決定）。

## Unity での検査

Unity を使う検査は、配布物を実際にプロジェクトへ入れて、`Packaging/unity-validation` の EditMode テストを走らせる。

```bash
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release prepare-validation packages --dist dist --version 0.1.0 --out work/validate-packages
Unity -batchmode -projectPath work/validate-packages -runTests -testPlatform EditMode \
      -assemblyNames Omni.PackageValidation.Tests -testResults work/result.xml
```

`--out` には新しいフォルダーを指定します。コマンドは、Unity で開くプロジェクトの絶対パスを表示します。

- `core` は `--urp-template` に Editor 同梱の `com.unity.template.urp-blank-*.tgz` を指定します。URP の描画設定を使い、本体と Test Framework だけを追加します。GPU を有効にして、Quick Start の標準 Camera で手前の球を表示した画像と隠した画像を比較し、Missing Script と任意パッケージの有無も確認します。
- `packages` は Core、Timeline、Experimental、旧 Samples を追加し、アセンブリの読み込みとサンプルの取り込みを検査します。
- `demo` はデモのプロジェクト ZIP を展開し、既定と有効な品質設定で URP が解決されることと、各シーンに Missing Script がないことを検査します。

## リリースの手順

CI では Core を作らない。配る Core は、受入に合格した署名済みの tgz そのものである（作り直すと受入の証拠と別のファイルになる）。

1. 署名済みの tgz、書き出しの記録、受取証を `Distribution/<ver>/` に置き、正式受入とリリース判定まで済ませる（[DevelopmentDocs/CoreAcceptance.md](../DevelopmentDocs/CoreAcceptance.md)）。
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
- 「不具合を報告する」のメール受付と公開窓口の設定・着信確認は [Cloudflare の報告受付手順](../Tools/OmniIssueRelay/README.md) に従う。Asset Store の製品ページを公開したら、`AssetStoreProductUrl` に商品 URL を設定し、Publisher Portal の Customer Support には公開用の `support@alonecraft.com` を案内する。
- Asset Store 用と別配布サンプルを分ける場合は、`samples`／`demo` の収録定義に加え、コード・アセンブリ・素材・ライセンスの依存関係を整理する。`Samples~` に置くだけではパッケージから分離されない。別配布サンプルは Omni 導入済みプロジェクトへの追加と実動作を確認する。現行 Demo の切り分けと依存関係の検証は未完了である（[配布方針](../Distribution/README.md)）。
- Asset Store の審査は、外部由来の資産と Unity の同梱サンプルを嫌う。`validate_packages.py` と `OmniDistributionPackageBuilder` は、取り込んだサンプルの複製・個人名・外部の資産を検査している。
