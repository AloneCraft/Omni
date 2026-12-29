---
id: technical.performance
status: draft
description: "Omni の対数描画が標準の URP の描画に対して増やす処理(CPU、頂点、画素、ビルド)の説明、重ね描きの負荷を測った結果、性能の測り方。"
---
# 性能の特性とベンチマーク

このページは、Omni の対数描画が標準の URP の描画に対して**どこで処理を増やすか**を説明し、利用者が自分の Scene で測る方法を示します。

**数値について**: このページに実測値を載せるのは、重ね描き(同じ画素に何枚も重ねて描くこと)の負荷だけです。Scene BRG の CPU の負荷も測っています([性能](../02_UserGuide/performance.md))。重ね描きの結果は[重ね描きの実測](#重ね描きの実測)に載せます。ほかの項目は、増え方だけを書きます。

## 要点

- 主な費用の候補は、画素ごとの深度(`SV_Depth`)の書き込みと、そのための画素ごとの写像の再計算です。`SV_Depth` を書くシェーダーは、GPU の早い深度テスト(early-Z)を使えません。物が何枚も重なる場面で、差が大きくなります([重ね描きの実測](#重ね描きの実測))。
- CPU は、カメラ 1 台ごとに写像の値を準備し、Logical Transform の下の物などには Renderer ごとの値を書きます。カメラの台数と、そうした物の数に比例して増えます。
- 写像を使うカメラでは、カリングが保守的になり(描く物が減りにくい)、Scene BRG はカリングの平面で物を外しません。

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=performance" title="どこに負荷が増えるか" loading="lazy" height="360"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/api-map/index.html?area=performance)。

## 記号

| 記号 | 意味 |
| --- | --- |
| $N_c$ | 1 フレームに描くカメラの数(Game View、Scene View、Reflection Probe のカメラなど) |
| $N_p$ | Renderer ごとに値を書く物の数(Logical Transform の下の物、特殊な物) |
| $N_v,\ N_f$ | 頂点の数、画素(fragment)の数 |

## 定義

### 増える処理

標準の URP の描画を基準にした、増える処理の一覧です。量は Scene によって大きく変わります。

| 場所 | 増える処理 | 増え方 |
| --- | --- | --- |
| CPU(カメラごと) | 写像の元の解決、ハードウェアの Near・Far の決定、カメラで共有する値の配布、ViewSnapshot の公開 | $N_c$ に比例 |
| CPU(物ごと) | Logical Transform の下の物の姿勢の合成(192 bit の固定小数点)、仮数と指数の値の書き込み(MaterialPropertyBlock) | おおよそ $N_c \times N_p$。不透明の普通の MeshRenderer は、カメラごとに走査しない |
| CPU(カリング) | カメラごとに保守的な Bounds を作り、Unity 標準のカリングへ渡す。写像後の位置を必ず含む箱なので、標準より外せる物が少ない | 物の数に比例 |
| CPU(Scene BRG) | 実行中の変更を見つけるため、載せた Renderer の設定と元の Material の値を見比べる([Scene BRG](../02_UserGuide/scene-brg.md#実行中に-renderer-や-material-を変えたとき)) | 載せた Renderer と Material の数に比例。数が多いときは数フレームに分ける |
| CPU(Material の複製) | Play 中と Player で、通常の描画に使う Material の複製へ、元の Material の変更を写す | Logical Transform を持つ物が使う Material の数に比例。多いときは数フレームに分ける |
| CPU(特殊な物) | 遠い Point／Spot Light の置き直し、[OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md) の長い三角形の切り出し(倍精度) | 対象の数に比例 |
| GPU(頂点) | 写像の計算($\log_2$ と $2^{x}$ を含む)、面の属性を物理の透視補間へ戻すための値 | $N_v$ に比例 |
| GPU(画素) | 深度を求めるための写像の再計算、物理の位置と視線の復元、`SV_Depth` の書き込み | $N_f$ に比例。重ね描き(overdraw)が多いほど大きい |
| GPU(深度の前処理) | 深度を書くすべての Pass(DepthOnly、DepthNormals)も、同じ写像で `SV_Depth` を書く | 深度の Pass の画素数に比例 |
| GPU(交点方式) | 交点方式の SubShader では、画素で面と視線の交点を求める | 対象の Material の画素数に比例 |
| GPU(Scene BRG) | 写像するカメラ、影、Picking では、カリングの平面で物を外さず全部の常駐物を出す | 常駐物の数に比例 |
| ビルド | 1 本の URP のシェーダーにつき、元・Radial 版・Scene BRG 用の最大 3 本。Radial 版は選択用の Pass を足す。keyword の数は元と同じ | シェーダーの本数の足し算(掛け算ではない) |
| Editor | 対数への切替のときのシェーダーの生成、Scene BRG 用の Material の準備 | 初回の切替が重い。条件をそろえた測定は無い |

- Radial の有効・無効は keyword ではなく、実行時の値で切り替えます。そのため、variant の数は Radial によって倍になりません。代わりに、`SV_Depth` と画素ごとの再計算の費用は、写像しないカメラや恒等の物でも残ります。
- 写像と深度は品質レベルで変わりません。Omni は品質の段を持たないので、写像を簡単にして速くする設定はありません。

### 減らす方法

どれも、効果の大きさは測っていません。自分の Scene で前後を測ってください。

| 方法 | 目的 |
| --- | --- |
| URP の Renderer を Forward+ にする | Forward の Renderer で描くカメラがある間は、Scene BRG を使わず通常の Renderer で描く。Forward+ なら Scene BRG で描ける([Forward と Forward+](../02_UserGuide/forward-and-forward-plus.md)) |
| Omni Manager でベイクする | ベイクは描画を軽くするための任意の処理。未ベイクでも描ける([Omni Manager のベイク](../02_UserGuide/omni-manager-bake.md)) |
| 品質レベルの間で、variant に効く URP の設定をそろえる | URP はビルド対象の全品質レベルの和で variant を残す。Render Scale、影の解像度・距離・Cascade 数、Soft Shadows の品質、MSAA、HDR の精度は variant を増やさない。Soft Shadows の有無、追加ライトの影、Light Layers、Terrain Holes、LOD Cross Fade、Rendering Path、Renderer Feature はそろえる |
| 大きな面は必要な分だけ分割する | 分割は見た目を直すためのもの([数値と幾何の限界](limits.md))。分けすぎると頂点が増える |
| Scene BRG に向かない物を外す | [RadialSceneBatchRendererExclusion](../APIReference/CSharp/Runtime/components/radial-scene-batch-renderer-exclusion.md) で通常の経路へ残す |

### 重ね描きの実測

画面いっぱいの板を 64 枚重ねて、1 回の描画に掛かる時間を測りました。重ね描きの負荷を見るための、極端な条件です。普通の Scene の速さを表す値ではありません。

| 描き方 | 手前の板から描く | 奥の板から描く |
| --- | ---: | ---: |
| 標準の URP Lit(D32) | 3.4〜5.4 ms | 32.6〜54.0 ms |
| 対数描画(D16) | 114〜115 ms | 114〜117 ms |
| 対数描画(D24) | 113〜166 ms | 114〜136 ms |
| 対数描画(D32) | 118〜166 ms | 118〜144 ms |

- 標準の描画は、手前から描くと約 10 倍速くなります。隠れる画素を、GPU が先に捨てるためです。
- 対数描画は、描く順番を変えても、ほとんど速くなりません。画素で深度を書くため、先に捨てられないからです。
- 板 1 枚の負荷は、1920×1080 に直すと、対数描画で約 0.45 ms です。
- 幅は、2 回の起動の値です。D24 と D32 の大きい側の値は、1 回目の起動だけで出た揺れです。形式の間に、はっきりした差は確かめられません。

条件: 2026-12-22、GeForce RTX 4060 Ti、Windows の Direct3D 12、Unity 6000.6.12f1、URP 17.6.0、Editor(画面なしの起動)、3840×2160、通常の Renderer。続けて 60 回描き、GPU の完了まで待った時間を 60 で割り、6 回の中央値を取りました。記録は、開発側の「GPU 時間の測り方の誤りと、測り直し」にあります。

## 実装の式

該当なし。このページは費用の場所と測り方を書くもので、式を持ちません。

## 測り方

### 同じ Scene で、標準と対数を比べる

1. 測る Scene を用意します。Scene View を閉じるか、測るときは Game View だけを描くようにします($N_c$ を固定するため)。
2. Omni Manager で「標準レンダリング」を適用し、測ります。
3. 「対数レンダリング」を適用し、同じカメラの位置・同じ画面の大きさで測ります。
4. Editor ではなく、Development Build の Player で測ると、Editor の処理が混ざりません。

ほかに、次の条件をそろえて記録します。

- 機種(CPU、GPU)、Graphics API、Unity の版、URP の版、Omni の版
- 画面の解像度、品質レベル、URP の Renderer(Forward か Forward+)、Depth Priming の設定
- 暖機のフレーム数と、測ったフレーム数。平均ではなく、中央値と 95 パーセンタイルを見る

### Profiler の目印

Omni の CPU の処理には、Unity Profiler の目印(ProfilerMarker)が付いています。主なものは次のとおりです。

```text
Omni.Radial.Camera.Prepare            カメラごとの準備の全体
Omni.Radial.Camera.ContextResolve     写像の元の解決
Omni.Radial.Camera.Projection         投影、Near・Far、カリングの準備
Omni.Radial.Camera.RelativeFrame      カメラ相対の基準の作成
Omni.Radial.View.Publish              ViewSnapshot の公開
Omni.Radial.Camera.RendererTraversal  Renderer ごとの値の書き込みのための走査
Omni.Radial.Camera.Bounds.Build       保守的な Bounds の作成
Omni.Radial.Camera.PropertyBlock      MaterialPropertyBlock の書き込み
Omni.Logical.Transform.World          Logical Transform の親子の合成
Omni.Logical.RenderPose               描画の姿勢の組み立て
```

GPU の費用は、Unity の Frame Debugger と、GPU のプロファイラー(各社の道具)で、Pass ごとに見ます。`SV_Depth` の影響を見るときは、重ね描きの多い視点(物が何枚も重なる向き)を選びます。

### 開発で予定している測定

Omni の開発では、次の測定を予定しています。結果が出たら、条件と一緒にこのページへ載せます。

- Radial 版のシェーダーで Radial を無効にしたときと、URP の元のシェーダーとの GPU 時間の差
- `SV_Depth` だけを外したときの差(重ね描きの実測は、写像の計算の負荷も含む)
- Depth Priming の有無による差
- Windows の Direct3D 12 と、Web の WebGPU

## 限界

- 実測値は、1 つの機種の、重ね描きの条件だけです。ほかの GPU、普通の Scene、Player での値は載せていません。
- `SV_Depth` と画素ごとの写像の再計算は、合わせた負荷だけを測りました。それぞれの内訳は分けていません。
- Depth Priming の利得、分岐の両側の評価、fragment で読まれない値の費用は、まだ測っていません。
- Scene View と Game View を同時に描くと、カメラごとの準備が 2 回になります。Editor での測定値を、Player の性能として扱わないでください。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| Profiler の目印の名前 | `Assets/Omni/Core/Runtime/Diagnostics/OmniPerformanceMarkers.cs` | `RadialCameraPreparation`、`RadialCameraContextResolve`、`RadialCameraProjection`、`RadialCameraRelativeFrame`、`RadialViewPublish`、`TransformWorld`、`RenderPose` ほか |
| 目印を置いている処理 | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `PrepareCamera`、`OnBeginCameraRenderingCore` |
| 費用の候補(`SV_Depth`、画素ごとの再計算)、Radial を keyword にしない理由、シェーダーの本数の増え方 | `DevelopmentDocs/ShaderVariantPolicy.md` | 「Radial の描画」「増え方の構造」「計測計画」 |
| 品質の設定と variant の関係 | 同上 | 「品質・能力・内容の分担」 |
| 重ね描きの実測値と測り方 | `DevelopmentDocs/VerificationArtifacts/LargeWorld/H2RemainingResults.md` | 「GPU 時間の測り方の誤りと、測り直し」 |
| 過去の性能値を合格の閾値にしないこと、記録の残し方 | `DevelopmentDocs/Verification.md` | 「証拠の原則」「実行記録」 |
| Forward のカメラでは Scene BRG を使わないこと | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | 項目 1 |

## 関連

- [性能(ユーザーガイド)](../02_UserGuide/performance.md): 性能のための設定
- [レンダリングパイプライン](rendering-pipeline.md): 処理が起きる場所
- [深度バッファと深度の精度](depth.md): `SV_Depth` を書く理由
- [Scene BRG](../02_UserGuide/scene-brg.md): まとめて描く経路
