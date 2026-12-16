---
id: technical.depth
status: draft
description: "画素ごとに写像した深度(SV_Depth)を書く理由、深度を書くすべての Pass が同じ値を書く約束、Depth Priming との関係、深度を読む側の戻し方、標準の透視投影と比べた深度の精度。"
---
# 深度バッファと深度の精度

Omni の対数描画は、画素ごとに面上の点を写像し、描画空間での奥行きを深度バッファへ書きます。Direct3D 12 の独立した自己中心 Game カメラが標準 URP の Forward または Forward+ と有限の透視投影を使う場合、描画用アタッチメントが D24 のときに奥行きを直線に割り当てます。D32 float、Identity、カメラスタック、客観表示では透視投影の深度を使います。Direct3D 12 の透視深度は Reversed-Z です。

## 要点

- ラスタライザが補間する深度は、写像後の平らな三角形の深度です。本当の面は写像で曲がるので、Omni は画素シェーダーで面上の点を求め直し、写像して投影した深度を `SV_Depth` に書きます。
- 深度を書くすべての Pass(DepthOnly、DepthNormals、色の Pass、Picking)は、同じ式を同じ順で計算し、ビット単位で同じ値を書きます。URP の Depth Priming(深度を先に描き、色の Pass で `ZTest Equal` にする)で画素が欠けないためです。
- 直線深度の D24 は、描画空間の奥行きを等間隔に保存します。D32 float の刻みは深度値によって変わります。論理空間で区別できる距離は、対数写像と深度形式の両方で決まります。

## LargeWorld.unity で薄板の前後が入れ替わる理由

`LargeWorld.unity` では、手前の赤い板と奥の青い板が同じ画素を覆います。二枚が同じ値に丸められると、Reversed-Z の `GreaterEqual` では後に描いた板の色が残ります。前方約 50 km、間隔 5 cm の組では、原点移動後の GPU 計測でも赤と青の入れ替わりが見つかりました。一部の画素では、深度バッファへの保存前に、対数写像した座標の単精度計算で奥行きの差が消えたり逆転したりしました。

透視投影の交点方式では、同じ画素を覆う面に共通の視線を使い、面ごとに交点までの距離を写像します。交点の位置から向きを求め直すときの丸めによる逆転を減らせます。それでも写像後の距離や深度が同じ値に丸められることがあります。薄い板を配置するときは、描く順番を入れ替えても手前の面が見えるか確かめてください。

交点方式では、写像前の交点の奥行きをカメラの前方軸に沿って測り、論理 Near より手前と論理 Far より奥を切り取ります。遠面をまたぐ広い床でも、画素ごとに表示範囲を判定します。

<iframe class="omni-interactive" src="../../Shared/Interactive/largeworld-plate-gap/index.html" title="RadialCamera の論理 Near・Far と薄板の深度分解能" loading="lazy" height="940"></iframe>

[チャートを別のタブで開く](../../Shared/Interactive/largeworld-plate-gap/index.html)

### 板の隙間の目安

横軸は RadialCamera の論理 Near から Far までの距離、縦軸は板の隙間（cm）です。軸の両端で論理 Near・Far を入力するか、数値欄を左右にドラッグすると、描画時の Camera Near・Far と曲線が更新されます。丸を横に動かすと板までの距離、縦に動かすと隙間が変わります。赤青のノイズは、隙間が選択した深度形式の 1 刻みより小さく、画素によって二枚が同じ深度に丸まり得る状態を模式的に示します。

曲線は、画面中央で深度バッファの 1 刻みに相当する板間隔です。LargeWorld の初期設定で前方 50 km なら、D24 の直線深度は約 **20.2 cm**、D32 float の透視 Reversed-Z は約 **4.73 cm** です。両形式で試すなら、曲線を上回る **25 cm** を検証の出発点にできます。これは保存精度から求めた計算上の目安です。保存前の単精度演算や画面中央から外れた視線の影響もあるため、実際に使うカメラと深度形式で、描画順を入れ替えても手前の板が残ることを確認します。

## 赤と青の薄板の GPU 撮影を比べる

