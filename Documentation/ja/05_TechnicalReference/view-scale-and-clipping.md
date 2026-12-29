---
id: technical.view-scale-and-clipping
status: draft
description: "View Scale M = Camera の Near ÷ 論理 Near の意味、論理 Near の平面を 1 枚のハードウェアの平面で表せない理由、安全側の Near と中心の under-clip、論理 Far と実際の Far の決め方。"
---
# View Scale と Near・Far

Omni の対数描画は、Camera の Near・Far の意味を、論理空間(写像前)と描画空間(写像後)に分けて扱います。このページは、View Scale $M$ の決まり方と、Near・Far の面が実際にどこで切るかを定義します。

写像そのものの定義は [放射対数写像の定義](radial-mapping.md) にあります。

## 要点

- $M = n_c / N$ です。$n_c$ は Camera の Inspector の Near(描画空間)、$N$ は `RadialCamera.nearClip`(論理空間、m)です。Omni は $n_c$ を書き換えません。
- `RadialCamera` を追加すると、論理 Near はその Camera の Near から始まります。同じコンポーネントを再有効にしたときは、後から設定した論理 Near を使います。シーンに保存した値は、開き直したときも使われます。
- 写像はごく近い範囲も縮めるので、論理 Near の平面は、1 枚のハードウェアの Near の平面では表せません。Omni はハードウェアの Near を、画面の隅で切りすぎない位置 $n_{hw}$ へ置きます。そのぶん画面の中央では、論理 Near より少し手前まで残ります(中心の under-clip)。
- 論理 Far $L$ は、物体ごとの判定(論理空間の球)と、ハードウェアの Far(写像後の距離 $F(L)$ をもとに決める)の 2 つで効きます。交点方式のシェーダーと、H2 が有効なカメラでは、画素ごとに論理 Far の平面でも切ります。

## 記号

| 記号 | 意味 | 単位 |
| --- | --- | --- |
| $n_c$ | Camera の Inspector の Near(`Camera.nearClipPlane`)。描画空間 | Unity の距離の単位 |
| $f_c$ | Camera の Inspector の Far(`Camera.farClipPlane`)。描画空間 | Unity の距離の単位 |
| $N$ | 論理 Near(`RadialCamera.nearClip`)。論理空間 | m |
| $L$ | 論理 Far(`RadialCamera.farClip`)。論理空間 | m |
| $M$ | View Scale。$M = n_c / N$ | Unity の距離の単位 ÷ m |
| $F(d)$ | 写像。$F(d) = \log_2(1 + d\,M)$ | Unity の距離の単位 |
| $\theta$ | 画素の視線と、Camera の正面の向きとのなす角 | rad |
| $\theta_c$ | 画面の隅の画素での $\theta$(視錐台の対角) | rad |
| $n_{hw}$, $f_{hw}$ | 描画のあいだ GPU の投影行列に使う Near と Far。描画空間 | Unity の距離の単位 |

## 定義

### View Scale

$$
M = \frac{n_c}{N}, \qquad \log_2 M = \log_2 n_c - \log_2 N
$$

- $n_c$ は利用者が Inspector で決めた値です。描画のあいだだけ Omni が Camera へ同期する Near($n_{hw}$)は写像の結果なので、$M$ の分子には戻しません。
- $N$ を小さくすると $M$ が大きくなり、近くが大きく描かれます。たとえば $n_c = 0.1$、$N = 10^{-9}$ m なら $M = 10^{8}$ で、Near の面は論理空間の 1 nm を表します。Camera の Near を下げずに、極小の物を描けます。
- 写像の曲がり始めは論理の距離で約 $1/M$ です。$M$ は写像へ渡す前の距離に掛かるので、$M$ を変えると曲がり始めも一緒に動きます。

### 論理 Near の平面

論理 Near は、写像の中心(目)からの距離の球ではなく、Camera の正面に垂直な平面です。

$$
\text{見える} \iff (\mathbf{P} - \mathbf{E}) \cdot \hat{\mathbf{f}} \ge N
$$

$\mathbf{P}$ は物体の点、$\mathbf{E}$ は目、$\hat{\mathbf{f}}$ は Camera の正面の向き(論理空間)です。

### 1 枚のハードウェアの平面では表せない理由

角 $\theta$ の画素の視線で、論理 Near の平面に当たる点は、目から $N / \cos\theta$ の距離にあります。写像は向きを変えないので、写像後のその点の奥行き(描画空間の正面方向の成分)は次のとおりです。

