---
id: quickstart.check-environment
status: draft
description: "Omni を入れる前に、Unity の版、URP の版、Render Pipeline Asset を Editor のどこで確かめるか。"
---
# 動作環境を確かめる

Omni を入れる前に、Unity、URP、Input System の版と、描画の設定を確かめます。ここでは Editor で見る場所だけを書きます。対応環境の全体は、[対応環境](../00_Overview/requirements.md)にあります。

## 必要な環境

| 項目 | 必要な版 | 開発と検証に使った版 |
| --- | --- | --- |
| Unity | `6000.7.1f1` 以上の 6000.7 系 | `6000.7.1f1` |
| Universal Render Pipeline(URP) | `17.7.0` | `17.7.0` |
| Input System | `6.7.0` 以上 | `6.7.0` |
| 主な検証環境 | Windows の Editor と Windows の Player | |

- Visual Effect Graph は本体の依存です。Unity Timeline と Cinemachine は連携を使う場合に導入します。
- Entities と Entities Graphics は任意です。入っているときだけ、DOTS の検査が有効になります。
- 上の版より新しい Unity や URP では、Omni が URP のシェーダーを書き換える位置が合わず、変換が止まることがあります。対数へ切り替えるには、版が、同梱の変換器と一致する必要があります。今の変換器は `6000.7.1f1` と `17.7.0` の組だけです。Unity 6.6 以前と Unity 7.0 は未対応です。

## 手順

### 1. Unity の版を見る

1. Unity Editor のメニューから `Help > About Unity` を開きます。
2. 版の文字列が `6000.7.1f1` 以上の 6000.7 系であることを確かめます。

Unity Hub の Installs の一覧でも、プロジェクトの Unity の版を見られます。

### 2. URP の版を見る

1. `Window > Package Manager` を開きます。
2. 左上の一覧を `In Project` にします。
3. 一覧から `Universal RP` を選び、右側の版が `17.7.0` であることを確かめます。

`Universal RP` が一覧に無いときは、プロジェクトが URP を使っていません。URP のテンプレートでプロジェクトを作り直すか、Package Manager で `Universal RP` を入れてください。

### 3. Render Pipeline Asset を確かめる

1. `Edit > Project Settings` を開き、`Graphics` を選びます。
2. 描画パイプラインの資産の欄に、URP の資産(`Universal Render Pipeline Asset`)が設定されていることを確かめます。
3. 続けて `Quality` を選びます。品質レベルごとに別の資産を指定している場合は、使うレベルの資産も URP の資産であることを確かめます。

欄が `None` のとき、プロジェクトは標準の(組み込みの)描画を使っています。Omni は URP を前提にするので、URP の資産を作って設定してください。

### 4. Graphics API を確かめる(ビルドするときだけ)

Editor で試すだけなら、この手順は後でも構いません。Player をビルドするときは、次を確かめます。

1. `Edit > Project Settings > Player` を開きます。
2. ビルド対象のタブを選び、`Other Settings` の `Graphics APIs` を見ます。
3. Windows は Direct3D 12 が受入済みです。Web は WebGPU だけにします(Auto Graphics API を外し、WebGL 2 を一覧から外します)。

Android、iOS、WebGL 2、OpenGL ES 3.0 は、Omni の対数レンダリングが使えません。RadialCamera を含む Scene のビルドが止まります。詳しくは [対応環境](../00_Overview/requirements.md) を見てください。

## うまくいかないとき

- 検証した範囲より新しい版に Omni を入れると、Editor の起動時に、`[Omni]` で始まる警告が Console に 1 回出ます。Omni Manager の通知にも警告が出続けます。一致する変換器が無い版では、対数への切り替えは始まりません。検証した版の Unity と URP を使ってください([Omni Manager の全体](../02_UserGuide/omni-manager.md))。
- 描画の設定のどこを直すかは、[初期設定](initial-setup.md)に続けて書いています。

## 関連

- [インストール](install.md)
- [対応環境](../00_Overview/requirements.md)
- [対応表](../Support/Compatibility/index.md)
- [プラットフォームの互換性](../02_UserGuide/platforms.md)
