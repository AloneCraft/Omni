---
description: "The public entry points that write the values Radial drawing needs into a per-object MaterialPropertyBlock."
---
`RadialGlobalRenderSystem` is the central static class of Omni's Radial drawing, and most of it is internal. The only public members are two methods that an external drawing path uses to write per-object values at each draw.

Take the per-object transform from [DrawTransform](api:Omni.Rendering.Radial.DrawTransform) and the camera values from `GpuFrame` on [ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot), then attach the `MaterialPropertyBlock` you wrote to the draw. For the full procedure, see [Connecting your own GPU drawing](doc:developer.external-draw-paths).

<!-- members -->

### WriteRadialTransformParameters

Writes the per-object transform (`DrawTransform`) to a `MaterialPropertyBlock`. It writes the mantissa and exponent of the pre-mapping relative position and basis, the normal basis, and the fields for the previous frame's values.

It does nothing if `block` is `null`. It writes the current value into the previous-frame fields and does not mark that a previous frame exists. It also resets the rigid anchor to off and the label to visible. If you call `block.Clear()` before each write, no values from the previous draw remain.

### WriteGpuFrameParameters

Writes the camera's GPU values (`GpuFrame`) to a `MaterialPropertyBlock`. These are the same values drawing uses, relative to the mapping center. It does nothing if `block` is `null`.

It was first made public for the Editor's self-centered Radial GPU picking and for verification captures. Pass the finite value fixed by the latest render (`ViewSnapshot.GpuFrame`) as `frame`.
