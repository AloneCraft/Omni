---
id: "api.type.Omni.Units.Duration"
generated: true
description: "秒を小数部 64 bit の固定小数点で持つ時間の型です。"
---
# Duration

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.Duration.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/Duration.cs` |
| 継承・実装 | `IEquatable<Duration>, IComparable<Duration>` |

```csharp
public readonly struct Duration : IEquatable<Duration>, IComparable<Duration>
```

時間を秒で持つ、符号付きの固定小数点の型です。小数部は 64 bit で、分解能は 2⁻⁶⁴ 秒（約 5.4×10⁻²⁰ 秒）です。生の値は [Scalar](../logical/scalar.md) と同じ 192 bit なので、範囲はおよそ ±2¹²⁷ 秒です。

加算・減算・整数倍は丸めずに正確です。`double` を足し続けたときのような誤差がたまりません。範囲を超える演算は `false` を返し、`out` の値は `Zero` になります。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=duration" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=duration)

## 定数

### FractionalBits

```csharp
public const int FractionalBits = 64
```

小数部のビット数です。値は 64 です。

## 静的フィールド

### Zero

```csharp
public static readonly Duration Zero = new Duration(IntRaw.Zero)
```

0 秒です。

### OneSecond

```csharp
public static readonly Duration OneSecond = CreateOne()
```

1 秒です。

## プロパティ

### IsNegative

```csharp
public bool IsNegative { get; }
```

値が負のときに `true` です。

### IsZero

```csharp
public bool IsZero { get; }
```

値が 0 のときに `true` です。

## 静的メソッド

### TryFromSeconds

```csharp
public static bool TryFromSeconds(string text, out Duration result)
```

秒の 10 進の文字列（指数の表記も可）から作ります。文字列の形式は `Scalar.TryParse` と同じで、分解能へ最近接偶数で丸めます。不正な文字列や範囲外の値では `false` を返します。

```csharp
public static bool TryFromSeconds(double value, out Duration result)
```

秒の `double` から作り、分解能へ最近接偶数で丸めます。NaN、無限大、範囲外の値では `false` を返します。

### TryAdd

```csharp
public static bool TryAdd(in Duration left, in Duration right, out Duration result)
```

`left + right` を求めます。丸めはありません。範囲を超えると `false` を返します。

### TrySubtract

```csharp
public static bool TrySubtract(in Duration left, in Duration right, out Duration result)
```

`left − right` を求めます。丸めはありません。範囲を超えると `false` を返します。

### TryScale

```csharp
public static bool TryScale(in Duration value, in TimeScale scale, out Duration result)
```

時間に [TimeScale](./time-scale.md) の倍率を掛けます。分解能へ最近接偶数で丸め、範囲を超えると `false` を返します。

### TryDivideToFloor

```csharp
public static bool TryDivideToFloor(in Duration numerator, in Duration denominator, out long quotient)
```

`numerator ÷ denominator` の商を切り捨てて `long` で返します（例: 経過時間が周期の何回分か）。どちらかが負、`denominator` が 0、または商が `long` の範囲（2⁶³ 未満）を超えるときは `false` を返し、`quotient` は 0 になります。

### TryMultiply

```csharp
public static bool TryMultiply(in Duration value, long multiplier, out Duration result)
```

時間を整数倍します。丸めはありません。範囲を超えると `false` を返します。

## メソッド

### TryToSeconds

```csharp
public bool TryToSeconds(out double result)
```

秒の `double` に変換します。`double` へは最近接偶数で丸めます。

### TryToSecondsFloat

```csharp
public bool TryToSecondsFloat(out float result)
```

秒の `float` に変換します。`float` へは最近接偶数で丸めます。

### CompareTo

```csharp
public int CompareTo(Duration other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(Duration other)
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

秒の値を 10 進の全桁で返します。カルチャに依存せず、末尾の 0 は出しません。

## 演算子

### operator ==

```csharp
public static bool operator ==(Duration left, Duration right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Duration left, Duration right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(Duration left, Duration right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(Duration left, Duration right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(Duration left, Duration right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(Duration left, Duration right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
