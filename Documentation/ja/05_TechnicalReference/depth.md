---
id: technical.depth
status: draft
description: "H2 D16・D24・D32 と標準・従来の深度の違い、二枚板の誤表示率と E25 の測り方、各 Pass で同じ深度を書いて読み戻す方法。"
---
# 深度バッファと深度の精度

Direct3D 12 の対応カメラでは、Omni は既定で H2 を使います。H2 は写像前の面までの奥行き（カメラの前方軸に沿った距離）を、論理 Near から論理 Far まで等比に区切って保存します。遠くへ行くほど、1 刻みに相当する距離も同じ比率で増えます。

[二枚板の誤表示率を試す](../../Shared/Interactive/largeworld-plate-gap/index.html) · [距離ごとの相対精度を比べる](../../Shared/Interactive/depth-precision/index.html)

## 要点

- 画素シェーダーは面上の点を求め直し、カメラに合わせて深度を符号化して `SV_Depth` に書きます。
- 深度を書くすべての Pass(DepthOnly、DepthNormals、色の Pass、Picking)は、同じ式を同じ順で計算し、ビット単位で同じ値を書きます。URP の Depth Priming(深度を先に描き、色の Pass で `ZTest Equal` にする)で画素が欠けないためです。
- 同じ論理 Near・Far では、H2 の理論上の刻み幅は、D24 が D16 の約 1/256、D32 float が D24 の約 1/63 です。座標や交点の計算ですでに失った精度は戻りません。

たとえば論理 Near が 0.1 m、Far が $2^{95}$ m なら、50 km 先の H2 D16 の 1 刻みは約 52 m です。板のすき間が約 26 m のとき、量子化区間内の位置を均等に変えると、理論上は約半数の位置で 2 枚が同じ深度番号になります。同値で後から描いた面が勝つ場合、両描画順の平均誤表示率は約 25% です。固定した視点で画面の 25% が誤表示になるという意味ではありません。

## H2 が使われる条件

Direct3D は 12 のみをサポートします。Vulkan、WebGPU、Metal は実験対象です。Editor または Development Build で `-omniH2Experimental` を指定すると、逆 Z、8 KiB の定数バッファー、必要な描画形式などを確認して H2 を試せます。指定しても実際の適用や全機能の動作は保証されません。WebGPU の D24 相当形式が内部で使うビット数は実装によって異なります。

- 自身の RadialCamera を中心に対数描画する単眼の Game カメラで、視点とカリング中心が一致すること。カメラを重ねる場合は、下の条件も満たすこと。有限の透視投影で、論理 Near が正、論理 Far が有限で Near の 2 倍以上、View Scale の対数が有限であること。
- 通常は Direct3D 12 を使います。実験対象を含め、標準 URP の Forward または Forward+ を使い、Tile Only と GPU Resident Drawer のカメラ用オクルージョンカリングを無効にすること。R32 float への描画と深度コピー用シェーダーが必要です。出力先を指定する場合はカラーの 2D Render Texture を使います。
- Renderer の Depth Attachment Format が D16 なら、プリパスに D16、D24、D32 float を使用できます。ステンシルの有無で同じビット数の H2 配分は変わりません。機器によっては Unity が要求した形式を別の形式に置き換えます。実際に選ばれた形式を確認してください。
- D24 なら Depth Texture Format（プリパス用）は D24 または D32 float、アタッチメントが D32 float ならプリパスも D32 float が必要です。Default は実際に選ばれる既定形式で判定します。

カメラを重ねる(Camera Stack)場合は、深度を共有するかどうかで、カメラごとに決まります。

