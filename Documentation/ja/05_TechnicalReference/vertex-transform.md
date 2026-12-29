---
id: technical.vertex-transform
status: draft
description: "頂点で写像する方式の性質(輪郭は標準と同じ、面の途中の奥行きはずれる)、大きな三角形で起きるずれ、その対処(交点方式・奥行き対数補間・近傍切り出し)。"
---
# 頂点変換と大きな三角形

Omni の対数描画は、Mesh の頂点を写像してラスタライズします。このページは、頂点で写像する方式の性質と、大きな三角形で起きる奥行きのずれ、その対処の方式を定義します。

方式の呼び名は次の 4 つです。

| 呼び名 | 何をするか | 製品での扱い |
| --- | --- | --- |
| 奥行き線形補間 | 写像後の頂点の $z$ を、GPU が三角形の中で直線に補間したまま深度にする | 使わない(最初の方式。比較のための検証の Scene だけ) |
| 奥行き対数補間 | 頂点の位置を補間して、画素で元の面上の点を戻し、写像して深度にする | 交点方式を使えない環境(WebGPU、Metal など) |
| 交点方式 | 画素の視線と、三角形の 3 頂点が作る面の交点から、深度と照明の位置を作る | Direct3D 12、Vulkan |
| 近傍切り出し | CPU が、目の近くに入るとても長い三角形を切り出し、小さな Mesh として描き足す(`OmniNearPatch`) | 付けた物(どの環境でも) |

## 要点

- 写像は目からの向きを保つので、自己中心の Camera では、数式上、頂点だけを写像した三角形の**輪郭(画面上の三角形)は標準と同じ**です。違うのは三角形の中の奥行きだけです。
- 写像後の三角形は平らですが、本当の面を写像したものは曲面です。三角形が目からの距離に比べて大きいほど、途中の奥行きが大きくずれます。Omni は奥行きを画素ごとに作り直して(`SV_Depth`)、このずれを消します。
- 奥行き対数補間は式の上では正確ですが、とても長い三角形を目の近くで見ると、GPU の補間の桁が足りずに崩れることがあります。交点方式はこの補間に頼りません。

## 記号

| 記号 | 意味 | 空間 |
| --- | --- | --- |
| $\mathbf{p}_i$ | 三角形の頂点 $i$ の、目からの差 | 論理空間 |
| $\mathbf{p}'_i = s_{t,i}\,\mathbf{p}_i$ | 写像後の頂点。$s_{t,i} = F(d_i)/d_i$ | 描画空間 |
| $\lambda_i$ | 画面上の重心座標 | 画面 |
| $T$ | 元の三角形(論理空間で平らな面) | 論理空間 |
| $T'$ | 写像後の頂点を結んだ平らな三角形 | 描画空間 |
| $F(T)$ | 元の三角形の各点を写像した曲面 | 描画空間 |

## 定義

### 頂点で写像する

頂点シェーダーは、各頂点を写像し、回転だけの view 行列と投影行列で clip 座標にします([座標空間](coordinate-spaces.md))。

$$
\mathbf{p}'_i = \hat{\mathbf{u}}_i\,F(d_i) = s_{t,i}\,\mathbf{p}_i, \qquad \mathbf{x}_i = P_{\text{proj}}\begin{pmatrix} R\,\mathbf{p}'_i \\ 1 \end{pmatrix}
$$

ラスタライザが描くのは、$\mathbf{x}_i$ を結ぶ平らな三角形 $T'$ です。

### 数式上の輪郭は標準と同じ

$\mathbf{p}'_i$ は $\mathbf{p}_i$ と同じ視線の上にあるので、画面上の頂点の位置は写像の前後で同じです。画面上の三角形は頂点で決まるので、$T'$ と $T$ は画面上で同じ三角形になり、どの画素を覆うかも同じです。辺は画面上で直線のままです。

実際の GPU では、投影した頂点の位置に丸め誤差が生じます。辺が画素中心のすぐ近くを通ると、その画素を覆うかどうかが標準描画と対数描画で分かれることがあります。交点方式で深度を計算し直しても、ラスタライズで覆わなかった画素は描けません。

### 途中の奥行きはずれる

画素の視線は、$T'$ と $F(T)$ に別の点で当たります。$F$ は距離について上に凸なので、$F(T)$ は $T'$ から目の向きへ膨らみます。

![写像後の空間を横から見た図。論理空間で平らな面(断面は直線 y = −1)を写像した曲線(青)と、写像後の 2 頂点 A′、B′ を結ぶ直線(橙)。目 E からの 1 本の視線は、曲線の点 F(d) と直線の点 z_lin に当たる。4 つに分けた場合(緑の破線)は曲線に近づく。](../../Shared/Diagrams/long-triangle.svg)

奥行き線形補間は $T'$ の奥行きをそのまま使うので、ずれがそのまま深度の誤りになります。ずれは三角形の大きさと目からの距離の比で決まり、三角形を細かく分けるほど小さくなります。片方の頂点が目の後ろにある三角形では、$T'$ が目のすぐ前を通るので、遠くの面が手前に描かれます。

