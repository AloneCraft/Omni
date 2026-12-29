---
id: "api.type.Omni.Units.GravitationalParameter"
generated: true
description: "重力パラメータ μ（m³/s²）を持つ型です。10 進の係数（最大 38 桁）と 10 進の指数で持ちます。"
---
# GravitationalParameter

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.GravitationalParameter.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/GravitationalParameter.cs` |
| 継承・実装 | `IEquatable<GravitationalParameter>, IComparable<GravitationalParameter>` |

```csharp
public readonly struct GravitationalParameter : IEquatable<GravitationalParameter>, IComparable<GravitationalParameter>
```

重力パラメータ μ = GM を m³/s² で持つ型です。[Mass](./mass.md) と同じく、10 進の係数（最大 38 桁）と 10 進の指数で持ちます。作れるのは正の値だけです。

軌道の計算に使うときは `TryToLogicalScalar` で [Scalar](../logical/scalar.md) に直し、[AngularVelocity.TryFromKepler](./angular-velocity.md) などに渡します。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=gravitational-parameter" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=gravitational-parameter)

## プロパティ

### IsZero

```csharp
public bool IsZero { get; }
```

値が 0 のときに `true` です。`TryFromMetersCubedPerSecondSquared` は 0 を作らないので、`default` の値だけが 0 です。

## 静的メソッド

### TryFromMetersCubedPerSecondSquared

```csharp
public static bool TryFromMetersCubedPerSecondSquared(string text, out GravitationalParameter result)
```

m³/s² の 10 進の文字列（例: `3.986004418e14`）から作ります。文字列の形式は `Mass.TryFromKilograms` と同じです。不正な文字列、0、負の値では `false` を返します。

## メソッド

### TryToLogicalScalar

```csharp
public bool TryToLogicalScalar(out Scalar result)
```

[Scalar](../logical/scalar.md)（Q95.96）に変換し、分解能 2⁻⁹⁶ へ最近接偶数で丸めます。2⁹⁵（約 3.96×10²⁸）以上の値では `false` を返します。

### TryToDouble

```csharp
public bool TryToDouble(out double result)
```

`double` に変換します。

### CompareTo

```csharp
public int CompareTo(GravitationalParameter other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(GravitationalParameter other)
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

m³/s² の値を、係数と指数の形で返します。係数は末尾の 0 を除いた整数です（例: `3.986004418e14` は `3986004418e5`）。

## 演算子

### operator ==

```csharp
public static bool operator ==(GravitationalParameter left, GravitationalParameter right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(GravitationalParameter left, GravitationalParameter right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(GravitationalParameter left, GravitationalParameter right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(GravitationalParameter left, GravitationalParameter right)
```

左の値が右の値より大きいときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
