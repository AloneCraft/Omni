---
id: guide.limitations
status: draft
description: "対数レンダリングの機能ごとの制限を 1 か所に集めた一覧。各行は、詳しい説明のあるページへのリンクです。"
---
# 制限事項

機能ごとの制限を、1 か所に集めた一覧です。**説明はここでは繰り返しません。** 各行のリンク先に、原因、標準の Unity との違い、回避の方法があります。

## 目的

「できないこと」と「気をつけること」を、先に知ることです。

## 使う場面

- 機能を採用する前に、制限を確かめるとき。
- 「不具合かもしれない」と思ったとき、まずここで該当を探すとき。

## 操作

1. 下の表で、使う機能の行を探します。
2. 右の列のリンクから、詳しいページを開きます。
3. 症状から探すときは、[トラブルシューティング](../Support/Troubleshooting/index.md)も使えます。

## 描画と照明

| 制限 | 一言で | 詳しいページ |
| --- | --- | --- |
| Forward では、一括描画の物体に点光源・スポットライトが当たらない | 標準の URP の制限。Forward+ を使う | [Forward と Forward+](forward-and-forward-plus.md)、[描画と照明の症状](../Support/Troubleshooting/rendering-and-lighting.md) |
| Deferred、Deferred+ は未対応 | 使うと Player のビルドが止まる | [Forward と Forward+](forward-and-forward-plus.md)、[ビルド](build.md) |
| 表示の Root を動かすと Light Probe の照明が標準と違う | 専用の部品を付け、Scene BRG で描く | [Light Probe・APV・Lightmap](light-probes.md) |
| Lightmap・Light Probe・Reflection Probe は原点の近くで焼く | 遠い場所で焼くと光や影がずれる | [ライティング](lighting.md)、[Light Probe・APV・Lightmap](light-probes.md) |
| 物理の照明を渡せない描き方は、照明を出さずに止まる | もっともらしい絵を出さない(Fail Closed) | [ライティング](lighting.md) |
| とても大きな 1 枚の面が、近くの物体を覆う | 細かく分割して作る | [数値と幾何の限界](../05_TechnicalReference/limits.md)、[描画と照明の症状](../Support/Troubleshooting/rendering-and-lighting.md) |
| とても長い・遠くにずれた Mesh は崩れる | 長さと頂点のずれに上限がある | [数値と幾何の限界](../05_TechnicalReference/limits.md) |
| 木星・土星級の巨大な球が角ばって見える | 確立した回避策はない | [数値と幾何の限界](../05_TechnicalReference/limits.md) |

## Material・シェーダー

