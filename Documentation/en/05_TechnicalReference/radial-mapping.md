---
id: technical.radial-mapping
status: verified
description: "The mapping F(d) = log2(1 + d·M) used by Omni's logarithmic rendering (Radial): its definition, inverse, direction-preserving property, local scale factors, and the numerically stable forms the implementation evaluates."
verified:
  commit: f71de82f4
  date: 2026-11-28
  method: Every formula, constant and function name was checked against the files listed under Sources. The numerical examples were computed from the same formula in double precision. No numerical comparison with GPU output was made.
translationOf: dbeb48073592233a
---
# The radial logarithmic mapping

Omni's logarithmic rendering (called Radial in the code) **keeps the direction from the center of the mapping and maps only the distance, logarithmically**. This page defines that mapping mathematically and shows the form in which the implementation evaluates it.

For an explanation without formulas, read [Radial logarithmic rendering, intuitively](../00_Overview/radial-log-rendering.md).

## Key points

- There is exactly one mapping: $F(d) = \log_2(1 + d\,M)$. There are no settings for choosing a curve type or a linear range.
- The only adjustable quantity is the View Scale $M$. The curve starts to bend where the logical distance is about $1/M$.
- Close to the center the mapping approaches a uniform magnification (by $M/\ln 2$); far away, every doubling of the distance adds 1 to the render distance.

## Symbols

| Symbol | Meaning | Unit |
| --- | --- | --- |
| $\mathbf{p}$ | Position of a point relative to the center of the mapping (logical space, unmapped) | m |
| $d$ | Distance from the center. $d = \lVert \mathbf{p} \rVert$ | m |
| $\hat{\mathbf{u}}$ | Direction from the center to the point. $\hat{\mathbf{u}} = \mathbf{p} / d$ | none |
| $M$ | View Scale. $M = \text{Camera near} \div \text{logical near}$ | Unity distance units ÷ m |
| $F(d)$ | Mapped distance (render space) | Unity distance units |
| $\mathbf{p}'$ | Mapped relative position (render space, mapped) | Unity distance units |

The **center of the mapping** is normally the position of the camera that is rendering. When a world mapped around one camera is viewed from somewhere else, as with the observer camera ([RadialObserverRig](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md)), the center and the eye are at different positions. In both cases the distance $d$ is measured from the center.

## Definition

$$
\mathbf{p}' = \hat{\mathbf{u}}\,F(d), \qquad F(d) = \log_2\!\left(1 + d\,M\right)
$$

- Both the input and the output are **vectors relative to the center**. Absolute coordinates never appear in the formula.
- $M$ multiplies the distance **before** it enters the mapping; it is not applied to the result afterwards. So raising $M$ also brings the bend distance $1/M$ closer.
- When $d = 0$, $\mathbf{p}' = \mathbf{0}$.

![The curve of the mapping F(d) for M = 1. The horizontal axis is the distance d on a logarithmic scale and the vertical axis is F(d). The curve bends near d = 1 m, approaching F ≈ d / ln 2 on the left and F ≈ log2 d on the right.](../../Shared/Diagrams/radial-mapping-curve.svg)

### Shape near and far

| Range | Approximation | Appearance |
| --- | --- | --- |
| $d\,M \ll 1$ (near) | $F(d) \approx d\,M / \ln 2$ | Uniform magnification; shapes are unchanged |
| $d\,M \gg 1$ (far) | $F(d) \approx \log_2(d\,M)$ | Every doubling of the distance adds 1 to the render distance |

Even with $M = 1$ the mapping is not the identity. The slope near the origin is $1/\ln 2 \approx 1.4427$.

## Inverse

This gives the logical distance $d$ from a render distance $F$. It is used when decals reconstruct a position from the scene depth, and when computing culling ranges and the values shown in the Inspector.

$$
d = \frac{2^{F} - 1}{M}, \qquad \mathbf{p} = \hat{\mathbf{u}}'\,d \quad \left(\hat{\mathbf{u}}' = \mathbf{p}' / \lVert \mathbf{p}' \rVert\right)
$$

The mapping does not change the direction, so $\hat{\mathbf{u}}' = \hat{\mathbf{u}}$.

## Direction is preserved

$\mathbf{p}'$ points in the same direction as $\mathbf{p}$. Therefore, when the camera is at the center, **every point lands on the same place on the screen**. Only the depth changes.

It follows that:

- Silhouettes, occlusion order and on-screen sizes under perspective projection are the same before and after the mapping.
- The side planes of the camera frustum (top, bottom, left, right) pass through the center, so they remain the same planes after the mapping. Only the near and far surfaces change ([View Scale, near and far](view-scale-and-clipping.md)).
- Seen from a position away from the center, the world looks compressed. This is what the observer camera shows.

### See it in 3D

