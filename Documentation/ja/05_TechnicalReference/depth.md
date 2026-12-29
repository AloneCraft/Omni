---
id: technical.depth
status: draft
description: "深度バッファの 1 刻みと、2 枚の面を見分けられる距離。標準の Unity と H2 D16・D24・D32 の違い、H2 の条件、各 Pass で同じ深度を書いて読み戻す方法。"
---
# 深度バッファと深度の精度

深度バッファは、画素ごとに「どの面が手前か」を数の番号で覚えます。番号の 1 刻みより近い 2 枚の面は、前後を見分けられません。

Omni は、Direct3D 12 の対応カメラで **H2** という割り当てを使います。論理 Near から論理 Far までを等しい比率で区切るので、近くでも遠くでも、距離に対する細かさが同じです。

<iframe class="omni-interactive" src="../../Shared/Interactive/largeworld-plate-gap/index.html" title="2 枚の面は見分けられるか" loading="lazy" height="860"></iframe>

[図だけを開く](../../Shared/Interactive/largeworld-plate-gap/index.html)

## 要点

- 論理 Near・Far が同じなら、1 刻みは D16 → D24 で約 1/256、D24 → D32 で約 1/63 になります。
- 深度は画素ごとに計算し、`SV_Depth` に書きます。深度を書くすべての Pass が、ビット単位で同じ値を書きます。
- 座標や交点の計算で失った精度は、形式を変えても戻りません。

## 標準の Unity との違い

線が下にあるほど、細かく見分けられます。標準の投影は遠くほど粗くなり、Far より先を描けません。H2 の線は水平です。

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-precision/index.html" title="距離ごとに、どこまで細かく見分けられるか" loading="lazy" height="780"></iframe>

[図だけを開く](../../Shared/Interactive/depth-precision/index.html)

## H2 が使われる条件

カメラごとに、次をすべて満たすと H2 を使います。満たさないカメラは従来の方式に戻ります。

| 項目 | 条件 |
| --- | --- |
| Graphics API | Direct3D 12 |
| カメラ | 自身の `RadialCamera` を中心に対数で描く、単眼の Game カメラ。視点とカリングの中心が同じ。有限の透視投影 |
| 論理 Near・Far | Near が正。Far が有限で、Near の 2 倍以上。View Scale の対数が有限 |
| URP | 標準の Forward か Forward+。Tile Only と、GPU Resident Drawer のカメラ用オクルージョンカリングは無効 |
| 必要な機能 | R32 float への描画と、深度コピー用のシェーダー |
| 出力先 | 指定する場合は、カラーの 2D Render Texture |

Renderer の Depth Attachment Format と、プリパス用の Depth Texture Format の組み合わせも決まっています。

| Depth Attachment Format | 使える Depth Texture Format |
| --- | --- |
| D16 | D16、D24、D32 float |
| D24 | D24、D32 float |
| D32 float | D32 float |

Default は、実際に選ばれる形式で判定します。機器によっては Unity が別の形式に置き換えるので、実際の形式を確かめてください。ステンシルの有無は H2 の刻みに影響しません。

### カメラを重ねる場合

Camera Stack では、重ねるカメラ(Overlay)の Clear Depth で決まります。

| Clear Depth | 使う方式 |
| --- | --- |
| 有効 | 前のカメラの深度を使わないので、ほかの条件を満たせば H2 |
| 無効 | このカメラと、それより前に描くカメラは、すべて従来の方式 |

深度を引き継ぐカメラどうしは、描画に使う Far をいちばん遠い値にそろえます。論理 Far の外側を切る距離は、カメラごとの設定のままです。無効にした Overlay は数えません。

### 従来の方式

D24 で条件を満たせば、描画空間の奥行きを等間隔に保存します(直線)。それ以外は投影深度(透視)です。Identity と客観表示も従来の方式です。

次の図は、従来の方式で撮った 2 枚の板です。中央の境目を左右に動かすと、描く順を変えた 2 回の撮影を見比べられます。

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-format-test/index.html" title="描く順だけで色が変わる場所" loading="lazy" height="680"></iframe>

[図だけを開く](../../Shared/Interactive/depth-format-test/index.html)

### 起動の引数

Editor か Development Build だけで効きます。

| 引数 | 働き |
| --- | --- |
| `-omniLegacyDepth` | 従来の方式にして見比べる |
| `-omniH2Experimental` | Vulkan、WebGPU、Metal で H2 を試す。逆 Z、8 KiB の定数バッファー、描画形式を確かめてから使う。適用と動作は保証しない |

WebGPU の D24 相当の形式が内部で使うビット数は、実装によって違います。

## 重なる面がちらつくとき

2 枚が同じ番号になると、後に描いた面が見えます。カメラを動かすと番号の境目もずれるので、ちらつきます。

