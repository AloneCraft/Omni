---
description: "Functions in the shared shader include (RadialWarp.hlsl) that hold the Radial mapping formulas."
---
`RadialWarp.hlsl` is the only place that holds the Radial mapping formulas. It does not use absolute world coordinates, the camera position or Unity's view matrix. Inputs and outputs are always **vectors relative to the mapping center**.

- **Before mapping** is Logical space (logical distance, in meters). **After mapping** is render space (Unity render distance units).
- A pre-mapping relative vector is passed as a **mantissa (`float3`) and a power-of-two exponent (`float`)**, as `mantissa * 2^exponent`, so that huge distances are never turned into a plain `float`.
- Some functions keep a distance as a `log2` value. For a pre-mapping distance *d*, that is log2 *d*, and for the View Scale *M*, it is `log2ViewScale`.
- There is only one mapping, *F*(*d*) = log2(1 + *d*·*M*). The `S` and `reserved` arguments of each function are kept only so callers keep their shape, and they are not read. `mode` says only whether to map (`OMNI_RADIAL_MODE_SMOOTHLOG`, 0) or not (`OMNI_RADIAL_MODE_IDENTITY`, -1).

For the definition of the formula and the forms that keep the numbers stable, see [The definition of the radial logarithmic mapping](doc:technical.radial-mapping).

<!-- members -->

### RadialMapLog2ScaledDistance

Maps **the log2 of a pre-mapping distance to a post-mapping distance**. The input `log2ScaledDistance` is log2(*d*·*M*), the value after the View Scale has been multiplied in. The return value is the post-mapping distance *F* = log2(1 + 2^`log2ScaledDistance`), a plain `float` (not a log2). `S`, `mode` and `reserved` are not read. It is computed in a form that does not overflow for large values.

### RadialUnmapLog2Distance

Converts **a post-mapping distance back to the log2 of a pre-mapping distance**. The input `mappedDistance` is the post-mapping distance *F*, and the return value is log2 of the Logical distance *d* (with *M* removed; it is returned as a log2, not as a plain distance).

If `mappedDistance` is 0 or less it returns -126. If `mode` is -1 (no mapping) it returns log2(`mappedDistance`). When *F* is greater than 24, single precision cannot tell 2^*F* - 1 from 2^*F*, so log2(2^*F* - 1) is treated as *F*.

### RadialUnmapDistance

Converts **a post-mapping distance back to the pre-mapping distance itself**. The input is the post-mapping distance *F* and the return value is the Logical distance *d* (in meters), a plain `float`. It raises 2 to the result of `RadialUnmapLog2Distance` after clamping the exponent to between -126 and 126, so extremely large or small distances stay within the range of a finite `float`.

### RadialMapRelativeExponent

Maps **a pre-mapping relative vector to a post-mapping relative vector**. The input is a relative vector from the mapping center in Logical space (before mapping), split into the mantissa `relativeMantissa` and the exponent `relativeExponent`. The return value is the relative vector in render space (after mapping), a plain `float3`. The direction is unchanged, and only the length becomes the post-mapping distance.

If the vector has length 0, it returns a zero vector. If `mode` is -1, it returns `relativeMantissa * 2^relativeExponent` without mapping. Do not pass absolute world coordinates.

### RadialUnmapRelativeExponent

Converts **a post-mapping relative vector back to a pre-mapping relative vector**, returned as mantissa and exponent. The input `mappedRelative` is a relative vector from the center in render space (after mapping). The output is a relative vector in Logical space (before mapping), split into `relativeMantissa` (a mantissa that carries the direction) and `relativeExponent` (the power-of-two exponent, the floor of the distance's log2). Unless it is zero, the mantissa has a length of at least 1 and less than 2.

If the input has length 0, the mantissa is a zero vector and the exponent is 0. It never creates a huge absolute `float`, so it is used to restore a position from the Scene depth in a Decal.

### RadialUnmapRelative

Converts **a post-mapping relative vector back to the pre-mapping relative vector itself**. The input is a relative vector in render space (after mapping), and the return value is a relative vector in Logical space (before mapping), a plain `float3` (the mantissa multiplied by the exponent). It multiplies in the exponent from `RadialUnmapRelativeExponent` after clamping it to between -126 and 126, so magnitudes above 2^126 or below 2^-126 are rounded into that range. If you can keep working with mantissa and exponent, use `RadialUnmapRelativeExponent` instead.

### RadialSampleRelativeExponent

**Maps a pre-mapping relative vector and also returns the local scales.** As with `RadialMapRelativeExponent`, the input is the mantissa and exponent of a pre-mapping relative vector. The returned `RadialMapSample` holds:

- `mappedRelative`: the post-mapping relative vector (render space).
- `direction`: the unit vector from the center to the point (the direction is the same before and after mapping).
- `log2Distance`: log2 of the pre-mapping distance *d* (Logical space).
- `log2TangentialScale` and `log2RadialScale`: log2 of the tangential and radial scales from before mapping to after mapping.

If the vector has length 0, `log2Distance` is -126 and everything else is 0. If `mode` is -1, the post-mapping relative vector is `mantissa * 2^exponent` and the log2 scales are 0 (a scale of 1).

### RadialAddExponentVectors

**Adds two vectors held as mantissa and exponent.** It does not map. Pass two vectors in the same space (both before mapping, for example). The result is also mantissa and exponent, aligned to the larger exponent. If one vector is zero, the other's exponent is used.

The right shift used to align to the larger exponent is limited to between 0 and -126, so a term that is far smaller can drop to 0.

### RadialApplyJacobianForward

**Transforms a pre-mapping tangent (direction) vector into a post-mapping vector.** The input `logicalDirection` is a tangent vector in pre-mapping Logical space. The return value is a vector after mapping (render space): the tangential and radial components are multiplied by the tangential and radial scales of `sample`. The length is not normalized.

The log2 of each scale is clamped to between -100 and 100 before it is turned into a power of two. If `sample.direction` is a zero vector, it returns the input unchanged.

### RadialApplyJacobianInverseTranspose

**Transforms a pre-mapping normal into a post-mapping normal.** The input `logicalNormal` is a normal in pre-mapping Logical space. The return value is the normal after mapping (render space), normalized to length 1. It applies the inverse transpose of the Jacobian, so the tangential component is multiplied by 1 / the tangential scale and the radial component by 1 / the radial scale.

If `sample.direction` is a zero vector, or the result has length 0, it returns the normalized input.
