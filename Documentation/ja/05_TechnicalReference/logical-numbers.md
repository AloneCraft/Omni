---
id: technical.logical-numbers
status: draft
description: "位置と長さの Scalar(Q95.96、192 bit)と回転の RotationScalar(Q1.126、128 bit)の範囲と刻み、溢れを黙って丸めない方針(Try で始まる API)、float32・float64 との比較。"
---
# 論理数値の表現と精度

Omni の Logical 座標は、浮動小数点数ではなく固定小数点数で持ちます。このページは、位置・長さの `Scalar` と、回転の成分の `RotationScalar` の形、範囲、刻み、演算の丸めの規則を定義します。

## 要点

- `Scalar` は Q95.96 の固定小数点数です(192 bit、符号付きの 2 の補数)。範囲は約 $\pm 3.96\times10^{28}$ m、刻みはどこでも $2^{-96} \approx 1.26\times10^{-29}$ m です。
- `RotationScalar` は Q1.126 の固定小数点数です(128 bit)。クォータニオンの成分に使い、範囲は $[-2,\,2 - 2^{-126}]$、刻みは $2^{-126}$ です。
- 溢れる可能性のある演算は、すべて `Try` で始まる API です。範囲を超えると失敗を返し、黙って折り返したり上限へ丸めたりしません。

## 記号

| 記号 | 意味 |
| --- | --- |
| $x$ | `Scalar` の値(m) |
| $X$ | `Scalar` の生の整数(`Raw`。192 bit の符号付き整数) |
| $q$ | `RotationScalar` の値 |
| $Q$ | `RotationScalar` の生の整数(128 bit) |
| $\operatorname{rne}(\cdot)$ | 最近接偶数への丸め(ちょうど中間なら偶数の側) |

## 定義

### Scalar(Q95.96)

$$
x = \frac{X}{2^{96}}, \qquad -2^{191} \le X \le 2^{191} - 1
$$

$$
-2^{95} \le x \le 2^{95} - 2^{-96}, \qquad \Delta x = 2^{-96}
$$

| 項目 | 値 | 公開の定数 |
| --- | ---: | --- |
| 全体の bit 数 | 192(64 bit × 3) | `Precision.TotalBits`、`Precision.LimbCount` |
| 小数部の bit 数 | 96 | `Precision.FractionalBits`、`Scalar.FractionalBits` |
| 整数部の bit 数(符号を除く) | 95 | `Precision.IntegerBits` |
| 最大値 | $2^{95} - 2^{-96} \approx 3.96\times10^{28}$ m | `Scalar.MaxValue` |
| 最小値 | $-2^{95}$ m | `Scalar.MinValue` |
| 刻み(最小の正の値) | $2^{-96} \approx 1.26\times10^{-29}$ m | `Precision.CurrentResolution` |

形は Q95.96 に固定されています。実行時や設定で変わることはありません。

![192 bit の Scalar は、符号 1 bit、整数部 95 bit、小数部 96 bit。64 bit ごとに 3 つに分かれる。128 bit の RotationScalar は、符号 1 bit、整数部 1 bit、小数部 126 bit。](../../Shared/Diagrams/fixed-point-layout.svg)

### RotationScalar(Q1.126)

$$
q = \frac{Q}{2^{126}}, \qquad -2 \le q \le 2 - 2^{-126}, \qquad \Delta q = 2^{-126} \approx 1.18\times10^{-38}
$$

クォータニオンの成分は常に $[-1, 1]$ に入るので、整数部は 1 bit で足ります(`Precision.RotationFractionalBits` = 126)。位置との積は、回転の値を 192 bit へ広げて計算します。

## 演算の規則

### 失敗を返す

範囲を超える結果は、失敗(`false`)を返し、結果を 0 にします。

