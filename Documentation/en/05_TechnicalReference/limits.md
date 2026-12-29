---
id: technical.limits
status: draft
description: The ranges of values Omni can handle (Logical fixed point, GPU float exponents), the limits on projection near and far, and geometric limits such as large triangles, huge spheres, and distant VFX and lights, listed with the implementation constants they rest on.
translationOf: 4fc383dc796e7094
---
# Numerical and geometric limits

This page lists the ranges of values Omni can handle and the conditions where things start to break down, based on implementation constants and observations that were checked. The conditions that stop are in [The fail-closed policy](fail-closed.md). Most of this page covers limits where the picture breaks down without stopping.

## Key points

- The source of truth for position (Logical, unmapped) represents up to about $\pm 3.96\times10^{28}$ m in steps of $1.26\times10^{-29}$ m. A calculation that would overflow is not silently rounded; APIs whose names start with `Try` return a failure.
- The GPU computes in single-precision `float`, so powers-of-two exponents are clamped to the range $\pm 126$ to keep values finite. Huge absolute coordinates are never made `float`; only the difference from the camera is passed.
- The main geometric limits are large triangles that span the range where the mapping bends strongly (beyond about $1/M$ in logical distance), and the shape of huge spheres at the scale of Jupiter and Saturn.

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=limits" title="Where the limits are" loading="lazy" height="360"></iframe>

If the figure does not appear, [open the interactive figure on its own](../../Shared/Interactive/api-map/index.html?area=limits).

## Symbols

| Symbol | Meaning | Unit |
| --- | --- | --- |
| $M$ | View Scale | Unity distance units ÷ m |
| $d$ | Distance from the center of the mapping (logical space, unmapped) | m |
| $F$ | Mapped distance (render space) | Unity distance units |
| $n_{hw},\ f_{hw}$ | Hardware near and far while drawing (render space) | Unity distance units |
| ulp | The smallest step a `float` of that size can represent | m |

## Definition

### Numeric ranges

| Item | Value | Basis |
| --- | --- | --- |
| Logical positions and lengths (`Scalar`) | Q95.96 fixed point, 192 bits. The range is about $\pm 2^{95} \approx \pm 3.96\times10^{28}$ m | `Precision.IntegerBits` (95), `Precision.FractionalBits` (96) |
| Step of a Logical position | $2^{-96} \approx 1.26\times10^{-29}$ m | Same as above |
| Components of a Logical rotation (`RotationScalar`) | Q1.126, 128 bits | `Precision.RotationFractionalBits` (126) |
| Handling of overflow | It never silently wraps around or silently rounds. For calculations that can overflow, `Scalar.TryAdd`, `Scalar.TryMultiply` and others return `false` | The comment on `Scalar` |
| The range where the Unity Transform is placed exactly as the source of truth (safe zone) | 10,000 m from the origin. Outside it, the Unity Transform is a display copy (proxy) | `PhysicalSafety.DefaultLimit` |
| `float` step at the edge of the safe zone | About 1 mm at 10⁴ m, about 7.8 mm at 10⁵ m, about 6.3 cm at 10⁶ m | The same comment |

A detailed comparison of precision is in [Logical numbers and precision](logical-numbers.md).

### Limits from GPU float

| Item | Value | Where |
| --- | --- | --- |
| The exponent $y$ when forming $2^{y}$ | Clamped to $-126 \ldots 126$ | `RadialExp2Finite` |
| The $\log_2$ of a scale factor when it is turned into a real number | Clamped to $-100 \ldots 100$ | `RadialDifferentialScale` |
| $\log_2 d$ when the distance is 0 | Taken as $-126$ | `RadialUnmapLog2Distance`, `RadialSampleRelativeExponent` |
| The point where the inverse can no longer tell $2^{F}-1$ from $2^{F}$ | For $F > 24$, $\log_2(2^{F}-1)$ is taken to be $F$ | `RadialUnmapLog2Distance` |

These are limits that keep intermediate values finite, and they do not change the definition of the mapping ([The radial logarithmic mapping](radial-mapping.md)). Even at the Logical upper limit ($2^{95}$ m), the mapped distance is 95 when $M = 1$, which a `float` represents well enough.

### Projection limits

