---
description: "An Editor static class that sets up the URP APV (Adaptive Probe Volume) worldOffset and the Light Probe space on a display root in one step."
---
`OmniAdaptiveProbeVolumeSpaceAuthoring` is an Editor-only static class that sets up the URP APV (Adaptive Probe Volume) worldOffset and the Light Probe space of the same display root together. It accepts only a finite translation, which is what the URP APV offset can express.

- It does not save the Scene. Call it on the Editor main thread.
- It leaves the Light Probe settings to [OmniLightProbeSpaceAuthoring](api:Omni.Editor.BatchRendering.OmniLightProbeSpaceAuthoring). For usage, see [Light Probes](doc:guide.light-probes).

<!-- members -->

### TryEnsureContract

Sets up the display root shared by legacy Light Probes and APV. It aligns the dedicated Volume to global, weight 1, blend distance 0, and a dedicated priority (applied after the overrides of other Volumes), and sets up the Light Probe space too. Returns `true` when set up. The Scene is marked dirty but not saved. When `recordUndo` is `true`, everything is grouped into one Undo step. It returns `false` with `reason` in these cases: the display root is `null`, it is an asset, an unloaded Scene, or a preview Scene, the display root is inactive, the baked root is in another Scene, the display root and baked root differ in rotation or scale, another active APV space exists in a loaded Scene (the APV worldOffset is one per Camera), or the display root already has a Volume.
