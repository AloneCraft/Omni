---
id: quickstart.install
status: draft
description: "Package Manager で Omni 本体とサンプルの tgz を入れ、Quick Start を取り込む手順。デモのプロジェクトの開き方も書く。"
---
# インストール

Omni は、Package Manager で `.tgz` のファイルを入れて使います。Omni 本体を先に入れ、次にサンプルを入れます。

## 用意するもの

GitHub Releases から、次の 2 つのファイルをダウンロードします。`<version>` はリリースの版です。

| ファイル | パッケージ名 | 中身 |
| --- | --- | --- |
| `Omni-<version>.tgz` | `com.omni.rendering` | Omni 本体 |
| `Omni.Samples-<version>.tgz` | `com.omni.rendering.samples` | Quick Start のサンプル |

- サンプルは、同じ版の Omni 本体に依存します。必ず本体を先に入れます。
- `Omni.Experimental-<version>.tgz` は、正式にはサポートしない実験的機能です。このクイックスタートでは使いません。
- URP、Input System、Timeline、Visual Effect Graph、Cinemachine、uGUI は、Omni 本体の依存として自動で入ります。

## 手順

### 1. Omni 本体を入れる

1. `Window > Package Manager` を開きます。
2. 左上の `+` を押し、`Add package from tarball...` を選びます。
3. ファイルの選択画面で `Omni-<version>.tgz` を選びます。
4. 取り込みとコンパイルが終わるまで待ちます。
5. Package Manager の左上の一覧を `In Project` にし、`Omni` が一覧に出ることを確かめます。

### 2. サンプルのパッケージを入れる

1. Package Manager の `+` を押し、`Add package from tarball...` を選びます。
2. `Omni.Samples-<version>.tgz` を選びます。
3. 一覧に `Omni Samples` が出ることを確かめます。

### 3. Quick Start を取り込む

1. Package Manager の一覧から `Omni Samples` を選びます。
2. 右側の `Samples` タブを開きます。
3. `Quick Start` の `Import` を押します。
4. Project ウィンドウに、`Assets/Samples/Omni Samples/<version>/Quick Start` ができたことを確かめます。

取り込んだ後の操作は、[サンプルの Scene を開く](sample-scene.md)に続けて書いています。

## デモのプロジェクトを開く

デモ(EarthToMoon、SolarSystem、CosmicScale)は、容量が大きいので、パッケージではなく、Unity のプロジェクトとして配ります。

1. GitHub Releases から `Omni.Demo-<version>.zip` をダウンロードします。
2. zip を展開します。
3. Unity Hub で、展開したフォルダをプロジェクトとして追加して開きます。Unity の版は、[動作環境を確かめる](check-environment.md)の「開発と検証に使った版」にそろえます。

- プロジェクトの `Packages` に Omni 本体の `.tgz` が同梱されています。Package Manager で入れ直す必要はありません。
- デモは `Assets/Samples/Omni/<version>/Demos` にあります。
- デモも、標準の描画の状態で保存されています。Scene を開いたら、このクイックスタートの [Omni Manager を開く](omni-manager.md)と [対数レンダリングへ切り替える](switch-to-radial.md)と同じ手順で切り替えます。

デモの内容は、[デモの紹介](../00_Overview/demos.md)にあります。

## うまくいかないとき

- 取り込みの後に、コンパイルのエラーが Console に出るときは、URP の版と Unity の版を [動作環境を確かめる](check-environment.md)で確かめます。
- Package Manager で `Omni Samples` が依存の不足を示すときは、Omni 本体と同じ版の `.tgz` を、先に入れたか確かめます。
- 導入先で描画が期待どおりか確かめるには、[Verification Hub](../02_UserGuide/verification-hub.md) を使います。

## 関連

- [配布物の構成](../00_Overview/packages.md)
- [動作環境を確かめる](check-environment.md)
- [初期設定](initial-setup.md)
