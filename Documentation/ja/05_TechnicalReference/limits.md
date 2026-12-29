---
id: technical.limits
status: draft
description: "Omni が扱える値の範囲(Logical の固定小数点、GPU の float の指数)、投影の Near・Far の上限、大きな三角形・巨大な球・遠い VFX と光などの幾何の限界を、実装の定数を根拠に一覧にする。"
---
# 数値と幾何の限界

このページは、Omni が扱える値の範囲と、崩れ始める条件を、実装の定数と確かめた観測を根拠に一覧にします。止まる条件は [Fail Closed の方針](fail-closed.md) にあります。このページの多くは、止まらずに見た目が崩れる限界です。

## 要点

- 位置の正本(Logical、写像前)は、約 $\pm 3.96\times10^{28}$ m までを $1.26\times10^{-29}$ m の刻みで表します。溢れる計算は黙って丸めず、`Try` で始まる API が失敗を返します。
- GPU は単精度の `float` で計算するので、2 の指数を $\pm 126$ の範囲へ収めて有限の値を保ちます。巨大な絶対座標は `float` にせず、カメラからの差だけを渡します。
- 幾何の主な限界は、写像が大きく曲がる範囲(論理の距離で約 $1/M$ より先)にまたがる大きな三角形と、木星・土星級の巨大な球の形です。

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=limits" title="どこに限界があるか" loading="lazy" height="360"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/api-map/index.html?area=limits)。

## 記号

| 記号 | 意味 | 単位 |
| --- | --- | --- |
| $M$ | View Scale | Unity の距離の単位 ÷ m |
| $d$ | 写像の中心からの距離(論理空間、写像前) | m |
| $F$ | 写像後の距離(描画空間) | Unity の距離の単位 |
| $n_{hw},\ f_{hw}$ | 描画の間のハードウェアの Near と Far(描画空間) | Unity の距離の単位 |
| ulp | その大きさの `float` で表せる最小の刻み | m |

## 定義

### 数値の範囲

| 項目 | 値 | 根拠 |
| --- | --- | --- |
| Logical の位置・長さ(`Scalar`) | Q95.96 の固定小数点、192 bit。範囲は約 $\pm 2^{95} \approx \pm 3.96\times10^{28}$ m | `Precision.IntegerBits`(95)、`Precision.FractionalBits`(96) |
| Logical の位置の刻み | $2^{-96} \approx 1.26\times10^{-29}$ m | 同上 |
| Logical の回転の成分(`RotationScalar`) | Q1.126、128 bit | `Precision.RotationFractionalBits`(126) |
| 溢れの扱い | 黙って回り込む・黙って丸めることはしない。溢れ得る計算は `Scalar.TryAdd`、`Scalar.TryMultiply` などが `false` を返す | `Scalar` の注記 |
| Unity の Transform を正本どおりに置く範囲(安全域) | 原点から 10,000 m。外では Unity の Transform は表示用の写し(Proxy)になる | `PhysicalSafety.DefaultLimit` |
| 安全域の端での `float` の刻み | 10⁴ m で約 1 mm、10⁵ m で約 7.8 mm、10⁶ m で約 6.3 cm | 同上の注記 |

精度の詳しい比較は [論理数値の表現と精度](logical-numbers.md) にあります。

### GPU の float による限界

| 項目 | 値 | 場所 |
| --- | --- | --- |
| $2^{y}$ を作るときの指数 $y$ | $-126$ から $126$ へ収める | `RadialExp2Finite` |
| 倍率を実数へ直すときの $\log_2$ | $-100$ から $100$ へ収める | `RadialDifferentialScale` |
| 距離が 0 のときの $\log_2 d$ | $-126$ とする | `RadialUnmapLog2Distance`、`RadialSampleRelativeExponent` |
| 逆写像で $2^{F}-1$ と $2^{F}$ を区別できなくなる境 | $F > 24$ では $\log_2(2^{F}-1)$ を $F$ とする | `RadialUnmapLog2Distance` |

これらは途中の計算を有限に保つための制限で、写像の定義を変えません([放射対数写像の定義](radial-mapping.md))。Logical の上限($2^{95}$ m)でも、$M = 1$ なら写像後の距離は 95 で、`float` で十分に表せます。

### 投影の上限