The left side is what the eye sees; the right side is the same world seen from outside. Switching between "Mapped (Omni)" and "Unmapped (standard)" does not change the left picture. Only the shape of the world on the right changes.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="The same from the eye, compressed from outside" loading="lazy" height="820"></iframe>

If the tool does not appear, [open the 3D tool on its own](../../Shared/Interactive/radial-world-explorer/index.html).

## Local scale factors

A small region around a point is stretched by a different factor in each direction. The mapping is rotationally symmetric about the center, so there are only two factors.

| Direction | Factor | Meaning |
| --- | --- | --- |
| Tangential (perpendicular to the direction to the center) | $s_t = \dfrac{F(d)}{d}$ | Corresponds to screen width and height |
| Radial (along the direction to the center) | $s_r = F'(d) = \dfrac{M}{\ln 2\,(1 + d\,M)}$ | Corresponds to depth |

The Jacobian multiplies the radial component by $s_r$ and the tangential component by $s_t$.

$$
J = s_r\,\hat{\mathbf{u}}\hat{\mathbf{u}}^{\mathsf T} + s_t\left(I - \hat{\mathbf{u}}\hat{\mathbf{u}}^{\mathsf T}\right)
$$

- Tangent vectors are transformed by $J$.
- Normals are transformed by the inverse transpose of $J$ and then normalized: the radial component is multiplied by $1/s_r$ and the tangential component by $1/s_t$.
- In the limit at the origin $s_t = s_r = M/\ln 2$, and the mapping is a uniform magnification.
- Far away, $s_r$ shrinks faster than $s_t$. The ratio $s_t / s_r$ grows like $\ln(d\,M)$, so objects become thinner along the depth direction. With $M = 1$ the ratio is about 6.9 at 1 km and about 36.8 at one light year.
- An object that covers a wide angle as seen from the eye does not only become thin; it also bends, because a spherical surface centered on the eye is still a spherical surface centered on the eye after the mapping. For a distant sphere with angular radius $\theta$, the near side approaches a spherical surface of radius $F$, and the rim comes closer to the eye than the center by about $F(1 - \cos\theta)$. The result is a dish whose hollow side faces the eye.

Lighting is computed at the unmapped position, not at the mapped position ([The space lighting is evaluated in](lighting-space.md)).

## The forms the implementation evaluates

The formulas so far are the mathematical definition. The implementation evaluates the same functions in a form that **does not break numerically**. Logical distances can span from $10^{-29}$ m to $10^{28}$ m, so forming $d\,M$ or $2^{F}$ directly as single-precision numbers would overflow or lose digits.

### Form of the input

The relative position is passed to the GPU split into a **mantissa and a power-of-two exponent**.

$$
\mathbf{p} = \mathbf{m} \cdot 2^{e}, \qquad \log_2 d = \log_2 \lVert \mathbf{m} \rVert + e
$$

$M$ is not passed as a real number either; only $\log_2 M$ is. The quantity that enters the mapping is a single number:

$$
x = \log_2(d\,M) = \log_2 d + \log_2 M
$$

### Mapping

$$
F = \log_2\!\left(1 + 2^{x}\right) = \max(x, 0) + \log_2\!\left(1 + 2^{-\lvert x \rvert}\right)
$$

In the right-hand form $2^{-\lvert x \rvert}$ is never greater than 1, so nothing overflows whether $x$ is large or small. The C# implementation evaluates $\ln(1 + y)$ with a series when $2^{-\lvert x \rvert}$ is below 0.01, so that the sum $1 + y$ is never formed.

### Inverse

$$
\log_2 d = \log_2\!\left(2^{F} - 1\right) - \log_2 M
$$

- When $F > 24$, the GPU implementation takes $\log_2(2^{F} - 1)$ to be $F$, because single precision cannot tell $2^{F} - 1$ from $2^{F}$. The C# implementation uses $F + \log_2(1 - 2^{-F})$.
- When $F$ is small ($F \ln 2 < 0.001$), the C# implementation evaluates $2^{F} - 1$ with a series.
- The result is returned as $\log_2 d$ so that later stages can keep working with a mantissa and an exponent.

### Scale factors

The scale factors are also computed as base-2 logarithms.

$$
\log_2 s_t = \log_2 F - \log_2 d, \qquad \log_2 s_r = \log_2 M - \log_2(\ln 2) - \log_2\!\left(1 + 2^{x}\right)
$$

### Limits that keep values finite

| Limit | Value | Where |
| --- | --- | --- |
| The exponent $y$ when forming $2^{y}$ | Clamped to $-126 \ldots 126$ | `RadialExp2Finite` |
| The $\log_2$ of a scale factor when it is turned into a real number | Clamped to $-100 \ldots 100$ | `RadialDifferentialScale` |
| $\log_2 d$ when the distance is 0 | Taken as $-126$ | `RadialUnmapLog2Distance`, `RadialSampleRelativeExponent` |

These are guards that keep intermediate values finite. They do not change the definition of the mapping.