$$
z_{N}(\theta) = F\!\left(\frac{N}{\cos\theta}\right)\cos\theta
$$

$F$ は原点を通る上に凸な関数($F(x)/x$ が $x$ について減る)なので、$z_N(\theta)$ は $\theta$ が大きいほど小さくなります。写像後の論理 Near は、画面の中央が最も奥に出た曲面です。ハードウェアの Near は平面なので、両者を一致させることはできません。$M = 1$ でも写像は恒等ではない(原点の傾きは $1/\ln 2$)ため、この差は常にあります。

![視錐台の上半分を横から見た図。左は論理空間で、論理 Near の平面(青)と、ハードウェアの Near が実際に切る位置(橙)。右は描画空間で、ハードウェアの Near の平面(橙)と、論理 Near の平面を写像した曲線(青)。2 つは画面の隅で接する。n_c = 0.3、N = 0.3、視野 60°、16:9 の値。](../../Shared/Diagrams/logical-near-and-camera-near.svg)

### 安全側の Near

Omni は、論理 Near の平面より奥の点をどの画素でも切らないよう、ハードウェアの Near を画面の隅での値に合わせます。

$$
\cos\theta_c = \frac{1}{\sqrt{1 + t_v^2 + t_h^2}}, \qquad t_v = \tan\frac{\phi_v}{2},\; t_h = t_v \cdot a
$$

$$
n_{hw} = F\!\left(\frac{N}{\cos\theta_c}\right)\cos\theta_c
$$

$\phi_v$ は縦の視野角、$a$ は縦横比(横 ÷ 縦)です。物理カメラ(Physical Camera)のレンズを使う Camera では、投影行列から非対称な視錐台の隅を求めて $\cos\theta_c$ にします。

角 $\theta$ の画素で、ハードウェアの Near が実際に切る論理空間の奥行きは次のとおりです。

$$
z_{\text{clip}}(\theta) = \cos\theta \cdot F^{-1}\!\left(\frac{n_{hw}}{\cos\theta}\right) \le N
$$

等号は画面の隅($\theta = \theta_c$)で成り立ちます。それ以外の画素では、論理 Near より手前の点も切られずに残ります。

### 中心の under-clip

画面の中央($\theta = 0$)で、切る位置が論理 Near からどれだけ手前へずれるかを、比で表します。Inspector に Center Under-clip(中心の under-clip)として出る値です。

$$
u = 1 - \frac{F^{-1}(n_{hw})}{N}
$$

$N\,M = n_c$ なので、$F(N/\cos\theta_c) = \log_2(1 + n_c/\cos\theta_c)$ です。したがって $n_{hw}$ と $u$ は **Camera の Near $n_c$ と視野だけで決まり、論理 Near $N$ には依りません**。$n_c$ が 1 より十分小さいと、写像は原点の近くで一様な拡大に近いので、$u$ は 0 に近づきます。

### 画素ごとに論理 Near で切るシェーダー

変換した URP のシェーダー(Lit、Simple Lit、Baked Lit、Unlit とその深度・法線のパス)は、ハードウェアの Near に頼らず、画素シェーダーで論理 Near の平面で切ります。

- 頂点シェーダーは clip 座標の $z$ を $w/2$ にし、ハードウェアが Near と Far で切らないようにします(`OmniRadialLogicalNearRasterClip`、交点方式では `OmniFacePlaneRasterClip`)。
- 画素シェーダーは、画素の面上の点の論理空間の奥行き $(\mathbf{P}-\mathbf{E})\cdot\hat{\mathbf{f}}$ を求め、$N$ より手前なら捨てます。Far 側は、交点方式と、H2 が有効なカメラでは、論理 Far の平面より奥の画素を捨てます。それ以外では、写像後の深度がハードウェアの Far を越えた画素を捨てます(`OmniRadialResolveFragmentDepth` の第 4 引数 `true`、`OmniFacePlaneDepth`)。

この処理は、目が写像の中心にある透視投影の Camera で働きます(観察カメラ、正投影、剛体アンカーの物は除く)。この処理を持たないシェーダーと、H2 が無効なときの Shader Graph は、ハードウェアの Near $n_{hw}$ で切られるので、中心の under-clip の分だけ手前が残ります。

### 論理 Far

論理 Far $L$ は 2 つの経路に効きます。

