---
id: overview.packages
status: draft
description: "本体、任意の連携、大型デモの配布と依存。"
---
# 配布物の構成

![本体と任意の配布物](../../Shared/Diagrams/package-layout.svg)

| 配布物 | 使う場面 |
| --- | --- |
| Omni 本体 | 標準 Camera で Logical 座標と対数描画を使う。Package Manager の Samples タブに小さな Quick Start がある。 |
| Omni Timeline | `com.alonecraft.omni.timeline` は、Timeline 上で高精度座標の演出を作るための任意の正式機能。同じ版の本体と組み合わせる。 |
| Cinemachine 連携 | Observer のカメラリグを使うときに Unity Cinemachine を追加する。 |
| Omni Experimental | VirtualGeometry などの研究機能。正式サポートの対象外。 |
| 大型 Samples | `Omni-Demos-<version>.unitypackage` を既存プロジェクトへ取り込む。EarthToMoon などの完成シーンとデモ用のデータを含む。 |

導入順と既存の Timeline 資産を更新する手順は[インストール](../01_QuickStart/install.md)にまとめています。旧配布の Omni Samples から Quick Start を取り込み済みの場合、同じシーンは再取り込みせずそのまま使えます。

## ライセンス

Omni 本体は、Omni Commercial License(配布物に同梱の `LICENSE.md`)で配ります。デモは、非商用のライセンス(デモに同梱の文書)で配ります。第三者の素材の出典は、同梱の Third-Party Notices にあります。

## 関連

- [Omni とは](index.md)
- [デモの紹介](demos.md)
- [対応環境](requirements.md)
- [クイックスタート: インストール](../01_QuickStart/install.md)
- [ユーザーガイド: 実験的機能](../02_UserGuide/experimental-features.md)
