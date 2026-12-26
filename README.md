# Omni

Omni は、非常に小さい尺度から天体規模までの位置・姿勢を Logical 座標で保持し、Unity の Scene View、Game View、Player、GPU へ有限精度の表示座標として投影する Unity 向けの描画基盤です。製品の説明は [Assets/Omni/Core/Documentation/README.md](Assets/Omni/Core/Documentation/README.md) にあります。

## GitHub Releases から使う

**[Omni のリリース手順と対応環境（HTML）](DevelopmentDocs/ReleaseGuide.html)** に、保証表の読み方と、新しい Unity・URP を試して公開するまでの手順をまとめています。GitHub で HTML のソースが表示された場合は、ファイルをダウンロードしてブラウザーで開けます。

保証表には、配布する Omni Core で正式な受入テストに合格した **Unity の完全版と URP の組** を一行ずつ追加します。以前に飛ばした Unity 版も、後から検証して合格すれば追加できます。追加する組に対応する変換器と URP シェーダーも同梱し、同じ中身のファイルは組をまたいで共有します。

[Releases](../../releases) の最新版から、必要なファイルをダウンロードします。

| ファイル | 内容 |
| --- | --- |
| `Omni-<version>.tgz` | **Omni Core**（UPM パッケージ `com.alonecraft.omni`）。Unity Package Manager から入れます。 |
| `Omni.Samples-<version>.tgz` | **Omni Samples**（UPM パッケージ `com.alonecraft.omni.samples`）。Omni Core に依存します。 |
| `Omni.Demo-<version>.zip` | **デモのプロジェクト**。EarthToMoon、SolarSystem、CosmicScale を入れた Unity プロジェクトです。 |

### Core を入れる

1. Unity 6.7（6000.7.1f1 以降）で、`Window > Package Management > Package Manager` を開きます。
2. `+` > `Add package from tarball...` で `Omni-<version>.tgz` を選びます。

Package Manager は `https` の URL から `.tgz` を入れられません。先にダウンロードしてから選んでください。依存（URP、Input System、Timeline、VFX Graph、Cinemachine、uGUI と、必要な組込みモジュール）は自動で入ります。

### Samples を使う

1. 先に Omni Core を入れます。
2. 同じ手順で `Omni.Samples-<version>.tgz` を入れます。
3. Package Manager で **Omni Samples** を選び、`Samples` タブの `Quick Start` を `Import` します。

Samples は、Core と同じバージョンのものを入れてください。

### デモのプロジェクトを開く

`Omni.Demo-<version>.zip` を展開し、できたフォルダーを Unity Hub で開きます（Unity のバージョンはプロジェクトの `ProjectSettings/ProjectVersion.txt` と同じものです）。Omni Core はプロジェクトの `Packages` に同梱した `.tgz` から入ります。`Assets/Samples/Omni/<version>/Demos` のシーンを開いて再生します。

## 配布物を作る（開発者向け）

配布物は `Packaging/` のスクリプトで作ります。

```bash
dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build all --version 0.1.0 --out dist
python Packaging/validate_packages.py --dir dist --version 0.1.0      # Unity なしの検査
```

前提: Python 3.9 以降、Git LFS のファイルを取得済み（`git lfs pull`）、本体の元になる `Assets/Omni/Core` とデモの `Assets/Omni/Demos`（Unity で一度開いて `.meta` がそろった状態）。詳しい手順と設計は [Packaging/README.md](Packaging/README.md) にあります。

### リリースを作る

```bash
git tag v0.1.0
git push origin v0.1.0
```

配る Core は受入に合格した署名済みのファイルそのもので、`Distribution/<version>/` に置きます（git には入れません）。タグを push すると `.github/workflows/release.yml` がタグと CHANGELOG を検査し、Release は手元で `Packaging/publish_accepted_release.py` が作ります（手順は `Packaging/README.md` の「リリースの手順」）。バージョンは Git のタグだけから決まります。リリースの前に `CHANGELOG.md` へ `## [0.1.0]` の節を足してください。

#### 必要な GitHub Secrets

Unity での検査（Package Manager での導入、コンパイル、Samples の取り込み、デモのプロジェクトを開く）に Unity のライセンスが必要です。Secrets に次を登録します（値をコミットしたり、ログへ出したりしません）。

| Secret | 内容 |
| --- | --- |
| `UNITY_LICENSE` | Personal ライセンスの `.ulf` ファイルの中身 |
| `UNITY_EMAIL` | Unity アカウントのメールアドレス |
| `UNITY_PASSWORD` | Unity アカウントのパスワード |
| `UNITY_SERIAL` | Plus／Pro のシリアル（Personal の場合は不要） |

Personal と Plus／Pro のどちらか一方の組み合わせを登録します。Secrets がある場合、Unity での検査は必須です（失敗したら Release を作りません）。Secrets が無い場合は Unity での検査を行わず（警告を出し）、Release の説明にその旨を書きます。ほかの検査（構造・LFS・GUID・asmdef など）は常に必須です。