1. **物体ごとの判定(CPU)**: 物体の境界の箱で、目から最も近い点までの距離が $L$ より遠いと証明できた物を描きません。比べるのは論理空間の距離(球)です。判定できない場合は描く側に倒します。
2. **ハードウェアの Far(GPU)**: 写像後の距離 $F(L)$ が投影の範囲に入るよう、Far を決めます。

$$
f_{\text{need}} = \min\!\left(1.05\,F(L),\; 10^{6}\right)
$$

対応する透視カメラの対数描画では $f_{\text{need}}$ を描画 Far の基準にし、光源や補助描画の追加要件も含めます。保存された Camera Far $f_c$ は描画後に復元します。
URP の影が有効なカメラでは、URP Asset の Shadow Distance と保存された Camera Far のうち短い方の距離も、描画 Far の決定に含めます。

Forward の自動投影を使う単眼 Game カメラでは、保存された Camera Far が主光源の影距離の上限になる場合に、URP の影がその距離を参照するようにします。対数深度の投影と、描画対象を選ぶ拡張済みのカリング範囲は別に保持します。

$$
\frac{f_{hw}}{n_{hw}} > 2^{20} \;\Rightarrow\; f_{hw} = n_{hw}\cdot 2^{20}
$$

- 最後の式は、単精度の透視投影の行列が退化しないための上限です。Near を守り、Far だけを縮めます。
- 写像して描く Camera で、点光源・スポットライトの照らす範囲のためだけに Far が足りないときは、比の上限を $2^{22}$ まで緩め、Far を光の要る奥行きまで広げます。
- Forward+ で反射プローブのブレンドとアトラスを有効にすると、Omni は描画用 Far の短縮で影響範囲全体が見切れる反射プローブを補います。この補正は保存されたカメラの視界にあるプローブに適用し、保存された Far と通常の投影精度の上限を守ります。物体の表示距離には論理 Far が使われます。
- ハードウェアの Far は平面です。上限($10^{6}$ と比の上限)で縮められない限り、$f_{hw}$ は $F(L)$ より 5% 以上奥にあるので、論理 Far の球の内側の点を Far で切ることはありません。逆に、論理 Far の少し外の点が画素として残ることはあります(物体ごとの判定で除かれず、画素ごとに論理 Far で切る処理も働かない場合)。

論理 Far の既定値は表せる最大値(約 $3.96\times10^{28}$ m)で、実質的に無制限です。

Omni Manager が通常のゲームカメラに `RadialCamera` を自動で追加するときは、元のカメラの Far を論理 Far の初期値にします。たとえば Far が 10 m なら、対数化後も 10 m です。さらに遠くまで表示するには論理 Far を広げてください。追加後は元の Far に追従しません。手動で追加した場合と、カメラ自身または親に `Omni.Logical.Transform` がある場合は、既定値のままです。既存の `RadialCamera` の設定は維持します。

## 実装の式

- $M$ は実数として作らず、$\log_2 M = \log_2 n_c - \log_2 N$ を単精度で求めます(`EffectiveLog2ViewScale`)。値が有限でなければ 0($M = 1$)にします。
- $n_{hw}$ は $\log_2$ の領域で計算します。$\log_2(N/\cos\theta_c) = \log_2 N - \log_2\cos\theta_c$ を写像へ入れ、結果へ $\cos\theta_c$ と丸めの余裕 $(1 - 10^{-6})$ を掛けます。

$$
n_{hw} = F\!\left(2^{\,\log_2 N - \log_2 \cos\theta_c}\right)\cos\theta_c\,(1 - 10^{-6})
$$

- 決められない場合(`RadialCamera` が無効、視野が不正、値が有限でない)は、Camera の Near をそのまま使います。
- $n_{hw}$ と $f_{hw}$ は、Camera ごとの描画のあいだだけ投影行列へ入れ、描画の後に元へ戻します。写像の結果が Camera の値と一致するとき(恒等の領域)は上書きしません。
- 論理 Scene View では、Near と Far のプロパティも同期し、Unity の CPU カリングが作る錐台と GPU の投影を一致させます。

## 限界

- 正投影の Camera は写像しないので、このページの Near の扱いは透視投影の Camera だけのものです。
- ハードウェアの Far の絶対の上限は $10^{6}$ です。論理 Far から描画 Far を決めるカメラでは、$f_c$ がそれより大きくても描画 Far の基準には使いません。
- 物体ごとの論理 Far の判定は、目が写像の中心にある Camera(自己中心の表示)で働きます。観察カメラでは使いません。

## 数値の例

上の式を倍精度で計算した値です。縦の視野 60°、縦横比 16:9 のとき $\theta_c = 49.66°$、$\cos\theta_c = 0.64728$ です。

