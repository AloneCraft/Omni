---
description: "Renderer を持たない対象に、Scene View の接近・飛行の基準になる大きさを宣言する Component です。"
---
`NavigationBounds` は、Renderer を持たない対象(頂点を GPU で作る地形など)に付けて、Scene View で近づいたり飛んだりするときの基準になる大きさを、Inspector で宣言する Component です。

- Inspector の **Add Component** で、**Omni > Navigation Bounds** から足します。1 つの GameObject に 1 つだけ付けられます。
- Renderer が無い対象は、Scene View では位置にある小さな点として扱われ、実際は数百 km あっても、ホイール 1 回で大きく飛びます。この Component を付けると、宣言した箱で対象の大きさを決めます。
- 実行時の表示と Logical Transform には影響しません。Scene View の操作だけに使われます。Scene View の操作は [Scene View](doc:guide.scene-view) を見てください。

```csharp
using Omni.Logical;
using UnityEngine;

var bounds = gameObject.AddComponent<NavigationBounds>();
bounds.Center = Vector3.zero;
bounds.Size = new Vector3(400000f, 20000f, 400000f); // m
```

<!-- members -->

### m_Center

Inspector に出る中心です。ローカル空間の値(m)で、既定は (0, 0, 0) です。コードからは [Center](api:Omni.Logical.NavigationBounds.Center) で読み書きします。

### m_Size

Inspector に出る大きさです。ローカル空間の値(m)で、既定は (1, 1, 1) です。コードからは [Size](api:Omni.Logical.NavigationBounds.Size) で読み書きします。

### Center

この GameObject のローカル空間での、箱の中心(m)です。

### Size

ローカル空間での、箱の大きさ(m)です。負の値は無効として扱われます。

### TryGetNavigationLocalBounds

ローカル空間の箱(中心と大きさ)を返します。常に `true` を返し、値の確認はしません。Scene View の操作が、対象の大きさを知るために呼びます。
