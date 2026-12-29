---
id: technical.radial-mapping
status: verified
description: "Omni の対数描画(Radial)が使う写像 F(d) = log2(1 + d·M) の定義、逆写像、向きを保つ性質、局所の倍率と、実装が数値を安定に保つための式の形。"
verified:
  commit: f71de82f4
  date: 2026-11-28
  method: "式・定数・関数名を、下の「根拠にしたソース」のファイルと 1 つずつ突き合わせた。数値の例は同じ式を倍精度で計算した。GPU の実行結果との数値の比較はしていない。"
---
# 放射対数写像の定義

Omni の対数描画(コード上の名前は Radial)は、**写像の中心からの向きを変えず、距離だけを対数で写します**。このページは、その写像を数式で定義し、実装がどの形で計算しているかを示します。

数式を使わない説明は、[放射対数レンダリングを直感で理解する](../00_Overview/radial-log-rendering.md) を読んでください。

## 要点

- 写像は 1 つだけです。$F(d) = \log_2(1 + d\,M)$。曲線の種類や線形の区間を選ぶ設定はありません。
- 調整できるのは View Scale $M$ だけです。曲線は、論理の距離がおよそ $1/M$ のところで曲がり始めます。
- 近くでは一様な拡大($M/\ln 2$ 倍)に近づき、遠くでは距離が 2 倍になるごとに描画の距離が 1 だけ増えます。

## 記号

| 記号 | 意味 | 単位 |
| --- | --- | --- |
| $\mathbf{p}$ | 写像の中心から見た、物体の点の相対位置(論理空間、写像前) | m |
| $d$ | 中心からの距離。$d = \lVert \mathbf{p} \rVert$ | m |
| $\hat{\mathbf{u}}$ | 中心から点への向き。$\hat{\mathbf{u}} = \mathbf{p} / d$ | なし |
| $M$ | View Scale。$M = \text{Camera の Near} \div \text{論理 Near}$ | Unity の距離の単位 ÷ m |
| $F(d)$ | 写像後の距離(描画空間) | Unity の距離の単位 |
| $\mathbf{p}'$ | 写像後の相対位置(描画空間、写像後) | Unity の距離の単位 |

**写像の中心**は、通常は描画するカメラの位置です。観察カメラ([RadialObserverRig](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md))のように、あるカメラを中心に写像した世界を別の場所から眺める場合は、中心と目の位置が別になります。どちらの場合も、距離 $d$ は中心から測ります。

## 定義

$$
\mathbf{p}' = \hat{\mathbf{u}}\,F(d), \qquad F(d) = \log_2\!\left(1 + d\,M\right)
$$

- 入力も出力も、**中心からの相対ベクトル**です。絶対座標は式に現れません。
- $M$ は、写像へ渡す**前**の距離に掛かります。写像の結果へ後から掛けるのではありません。そのため、$M$ を大きくすると曲がり始めの距離 $1/M$ も一緒に近づきます。
- $d = 0$ のとき $\mathbf{p}' = \mathbf{0}$ です。

![M = 1 の写像 F(d) の曲線。横軸は距離 d(対数の目盛り)、縦軸は F(d)。d = 1 m の付近で曲がり、左は F ≈ d / ln 2、右は F ≈ log2 d に近づく。](../../Shared/Diagrams/radial-mapping-curve.svg)

### 近くと遠くでの形

| 範囲 | 近似 | 見え方 |
| --- | --- | --- |
| $d\,M \ll 1$(近く) | $F(d) \approx d\,M / \ln 2$ | 一様な拡大。形は変わらない |
| $d\,M \gg 1$(遠く) | $F(d) \approx \log_2(d\,M)$ | 距離が 2 倍になるごとに、描画の距離が 1 増える |

$M = 1$ でも、写像は恒等(何もしない変換)にはなりません。原点の近くの傾きは $1/\ln 2 \approx 1.4427$ です。