### 奥行き対数補間

頂点シェーダーは、物体座標の位置 $\mathbf{v}_i$ と重み $w_i = s_{t,i} / s_t(\mathbf{0})$ を、$(\mathbf{v}_i\,w_i,\; w_i)$ として varying で渡します。GPU が透視補間した値を割ると、元の三角形 $T$ の上の点になります。

$$
\mathbf{v} = \frac{\sum_i \lambda_i\,\mathbf{v}_i\,w_i / w'_i}{\sum_i \lambda_i\,w_i / w'_i} = \frac{\sum_i \lambda_i\,\mathbf{v}_i / w_i^{\text{clip}}}{\sum_i \lambda_i / w_i^{\text{clip}}}
$$

$w'_i = s_{t,i}\,w_i^{\text{clip}}$ は写像後の clip の $w$、$w_i^{\text{clip}}$ は写像前の点の clip の $w$ です。画素シェーダーは、この点を写像して投影し、`SV_Depth` に書きます。照明の位置も同じ点から作ります([ライティングを評価する空間](lighting-space.md))。導き方は [深度バッファと深度の精度](depth.md#奥行き対数補間の重み) にあります。

式の上では正確ですが、補間は GPU の単精度で行われます。三角形がとても長く、見えている範囲が三角形のごく一部のとき、隣り合う画素の重心座標の差が単精度の刻みより小さくなり、どの画素も同じ位置へ戻って奥行きが崩れることがあります。

### 交点方式

交点方式は、補間に頼らずに面上の点を求めます。

1. 頂点シェーダーは、物体座標の位置と、論理空間の差(仮数と指数)を、補間なし(`nointerpolation`)で渡します。
2. 画素シェーダーは、三角形の 3 頂点の値を読みます(`GetAttributeAtVertex`。DXC と Shader Model 6.1 の barycentrics が要ります)。
3. 面の向きは、3 頂点の物体座標の外積です。頂点の法線は使いません。
4. 画素の視線は、画素の位置と投影行列から作ります(写像は視線の向きを保つため)。
5. 面までの距離を、目に最も近い頂点から測り、視線と面の交点 $\mathbf{X}$ を求めます。
6. $\mathbf{X}$ を写像して投影し、深度にします。照明の位置は $\mathbf{X}$ に Unity の Camera の位置を足したものです。模様・法線は、$\mathbf{X}$ の 3 頂点に対する重心座標で、3 頂点の値を重み付けします。

面までの距離と交点は、次のどちらかの座標系で求めます。

- **物体座標**: CPU が「目の位置を物体座標で表した値」を `float` 2 つ(上位と下位)で渡す物(Scene BRG と、近傍切り出しの対象)。とても長い物でも、長さ方向の大きな値が交点の計算に入りません。この経路では重心座標が正確なので、三角形の外を指す画素は捨てます(すき間を作らないよう、外側へ $10^{-3}$ だけ許します)。
- **論理空間の Camera からの差**: 上の値が渡されない物(`MaterialPropertyBlock` で描く物、ほかの BRG、DOTS)。

生成したシェーダーは、交点方式の SubShader を先に、奥行き対数補間の SubShader を後に置きます。交点方式を使えない環境では、Unity が自動で後の SubShader を選びます。選ばれた方は、Console に 1 回だけ出ます。交点方式の SubShader を持つのは、変換した URP の Lit、Simple Lit、Unlit、Baked Lit です。手書きのシェーダーは持ちません。

### 近傍切り出し

交点方式でも、頂点の位置は `float` なので、とても長い三角形では、ラスタライザが覆う画素が本当の三角形から外れ、目の近くで面が欠けることがあります。近傍切り出し(`OmniNearPatch`)は、この欠けを CPU で補います。

- 世界での辺の長さが `OmniNearPatch.LongEdge`(既定 $10^{5}$ m)を超える三角形を、目を中心とした一辺 $2\times$`OmniNearPatch.Reach`(既定 $10^{5}$ m)の箱で、CPU が倍精度で切り出します。
- 切り出した部分を、目を原点にした小さな Mesh として描き足します。元の物もそのまま描きます(同じ面なので、重なっても同じ見え方)。
- 三角形は Editor で写して保存します(`OmniNearPatch.Bake`)。Player で Mesh の Read/Write が無くても動きます。三角形が `OmniNearPatch.MaxTriangles`(65 536)を超える Mesh は対象にしません。
- Logical Transform の Inspector で大きな倍率を入れると、自動で付きます。

### ラスタで切らない clip 座標

交点方式と、論理 Near で切る変換した URP のシェーダーは、頂点の clip 座標の $z$ を $w/2$ にします。長い三角形の頂点は、写像後に Near より手前や Far より奥へ出ることがあり、そのままでは面の一部がハードウェアに切られて欠けるためです。Near と Far の判定は、画素シェーダーで面上の点について行います([View Scale と Near・Far](view-scale-and-clipping.md))。

