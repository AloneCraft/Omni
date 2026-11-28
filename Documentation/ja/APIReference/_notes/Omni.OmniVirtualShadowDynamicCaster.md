---
description: "動く物・形が変わる物の影を、Virtual Shadows がすぐ描き直すための目印の Component です。"
---
`OmniVirtualShadowDynamicCaster` は、Virtual Shadows(仮想シャドウマップ)へ「この物は動く、または形が変わる」と知らせる Component です。

- Inspector の **Add Component** で、**Omni > Rendering > Virtual Shadows Dynamic Caster** から足します。影を落とす Renderer を持つ物(子の Renderer も対象)に付けます。1 つの GameObject に 1 つだけ付けられます。
- Virtual Shadows は、描いたページ(影の画像の区画)を使い回します。動く物の影は、その物の範囲に重なるページだけを描き直す必要があります。この Component を付けた物の範囲が動くと、前の範囲と今の範囲に重なるページがすぐ描き直されます。
- 付けていない動く物の影は、順番の描き直し(Feature の「描き直すページの数」)で、数秒遅れて追いつきます。
- 位置は同じで中身だけが変わる物(Mesh の作り直しなど)は、[MarkChanged](api:Omni.OmniVirtualShadowDynamicCaster.MarkChanged) を呼びます。
- 範囲は、Renderer の Logical のワールド座標から求めます。影を落とす設定(shadowCastingMode)は見ません。使い方の全体は [影](doc:guide.shadows) を見てください。

```csharp
using Omni;
using UnityEngine;

var caster = gameObject.AddComponent<OmniVirtualShadowDynamicCaster>();
// 子の Renderer を増やしたり減らしたりしたあと
caster.RefreshRenderers();
```

<!-- members -->

### MarkChanged

位置は同じでも、影の形が変わったことを知らせます(Mesh の作り直しなど)。影が、次のフレームで描き直されます。メインスレッドから呼びます。

### RefreshRenderers

子の Renderer が増えたり減ったりしたときに呼びます。子の Renderer(無効なものも含む)を集め直し、影も描き直されます。有効になったときに 1 回は自動で集めます。