## 逆写像

描画の距離 $F$ から論理の距離 $d$ を求める式です。Decal が Scene の深度から位置を復元するときや、カリングの範囲と Inspector の表示を求めるときに使います。

$$
d = \frac{2^{F} - 1}{M}, \qquad \mathbf{p} = \hat{\mathbf{u}}'\,d \quad \left(\hat{\mathbf{u}}' = \mathbf{p}' / \lVert \mathbf{p}' \rVert\right)
$$

向きは写像で変わらないので、$\hat{\mathbf{u}}' = \hat{\mathbf{u}}$ です。

## 向きを保つ性質

$\mathbf{p}'$ は $\mathbf{p}$ と同じ向きを持ちます。したがって、中心にカメラがあるとき、**どの点も画面の同じ位置へ写ります**。変わるのは奥行きだけです。

このことから、次が成り立ちます。

- 透視投影で見た輪郭、重なりの前後、画面上の大きさは、写像の前後で同じです。
- カメラの視錐台の側面(上下左右の 4 枚の平面)は中心を通るので、写像しても同じ平面のままです。変わるのは Near と Far の面だけです([View Scale と Near・Far](view-scale-and-clipping.md))。
- 中心から外れた場所から見ると、世界は縮んで見えます。これが観察カメラの絵です。

### 3D で確かめる

左が目から見た絵、右が同じ世界を外から見た絵です。「縮める(Omni)」と「縮めない(標準)」を切り替えても、左の絵は変わりません。変わるのは、右の世界の形だけです。

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="目からは同じ、外から見ると縮んでいる" loading="lazy" height="820"></iframe>

図が表示されない場合は、[3D の図を単独で開きます](../../Shared/Interactive/radial-world-explorer/index.html)。

## 局所の倍率

ある点のまわりの小さな領域は、写像によって、向きごとに違う倍率で伸び縮みします。写像は中心のまわりで回転対称なので、倍率は 2 種類だけです。

| 向き | 倍率 | 意味 |
| --- | --- | --- |
| 接線方向(中心への向きに垂直) | $s_t = \dfrac{F(d)}{d}$ | 画面の縦と横に当たる |
| 放射方向(中心への向き) | $s_r = F'(d) = \dfrac{M}{\ln 2\,(1 + d\,M)}$ | 奥行きに当たる |

ヤコビ行列は、放射方向の成分へ $s_r$、接線方向の成分へ $s_t$ を掛ける形になります。

$$
J = s_r\,\hat{\mathbf{u}}\hat{\mathbf{u}}^{\mathsf T} + s_t\left(I - \hat{\mathbf{u}}\hat{\mathbf{u}}^{\mathsf T}\right)
$$

- 接線ベクトルは $J$ で変換します。
- 法線は $J$ の逆転置で変換し、その後で正規化します。放射方向の成分へ $1/s_r$、接線方向の成分へ $1/s_t$ を掛けます。
- 原点の極限では $s_t = s_r = M/\ln 2$ で、写像は一様な拡大になります。
- 遠くでは $s_r$ が $s_t$ より速く小さくなります。比 $s_t / s_r$ は $\ln(d\,M)$ の程度で増え、物体は奥行きの向きに薄くなります。$M = 1$ のときの比は、1 km で約 6.9、1 光年で約 36.8 です。
- 目から見て広い角度を占める物は、薄くなるだけでなく曲がります。目を中心とする球面は、写像後も目を中心とする球面だからです。目からの角半径が $\theta$ の遠い球では、表側の面が半径 $F$ の球面に近づき、ふちは中心より目の側へ約 $F(1 - \cos\theta)$ だけ出ます。目の側がへこんだ皿の形です。

照明は、写像後の位置ではなく、写像前の位置で計算します([ライティングを評価する空間](lighting-space.md))。

## 実装の式

