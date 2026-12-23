---
description: "Camera-relative GPU values a shader uses to resolve the mapping and the eye position."
---
`GpuFrame` bundles one camera's mapping settings with its eye position and orientation. Every field is a finite `float`. Read it from `GpuFrame` on [ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot), and write it to a `MaterialPropertyBlock` with [RadialGlobalRenderSystem.WriteGpuFrameParameters](api:Omni.RadialGlobalRenderSystem).

The eye position is not a huge absolute coordinate. It is the position relative to the mapping center, split into a **mantissa and a power-of-two exponent** (`EyeRelative` and `EyeRelativeExponent`). For the mapping formula, see [The Radial mapping](doc:technical.radial-mapping).

<!-- members -->

### Mode

Whether to map. `0` means map (Smooth Log), and `-1` means do not map.

### Log2ViewScale

The base-2 logarithm of the View Scale *M* (log2 *M*). *M* itself can be huge, so it is passed as a logarithm.

### EyeRelative

The mantissa of the eye's position relative to the mapping center. The actual position is `EyeRelative.xyz * 2^EyeRelativeExponent` (Logical space, before mapping). When `w` is 1 it represents the pre-mapping display remainder of a self-centered Orbit, and when it is 0 it is the eye of a normal observer camera.

### EyeRelativeExponent

The power-of-two exponent applied to `EyeRelative`.

### ViewRow0

Row 0 of the view matrix without position (rotation only).

### ViewRow1

Row 1 of the view matrix without position (rotation only).

### ViewRow2

Row 2 of the view matrix without position (rotation only).

### IsFinite

`true` if every value is finite. When it is `false`, BRG falls back to showing everything.

### IsUsable

A constructed frame with finite values can be used for the shell check. For default or non-finite frames, BRG falls back to showing everything.

### GpuFrame

Creates a `GpuFrame` from seven values. Normally you use the value Omni created, so you rarely need to create one. Non-finite values are accepted, but then `IsFinite` is `false` and BRG falls back to showing everything.