- すき間を、いちばん遠くから見るときの 1 刻みより広くします。
- 近い 2 枚の面は、描く順を入れ替えても手前の面が見えるか確かめます。画面の端と、カメラの移動中も見てください。
- 深度へ保存する前の座標の計算でも、奥行きの差が消えることがあります。すき間が 1 刻みより広くてもちらつくときは、こちらを疑います。

### 誤表示率と E25

1 刻みを $s$、すき間を $g$ とします。位置が均等に散らばると、2 枚が同じ番号になる割合は $\max(0,1-g/s)$ です。描く順の片方だけで奥の面が見えるので、**誤表示率**はその半分です。

**E25** は、誤表示率が 25% になるすき間です。理論では 1 刻みの半分です。次は、論理 Near が 0.1 m、Far が $2^{95}$ m、距離が 50 km のときの値です。

| 形式 | 理論 1 刻み | 理論 E25 | 実測 E25(通常 Renderer) | 実測 E25(BRG) |
| --- | ---: | ---: | ---: | ---: |
| H2 D16 | 52.02 m | 26.01 m | 25.81～25.86 m | 25.81～25.86 m |
| H2 D24 | 20.31 cm | 10.16 cm | 10.08～10.10 cm | 10.23～10.27 cm |
| H2 D32 | 3.224 mm | 1.612 mm | 1.606～1.612 mm | 1.599～1.603 mm |

実測は、128 か所と 2 通りの描く順の平均です。左の値では 25% を超え、右の値では 25% 以下でした。1 か所だけで測ると、番号の境目との位置関係で変わります。D16 の例では約 7.33～7.35 m でした。

ほかの距離と測定の条件は、先頭の図の「実測と比べる」にあります。D24 から D32 への改善は理論で約 5.98 bit、4 つの距離の実測の平均で 5.97～5.98 bit でした。

### 空と背景

空は標準の URP と同じで、不透明な物の後に描きます。D32 の H2 では、空を描く間だけ空の深度を一番奥へ押し出します。空の透視深度が、手前の物を隠さないようにするためです。独自の Renderer Feature で空を描く場合は、深度の書き方を確かめてください。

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

H2 では論理 Near を $N$、Far を $L$、奥行きを $d$ として、$i=\mathrm{round}(K\ln(d/N)/\ln(L/N))$ を求めます。D16 は $K=65534$ で整数値 $65535-i$、D24 は $K=16777214$ で整数値 $16777215-i$、D32 は $K=1056964608$ でビット列 `asfloat(0x3f800000u - i)` を保存します。0 は背景です。隣り合う復元値の差は $d((L/N)^{1/K}-1)$ です。

以下は従来方式の式です。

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
| 交点方式 | 三角形の 3 頂点の値から面の式を作り、画素の視線との交点を求める | Direct3D 12、Vulkan で画素シェーダーの重心座標機能が有効な場合 |
| 奥行き対数補間 | 頂点の位置を、透視補間で元の三角形の点として戻す | 上以外(WebGPU、Metal など) |

交点方式は、交点の奥行きを写像の前にカメラの前方軸に沿って測り、論理 Near より手前と論理 Far より奥を切り取ります。

どちらも、得た点を同じ写像と投影で深度にします。Vulkan では、GPU が対応していても Unity が重心座標機能を有効にしていない場合があります。変換した URP Lit はその場合、奥行き対数補間を使います。非常に長い三角形を近くから見ると、交点方式より大きな誤差が出ることがあります。

![深度を書く 3 つの Pass(DepthOnly、DepthNormals、ForwardLit)は同じ D(p) を SV_Depth に書き、深度バッファ Z に入る。Z を読む DecalProjector と ScreenSpaceShadows は逆写像で物理の位置 p へ戻し、Fullscreen Graph は論理 Near・Far を基準にした _ZBufferParams で物理の距離として読む。](../../Shared/Diagrams/depth-pipeline.svg)

### すべての Pass で同じ値を書く

URP の Depth Priming は、先に深度だけを描き、色の Pass では `ZTest Equal`(深度が等しい画素だけを描く)にします。色の Pass の `SV_Depth` が深度の Pass と 1 ulp でも違うと、その画素は描かれません。そのため、次を守ります。

- 深度を書く Pass はすべて、同じ関数(`OmniRadialResolveFragmentDepth`、交点方式では `OmniFacePlaneDepth`)で深度を求めます。
- 途中の値に `precise` を付け、コンパイラーが Pass ごとに別の命令列へ書き換えないようにします。
- 向きの正規化は `normalize`($\mathbf{v}\cdot\operatorname{rsqrt}(\mathbf{v}\cdot\mathbf{v})$)で書き、$\mathbf{v}/\lVert\mathbf{v}\rVert$ の形を使いません。後者は Pass ごとに違う命令列になり、深度が数 ulp ずれることがありました。
- Shader Graph の Pass も、深度の元になる値を 1 つの varying で運び、同じ式で深度を書きます。
- 対数描画を使わない Camera でも、clip 座標は深度の Pass と同じ `precise` の関数で求めます。

