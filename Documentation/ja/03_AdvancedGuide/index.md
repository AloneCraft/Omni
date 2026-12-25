---
id: advanced.index
status: draft
description: "応用ガイドの 12 のチュートリアルを、本体だけでできるもの、デモを教材にするもの、実験的機能が要るもの、検証中のものに分けた一覧。各チュートリアルで何が実現できるかを、先に確かめられる。"
---
# チュートリアルの一覧と実現できる範囲

応用ガイドは、ゲームやシミュレーションを作る人に向けた、12 のチュートリアルです。各ページは、完成イメージ、前提、手順、設定の理由、結果、注意の順に書いてあります。

どのチュートリアルも、先頭に「実現できる範囲」があります。読む前に、次の表で、自分の環境で試せるかを確かめます。

## 実現できる範囲の 4 つの区分

| 区分 | 意味 |
| --- | --- |
| 本体だけでできる | Omni 本体(`com.alonecraft.omni`)の機能だけで、手順を試せる |
| デモを教材にする | Omni のデモの作りを説明し、その考え方を、本体だけで小さく作る。デモの中の部品は、デモ専用で、公開 API ではない |
| 実験的機能が要る | 実験的機能のパッケージ(`com.alonecraft.omni.experimental`)が要る。**実験的機能は、正式にはサポートしません** |
| 検証中 | 実装を調べて分かったことだけを書く。実機で確かめていないことは「未検証」と書く |

実験的機能は、API と挙動が変わることがあります。不具合の修正や、版をまたいだ互換は約束しません。入れ方は[実験的機能](../02_UserGuide/experimental-features.md)を見ます。

既存のプロジェクトには [大型デモの導入手順](../01_QuickStart/install.md)に従って `Omni-Demos-<version>.unitypackage` を取り込みます。プロジェクト一式を開く場合は `Omni.Demo-<version>.zip` を使えます。Scene を開き、[対数レンダリングへ切り替えます](../01_QuickStart/switch-to-radial.md)。

## 一覧

### 本体だけでできる

| チュートリアル | 何を作るか |
| --- | --- |
| [天文学的な距離を扱う](astronomical-distances.md) | 光年や天文単位の距離を、Inspector とコードで正確に入れる |
| [巨大な物体と微小な物体を共存させる](giant-and-tiny.md) | 30 nm の形と 1 m の球を、同じ画面に出す。論理 Near と View Scale の関係 |
| [大規模なワールドを作る](large-world.md) | 原点から 1,000 万 m 離れても、形が保たれる部屋を組む。Logical Transform の階層の規則 |
| [既存のプロジェクトを Omni に移す](migrate-existing-project.md) | 既存の URP プロジェクトへ Omni を入れ、対数レンダリングへ切り替える。つまずきやすい点 |

### デモを教材にする

| チュートリアル | 教材のデモ | 補足 |
| --- | --- | --- |
| [地球から月まで移動する](earth-to-moon.md) | EarthToMoon | このページの手順は、球だけで組むので、本体だけで試せる。デモの地面は、実験的機能の VirtualGeometry を使う |
| [土星の環を通り抜ける](saturn-rings.md) | SolarSystem | 遠景の輪は、本体だけで作れる。近景の氷の岩は、実験的機能の VirtualGeometry を使うデモ専用の部品 |
| [恒星の大きさを比べる](star-size-comparison.md) | CosmicScale | このページの手順は、球だけで組むので、本体だけで試せる |
| [日食を再現する](solar-eclipse.md) | SolarSystem | 日食の影の計算は、デモ専用のシェーダー。手順は、デモの日時を合わせて見る |

### 実験的機能が要る

実験的機能は、正式にはサポートしません。

| チュートリアル | 使う実験的機能 |
| --- | --- |
| [軌道から地表まで連続して降りる](orbit-to-surface.md) | VirtualGeometry、Streaming(Moon デモ) |
| [惑星規模の地形を作る](planet-scale-terrain.md) | VirtualGeometry |
| [手続き生成と連携する](procedural-generation.md) | PcgWfc、VirtualObject(VoidMegastructure デモ) |

### 検証中

| チュートリアル | 状態 |
| --- | --- |
| [LOD と連携する](lod.md) | 実装を読んで、LODGroup の切り替えに、写像前の距離が使われると読めるところまで。実機での測定は未検証。実験的機能の VirtualObject は、別枠で紹介している |

## 読む順番の目安

初めての人は、本体だけでできるものから読みます。

1. [天文学的な距離を扱う](astronomical-distances.md): 距離の入れ方を知る。
2. [巨大な物体と微小な物体を共存させる](giant-and-tiny.md): 論理 Near と View Scale を知る。
3. [大規模なワールドを作る](large-world.md): 階層の規則と、避ける組み方を知る。
4. [既存のプロジェクトを Omni に移す](migrate-existing-project.md): 自分のプロジェクトで試す。
5. デモを教材にするチュートリアルで、作りの考え方を学ぶ。

## このページの区分の決め方

区分は、各ページの検証の結果に合わせています。実験的機能が要る手順を、本体だけでできるとは書きません。確かめていないことは、確かめていないと書きます。

各ページの状態は、下書き(`draft`)です。手順の記述を、実装と 1 つずつ突き合わせて、検証済みにするまでは、下書きとして扱ってください。各ページでは、実際のデモの撮影と、仕組みを試すための模式図を区別しています。

## 関連

- [応用ガイド](../index.md)
- [ユーザーガイド](../02_UserGuide/index.md)
- [開発者ガイド](../04_DeveloperGuide/index.md)
- [デモの紹介](../00_Overview/demos.md)
- [実験的機能](../02_UserGuide/experimental-features.md)
