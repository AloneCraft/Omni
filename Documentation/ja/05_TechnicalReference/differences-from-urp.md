---
id: technical.differences-from-urp
status: draft
description: "投影、深度、カリング、影、Motion Vectors、Picking、照明、シェーダー、ポストプロセス、対応環境について、URP 標準の描画と Omni の対数描画の違いを 1 つの表にまとめ、詳しいページへつなぐ。"
---
# Unity 標準の描画との技術的な違い

このページは、URP 標準の描画と、Omni の対数描画(Radial)の違いを 1 つの表にまとめます。各行の詳しい説明は、右の列のページにあります。

Omni の写像は、カメラからの**向きを変えず、距離だけを対数で写します**([放射対数写像の定義](radial-mapping.md))。そのため、写像の中心にあるカメラから見た絵の輪郭と重なりは、標準と同じです。違いは、奥行き、照明の位置、カリング、そしてそれらを扱う仕組みに出ます。

## 巨大な絶対位置を引く前後で比較する

カメラと物体の相対配置を保ったまま、原点から遠ざけます。先に float へ丸めてから引くと、頂点がずれる様子を確認できます。

<iframe class="omni-interactive" src="../../Shared/Interactive/camera-relative/index.html" title="巨大な絶対位置を引く前後で比較する" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/camera-relative/index.html)

## 要点

- 写像をかけた物の位置(描画空間)は、Unity の Transform の位置と違います。位置に依存する標準の仕組み(カリング、Picking、深度から位置を戻す処理、`Renderer.bounds`)は、そのままでは使えないので、Omni が置き換えます。
- 深度は、画素ごとに求めた値を `SV_Depth` で書きます。標準の、頂点を透視投影して補間した深度ではありません。
- 照明、影、Light Probe は、写像前の物理の位置で計算します。写像後の位置では計算しません。

## 記号

| 用語 | 意味 |
| --- | --- |
| 標準 | URP の元のシェーダーと、Unity の標準の仕組みで描くこと(Omni Manager の「標準レンダリング」) |
| 対数 | Omni の Radial 版のシェーダーで、写像をかけて描くこと(Omni Manager の「対数レンダリング」) |
| 写像前・論理空間 | 物の本当の位置と大きさの空間 |
| 写像後・描画空間 | GPU がラスタライズに使う空間 |

## 定義

### 違いの一覧

| 項目 | URP 標準 | Omni(対数) | 詳しいページ |
| --- | --- | --- | --- |
| 座標の正本 | Unity の Transform(`float`) | Logical(192 bit の固定小数点)。Unity の Transform は表示用の写し | [座標空間](coordinate-spaces.md)、[論理数値の表現と精度](logical-numbers.md) |
| 頂点の変換 | Object → World → View → Clip の行列 | カメラ相対の差を仮数と指数で受け取り、距離を $F(d) = \log_2(1 + d\,M)$ で写してから投影する | [レンダリングパイプライン](rendering-pipeline.md)、[頂点変換と大きな三角形](vertex-transform.md) |
| 投影の Near・Far | Camera の Near と Far をそのまま使う | 描画の間だけハードウェアの Near・Far を設定する。Near は論理 Near より奥を切らない側へ倒し(画面の中央は少し手前まで残る)、Far と Near の比は $2^{20}$ 以下 | [View Scale と Near・Far](view-scale-and-clipping.md) |
| 正投影 | 通常どおり | 写像しない(恒等) | [放射対数写像の定義](radial-mapping.md) |
| 深度 | 頂点の深度を補間した値(固定機能の深度) | 画素ごとに求めた深度を `SV_Depth` で書く。深度を書くすべての Pass(Forward、DepthOnly、DepthNormals、Picking)が同じ値を書く | [深度バッファと深度の精度](depth.md) |
| Depth Priming | 深度を先に書き、色を ZTest Equal で描く | 同じ仕組みを使う。全 Pass が同じ深度を書くことで成り立たせる | [深度バッファと深度の精度](depth.md) |
| 深度から位置を戻す処理(Decal、Soft Particle、Fullscreen の Scene Depth) | 深度を物理の距離として読む | 写像後の深度を逆写像して、物理の距離へ戻してから使う | [Decal](../02_UserGuide/decals.md)、[ソフトパーティクル](../02_UserGuide/soft-particles.md) |
| カリング | Renderer の Bounds と錐台の平面で外す | 写像後の位置を必ず含む、カメラごとの保守的な Bounds を渡す。Scene BRG は、写像するカメラ・影・Picking では平面で外さない | [レンダリングパイプライン](rendering-pipeline.md) |
| `Renderer.bounds` | 物理の範囲 | 描くカメラごとに書き換わる保守的な Bounds。物理の判定に使わない | [レンダリングパイプライン](rendering-pipeline.md) |
| 照明 | 頂点・画素の World 位置で計算する | 写像前の物理の位置と法線で計算する。物理の照明データを渡せない Lit の経路は変換しない | [ライティングを評価する空間](lighting-space.md) |
| 原点から遠い Point／Spot Light | Unity の Transform の位置で照らす | 描くカメラごとに、カメラの近くの位置へ置き直して照らす | [ライティングを評価する空間](lighting-space.md) |
| Light Probe・APV | 物の World の位置で補間する | Scene BRG の物は、Probe を焼いた空間の物理の点で補間する。表示の Root を動かす Scene では、空間の部品で対応を指定する | [Light Probe](../02_UserGuide/light-probes.md) |
| 影 | ShadowCaster と影を受ける側が World の位置を使う | 両方が同じ物理の位置を使う。ShadowCaster と Meta の Pass は写像しない | [シャドウの処理](shadows.md) |
| Screen Space Shadows | 深度から World の位置を戻して影を引く | Radial の深度では影が消えるので、Renderer Feature のシェーダーを Radial 版へ差し替える。つながない有効な Feature があると、対数を使うビルドが止まる | [シャドウの処理](shadows.md) |
| SSAO | 深度と法線を物理の値として読む | Radial 版の SSAO へ差し替える | [ポストプロセス](../02_UserGuide/post-processing.md) |
| Object Motion Vectors | 今と前のフレームの行列から速度を出す | 今と前のフレームのカメラの値から、それぞれ写像した位置を求めて速度を出す。履歴が無ければ偽の速度を作らない | [ポストプロセス](../02_UserGuide/post-processing.md) |
| Camera Motion Vectors | URP の共有シェーダー | Omni 版の共有シェーダーへ差し替える。写像しないカメラでは標準と同じ計算をする。最初のフレームと履歴が無いときは速度 0。XR 用は対象外 | [ポストプロセス](../02_UserGuide/post-processing.md) |
| Motion Blur | URP の Motion Blur | URP の Motion Blur は奥行きを見ずに混ぜる。奥行きを見るブラーが要る Scene には `OmniMotionBlur` と `OmniMotionBlurFeature` を使う | [ポストプロセス](../02_UserGuide/post-processing.md) |
| Picking(Scene View) | Unity の Transform の位置で当たりを判定する | 表示と同じ投影と深度で GPU の ID を描いて判定する。結果を `Hit`・`Miss`・`Unavailable` に分ける | [Picking と選択](picking.md) |
| シェーダー | URP の元のシェーダー | 標準の URP の Radial 版は同梱し、自作などは利用者の環境で生成する(どちらも `Assets/Radial` に置く)。変換できない Material は診断表示にする | [シェーダーの解析・変換・注入](shader-conversion.md) |
| Rendering Path | Forward、Forward+、Deferred、Deferred+ | Forward と Forward+ だけ。Forward のカメラがある間は Scene BRG を使わない | [Forward と Forward+](../02_UserGuide/forward-and-forward-plus.md) |
| 2D(Sprite など) | 通常どおり | 写像しない。Logical Transform の下の 2D は、写像するカメラでは描かない | [制限事項](../02_UserGuide/limitations.md) |
| DOTS／Entities Graphics | 通常どおり | 0.1 では対象外。検出すると切替とビルドを止める | [Fail Closed の方針](fail-closed.md) |
| 対応環境 | URP が動く環境 | Shader Model 4.5 以上。モバイル、WebGL 2、OpenGL ES 3.0、macOS の OpenGL は、対数を使うビルドを止める | [対応環境](../00_Overview/requirements.md) |

