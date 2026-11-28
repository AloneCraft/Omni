---
description: "An Editor static class that sets up the Light Probe space on a display root in one step."
---
`OmniLightProbeSpaceAuthoring` is an Editor-only static class that sets up the Light Probe space on a display root (the GameObject that maps the physical bake space to the display space). It adds `OmniLightProbeSpaceRequirement` and `OmniLightProbeSpace` to the same GameObject and keeps their settings aligned.

- It does not save the Scene and does not request a BRG rebuild. It leaves updates to the Space's own change notification.
- Call it on the Editor main thread. For using Light Probes, see [Light Probes](doc:guide.light-probes).

<!-- members -->

### TryEnsureContract

Adds `OmniLightProbeSpaceRequirement` and `OmniLightProbeSpace` to `displayRoot` and aligns the root of the baked space (`expectedBakedSpaceRoot`). Use `null` for `expectedBakedSpaceRoot` when you baked at the Unity world origin. Set `recordUndo` to `true` for confirmed Editor operations and `false` for generators. Returns `true` when set up. `changed` becomes `true` when it made a change that should be saved to the Scene, and the Scene is marked dirty (it is not saved). Returns `false` with `reason` when it cannot set up: the display root is `null`, it is an asset or an unloaded Scene, it is in a preview Scene, the baked root is in another Scene, or the root cannot be mapped to a finite space.
