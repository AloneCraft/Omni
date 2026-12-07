---
id: overview.use-cases
status: draft
description: "Omni が向いている用途(宇宙・天体、惑星への降下、縮尺の教育、巨大な構造物)と、向いていない用途を、同梱のデモを例に正直に説明します。"
---
# 使いみち

Omni が向いているのは、**大きさの違いそのものを見せる作品**です。向いていない用途もあります。購入の前に、両方を確かめてください。

このページに、採用事例は載せていません。例として挙げるのは、Omni に同梱するデモだけです。

## 1台のカメラでスケールをまたぐ

主観の画面に近い物と遠い物を残し、外から見た配置と比べます。作品でこの二つを同時に見せたい場面があるかを考えるための例です。

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="1台のカメラでスケールをまたぐ" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/radial-world-explorer/index.html)

## 向いている用途

| 用途 | できること | 例(同梱のデモ) |
| --- | --- | --- |
| 宇宙・天体を見せる | 太陽系の天体を、実際の大きさと距離で並べて見て回る | [SolarSystem](demos.md#solarsystem) |
| 惑星への降下 | 軌道から地表近くまで、カメラを途切れなく動かす | [EarthToMoon](demos.md#earthtomoon) |
| 縮尺の教育 | 陽子から宇宙まで、大きさの違いを順に見せる | [CosmicScale](demos.md#cosmicscale)、[CosmicHierarchy](demos.md#cosmichierarchy) |
| 巨大な構造物 | 遠景から細部まで、つなげて見せる | VoidMegastructure(実験的。[デモの紹介](demos.md#実験的なデモ)) |

向いている理由は、位置を高い精度で持ち、1 台のカメラで近くから遠くまで描けるからです([解決する問題](problems.md))。

## 作品の種類で考える

- **科学の可視化、教育、プラネタリウム、映像。** 大きさの違いを見せることが目的なら、Omni の長所が出ます。
- **宇宙や惑星を舞台にしたゲーム。** 位置と描画は Omni が支えます。ただし、遊びの仕組み(物理演算や当たり判定)は Unity のままです。物理演算との連携は、0.1 では検証中です。
- **すでに URP のプロジェクトと素材がある。** 別のエンジンへ移らず、Omni を足せます。Material と Shader は、Omni が対数版へ変換します([Unity 標準の描画との違い](standard-vs-omni.md))。

## 向いていない用途

| 用途 | 理由 |
| --- | --- |
| スマートフォンやタブレット向けの作品 | Android と iOS は未対応です(Shader Model 4.5 が要る) |
| 2D の作品 | 2D の描画(Sprite など)は、対数になりません |
| Deferred の Renderer を使う作品 | 未対応です。ビルドが止まります |
| HDRP や Built-in のパイプラインを使う作品 | 対象は URP だけです |
| 数十 km ほどまでの、ふつうの広い世界 | Unity 標準のままでも作れます。原点をずらす方法などで足りる場合は、Omni は要らないかもしれません |
| 写真のような見た目を、何より優先する作品 | Omni は、大きさの違いを描くことが得意です。見た目の仕上げは、Unity の Material と Light の質で決まります |

対応しない環境と機能の一覧は、[できないこと](limitations.md) と [対応環境](requirements.md) にあります。

## 試してから決める

デモと Quick Start で、自分の目で確かめられます。デモは [デモの紹介](demos.md) にあります。

## 関連

- [デモの紹介](demos.md)
- [できないこと](limitations.md)
- [対応環境](requirements.md)
- [応用ガイド](../03_AdvancedGuide/index.md)
