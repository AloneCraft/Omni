---
id: "api.type.Omni.RadialCamera"
generated: true
description: "Camera に付けて、Radial（対数）描画の論理 Near と論理 Far を持つ Component です。"
---
# RadialCamera

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.RadialCamera.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/RadialCamera.cs` |
| 継承・実装 | `MonoBehaviour` |

```csharp
public sealed class RadialCamera : MonoBehaviour
```

`RadialCamera` は、Camera に付けるデータの入れ物です。持つ設定は論理 Near（`nearClip`）と論理 Far（`farClip`）だけです。写像の曲線は 1 つだけで、View Scale *M* は `Camera の Near ÷ nearClip` で決まります。

- 通常は、Omni Manager で対数描画へ切り替えると Omni が追加します（[標準描画と対数描画を切り替える](../../../../01_QuickStart/switch-to-radial.md)）。コードから付けるときは `RadialCamera.GetOrAdd(camera)` を使います。
- 同じ GameObject の Camera を削除すると、Editor では `RadialCamera` も一緒に削除します。
- 無効にすると、Radial の Material は恒等の写像で描かれ、標準描画と同じ見た目になります。Play 中に切り替えるには [RadialCameraToggle](./radial-camera-toggle.md) を使います。

写像の式と *M* は [Radial の写像と View Scale](../../../../05_TechnicalReference/radial-mapping.md)、Near と Far の扱いと Inspector の診断は [Near と Far](../../../../05_TechnicalReference/view-scale-and-clipping.md) を見てください。CPU で同じ写像を計算するには [RadialSettings](./radial-settings.md) を使います。

```csharp
using Omni;
using UnityEngine;

Camera camera = Camera.main;
RadialCamera radial = RadialCamera.GetOrAdd(camera);
radial.SetViewScale(1e8f); // Camera の Near の面が、論理で Near ÷ 10⁸ m を表す
float log2M = radial.EffectiveLog2ViewScale; // 約 26.58
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=radial-camera" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=radial-camera)

## Inspector の項目

- **Near Clip** (`nearClip`、`Omni.Logical.ScalarField`)  
  論理 Near（m）です。Camera の Near の面が、論理空間で何 m を表すかを決めます。値を小さくするほど *M* が大きくなり、近くを大きく描きます。判定はカメラの前方に垂直な平面で行います。Inspector では Clipping Planes の Near です。
- **Far Clip** (`farClip`、`Omni.Logical.ScalarField`、既定値 `DefaultFarClip`)  
  論理 Far（m）です。ここより遠い対象は描きません。CPU の判定と、描画の間だけ設定するハードウェアの Far の両方に使います。Inspector では Clipping Planes の Far です。

## 静的フィールド

### DefaultNearClip

```csharp
public static readonly Omni.Logical.Scalar DefaultNearClip = Omni.Logical.ScalarField.FromString("0.3")
```

論理 Near の既定値で、0.3 m です。Unity の Camera の Near の既定値と同じです。

### DefaultFarClip

```csharp
public static readonly Omni.Logical.Scalar DefaultFarClip = (Omni.Logical.ScalarField)Omni.Logical.Scalar.MaxValue
```

論理 Far の既定値で、`Scalar` の上限（約 3.96×10²⁸ m）です。

## プロパティ

### EffectiveNearClip

```csharp
public Omni.Logical.Scalar EffectiveNearClip { get; }
```

描画に使う論理 Near です。`nearClip` が 0 のときは、同じ GameObject の Camera に設定した Near を返します。`nearClip` が負のときと、Camera の Near を使えないときは、`DefaultNearClip` を返します。

### EffectiveFarClip

```csharp
public Omni.Logical.Scalar EffectiveFarClip { get; }
```

描画に使う論理 Far です。`farClip` が 0 以下のときは `DefaultFarClip` を返します。

### EffectiveLog2ViewScale

```csharp
public float EffectiveLog2ViewScale { get; }
```

log2(*M*) です。Camera に設定した Near と `EffectiveNearClip` の log2 の差で求めます。描画の間に Omni が一時的に変えた Near ではなく、設定した Near を使います。同じ GameObject に Camera が無い、Camera の Near が 0 以下、または求めた値が有限でないときは 0 を返します。

## 静的メソッド

### GetOrAdd

```csharp
public static RadialCamera GetOrAdd(Camera camera)
```

`camera` の `RadialCamera` を返します。無ければ追加して返します。`camera` が `null` なら `null` を返します。

### FindAll

```csharp
public static void FindAll(System.Collections.Generic.List<RadialCamera> results, FindObjectsInactive inactive = FindObjectsInactive.Exclude)
```

Scene にある `RadialCamera` を `results` に追加します。`results` は呼ぶ前に空にしないので、追加だけします。`results` が `null` のときは何もしません。`inactive` で、非アクティブな GameObject を含めるかを選びます。Edit Mode で Omni Manager が自動で付けた `RadialCamera`(保存されないもの)も見つけます。

### FindAny

```csharp
public static RadialCamera FindAny(FindObjectsInactive inactive = FindObjectsInactive.Exclude)
```

`FindAll` と同じ範囲で、最初に見つかった `RadialCamera` を返します。無ければ `null` を返します。どれが最初になるかは決まっていないので、特定のカメラが欲しいときは使わないでください。

## メソッド

### SetIdentityViewScale

```csharp
public void SetIdentityViewScale()
```

*M* = 1 にします。`SetViewScale(1f)` と同じです。写像は恒等になりません。原点の近くの傾きは 1/ln 2 のままです。

### SetViewScale

```csharp
public void SetViewScale(float viewScale)
```

論理 Near を「Camera の Near ÷ `viewScale`」にして、*M* を指定します。`viewScale` が正で有限でなければ 1 として扱います。Camera が無い、Camera の Near が 0 以下、または結果を `Scalar` にできないときは、`nearClip` を `DefaultNearClip` にします。Undo には記録しません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