| 演算 | 公開 API | 丸め | 失敗する条件 |
| --- | --- | --- | --- |
| 加算・減算・符号の反転 | `Scalar.TryAdd`、`Scalar.TrySubtract`、`Scalar.TryNegate` | 丸めなし(厳密) | 結果が範囲の外、`MinValue` の反転 |
| 乗算 | `Scalar.TryMultiply` | 厳密な積を作ってから 1 回だけ $\operatorname{rne}$ | 結果が範囲の外 |
| 除算・逆数 | `Scalar.TryDivide`、`Scalar.TryReciprocal` | 商を 1 回だけ $\operatorname{rne}$。刻みの半分未満は 0 | 0 で割る、結果が範囲の外 |
| 2 の累乗を掛ける | `Scalar.TryScaleByPowerOfTwo` | 生の整数のシフト。端数が出たら $\operatorname{rne}$ | 結果が範囲の外 |
| 平方根 | `Scalar.TrySqrt` | 固定長の整数の計算 | 0 または負の値(0 も失敗にする) |
| 逆平方根 | `Scalar.TryReciprocalSqrt` | 反復(Newton 法)で収束させる。誤差は $4\max(1, 1/\sqrt{x}) + 0.5\sqrt{x}$ 刻み以内 | 0、負の値、ちょうど 1 刻みの値 |
| 線形補間 | `Scalar.TryLerp` | $a + (b - a)\,t$ の順 | $t \notin [0, 1]$、$b - a$ が範囲の外 |
| `float`・`double` から | `Scalar.TryFromFloat`、`Scalar.TryFromDouble` | $\operatorname{rne}$ | 有限でない、範囲の外 |
| `float` へ | `Scalar.TryToFloat` | $\operatorname{rne}$ | `float` の範囲の外 |
| `double` へ | `Scalar.TryToDouble` | $\operatorname{rne}$ | (範囲の中の値は常に成功) |

`Scalar.TryLerp` が $a\,(1-t) + b\,t$ ではなく $a + (b-a)\,t$ の順で計算するのは、巨大な端点どうしの差(たとえば $10^{11}$ m の端点で差が 1 m)の精度を残すためです。$t$ が 0 か 1 のときは端点をそのまま返します。

### 回転の精度

正規化と補間は係数を `Scalar`($2^{-96}$ 刻み)で持つので、それを経た単位クォータニオンの成分の誤差は、実装の注記にある上限で約 $4.75\times2^{-96}$(約 $6\times10^{-29}$)以内です。その回転が位置に与える誤差は、距離 × $10^{-28}$ の桁以下です。

## 浮動小数点数との比較

浮動小数点数の刻みは値の大きさに比例し、固定小数点数の刻みは一定です。原点からの距離 $x$ での、隣の値との差は次のとおりです(正規化数の範囲)。

$$
\Delta_{32}(x) = 2^{\lfloor \log_2 x \rfloor - 23}, \qquad \Delta_{64}(x) = 2^{\lfloor \log_2 x \rfloor - 52}, \qquad \Delta_{\text{Scalar}} = 2^{-96}
$$

### 数値の例

上の式で計算した値です。

| 原点からの距離 | 目安 | float32 | float64 | Scalar |
| --- | --- | --- | ---: | --- |
| 1 m | | $1.19\times10^{-7}$ m | $2.22\times10^{-16}$ m | $1.26\times10^{-29}$ m |
| $10^{4}$ m | 安全域の標準 | $9.77\times10^{-4}$ m | $1.82\times10^{-12}$ m | 同上 |
| $6.371\times10^{6}$ m | 地球の半径 | 0.5 m | $9.31\times10^{-10}$ m | 同上 |
| $3.844\times10^{8}$ m | 地球から月まで | 32 m | $5.96\times10^{-8}$ m | 同上 |
| $1.496\times10^{11}$ m | 1 天文単位 | 16 384 m | $3.05\times10^{-5}$ m | 同上 |
| $9.461\times10^{15}$ m | 1 光年 | $1.07\times10^{9}$ m | 2 m | 同上 |
| $4.4\times10^{26}$ m | 観測可能な宇宙の半径 | $3.69\times10^{19}$ m | $6.87\times10^{10}$ m | 同上 |
| $2^{95}$ m | Scalar の上限 | $4.72\times10^{21}$ m | $8.80\times10^{12}$ m | 同上 |

