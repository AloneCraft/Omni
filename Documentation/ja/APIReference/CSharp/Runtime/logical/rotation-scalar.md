---
id: "api.type.Omni.Logical.RotationScalar"
generated: true
description: "Quaternion の各成分に使う Q1.126（128 bit）の固定小数点数です。"
---
# RotationScalar

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.RotationScalar.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/RotationScalar.cs` |
| 継承・実装 | `IEquatable<Omni.Logical.RotationScalar>, IComparable<Omni.Logical.RotationScalar>` |

```csharp
public readonly struct RotationScalar : IEquatable<Omni.Logical.RotationScalar>, IComparable<Omni.Logical.RotationScalar>
```

[Quaternion](./quaternion.md) の各成分に使う 128 bit の固定小数点数です。形式は Q1.126（整数部 1 bit、小数部 126 bit、符号付き 2 の補数）で固定です。範囲は −2 以上 2 未満、分解能は 2⁻¹²⁶（約 1.18×10⁻³⁸）です。単位 Quaternion の成分は −1 から 1 に収まるので、整数部は 1 bit です。

回転の丸めが位置に与える誤差は、保存の丸めだけなら、距離のおよそ 2×10⁻³⁸ 倍です。正規化や補間を経た回転では、距離の 10⁻²⁸ 倍の桁以下です。位置の [Scalar](./scalar.md)（192 bit）とは別の型です。この型の公開 API は、変換・符号反転・比較だけです。回転の計算は `Quaternion` のメソッドで行います。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=rotation-scalar" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=rotation-scalar)

## 定数

### FractionalBits

```csharp
public const int FractionalBits = Omni.Logical.Precision.RotationFractionalBits
```

小数部のビット数です。値は 126 です。

## 静的フィールド

### Zero

```csharp
public static readonly Omni.Logical.RotationScalar Zero = new Omni.Logical.RotationScalar(Omni.Logical.IntRaw128.Zero)
```

0 です。

### One

```csharp
public static readonly Omni.Logical.RotationScalar One = BuildOne()
```

1 です（`Raw` = 2¹²⁶）。

## フィールド

### Raw

```csharp
public readonly Omni.Logical.IntRaw128 Raw
```

生の値です。128 bit の 2 の補数の整数で、数値は `Raw` ÷ 2¹²⁶ です。

## コンストラクター

### RotationScalar

```csharp
public RotationScalar(in Omni.Logical.IntRaw128 raw)
```

生の値（`Raw`）から値を作ります。通常は `TryFromDouble` や `TryFromFloat` を使います。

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

### TryNegate

```csharp
public static bool TryNegate(in Omni.Logical.RotationScalar value, out Omni.Logical.RotationScalar result)
```

符号を反転します。最小の値 −2 は反転できないので `false` を返し、`result` は `Zero` になります。

### TryFromFloat

```csharp
public static bool TryFromFloat(float value, out Omni.Logical.RotationScalar result)
```

`float` から変換し、分解能 2⁻¹²⁶ へ最近接偶数で丸めます。NaN、無限大、−2 未満または 2 以上の値では `false` を返します。

### TryFromDouble

```csharp
public static bool TryFromDouble(double value, out Omni.Logical.RotationScalar result)
```

`double` から変換し、分解能 2⁻¹²⁶ へ最近接偶数で丸めます。NaN、無限大、−2 未満または 2 以上の値では `false` を返します。

## メソッド

### TryToFloat

```csharp
public bool TryToFloat(out float result)
```

`float` へ変換します。有効桁から外れる桁は最近接偶数で丸めます。

### TryToDouble

```csharp
public bool TryToDouble(out double result)
```

最近接偶数で丸めて `double` に変換します。回転の成分は絶対値が 2 より小さいので、通常は常に `true` を返します。

### CompareTo

```csharp
public int CompareTo(Omni.Logical.RotationScalar other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(Omni.Logical.RotationScalar other)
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

10 進の全桁の文字列を返します。カルチャに依存せず、末尾の 0 は出しません。

## 演算子

### operator ==

```csharp
public static bool operator ==(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(Omni.Logical.RotationScalar left, Omni.Logical.RotationScalar right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