| 項目 | 値 | 理由 | 場所 |
| --- | --- | --- | --- |
| カリングと投影の $f_{hw} / n_{hw}$ | $2^{20}$(1,048,576)以下。超えたら Near を保って Far を縮める | 比が大きいと投影行列の成分が −1 に丸まり、錐台が壊れる | `RadialProjectionContract.MaxSafeCullingFarNearRatio` |
| 遠い Point／Spot を照らすためだけの比 | $2^{22}$(4,194,304)以下 | 光の要る Far にだけ緩める | `RadialProjectionContract.MaxSafeLightFarNearRatio` |
| Far を広げる絶対の上限 | 10⁶ m | 深度の精度が壊れない範囲に留める | `RadialGlobalRenderSystem` の `MaxFarClipPlane` |

物は写像で Far の内側へ描くので、Far を縮めても見え方は変わりません。Far が足りなくなるのは、物理の範囲を持つ光(下の「光」)です。

### 大きな三角形

頂点ごとに写像する方式では、三角形の辺は写像後もまっすぐです。1 つの三角形が、写像が大きく曲がる範囲(論理の距離で約 $1/M$ より先)にまたがると、面の途中が本来の写像からずれます([頂点変換と大きな三角形](vertex-transform.md))。

| 条件 | 起きること | 観測・根拠 |
| --- | --- | --- |
| Unity 標準の Plane を 50 倍にした床(三角形 1 つが約 50 m) | 被覆と深度が崩れ、近くの物を覆う。何も映らないこともある | 検証 Scene `D04_HugeFloorLimit`。床を 200×200 に分けると標準と同じ絵になった |
| 奥行き対数補間で、長さ 500 km の区間を 1 つの三角形の列で描き、カメラが区間の途中の真横にいる | 区間が 200 km 以上で奥行きが崩れ、手前の物の上に描かれる(50 km 以下では正しい) | EarthToMoon の観測(2026-11-13)。画素の中で補間する位置の `float` の桁が足りない |

交点方式(面と視線の交点から奥行きを作る)を使える環境(Direct3D 12 など、DXC と barycentrics が使える環境)では、長い三角形の奥行きを正しく作れます。2026-11-13 の Edit Mode での確認(検証 Scene `D06_FacePlanePrecisionLimit`、Direct3D 12 の Scene BRG)では、次の限界がありました。

| 形 | 結果 |
| --- | --- |
| 小さな Mesh を Logical の倍率で伸ばした柱。長さ 10²¹ m まで | 正しく描ける |
| 同じ柱で、長さ 10²⁴ m 以上 | 細い線になる、または描かれない |
| 頂点を Mesh の原点から 10⁸ m 以上ずらした Mesh | `float` の刻みで太さが潰れる。遠い位置は Mesh に焼き込まず、Logical の位置で置く |
| 長さ 10⁹ m 以上の柱を傾けたもの | 近づくと被覆が壊れ、画面の広い範囲を覆う。遠い頂点を結ぶ辺の位置が「長さ × 約 6×10⁻⁸」ずれる。分割する |

視点の近くの被覆の欠けは、[OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md) を付けると CPU が補います。既定では、辺が 10⁵ m(`LongEdge`)を超える三角形を対象に、視点を中心とした一辺 2 × 10⁵ m(`Reach` の 2 倍)の箱に入る部分を、最大 65,536 個(`MaxTriangles`)の三角形まで切り出します。

### 巨大な球

木星・土星級の巨大な球に近づくと、球が箱のように角ばって見えます。写像の奥行き方向と横方向の倍率の比が距離で大きく変わるためで、頂点ごとに写像する方式では避けられません。形を保つ別の方式は、独立した球どうしの間隔がずれるので採っていません。確立した回避策はありません。

### 遠い VFX と光

| 対象 | 限界 | 場所 |
| --- | --- | --- |
| 原点から遠い VFX(安全域の外) | 同時に扱えるのは 32 個まで。33 個目以降は対応しない。VFX の GameObject 自身に Logical Transform が要る(親だけでは不可)。World 空間の重力など Unity の座標を使う計算、カメラの位置を向く向きは合わない | `RadialVfxAnchorTable` の `Capacity`(32) |
| 遠い Point／Spot Light で、Far の上限より遠く、カメラが光の範囲の中にある | 描く間だけ平行光として見せる。カメラから $r$ の所で、向きの誤差は約 $r/d$、強さの誤差は約 $2r/d$($d$ は光までの距離) | `RadialLightPresentation` |
| 遠い Point／Spot Light で、カメラが光の範囲の外にあり、遠くの物だけを照らす | 照らさない(検査で知らせる) | 同上 |

