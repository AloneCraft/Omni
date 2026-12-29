---
id: "api.type.Omni.Units.AngularVelocity"
generated: true
description: "角速度を固定小数点で持つ型です。入出力は rad/s、中身は turn/s です。"
---
# AngularVelocity

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.AngularVelocity.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/AngularVelocity.cs` |
| 継承・実装 | `IEquatable<AngularVelocity>, IComparable<AngularVelocity>` |

```csharp
public readonly struct AngularVelocity : IEquatable<AngularVelocity>, IComparable<AngularVelocity>
```

角速度を固定小数点で持つ型です。入出力は rad/s（ラジアン毎秒）です。中身は turn/s（回転毎秒）で持ち、小数部は 96 bit です。生の値は [Scalar](../logical/scalar.md) と同じ 192 bit なので、範囲はおよそ ±2⁹⁵ turn/s です。中身を turn で持つので、[Duration](./duration.md) を掛けて [Angle](./angle.md) を求めるときに、2π の丸めが角度に入りません。

rad/s から作るときは、2π（分解能 2⁻⁹⁶ に丸めた値）で割り、最近接偶数で丸めます。範囲を超える演算は `false` を返し、`out` の値は `Zero` になります。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=angular-velocity" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=angular-velocity)

## 定数

### FractionalBits

```csharp
public const int FractionalBits = 96
```

中身（turn/s）の小数部のビット数です。値は 96 です。

## 静的フィールド

### Zero

```csharp
public static readonly AngularVelocity Zero = new AngularVelocity(IntRaw.Zero)
```

0 rad/s です。

## プロパティ

### IsNegative

```csharp
public bool IsNegative { get; }
```

値が負（逆向きの回転）のときに `true` です。

### IsZero

```csharp
public bool IsZero { get; }
```

値が 0 のときに `true` です。

## 静的メソッド

### TryFromRadiansPerSecond

```csharp
public static bool TryFromRadiansPerSecond(string text, out AngularVelocity result)
```

rad/s の 10 進の文字列（指数の表記も可）から作ります。文字列の形式は `Scalar.TryParse` と同じです。不正な文字列や範囲外の値では `false` を返します。

```csharp
public static bool TryFromRadiansPerSecond(double value, out AngularVelocity result)
```

rad/s の `double` から作ります。NaN、無限大、範囲外の値では `false` を返します。

### TryFromKepler

```csharp
public static bool TryFromKepler(in Scalar gravitationalParameter, in Scalar radiusMeters, out AngularVelocity result)
```

重力パラメータ μ（m³/s²）と軌道半径 r（m）から、円軌道の角速度 √(μ ÷ r³) を求めます。計算はすべて固定小数点で行います。μ または r が 0 以下のとき、または途中の値が範囲を超えるときは `false` を返します。μ は [GravitationalParameter.TryToLogicalScalar](./gravitational-parameter.md) で `Scalar` にできます。

### TryApplyOrbitClassQ16

```csharp
public static bool TryApplyOrbitClassQ16(in AngularVelocity value, ushort orbitClassQ16, out AngularVelocity result)
```

角速度に 0.9 + 0.1 × (`orbitClassQ16` ÷ 65536) を掛けます。係数は 0.9 以上 1.0 未満です。結果が範囲を超えると `false` を返します。

### TryLerpQ16

```csharp
public static bool TryLerpQ16(in AngularVelocity from, in AngularVelocity to, ushort ratioQ16, out AngularVelocity result)
```

`from + (to − from) × ratioQ16 ÷ 65536` を求めます。比率は 0 以上 1 未満です。結果が範囲を超えると `false` を返します。

### TryLerpQ32

```csharp
public static bool TryLerpQ32(in AngularVelocity from, in AngularVelocity to, uint ratioQ32, out AngularVelocity result)
```

`from + (to − from) × ratioQ32 ÷ 2³²` を求めます。比率は 0 以上 1 未満です。結果が範囲を超えると `false` を返します。

### TryCalculateHalfCellWindow

```csharp
public static bool TryCalculateHalfCellWindow(int angularCellCount, in AngularVelocity maximumVelocity, out Duration result)
```

円を `angularCellCount` 個のセルに分けたとき、`maximumVelocity` で半セル（1 ÷ (2 × `angularCellCount`) 回転）を回る時間を [Duration](./duration.md) で返します。`angularCellCount` が 2 未満、`maximumVelocity` が 0 以下、または結果が 0 に丸められるときは `false` を返します。

### TryScale

```csharp
public static bool TryScale(in AngularVelocity value, in TimeScale scale, out AngularVelocity result)
```

角速度に [TimeScale](./time-scale.md) を掛けます。最近接偶数で丸め、範囲を超えると `false` を返します。

### TryMultiply

```csharp
public static bool TryMultiply(in AngularVelocity velocity, in Duration duration, out Angle result)
```

角速度 × 時間（[Duration](./duration.md)）で回った角度を [Angle](./angle.md) で返します。角度は 1 回転で折り返します。負の結果も 0 から 1 回転の範囲に折り返します。途中の値が範囲を超えるときだけ `false` を返します。

## メソッド

### TryToRadiansPerSecond

```csharp
public bool TryToRadiansPerSecond(out double result)
```

rad/s の `double` に変換します。`double` へは最近接偶数で丸めます。

### CompareTo

```csharp
public int CompareTo(AngularVelocity other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(AngularVelocity other)
```

値が等しいかを返します。

```csharp
public override bool Equals(object obj)
```

値が等しいかを返します。

### GetHashCode

```csharp
public override int GetHashCode()
```

ハッシュ値を返します。

### ToString

```csharp
public override string ToString()
```

rad/s の値を 10 進で返します。rad/s への変換が範囲を超えるときは `"0"` を返します。

## 演算子

### operator ==

```csharp
public static bool operator ==(AngularVelocity left, AngularVelocity right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(AngularVelocity left, AngularVelocity right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(AngularVelocity left, AngularVelocity right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(AngularVelocity left, AngularVelocity right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(AngularVelocity left, AngularVelocity right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(AngularVelocity left, AngularVelocity right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
