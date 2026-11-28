---
description: "A marker Component that turns on Virtual Shadows in this Scene even when it is off by default."
---
`OmniVirtualShadowsSceneSwitch` is a marker that turns on Virtual Shadows (virtual shadow maps) for Renderers in the Scene that contains it. Even if the default of OmniVirtualShadowsFeature is off, Virtual Shadows is used while at least one enabled Component exists.

- Add it from the Inspector: **Add Component** > **Omni > Rendering > Virtual Shadows Scene Switch**. A GameObject can have only one.
- To use Virtual Shadows in every Scene, turn on the Feature's "use in all Scenes" setting instead of adding this Component.
- It has no settings. The Feature only looks at how many enabled Components exist. For the overall usage, see [Shadows](doc:guide.shadows).

<!-- members -->

### ActiveCount

The number of Components that are enabled now. The Feature checks whether it is 1 or more. It goes up by 1 when a Component is enabled and down by 1 when one is disabled (it never goes below 0).
