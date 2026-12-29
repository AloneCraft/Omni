---
id: "api.type.Omni.Units.Angle"
generated: true
description: "1 回転を 2⁶⁴ に分けた循環する角度（Q0.64 の turn）です。"
---
# Angle

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.Angle.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/Angle.cs` |
| 継承・実装 | `IEquatable<Angle>, IComparable<Angle>` |

```csharp
public readonly struct Angle : IEquatable<Angle>, IComparable<Angle>
```

1 回転を 2⁶⁴ に分けて持つ、循環する角度です。形式は Q0.64 の turn（回転数）で、範囲は 0 以上 1 回転未満です。1 回転を超える値は、1 回転で割った余りになります。分解能は 2⁻⁶⁴ 回転（約 3.4×10⁻¹⁹ rad）です。

角度の加算は正確で、何回足しても誤差がたまりません。角速度と時間から角度を求めるには [AngularVelocity.TryMultiply](./angular-velocity.md) を使います。比較（`<` など）は 0 から 1 回転までの値の大小で、循環を考えません。

たとえば350°の向きから正の向きに20°回ると、着く向きは10°です。大小比較では10°は350°より小さく、進んだ方向はその大小から判定できません。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=angle" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=angle)

## 静的フィールド

### Zero

```csharp
public static readonly Angle Zero = new Angle(0UL)
```

0 回転です。

## プロパティ

### RawTurns

```csharp
public ulong RawTurns { get; }
```

生の値です。1 回転を 2⁶⁴ とした整数（0 以上 2⁶⁴ 未満）です。

## 静的メソッド

### FromSector

```csharp
public static Angle FromSector(int sectorIndex, uint phaseWithinSectorQ32, int sectorCount)
```

円を `sectorCount` 個の扇形に分けたときの、`sectorIndex` 番目の扇形の中の位置から角度を作ります。`phaseWithinSectorQ32` は扇形の中の位置で、2³² が扇形 1 つ分です。結果は (`sectorIndex` + `phaseWithinSectorQ32` ÷ 2³²) ÷ `sectorCount` 回転で、端数は切り捨てます。`sectorCount` が 0 以下、または `sectorIndex` が 0 から `sectorCount − 1` の外のときは `ArgumentOutOfRangeException` を投げます。

### Add

```csharp
public static Angle Add(in Angle left, in Angle right)
```

2 つの角度を足します。1 回転を超えた分は折り返します。失敗はありません。

## メソッド

### ToTurns

```csharp
public double ToTurns()
```

回転数を `double` で返します（0 以上 1 以下）。1 回転に非常に近い値は、`double` の丸めで 1.0 になることがあります。

### ToRadians

```csharp
public double ToRadians()
```

ラジアンを `double` で返します（`ToTurns()` × 2π）。

### GetCellIndex

```csharp
public int GetCellIndex(int cellCount)
```

円を `cellCount` 個のセルに等分したとき、この角度が入るセルの番号（0 から `cellCount − 1`）を返します。整数だけで計算するので、境界の判定に丸め誤差がありません。`cellCount` が 0 以下のときは `ArgumentOutOfRangeException` を投げます。

### TrySinCos

```csharp
public bool TrySinCos(out Scalar sine, out Scalar cosine)
```

sin と cos を [Scalar](../logical/scalar.md) で求めます。32 回反復の CORDIC を整数だけで計算し、浮動小数点を使いません。精度は反復の回数で決まり、`Scalar` の分解能（2⁻⁹⁶）よりずっと粗くなります。常に `true` を返します。

### CompareTo

```csharp
public int CompareTo(Angle other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(Angle other)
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

回転数（`ToTurns()` の値）を、カルチャに依存しない `double` の文字列で返します。

## 演算子

### operator ==

```csharp
public static bool operator ==(Angle left, Angle right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Angle left, Angle right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(Angle left, Angle right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(Angle left, Angle right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(Angle left, Angle right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(Angle left, Angle right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
