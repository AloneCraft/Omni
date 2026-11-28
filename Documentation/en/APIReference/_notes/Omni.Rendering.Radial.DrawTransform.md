---
description: "A temporary display transform of one object, as seen from one Radial camera."
---
`DrawTransform` holds an object's position relative to the mapping center and the object's basis (rotation, scale and shear), split into a **mantissa and a power-of-two exponent**. Both the position and the basis are Logical-space values (before mapping), and no huge absolute `float` coordinate is created.

It is not a Component and is not saved in a Scene or Prefab. Once you have created one, write it to a `MaterialPropertyBlock` with [RadialGlobalRenderSystem.WriteRadialTransformParameters](api:Omni.RadialGlobalRenderSystem) and hand it to the shader. For usage on an external drawing path, see [Connecting your own GPU drawing](doc:developer.external-draw-paths).

<!-- members -->

### TryCreate(global::UnityEngine.Transform, global::UnityEngine.Transform, out Omni.Rendering.Radial.DrawTransform)

Creates a `DrawTransform` from the mapping center's Transform and the target's Transform. Both Transforms are resolved to a Logical-space pose ([RenderPose](api:Omni.Logical.RenderPose)), the difference of the positions is taken, and the result is split into mantissa and exponent.

It returns `false`, and `result` is `default`, if either Transform is `null`, if a pose cannot be resolved, or if the values do not fit in finite `float` values.

### TryCreate(in Omni.Logical.Position3, in Omni.Logical.RenderPose, out Omni.Rendering.Radial.DrawTransform)

Creates a `DrawTransform` from the mapping center (a Logical position) and an already resolved object pose. Pass `WarpCenter` of [ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot) as the center. This is the entry point that lets the GPU drawing itself, the finite display proxy and a custom selection outline reuse the same pose.

It returns `false`, and `result` is `default`, if the position difference or the basis does not fit in finite `float` values. The value of `pose.PrecisionGuaranteed` is carried into the result unchanged.