## 実装の式

- 頂点の写像は `OmniGetVertexPositionInputs` が行い、URP の `GetVertexPositionInputs` と `TransformObjectToHClip` をマクロで差し替えます。返す `positionWS` は写像後の Camera からの差です(ワールドの絶対座標ではありません)。
- 奥行き対数補間の重みは $\log_2$ の差で作り、$\pm 100$ に収めてから $2$ の累乗にします。
- 交点方式で物体座標の向きを解くときは、基底の各列を最大の成分で割ってから逆に解きます。長さ $10^{27}$ m・幅 1 m のような物で、行列式が `float` の下限を割らないためです。
- H2 D32 では、物体座標に変換した視線の各成分を直接調べます。巨大な物体では、向きの成分が有限でゼロでなくても、長さの二乗が GPU 上でゼロになる場合があります。成分を直接調べることで、物体座標の上位・下位の値を使った交点計算を続けられます。

## 限界

- 交点方式は Direct3D 12 と Vulkan だけで使います。WebGPU、Metal、OpenGL ES などでは奥行き対数補間になり、とても長い三角形を目の近くで見ると奥行きが崩れることがあります。
- 交点方式・奥行き対数補間の補正は、目が写像の中心にある透視投影で働きます。観察カメラ、正投影、剛体アンカーの物では補正しません。
- 平らでない面の三角形(頂点の法線が面の向きと違う物)でも、交点方式の奥行きは三角形の面で決まります。模様と照明の法線は、3 頂点の値を重心座標で重み付けします。
- 近傍切り出しは、`OmniNearPatch` を付けた物だけに効きます。

## 数値の例

上の図と同じ考え方で、長い床(断面は目の下 $h = 12$ m の直線、両端が目の前後 $L/2$)を、前方 30 m の点(目からの距離 32.31 m)の画素で見たときの値です。$M = 1$。写像の式を倍精度で計算しました。

| 三角形の長さ $L$ | 本当の距離 | 本当の写像後の距離 $F(d)$ | 奥行き線形補間の写像後の距離 | それを写像前に直した距離 |
| --- | ---: | ---: | ---: | ---: |
| 1 km | 32.31 m | 5.058 | 0.579 | 0.494 m |
| 50 km | 32.31 m | 5.058 | 0.0189 | 0.0132 m |
| 500 km | 32.31 m | 5.058 | 0.00232 | 0.00161 m |

片方の頂点が目の後ろにあるので、奥行き線形補間では、床が目の直前にあるように描かれます。奥行き対数補間と交点方式は、式の上ではどの行も本当の距離を返します。

## 操作して確かめる

上段は、外から見た 3 つの絵です。① 本当の床と壁、② GPU が描く平らな三角形、③ 前後の判定に使う奥行きです。② では平らな床が壁の手前に出ます。「前後の判定」を「本当の面(Omni)」にすると、③ の奥行きが本当の面になり、壁が床を隠す順序に戻ります。下段は目から見た 4 つの絵(正解と 3 つの方式)で、正解と違う画素に印を付けます。床の三角形の長さ、分割の数、壁までの距離、目の高さと向きを変えて比べられます。

<iframe class="omni-interactive" src="../../Shared/Interactive/long-triangle/index.html" title="大きな三角形の奥行き" loading="lazy" height="1160"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/long-triangle/index.html)。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 頂点の写像、URP の入口の差し替え | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | `OmniGetVertexPositionInputs`、`OmniWarpObjectToHClip`、末尾のマクロ |
| 奥行き対数補間の重みと、画素での深度 | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialDepthPosition`、`OmniRadialDepthInterpolationLog2Scale`、`OmniRadialResolveFragmentDepth`、`OmniRadialReconstructPhysicalWorldPosition` |
| 交点方式 | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | 冒頭の注記、`OmniFacePlaneIntersect`、`OmniFacePlaneViewRay`、`OmniFacePlaneDirectionToObject`、`OmniFacePlaneDepth`、`OmniFacePlaneRasterClip` |
| 交点方式を使える環境、SubShader の選ばれ方 | `Assets/Omni/Core/Runtime/Render/OmniFacePlaneCapability.cs` | `IsSupported`、`FacePlaneTagName`、`LogActiveSubShaderOnce` |
| 近傍切り出し | `Assets/Omni/Core/Runtime/Render/OmniNearPatch.cs` | `Reach`、`LongEdge`、`MaxTriangles`、`Bake` |
| 長い三角形で奥行きが崩れた事例と原因の調べ | `DevelopmentDocs/CurrentWork.md` | 「長い三角形で奥行きが崩れる」 |

## 関連

- [深度バッファと深度の精度](depth.md): 画素ごとの深度の定義
- [ライティングを評価する空間](lighting-space.md): 画素ごとの照明の位置
- [座標空間](coordinate-spaces.md): 頂点の差の作り方
- [OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md): 近傍切り出しの部品
- [大きな物と小さな物](../03_AdvancedGuide/giant-and-tiny.md): 巨大に拡大した物を置く
