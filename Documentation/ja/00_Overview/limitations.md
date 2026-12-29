---
id: overview.limitations
status: draft
description: "購入の前に知っておいてほしい、Omni 0.1 でできないこと・制限を短く並べます。詳しい内容は、既知の問題と対応表にあります。"
---
# できないこと

Omni 0.1 には、できないこと、気をつけることがあります。購入の前に、読んでください。

## 使えない環境と機能

| できないこと | 内容 |
| --- | --- |
| Deferred の Renderer | 未対応です。Deferred か Deferred+ の Renderer が 1 つでもあると、ビルドが止まります |
| スマートフォン、タブレット | Android と iOS は未対応です。ビルドが止まります |
| WebGL 2 | 未対応です。Web は WebGPU だけです |
| 2D の描画 | Sprite などは、対数になりません。Logical Transform の下の 2D は、対数のカメラでは非表示になります |
| DOTS(Entities Graphics)の対数描画 | 0.1 では未対応です。SubScene や Entities Graphics の描画があると、切り替えが止まります |
| HDRP、Built-in | 対象は URP だけです |
| Unity 6.6 以前、Unity 7.0 | 未対応です。対応は Unity 6.7(6000.7)と URP 17.7 だけです。これより新しい版では、変換が止まることがあります |

対応する環境の一覧は、[対応環境](requirements.md) と [対応表](../Support/Compatibility/index.md) にあります。

## 見え方と照明の制限

| 制限 | 内容 |
| --- | --- |
| Forward の点光源とスポットライト | Forward の Renderer では、一括描画(Scene BRG)の物体に、点光源とスポットライト(とその影)が当たりません。Omni は一括描画を止めて、通常の描画へ戻します。標準の Unity でも同じです。全部の光が要るときは、Forward+ を使います |
| とても大きな 1 枚の面 | 近くの物体を覆ってしまうことがあります。細かく分割して作ります |
| とても長い物 | 長さが 10²⁴ m 以上の柱などは、崩れます。傾けた長い物も、分割が要ります |
| 木星や土星ほどの巨大な球 | 近づくと、角ばって見えます。回避策は確立していません |
| Light Probe とベイク | 表示用の Root を移した Scene では、Light Probe の照明が標準と違います。ベイクは、原点の近くで行います |
| 変換できない Material | 変換できない Shader は、黄色と黒の斜線に赤い X で表示されます。Omni は、推測で似た Shader に替えません |
| 照明を渡せない Lit の経路 | もっともらしい絵を出さず、描画しません([技術仕様: Fail Closed](../05_TechnicalReference/fail-closed.md)) |

## 使い始めるとき

- **入れただけでは動きません。** 標準から対数へ切り替える操作(Omni Manager)が要ります。切り替える前のデモは、何も映らないことがあります。
- **ファイルが増えます。** 対数版の Shader と Material を、プロジェクトの `Assets/Radial` に作ります([プロジェクトに作られるファイル](../APIReference/Configuration/project-files.md))。
- **自作の Shader は、変換できないことがあります。** 書き方の規則があります([開発者ガイド](../04_DeveloperGuide/index.md))。

## まだ確かめていないこと

- **物理演算(PhysX)との連携。** 0.1 では検証中です。
- **描画の重さ。** 標準の描画と比べた実測値は、重ね描きの条件だけを公開しています([性能の特性とベンチマーク](../05_TechnicalReference/performance.md))。普通の Scene での値はありません。自分の作品で測ってください。
- **Windows の Direct3D 11。** 対応の対象外です。ビルドは止めません。
- **macOS、Linux、コンソール。** 未検証です。ビルドは止めません。

## 実績について

Omni 0.1.0 は、最初の正式な公開版です。以前 GitHub で公開した 0.1.0 を置き換えます([移行](../Support/Migration/index.md))。同梱のデモと検証用の Scene で確かめられますが、第三者の作品での実績は、まだこの文書で紹介できません。

## 詳しい情報

- 症状と対処は [サポート](../Support/index.md) にあります。
- 修正されていない不具合は [既知の問題](../Support/KnownIssues/index.md) にあります。

## 関連

- [対応環境](requirements.md)
- [使いみち](use-cases.md)
- [サポート: 対応表](../Support/Compatibility/index.md)
- [サポート: 既知の問題](../Support/KnownIssues/index.md)