- 重ねるカメラ(Overlay)の Clear Depth が有効なら、そのカメラは前のカメラの深度を使いません。ほかの条件を満たせば H2 を使います。
- Clear Depth が無効なら、前のカメラの深度と比べて前後を決めます。このカメラと、それより前に描くカメラは、すべて従来方式を使います。比べる値の形をそろえるためです。後ろのカメラがすべて Clear Depth を有効にしていれば、そのカメラは H2 を使えます。
- 深度を引き継いで比べるカメラどうしは、描画に使う Far をいちばん遠い値にそろえます。影を描くカメラと描かないカメラを重ねても、前後の判定が合います。論理 Far の外側を切る距離は、カメラごとの設定のままです。
- 無効にした Overlay は数えません。

条件を満たさない場合はカメラ単位で従来方式に戻ります。従来の直線深度の条件を満たす D24 は描画空間の奥行きを等間隔に保存し、それ以外は投影深度を使います。Identity と客観表示では H2 を使いません。従来方式と比較するには Editor または Development Build を `-omniLegacyDepth` 付きで起動します。通常のリリースビルドではこの引数は効きません。

論理 Near を 0.3 m、Far を $2^{95}$ m とすると、50 km での H2 の理論上の 1 刻みは D16 で約 **51.2 m**、D24 で約 **20.0 cm**、D32 float で約 **3.17 mm** です。二枚板の試験では、両方の板が重なる領域で奥の板が誤って見える画素の割合を測ります。描画順を入れ替えて測った 2 つの割合を平均し、25% を超えるすき間と 25% 以下になるすき間の間を **E25** の境界として記録します。例えば、片方の順で 50%、もう片方で 0% なら平均は 25% です。境界はカメラの位置によって変わるため、理論上の 1 刻みの幅や、常に識別できる最小間隔とは区別してください。

D32 の H2 で Skybox を使う場合、空を不透明な物体より先にカラーへ描きます。空が通常の透視深度で手前の物体を覆うのを防ぐためです。独自の Renderer Feature で空を描く場合は、描画順と深度の符号化を確認してください。

## LargeWorld.unity で薄板の前後が入れ替わる理由

開発用プロジェクトでは、`Omni → Verification → LargeWorld Depth Resolution` の「E25 一覧」で、保存された二枚板の測定記録を比較できます。Game View に重ねるには、Game View を開いて `Omni → Verification → LargeWorld Depth Resolution in Game View` を選びます。このツールは配布用 Core には含まれません。

`LargeWorld.unity` をアクティブにすると、一覧の上に Main Camera から赤い板の中心までの現在の奥行きと、赤・青の板の中心間隔が表示されます。両方ともカメラの視線方向への投影値なので、カメラを回すと変わります。板の中心間隔に板の厚みの補正は含みません。

「測定距離」はすき間を変えたときのカメラ距離です。「E25 板間隔」は、二通りの描画順で奥の板が見える画素の割合を平均し、25% をまたいだすき間の範囲です。「距離探索の指定すき間」を選ぶと、そのすき間で測った「E25 到達距離」が変わります。表示は固定位置の実測区間です。シーンの現在値や、区間内なら必ず識別できるという保証を示すものではありません。128 地点での平均を確認するには「統計 E25」を選びます。

「性能」タブでは、物体数、静止・平行移動・回転、通常 Renderer・製品 BRG を選びます。表示するのは保存済みの計時結果です。GPU の括弧内は有効件数と発行件数です。相対座標と H2 表は対象の転送量だけを示し、GPU 全体の転送量は含みません。

板の間隔がその距離での深度 1 刻みより狭いと、カメラの位置によっては両方の板が同じ値に丸められます。カメラを動かすと、片方だけが次の刻みに進み、手前の板が再び見えることがあります。見え方を比較するときは、奥の板が見えた画素の割合と、移動中に表示が切り替わった画素の割合を別々に確認してください。奥の板が見える回数が減っても、ちらつきが増える場合があります。

`LargeWorld.unity` では、手前の赤い板と奥の青い板が同じ画素を覆います。二枚が同じ値に丸められると、Reversed-Z の `GreaterEqual` では後に描いた板の色が残ります。前方約 50 km、間隔 5 cm の組では、原点移動後の GPU 計測でも赤と青の入れ替わりが見つかりました。一部の画素では、深度バッファへの保存前に、対数写像した座標の単精度計算で奥行きの差が消えたり逆転したりしました。