## When nothing is mapped

In the following cases Omni does not apply the mapping and renders with the relative position as it is ($\mathbf{p}' = \mathbf{p}$).

- A camera for which logarithmic rendering is disabled
- A camera without a `RadialCamera`
- An orthographic camera

Shaders receive a value that says whether to map. `OMNI_RADIAL_MODE_SMOOTHLOG` (0) means map, and `OMNI_RADIAL_MODE_IDENTITY` (−1) means do not map ([Public defines](../APIReference/ShaderKeywords/defines.md)).

## Numerical examples

Values for $M = 1$, computed from the definition above in double precision.

| Logical distance $d$ | Landmark | Render distance $F(d)$ | $s_t = F/d$ | $s_r = F'(d)$ |
| --- | --- | ---: | ---: | ---: |
| $10^{-3}$ m | 1 mm | 0.0014 | 1.44 | 1.44 |
| $1$ m | | 1.0000 | 1.00 | 0.721 |
| $10^{3}$ m | 1 km | 9.9672 | $9.97\times10^{-3}$ | $1.44\times10^{-3}$ |
| $6.371\times10^{6}$ m | Radius of the Earth | 22.603 | $3.55\times10^{-6}$ | $2.26\times10^{-7}$ |
| $3.844\times10^{8}$ m | Earth to the Moon | 28.518 | $7.42\times10^{-8}$ | $3.75\times10^{-9}$ |
| $1.496\times10^{11}$ m | 1 astronomical unit | 37.122 | $2.48\times10^{-10}$ | $9.64\times10^{-12}$ |
| $9.461\times10^{15}$ m | 1 light year | 53.071 | $5.61\times10^{-15}$ | $1.53\times10^{-16}$ |
| $4.4\times10^{26}$ m | Radius of the observable universe | 88.508 | $2.01\times10^{-25}$ | $3.28\times10^{-27}$ |
| $2^{95}$ m | Upper limit of Logical coordinates | 95.000 | $2.40\times10^{-27}$ | $3.64\times10^{-29}$ |

Even the largest distance Logical coordinates can represent ($2^{95}$ m, about $3.96\times10^{28}$ m) maps to a render distance of 95 when $M = 1$. Multiplying $M$ by $2^{k}$ adds about $k$ to the render distance of far objects.

## Try it

Move $d$ to see how the render distance and the sideways and depth scale factors change. The figure shows the case $M = 1$.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-mapping-explorer/index.html" title="Radial mapping explorer" loading="lazy" height="760"></iframe>

If the tool does not appear, [open it on its own](../../Shared/Interactive/radial-mapping-explorer/index.html).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The mapping formula; inputs are vectors relative to the center | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | The header comment, `RadialMapLog2ScaledDistance`, `RadialLog2OnePlusPowerOfTwo` |
| Mantissa and exponent input, direction preservation, scale factors | Same file | `RadialSampleRelativeExponent`, `RadialMapRelativeExponent` |
| Inverse | Same file | `RadialUnmapLog2Distance`, `RadialUnmapRelativeExponent` |
| Transforming tangents and normals | Same file | `RadialApplyJacobianForward`, `RadialApplyJacobianInverseTranspose` |
| Limits that keep values finite | Same file | `RadialExp2Finite`, `RadialDifferentialScale` |
| The values for mapping and not mapping | Same file | `OMNI_RADIAL_MODE_SMOOTHLOG`, `OMNI_RADIAL_MODE_IDENTITY` |
| The C# mapping and inverse, series evaluation, scale at the origin | `Assets/Omni/Core/Runtime/RadialSettings.cs` | `TryMap`, `TryUnmap`, `TryMapDistance`, `TryUnmapDistance`, `TryGetLog2Scale` |
| Definition of $M$ and how $\log_2 M$ is obtained | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `nearClip`, `EffectiveLog2ViewScale`, `SetViewScale` |
| When the center and the eye are at different positions | `Assets/Omni/Core/Runtime/Rendering/Radial/ViewSnapshot.cs` | `WarpCenter`, `IsEyeAtWarpCenter` |
| Upper limit of Logical coordinates | `Assets/Omni/Core/Runtime/Logical/Precision.cs` | `IntegerBits` (95) |

## Related

- [View Scale, near and far](view-scale-and-clipping.md): how $M$ is determined and how the clip surfaces are handled
- [Coordinate spaces](coordinate-spaces.md): logical space and render space, the mantissa and exponent representation
- [Depth buffer and depth precision](depth.md): how depth is produced from the mapped distance
- [Mapping functions (RadialWarp.hlsl)](../APIReference/HLSL/radial-warp.md): the list of HLSL functions
- [RadialSettings](../APIReference/CSharp/Runtime/components/radial-settings.md): evaluating the same mapping from C#
- [RadialCamera](../APIReference/CSharp/Runtime/components/radial-camera.md): setting the logical near and the logical far
