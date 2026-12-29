---
id: "api.type.Omni.Units.TimeScale"
generated: true
description: "時間の倍率を小数部 96 bit の固定小数点で持つ型です。"
---
# TimeScale

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.TimeScale.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/TimeScale.cs` |
| 継承・実装 | `IEquatable<TimeScale>, IComparable<TimeScale>` |

```csharp
public readonly struct TimeScale : IEquatable<TimeScale>, IComparable<TimeScale>
```

時間の倍率（単位なし）を持つ、符号付きの固定小数点の型です。小数部は 96 bit で、分解能は 2⁻⁹⁶ です。生の値は [Scalar](../logical/scalar.md) と同じ 192 bit なので、範囲はおよそ ±2⁹⁵ です。

[Duration.TryScale](./duration.md) と [AngularVelocity.TryScale](./angular-velocity.md) に渡して、時間や角速度に倍率を掛けます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=time-scale" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=time-scale)

## 定数

### FractionalBits

```csharp
public const int FractionalBits = 96
```

小数部のビット数です。値は 96 です。

## 静的フィールド

### Zero

```csharp
public static readonly TimeScale Zero = new TimeScale(IntRaw.Zero)
```

倍率 0 です。

### One

```csharp
public static readonly TimeScale One = CreateOne()
```

倍率 1 です。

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

### TryParse

```csharp
public static bool TryParse(string text, out TimeScale result)
```

10 進の文字列（指数の表記も可）から作ります。文字列の形式は `Scalar.TryParse` と同じで、分解能へ最近接偶数で丸めます。不正な文字列や範囲外の値では `false` を返し、`result` は `Zero` になります。

### TryFromDouble

```csharp
public static bool TryFromDouble(double value, out TimeScale result)
```

`double` から作り、分解能へ最近接偶数で丸めます。NaN、無限大、範囲外の値では `false` を返します。

## メソッド

### TryToDouble

```csharp
public bool TryToDouble(out double result)
```

`double` に変換します。`double` へは最近接偶数で丸めます。

### CompareTo

```csharp
public int CompareTo(TimeScale other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(TimeScale other)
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

10 進の全桁で返します。カルチャに依存せず、末尾の 0 は出しません。

## 演算子

### operator ==

```csharp
public static bool operator ==(TimeScale left, TimeScale right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(TimeScale left, TimeScale right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(TimeScale left, TimeScale right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(TimeScale left, TimeScale right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(TimeScale left, TimeScale right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(TimeScale left, TimeScale right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
