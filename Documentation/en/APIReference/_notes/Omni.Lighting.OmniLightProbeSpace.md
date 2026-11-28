---
description: "A component that maps a display root moved for display to the Light Probe space baked near the origin."
---
Add `OmniLightProbeSpace` to a root that you move for display after baking. Renderers drawn by Scene BRG use the position in the baked space, not the display position, for Light Probe interpolation. That position is converted by the `OmniLightProbeSpace` on the renderer's parent.

- Local coordinates under the display root are read as coordinates under Baked Space Root. Translation, rotation and scale can be mapped.
- The interpolation position is the renderer's origin. If the renderer has a `probeAnchor`, its position is used without conversion.
- The Legacy path (rendering without Scene BRG) does not apply this conversion.
- Validate in the Inspector checks whether the scene's interpolation positions are within the range of the baked probes. Validate does not change the scene.

For setup steps, automatic diagnosis and build checks, see [Lighting spaces](doc:guide.light-probes). To store in the scene that a mapping is required, also add [OmniLightProbeSpaceRequirement](api:Omni.Lighting.OmniLightProbeSpaceRequirement).

<!-- members -->

### bakedSpaceRoot

The root used when the Light Probes were baked. Leave it empty if you baked at Unity's world origin.

### LightProbeSpaceChanged

A static event raised when any `OmniLightProbeSpace` is enabled or disabled, when a value changes in the Inspector, and when `Configure` changes the root. Scene BRG recomputes the Light Probe positions in response.

### BakedSpaceRoot

The root of the baked space. `null` means Unity's world origin.

### Configure

Sets the root of the baked space. `null` means Unity's world origin. Raises `LightProbeSpaceChanged` only when the value changes. Not recorded in Undo.

### TryToBakedPosition

Converts a world position in display space to the position in the space where the Light Probes were baked. It converts the position to this GameObject's local coordinates, then back to world as coordinates under `BakedSpaceRoot`. Returns `false` if the input or the result is not finite.
