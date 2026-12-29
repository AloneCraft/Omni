---
id: "api.type.Omni.Logical.Position3"
generated: true
description: "Logical 座標の位置を表す型です。差分のベクトル（Vector3）と区別します。"
---
# Position3

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.Position3.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/Position3.cs` |
| 継承・実装 | `IEquatable<Omni.Logical.Position3>` |

```csharp
public readonly struct Position3 : IEquatable<Omni.Logical.Position3>
```

Logical 座標の位置を表す型です。中身は [Vector3](./vector3.md) で、各成分は [Scalar](./scalar.md)（Q95.96）です。差分や方向の `Vector3` と型で区別するために分けてあります。位置どうしの差は `TryDifference` で `Vector3` として求め、位置にずれを足すときは `TryAdd` を使います。

[Logical Transform](../components/logical-transform.md) の `SetWorld` や `TryGetWorld` が、この型で world の位置をやり取りします。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=position3" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=position3)

## 静的フィールド

### Zero

```csharp
public static readonly Omni.Logical.Position3 Zero = new Omni.Logical.Position3(Omni.Logical.Vector3.Zero)
```

Logical 座標の原点です。

## フィールド

### Value

```csharp
public readonly Omni.Logical.Vector3 Value
```

中身のベクトルです。

## コンストラクター

### Position3

```csharp
public Position3(in Omni.Logical.Vector3 value)
```

ベクトルから位置を作ります。

## 静的メソッド

### TryFromFloat3

```csharp
public static bool TryFromFloat3(float3 value, out Omni.Logical.Position3 result)
```

`Unity.Mathematics.float3` から変換します。NaN、無限大、範囲外の成分があると `false` を返します。

### TryAdd

```csharp
public static bool TryAdd(in Omni.Logical.Position3 position, in Omni.Logical.Vector3 offset, out Omni.Logical.Position3 result)
```

位置にずれ（`offset`）を足した位置を求めます。丸めはありません。どれかの成分が範囲を超えると `false` を返します。

### TryDifference

```csharp
public static bool TryDifference(in Omni.Logical.Position3 left, in Omni.Logical.Position3 right, out Omni.Logical.Vector3 result)
```

2 つの位置の差（`left − right`）を `Vector3` で求めます。丸めはありません。どれかの成分が範囲を超えると `false` を返します。

## メソッド

### TryToFloat3

```csharp
public bool TryToFloat3(out float3 result)
```

`Unity.Mathematics.float3` へ変換します。各成分は最近接偶数で `float` に丸めるので、原点から遠い位置では精度が落ちます。

### ToString

```csharp
public override string ToString()
```

`(X, Y, Z)` の形で、各成分を 10 進の全桁で返します。

### Equals

```csharp
public bool Equals(Omni.Logical.Position3 other)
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
public static bool operator ==(Omni.Logical.Position3 left, Omni.Logical.Position3 right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Omni.Logical.Position3 left, Omni.Logical.Position3 right)
```

2 つの値が等しくないときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
