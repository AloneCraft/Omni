---
id: technical.vertex-transform
status: draft
description: The properties of mapping at the vertices (silhouettes match standard rendering, depth inside a face is off), the error that appears on large triangles, and how it is handled (the face-plane method, logarithmic depth interpolation, near-patch extraction).
translationOf: 45057d3ac4462669
---
# Vertex transform and large triangles

Omni's logarithmic rendering maps the vertices of a Mesh and rasterizes them. This page defines the properties of mapping at the vertices, the depth error that appears on large triangles, and the methods that handle it.

The methods are called by these four names.

| Name | What it does | Use in the product |
| --- | --- | --- |
| Linear depth interpolation | Uses the $z$ of the mapped vertices as the GPU interpolates it linearly inside the triangle, and turns it into depth | Not used (the first method; only in verification Scenes for comparison) |
| Logarithmic depth interpolation | Interpolates the vertex positions, recovers the point on the original surface at each pixel, maps it and turns it into depth | Environments that cannot use the face-plane method (WebGPU, Metal and so on) |
| Face-plane method | Builds depth and the lighting position from the intersection of the pixel's line of sight with the plane made by the 3 vertices of the triangle | Direct3D 12, Vulkan |
| Near-patch extraction | The CPU cuts out the very long triangles that come near the eye and adds them as a small Mesh (`OmniNearPatch`) | Objects it is attached to (in any environment) |

## Key points

- The mapping preserves direction from the eye, so in exact arithmetic, for an egocentric Camera the **silhouette (the triangle on the screen) of a triangle whose vertices alone are mapped is the same as in standard rendering**. Only the depth inside the triangle differs.
- The triangle after mapping is flat, but the mapped true surface is curved. The larger the triangle is compared with its distance from the eye, the more the depth in between is off. Omni recomputes depth for each pixel (`SV_Depth`) to remove this error.
- Logarithmic depth interpolation is exact on paper, but when a very long triangle is seen close to the eye, the GPU interpolation can run out of digits and break down. The face-plane method does not rely on that interpolation.

## Symbols

| Symbol | Meaning | Space |
| --- | --- | --- |
| $\mathbf{p}_i$ | Difference from the eye to vertex $i$ of the triangle | Logical space |
| $\mathbf{p}'_i = s_{t,i}\,\mathbf{p}_i$ | The mapped vertex. $s_{t,i} = F(d_i)/d_i$ | Render space |
| $\lambda_i$ | Barycentric coordinates on the screen | Screen |
| $T$ | The original triangle (a flat surface in logical space) | Logical space |
| $T'$ | The flat triangle connecting the mapped vertices | Render space |
| $F(T)$ | The curved surface obtained by mapping each point of the original triangle | Render space |

## Definition

### Mapping at the vertices

The vertex shader maps each vertex and turns it into clip coordinates with the rotation-only view matrix and the projection matrix ([Coordinate spaces](coordinate-spaces.md)).

$$
\mathbf{p}'_i = \hat{\mathbf{u}}_i\,F(d_i) = s_{t,i}\,\mathbf{p}_i, \qquad \mathbf{x}_i = P_{\text{proj}}\begin{pmatrix} R\,\mathbf{p}'_i \\ 1 \end{pmatrix}
$$

What the rasterizer draws is the flat triangle $T'$ connecting the $\mathbf{x}_i$.

### Silhouettes match in exact arithmetic

$\mathbf{p}'_i$ lies on the same line of sight as $\mathbf{p}_i$, so the positions of the vertices on the screen are the same before and after the mapping. The triangle on the screen is determined by the vertices, so $T'$ and $T$ are the same triangle on the screen, and which pixels it covers is also the same. Edges stay straight lines on the screen.

A GPU rounds projected vertex positions. When an edge passes very close to a pixel center, standard and logarithmic rendering can differ on whether the triangle covers that pixel. Recomputing depth with the face-plane method cannot recover a pixel that rasterization missed.

### Depth in between is off

The line of sight of a pixel meets $T'$ and $F(T)$ at different points. $F$ is concave in distance, so $F(T)$ bulges from $T'$ toward the eye.

![The mapped space seen from the side. The curve (blue) obtained by mapping a surface that is flat in logical space (its cross-section is the line y = −1), and the straight line (orange) connecting the two mapped vertices A′ and B′. One line of sight from the eye E meets the curve at the point F(d) and the line at the point z_lin. When the surface is split into four (green dashed), it approaches the curve.](../../Shared/Diagrams/long-triangle.svg)

Linear depth interpolation uses the depth of $T'$ as it is, so the error becomes an error in depth as it is. The error is determined by the ratio of the size of the triangle to the distance from the eye, and gets smaller the more finely the triangle is divided. For a triangle with one vertex behind the eye, $T'$ passes just in front of the eye, so a distant surface is drawn in front.

### Logarithmic depth interpolation

