---
id: technical.coordinate-spaces
status: draft
description: Definitions of logical space (unmapped) and render space (mapped), camera-relative values, the mantissa-and-exponent representation, and which values change when the camera moves. The rule that huge absolute coordinates are never turned into float.
translationOf: 1c35fa7844cf8582
---
# Coordinate spaces

Omni keeps positions in high-precision logical space, takes the difference from the camera, and only then converts it into finite values the GPU can handle. This page defines the spaces in between and the form in which each space holds its values.

## Key points

- The source of truth for a position is a fixed-point number in logical space (`Scalar`, Q95.96). The `float` values in the Unity `Transform` are a display copy.
- Only the **difference** from the center of the mapping (normally the Camera's eye) is passed to the GPU. The CPU computes the difference at logical-space precision and passes it split into a shared power-of-two exponent and `float` mantissas. Huge absolute coordinates are never turned into `float`.
- The GPU maps the difference to produce a position in render space (mapped), and rasterizes with a rotation-only view matrix and a projection matrix. Lighting and shadows are computed at a physical position built from the unmapped difference.

## Symbols

| Symbol | Meaning | Space | Form |
| --- | --- | --- | --- |
| $\mathbf{P}$ | Position of a point of an object | Absolute coordinates in logical space (unmapped) | `Scalar` × 3 (Q95.96) |
| $\mathbf{C}$ | Center of the mapping | Absolute coordinates in logical space | `Scalar` × 3 |
| $\mathbf{E}$ | The eye (the position of the rendering Camera) | Absolute coordinates in logical space | `Scalar` × 3 |
| $\mathbf{p}$ | Difference from the center, $\mathbf{P} - \mathbf{C}$ | Relative coordinates in logical space | `Scalar` × 3 on the CPU; mantissa and exponent on the GPU |
| $\mathbf{m}$, $e$ | Mantissa and exponent of $\mathbf{p} = \mathbf{m}\cdot 2^{e}$ | Relative coordinates in logical space | `float` × 3 and a `float` (integer value) |
| $\mathbf{p}'$ | Mapped relative position $\hat{\mathbf{u}}\,F(\lVert\mathbf{p}\rVert)$ | Render space (mapped) | `float` × 3 |
| $R$ | Rotation-only view matrix (including Unity's Z flip) | | `float` 3×3 |
| $P_{\text{proj}}$ | The Camera's projection matrix ($n_{hw}$, $f_{hw}$) | | `float` 4×4 |

For an ordinary Camera, $\mathbf{C} = \mathbf{E}$ (egocentric). With the observer camera ([RadialObserverRig](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md)) or in comparison displays, the center and the eye are different. Below, unless stated otherwise, $\mathbf{C} = \mathbf{E}$.

## Definition

### The flow through the spaces

![Top: logical space (unmapped) and render space (mapped). On the left, the relative position p from the eye E to the object P is held in Q95.96. On the right, p′, with the same direction but only the distance mapped to F(d), is held in float. Bottom: the flow in which the CPU takes the difference, splits it into mantissa and exponent and passes it to the GPU, and the GPU maps, rotates and projects it, together with the physical position passed to lighting.](../../Shared/Diagrams/coordinate-spaces.svg)

$$
\mathbf{p} = \mathbf{P} - \mathbf{C} \quad(\text{CPU, Q95.96})
$$

$$
\mathbf{p} = \mathbf{m}\cdot 2^{e} \quad(\text{CPU to GPU})
$$

$$
\mathbf{p}' = \hat{\mathbf{u}}\,F(d), \quad d = \lVert\mathbf{m}\rVert\,2^{e}, \quad \hat{\mathbf{u}} = \mathbf{m}/\lVert\mathbf{m}\rVert \quad(\text{GPU})
$$

$$
\mathbf{x}_{\text{clip}} = P_{\text{proj}}\begin{pmatrix} R\,(\mathbf{p}' - \mathbf{e}') \\ 1 \end{pmatrix}, \quad \mathbf{e}' = \hat{\mathbf{u}}_E\,F(\lVert\mathbf{E} - \mathbf{C}\rVert)
$$

For an egocentric Camera, $\mathbf{e}' = \mathbf{0}$. The view matrix is rotation only and contains no translation. No large translation is ever added to a mapped value.

### Logical space and render space

| | Logical space (unmapped) | Render space (mapped) |
| --- | --- | --- |
| What it represents | The true positions and sizes of objects | The positions the GPU uses for rasterization |
| Unit | m | Unity distance units |
| Form of the source of truth | `Scalar` (Q95.96), `Position3`, `Quaternion` | `float` |
| Where it is used | Physics, lighting, shadows, probes, culling tests, Inspector values | Clip coordinates of vertices, depth, positions on the screen |
| Origin | The world origin (Logical coordinates) | The center of the mapping |

The mapping preserves the direction from the center, so for an egocentric Camera the same point lands on the same pixel of the screen in both spaces. Only the depth differs ([The radial logarithmic mapping](radial-mapping.md)).

### Mantissa and exponent

The three components share one exponent. The exponent is the position of the most significant bit of the component with the largest absolute value.

$$
e = \max_{i}\,\left\lfloor \log_2 \lvert p_i \rvert \right\rfloor, \qquad m_i = p_i \cdot 2^{-e}
$$

- Multiplying by $2^{-e}$ is a bit shift of the raw integer of the fixed-point number. Rounding happens only once, when the value is finally converted to `float` (round to nearest even).
- The mantissa of the largest component lies in $[1, 2)$, so the relative step of the mantissa is $2^{-23}$. The step in position is proportional to $\lVert\mathbf{p}\rVert$ and does not depend on the distance from the origin.
- A component equal to 0 is not included when determining the exponent (to keep the squared length from falling below its lower limit because of a tiny value).
- The basis that represents the object's shape (the 3×3 from object coordinates to logical space) is also passed split into a shared exponent and a `float` matrix. The logical-space difference of a vertex is built by adding the difference of the object's center and the vertex position multiplied by the basis, after aligning them to the larger exponent (`RadialAddExponentVectors`).

### The physical position passed to lighting and shadows

Lighting, shadows and probes do not use the mapped position. They use a "physical position": the unmapped difference converted back to `float`, plus the position of the Unity Camera.

$$
\mathbf{p}_{\text{phys}} = (\mathbf{P} - \mathbf{E}) + \mathbf{c}_{\text{unity}}
$$

$\mathbf{c}_{\text{unity}}$ is URP's `_WorldSpaceCameraPos` (the position of the Unity Camera). The side that casts a shadow and the side that receives it use the same formula, so even though the Unity `Transform` is only a copy, both and URP's shadow matrices lie in the same space ([The space lighting is evaluated in](lighting-space.md), [How shadows are handled](shadows.md)).

### Safe zone

The range in which a Unity `Transform` can represent a logical value correctly as `float` is called the safe zone. The standard value is $10^{4}$ m (the `float` step at $10^{4}$ m is about 1 mm).

- Objects inside the safe zone have their logical value written to the Unity `Transform` as a plain `float`. They appear at the same position in standard rendering and in Omni rendering.
- For objects outside the safe zone, the Unity `Transform` value is not used as the source of truth (it is only a display copy). Only Omni's logarithmic rendering draws them, through the flow of differences above.
- For a Camera that is outside the safe zone and whose Unity position is farther than $2^{16}$ m from the origin, the remainder on a grid of $2^{16}$ m is given as the Unity position. This keeps values such as shadow matrices finite near the Camera.

## When the camera moves

![Left: logical space seen from above. The object P does not move, and when the camera moves from C to C′, the difference Δ = P − C becomes Δ′ = P − C′. Upper right: the mapped positions F(Δ) and F(Δ′). Lower right: for each value, whether it stays the same (=) or changes (≠): P =, C ≠, P − C ≠, m and e ≠, M =, F =, R =.](../../Shared/Diagrams/camera-move-transform.svg)

| Value | When the camera translates | When the camera rotates |
| --- | --- | --- |
| Object position $\mathbf{P}$ (logical space) | Unchanged | Unchanged |
| Center $\mathbf{C}$ | Changes | Unchanged |
| Difference $\mathbf{p}$, mantissa $\mathbf{m}$, exponent $e$ | Change for all objects | Unchanged |
| Mapped position $\mathbf{p}'$ | Changes (by a different amount per object; it is not a rigid translation) | Unchanged |
| View Scale $M$, mapping $F$ | Unchanged | Unchanged |
| View matrix $R$ | Unchanged | Changes |
| Physical position $\mathbf{p}_{\text{phys}}$ | Changes, as a sum with the Unity Camera position | Unchanged |

The difference and the mantissa and exponent are rebuilt by the CPU for each Camera and each frame, and written to the per-object `MaterialPropertyBlock`, to shared per-Camera values, and to the per-Camera instance data of Scene BRG. If a value is the same as before, the write is skipped.

## The forms the implementation evaluates

### Per-object values (the path that guarantees precision)

An object that has `Omni.Logical.Transform` passes the difference of its center $\mathbf{p}_o = \mathbf{P}_o - \mathbf{C}$ and its basis $B$, each with its own exponent, $e_o$ and $e_B$. The difference for a vertex (object coordinates $\mathbf{v}$) is:

$$
\mathbf{p} = \mathbf{m}_o\,2^{e_o} + (B_m\,\mathbf{v})\,2^{e_B}
$$

The two terms are aligned to the larger exponent before they are added. The difference of exponents is clamped to $-126$ to $0$.

### The path that uses shared values (ordinary objects inside the safe zone)

An ordinary Renderer without `Omni.Logical.Transform` takes the Unity world coordinates $\mathbf{w}$ (a `float` obtained with `unity_ObjectToWorld`) and adds, with exponents aligned, a shared per-Camera value "world origin − center", $\mathbf{o} = \mathbf{O} - \mathbf{C}$.

$$
\mathbf{p} = \mathbf{o} + \mathbf{w}
$$

Only objects for which `float` world coordinates are precise enough take this path.

### Going from mapped back to logical space

The Decal Projector and Screen Space Shadows reconstruct a logical-space position from the mapped position in the depth buffer. The result of the inverse mapping stays as $\log_2 d$ and is returned as a mantissa and an exponent (`RadialUnmapRelativeExponent`). It is turned into absolute world coordinates only at the very end, when the exponents are aligned and "center − world origin" is added. This is because adding a small mapped distance to a large absolute coordinate and then subtracting it would make the inverse mapping amplify the lost mantissa digits.

## Limits

- The range of logical space is $\pm 2^{95}$ m (about $\pm 3.96\times10^{28}$ m), with a step of $2^{-96}$ m ([Logical numbers and precision](logical-numbers.md)).
- The relative step of the difference on the GPU is the `float` mantissa (about $2^{-23}$). An object at distance $r$ from the camera has its position determined to a step of about $r\cdot 2^{-23}$.
- When converting back to the physical position, the exponent is clamped to $\pm 80$. This keeps infinity from being passed to shadow computations for distant objects outside the shadow frustum.
- When exponents are added, a term whose exponent is more than 126 below the other becomes 0.

## Numerical examples

An object 1 astronomical unit ($1.496\times10^{11}$ m) from the origin, seen from a Camera 10 m away. The `float` step was computed as $2^{\lfloor\log_2 x\rfloor - 23}$.

| Representation | Magnitude of the value | Step |
| --- | --- | --- |
| Absolute coordinates held as `float` | $1.496\times10^{11}$ m | 16 384 m |
| Absolute coordinates held as `double` | $1.496\times10^{11}$ m | $3.05\times10^{-5}$ m |
| `Scalar` in logical space | $1.496\times10^{11}$ m | $1.26\times10^{-29}$ m |
| The difference passed to the GPU (mantissa and exponent) | 10 m | $9.54\times10^{-7}$ m |

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The GPU flow, the rule that no translation is added to mapped values | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | The header comment, `RadialAddExponentVectors`, `RadialSampleRelativeExponent`, `RadialUnmapRelativeExponent` |
| Building the vertex difference, the rotation-only view, the physical position | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | The header comment, `OmniRadialCenterRelative`, `OmniRadialObjectSample`, `OmniRadialObjectToCameraRelative`, `OmniRadialCameraRelativeToView`, `OmniRadialShadowPhysicalPosition`, `OmniRadialReconstructProjectorWorldPosition` |
| Splitting into mantissa and exponent | `Assets/Omni/Core/Runtime/Rendering/Radial/DrawTransform.cs` | `TryCreate`, `TryEncodeVector`, `TryEncodeMatrix`, `ExponentFor`, `ZeroExponent` |
| Safe zone | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit` (10 000 m) |
| Camera position outside the safe zone | `Assets/Omni/Core/Runtime/Render/RadialCameraPhysicalOrigin.cs` | `OriginGridSize` ($2^{16}$ m), `TryResolveOrigin` |
| Data flow and responsibilities | `Docs/Architecture.md` | "Data flow" |

## Related

- [The radial logarithmic mapping](radial-mapping.md): the mapping $F$
- [Logical numbers and precision](logical-numbers.md): the range and step of `Scalar`
- [Logical coordinates and render coordinates](../04_DeveloperGuide/logical-and-render-coordinates.md): how to work with them from code
- [The space lighting is evaluated in](lighting-space.md): why the physical position is used
- [DrawTransform](../APIReference/CSharp/Runtime/rendering/draw-transform.md): the public API that builds the per-object values
