---
id: "api.type.Omni.Logical.NavigationBounds"
generated: true
description: "Renderer を持たない対象に、Scene View の接近・飛行の基準になる大きさを宣言する Component です。"
---
# NavigationBounds

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.NavigationBounds.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/NavigationBounds.cs` |
| 継承・実装 | `MonoBehaviour, INavigationBoundsSource` |
| Add Component | `Omni/Navigation Bounds` |
| 属性 | `[DisallowMultipleComponent]` |

```csharp
public sealed class NavigationBounds : MonoBehaviour, INavigationBoundsSource
```

`NavigationBounds` は、Renderer を持たない対象(頂点を GPU で作る地形など)に付けて、Scene View で近づいたり飛んだりするときの基準になる大きさを、Inspector で宣言する Component です。

- Inspector の **Add Component** で、**Omni > Navigation Bounds** から足します。1 つの GameObject に 1 つだけ付けられます。
- Renderer が無い対象は、Scene View では位置にある小さな点として扱われ、実際は数百 km あっても、ホイール 1 回で大きく飛びます。この Component を付けると、宣言した箱で対象の大きさを決めます。
- 実行時の表示と Logical Transform には影響しません。Scene View の操作だけに使われます。Scene View の操作は [Scene View](../../../../02_UserGuide/scene-view.md) を見てください。

```csharp
using Omni.Logical;
using UnityEngine;

var bounds = gameObject.AddComponent<NavigationBounds>();
bounds.Center = Vector3.zero;
bounds.Size = new Vector3(400000f, 20000f, 400000f); // m
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=navigation-bounds" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=navigation-bounds)

## Inspector の項目

- **Center** (`m_Center`、`UnityEngine.Vector3`、既定値 `UnityEngine.Vector3.zero`)  
  Inspector に出る中心です。ローカル空間の値(m)で、既定は (0, 0, 0) です。コードからは [Center](./navigation-bounds.md#center) で読み書きします。
- **Size** (`m_Size`、`UnityEngine.Vector3`、既定値 `UnityEngine.Vector3.one`)  
  Inspector に出る大きさです。ローカル空間の値(m)で、既定は (1, 1, 1) です。コードからは [Size](./navigation-bounds.md#size) で読み書きします。

## プロパティ

### Center

```csharp
public UnityEngine.Vector3 Center { get; set; }
```

この GameObject のローカル空間での、箱の中心(m)です。

### Size

```csharp
public UnityEngine.Vector3 Size { get; set; }
```

ローカル空間での、箱の大きさ(m)です。負の値は無効として扱われます。

## メソッド

### TryGetNavigationLocalBounds

```csharp
public bool TryGetNavigationLocalBounds(out Bounds localBounds)
```

ローカル空間の箱(中心と大きさ)を返します。常に `true` を返し、値の確認はしません。Scene View の操作が、対象の大きさを知るために呼びます。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