### シェーダーの variant

| 項目 | 上限 | 場所 |
| --- | ---: | --- |
| 1 つのシェーダーの Pass・stage ごとの variant | 65,536 | `OmniShaderVariantBudget.PerStageLimit` |
| ビルド全体の variant の合計 | 500,000 | `OmniShaderVariantBudget.TotalLimit` |

対数を使う Player Build で超えると止まります。URP は、ビルド対象のすべての品質レベルの URP 資産の和で variant を残します。

### Editor の操作

| 項目 | 値 | 場所 |
| --- | --- | --- |
| Omni の選択の輪郭を、元の Mesh から直接描く頂点の数 | 20,000 まで(超えると簡略した Mesh で描く) | `OmniSelectionOutline` の `HighDensityVertexLimit` |
| 選択した物の面を通り抜けない飛行で、三角形に当てる頂点の数 | 200,000 まで(超えると外接球で制限する) | `OmniApproachDriver` の `SurfaceHitMaxVertices` |

## 実装の式

数値の範囲を保つ形(仮数と指数、$\log_2$ のままの計算)は [放射対数写像の定義](radial-mapping.md) の「実装の式」にあります。投影の比の制限は次の式です。

$$
\frac{f_{hw}}{n_{hw}} \le 2^{20} \quad\Rightarrow\quad f_{hw} \leftarrow \min\!\left(f_{hw},\ 2^{20}\, n_{hw}\right)
$$

Near と Far に同じ係数を掛けても比は変わらないので、比を縮めるには Far を縮めるしかありません。Near は論理 Near を守るために動かしません。

## 限界

- 上の値の多くは、確かめた環境(Windows、Direct3D 12、Unity 6000.6.8f1)での観測や、実装の定数です。この Unity は、今の対応版(6000.7.1f1)より前の版です。ほかの Graphics API での崩れ始めの値は確かめていません。
- 大きな三角形の観測値は、特定の Scene とカメラの位置での値です。限界はカメラからの距離と三角形の形で変わります。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| GPU の指数と倍率の制限、逆写像の境 | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | `RadialExp2Finite`、`RadialDifferentialScale`、`RadialUnmapLog2Distance`、`RadialSampleRelativeExponent` |
| Logical の範囲と溢れの扱い | `Assets/Omni/Core/Runtime/Logical/Scalar.cs` | クラスの注記、`MaxValue`、`TryAdd` ほか |
| ビット数 | `Assets/Omni/Core/Runtime/Logical/Precision.cs` | `IntegerBits`、`FractionalBits`、`RotationFractionalBits` |
| 安全域 | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit`(10000) |
| Far と Near の比 | `Assets/Omni/Core/Runtime/RadialProjectionContract.cs` | `MaxSafeCullingFarNearRatio`、`MaxSafeLightFarNearRatio` |
| Far の絶対の上限 | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `MaxFarClipPlane` |
| 長い三角形の切り出し | `Assets/Omni/Core/Runtime/Render/OmniNearPatch.cs` | `LongEdge`、`Reach`、`MaxTriangles` |
| 遠い VFX の表 | `Assets/Omni/Core/Runtime/Render/RadialVfxAnchorTable.cs` | `Capacity` |
| 大きな面、とても長い物、巨大な球 | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | 項目 4、5 |
| 奥行き対数補間で長い区間が崩れた観測、遠い光の誤差 | `DevelopmentDocs/CurrentWork.md` | RADIAL-LONG-TRIANGLE-DEPTH-001、LIGHT-FAR-001 |
| variant の上限 | `Assets/Omni/Core/Editor/Build/OmniShaderBuildPolicy.cs` | `PerStageLimit`、`TotalLimit` |

## 関連

- [放射対数写像の定義](radial-mapping.md): 写像と数値を安定に保つ式
- [論理数値の表現と精度](logical-numbers.md): 固定小数点の範囲と分解能
- [頂点変換と大きな三角形](vertex-transform.md): 交点方式・奥行き対数補間・近傍切り出し
- [View Scale と Near・Far](view-scale-and-clipping.md): Near と Far の決め方
- [Fail Closed の方針](fail-closed.md): 止まる条件
