---
id: "api.type.Omni.Units.Mass"
generated: true
description: "質量を kg で持つ型です。10 進の係数（最大 38 桁）と 10 進の指数で持ちます。"
---
# Mass

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.Mass.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/Mass.cs` |
| 継承・実装 | `IEquatable<Mass>, IComparable<Mass>` |

```csharp
public readonly struct Mass : IEquatable<Mass>, IComparable<Mass>
```

質量を kg で持つ、負にならない型です。座標の固定小数点とは別の形式で、10 進の係数（最大 38 桁）と 10 進の指数で持ちます。そのため、素粒子の質量から銀河の質量までを同じ型で表せます。39 桁目以降の桁は最近接偶数で丸めます。

[CelestialBodyAuthoring](../celestial/celestial-body-authoring.md) の質量（kg の文字列）は、カタログの Snapshot を作るときに `TryFromKilograms` でこの型へ変換します。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=mass" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=mass)

## 静的プロパティ

### Zero

```csharp
public static Mass Zero { get; }
```

質量 0 です。

## プロパティ

### IsZero

```csharp
public bool IsZero { get; }
```

質量が 0 のときに `true` です。

## 静的メソッド

### TryFromKilograms

```csharp
public static bool TryFromKilograms(string text, out Mass mass)
```

kg の 10 進の文字列（例: `5.972e24`）から作ります。前後の空白、符号、小数点、指数（`e` または `E`）を受け付けます。不正な文字列、負の値、指数が `int` の範囲を超える値では `false` を返し、`mass` は `Zero` になります。

### TryFromGrams

```csharp
public static bool TryFromGrams(string text, out Mass mass)
```

g の 10 進の文字列から作り、kg に直します（10⁻³ 倍は指数をずらすだけなので正確です）。失敗の条件は `TryFromKilograms` と同じです。

## メソッド

### CompareTo

```csharp
public int CompareTo(Mass other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(Mass other)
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

kg の値を、係数と指数の形で返します。係数は末尾の 0 を除いた整数です（例: `5.972e24` は `5972e21`、0 は `0`）。

## 演算子

### operator ==

```csharp
public static bool operator ==(Mass left, Mass right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Mass left, Mass right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(Mass left, Mass right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(Mass left, Mass right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(Mass left, Mass right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(Mass left, Mass right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
