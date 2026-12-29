---
id: "api.type.Omni.Logical.Math"
generated: true
description: "Scalar の定数と、絶対値・整数への丸め・平方根・累乗などの関数です。"
---
# Math

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.Math.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/Math.cs` |

```csharp
public static class Math
```

[Scalar](./scalar.md)（Q95.96）の定数と関数です。計算はすべて固定長の整数で行い、途中で `float` や `double` を使いません。範囲を超える可能性のある関数は `Try` で始まり、失敗すると `false` を返します。丸めは最近接偶数です。

[ScalarField](./scalar-field.md) の Inspector の式（`pi`、`sqrt`、`floor` など）は、この型の定数と関数で計算します。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=math" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=math)

## 静的プロパティ

### Pi

```csharp
public static Omni.Logical.Scalar Pi { get; }
```

円周率 π を Q95.96 で表した値です。

### Tau

```csharp
public static Omni.Logical.Scalar Tau { get; }
```

τ = 2π を Q95.96 で表した値です。

### E

```csharp
public static Omni.Logical.Scalar E { get; }
```

ネイピア数 e を Q95.96 で表した値です。

### Phi

```csharp
public static Omni.Logical.Scalar Phi { get; }
```

黄金比 φ を Q95.96 で表した値です。

### Sqrt2

```csharp
public static Omni.Logical.Scalar Sqrt2 { get; }
```

√2 を Q95.96 で表した値です。

## 静的メソッド

### TryAbs

```csharp
public static bool TryAbs(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
```

絶対値を求めます。`Scalar.MinValue` の絶対値は表せないので `false` を返します。

### Min

```csharp
public static Omni.Logical.Scalar Min(in Omni.Logical.Scalar a, in Omni.Logical.Scalar b)
```

小さい方の値を返します。

### Max

```csharp
public static Omni.Logical.Scalar Max(in Omni.Logical.Scalar a, in Omni.Logical.Scalar b)
```

大きい方の値を返します。

### TryClamp

```csharp
public static bool TryClamp(in Omni.Logical.Scalar value, in Omni.Logical.Scalar min, in Omni.Logical.Scalar max, out Omni.Logical.Scalar result)
```

`value` を `min` 以上 `max` 以下に収めます。`min` が `max` より大きいときは `false` を返し、`result` は `Zero` になります。

### TryFloor

```csharp
public static bool TryFloor(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
```

負の無限大の方向へ整数に丸めます（床関数）。常に成功します。

### TryCeiling

```csharp
public static bool TryCeiling(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
```

正の無限大の方向へ整数に丸めます（天井関数）。結果が範囲を超えると `false` を返します。

### TryRound

```csharp
public static bool TryRound(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
```

最も近い整数に丸めます。ちょうど中間の値は偶数の方へ丸めます（例: 2.5 は 2、3.5 は 4）。結果が範囲を超えると `false` を返します。

### TryDivideRounded

```csharp
public static bool TryDivideRounded(in Omni.Logical.Scalar numerator, in Omni.Logical.Scalar denominator, out Omni.Logical.Scalar result)
```

`numerator ÷ denominator` を、逆数を経由せずに求めます。誤差は分解能の半分以内です。`denominator` が 0 のとき、または結果が範囲を超えるときは `false` を返します。`Scalar.TryDivide` と同じ計算です。

### TrySqrt

```csharp
public static bool TrySqrt(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
```

平方根を求めます。√0 は 0 として成功します。負の値では `false` を返します。`Scalar.TrySqrt` と違い、0 で失敗しません。

### TryPowInteger

```csharp
public static bool TryPowInteger(in Omni.Logical.Scalar value, long exponent, out Omni.Logical.Scalar result)
```

`value` の整数乗を求めます。各乗算は最近接偶数で丸めます。負の指数は、先に逆数を丸めて求めてから掛けます。0⁰、0 の負の指数乗、途中の値が範囲を超えるときは `false` を返します。値が 2 の冪なら丸めずに求めます。

### TryLerp

```csharp
public static bool TryLerp(in Omni.Logical.Scalar a, in Omni.Logical.Scalar b, in Omni.Logical.Scalar t, out Omni.Logical.Scalar result)
```

`Scalar.TryLerp` と同じです。`a + (b − a) × t` を求め、`t` が 0 未満または 1 より大きいときは `false` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
