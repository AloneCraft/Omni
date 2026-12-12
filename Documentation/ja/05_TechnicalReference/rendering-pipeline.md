---
id: technical.rendering-pipeline
status: draft
description: "Omni がカメラごとに写像の値を準備し、通常の Renderer・Scene BRG・Terrain・VFX・外部描画経路へ配って GPU で描くまでの流れと、CPU と GPU の分担。"
---
# レンダリングパイプライン

Omni は、**カメラ 1 台ごとに写像の値を CPU で 1 回準備し、すべての描画経路が同じ値を読んで GPU で写像します**。このページは、その流れと CPU・GPU の分担を、利用者が描画を組み立てるのに必要な範囲で定義します。

写像そのものの式は [放射対数写像の定義](radial-mapping.md) にあります。

## 要点

- 写像の値(写像の中心、View Scale $M$、ハードウェアの Near・Far)は、URP がカメラを描く直前にカメラごとに決まります。同じフレームに Game View と Scene View があっても、値は混ざりません。
- CPU は、物体と写像の中心の**差**を高精度(写像前、論理空間)で求め、有限な仮数と 2 の指数にして渡します。GPU は、その値から頂点の写像、画素ごとの深度、物理の位置での照明を行います。
- 描画経路は 5 つ(通常の Renderer、Scene BRG、Terrain、VFX Graph、外部描画経路)です。どの経路も同じ空間の約束(位置、深度、照明、Picking)を満たします。

## 記号

| 記号 | 意味 | 単位 |
| --- | --- | --- |
| $\mathbf{p}$ | 物体の点の位置(論理空間、写像前) | m |
| $\mathbf{c}$ | 写像の中心。通常は描画するカメラの位置(論理空間、写像前) | m |
| $\Delta\mathbf{p}$ | 中心から見た相対位置。$\Delta\mathbf{p} = \mathbf{p} - \mathbf{c}$(写像前) | m |
| $\mathbf{m},\ k$ | $\Delta\mathbf{p}$ を $\mathbf{m}\cdot 2^{k}$ と表したときの仮数(単精度の 3 成分)と指数(整数) | なし |
| $M$ | View Scale。$M = n / n_L$($n$ は Camera の Near、$n_L$ は論理 Near) | Unity の距離の単位 ÷ m |
| $n_{hw},\ f_{hw}$ | 描画の間だけ Camera に設定するハードウェアの Near と Far(描画空間) | Unity の距離の単位 |
| $\mathbf{p}'$ | 写像後の相対位置(描画空間) | Unity の距離の単位 |

## 定義

### 流れ

![CPU の帯に 1〜4 と 5a〜5e、GPU の帯に 6〜9 の段がある流れの図。3 から 5b へ点線がある。](../../Shared/Diagrams/pipeline-flow.svg)

| 段 | 何をするか | 空間 |
| --- | --- | --- |
| 1 | 位置・回転・Scale の正本(`Position3`、`Quaternion`、[Logical Transform](../02_UserGuide/logical-transform.md))。巨大な絶対座標のまま保つ | 論理空間 |
| 2 | カメラごとの準備。写像の元と、写像するかどうかを決め、ハードウェアの Near・Far を設定する | — |
| 3 | 値の配布。カメラごとの値(camera packet)をシェーダーへ配り、同じ内容の [ViewSnapshot](../APIReference/CSharp/Runtime/rendering/view-snapshot.md) を公開する | 写像前の差 |
| 4 | Unity 標準のカリング。カメラごとに作った保守的な Bounds(写像後の位置を必ず含む箱)を使う | 描画空間 |
| 5a〜5e | 描画経路ごとに、値を物体へ渡して描画命令を出す(下の表) | — |
| 6 | 頂点の写像 $\mathbf{p}' = \hat{\mathbf{u}}\,F(d)$ | 描画空間 |
| 7 | 画素ごとに写像した深度を `SV_Depth` へ書く([深度バッファと深度の精度](depth.md)) | 描画空間 |
| 8 | 照明は写像前の物理の位置で計算する([ライティングを評価する空間](lighting-space.md)) | 物理の位置 |
| 9 | Game View、Scene View、Player、Scene View の Picking([Picking と選択](picking.md)) | — |

3 から 5b への点線は、Scene BRG のカリングが、カメラのコンポーネントの Entity ID で ViewSnapshot を読むことを表します。Camera の GameObject ではなく、Camera コンポーネントを単位にしています。

### カメラごとの準備(段 2)

準備は、URP がカメラを描く直前(`beginCameraRendering`)に行います。

1. **写像の元を決める。** 次の順に探し、最初に見つかったものを使います。
   1. そのカメラ自身の、有効な [RadialCamera](../APIReference/CSharp/Runtime/components/radial-camera.md)
   2. 観察カメラの登録([RadialObserverRig](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md) など。写像の中心と目の位置が別になる)
   3. Editor が Scene View に与える写像の元