深度を書く変換の規則は Pass の組で適用し、色の Pass だけに入れることはしません。

### 深度を書き込まない点や線

`ZWrite Off` でも、奥行きで前後を判定する点や線には、描画先と同じ形式の深度が必要です。通常の投影深度を H2 の深度と直接比べると、惑星の後ろにある軌道線が手前に見えることがあります。SolarSystem の小天体の点と軌道線は、H2 が有効なときに各画素の論理視線深度を H2 に変換して `SV_Depth` で渡します。深度バッファの値は更新しません。

### 深度を読む側

H2 または直線深度のカメラでは、Omni が深度テスト用のアタッチメントを保持し、標準 URP の画面効果には透視深度へ換算した読み取り用テクスチャを渡します。H2 の保存値をそのまま `LinearEyeDepth` に渡さないでください。

独自の Render Graph パスで `activeDepthTexture` を直接読むときは、点サンプリングした値を `OmniRadialResolveMappedViewFromAttachment` で復元します。H2 の背景判定には 0 との完全一致を使います。D32 では非常に小さい正の値も物体の深度です。透視深度へ換算済みのコピーには、アタッチメント用の復元を重ねて適用しないでください。

| 読む側 | 戻し方 |
| --- | --- |
| Decal Projector | 逆投影と Camera の回転だけで写像後の相対位置を戻し、逆写像で論理空間の差(仮数と指数)にしてから、ワールドの位置へ戻す |
| Screen Space Shadows | 上と同じ戻し方の、生成した Radial 対応のシェーダーへ差し替える([シャドウの処理](shadows.md)) |
| Fullscreen Graph の Scene Depth | 読み取り用の透視深度から物理的な奥行きを復元する。置き換え後の `SampleSceneDepth` の値を、論理 Near と論理 Far に基づく `_ZBufferParams` とともに `LinearEyeDepth` へ渡すと、メートル単位の奥行きが得られる |
| Fullscreen Graph の Depth Write | Eye・Linear01・Raw から物理的な奥行きを求め、シーンと同じ方式で書く。H2 有効時はこの奥行きを `OmniH2EncodeEye` で符号化する |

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

### 従来方式の符号化

$$
D = \operatorname{saturate}\!\left(\frac{x_z}{x_w}\right)
$$

透視深度は投影済みの値から直接求め、直線深度は画素のビュー奥行きとカメラの係数から求めます。Near・Far の範囲判定には投影済みの値を使います。

### 保守的な深度(選んだ Material だけ)

Material で明示的に有効にした物は、頂点の clip 座標の $z$ を $w/2$ にしてハードウェアの Near・Far で切らないようにし、画素シェーダーで本当の Near・Far を判定します。$x, y, w$ は変えないので、画素の位置と透視補間は変わりません。変換した URP のシェーダーは、論理 Near の平面で切るためにこの経路を使います([View Scale と Near・Far](view-scale-and-clipping.md#画素ごとに論理-near-で切るシェーダー))。

## 深度の精度

### 従来方式で区別できる距離の差

深度の値の刻みを $\Delta D$ とすると、直線深度で区別できる描画空間の奥行きの差は $\Delta D\,(f_{hw}-n_{hw})$ です。D32 float の $\Delta D$ は値によって変わります。透視深度の場合は次の式です。

$$
\Delta z = \frac{\Delta D}{\lvert dD/dz \rvert} = \Delta D\,\frac{z^2\,(f_{hw} - n_{hw})}{n_{hw}\,f_{hw}}
$$

標準の透視投影では $z = d$ です。Omni では $z = F(d)$(画面の中央の視線)なので、論理空間の距離の差に直すと次のとおりです。

$$
\Delta d = \frac{\Delta z}{F'(d)}, \qquad \frac{\Delta d}{d} = \frac{\Delta z}{z}\cdot\frac{(1 + d\,M)\ln(1 + d\,M)}{d\,M}
$$

透視深度の逆 Z float32 では、$\Delta z / z$ が距離によらずほぼ一定です。直線深度では、距離による精度の分布が変わります。標準の透視投影は、$f_{hw}$ より遠くを描けません。

距離ごとの値は、「標準の Unity との違い」の図で確かめられます。

## 限界

- 理論曲線は、保存の刻みを中心に求めた目安です。面交点の誤差や画面の端の視線は含みません。標準と従来の透視深度の図では、単精度で深度を計算する丸めも見積もっています。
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
