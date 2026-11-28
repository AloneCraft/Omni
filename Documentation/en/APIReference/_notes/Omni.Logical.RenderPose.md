---
description: "An object's world pose for rendering, held in Logical coordinates (position and basis)."
---
`RenderPose` holds an object's Logical world position (`Position`) and a basis (`Basis`, object to logical) that includes rotation, non-uniform scale and shear. Only the position and the basis are the source of truth, and no floating-point residue is kept. `PrecisionGuaranteed` says whether the pose could be resolved starting from a `LogicalTransform`.

To create one from Logical values, use `TryCreate`. On an external drawing path, pass the resulting pose to [DrawTransform](api:Omni.Rendering.Radial.DrawTransform).

<!-- members -->

### TryCreate

Creates a `RenderPose` from a Logical position and basis. If all nine components of the basis are 0 (a degenerate basis), it returns `false` and `pose` is `default`. Otherwise it succeeds, and it does not check the range of the position.

`precisionGuaranteed` is stored unchanged in `PrecisionGuaranteed` of the result. Pass `true` if you manage the position and basis yourself as Logical values.