float32 の刻みが 1 mm を超えるのは $2^{14} = 16\,384$ m からです。Omni の標準の安全域($10^{4}$ m)は、この手前に置いてあります([座標空間](coordinate-spaces.md#安全域))。

GPU へは、絶対座標ではなく Camera からの差を、共通の指数と float32 の仮数で渡します。そのため GPU の刻みは、原点からの距離ではなく、Camera からの距離 $r$ に比例します($\approx r\cdot2^{-23}$)。

### 操作して確かめる

原点からの距離と Camera からの距離を動かして、表し方ごとの刻みを比べられます。

<iframe class="omni-interactive" src="../../Shared/Interactive/float-precision/index.html" title="距離ごとの、位置の刻みを比べる" loading="lazy" height="900"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/float-precision/index.html)。

## 実装の形

- `Scalar` の生の値は 64 bit × 3 の 2 の補数です。乗算は 384 bit の中間値(`Precision.WideBits`)で厳密な積を作ってから丸めます。
- 保存した値は、位置・長さを 64 bit × 3、回転を 64 bit × 2 で書きます。以前の版の位置・長さの保存値(64 bit × 2、Q95.32)は、同じ数値として読みます。
- 呼び出し側が守るべき条件(たとえば `Scalar.TryScaleByPowerOfTwo` に `int.MinValue` を渡さない)は、`UNITY_ASSERTIONS` が定義された Editor と Development Build でだけ検査し、ログで知らせます。検査は戻り値を変えません。リリースのビルドでは検査ごと取り除かれます。

## 限界

- 範囲は $\pm 2^{95}$ m です。観測可能な宇宙の半径(約 $4.4\times10^{26}$ m)は収まります。
- 刻みより細かい値は表せません。$2^{-96}$ m の半分以下の結果は 0 になります。
- Logical の演算は CPU で行います。GPU は Camera からの差だけを `float` で扱います([座標空間](coordinate-spaces.md))。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 固定の形と定数 | `Assets/Omni/Core/Runtime/Logical/Precision.cs` | `TotalBits`(192)、`FractionalBits`(96)、`IntegerBits`(95)、`RotationFractionalBits`(126)、`LimbCount`(3)、`WideBits`(384)、`CurrentResolution` |
| 位置の値の定義と演算の規則 | `Assets/Omni/Core/Runtime/Logical/Scalar.cs` | 型の注記、`MaxValue`、`MinValue`、`TryAdd`、`TryMultiply`、`TryDivide`、`TryScaleByPowerOfTwo`、`TryLerp`、`TryFromFloat`、`TryToFloat`、`TryToDouble` |
| 回転の値の定義と精度 | `Assets/Omni/Core/Runtime/Logical/RotationScalar.cs` | 型の注記 |
| 保存値の形、検査の方針 | `DevelopmentDocs/OmniUniversalInvariants.md` | 「座標と有限値への変換」 |
| 192 bit 化の残りの作業(速さの計測) | `DevelopmentDocs/Plans/0.1.0/Logical192.md` | 「残っている手順」 |

## 関連

- [座標空間](coordinate-spaces.md): 差を取って GPU へ渡す流れ
- [放射対数写像の定義](radial-mapping.md): $2^{95}$ m までの写像の値
- [Scalar](../APIReference/CSharp/Runtime/logical/scalar.md)、[RotationScalar](../APIReference/CSharp/Runtime/logical/rotation-scalar.md)、[Precision](../APIReference/CSharp/Runtime/logical/precision.md): API リファレンス
- [Logical Transform](../02_UserGuide/logical-transform.md): 位置を入力する部品