The vertex shader passes the object-space position $\mathbf{v}_i$ and the weight $w_i = s_{t,i} / s_t(\mathbf{0})$ in a varying as $(\mathbf{v}_i\,w_i,\; w_i)$. Dividing the value the GPU interpolates with perspective gives a point on the original triangle $T$.

$$
\mathbf{v} = \frac{\sum_i \lambda_i\,\mathbf{v}_i\,w_i / w'_i}{\sum_i \lambda_i\,w_i / w'_i} = \frac{\sum_i \lambda_i\,\mathbf{v}_i / w_i^{\text{clip}}}{\sum_i \lambda_i / w_i^{\text{clip}}}
$$

$w'_i = s_{t,i}\,w_i^{\text{clip}}$ is the clip $w$ after mapping, and $w_i^{\text{clip}}$ is the clip $w$ of the unmapped point. The pixel shader maps and projects this point and writes it to `SV_Depth`. The lighting position is also built from the same point ([The space lighting is evaluated in](lighting-space.md)). The derivation is in [Depth buffer and depth precision](depth.md#weights-for-logarithmic-depth-interpolation).

It is exact on paper, but the interpolation is done in the GPU's single precision. When the triangle is very long and the visible range is only a tiny part of it, the difference in barycentric coordinates between adjacent pixels becomes smaller than the single-precision step, every pixel is recovered to the same position, and depth can break down.

### Face-plane method

The face-plane method finds the point on the surface without relying on interpolation.

1. The vertex shader passes the object-space position and the logical-space difference (mantissa and exponent) without interpolation (`nointerpolation`).
2. The pixel shader reads the values of the 3 vertices of the triangle (`GetAttributeAtVertex`. It requires DXC and Shader Model 6.1 barycentrics).
3. The direction of the surface is the cross product of the object-space positions of the 3 vertices. Vertex normals are not used.
4. The pixel's line of sight is built from the pixel position and the projection matrix (because the mapping preserves the direction of the line of sight).
5. The distance to the surface is measured from the vertex nearest to the eye, and the intersection $\mathbf{X}$ of the line of sight and the surface is found.
6. $\mathbf{X}$ is mapped and projected to give depth. The lighting position is $\mathbf{X}$ plus the position of the Unity Camera. Textures and normals are weighted from the values of the 3 vertices by the barycentric coordinates of $\mathbf{X}$ with respect to them.

The distance to the surface and the intersection are found in one of two coordinate systems.

- **Object coordinates**: for objects where the CPU passes "the eye position expressed in object coordinates" as two `float`s (high and low) (Scene BRG, and the objects that near-patch extraction targets). Even for a very long object, large values along the length do not enter the intersection computation. On this path the barycentric coordinates are exact, so pixels that point outside the triangle are discarded (a margin of $10^{-3}$ outward is allowed so that no gaps appear).
- **Logical-space difference from the Camera**: for objects for which the above values are not passed (objects drawn with a `MaterialPropertyBlock`, other BRGs, DOTS).

A generated shader places the face-plane SubShader first and the logarithmic depth interpolation SubShader after it. In environments where the face-plane method cannot be used, Unity automatically selects the later SubShader. Which one was selected is shown in the Console only once. The converted URP Lit, Simple Lit, Unlit and Baked Lit have a face-plane SubShader. Hand-written shaders do not.

### Near-patch extraction

Even with the face-plane method, vertex positions are `float`, so on a very long triangle the pixels the rasterizer covers can drift from the true triangle, and the surface can be missing near the eye. Near-patch extraction (`OmniNearPatch`) makes up for this on the CPU.

- Triangles whose edge in the world is longer than `OmniNearPatch.LongEdge` (default $10^{5}$ m) are cut out by the CPU in double precision, using a box centered on the eye with sides of $2\times$`OmniNearPatch.Reach` (default $10^{5}$ m).
- The cut-out part is added as a small Mesh with the eye as its origin. The original object is also drawn as it is (it is the same surface, so it looks the same where they overlap).
- The triangles are captured and saved in the Editor (`OmniNearPatch.Bake`). It works even without Mesh Read/Write in the Player. A Mesh whose triangles exceed `OmniNearPatch.MaxTriangles` (65 536) is not targeted.
- It is attached automatically when a large scale is entered in the Logical Transform Inspector.

### Clip coordinates that are not clipped by the rasterizer

The face-plane method and the converted URP shaders that clip at the logical near set the clip-space $z$ of the vertices to $w/2$. The vertices of a long triangle can end up in front of the near or beyond the far after mapping, and left as they are, part of the surface would be clipped by the hardware and go missing. The near and far tests are done in the pixel shader, for the point on the surface ([View Scale, near and far](view-scale-and-clipping.md)).

## The forms the implementation evaluates

