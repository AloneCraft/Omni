---
id: "api.type.Omni.Logical.Precision"
generated: true
description: "Logical 座標の固定小数点の形式（Q95.96 と Q1.126）を表す定数です。"
---
# Precision

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.Precision.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/Precision.cs` |

```csharp
public static class Precision
```

Logical 座標の数値の形式を表す定数です。位置・距離・Scale の [Scalar](./scalar.md) は Q95.96（192 bit）、回転の [RotationScalar](./rotation-scalar.md) は Q1.126（128 bit）です。形式は固定で、実行時や設定で変わりません。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=precision" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=precision)

## 定数

### TotalBits

```csharp
public const int TotalBits = 192
```

`Scalar` の全体のビット数です。値は 192 です。

### FractionalBits

```csharp
public const int FractionalBits = 96
```

`Scalar` の小数部のビット数です。値は 96 です。

### IntegerBits

```csharp
public const int IntegerBits = 95
```

`Scalar` の整数部のビット数（符号を除く）です。値は 95 で、範囲はおよそ ±2⁹⁵ です。

### RotationFractionalBits

```csharp
public const int RotationFractionalBits = 126
```

`RotationScalar` の小数部のビット数です。値は 126 です。

### LimbCount

```csharp
public const int LimbCount = 3
```

`Scalar` の生の値を 64 bit ずつに分けた数です。値は 3 です。

### WideBits

```csharp
public const int WideBits = 384
```

乗算の途中で使う整数のビット数です。値は 384（`TotalBits` の 2 倍）です。

### WideLimbCount

```csharp
public const int WideLimbCount = 6
```

乗算の途中で使う整数を 64 bit ずつに分けた数です。値は 6 です。

## 静的プロパティ

### CurrentResolution

```csharp
public static Omni.Logical.Scalar CurrentResolution { get; }
```

`Scalar` の最小の正の値（2⁻⁹⁶、約 1.26×10⁻²⁹）です。

## 静的メソッド

### TryGetPowerOfTwoExponent

```csharp
public static bool TryGetPowerOfTwoExponent(in Omni.Logical.Scalar value, out int binaryExponent)
```

`value` がちょうど 2 の冪なら、その指数を返します（`value` = 2^`binaryExponent`）。`value` が 0 以下、または 2 の冪でないときは `false` を返し、`binaryExponent` は 0 になります。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
