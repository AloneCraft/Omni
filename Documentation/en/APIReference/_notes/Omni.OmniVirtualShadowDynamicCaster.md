---
description: "A marker Component that makes Virtual Shadows redraw the shadows of moving or changing objects right away."
---
`OmniVirtualShadowDynamicCaster` is a Component that tells Virtual Shadows (virtual shadow maps) that "this object moves or changes shape".

- Add it from the Inspector: **Add Component** > **Omni > Rendering > Virtual Shadows Dynamic Caster**. Put it on an object that has shadow-casting Renderers (child Renderers are included). A GameObject can have only one.
- Virtual Shadows reuses the pages it has drawn (tiles of the shadow image). The shadow of a moving object needs only the pages that overlap its extent to be redrawn. When the extent of an object with this Component moves, the pages that overlap the previous and current extents are redrawn right away.
- The shadows of moving objects without this Component catch up a few seconds late, through the round-robin redraw (the Feature's "pages to redraw" setting).
- For an object whose position stays the same but whose contents change (for example, a rebuilt Mesh), call [MarkChanged](api:Omni.OmniVirtualShadowDynamicCaster.MarkChanged).
- The extent is calculated from the Renderers' Logical world coordinates. The shadow casting setting (shadowCastingMode) is not checked. For the overall usage, see [Shadows](doc:guide.shadows).

```csharp
using Omni;
using UnityEngine;

var caster = gameObject.AddComponent<OmniVirtualShadowDynamicCaster>();
// after adding or removing child Renderers
caster.RefreshRenderers();
```

<!-- members -->

### MarkChanged

Tells Virtual Shadows that the shape of the shadow changed even though the position did not (for example, a rebuilt Mesh). The shadow is redrawn on the next frame. Call it from the main thread.

### RefreshRenderers

Call it when child Renderers are added or removed. It collects the child Renderers again (including inactive ones) and the shadow is redrawn. It is also called once automatically when the Component is enabled.
