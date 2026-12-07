---
id: technical.coordinate-spaces
status: draft
description: "論理空間(写像前)と描画空間(写像後)、カメラ相対、仮数と指数の表現、カメラが動いたときにどの値が変わるかの定義。巨大な絶対座標を float にしない規則。"
---
# 座標空間

Omni の位置は、高精度の論理空間で持ち、カメラからの差を取ってから、GPU が扱える有限の値へ変えます。このページは、その途中の空間と、空間ごとに値をどの形で持つかを定義します。

## 要点

- 位置の正本は論理空間の固定小数点数(`Scalar`、Q95.96)です。Unity の `Transform` の `float` の値は、表示のための写しです。
- GPU へ渡すのは、写像の中心(通常は Camera の目)からの**差**だけです。差は CPU が論理空間の精度で求め、共通の 2 の指数と `float` の仮数に分けて渡します。巨大な絶対座標を `float` にしません。
- GPU は差を写像して描画空間(写像後)の位置を作り、回転だけの view 行列と投影行列でラスタライズします。照明と影は、写像前の差から作る物理の位置で計算します。

## 記号

| 記号 | 意味 | 空間 | 形 |
| --- | --- | --- | --- |
| $\mathbf{P}$ | 物体の点の位置 | 論理空間(写像前)の絶対座標 | `Scalar` × 3(Q95.96) |
| $\mathbf{C}$ | 写像の中心 | 論理空間の絶対座標 | `Scalar` × 3 |
| $\mathbf{E}$ | 目(描画する Camera の位置) | 論理空間の絶対座標 | `Scalar` × 3 |
| $\mathbf{p}$ | 中心からの差 $\mathbf{P} - \mathbf{C}$ | 論理空間の相対座標 | CPU では `Scalar` × 3、GPU へは仮数と指数 |
| $\mathbf{m}$, $e$ | $\mathbf{p} = \mathbf{m}\cdot 2^{e}$ の仮数と指数 | 論理空間の相対座標 | `float` × 3 と `float`(整数値) |
| $\mathbf{p}'$ | 写像後の相対位置 $\hat{\mathbf{u}}\,F(\lVert\mathbf{p}\rVert)$ | 描画空間(写像後) | `float` × 3 |
| $R$ | 回転だけの view 行列(Unity の Z の反転を含む) | | `float` 3×3 |
| $P_{\text{proj}}$ | Camera の投影行列($n_{hw}$, $f_{hw}$) | | `float` 4×4 |

通常の Camera では $\mathbf{C} = \mathbf{E}$(自己中心)です。観察カメラ([RadialObserverRig](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md))や比較表示では、中心と目が別になります。以下、特に断らない限り $\mathbf{C} = \mathbf{E}$ とします。

## 定義

### 空間の流れ

<iframe class="omni-interactive" src="../../Shared/Interactive/coordinate-notation/index.html" title="座標空間の記号を図で確かめる" loading="lazy" height="640"></iframe>

[座標図を単独で開く](../../Shared/Diagrams/coordinate-spaces.svg)

$$
\mathbf{p} = \mathbf{P} - \mathbf{C} \quad(\text{CPU、Q95.96})
$$

$$
\mathbf{p} = \mathbf{m}\cdot 2^{e} \quad(\text{CPU から GPU へ})
$$

$$
\mathbf{p}' = \hat{\mathbf{u}}\,F(d), \quad d = \lVert\mathbf{m}\rVert\,2^{e}, \quad \hat{\mathbf{u}} = \mathbf{m}/\lVert\mathbf{m}\rVert \quad(\text{GPU})
$$

$$
\mathbf{x}_{\text{clip}} = P_{\text{proj}}\begin{pmatrix} R\,(\mathbf{p}' - \mathbf{e}') \\ 1 \end{pmatrix}, \quad \mathbf{e}' = \hat{\mathbf{u}}_E\,F(\lVert\mathbf{E} - \mathbf{C}\rVert)
$$

自己中心の Camera では $\mathbf{e}' = \mathbf{0}$ です。view 行列は回転だけで、平行移動を含みません。写像後の値へ大きな平行移動を足すことはありません。

### 論理空間と描画空間

| | 論理空間(写像前) | 描画空間(写像後) |
| --- | --- | --- |
| 何を表すか | 物体の本当の位置と大きさ | GPU がラスタライズに使う位置 |
| 単位 | m | Unity の距離の単位 |
| 正本の形 | `Scalar`(Q95.96)、`Position3`、`Quaternion` | `float` |
| 使う所 | 物理、照明、影、Probe、カリングの判定、Inspector の値 | 頂点の clip 座標、深度、画面上の位置 |
| 原点 | ワールドの原点(Logical の座標) | 写像の中心 |

