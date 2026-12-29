---
id: "api.page.HLSL.radial-warp"
generated: true
description: "Radial の写像の式を置いた、シェーダーの共通 include(RadialWarp.hlsl)の関数です。"
---
# 写像の関数(RadialWarp.hlsl)

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/page.HLSL.radial-warp.md に書く。 -->

`RadialWarp.hlsl` は、Radial の写像の式を置く唯一の場所です。絶対ワールド座標、カメラ位置、Unity の view 行列は扱いません。入力と出力は、常に **写像の中心からの相対ベクトル** です。

- **写像前**は Logical 空間(論理の距離、単位は m)、**写像後**は描画空間(Unity の描画の距離の単位)です。
- 写像前の相対ベクトルは、**仮数(`float3`)と 2 の指数(`float`)** の組 `mantissa × 2^exponent` で受け取ります。巨大な距離を、そのまま `float` にしないためです。
- 距離は `log2` のまま扱う関数もあります。`log2` の値は、写像前の距離 *d* なら log₂ *d*、View Scale *M* なら `log2ViewScale` です。
- 写像は *F*(*d*) = log₂(1 + *d*·*M*) の 1 種類だけです。各関数の引数 `S`、`reserved` は、呼び出し側の形を保つために残してあるだけで、読みません。`mode` は、写像する(`OMNI_RADIAL_MODE_SMOOTHLOG`、0)か、しない(`OMNI_RADIAL_MODE_IDENTITY`、−1)かだけを表します。