2 枚の板を画面の同じ位置に重ねたとします。手前だけを表示するには、GPU に渡る奥行きに違いが残っていなければなりません。まず板の位置を固定して Far を変え、そのあと「GPU の撮影結果」で赤と青の描画順を逆にしてください。

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-format-test/index.html" title="赤と青の薄板をどこまで見分けられるか" loading="lazy" height="940"></iframe>

[図を別のタブで開く](../../Shared/Interactive/depth-format-test/index.html)

描画 Near を 0.1 m、板を圧縮後の 11.75 m に固定し、逆 Z の直線深度で比べた計算例です。長さは描画空間の値です。

| 描画 Far | 板を割り当てる深度 | D24 の 1 刻み | D32 float の 1 刻み |
| --- | ---: | ---: | ---: |
| 20 m | 0.4146 | 1.19 µm | 0.59 µm |
| 100 m | 0.8834 | 5.95 µm | 5.95 µm |

Far が 20 m なら、D24 は 19.9 m を 16,777,215 等分します。D32 は深度 0.4146 の付近で数値の刻みが `2⁻²⁵` なので、長さはその刻みに 19.9 m を掛けた値です。Far を 100 m に広げると板の深度が 0.5 を越え、両形式の刻みはほぼ並びます。

GPU の二枚板試験では診断用 Far を 101 に固定しました。描画順を逆にして色が変わった画素は、D32 で透視 238 → 直線 911、D24 で透視 1,070 → 直線 911 でした。薄板を別々に描いたとき、画素 B の D32 透視深度では青が赤より 1 刻み手前にあり、直線深度では同値でした。自作の Pass が深度を読むときも書くときも、同じカメラの符号化を使ってください。

## 記号

| 記号 | 意味 | 空間 |
| --- | --- | --- |
| $\mathbf{p}$ | 画素の面上の点の、目からの差(写像前) | 論理空間 |
| $d$ | $\lVert\mathbf{p}\rVert$ | 論理空間、m |
| $\mathbf{p}'$ | $\hat{\mathbf{u}}\,F(d)$ | 描画空間 |
| $z$ | 写像後の点の、Camera の正面の向きの奥行き($-$view の $z$) | 描画空間 |
| $n_{hw}$, $f_{hw}$ | 投影に使う Near と Far([View Scale と Near・Far](view-scale-and-clipping.md)) | 描画空間 |
| $D$ | 深度バッファへ書く値($[0, 1]$) | |

## 定義

### 書く深度

直線深度の Direct3D 12 は逆 Z です。実効 Near $n_{hw}$ に 1、Far $f_{hw}$ に 0 を割り当てます。

$$
D_{\text{直線、逆 Z}}=\operatorname{saturate}\!\left(\frac{f_{hw}-z}{f_{hw}-n_{hw}}\right)
$$

透視深度には次の式を使います。

$$
\mathbf{x} = P_{\text{proj}}\begin{pmatrix} R\,\mathbf{p}' \\ 1 \end{pmatrix}, \qquad D = \operatorname{saturate}\!\left(\frac{x_z}{x_w}\right)
$$

逆 Z でない API では、$x_z/x_w$ を `UNITY_NEAR_CLIP_VALUE` から 1 までの範囲から $[0, 1]$ へ直してから書きます。Unity の透視投影では、$D$ は奥行き $z$ の関数として次のとおりです。

$$
D_{\text{逆 Z}} = \frac{n_{hw}\,(f_{hw} - z)}{z\,(f_{hw} - n_{hw})}, \qquad D_{\text{標準}} = \frac{f_{hw}\,(z - n_{hw})}{z\,(f_{hw} - n_{hw})}
$$

$\mathbf{p}$ は頂点ではなく**画素ごと**の面上の点です。頂点の深度を補間した値は使いません。

### 画素ごとに書く理由

頂点だけを写像すると、三角形は写像後の空間で平らなままです。ラスタライザは、その平らな三角形の深度を補間します。本当の面を写像した曲面とは途中の深度が違うので、交わる面や長い三角形で前後が崩れます([頂点変換と大きな三角形](vertex-transform.md))。

画素シェーダーは、画素の視線と元の面(論理空間で平らな三角形)の交わる点を求め、それを写像して深度にします。面上の点の求め方は 2 つあります。