2. **写像しないカメラを決める。** 次のどれかなら、恒等(写像しない値)を配ります。値を配らないのではなく、恒等の値を書き込みます。前のカメラの値が残らないようにするためです。
   - 対数描画が無効
   - 写像の元が見つからない
   - 正投影のカメラ
3. Preview と Reflection の種類のカメラにも、写像しない値を配ります。
4. **カリングの前に置き直すもの。** 原点から遠い Point Light・Spot Light を、そのカメラの近くの位置へ一時的に置きます。[OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md) を付けた長い三角形は、視点の近くの部分を CPU で切り出します。
5. **ハードウェアの Near と Far を決める。** Near は論理 Near より奥を切らない側へ倒し、Far は対象が入るまで広げます([View Scale と Near・Far](view-scale-and-clipping.md))。どちらも描画の間だけ設定し、描き終わったら元へ戻します。

### 描画経路(段 5)

| 経路 | 対象 | 値の受け取り方 | 主な条件 |
| --- | --- | --- | --- |
| 5a 通常の Renderer | Radial 対応の Material を持つ MeshRenderer など | 不透明の普通の MeshRenderer は、カメラで共有する値と Unity の物体の行列だけで描く(カメラごとに Renderer を走査しない)。Logical Transform の下の物と特殊な物は、Renderer ごとの MaterialPropertyBlock に仮数と指数を書く | Logical Transform の下で Material が Radial に対応しない物は、写像するカメラでは描かない([Fail Closed の方針](fail-closed.md)) |
| 5b Scene BRG | Scene の Renderer を BatchRendererGroup でまとめて描く([Scene BRG](../02_UserGuide/scene-brg.md)) | GPU のバッファに物体ごとの値を置き、カリングのときに ViewSnapshot を読む | URP Forward の Renderer で描くカメラがある間は使わず、5a で描く([Forward と Forward+](../02_UserGuide/forward-and-forward-plus.md)) |
| 5c Terrain | Terrain の地表 | 保存しない区画(patch)を作って描く | 5 レイヤー以上の Terrain は区画を作らず、Unity の Terrain のまま描く。写像しないカメラの間は区画を隠す([Terrain](../02_UserGuide/terrain.md)) |
| 5d VFX Graph | Visual Effect の出力 | 取り込みのときに出力シェーダーへ注入した処理が、カメラで共有する値を読む。原点から遠い VFX は、カメラごとの表(最大 32 個)から値を読む | Renderer の MaterialPropertyBlock は VFX の出力に届かない([VFX Graph](../02_UserGuide/vfx-graph.md)) |
| 5e 外部描画経路 | Omni が集めない独自の描画 | `ExternalDrawPaths.Register` で要件を登録し、カメラごとの値を使う([外部描画経路](../04_DeveloperGuide/external-draw-paths.md)) | Picking、Omni が管理する影、比較表示の一部は、外部経路では使えない |

### CPU と GPU の分担

![CPU の列に 1〜5、GPU の列に 6〜10 の式がある図。2・3・4 から GPU の列へ矢印があり、m, k、log₂M、n_hw, f_hw を渡す。](../../Shared/Diagrams/gpu-cpu-split.svg)

| 番号 | 側 | すること |
| --- | --- | --- |
| 1 | CPU | 物体と写像の中心の差 $\Delta\mathbf{p}$ を、192 bit の固定小数点(Q95.96)で求める([論理数値の表現と精度](logical-numbers.md)) |
| 2 | CPU | $\Delta\mathbf{p}$ を仮数 $\mathbf{m}$ と指数 $k$ に分ける。巨大な絶対座標は `float` にしない |
| 3 | CPU | $\log_2 M$ を求める。$M$ そのものは渡さない |
| 4 | CPU | ハードウェアの Near と Far を決める。Far と Near の比は $2^{20}$ 以下に収める([数値と幾何の限界](limits.md)) |
| 5 | CPU | Unity 標準のカリングへ渡す保守的な Bounds を作る |
| 6〜8 | GPU | 頂点ごとに写像の量 $x$ と写像後の距離 $F$ を求め、クリップ空間へ投影する |
| 9 | GPU | 画素ごとに写像をもう一度計算し、深度を書く |
| 10 | GPU | 物理の位置で照明を計算する。法線はヤコビ行列 $J$ の逆転置で変換する |

## 実装の式

### カメラで共有する値

シェーダーに配る曲線の値(`_OmniRadialCamera_Curve` と、Material 側の `_RadialGlobal_*`)は、次の 4 成分です([グローバルのプロパティ](../APIReference/ShaderProperties/globals.md))。

| 成分 | 値 |
| --- | --- |
| x | 写像の係数 $S$。常に 1 |
| y | 写像の有無。0 = 写像する(`OMNI_RADIAL_MODE_SMOOTHLOG`)、−1 = 写像しない(`OMNI_RADIAL_MODE_IDENTITY`) |
| z | 予約(0) |
| w | $\log_2 M$ |

シェーダーは x と z を読みません。