透視投影の交点方式では、同じ画素を覆う面に共通の視線を使い、面ごとに交点までの距離を写像します。交点の位置から向きを求め直すときの丸めによる逆転を減らせます。それでも写像後の距離や深度が同じ値に丸められることがあります。薄い板を配置するときは、描く順番を入れ替えても手前の面が見えるか確かめてください。

交点方式では、写像前の交点の奥行きをカメラの前方軸に沿って測り、論理 Near より手前と論理 Far より奥を切り取ります。遠面をまたぐ広い床でも、画素ごとに表示範囲を判定します。

### 二枚板の誤表示率を試す

まず **50 km、すき間 5 cm、H2 D24** で、描画順を「赤 → 青」と「青 → 赤」に切り替えます。画面中央の色は固定位置の計算結果です。深度が同じなら、後に描いた板が残ります。両方の順で平均する誤表示率は、順を切り替えても変わりません。

次に **E25** を押すと、すき間を理論上の約半刻みに合わせられます。E05 は平均誤表示率 5%、E01 は 1% が目安です。同じ距離で D16 と D32 に切り替えて、同じすき間が何刻みに相当するか比べてください。上の実測欄は保存済みの記録です。下の計算を変えても実測値は変わりません。

**誤表示率の実測点**では、横軸がすき間、縦軸が両描画順の平均誤表示率です。丸が通常 Renderer、ひし形が製品 BRG、破線が位置を均等にずらした場合の理論値です。「E25 付近を拡大」を外すと、測定したすき間の全体を見渡せます。点が重なるときはスライダーで 1 点ずつ選べます。

**平均 25% の内訳を確かめる**には、50 km、128 地点平均、H2 D24 を選び、Renderer の右側のボタンを押します。すき間は約 10.096 cm です。手前を先に描くと誤表示率は 50%、奥を先に描くと 0% なので、平均は 25% です。深度を別に比べると、手前の板が正しく近いと判定された割合は 50%、同値は 50%、逆転は 0% でした。この例で描画順が結果を左右するのは、同値のときに後から描いた板が見えるためです。

グラフの下にある **誤表示率を 25%・5%・1% に抑えるためのすき間を比べる** を開きます。1 au、製品 BRG、128 地点平均の H2 D32 では、各基準を満たした側のすき間が約 4.79 km、8.66 km、9.49 km です。固定位置の 50 km に切り替えると、同じ 2 点の間で複数の基準をまたぐことがあります。各行の左右の誤表示率も確認してください。

<iframe class="omni-interactive" src="../../Shared/Interactive/largeworld-plate-gap/index.html" title="二枚板の誤表示率と E25 の実測・理論比較" loading="lazy" height="1800"></iframe>

[チャートを別のタブで開く](../../Shared/Interactive/largeworld-plate-gap/index.html)

### 板の隙間の目安

論理 Near が 0.1 m、Far が $2^{95}$ m の場合、50 km 先では次のようになります。1 刻みの幅を $s$、すき間を $g$ とします。1 刻みの中で位置が均等に分布し、前後の逆転がなければ、同値率はおよそ $\max(0,1-g/s)$ です。同値のとき片方の描画順だけで奥の板が見えるので、両順の平均誤表示率は同値率の半分です。

| 形式 | 理論 1 刻み | 理論 E25 | 実測 E25・通常 Renderer | 実測 E25・製品 BRG |
| --- | ---: | ---: | ---: | ---: |
| H2 D16 | 52.02 m | 26.01 m | 25.81～25.86 m | 25.81～25.86 m |
| H2 D24 | 20.31 cm | 10.16 cm | 10.08～10.10 cm | 10.23～10.27 cm |
| H2 D32 | 3.224 mm | 1.612 mm | 1.606～1.612 mm | 1.599～1.603 mm |

