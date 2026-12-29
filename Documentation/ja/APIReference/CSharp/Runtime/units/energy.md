---
id: "api.type.Omni.Units.Energy"
generated: true
description: "エネルギーを J で持つ型です。10 進の係数（最大 38 桁）と 10 進の指数で持ちます。"
---
# Energy

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Units.Energy.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Units` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Units/Energy.cs` |
| 継承・実装 | `IEquatable<Energy>, IComparable<Energy>` |

```csharp
public readonly struct Energy : IEquatable<Energy>, IComparable<Energy>
```

エネルギーを J（ジュール）で持つ、負にならない型です。[Mass](./mass.md) と同じく、10 進の係数（最大 38 桁）と 10 進の指数で持ちます。光子 1 個のエネルギーから宇宙規模の総エネルギーまでを同じ型で表せます。

eV、MeV、静止質量、光子の周波数からも作れます。変換に使う定数は SI の定義値です（1 eV = 1.602176634×10⁻¹⁹ J、c = 299792458 m/s、h = 6.62607015×10⁻³⁴ J·s）。積が 38 桁を超えるときは、39 桁目以降を最近接偶数で丸めます。失敗すると `false` を返し、`energy` は `Zero` になります。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=units&amp;type=energy" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=units&type=energy)

## 静的プロパティ

### Zero

```csharp
public static Energy Zero { get; }
```

エネルギー 0 です。

## プロパティ

### IsZero

```csharp
public bool IsZero { get; }
```

エネルギーが 0 のときに `true` です。

## 静的メソッド

### TryFromJoules

```csharp
public static bool TryFromJoules(string text, out Energy energy)
```

J の 10 進の文字列（例: `3.828e26`）から作ります。文字列の形式は `Mass.TryFromKilograms` と同じです。不正な文字列、負の値では `false` を返します。

### TryFromElectronVolts

```csharp
public static bool TryFromElectronVolts(string text, out Energy energy)
```

eV の 10 進の文字列から作り、J に直します。不正な文字列、負の値では `false` を返します。

### TryFromMegaElectronVolts

```csharp
public static bool TryFromMegaElectronVolts(string text, out Energy energy)
```

MeV の 10 進の文字列から作り、J に直します。不正な文字列、負の値では `false` を返します。

### TryFromRestMass

```csharp
public static bool TryFromRestMass(Mass mass, out Energy energy)
```

静止質量のエネルギー E = mc² を求めます。

### TryFromPairAnnihilation

```csharp
public static bool TryFromPairAnnihilation(Mass particleMass, out Energy energy)
```

同じ質量の粒子と反粒子が対消滅したときのエネルギー 2mc² を求めます。`particleMass` は粒子 1 個の質量です。

### TryFromPhotonFrequencyHertz

```csharp
public static bool TryFromPhotonFrequencyHertz(string text, out Energy energy)
```

周波数（Hz）の 10 進の文字列から、光子 1 個のエネルギー E = hν を求めます。不正な文字列、負の値では `false` を返します。

## メソッド

### CompareTo

```csharp
public int CompareTo(Energy other)
```

大小を比べます。小さければ負、等しければ 0、大きければ正を返します。

### Equals

```csharp
public bool Equals(Energy other)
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

J の値を、係数と指数の形で返します。係数は末尾の 0 を除いた整数です（例: `1.5e3` は `15e2`、0 は `0`）。

## 演算子

### operator ==

```csharp
public static bool operator ==(Energy left, Energy right)
```

2 つの値が等しいときに `true` を返します。

### operator !=

```csharp
public static bool operator !=(Energy left, Energy right)
```

2 つの値が等しくないときに `true` を返します。

### operator <

```csharp
public static bool operator <(Energy left, Energy right)
```

左の値が右の値より小さいときに `true` を返します。

### operator >

```csharp
public static bool operator>(Energy left, Energy right)
```

左の値が右の値より大きいときに `true` を返します。

### operator <=

```csharp
public static bool operator <=(Energy left, Energy right)
```

左の値が右の値以下のときに `true` を返します。

### operator >=

```csharp
public static bool operator >=(Energy left, Energy right)
```

左の値が右の値以上のときに `true` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