| 方式 | 面上の点の求め方 | 使う環境 |
| --- | --- | --- |
| 交点方式 | 三角形の 3 頂点の値から面の式を作り、画素の視線との交点を求める | Direct3D 12、Vulkan |
| 奥行き対数補間 | 頂点の位置を、透視補間で元の三角形の点として戻す | 上以外(WebGPU、Metal など) |

どちらも、得た点を同じ写像と投影で深度にします。

![深度を書く 3 つの Pass(DepthOnly、DepthNormals、ForwardLit)は同じ D(p) を SV_Depth に書き、深度バッファ Z に入る。Z を読む DecalProjector と ScreenSpaceShadows は逆写像で物理の位置 p へ戻し、Fullscreen Graph は論理 Near・Far を基準にした _ZBufferParams で物理の距離として読む。](../../Shared/Diagrams/depth-pipeline.svg)

### すべての Pass で同じ値を書く

URP の Depth Priming は、先に深度だけを描き、色の Pass では `ZTest Equal`(深度が等しい画素だけを描く)にします。色の Pass の `SV_Depth` が深度の Pass と 1 ulp でも違うと、その画素は描かれません。そのため、次を守ります。

- 深度を書く Pass はすべて、同じ関数(`OmniRadialResolveFragmentDepth`、交点方式では `OmniFacePlaneDepth`)で深度を求めます。
- 途中の値に `precise` を付け、コンパイラーが Pass ごとに別の命令列へ書き換えないようにします。
- 向きの正規化は `normalize`($\mathbf{v}\cdot\operatorname{rsqrt}(\mathbf{v}\cdot\mathbf{v})$)で書き、$\mathbf{v}/\lVert\mathbf{v}\rVert$ の形を使いません。後者は Pass ごとに違う命令列になり、深度が数 ulp ずれることがありました。
- Shader Graph の Pass も、深度の元になる値を 1 つの varying で運び、同じ式で深度を書きます。
- 対数描画を使わない Camera でも、clip 座標は深度の Pass と同じ `precise` の関数で求めます。

深度を書く変換の規則は Pass の組で適用し、色の Pass だけに入れることはしません。

### 深度を読む側

深度バッファには写像後の深度が入っています。直線深度のカメラでは、Omni が深度テスト用のアタッチメントを保持し、標準 URP の画面効果には透視深度へ換算した読み取り用テクスチャを渡します。物理の位置を必要とする Omni の処理は、復元した描画位置から逆写像します。

| 読む側 | 戻し方 |
| --- | --- |
| Decal Projector | 逆投影と Camera の回転だけで写像後の相対位置を戻し、逆写像で論理空間の差(仮数と指数)にしてから、ワールドの位置へ戻す |
| Screen Space Shadows | 上と同じ戻し方の、生成した Radial 対応のシェーダーへ差し替える([シャドウの処理](shadows.md)) |
| Fullscreen Graph の Scene Depth | 写像後の深度を物理の距離へ戻す置換を入れる。`LinearEyeDepth` は、論理 Near と論理 Far を基準にした `_ZBufferParams` で物理の距離を返す |
| Fullscreen Graph の Depth Write | 物理の深度を写像後の深度へ直して書く |

Fullscreen Graph で使う物理の基準の `_ZBufferParams` は、URP と同じ形です($r = L/N$)。

$$
\text{逆 Z: } \left(r - 1,\; 1,\; \frac{r - 1}{L},\; \frac{1}{L}\right), \qquad \text{標準: } \left(1 - r,\; r,\; \frac{1 - r}{L},\; \frac{r}{L}\right)
$$

$\operatorname{LinearEyeDepth}(D) = 1 / (z_{\text{param}}\,D + w_{\text{param}})$ が、論理空間の奥行き(m)を返します。何も描かれていない画素はいちばん奥(論理 Far)と読まれます。論理 Far が渡されないときは $10^{30}$ m を使います。`Linear01` の深度は、論理 Far に対する割合になります。

## 実装の式

### 奥行き対数補間の重み

頂点シェーダーは、物体座標の位置 $\mathbf{v}$ に重み $w$ を掛けた $(\mathbf{v}\,w,\; w)$ を varying で渡します。