| 制限 | 一言で | 詳しいページ |
| --- | --- | --- |
| 変換できない Material は、黄色と黒の斜線で出る | 推測で似たシェーダーへ置き換えない | [シェーダー変換](shader-conversion.md)、[表示されない・変わらない](../Support/Troubleshooting/not-visible.md) |
| 2D(Sprite、Mesh2D)は対数にならない | 標準のまま残る | [シェーダーの管理](shaders.md) |
| TextMesh Pro の文字は、既定の種類だけが自動で切り替わる | Overlay などの特別な種類は、Shader Graph 版を使うか、代わりを登録する | [Shader Graph](shader-graph.md#textmesh-pro-の文字) |
| 版の範囲より新しい URP は変換が止まることがある | URP 17.7.x が検証した版 | [対応表](../Support/Compatibility/index.md) |

## 一括描画(Scene BRG)

| 制限 | 一言で | 詳しいページ |
| --- | --- | --- |
| SpeedTree は一括描画に載らない | 通常の描画になる | [Scene BRG](scene-brg.md) |
| Edit Mode で Material を変えても見た目が変わらないことがある | BRG 用の Material を作り直す | [Scene BRG](scene-brg.md) |
| 実行中に Material、Mesh、Layer、影の設定を替えた Renderer は、通常の描画へ戻る | 次に作り直すときに一括描画へ戻る | [Scene BRG](scene-brg.md) |
| `Renderer.forceRenderingOff` は反映されない | `Renderer.enabled` を使う | [Scene BRG](scene-brg.md) |
| 切り替えた直後の最初の Play が止まることがある | もう一度 Play する | [Scene BRG](scene-brg.md)、[操作と状態の症状](../Support/Troubleshooting/operation-and-state.md) |
| Particle System、VFX は一括描画に載らない | 通常の描画で描く | [パーティクル](particles.md)、[VFX Graph](vfx-graph.md) |

## 効果

| 制限 | 一言で | 詳しいページ |
| --- | --- | --- |
| VFX: MaterialPropertyBlock が届かない。原点から遠い VFX は 32 個まで | 一部の出力は検証の対象がない | [VFX Graph](vfx-graph.md) |
| Particle System: Simulation Space が Local 以外は未検証 | 確かめていない | [パーティクル](particles.md) |
| Decal: Renderer Feature の方式ごとの対応は未検証 | 描かれないときの確かめ方がある | [Decal](decals.md) |
| Terrain: 5 レイヤー以上は標準の Terrain 表示になる | 4 レイヤーまで | [Terrain と草木](terrain.md) |
| 保存しない patch の LOD の有無は未確認 | 確かめていない | [Terrain と草木](terrain.md) |

## プラットフォーム・ビルド

| 制限 | 一言で | 詳しいページ |
| --- | --- | --- |
| Android、iOS、tvOS、visionOS、WebGL 2、OpenGL ES 3.0、macOS の OpenGL は未対応 | ビルドの開始で止まる | [プラットフォームの互換性](platforms.md)、[対応表](../Support/Compatibility/index.md) |
| Direct3D 11 は対応の対象外。Metal、Linux、コンソールは未検証 | ビルドは止めない | [対応表](../Support/Compatibility/index.md) |
| DOTS / Entities Graphics は対数の対象外 | 切替とビルドの前に止まる | [ビルド](build.md)、[実験的機能](experimental-features.md) |
| Strip Unused Variants が無効、BRG の variant が除かれる設定などで止まる | 設定を直す | [レンダリングパイプラインの設定](rendering-pipeline.md)、[ビルド](build.md) |

## 操作と状態

| 制限 | 一言で | 詳しいページ |
| --- | --- | --- |
| 保存すると標準に戻る、Camera の設定が消える | `RadialCamera` は Scene の変更 | [操作と状態の症状](../Support/Troubleshooting/operation-and-state.md) |
| Play せずにデモを開くとキーが効かない | Unity の Game View の仕様 | [操作と状態の症状](../Support/Troubleshooting/operation-and-state.md) |
| 検証 Hub(Omni の開発プロジェクトだけにある)で「Unsupported」が多い | 不具合ではない | [検証 Hub](verification-hub.md) |
| デモを開いても何も映らない | 標準レンダリングで配るため。対数へ切り替える | [表示されない・変わらない](../Support/Troubleshooting/not-visible.md) |

## そのほか

| 制限 | 一言で | 詳しいページ |
| --- | --- | --- |
| `PoseBake` を作る画面がない | スクリプトで作る | [Sequencer と Pose Bake](sequencer.md) |
| 実験的機能は正式にはサポートしない | API と挙動が変わる | [実験的機能](experimental-features.md) |
| 天体カタログの資産に専用の編集画面がない | Inspector で編集する | [天体カタログ](celestial-catalog.md) |

## 設定項目

該当なし。このページは一覧で、設定項目を持ちません。

## 設定を変えたときの結果

該当なし。各制限を避ける設定は、リンク先にあります。

## ほかの機能との関係

利用者に影響する未修正の不具合は、[既知の問題](../Support/KnownIssues/index.md)にも載せます。

## 注意

- この一覧は、確かめた範囲の制限です。載っていないことは、対応しているという意味ではありません。確かめていない環境は[対応表](../Support/Compatibility/index.md)で「未検証」です。
- 制限は版ごとに変わります。直ったものは、リンク先と[変更履歴](../Support/Changelog/index.md)で確かめてください。

## 関連

- [トラブルシューティング](../Support/Troubleshooting/index.md)
- [既知の問題](../Support/KnownIssues/index.md)
- [対応表](../Support/Compatibility/index.md)
- [数値と幾何の限界](../05_TechnicalReference/limits.md)