ここまでの式は数学の定義です。実装は、同じ関数を**数値が壊れない形**で計算します。論理の距離は $10^{-29}$ m から $10^{28}$ m までの幅を取り得るので、$d\,M$ や $2^{F}$ を単精度の数としてそのまま作ると、溢れたり、桁が落ちたりするからです。

### 入力の形

GPU へは、相対位置を**仮数と 2 の指数**に分けて渡します。

$$
\mathbf{p} = \mathbf{m} \cdot 2^{e}, \qquad \log_2 d = \log_2 \lVert \mathbf{m} \rVert + e
$$

$M$ も実数としては渡さず、$\log_2 M$ だけを渡します。写像へ入れる量は、次の 1 つの数です。

$$
x = \log_2(d\,M) = \log_2 d + \log_2 M
$$

### 写像

$$
F = \log_2\!\left(1 + 2^{x}\right) = \max(x, 0) + \log_2\!\left(1 + 2^{-\lvert x \rvert}\right)
$$

右辺の形では、$2^{-\lvert x \rvert}$ が常に 1 以下なので、$x$ が大きくても小さくても溢れません。C# の実装は、$2^{-\lvert x \rvert}$ が 0.01 より小さいときに $\ln(1 + y)$ を級数で計算し、$1 + y$ という和を作らないようにしています。

### 逆写像

$$
\log_2 d = \log_2\!\left(2^{F} - 1\right) - \log_2 M
$$

- $F > 24$ のとき、GPU の実装は $\log_2(2^{F} - 1)$ を $F$ とします。単精度では $2^{F} - 1$ と $2^{F}$ を区別できないためです。C# の実装は $F + \log_2(1 - 2^{-F})$ とします。
- $F$ が小さいとき($F \ln 2 < 0.001$)、C# の実装は $2^{F} - 1$ を級数で計算します。
- 結果も $\log_2 d$ のまま返し、後の段が仮数と指数のまま扱えるようにしています。

### 倍率

倍率も $\log_2$ のまま計算します。

$$
\log_2 s_t = \log_2 F - \log_2 d, \qquad \log_2 s_r = \log_2 M - \log_2(\ln 2) - \log_2\!\left(1 + 2^{x}\right)
$$

### 有限の値へ収めるための制限

| 制限 | 値 | 場所 |
| --- | --- | --- |
| $2^{y}$ を作るときの指数 $y$ | $-126$ から $126$ へ収める | `RadialExp2Finite` |
| 倍率を実数へ直すときの $\log_2$ | $-100$ から $100$ へ収める | `RadialDifferentialScale` |
| 距離が 0 のときの $\log_2 d$ | $-126$ とする | `RadialUnmapLog2Distance`、`RadialSampleRelativeExponent` |

これらは、途中の計算を有限の値に保つための防波堤です。写像の定義を変えるものではありません。

## 写像しない場合