実測は LargeWorld、Unity 6000.6.12f1、Direct3D 12、GeForce RTX 4060 Ti、Lit、View Scale 1。通常 Renderer は Run ID `20261221-055655-462`、製品 BRG は `20261221-060002-724` です。形式ごとに 128 地点で両描画順の誤表示率を平均し、その地点平均を使いました。左端が 25% 超、右端が 25% 以下で、区間の幅は探索の細かさを表します。

**固定した視点での結果は変わります。** 同じ条件で通常 Renderer の D16 を 1 地点だけで調べると、境界は約 7.33～7.35 m でした（Run ID `20261221-055138-085`）。同じ番号の範囲のどこに板があるかによって、次の番号までの距離が変わるためです。「実測 E25 到達距離」では、すき間を固定し、距離を変えたときに 25% をまたぐ局所区間を示します。その先で再び 25% 以下となる地点もあります。

**D24 から D32 への改善幅**は、D24 の E25 すき間を D32 の値で割り、底を 2 とする対数を取った値です。約 6 bit なら約 64 分の 1 のすき間に相当します。理論差は約 5.9773 bit です。50 km、1 天文単位、1 光年、論理上限の約 80% の 4 距離で同じ重みを付けた平均は、通常 Renderer で 5.9695～5.9780 bit、製品 BRG で 5.9680～5.9758 bit でした。上限の約 80% では、巨大な物体に対する視線の判定を修正した後の BRG の記録を使っています。D32 の両経路の探索区間は端点で接しました。図の同じ距離の固定位置は修正前の参考値です。測定した 4 距離に限った結果で、各 Run ID は図の「測定条件と区間の読み方」で確認できます。

グラフの横軸は論理 Near から Far までの前方距離、縦軸は板間隔（cm）です。曲線は 1 刻みの幅です。丸を横に動かすと距離、縦に動かすとすき間が変わります。従来方式を選ぶと直線 D24 と透視 D32 の保存の刻みを比べられます。従来方式のノイズは模式図です。実際の利用時には、画面の端や移動中も含めて両方の描画順で確認してください。

## 二枚の板で D24 と D32 の刻みを比べる

2 枚の板を画面の同じ位置に重ねたとします。手前だけを表示するには、深度バッファに書く値に違いが残っていなければなりません。最初の表示は H2 です。「割り当て」を「従来の Omni」に変えると、H2 で D32 の刻みがどれだけ細かくなったかを確かめられます。「従来方式の GPU 撮影」では、H2 を入れる前に撮った画像で赤と青の描画順を入れ替えられます。

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-format-test/index.html" title="赤と青の薄板をどこまで見分けられるか" loading="lazy" height="940"></iframe>

[図を別のタブで開く](../../Shared/Interactive/depth-format-test/index.html)

Near を 0.1 m、View Scale を 1、板を圧縮後の 11.75 m(実際の距離で約 3.44 km)に固定した計算例です。1 刻みの長さは描画空間の値です。H2 の論理 Far は、写した距離の 1.05 倍が描画 Far になる値で、表せる上限の $2^{95}$ m までとしています。

| 描画 Far | 方式 | D24 の 1 刻み | D32 float の 1 刻み | D32 の細かさ |
| --- | --- | ---: | ---: | ---: |
| 20 m | H2 | 1.33 µm | 0.0212 µm | 63.0 倍(5.98 bit) |
| 20 m | 従来(D24 直線、D32 透視) | 1.19 µm | 0.32 µm | 3.71 倍(1.89 bit) |
| 100 m | H2 | 5.86 µm | 0.0930 µm | 63.0 倍(5.98 bit) |
| 100 m | 従来(D24 直線、D32 透視) | 5.95 µm | 0.64 µm | 9.27 倍(3.21 bit) |