### 同じであること

次は標準と同じになるように作っています。違えば Omni の不具合です。

- 写像の中心にあるカメラ(Game View、Scene View の主観)から見た、物の輪郭、重なりの前後、画面上の大きさ。
- 安全域(原点から 10,000 m)の内側では、位置、遮蔽、照明、影、Lightmap が標準と同じ画面になること。
- 写像しないカメラ(RadialCamera の無いカメラ、正投影)の絵。

## 実装の式

該当なし。式は各行のページにあります。

## 限界

- 表は Omni 0.1 の実装に基づきます。Unity 6000.7.1f1 と URP 17.7.0 以外の組み合わせで、表のとおりに動くことは確かめていません。
- 外部描画経路で描く物には、Picking、Omni が管理する影、比較表示の一部がありません([外部描画経路](../04_DeveloperGuide/external-draw-paths.md))。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| モジュールの分担、描画経路、写像の値 | `DevelopmentDocs/Architecture.md` | 「描画経路」「データフロー」 |
| Pass ごとの空間の約束、深度、Motion Vectors、照明 | `Assets/Omni/Core/Documentation/ShaderApi.md` | 冒頭の表 |
| Depth Priming と深度を書く Pass、ShadowCaster と Meta、Motion Vectors の差し替え | `DevelopmentDocs/RadialGenerator.md` | 「描画・深度・照明」 |
| 影、Screen Space Shadows、SSAO、Motion Blur、Light Probe、安全域の内側が標準と同じであること | `DevelopmentDocs/OmniUniversalInvariants.md` | 「描画と照明」 |
| Scene BRG のカリング | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs` | `ShouldFailOpenCullingView` |
| 正投影で写像しないこと | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `OnBeginCameraRenderingCore` |
| Picking | `Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl` | `OmniPickingVert` |
| ビルド対象と Rendering Path の検査 | `Assets/Omni/Core/Editor/Build/OmniBuildTargetCapabilityValidator.cs`、`Assets/Omni/Core/Editor/Build/OmniForwardRenderingPathValidator.cs` | `TryValidate`、`TryValidateRenderingMode` |

## 関連

- [標準と Omni の違い(製品紹介)](../00_Overview/standard-vs-omni.md): 数式を使わない説明
- [技術仕様の読み方](index.md): 記号の約束
- [Fail Closed の方針](fail-closed.md): 止まる条件の一覧
- [数値と幾何の限界](limits.md): 崩れ始める条件