写像は中心からの向きを保つので、自己中心の Camera では、同じ点は両方の空間で画面の同じ画素に写ります。違うのは奥行きだけです([放射対数写像の定義](radial-mapping.md))。

### 仮数と指数

3 成分は 1 つの指数を共有します。指数は、3 成分のうち絶対値が最大の成分の最上位ビットの位置です。

$$
e = \max_{i}\,\left\lfloor \log_2 \lvert p_i \rvert \right\rfloor, \qquad m_i = p_i \cdot 2^{-e}
$$

- $2^{-e}$ を掛ける操作は、固定小数点の生の整数のビットシフトです。丸めは、最後に `float` へ変えるときの 1 回だけ(最近接偶数)です。
- 最大の成分の仮数は $[1, 2)$ に入るので、仮数の相対の刻みは $2^{-23}$ です。位置の刻みは $\lVert\mathbf{p}\rVert$ に比例し、原点からの距離には依りません。
- 0 の成分は指数の決定に入れません(極小の値で長さの 2 乗が下限を割るのを防ぐため)。
- 物体の形を表す基底(物体座標から論理空間への 3×3)も、共通の指数と `float` の行列に分けて渡します。頂点の論理空間の差は、物体の中心の差と、基底を掛けた頂点の位置を、大きい方の指数にそろえて足して作ります(`RadialAddExponentVectors`)。

### 照明と影に渡す物理の位置

照明・影・Probe は、写像後の位置を使いません。写像前の差を `float` へ戻し、Unity の Camera の位置を足した「物理の位置」を使います。

$$
\mathbf{p}_{\text{phys}} = (\mathbf{P} - \mathbf{E}) + \mathbf{c}_{\text{unity}}
$$

$\mathbf{c}_{\text{unity}}$ は URP の `_WorldSpaceCameraPos`(Unity の Camera の位置)です。影を落とす側と受ける側が同じ式を使うので、Unity の `Transform` が写しになっていても、両者と URP の影の行列が同じ空間にそろいます([ライティングを評価する空間](lighting-space.md)、[シャドウの処理](shadows.md))。

### 安全域

Unity の `Transform` が論理の値を `float` で正しく表せる範囲を、安全域と呼びます。標準の値は $10^{4}$ m です($10^{4}$ m での `float` の刻みは約 1 mm)。

- 安全域の中の物は、Unity の `Transform` に論理の値をそのまま `float` にして書きます。標準の描画でも、Omni の描画でも同じ位置に見えます。
- 安全域の外の物は、Unity の `Transform` の値を正本として使いません(表示のための写しにします)。Omni の対数描画だけが、上の差の流れで描きます。
- 安全域の外にあり、Unity の位置が原点から $2^{16}$ m より遠い Camera には、$2^{16}$ m の格子の端数を Unity の位置として与えます。影の行列などが Camera の近くで有限の値を保つためです。

## カメラが動いたとき

![左は論理空間を上から見た図で、物体 P は動かず、カメラが C から C′ へ動くと、差 Δ = P − C が Δ′ = P − C′ に変わる。右上は写像後の位置 F(Δ) と F(Δ′)。右下は値ごとに、変わらない(=)か変わる(≠)か: P =、C ≠、P − C ≠、m と e ≠、M =、F =、R =。](../../Shared/Diagrams/camera-move-transform.svg)

| 値 | カメラが平行に動いたとき | カメラが回ったとき |
| --- | --- | --- |
| 物体の位置 $\mathbf{P}$(論理空間) | 変わらない | 変わらない |
| 中心 $\mathbf{C}$ | 変わる | 変わらない |
| 差 $\mathbf{p}$、仮数 $\mathbf{m}$、指数 $e$ | すべての物で変わる | 変わらない |
| 写像後の位置 $\mathbf{p}'$ | 変わる(物ごとに違う量で。剛体の平行移動ではない) | 変わらない |
| View Scale $M$、写像 $F$ | 変わらない | 変わらない |
| view 行列 $R$ | 変わらない | 変わる |
| 物理の位置 $\mathbf{p}_{\text{phys}}$ | Unity の Camera の位置との和として変わる | 変わらない |

差と仮数・指数は、Camera ごと・フレームごとに CPU が作り直し、物体ごとの `MaterialPropertyBlock`、Camera ごとの共有の値、Scene BRG の Camera ごとのインスタンスのデータへ書きます。値が前と同じなら書き込みを省きます。

## 実装の式

### 物体ごとの値(精度を保証する経路)

`Omni.Logical.Transform` を持つ物は、物体の中心の差 $\mathbf{p}_o = \mathbf{P}_o - \mathbf{C}$ と、基底 $B$ を、それぞれの指数 $e_o$、$e_B$ で渡します。頂点(物体座標 $\mathbf{v}$)の差は次のとおりです。