| Item | Value | Reason | Where |
| --- | --- | --- | --- |
| $f_{hw} / n_{hw}$ for culling and projection | At most $2^{20}$ (1,048,576). If it is exceeded, the near is kept and the far is shortened | When the ratio is large, a component of the projection matrix rounds to −1 and the frustum breaks | `RadialProjectionContract.MaxSafeCullingFarNearRatio` |
| The ratio used only to light distant Point / Spot Lights | At most $2^{22}$ (4,194,304) | Relaxed only for a far that the light needs | `RadialProjectionContract.MaxSafeLightFarNearRatio` |
| The absolute upper limit when widening the far | 10⁶ m | Keeps it within the range where depth precision does not break | `MaxFarClipPlane` in `RadialGlobalRenderSystem` |

Objects are drawn inside the far by the mapping, so shortening the far does not change how they look. The far becomes insufficient for lights that have a physical range (see "Lights" below).

### Large triangles

In the method that maps per vertex, the edges of a triangle stay straight after the mapping. If one triangle spans the range where the mapping bends strongly (beyond about $1/M$ in logical distance), the middle of the face deviates from the true mapping ([Vertex transform and large triangles](vertex-transform.md)).

| Condition | What happens | Observation and basis |
| --- | --- | --- |
| A floor made from Unity's standard Plane scaled 50 times (one triangle is about 50 m) | Coverage and depth break, and it covers nearby objects. Sometimes nothing is shown | Verification Scene `D04_HugeFloorLimit`. When the floor was split into 200×200, it gave the same picture as standard |
| With logarithmic depth interpolation, a 500 km segment is drawn as a strip of triangles, and the camera is directly beside the middle of the segment | At a segment of 200 km or more, depth breaks and it is drawn over nearer objects (it is correct at 50 km or less) | EarthToMoon observation (2026-11-13). The `float` digits for the position interpolated inside a pixel are not enough |

In environments where the face-plane method (building depth from the intersection of the face plane and the view ray) can be used (those with DXC and barycentrics, such as Direct3D 12), the depth of a long triangle can be built correctly. In the check made in Edit Mode on 2026-11-13 (verification Scene `D06_FacePlanePrecisionLimit`, Scene BRG on Direct3D 12), there were the following limits.

| Shape | Result |
| --- | --- |
| A pillar made by stretching a small Mesh with a Logical scale. Length up to 10²¹ m | Draws correctly |
| The same pillar with a length of 10²⁴ m or more | Becomes a thin line, or is not drawn |
| A Mesh whose vertices are offset 10⁸ m or more from the Mesh origin | The thickness collapses at the `float` step. Do not bake a faraway position into the Mesh; place it with a Logical position |
| A tilted pillar with a length of 10⁹ m or more | Coverage breaks when approached and covers a wide part of the screen. The positions of edges joining distant vertices are off by "length × about 6×10⁻⁸". Split it |

Missing coverage near the viewpoint is made up by the CPU when you attach [OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md). By default, for triangles whose edge exceeds 10⁵ m (`LongEdge`), the part inside a box centered on the viewpoint with a side of 2 × 10⁵ m (twice `Reach`) is cut out, up to 65,536 triangles (`MaxTriangles`).

### Huge spheres

When you approach a huge sphere at the scale of Jupiter or Saturn, the sphere looks angular like a box. This is because the ratio of the mapping's scale along depth to its scale sideways changes greatly with distance, and the method that maps per vertex cannot avoid it. Another method that keeps the shape is not adopted, because the spacing between independent spheres would shift. There is no established workaround.

### Distant VFX and lights

| Target | Limit | Where |
| --- | --- | --- |
| A VFX far from the origin (outside the safe zone) | Up to 32 can be handled at once. The 33rd and later are not supported. The VFX GameObject itself needs a Logical Transform (a parent alone is not enough). Calculations that use Unity coordinates, such as World-space gravity, and directions that face the camera position do not match | `Capacity` (32) of `RadialVfxAnchorTable` |
| A distant Point / Spot Light beyond the far upper limit, with the camera inside the light's range | It is shown as a directional light only while drawing. At a point $r$ from the camera, the direction error is about $r/d$ and the intensity error is about $2r/d$ ($d$ is the distance to the light) | `RadialLightPresentation` |
| A distant Point / Spot Light with the camera outside the light's range, lighting only faraway objects | It does not light (a check reports it) | Same as above |

