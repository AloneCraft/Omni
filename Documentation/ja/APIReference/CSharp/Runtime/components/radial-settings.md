---
id: "api.type.Omni.RadialSettings"
generated: true
description: "Radial（対数）の写像の設定と、GPU と同じ写像を CPU で計算するメソッドを持つ構造体です。"
---
# RadialSettings

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.RadialSettings.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/RadialSettings.cs` |
| 継承・実装 | `IEquatable<RadialSettings>` |
| 属性 | `[Serializable]` |

```csharp
public struct RadialSettings : IEquatable<RadialSettings>
```

`RadialSettings` は、Radial の写像 `F(d) = log2(1 + d · M)` を CPU で計算するための値です。GPU の写像と同じ曲線を使います。持つ値は log2(*M*) と論理 Far だけです。

- [RadialCamera](./radial-camera.md) の今の値は `RadialSettings.FromDriver(radialCamera)` で取り込みます。
- 写像は、写像の中心（通常は目）からの相対位置に対して行います。向きを保ち、距離だけを変えます。
- `Try` で始まるメソッドは、入力または結果が有限でないときに `false` を返します。`false` のときの `out` の値は使わないでください。

式と *M* の意味は [Radial の写像と View Scale](../../../../05_TechnicalReference/radial-mapping.md) を見てください。

```csharp
using Omni;
using L = Omni.Logical;

RadialSettings settings = RadialSettings.FromDriver(radialCamera);
if (L.Scalar.TryParse("149597870700", out L.Scalar au) &&
    settings.TryMapDistance(au, out float rendered) &&
    settings.TryUnmapDistance(rendered, out L.Scalar back))
{
    // rendered は 1 天文単位の描画空間での距離。back はそれを論理距離へ戻した値
}
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=radial-settings" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=radial-settings)

## Inspector の項目

- **Log2 View Scale** (`m_Log2ViewScale`、`float`)  
  保存する log2(*M*) です。有限でない値は、読むときに 0 として扱います。
- **Far Clip** (`m_FarClip`、`Omni.Logical.ScalarField`)  
  保存する論理 Far（m）です。0 以下（未設定）は、読むときに `DefaultFarClip` として扱います。

## 定数

### RadialScale

```csharp
public const float RadialScale = 1f
```

写像の *S* で、定数の 1 です。設定はありません。

### DefaultLog2ViewScale

```csharp
public const float DefaultLog2ViewScale = 0f
```

log2(*M*) の既定値で、0（*M* = 1）です。*M* = 1 でも写像は恒等になりません。

## 静的フィールド

### DefaultFarClip

```csharp
public static readonly Omni.Logical.Scalar DefaultFarClip = RadialCamera.DefaultFarClip
```

論理 Far の既定値です。`RadialCamera.DefaultFarClip` と同じ `Scalar` の上限（約 3.96×10²⁸ m）です。

## コンストラクター

### RadialSettings

```csharp
public RadialSettings(float log2ViewScale)
```

log2(*M*) を指定して作ります。論理 Far は `DefaultFarClip` です。`log2ViewScale` が有限でなければ 0 にします。

```csharp
public RadialSettings(float log2ViewScale, in Omni.Logical.Scalar logicalFarClip)
```

log2(*M*) と論理 Far を指定して作ります。`log2ViewScale` が有限でなければ 0 に、`logicalFarClip` が正でなければ `DefaultFarClip` にします。

## 静的プロパティ

### Default

```csharp
public static RadialSettings Default { get; }
```

既定の設定です。log2(*M*) は 0、論理 Far は `DefaultFarClip` です。

## プロパティ

### Log2ViewScale

```csharp
public float Log2ViewScale { get; }
```

log2(*M*) です。*M* そのものは `float` にしません。非常に大きい *M* や小さい *M* も表せます。

### FarClip

```csharp
public Omni.Logical.Scalar FarClip { get; }
```

論理 Far（m）です。常に正の値を返します。

## 静的メソッド

### FromDriver

```csharp
public static RadialSettings FromDriver(RadialCamera driver)
```

`RadialCamera` の今の log2(*M*)（`EffectiveLog2ViewScale`）と論理 Far（`EffectiveFarClip`）で設定を作ります。`driver` が `null` なら `Default` を返します。

## メソッド

### TryMap

```csharp
public bool TryMap(in Omni.Logical.Vector3 relativePosition, out float3 mappedPosition)
```

写像の中心からの Logical の相対位置を、描画空間の相対位置へ写します。向きは変えず、距離だけを写します。入力がゼロのベクトルなら、ゼロを返して成功します。

### TryUnmap

```csharp
public bool TryUnmap(in float3 mappedPosition, out Omni.Logical.Vector3 relativePosition)
```

描画空間の相対位置を、写像の中心からの Logical の相対位置へ戻します。`TryMap` の逆です。入力が有限でないとき、または戻した距離が 0 になるときは失敗します。

### TryMapDistance

```csharp
public bool TryMapDistance(in Omni.Logical.Scalar distance, out float mappedDistance)
```

論理距離だけを写します。`TryMap` と同じ曲線です。距離が負のときは失敗します。距離が 0 なら 0 を返して成功します。

### TryUnmapDistance

```csharp
public bool TryUnmapDistance(float mappedDistance, out Omni.Logical.Scalar distance)
```

描画距離を論理距離へ戻します。`TryMapDistance` の逆です。描画距離が負か有限でないときは失敗します。

### TryProject

```csharp
public bool TryProject(in Omni.Logical.Vector3 relativePosition, out float3 mappedPosition, out float log2Scale)
```

相対位置を写し、同時にその位置での倍率（描画距離 ÷ 論理距離）の log2 を返します。`TryMap` と `TryGetLog2Scale` を別々に呼ぶより、写像の計算が 1 回で済みます。入力がゼロのベクトルなら、原点での倍率（*M* / ln 2）の log2 を返します。

### TryGetLog2Scale

```csharp
public bool TryGetLog2Scale(in Omni.Logical.Scalar distance, out float log2Scale)
```

その論理距離での倍率（描画距離 ÷ 論理距離）の log2 を返します。距離が 0 なら、原点での倍率（*M* / ln 2）の log2 を返します。距離が負のときは失敗します。

### ApplyTo

```csharp
public bool ApplyTo(RadialCamera driver)
```

この設定を `RadialCamera` に書きます。論理 Near を「Camera の Near ÷ *M*」に、論理 Far を `FarClip` にします。Camera が無いときは Near を 0.3 として計算します。`driver` が `null` のとき、または論理 Near を正の値で求められないときは、何も変えずに `false` を返します。

### Equals

```csharp
public bool Equals(RadialSettings other)
```

log2(*M*) と論理 Far が等しいかを返します。

```csharp
public override bool Equals(object obj)
```

`RadialSettings` で、log2(*M*) と論理 Far が等しいかを返します。

### GetHashCode

```csharp
public override int GetHashCode()
```

ハッシュ値を返します。

### ToString

```csharp
public override string ToString()
```

`SmoothLog S=1 log2(M)=…` の形の文字列を返します。論理 Far は含みません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