D32 float の値は 0 に近い側へ集まっています。従来の透視深度では、その多くが余っていました。H2 は値の大きさではなく値の順番に距離を割り当てるので、D32 の 1,056,964,608 刻みを等しい比率で使い切ります。D24 は 16,777,214 刻みなので、差は $\log_2(1056964608 / 16777214) \approx 5.98$ bit です。どの距離でもこの差は変わりません。

D24 だけを見ると、この距離では従来の直線深度のほうが少し細かい場合があります。H2 は、近くから遠くまで相対的な細かさをそろえる配分だからです。

従来方式の GPU の二枚板試験では診断用 Far を 101 に固定しました。描画順を逆にして色が変わった画素は、D32 で透視 238 → 直線 911、D24 で透視 1,070 → 直線 911 でした。従来の Omni は、形式ごとに変化が少ない組(D32 は透視、D24 は直線)を使っていました。H2 の実測は、上の「板の隙間の目安」にあります。自作の Pass が深度を読むときも書くときも、同じカメラの符号化を使ってください。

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

### 従来方式の数値の例

上の式を倍精度で計算した、区別できる距離の差の比 $\Delta d / d$ です。条件: $n_c = 0.3$、$f_c = 1000$、$N = 0.3$ m($M = 1$)、論理 Far は既定、縦の視野 60°・16:9(Omni の $n_{hw} = 0.3556$、$f_{hw} = 99.75$)、逆 Z、画面の中央の視線。$\Delta D$ は、保存の刻みと、深度の値を float で 1 回計算するときの丸め(式の大きい方の項 × $2^{-24}$)の大きい方とした目安で、写像の計算の丸めは含みません。

| 距離 $d$ | 標準(D32 float) | 従来 Omni(D32 float、透視) | 標準(D24) | 従来 Omni(D24、直線) |
| --- | --- | --- | --- | --- |
| 1 m | $9.9\times10^{-8}$ | $1.2\times10^{-7}$ | $2.0\times10^{-7}$ | $8.2\times10^{-6}$ |
| 10 m | $6.2\times10^{-8}$ | $1.9\times10^{-7}$ | $2.0\times10^{-6}$ | $4.5\times10^{-6}$ |
| 100 m | $7.8\times10^{-8}$ | $3.2\times10^{-7}$ | $2.0\times10^{-5}$ | $4.1\times10^{-6}$ |
| 900 m | $6.0\times10^{-8}$ | $7.0\times10^{-7}$ | $1.8\times10^{-4}$ | $4.1\times10^{-6}$ |
| $6.371\times10^{6}$ m(地球の半径) | 描けない | $9.3\times10^{-7}$ | 描けない | $4.1\times10^{-6}$ |
| $1.496\times10^{11}$ m(1 天文単位) | 描けない | $1.5\times10^{-6}$ | 描けない | $4.1\times10^{-6}$ |
| $9.461\times10^{15}$ m(1 光年) | 描けない | $2.2\times10^{-6}$ | 描けない | $4.1\times10^{-6}$ |
| $2^{95}$ m | 描けない | $3.9\times10^{-6}$ | 描けない | $4.1\times10^{-6}$ |

どの深度の形式を使うかは、Graphics API(`UNITY_REVERSED_Z`)と URP の設定で決まります。この表は Direct3D 12 の逆 Z で、H2 を使わない場合の計算です。同じ論理 Near・Far の H2 では、$\Delta d / d$ はどの距離でも D24 が約 $4.0\times10^{-6}$、D32 float が約 $6.3\times10^{-8}$ です。

### 操作して確かめる

縦軸は 1 刻みを距離で割った相対値です。下の線ほど細かい差を表せます。論理 Near・Far を固定して距離を変えると、H2 の 3 本は水平のまま、表の 1 刻みと理論 E25 のすき間が距離に比例して変わります。形式の選択は標準と従来の透視深度に適用されます。

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-precision/index.html" title="深度の精度を比べる" loading="lazy" height="1190"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/depth-precision/index.html)。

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