### Shader variants

| Item | Limit | Where |
| --- | ---: | --- |
| Variants per Pass and stage of one shader | 65,536 | `OmniShaderVariantBudget.PerStageLimit` |
| Total variants of the whole build | 500,000 | `OmniShaderVariantBudget.TotalLimit` |

A Player Build that uses logarithmic stops if these are exceeded. URP keeps variants for the union of the URP assets of all quality levels of the build target.

### Editor operations

| Item | Value | Where |
| --- | --- | --- |
| The number of vertices up to which Omni's selection outline is drawn directly from the original Mesh | Up to 20,000 (above that, a simplified Mesh is drawn) | `HighDensityVertexLimit` in `OmniSelectionOutline` |
| The number of vertices tested against triangles in flight that does not pass through the faces of the selected object | Up to 200,000 (above that, it is limited by a bounding sphere) | `SurfaceHitMaxVertices` in `OmniApproachDriver` |

## Implementation formulas

The forms that keep numeric ranges (mantissa and exponent, computing in $\log_2$) are in "The forms the implementation evaluates" in [The radial logarithmic mapping](radial-mapping.md). The limit on the projection ratio is the following formula.

$$
\frac{f_{hw}}{n_{hw}} \le 2^{20} \quad\Rightarrow\quad f_{hw} \leftarrow \min\!\left(f_{hw},\ 2^{20}\, n_{hw}\right)
$$

Multiplying the near and the far by the same factor does not change the ratio, so the only way to reduce the ratio is to shorten the far. The near is not moved, in order to protect the logical near.

## Limits

- Many of the values above are observations in the environment that was checked (Windows, Direct3D 12, Unity 6000.6.8f1) or implementation constants. That Unity version is earlier than the currently supported one (6000.7.1f1). The values at which things start to break down with other Graphics APIs have not been checked.
- The observed values for large triangles are for a particular Scene and camera position. The limit changes with the distance from the camera and the shape of the triangle.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| GPU exponent and scale limits, the boundary of the inverse | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | `RadialExp2Finite`, `RadialDifferentialScale`, `RadialUnmapLog2Distance`, `RadialSampleRelativeExponent` |
| The Logical range and handling of overflow | `Assets/Omni/Core/Runtime/Logical/Scalar.cs` | The class comment, `MaxValue`, `TryAdd` and others |
| Bit counts | `Assets/Omni/Core/Runtime/Logical/Precision.cs` | `IntegerBits`, `FractionalBits`, `RotationFractionalBits` |
| Safe zone | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit` (10000) |
| Far-to-near ratio | `Assets/Omni/Core/Runtime/RadialProjectionContract.cs` | `MaxSafeCullingFarNearRatio`, `MaxSafeLightFarNearRatio` |
| Absolute upper limit of the far | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `MaxFarClipPlane` |
| Cutting out long triangles | `Assets/Omni/Core/Runtime/Render/OmniNearPatch.cs` | `LongEdge`, `Reach`, `MaxTriangles` |
| The table for distant VFX | `Assets/Omni/Core/Runtime/Render/RadialVfxAnchorTable.cs` | `Capacity` |
| Large faces, very long objects, huge spheres | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | Items 4 and 5 |
| The observation that long segments break down under logarithmic depth interpolation, and the error for distant lights | `DevelopmentDocs/CurrentWork.md` | RADIAL-LONG-TRIANGLE-DEPTH-001, LIGHT-FAR-001 |
| Variant limits | `Assets/Omni/Core/Editor/Build/OmniShaderBuildPolicy.cs` | `PerStageLimit`, `TotalLimit` |

## Related

- [The radial logarithmic mapping](radial-mapping.md): the mapping and the formulas that keep numbers stable
- [Logical numbers and precision](logical-numbers.md): the range and resolution of fixed point
- [Vertex transform and large triangles](vertex-transform.md): face-plane method, logarithmic depth interpolation, near-patch extraction
- [View Scale, near and far](view-scale-and-clipping.md): how the near and far are decided
- [The fail-closed policy](fail-closed.md): the stopping conditions
