---
id: "api.type.Omni.Units.UnitInterval"
generated: true
description: "0 以上 1 以下の比率を小数部 126 bit の固定小数点で持つ型です。"
---
# UnitInterval

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.UnitInterval.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/UnitInterval.cs` |
| 継承・実装 | `IEquatable<UnitInterval>, IComparable<UnitInterval>` |

```csharp
public readonly struct UnitInterval : IEquatable<UnitInterval>, IComparable<UnitInterval>
```

0 以上 1 以下の比率を持つ固定小数点の型です。小数部は 126 bit で、分解能は 2⁻¹²⁶（約 1.18×10⁻³⁸）です。`TryParse` は 0 から 1 の外の値を受け付けません。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=unit-interval" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=unit-interval)

## 定数

### FractionalBits

```csharp
public const int FractionalBits = 126
```

小数部のビット数です。値は 126 です。

## 静的フィールド

### Zero

```csharp
public static readonly UnitInterval Zero = new UnitInterval(IntRaw.Zero)
```

0 です。

### One

```csharp
public static readonly UnitInterval One = CreateOne()
```

1 です。

## 静的メソッド

### TryParse

```csharp
public static bool TryParse(string text, out UnitInterval result)
```

10 進の文字列（指数の表記も可）から作ります。文字列の形式は `Scalar.TryParse` と同じで、分解能へ最近接偶数で丸めます。不正な文字列、負の値、1 より大きい値では `false` を返し、`result` は `Zero` になります。

### FromQ32

```csharp
public static UnitInterval FromQ32(uint value)
```

32 bit の整数から作ります。今の版では、結果は `value` ÷ 2⁹⁴ です。`value` ÷ 2³²（Q32 の比率）にはならないので注意してください。

## メソッド

### TryToDouble

```csharp
public bool TryToDouble(out double result)
```

`double` に変換します。`double` へは最近接偶数で丸めます。

### CompareTo

```csharp
public int CompareTo(UnitInterval other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(UnitInterval other)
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
public static bool operator ==(UnitInterval left, UnitInterval right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(UnitInterval left, UnitInterval right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(UnitInterval left, UnitInterval right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(UnitInterval left, UnitInterval right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(UnitInterval left, UnitInterval right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(UnitInterval left, UnitInterval right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
