---
id: overview.packages
status: draft
description: "Omni の配布物(Omni 本体、Samples、Experimental、デモのプロジェクト)が何で、どれが正式サポートの対象かを、表で説明します。"
---
# 配布物の構成

Omni は、4 つの配布物に分けて配ります。**正式にサポートするのは、Omni 本体です。** 実験的な部品は、別のパッケージにして、正式にはサポートしないと明示しています。

![4 つの配布物の関係。Omni 本体(com.omni.rendering)が中心にあり、Samples、Experimental、デモのプロジェクトが、それぞれ本体に依存する。Experimental は破線の枠で、正式サポートの外であることを示す。](../../Shared/Diagrams/package-layout.svg)

## 一覧

| 配布物 | ファイル | 中身 | サポート |
| --- | --- | --- | --- |
| Omni 本体 | `Omni-<version>.tgz`(パッケージ名 `com.omni.rendering`) | Logical 座標、対数描画、Omni Manager、変換器、検証用の Hub と Scene | 正式にサポートする |
| Omni Samples | `Omni.Samples-<version>.tgz`(`com.omni.rendering.samples`) | 使い方の見本(Quick Start) | 見本です(サポートの範囲は、この文書では定めていません) |
| Omni Experimental | `Omni.Experimental-<version>.tgz`(`com.omni.rendering.experimental`) | 実験的な部品(VirtualGeometry など)と、それを使うデモ | **正式にはサポートしない** |
| Omni Demo | `Omni.Demo-<version>.zip` | デモのプロジェクト(EarthToMoon、SolarSystem、CosmicScale など) | デモです(サポートの範囲は、この文書では定めていません) |

`<version>` は、リリースの版です。配布物は、GitHub Releases にあります。

## それぞれの入れ方

### Omni 本体

Package Manager の `+` から「Add package from tarball」で、`Omni-<version>.tgz` を選びます。URP、Input System、Timeline、VFX Graph、Cinemachine、uGUI は、依存として入ります。

くわしい手順は [インストール](../01_QuickStart/install.md) にあります。

### Omni Samples

Omni 本体を入れてから、同じ方法で `Omni.Samples-<version>.tgz` を入れます。Package Manager で「Omni Samples」を選び、「Samples」タブで「Quick Start」を取り込みます。

### Omni Experimental

Omni 本体を入れてから、同じ方法で `Omni.Experimental-<version>.tgz` を入れます。本体と同じ版を使ってください。デモは、Package Manager の「Samples」タブから取り込みます。

実験的な部品の API と挙動は、変わることがあります。一部を、将来 Omni 本体へ取り込むことがありますが、全部ではありません。使い方は [実験的機能](../02_UserGuide/experimental-features.md) にあります。

### Omni Demo

zip を展開し、Unity Hub でプロジェクトとして開きます。Omni 本体の `.tgz` が同梱されているので、別に入れる必要はありません。

くわしくは [デモの紹介](demos.md) にあります。

## 分けている理由

- **Samples を本体に入れない。** Samples は、本体と別の版で更新できます。
- **デモをパッケージにしない。** 容量が大きいため、Scene、シェーダー、設定をそろえた「プロジェクト」として開けるようにしています。
- **実験的な部品は、別のパッケージにしている。** 正式なサポートの外であることが、分かるようにしています。

## ライセンス

Omni 本体は、Omni Commercial License(配布物に同梱の `LICENSE.md`)で配ります。デモは、非商用のライセンス(デモに同梱の文書)で配ります。第三者の素材の出典は、同梱の Third-Party Notices にあります。

## 関連

- [Omni とは](index.md)
- [デモの紹介](demos.md)
- [対応環境](requirements.md)
- [クイックスタート: インストール](../01_QuickStart/install.md)
- [ユーザーガイド: 実験的機能](../02_UserGuide/experimental-features.md)