式の定義と、数値を安定に保つ式の形は [放射対数写像の定義](../../05_TechnicalReference/radial-mapping.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../Shared/Interactive/api-map/index.html?area=shader&amp;type=radial-warp" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../Shared/Interactive/api-map/index.html?area=shader&type=radial-warp)

ソース: `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl`

## RadialMapLog2ScaledDistance

```hlsl
float RadialMapLog2ScaledDistance(float log2ScaledDistance)
```

**写像前の距離の log₂ から、写像後の距離へ**写します。入力の `log2ScaledDistance` は log₂(*d*·*M*) で、View Scale を掛けた後の値です。戻り値は写像後の距離 *F* = log₂(1 + 2^`log2ScaledDistance`)で、普通の `float` です(log₂ ではありません)。`S`、`mode`、`reserved` は読みません。値が大きくても溢れない形で計算します。

## RadialUnmapLog2Distance

```hlsl
float RadialUnmapLog2Distance(float mappedDistance, float mode, float log2ViewScale)
```

**写像後の距離から、写像前の距離の log₂ へ**戻します。入力の `mappedDistance` は写像後の距離 *F* で、戻り値は Logical の距離 *d* の log₂ です(*M* を取り除いた後の値で、普通の距離ではなく log₂ のまま返します)。

`mappedDistance` が 0 以下なら −126 を返します。`mode` が −1(写像しない)のときは log₂(`mappedDistance`) です。*F* が 24 より大きいとき、単精度では 2^*F* − 1 と 2^*F* を区別できないので、log₂(2^*F* − 1) を *F* として扱います。

## RadialUnmapDistance

```hlsl
float RadialUnmapDistance(float mappedDistance, float mode, float log2ViewScale)
```

**写像後の距離から、写像前の距離そのもの**へ戻します。入力は写像後の距離 *F*、戻り値は Logical の距離 *d*(m)で、普通の `float` です。`RadialUnmapLog2Distance` の結果の指数を、−126 から 126 へ収めて 2 の累乗にします。そのため、極端に大きい距離や小さい距離は、有限の `float` の範囲に収まります。

## RadialMapRelativeExponent

```hlsl
float3 RadialMapRelativeExponent(float3 relativeMantissa, float relativeExponent, float mode, float log2ViewScale)
```

```hlsl
float3 RadialMapRelativeExponent(float3 relativeMantissa, float relativeExponent, float unusedScale, float mode, float unusedRadius, float log2ViewScale)
```

**写像前の相対ベクトルを、写像後の相対ベクトルへ**写します。入力は、写像の中心から見た Logical 空間(写像前)の相対ベクトルを、仮数 `relativeMantissa` と指数 `relativeExponent` に分けたものです。戻り値は、描画空間(写像後)の相対ベクトルで、普通の `float3` です。向きは変わらず、長さだけが写像後の距離になります。

ベクトルの長さが 0 なら、0 のベクトルを返します。`mode` が −1 なら、写像せずに `relativeMantissa × 2^relativeExponent` を返します。絶対ワールド座標を渡してはいけません。

## RadialUnmapRelativeExponent

```hlsl
void RadialUnmapRelativeExponent(float3 mappedRelative, float mode, float log2ViewScale, out float3 relativeMantissa, out float relativeExponent)
```

**写像後の相対ベクトルを、写像前の相対ベクトルへ**戻し、仮数と指数の形で返します。入力 `mappedRelative` は、描画空間(写像後)の中心からの相対ベクトルです。出力は、Logical 空間(写像前)の相対ベクトルで、`relativeMantissa`(向きを持つ仮数)と `relativeExponent`(2 の指数、距離の log₂ の切り捨て)に分けます。仮数の長さは、0 でなければ 1 以上 2 未満です。

入力の長さが 0 なら、仮数は 0 のベクトル、指数は 0 を返します。巨大な絶対値の `float` を作らないので、Decal のシーンの深度から位置を復元するときに使います。

## RadialUnmapRelative

```hlsl
float3 RadialUnmapRelative(float3 mappedRelative, float mode, float log2ViewScale)
```

**写像後の相対ベクトルを、写像前の相対ベクトルそのもの**へ戻します。入力は描画空間(写像後)の相対ベクトル、戻り値は Logical 空間(写像前)の相対ベクトルで、普通の `float3` です(仮数と指数を掛けた結果)。`RadialUnmapRelativeExponent` の結果の指数を、−126 から 126 へ収めて掛けます。2¹²⁶ を超える大きさや、2⁻¹²⁶ より小さい大きさは、その範囲に丸まります。仮数と指数のまま扱える場合は、`RadialUnmapRelativeExponent` を使ってください。

## RadialSampleRelativeExponent

```hlsl
RadialMapSample RadialSampleRelativeExponent(float3 relativeMantissa, float relativeExponent, float mode, float log2ViewScale)
```

**写像前の相対ベクトルを写像して、局所の倍率も一緒に返します。** 入力は `RadialMapRelativeExponent` と同じく、写像前の相対ベクトルの仮数と指数です。戻り値の `RadialMapSample` には、次が入ります。

- `mappedRelative`: 写像後の相対ベクトル(描画空間)。
- `direction`: 中心から点への単位ベクトル(向きは写像の前後で同じ)。
- `log2Distance`: 写像前の距離 *d* の log₂(Logical 空間)。
- `log2TangentialScale`、`log2RadialScale`: 写像前から写像後への、接線方向と放射方向の倍率の log₂。

ベクトルの長さが 0 なら、`log2Distance` は −126、ほかはすべて 0 です。`mode` が −1 なら、写像後の相対ベクトルは `仮数 × 2^指数` になり、倍率の log₂ は 0(1 倍)です。

## RadialAddExponentVectors

```hlsl
void RadialAddExponentVectors(float3 leftMantissa, float leftExponent, float3 rightMantissa, float rightExponent, out float3 resultMantissa, out float resultExponent)
```

**仮数と指数の形で持つ 2 つのベクトルを足します。** 写像はしません。2 つとも同じ空間(写像前なら写像前どうし)のベクトルを渡します。結果も仮数と指数の形で、指数は大きいほうに揃えます。片方が 0 のベクトルなら、もう片方の指数を使います。

大きい指数へ揃えるときの桁下げは、0 から −126 までに収めるので、桁がとても小さい側の項は 0 に落ちることがあります。

## RadialApplyJacobianForward

```hlsl
float3 RadialApplyJacobianForward(float3 logicalDirection, RadialMapSample sample)
```

**写像前の接線(方向)ベクトルを、写像後のベクトルへ変換します。** 入力 `logicalDirection` は、写像前の Logical 空間の接線ベクトルです。戻り値は写像後(描画空間)のベクトルで、`sample` の接線方向の倍率と放射方向の倍率を、それぞれの成分に掛けたものです。長さは正規化しません。

倍率の log₂ は、−100 から 100 へ収めてから 2 の累乗にします。`sample.direction` が 0 のベクトルなら、入力をそのまま返します。

## RadialApplyJacobianInverseTranspose

```hlsl
float3 RadialApplyJacobianInverseTranspose(float3 logicalNormal, RadialMapSample sample)
```

**写像前の法線を、写像後の法線へ変換します。** 入力 `logicalNormal` は、写像前の Logical 空間の法線です。戻り値は写像後(描画空間)の法線で、長さを 1 に正規化しています。ヤコビ行列の逆転置を掛けるので、接線方向の成分には 1 / 接線の倍率、放射方向の成分には 1 / 放射の倍率を掛けます。

`sample.direction` が 0 のベクトルのとき、または結果の長さが 0 のときは、入力を正規化して返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