次の場合、Omni は写像を使わず、相対位置をそのまま描画に使います($\mathbf{p}' = \mathbf{p}$)。

- 対数描画を無効にしているカメラ
- `RadialCamera` が付いていないカメラ
- 正投影のカメラ

シェーダーには、写像するかどうかを表す値が配られます。`OMNI_RADIAL_MODE_SMOOTHLOG`(0)が写像する、`OMNI_RADIAL_MODE_IDENTITY`(−1)が写像しない、です([公開の define](../APIReference/ShaderKeywords/defines.md))。

## 数値の例

$M = 1$ のときの値です。上の定義の式を倍精度で計算しました。

| 論理の距離 $d$ | 目安 | 描画の距離 $F(d)$ | $s_t = F/d$ | $s_r = F'(d)$ |
| --- | --- | ---: | ---: | ---: |
| $10^{-3}$ m | 1 mm | 0.0014 | 1.44 | 1.44 |
| $1$ m | | 1.0000 | 1.00 | 0.721 |
| $10^{3}$ m | 1 km | 9.9672 | $9.97\times10^{-3}$ | $1.44\times10^{-3}$ |
| $6.371\times10^{6}$ m | 地球の半径 | 22.603 | $3.55\times10^{-6}$ | $2.26\times10^{-7}$ |
| $3.844\times10^{8}$ m | 地球から月まで | 28.518 | $7.42\times10^{-8}$ | $3.75\times10^{-9}$ |
| $1.496\times10^{11}$ m | 1 天文単位 | 37.122 | $2.48\times10^{-10}$ | $9.64\times10^{-12}$ |
| $9.461\times10^{15}$ m | 1 光年 | 53.071 | $5.61\times10^{-15}$ | $1.53\times10^{-16}$ |
| $4.4\times10^{26}$ m | 観測可能な宇宙の半径 | 88.508 | $2.01\times10^{-25}$ | $3.28\times10^{-27}$ |
| $2^{95}$ m | Logical 座標の上限 | 95.000 | $2.40\times10^{-27}$ | $3.64\times10^{-29}$ |

Logical 座標で表せる最大の距離($2^{95}$ m、約 $3.96\times10^{28}$ m)でも、$M = 1$ なら描画の距離は 95 です。$M$ を $2^{k}$ 倍にすると、遠くの描画の距離はおよそ $k$ だけ増えます。

## 操作して確かめる

$d$ を動かして、描画の距離と、横と奥行きの縮み方がどう変わるかを確かめられます。図は $M = 1$ の場合です。

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-mapping-explorer/index.html" title="放射対数写像を確かめる" loading="lazy" height="760"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/radial-mapping-explorer/index.html)。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 写像の式、入力が中心からの相対ベクトルであること | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | 冒頭の注記、`RadialMapLog2ScaledDistance`、`RadialLog2OnePlusPowerOfTwo` |
| 仮数と指数の入力、向きを保つこと、倍率 | 同上 | `RadialSampleRelativeExponent`、`RadialMapRelativeExponent` |
| 逆写像 | 同上 | `RadialUnmapLog2Distance`、`RadialUnmapRelativeExponent` |
| 接線と法線の変換 | 同上 | `RadialApplyJacobianForward`、`RadialApplyJacobianInverseTranspose` |
| 有限の値へ収めるための制限 | 同上 | `RadialExp2Finite`、`RadialDifferentialScale` |
| 写像する・しないの値 | 同上 | `OMNI_RADIAL_MODE_SMOOTHLOG`、`OMNI_RADIAL_MODE_IDENTITY` |
| C# の写像と逆写像、級数での計算、原点の倍率 | `Assets/Omni/Core/Runtime/RadialSettings.cs` | `TryMap`、`TryUnmap`、`TryMapDistance`、`TryUnmapDistance`、`TryGetLog2Scale` |
| $M$ の定義と、$\log_2 M$ の求め方 | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `nearClip`、`EffectiveLog2ViewScale`、`SetViewScale` |
| 中心と目の位置が別になる場合 | `Assets/Omni/Core/Runtime/Rendering/Radial/ViewSnapshot.cs` | `WarpCenter`、`IsEyeAtWarpCenter` |
| Logical 座標の上限 | `Assets/Omni/Core/Runtime/Logical/Precision.cs` | `IntegerBits`(95) |

## 関連

- [View Scale と Near・Far](view-scale-and-clipping.md): $M$ の決まり方と、クリップの面の扱い
- [座標空間](coordinate-spaces.md): 論理空間と描画空間、仮数と指数の表現
- [深度バッファと深度の精度](depth.md): 写像後の距離から深度を作る方法
- [写像の関数(RadialWarp.hlsl)](../APIReference/HLSL/radial-warp.md): HLSL の関数の一覧
- [RadialSettings](../APIReference/CSharp/Runtime/components/radial-settings.md): C# から同じ写像を計算する
- [RadialCamera](../APIReference/CSharp/Runtime/components/radial-camera.md): 論理 Near と論理 Far の設定