$$
w = \frac{s_t(\mathbf{v})}{s_t(\mathbf{0})}, \qquad s_t(\mathbf{v}) = \frac{F(d_{\mathbf{v}})}{d_{\mathbf{v}}}
$$

写像後の頂点は $\mathbf{p}'_i = s_t\,\mathbf{p}_i$ なので、写像後の clip の $w'_i$ は $s_{t,i}\,w_i$ です。GPU の透視補間は $1/w'$ で重みを付けるので、$(\mathbf{v}\,w,\, w)$ を補間して割った値は、元の三角形を元の $w$ で透視補間した点になります($s_t(\mathbf{0})$ は共通の倍率で、割り算で消えます。値の範囲をそろえるためだけに掛けています)。

$$
\frac{\sum_i \lambda_i\,\mathbf{v}_i\,s_{t,i} / w'_i}{\sum_i \lambda_i\,s_{t,i} / w'_i} = \frac{\sum_i \lambda_i\,\mathbf{v}_i / w_i}{\sum_i \lambda_i / w_i}
$$

$\lambda_i$ は画面上の重心座標です。写像は向きを保つので、元の三角形と写像後の三角形は画面上で同じ三角形になり、$\lambda_i$ は共通です。

重み $\log_2 w$ は $\pm 100$ に収めます。目が写像の中心にない表示(観察カメラ、比較表示)、正投影、剛体アンカーの物では、この補正をせず $(\mathbf{v}, 1)$ を渡します。

### 符号化

$$
D = \operatorname{saturate}\!\left(\frac{x_z}{x_w}\right)
$$

透視深度は投影済みの値から直接求め、直線深度は画素のビュー奥行きとカメラの係数から求めます。Near・Far の範囲判定には投影済みの値を使います。

### 保守的な深度(選んだ Material だけ)

