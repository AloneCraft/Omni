---
description: "Exposes the Radial view state (ViewSnapshot) created for each camera render."
---
`RadialViewRegistry` is a static class that looks up the `ViewSnapshot` Omni published during render preparation, by view ID. An external drawing path reads the rendering camera's mapping center and GPU values from here. For usage, see [Connecting your own GPU drawing](doc:developer.external-draw-paths). `TryGetCurrent` is the only public API.

<!-- members -->

### TryGetCurrent(EntityId, out Omni.Rendering.Radial.ViewSnapshot)

Gets the [ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot) of that view, published in the current Unity frame. `snapshot` is valid only when the result is `true`.

It returns `false`, and `snapshot` is `default`, if `viewId` is `EntityId.None`, if nothing has been published yet, or if only a value from an earlier frame exists. When it returns `false`, skip drawing for that frame and wait (BRG falls back to showing everything). Pass the camera's `GetEntityId()`, or `context.viewID.GetEntityId()` from a BRG callback, as `viewId`.
