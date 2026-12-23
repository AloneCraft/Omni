---
id: overview.requirements
status: draft
description: "Omni 0.1 を使うために必要な Unity、URP、Graphics API、ビルド対象の要点です。詳しい表は、サポートの対応表にあります。"
---
# 対応環境

Omni 0.1 が対象にする環境の要点です。詳しい表は、[対応表](../Support/Compatibility/index.md) にあります。数字は、対応表と同じ元から取っています。

## 要点

- **Unity 6000.6 と URP 17.6** が対象です。
- 描画先は、**Windows(Direct3D 12)と Web(WebGPU)** で確かめています。
- **スマートフォン(Android、iOS)は未対応**です。
- **Forward と Forward+ だけ**に対応します。Deferred は未対応です。
- Unity 7.0(URP 17.7)は未対応です。

## Unity とパッケージの版

| 項目 | 版 |
| --- | --- |
| Unity(最低) | 6000.6.0f1 |
| Unity(開発と検証に使っている版) | 6000.6.12f1 |
| Universal RP | 17.6.0 |
| Shader Graph、Visual Effect Graph | 17.6.0 |
| Input System | 1.20.1 |
| Timeline、Cinemachine | 6.6.0 |

URP、Input System、Visual Effect Graph、uGUI などは本体の依存です。Timeline、Cinemachine と Entities は各連携を使用するときに導入します。

最低の版(6000.6.0f1)は、導入できる最低の版です。すべての機能を、この版で確かめたという意味ではありません。対数描画には、Editor のパッチ版とパッケージの内容に合う変換器が必要です。現在の対応表には、6000.6.8f1 から 6000.6.12f1 までの5版で、URP Config が異なる各2構成の代表試験の結果を掲載しています。

Unity 6000.7 と URP 17.7 の組み合わせは検証中です。開発記事ではこの環境での実験を紹介しています。正式対応の範囲は上の対応表でご確認ください。

### 新しい版について

Omni は、URP のシェーダーのソースを書き換えて、対数版を作ります。確かめた版より新しい Unity や URP では、書き換えの位置が合わず、変換が止まることがあります。

対応範囲の外の版では、Editor の起動時と対数へ切り替える直前に警告が出ます。変換には、実際に使っている Editor と URP に適合する変換器が一つ必要です。最低版を満たしているプロジェクトでも、変換器が一致しない場合は、その環境では変換を開始できません。

## ビルド対象と Graphics API

対数描画のシェーダーは、Shader Model 4.5 を必要とします。

| ビルド対象 | 状態 |
| --- | --- |
| Windows(Direct3D 12) | 対応 |
| Web(WebGPU だけ) | 対応(デモで確かめた)。Auto Graphics API を外し、WebGL 2 を一覧から外す |
| Windows(Direct3D 11) | 対応の対象外(ビルドは止めない) |
| macOS(Metal)、Linux、コンソール | 未検証(ビルドは止めない) |
| Android、iOS、tvOS、visionOS | 未対応(ビルドが止まる) |
| WebGL 2、OpenGL ES 3.0、macOS の OpenGL | 未対応(ビルドが止まる) |

Editor は、Windows で確かめています。ほかの OS の Editor の確認結果は、この文書にはありません。

## Rendering Path

| Rendering Path | 状態 |
| --- | --- |
| Forward | 対応(点光源とスポットライトの扱いに制限があります) |
| Forward+ | 対応 |
| Deferred、Deferred+ | 未対応(ビルドが止まる) |

## 次に読むもの

- [対応表](../Support/Compatibility/index.md)(版ごと、ビルド対象ごとの表)
- [できないこと](limitations.md)
- [既知の問題](../Support/KnownIssues/index.md)

## 関連

- [Omni とは](index.md)
- [配布物の構成](packages.md)
- [クイックスタート: 環境の確認](../01_QuickStart/check-environment.md)