Material で明示的に有効にした物は、頂点の clip 座標の $z$ を $w/2$ にしてハードウェアの Near・Far で切らないようにし、画素シェーダーで本当の Near・Far を判定します。$x, y, w$ は変えないので、画素の位置と透視補間は変わりません。変換した URP のシェーダーは、論理 Near の平面で切るためにこの経路を使います([View Scale と Near・Far](view-scale-and-clipping.md#画素ごとに論理-near-で切るシェーダー))。

## 深度の精度

### 区別できる距離の差

深度の値の刻みを $\Delta D$ とすると、直線深度で区別できる描画空間の奥行きの差は $\Delta D\,(f_{hw}-n_{hw})$ です。D32 float の $\Delta D$ は値によって変わります。透視深度の場合は次の式です。

$$
\Delta z = \frac{\Delta D}{\lvert dD/dz \rvert} = \Delta D\,\frac{z^2\,(f_{hw} - n_{hw})}{n_{hw}\,f_{hw}}
$$

標準の透視投影では $z = d$ です。Omni では $z = F(d)$(画面の中央の視線)なので、論理空間の距離の差に直すと次のとおりです。

$$
\Delta d = \frac{\Delta z}{F'(d)}, \qquad \frac{\Delta d}{d} = \frac{\Delta z}{z}\cdot\frac{(1 + d\,M)\ln(1 + d\,M)}{d\,M}
$$

透視深度の逆 Z float32 では、$\Delta z / z$ が距離によらずほぼ一定です。直線深度では、距離による精度の分布が変わります。標準の透視投影は、$f_{hw}$ より遠くを描けません。

### 透視深度での数値の例

上の式を倍精度で計算した、区別できる距離の差の比 $\Delta d / d$ です。条件: $n_c = 0.3$、$f_c = 1000$、$N = 0.3$ m($M = 1$)、論理 Far は既定、縦の視野 60°・16:9(Omni の $n_{hw} = 0.3556$、$f_{hw} = 1000$)、画面の中央の視線。$\Delta D$ は、保存の刻みと、深度の値を float で 1 回計算するときの丸め(式の大きい方の項 × $2^{-24}$)の大きい方とした目安で、写像の計算の丸めは含みません。

| 距離 $d$ | 標準(float32、逆 Z) | Omni(float32、逆 Z) | 標準(24 bit、標準の Z) | Omni(24 bit、標準の Z) |
| --- | --- | --- | --- | --- |
| 1 m | $9.9\times10^{-8}$ | $1.2\times10^{-7}$ | $2.0\times10^{-7}$ | $2.3\times10^{-7}$ |
| 10 m | $6.2\times10^{-8}$ | $1.9\times10^{-7}$ | $2.0\times10^{-6}$ | $1.5\times10^{-6}$ |
| 100 m | $7.8\times10^{-8}$ | $3.3\times10^{-7}$ | $2.0\times10^{-5}$ | $5.2\times10^{-6}$ |
| 900 m | $6.0\times10^{-8}$ | $7.0\times10^{-7}$ | $1.8\times10^{-4}$ | $1.1\times10^{-5}$ |
| $6.371\times10^{6}$ m(地球の半径) | 描けない | $9.3\times10^{-7}$ | 描けない | $5.9\times10^{-5}$ |
| $1.496\times10^{11}$ m(1 天文単位) | 描けない | $2.5\times10^{-6}$ | 描けない | $1.6\times10^{-4}$ |
| $9.461\times10^{15}$ m(1 光年) | 描けない | $2.6\times10^{-6}$ | 描けない | $3.3\times10^{-4}$ |
| $2^{95}$ m | 描けない | $4.1\times10^{-6}$ | 描けない | $1.0\times10^{-3}$ |

どの深度の形式を使うかは、Graphics API(`UNITY_REVERSED_Z`)と URP の設定で決まります。この表は、形式ごとの比較のための計算です。

### 操作して確かめる

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-precision/index.html" title="深度の精度を比べる" loading="lazy" height="900"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/depth-precision/index.html)。

## 限界

- 深度の精度の比較は、深度の値の刻みだけから求めた目安です。写像と投影を単精度で計算する丸め、画面の端の視線($z = F(d)\cos\theta$)は含みません。
- 交点方式を使えない環境(奥行き対数補間)では、とても長い三角形を目の近くで見ると、補間の桁が足りず深度が崩れることがあります([頂点変換と大きな三角形](vertex-transform.md))。
- 変換したシェーダーの深度の Pass と色の Pass は Shader Model 4.5 を必要とします。WebGL 2 と OpenGL ES 3.0 では動かないので、`RadialCamera` を含む Player のビルドは止まります。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 深度の符号化と、深度からの戻し方 | `Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl` | `OmniRadialProjectedRawDepth`、`OmniRadialEncodeProjectedDepth`、`OmniRadialResolveMappedView` |
| 画素ごとの深度、奥行き対数補間の重み、保守的な深度 | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialResolveFragmentDepth`、`OmniRadialDepthPosition`、`OmniRadialDepthInterpolationLog2Scale`、`OmniRadialRasterClip`、`OmniRadialConservativeDepthActive` |
| 互換の入口 | `Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl` | `OmniConservativeFragmentDepth` |
| `normalize` を使う理由 | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | `RadialSampleRelativeExponent` の注記 |
| 交点方式の深度 | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | `OmniFacePlaneDepth` |
| Fullscreen Graph の物理の深度 | `Assets/Omni/Core/Runtime/Sharders/RadialScenePhysicalDepth.hlsl` | `OmniRadialPhysicalZBufferParams`、`OMNI_RADIAL_PHYSICAL_FAR` |
| Shader Graph の深度と Decal の戻し方 | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `OmniRadialGraphFragmentDepth`、`OmniRadialDecalComputeWorldSpacePosition` |
| 深度の契約(全 Pass で同じ深度) | `Assets/Omni/Core/Documentation/ShaderApi.md` | 「Fragment深度」の行 |
| 深度の計算を Core の 1 つへまとめた設計 | `DevelopmentDocs/Plans/0.1.0/RadialDepthUnification.md` | 「提案設計」 |

## 関連

- [View Scale と Near・Far](view-scale-and-clipping.md): $n_{hw}$ と $f_{hw}$ の決め方
- [頂点変換と大きな三角形](vertex-transform.md): 面上の点を求める方式
- [シャドウの処理](shadows.md): Screen Space Shadows の差し替え
- [Decal](../02_UserGuide/decals.md)、[Depth Fade](../02_UserGuide/depth-fade.md): 深度を読む機能
- [HLSL の関数](../04_DeveloperGuide/hlsl-functions.md): 自作のシェーダーから深度を書く
