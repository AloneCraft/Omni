---
id: "api.type.Omni.Logical.Quaternion"
generated: true
description: "RotationScalar を 4 つ持つ高精度の Quaternion です。Logical 座標の回転に使います。"
---
# Quaternion

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.Quaternion.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/Quaternion.cs` |
| 継承・実装 | `IEquatable<Omni.Logical.Quaternion>` |

```csharp
public readonly struct Quaternion : IEquatable<Omni.Logical.Quaternion>
```

[RotationScalar](./rotation-scalar.md)（Q1.126）を X、Y、Z、W の 4 つ持つ Quaternion です。Logical 座標の回転に使います。乗算・正規化・ベクトルの回転は、各成分の項をすべて足し合わせてから 1 回だけ丸めます。途中で Unity の `Quaternion` や `Matrix4x4` へ変換しません。

コンストラクターと `TryFromFloat4` は正規化しません。回転として使う前に `TryNormalize` で正規化してください。`TryRotate` は、正規化済みの Quaternion を前提にしています。Unity の `Quaternion` と同じ名前なので、`using L = Omni.Logical;` のように別名を付けると区別しやすくなります。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=quaternion" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=quaternion)

## 静的フィールド

### Identity

```csharp
public static readonly Omni.Logical.Quaternion Identity = new Omni.Logical.Quaternion(
            Omni.Logical.RotationScalar.Zero, Omni.Logical.RotationScalar.Zero, Omni.Logical.RotationScalar.Zero, Omni.Logical.RotationScalar.One)
```

回転しない Quaternion（X、Y、Z が 0、W が 1）です。

## フィールド

### X

```csharp
public readonly Omni.Logical.RotationScalar X
```

ベクトル部の X 成分です。

### Y

```csharp
public readonly Omni.Logical.RotationScalar Y
```

ベクトル部の Y 成分です。

### Z

```csharp
public readonly Omni.Logical.RotationScalar Z
```

ベクトル部の Z 成分です。

### W

```csharp
public readonly Omni.Logical.RotationScalar W
```

スカラー部の成分です。

## コンストラクター

### Quaternion

```csharp
public Quaternion(in Omni.Logical.RotationScalar x, in Omni.Logical.RotationScalar y, in Omni.Logical.RotationScalar z, in Omni.Logical.RotationScalar w)
```

4 つの成分から作ります。正規化はしません。

## 静的メソッド

### TryFromFloat4

```csharp
public static bool TryFromFloat4(float x, float y, float z, float w, out Omni.Logical.Quaternion result)
```

`float` の 4 成分から変換します。Unity の `Quaternion` と `Unity.Mathematics.quaternion` のどちらの成分も渡せます。正規化はしません。どれかの成分が NaN、無限大、または −2 以上 2 未満の範囲外だと `false` を返し、`result` は `Identity` になります。

### TryMultiply

```csharp
public static bool TryMultiply(in Omni.Logical.Quaternion left, in Omni.Logical.Quaternion right, out Omni.Logical.Quaternion result)
```

Hamilton 積 `left × right` を求めます。成分の並びと式は Unity の `Quaternion * Quaternion` と同じです。どれかの成分が −2 以上 2 未満の範囲を超えると `false` を返します。

### TryNormalize

```csharp
public static bool TryNormalize(in Omni.Logical.Quaternion value, out Omni.Logical.Quaternion result)
```

長さが 1 になるように正規化します。成分の 2 乗の和から逆平方根を求め、各成分に掛けます。長さが 0 のとき（2 乗の和が分解能に満たないときを含む）は `false` を返します。

### TryNlerp

```csharp
public static bool TryNlerp(in Omni.Logical.Quaternion from, in Omni.Logical.Quaternion to, in Omni.Logical.Scalar t, out Omni.Logical.Quaternion result)
```

2 つの回転を成分ごとに線形補間し、正規化して返します（nlerp）。内積が負なら `to` の符号を反転してから補間するので、短い方の弧を通ります。`t` が 0 未満または 1 より大きいときは `false` を返し、`result` は `Identity` になります。`t` が 0 なら `from`、1 なら `to` を、正規化せずにそのまま返します。

### TryConjugate

```csharp
public static bool TryConjugate(in Omni.Logical.Quaternion value, out Omni.Logical.Quaternion result)
```

共役（X、Y、Z の符号を反転し、W はそのまま）を求めます。単位 Quaternion なら逆回転です。成分が −2 のときだけ `false` を返します。

### TryRotate

```csharp
public static bool TryRotate(in Omni.Logical.Quaternion rotation, in Omni.Logical.Vector3 vector, out Omni.Logical.Vector3 result)
```

[Vector3](./vector3.md) をこの回転で回します。`rotation` は正規化済みである必要があり、このメソッドは正規化しません。結果の成分が範囲を超えると `false` を返します。

## メソッド

### TryToFloat4

```csharp
public bool TryToFloat4(out float x, out float y, out float z, out float w)
```

`float` の 4 成分へ変換します。各成分は最近接偶数で丸めます。

### ToString

```csharp
public override string ToString()
```

`(X, Y, Z, W)` の形で、各成分を 10 進の全桁で返します。

### Equals

```csharp
public bool Equals(Omni.Logical.Quaternion other)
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
public static bool operator ==(Omni.Logical.Quaternion left, Omni.Logical.Quaternion right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Omni.Logical.Quaternion left, Omni.Logical.Quaternion right)
```

2 つの値が等しくないときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