$$
\mathbf{p} = \mathbf{m}_o\,2^{e_o} + (B_m\,\mathbf{v})\,2^{e_B}
$$

2 つの項は、大きい方の指数にそろえてから足します。指数の差は $-126$ から $0$ に収めます。

### 共有の値を使う経路(安全域の中の普通の物)

`Omni.Logical.Transform` を持たない普通の Renderer は、Unity のワールド座標 $\mathbf{w}$(`unity_ObjectToWorld` で求める `float`)に、Camera ごとの共有の値「ワールドの原点 − 中心」$\mathbf{o} = \mathbf{O} - \mathbf{C}$ を指数をそろえて足します。

$$
\mathbf{p} = \mathbf{o} + \mathbf{w}
$$

この経路は、`float` のワールド座標で十分な精度がある物だけが通ります。

### 写像後から論理空間へ戻す

Decal Projector と Screen Space Shadows は、深度バッファの写像後の位置から論理空間の位置を戻します。逆写像の結果は $\log_2 d$ のまま扱い、仮数と指数で返します(`RadialUnmapRelativeExponent`)。絶対のワールド座標へは、最後に指数をそろえて「中心 − ワールドの原点」を足すときだけ戻します。小さな写像後の距離を大きな絶対座標へ足してから引くと、失われた仮数の桁を逆写像が増幅するためです。

## 限界

- 論理空間の範囲は $\pm 2^{95}$ m(約 $\pm 3.96\times10^{28}$ m)、刻みは $2^{-96}$ m です([論理数値の表現と精度](logical-numbers.md))。
- GPU の差の相対の刻みは `float` の仮数($2^{-23}$ 程度)です。カメラから $r$ の距離の物は、およそ $r\cdot 2^{-23}$ の刻みで位置が決まります。
- 物理の位置へ戻すときは、指数を $\pm 80$ に収めます。影の錐台の外の遠い物で、無限大を影の計算へ渡さないためです。
- 指数の足し合わせで、指数の差が 126 を超える小さい方の項は 0 になります。

## 数値の例

原点から 1 天文単位($1.496\times10^{11}$ m)離れた物を、10 m 離れた Camera で見る場合です。`float` の刻みは $2^{\lfloor\log_2 x\rfloor - 23}$ で計算しました。

| 表し方 | 値の大きさ | 刻み |
| --- | --- | --- |
| 絶対座標を `float` で持つ | $1.496\times10^{11}$ m | 16 384 m |
| 絶対座標を `double` で持つ | $1.496\times10^{11}$ m | $3.05\times10^{-5}$ m |
| 論理空間の `Scalar` | $1.496\times10^{11}$ m | $1.26\times10^{-29}$ m |
| GPU へ渡す差(仮数と指数) | 10 m | $9.54\times10^{-7}$ m |

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| GPU の流れ、写像後の値へ平行移動を足さない規則 | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | 冒頭の注記、`RadialAddExponentVectors`、`RadialSampleRelativeExponent`、`RadialUnmapRelativeExponent` |
| 頂点の差の組み立て、回転だけの view、物理の位置 | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | 冒頭の注記、`OmniRadialCenterRelative`、`OmniRadialObjectSample`、`OmniRadialObjectToCameraRelative`、`OmniRadialCameraRelativeToView`、`OmniRadialShadowPhysicalPosition`、`OmniRadialReconstructProjectorWorldPosition` |
| 仮数と指数への分け方 | `Assets/Omni/Core/Runtime/Rendering/Radial/DrawTransform.cs` | `TryCreate`、`TryEncodeVector`、`TryEncodeMatrix`、`ExponentFor`、`ZeroExponent` |
| 安全域 | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit`(10 000 m) |
| 安全域の外の Camera の位置 | `Assets/Omni/Core/Runtime/Render/RadialCameraPhysicalOrigin.cs` | `OriginGridSize`($2^{16}$ m)、`TryResolveOrigin` |
| データの流れと責務 | `DevelopmentDocs/Architecture.md` | 「データフロー」 |

## 関連

- [放射対数写像の定義](radial-mapping.md): 写像 $F$
- [論理数値の表現と精度](logical-numbers.md): `Scalar` の範囲と刻み
- [Logical 座標と描画座標](../04_DeveloperGuide/logical-and-render-coordinates.md): コードから扱う方法
- [ライティングを評価する空間](lighting-space.md): 物理の位置を使う理由
- [DrawTransform](../APIReference/CSharp/Runtime/rendering/draw-transform.md): 物体ごとの値を作る公開 API