### 物体ごとの値

$$
\Delta\mathbf{p} = \mathbf{p} - \mathbf{c} \quad(\text{論理空間の固定小数点で計算}), \qquad \Delta\mathbf{p} = \mathbf{m}\cdot 2^{k}
$$

GPU が写像へ入れる量は $x = \log_2\lVert\mathbf{m}\rVert + k + \log_2 M$ です。ここから先の式は [放射対数写像の定義](radial-mapping.md) の「実装の式」と同じです。

- 物体の Unity の Transform(`float`)は表示用の写し(Proxy)で、正本ではありません。原点から遠い物の位置は、Unity の Transform からは求めません。
- カメラの位置も、GPU へ絶対座標の `float` として渡しません。物体ごとの相対位置と、カメラ相対の基準だけで投影します。
- 外部描画経路は、`Omni.Rendering.Radial.DrawTransform.TryCreate` で同じ物体ごとの値を作れます。

### Renderer の Bounds

写像を使う間、`Renderer.bounds` は描画するカメラによって変わります。交差・包含・距離の判定には、描画用の変更を受ける前の物理範囲を使います。

URP Forward で、カメラ自身を写像の中心とする単眼の透視投影では、通常の描画距離でカリングできる Mesh に物理 Bounds を使います。通常の Unity の骨格を使い、全材質が不透明な `SkinnedMeshRenderer` も対象です。骨の動きに追従する現在の Bounds や外部で指定した Bounds を使うため、カリング用に広げた箱が離れた Reflection Probe と重なっても反射の選択に影響しません。透明な材質を含む骨格には、描画順を保つために写像後の中心を使います。

通常の Renderer がカメラ別の Bounds を使い、Light Probes が `Blend Probes`、Anchor Override が未設定、静的 Lightmap が未割り当ての場合、Omni は切り替え前の Bounds の中心を保ちます。カリング用の箱をその中心から広げて、写像後の形状を含めます。Unity はこの中心で Light Probe を評価します。

## 限界

- 対応する URP の Renderer は Forward と Forward+ だけです。Deferred と Deferred+ は使えません([Fail Closed の方針](fail-closed.md))。
- URP Forward の Renderer で描くカメラがある間は、Scene BRG を使いません。Forward の追加ライトは物体ごとの一覧で渡り、BatchRendererGroup の物体はその一覧を読めないためです。
- DOTS と Entities Graphics の描画は、0.1 では対数描画の対象外です。
- XR の Camera MotionVectors は対象外です。
- 2D の Renderer(Sprite など)は写像しません。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| カメラごとの準備の順番、写像の元の決め方、恒等にする条件 | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `OnBeginCameraRendering`、`OnBeginCameraRenderingCore` |
| 普通の MeshRenderer は共有の値だけで描くこと、MaterialPropertyBlock の書き込み | 同上 | クラスの注記、`WriteRadialTransformParameters`、`WriteGpuFrameParameters` |
| 遠い光の置き直し | `Assets/Omni/Core/Runtime/Render/RadialLightPresentation.cs` | `Prepare` |
| 長い三角形の切り出し | `Assets/Omni/Core/Runtime/Render/OmniNearPatchSystem.cs` | `Prepare` |
| カメラごとの ViewSnapshot | `Assets/Omni/Core/Runtime/Render/RadialViewRegistry.cs` | `TryGetCurrent` |
| Scene BRG のカリング | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs` | `ShouldFailOpenCullingView` |
| Forward のカメラがある間は Scene BRG を使わないこと | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchRendererService.cs` | `FindForwardPerObjectLightCamera`、`BlockForForwardRendering` |
| Terrain の区画 | `Assets/Omni/Core/Runtime/Render/RadialTerrainPatchRegistry.cs` | `RadialTerrainBackendState` |
| 遠い VFX の表 | `Assets/Omni/Core/Runtime/Render/RadialVfxAnchorTable.cs` | `Capacity`(32) |
| 外部描画経路の入口 | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs` | `Register` |
| 保守的な Bounds | `Assets/Omni/Core/Runtime/Render/RadialRendererBoundsRegistry.cs` | クラスの注記 |
| 曲線の値の成分 | `DevelopmentDocs/Architecture.md` | 「描画経路」 |
| モジュールの分担とデータの流れ | `DevelopmentDocs/Architecture.md` | 「データフロー」 |

## 関連

- [放射対数写像の定義](radial-mapping.md): 段 6 と段 7 の式
- [座標空間](coordinate-spaces.md): 論理空間と描画空間、カメラ相対
- [View Scale と Near・Far](view-scale-and-clipping.md): ハードウェアの Near と Far の決め方
- [Unity 標準の描画との技術的な違い](differences-from-urp.md): 標準の URP との違いの一覧
- [描画経路(ユーザーガイド)](../02_UserGuide/rendering-pipeline.md): 描画経路の使い分け
- [外部描画経路](../04_DeveloperGuide/external-draw-paths.md): 5e を自分で作る