- Mapping of the vertices is done by `OmniGetVertexPositionInputs`, which replaces URP's `GetVertexPositionInputs` and `TransformObjectToHClip` with macros. The `positionWS` it returns is the mapped difference from the Camera (not absolute world coordinates).
- The weight for logarithmic depth interpolation is built from a difference of $\log_2$ values, clamped to $\pm 100$, and then turned into a power of $2$.
- When the face-plane method solves for the object-coordinate direction, it divides each column of the basis by its largest component and then solves the inverse. This keeps the determinant from falling below the `float` lower limit for an object such as one $10^{27}$ m long and 1 m wide.
- H2 D32 checks the components of the object-space view ray directly. For a very large object, the squared length may round to zero on the GPU even when the ray has finite, nonzero components. Checking the components preserves the intersection calculation that uses the high and low parts of the object-space coordinates.

## Limits

- The face-plane method is used only on Direct3D 12 and Vulkan. On WebGPU, Metal, OpenGL ES and others, logarithmic depth interpolation is used, and depth can break down when a very long triangle is seen close to the eye.
- The corrections of the face-plane method and logarithmic depth interpolation work on a perspective projection whose eye is at the center of the mapping. They are not applied to the observer camera, orthographic projection, or rigid-anchored objects.
- Even for a triangle on a non-flat surface (an object whose vertex normals differ from the direction of the surface), the face-plane depth is determined by the plane of the triangle. The normals for textures and lighting are weighted from the values of the 3 vertices by barycentric coordinates.
- Near-patch extraction affects only objects to which `OmniNearPatch` is attached.

## Numerical examples

Using the same idea as the figure above, these are the values for a long floor (its cross-section is a line $h = 12$ m below the eye, with its two ends $L/2$ in front of and behind the eye), seen at the pixel of a point 30 m ahead (32.31 m from the eye). $M = 1$. Computed with the mapping formula in double precision.

| Triangle length $L$ | True distance | True mapped distance $F(d)$ | Mapped distance with linear depth interpolation | That distance converted back to unmapped | 
| --- | --- | --- | --- | --- |
| 1 km | 32.31 m | 5.058 | 0.579 | 0.494 m |
| 50 km | 32.31 m | 5.058 | 0.0189 | 0.0132 m |
| 500 km | 32.31 m | 5.058 | 0.00232 | 0.00161 m |

One vertex is behind the eye, so with linear depth interpolation the floor is drawn as if it were right in front of the eye. Logarithmic depth interpolation and the face-plane method return the true distance in every row, on paper.

## Try it

The top row shows three spaces seen from outside: (1) the true floor and wall in logical space, (2) the flat triangle the GPU draws in the mapped space, where distances are compressed, and (3) the depth used for hidden-surface removal in the same space. In (2) the flat floor comes in front of the wall, but when (3) corrects the depth to the true surface, the order returns to the wall hiding the floor. The bottom row shows four views from the eye (the correct answer and the three methods) and marks the pixels that differ from the correct answer. You can change the length of the triangle, the number of divisions and the position of the eye to compare them.

<iframe class="omni-interactive" src="../../Shared/Interactive/long-triangle/index.html" title="Depth on a large triangle" loading="lazy" height="1160"></iframe>

If the tool does not appear, [open it on its own](../../Shared/Interactive/long-triangle/index.html).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Mapping of vertices, replacing URP's entry points | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | `OmniGetVertexPositionInputs`, `OmniWarpObjectToHClip`, the macros at the end |
| Weights for logarithmic depth interpolation, and depth at the pixel | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialDepthPosition`, `OmniRadialDepthInterpolationLog2Scale`, `OmniRadialResolveFragmentDepth`, `OmniRadialReconstructPhysicalWorldPosition` |
| Face-plane method | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | The header comment, `OmniFacePlaneIntersect`, `OmniFacePlaneViewRay`, `OmniFacePlaneDirectionToObject`, `OmniFacePlaneDepth`, `OmniFacePlaneRasterClip` |
| Environments that can use the face-plane method, how a SubShader is selected | `Assets/Omni/Core/Runtime/Render/OmniFacePlaneCapability.cs` | `IsSupported`, `FacePlaneTagName`, `LogActiveSubShaderOnce` |
| Near-patch extraction | `Assets/Omni/Core/Runtime/Render/OmniNearPatch.cs` | `Reach`, `LongEdge`, `MaxTriangles`, `Bake` |
| A case where depth broke down on long triangles, and the investigation of the cause | `DevelopmentDocs/CurrentWork.md` | "Depth breaks down on long triangles" |

## Related

- [Depth buffer and depth precision](depth.md): the definition of per-pixel depth
- [The space lighting is evaluated in](lighting-space.md): the per-pixel lighting position
- [Coordinate spaces](coordinate-spaces.md): how vertex differences are built
- [OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md): the near-patch extraction component
- [Large and small objects](../03_AdvancedGuide/giant-and-tiny.md): placing objects that are scaled up enormously
