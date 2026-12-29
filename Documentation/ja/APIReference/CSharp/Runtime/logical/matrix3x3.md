---
id: "api.type.Omni.Logical.Matrix3x3"
generated: true
description: "Scalar を 9 つ持つ 3×3 行列です。回転・Scale・Shear を合成した基底に使います。"
---
# Matrix3x3

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.Matrix3x3.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/Matrix3x3.cs` |
| 継承・実装 | `IEquatable<Omni.Logical.Matrix3x3>` |

```csharp
public readonly struct Matrix3x3 : IEquatable<Omni.Logical.Matrix3x3>
```

[Scalar](./scalar.md)（Q95.96）を 9 つ持つ 3×3 の行列です。成分は行優先で、`M01` は 1 行 2 列目です。回転・符号付きの Scale・Shear を合成した基底を表します。[Logical Transform](../components/logical-transform.md) の `TryGetWorldAffine` が、world の基底をこの型で返します。

ベクトルとの積と行列どうしの積は、各成分の 3 つの積を足してから 1 回だけ丸めます。範囲を超えると `false` を返します。

**列を図形として読む例。** 単位行列の `M01` だけを1にすると、単位Xは (1, 0, 0) のまま、単位Yは (1, 1, 0) へ移ります。正方形の上辺が横へ1ずれる形がShearです。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=matrix3x3" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=matrix3x3)

## 静的フィールド

### Identity

```csharp
public static readonly Omni.Logical.Matrix3x3 Identity = new Omni.Logical.Matrix3x3(
            Omni.Logical.Scalar.One, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero,
            Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.One, Omni.Logical.Scalar.Zero,
            Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.One)
```

単位行列です。

## フィールド

### M00

```csharp
public readonly Omni.Logical.Scalar M00
```

1 行 1 列目の成分です。

### M01

```csharp
public readonly Omni.Logical.Scalar M01
```

1 行 2 列目の成分です。

### M02

```csharp
public readonly Omni.Logical.Scalar M02
```

1 行 3 列目の成分です。

### M10

```csharp
public readonly Omni.Logical.Scalar M10
```

2 行 1 列目の成分です。

### M11

```csharp
public readonly Omni.Logical.Scalar M11
```

2 行 2 列目の成分です。

### M12

```csharp
public readonly Omni.Logical.Scalar M12
```

2 行 3 列目の成分です。

### M20

```csharp
public readonly Omni.Logical.Scalar M20
```

3 行 1 列目の成分です。

### M21

```csharp
public readonly Omni.Logical.Scalar M21
```

3 行 2 列目の成分です。

### M22

```csharp
public readonly Omni.Logical.Scalar M22
```

3 行 3 列目の成分です。

## コンストラクター

### Matrix3x3

```csharp
public Matrix3x3(in Omni.Logical.Scalar m00, in Omni.Logical.Scalar m01, in Omni.Logical.Scalar m02, in Omni.Logical.Scalar m10, in Omni.Logical.Scalar m11, in Omni.Logical.Scalar m12, in Omni.Logical.Scalar m20, in Omni.Logical.Scalar m21, in Omni.Logical.Scalar m22)
```

9 つの成分を行優先（`m00`、`m01`、`m02`、`m10`、…）で渡して作ります。

## 静的メソッド

### TryMultiplyVector

```csharp
public static bool TryMultiplyVector(in Omni.Logical.Matrix3x3 matrix, in Omni.Logical.Vector3 vector, out Omni.Logical.Vector3 result)
```

行列とベクトルの積（`matrix × vector`、ベクトルは列ベクトル）を求めます。どれかの成分が範囲を超えると `false` を返し、`result` は `Vector3.Zero` になります。

### TryMultiply

```csharp
public static bool TryMultiply(in Omni.Logical.Matrix3x3 left, in Omni.Logical.Matrix3x3 right, out Omni.Logical.Matrix3x3 result)
```

行列どうしの積（`left × right`）を求めます。どれかの成分が範囲を超えると `false` を返し、`result` は `Identity` になります。

## メソッド

### TryInverse

```csharp
public bool TryInverse(out Omni.Logical.Matrix3x3 result)
```

逆行列を、余因子行列の転置 ÷ 行列式で求めます。負の Scale や Shear を含む行列も扱えます。行列式が 0（逆行列が無い）のとき、または途中で範囲を超えたときは `false` を返し、`result` は `Identity` になります。

### Equals

```csharp
public bool Equals(Omni.Logical.Matrix3x3 other)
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

## 演算子

### operator ==

```csharp
public static bool operator ==(Omni.Logical.Matrix3x3 left, Omni.Logical.Matrix3x3 right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Omni.Logical.Matrix3x3 left, Omni.Logical.Matrix3x3 right)
```

2 つの値が等しくないときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