| $n_c$ | $N$ | $M$ | $n_{hw}$ | $F(N)$ | $F^{-1}(n_{hw})$ | 中心の under-clip |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 0.3 | 0.3 m | 1 | 0.35562 | 0.37851 | 0.27953 m | 6.82 % |
| 0.3 | $10^{-3}$ m | 300 | 0.35562 | 0.37851 | $9.318\times10^{-4}$ m | 6.82 % |
| 0.1 | $10^{-9}$ m | $10^{8}$ | 0.13415 | 0.13750 | $9.745\times10^{-10}$ m | 2.55 % |

同じ $n_c = 0.3$、$N = 0.3$ m で視野だけを変えると、縦の視野 90°(16:9)で 14.3 %、縦の視野 30°(1:1)で 0.94 % です。

論理 Far は次のとおりです。$f_{hw}$ は、$f_c = 1000$ で、URP の影が有効、Shadow Distance が 50 のときの値です。光源や反射プローブの追加要件はない場合です。

| $M$ | $L$ | $F(L)$ | $f_{\text{need}}$ | $f_{hw}$ |
| --- | --- | ---: | ---: | --- |
| 1 | 既定(約 $3.96\times10^{28}$ m) | 95.000 | 99.750 | 99.750 |
| $10^{8}$ | 既定 | 121.58 | 127.65 | 127.65 |
| 1 | $10^{4}$ m | 13.288 | 13.952 | 50(影の距離) |

## 操作して確かめる

Near、視野、画面の形、論理 Far を動かして、$n_{hw}$、中心の under-clip、Far の決まり方を確かめられます。図は $M = 1$(既定)の場合です。

<iframe class="omni-interactive" src="../../Shared/Interactive/view-scale-explorer/index.html" title="Near・Far を確かめる" loading="lazy" height="1100"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/view-scale-explorer/index.html)。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| $M$ の定義と求め方、論理 Near の平面、既定値 | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `nearClip`、`farClip`、`EffectiveLog2ViewScale`、`DefaultNearClip`、`DefaultFarClip` |
| 画面の隅の角、安全側の Near、中心の under-clip | `Assets/Omni/Core/Runtime/Logical/NearClipMath.cs` | `TryGetPerspectiveCosMinAngle`、`TryGetSafeRenderNear`、`SafeRenderNearGuard`、`TryGetCenterUnderClipRatio`、`TryGetSignedNearDistance` |
| ハードウェアの Near と Far の決め方、物理カメラの隅の角 | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `UpdateClipPlaneOverride`、`ResolvePerspectiveSafeRenderNear`、`TryGetPhysicalPerspectiveCosMinAngle`、`TryGetRadialFarRequirement`、`FarClipMarginFactor`(1.05)、`MaxFarClipPlane`($10^6$) |
| Far と Near の比の上限 | `Assets/Omni/Core/Runtime/RadialProjectionContract.cs` | `MaxSafeCullingFarNearRatio`($2^{20}$)、`MaxSafeLightFarNearRatio`($2^{22}$)、`TryCondition` |
| 物体ごとの論理 Far の判定 | `Assets/Omni/Core/Runtime/Render/RadialShellPolicy.cs` | `TryClassifyBounds`、`ShouldRemainVisible` |
| 画素ごとの論理 Near の判定 | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialLogicalNearRasterClip`、`OmniRadialResolveFragmentDepth` |
| 交点方式での判定 | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | `OmniFacePlaneRasterClip`、`OmniFacePlaneDepth` |
| 変換した URP のシェーダーへの書き込み | `Assets/Omni/Core/Editor/Manager/Hlsl/HlslRadialDepthRewrite.cs` | `FragmentDepthAssignment` |
| 値の責務の分け方 | `DevelopmentDocs/LogicalNearClip仕様.md` | 「独立した値と責務」「Camera と復元」 |

## 関連

- [放射対数写像の定義](radial-mapping.md): 写像 $F$ と逆写像
- [深度バッファと深度の精度](depth.md): $n_{hw}$ と $f_{hw}$ で作る深度の精度
- [頂点変換と大きな三角形](vertex-transform.md): 画素ごとの深度と、ラスタで切らない clip 座標
- [Camera](../02_UserGuide/camera.md): Inspector での設定
- [RadialCamera](../APIReference/CSharp/Runtime/components/radial-camera.md): `nearClip`、`farClip`、`SetViewScale`
