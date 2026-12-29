---
id: "api.type.Omni.Logical.Vector3"
generated: true
description: "Scalar を 3 つ持つベクトルです。差分・方向・Scale に使います。"
---
# Vector3

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.Vector3.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/Vector3.cs` |
| 継承・実装 | `IEquatable<Omni.Logical.Vector3>` |

```csharp
public readonly struct Vector3 : IEquatable<Omni.Logical.Vector3>
```

[Scalar](./scalar.md)（Q95.96）を X、Y、Z の 3 つ持つベクトルです。差分・方向・Scale に使います。位置には、この型を包んだ [Position3](./position3.md) を使います。Unity の `Vector3` と同じ名前なので、`using L = Omni.Logical;` のように別名を付けると区別しやすくなります。

成分ごとの演算は `Scalar` と同じ規則です。範囲を超えると `false` を返し、`out` の値は `Zero` になります。内積・外積は、複数の積を足し合わせてから 1 回だけ丸めます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=vector3" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=vector3)

## 静的フィールド

### Zero

```csharp
public static readonly Omni.Logical.Vector3 Zero = new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero)
```

すべての成分が 0 のベクトルです。

### One

```csharp
public static readonly Omni.Logical.Vector3 One = new Omni.Logical.Vector3(Omni.Logical.Scalar.One, Omni.Logical.Scalar.One, Omni.Logical.Scalar.One)
```

すべての成分が 1 のベクトルです。

## フィールド

### X

```csharp
public readonly Omni.Logical.Scalar X
```

X 成分です。

### Y

```csharp
public readonly Omni.Logical.Scalar Y
```

Y 成分です。

### Z

```csharp
public readonly Omni.Logical.Scalar Z
```

Z 成分です。

## コンストラクター

### Vector3

```csharp
public Vector3(in Omni.Logical.Scalar x, in Omni.Logical.Scalar y, in Omni.Logical.Scalar z)
```

3 つの成分から作ります。

## 静的メソッド

### TryFromFloat3

```csharp
public static bool TryFromFloat3(float3 value, out Omni.Logical.Vector3 result)
```

`Unity.Mathematics.float3` から変換します。各成分は `Scalar.TryFromFloat` と同じ規則で変換します。NaN、無限大、範囲外の成分があると `false` を返します。

### TryAdd

```csharp
public static bool TryAdd(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Vector3 result)
```

成分ごとに足します。丸めはありません。どれかの成分が範囲を超えると `false` を返します。

### TrySubtract

```csharp
public static bool TrySubtract(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Vector3 result)
```

成分ごとに引きます（`left − right`）。丸めはありません。どれかの成分が範囲を超えると `false` を返します。

### TryNegate

```csharp
public static bool TryNegate(in Omni.Logical.Vector3 value, out Omni.Logical.Vector3 result)
```

各成分の符号を反転します。どれかの成分が `Scalar.MinValue` だと `false` を返します。

### TryScale

```csharp
public static bool TryScale(in Omni.Logical.Vector3 value, in Omni.Logical.Scalar scalar, out Omni.Logical.Vector3 result)
```

各成分に `scalar` を掛けます。成分ごとに最近接偶数で丸めます。

### TryLerp

```csharp
public static bool TryLerp(in Omni.Logical.Vector3 from, in Omni.Logical.Vector3 to, in Omni.Logical.Scalar t, out Omni.Logical.Vector3 result)
```

成分ごとに `Scalar.TryLerp` で補間します。先に差を取るので、巨大な座標どうしの補間でも差の精度が残ります。`t` が 0 未満または 1 より大きいときは `false` を返します。

### TryDot

```csharp
public static bool TryDot(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Scalar result)
```

内積を求めます。3 つの積を足してから 1 回だけ丸めます。

### TryCross

```csharp
public static bool TryCross(in Omni.Logical.Vector3 left, in Omni.Logical.Vector3 right, out Omni.Logical.Vector3 result)
```

外積を求めます。各成分は 2 つの積の差を求めてから 1 回だけ丸めます。

### TrySqrLength

```csharp
public static bool TrySqrLength(in Omni.Logical.Vector3 value, out Omni.Logical.Scalar result)
```

長さの 2 乗を求めます。`TryDot(value, value)` と同じです。2 乗は範囲を超えやすく、長さがおよそ 2×10¹⁴（2⁴⁷·⁵）以上だと失敗します。長いベクトルには `TryLength` を使います。

### TryLength

```csharp
public static bool TryLength(in Omni.Logical.Vector3 value, out Omni.Logical.Scalar result)
```

長さを求めます。最大の成分で割ってから計算するので、長さが表せる範囲なら、2 乗が範囲を超える巨大なベクトルでも求められます。ゼロベクトルでは 0 を返して成功します。

### TryNormalize

```csharp
public static bool TryNormalize(in Omni.Logical.Vector3 value, out Omni.Logical.Vector3 result)
```

長さが 1 になるように割ります。ゼロベクトルでは `false` を返します。

## メソッド

### TryToFloat3

```csharp
public bool TryToFloat3(out float3 result)
```

`Unity.Mathematics.float3` へ変換します。各成分は最近接偶数で `float` に丸めるので、精度が落ちます。描画など `float` が必要な境界で使います。

### ToString

```csharp
public override string ToString()
```

`(X, Y, Z)` の形で、各成分を 10 進の全桁で返します。

### Equals

```csharp
public bool Equals(Omni.Logical.Vector3 other)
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
public static bool operator ==(Omni.Logical.Vector3 left, Omni.Logical.Vector3 right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Omni.Logical.Vector3 left, Omni.Logical.Vector3 right)
```

2 つの値が等しくないときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
