---
id: guide.index
status: draft
description: "ユーザーガイドの構成(8 つの区分)、機能のページが共通で持つ項目、ページの一覧。"
---
# ユーザーガイドの使い方

ユーザーガイドは、Omni の機能を 1 つずつ説明します。Unity の基本を知っていれば、内部の仕組みを知らなくても使えるように書いています。

## 始める前に

- 初めて使うなら、先に [クイックスタート](../01_QuickStart/index.md) を終えてください。
- 機能の仕組みを数式で知りたいときは、[技術仕様](../05_TechnicalReference/index.md) を読んでください。
- 困ったときは、[サポートの入口](../Support/index.md) を読んでください。

## 機能のページの項目

各機能のページは、次の項目を同じ順で持ちます。

| 項目 | 中身 |
| --- | --- |
| 目的 | 何のための機能か |
| 使う場面 | どんなときに使うか |
| 操作 | 手順。Editor の画面の言葉は、画面の表記のまま書く |
| 設定項目 | 項目の意味、既定値、取れる値の範囲 |
| 設定を変えたときの結果 | どの設定を、どう変えると、何が変わるか |
| ほかの機能との関係 | 一緒に使う機能、影響し合う機能 |
| 注意 | 制限や、つまずきやすい点。実装されていないことは、されていないと書く |
| 関連 | 関連するページ |

設定項目の名前、型、既定値の一覧は、ページには重複して書きません。[Inspector の設定項目](inspector-reference.md) から、API リファレンスの設定リファレンスへ案内します。

## ページの一覧

準備中のページは、まだ本文が書かれていないことがあります。

### 基本

- [基本操作](basic-operations.md)
- [Verification Hub で描画を確かめる](verification-hub.md)

### Omni Manager

- [Omni Manager の全体](omni-manager.md)
- [Materials タブ](omni-manager-materials.md)
- [Shaders タブ](omni-manager-shaders.md)
- [Scene BRG タブ](omni-manager-scene-brg.md)
- [Bake タブ](omni-manager-bake.md)

### カメラと空間

- [Logical Transform](logical-transform.md)
- [カメラの管理](camera.md)
- [Scene View の操作](scene-view.md)
- [観察カメラ](observer-camera.md)

### マテリアルとシェーダー

- [マテリアルの管理](materials.md)
- [シェーダーの管理](shaders.md)
- [シェーダーの変換](shader-conversion.md)
- [Shader Graph](shader-graph.md)
- [VFX Graph](vfx-graph.md)

### 照明と影

- [ライティング](lighting.md)
- [シャドウ](shadows.md)
- [Light Probe・APV・Lightmap](light-probes.md)

### エフェクトと地形

- [Fog](fog.md)
- [パーティクル](particles.md)
- [Soft Particle](soft-particles.md)
- [Depth Fade(Scene Depth を使う表現)](depth-fade.md)
- [Decal](decals.md)
- [Terrain と草木](terrain.md)

### 描画の設定とビルド

- [レンダリングパイプラインの設定](rendering-pipeline.md)
- [Forward と Forward+](forward-and-forward-plus.md)
- [ポストプロセスと Motion Vectors](post-processing.md)
- [Scene BRG(一括描画)](scene-brg.md)
- [ビルド](build.md)
- [プラットフォームの互換性](platforms.md)
- [パフォーマンス](performance.md)

### そのほか

- [Sequencer と Pose Bake](sequencer.md)
- [天体カタログ](celestial-catalog.md)
- [Inspector の設定項目](inspector-reference.md)
- [実験的機能](experimental-features.md)
- [制限事項](limitations.md)
