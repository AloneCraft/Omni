---
id: technical.depth
status: draft
description: Why the mapped depth is written per pixel (SV_Depth), the rule that every pass that writes depth writes the same value, the relation to Depth Priming, how code that reads depth converts it back, and depth precision compared with standard perspective projection.
translationOf: 6661a63800c97272
---
# Depth buffer and depth precision

Omni's logarithmic rendering maps a point on the surface for each pixel and writes its render-space depth. An independent Direct3D 12 Game camera centered on the mapping uses linear depth when the render attachment is D24 and the camera uses a finite perspective projection with standard URP Forward or Forward+. D32 float, Identity, stacked cameras, and observer views use projected perspective depth. Direct3D 12 uses Reversed-Z for perspective depth.

## Key points

- The depth the rasterizer interpolates is the depth of a flat triangle after mapping. The true surface bends under the mapping, so Omni recomputes the point on the surface in the pixel shader, maps it and projects it, and writes that depth to `SV_Depth`.
- Every pass that writes depth (DepthOnly, DepthNormals, the color pass, Picking) computes the same formula in the same order and writes bit-for-bit the same value. This is so that no pixels are lost under URP's Depth Priming (depth is drawn first, and the color pass uses `ZTest Equal`).
- Linear D24 stores render-space depth at uniform intervals. The step size of D32 float varies with the depth value. Precision in logical space depends on both the logarithmic mapping and the depth format.

## Why thin plates swap order in LargeWorld.unity

In `LargeWorld.unity`, a nearer red plate and a farther blue plate cover the same pixels. When both depths round to the same value, the Reversed-Z `GreaterEqual` test lets the last draw determine the visible color. A GPU trace taken after the origin shift found red and blue swapping in the pair placed roughly 50 km ahead with a 5 cm gap. In some pixels, single-precision calculations of the mapped position lost or reversed the depth difference before the depth buffer stored it.

In perspective views, the face-plane method uses the same ray for all surfaces at a pixel and maps the distance to each intersection. This reduces depth reversals caused by rounding when computing a direction from each intersection. Mapped distances or depth values can still round to the same number. For closely spaced plates, check that the nearer surface stays visible in both draw orders.

The face-plane method measures the depth of each intersection along the forward axis of the camera before mapping. It discards hits in front of the logical near plane or beyond the logical far plane. This clips a large floor crossing the far plane pixel by pixel.

<iframe class="omni-interactive" src="../../Shared/Interactive/largeworld-plate-gap/index.html" title="RadialCamera logical Near and Far and depth precision for thin plates" loading="lazy" height="940"></iframe>

[Open the chart on its own](../../Shared/Interactive/largeworld-plate-gap/index.html)

### How much space to leave between the plates

The horizontal axis spans RadialCamera's logical Near and Far distances. The vertical axis shows the gap between the plates in centimeters. Enter logical Near and Far at the ends of the axis or drag the fields left and right to update the render-time Camera Near and Far and both curves. Move the round handle horizontally for distance and vertically for the gap. The red and blue noise illustrates the region below one depth step for the selected format, where the two depths can round to the same value in some pixels.

Each curve shows the plate gap equivalent to one depth-buffer step at the center of the screen. At 50 km with the initial LargeWorld settings, the step is about **20.2 cm** for D24 linear depth and **4.73 cm** for D32 float perspective Reversed-Z. If you target both formats, **25 cm** is a starting point for testing above both curves. This estimate accounts for storage precision. Single-precision calculations before storage and off-center viewing rays can also affect the result. Test with your actual camera and depth format and check that the nearer plate remains visible when you swap the draw order.

## Compare GPU captures of the red and blue plates

Imagine two plates covering the same pixel. To keep the nearer one visible, the GPU needs distinct depths. First hold the plate still and change Far, then open the GPU captures and swap which plate was drawn last.

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-format-test/index.html" title="How close can two plates be before they tie?" loading="lazy" height="940"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/depth-format-test/index.html)

This worked example fixes render Near at 0.1 m and the plate at a compressed view depth of 11.75 m. Lengths are in render space, with linear reversed Z.

| Render Far | Encoded depth | One D24 step | One D32 float step |
| --- | ---: | ---: | ---: |
| 20 m | 0.4146 | 1.19 µm | 0.59 µm |
| 100 m | 0.8834 | 5.95 µm | 5.95 µm |

At Far 20 m, D24 divides 19.9 m into 16,777,215 equal intervals. D32 has numerical spacing `2⁻²⁵` around 0.4146, so multiply that step by 19.9 m. Extending Far to 100 m moves the same plate above 0.5 in depth and the two formats have almost identical spacing there.

The GPU plate test held diagnostic Far at 101. Swapping draw order changed 238 pixels with D32 perspective and 911 with D32 linear, versus 1,070 with D24 perspective and 911 with D24 linear. When the plates were drawn individually, blue was one D32 step closer at pixel B under perspective and tied with red under linear encoding. In custom passes, use the same camera encoding when reading and writing depth.

## Symbols

| Symbol | Meaning | Space |
| --- | --- | --- |
| $\mathbf{p}$ | Difference from the eye to the point on the pixel's surface (unmapped) | Logical space |
| $d$ | $\lVert\mathbf{p}\rVert$ | Logical space, m |
| $\mathbf{p}'$ | $\hat{\mathbf{u}}\,F(d)$ | Render space |
| $z$ | Depth of the mapped point along the camera's forward direction (the $z$ of $-$view) | Render space |
| $n_{hw}$, $f_{hw}$ | The near and far used for projection ([View Scale, near and far](view-scale-and-clipping.md)) | Render space |
| $D$ | The value written to the depth buffer ($[0, 1]$) | |

## Definition

### The depth that is written

Direct3D 12 uses reversed Z. Linear depth assigns 1 to the effective near plane $n_{hw}$ and 0 to the far plane $f_{hw}$.

$$
D_{\text{linear, reversed Z}}=\operatorname{saturate}\!\left(\frac{f_{hw}-z}{f_{hw}-n_{hw}}\right)
$$

Perspective depth uses the following expression.

$$
\mathbf{x} = P_{\text{proj}}\begin{pmatrix} R\,\mathbf{p}' \\ 1 \end{pmatrix}, \qquad D = \operatorname{saturate}\!\left(\frac{x_z}{x_w}\right)
$$

On APIs without reversed Z, $x_z/x_w$ is remapped from the range `UNITY_NEAR_CLIP_VALUE` to 1 into $[0, 1]$ before it is written. With Unity's perspective projection, $D$ as a function of the depth $z$ is:

$$
D_{\text{reversed Z}} = \frac{n_{hw}\,(f_{hw} - z)}{z\,(f_{hw} - n_{hw})}, \qquad D_{\text{standard}} = \frac{f_{hw}\,(z - n_{hw})}{z\,(f_{hw} - n_{hw})}
$$

$\mathbf{p}$ is the point on the surface **for each pixel**, not for each vertex. A value interpolated from vertex depths is not used.

### Why it is written per pixel

If only the vertices are mapped, the triangle stays flat in the mapped space. The rasterizer interpolates the depth of that flat triangle. The depth in between differs from that of the curved surface obtained by mapping the true surface, so the front-to-back order breaks at intersecting surfaces and on long triangles ([Vertex transform and large triangles](vertex-transform.md)).

The pixel shader finds the point where the pixel's line of sight meets the original surface (a flat triangle in logical space), maps that point, and turns it into depth. There are two ways to find the point on the surface.

| Method | How the point on the surface is found | Environments that use it |
| --- | --- | --- |
| Face-plane method | The plane equation of the surface is built from the values of the triangle's 3 vertices, and its intersection with the pixel's line of sight is found | Direct3D 12, Vulkan |
| Logarithmic depth interpolation | The vertex positions are recovered, by perspective interpolation, as a point on the original triangle | Everything else (WebGPU, Metal and so on) |

Either way, the point obtained is turned into depth with the same mapping and projection.

![The three passes that write depth (DepthOnly, DepthNormals, ForwardLit) write the same D(p) to SV_Depth, which goes into the depth buffer Z. DecalProjector and ScreenSpaceShadows, which read Z, convert it back to the physical position p with the inverse mapping. Fullscreen Graph reads it as a physical distance with _ZBufferParams based on the logical near and far.](../../Shared/Diagrams/depth-pipeline.svg)

### Every pass writes the same value

URP's Depth Priming draws only depth first, and the color pass uses `ZTest Equal` (only pixels whose depth is equal are drawn). If the `SV_Depth` of the color pass differs from that of the depth pass by even 1 ulp, that pixel is not drawn. The following rules therefore apply.

- Every pass that writes depth finds depth with the same function (`OmniRadialResolveFragmentDepth`, and `OmniFacePlaneDepth` in the face-plane method).
- `precise` is applied to the intermediate values so that the compiler does not rewrite them into a different instruction sequence for each pass.
- Direction normalization is written as `normalize` ($\mathbf{v}\cdot\operatorname{rsqrt}(\mathbf{v}\cdot\mathbf{v})$), and the form $\mathbf{v}/\lVert\mathbf{v}\rVert$ is not used. The latter compiles to a different instruction sequence in each pass, and depth could drift by a few ulp.
- A Shader Graph pass also carries the value that depth is derived from in a single varying and writes depth with the same formula.
- Even for a Camera that does not use logarithmic rendering, the clip coordinates are computed with the same `precise` function as in the depth pass.

The rule for the transform that writes depth is applied to a set of passes. It is never put into the color pass alone.

### Code that reads depth

The depth buffer contains mapped depth. On a linear-depth camera, Omni keeps the attachment for depth tests and provides a perspective-encoded sampling texture for standard URP effects. Omni readers that need a physical position reconstruct the mapped position and then apply the inverse mapping.

| Reader | How it converts back |
| --- | --- |
| Decal Projector | Recovers the mapped relative position using only the inverse projection and the Camera rotation, turns it into a logical-space difference (mantissa and exponent) with the inverse mapping, and then converts it back to a world position |
| Screen Space Shadows | Replaced with a generated Radial-aware shader that converts back in the same way as above ([How shadows are handled](shadows.md)) |
| Scene Depth in Fullscreen Graph | A substitution that converts the mapped depth back to a physical distance is inserted. `LinearEyeDepth` returns a physical distance using `_ZBufferParams` based on the logical near and the logical far |
| Depth Write in Fullscreen Graph | Converts the physical depth into mapped depth and writes it |

The physical `_ZBufferParams` used by Fullscreen Graph has the same form as in URP ($r = L/N$).

$$
\text{reversed Z: } \left(r - 1,\; 1,\; \frac{r - 1}{L},\; \frac{1}{L}\right), \qquad \text{standard: } \left(1 - r,\; r,\; \frac{1 - r}{L},\; \frac{r}{L}\right)
$$

$\operatorname{LinearEyeDepth}(D) = 1 / (z_{\text{param}}\,D + w_{\text{param}})$ returns the depth in logical space (m). A pixel where nothing is drawn is read as the farthest distance (the logical far). When the logical far is not supplied, $10^{30}$ m is used. A `Linear01` depth becomes a fraction of the logical far.

## The forms the implementation evaluates

### Weights for logarithmic depth interpolation

The vertex shader passes $(\mathbf{v}\,w,\; w)$ in a varying, which is the object-space position $\mathbf{v}$ multiplied by a weight $w$.

$$
w = \frac{s_t(\mathbf{v})}{s_t(\mathbf{0})}, \qquad s_t(\mathbf{v}) = \frac{F(d_{\mathbf{v}})}{d_{\mathbf{v}}}
$$

A mapped vertex is $\mathbf{p}'_i = s_t\,\mathbf{p}_i$, so the clip $w'_i$ after mapping is $s_{t,i}\,w_i$. The GPU's perspective interpolation weights by $1/w'$, so the value obtained by interpolating $(\mathbf{v}\,w,\, w)$ and dividing is the point obtained by perspective-interpolating the original triangle with the original $w$ ($s_t(\mathbf{0})$ is a common factor and cancels in the division. It is multiplied in only to bring the values into a similar range).

$$
\frac{\sum_i \lambda_i\,\mathbf{v}_i\,s_{t,i} / w'_i}{\sum_i \lambda_i\,s_{t,i} / w'_i} = \frac{\sum_i \lambda_i\,\mathbf{v}_i / w_i}{\sum_i \lambda_i / w_i}
$$

$\lambda_i$ are the barycentric coordinates on the screen. The mapping preserves direction, so the original triangle and the mapped triangle are the same triangle on the screen, and $\lambda_i$ is common to both.

The weight $\log_2 w$ is clamped to $\pm 100$. For displays whose eye is not at the center of the mapping (the observer camera, comparison displays), orthographic projection, and rigid-anchored objects, this correction is not applied and $(\mathbf{v}, 1)$ is passed.

### Encoding

$$
D = \operatorname{saturate}\!\left(\frac{x_z}{x_w}\right)
$$

Perspective depth comes directly from the projected values. Linear depth comes from the pixel's view-space depth and the camera's coefficients. Near and far clipping use the projected values.

### Conservative depth (selected Materials only)

An object whose Material enables it explicitly sets the clip-space $z$ of its vertices to $w/2$ so that the hardware does not clip at near and far, and the pixel shader tests the true near and far. $x, y, w$ are unchanged, so pixel positions and perspective interpolation do not change. The converted URP shaders use this path to clip at the logical near plane ([View Scale, near and far](view-scale-and-clipping.md#shaders-that-clip-at-the-logical-near-per-pixel)).

## Depth precision

### Distinguishable distance difference

For linear depth, a depth value step of $\Delta D$ resolves a render-space difference of $\Delta D\,(f_{hw}-n_{hw})$. D32 float has a value-dependent $\Delta D$. For perspective depth, the difference is:

$$
\Delta z = \frac{\Delta D}{\lvert dD/dz \rvert} = \Delta D\,\frac{z^2\,(f_{hw} - n_{hw})}{n_{hw}\,f_{hw}}
$$

In standard perspective projection, $z = d$. In Omni, $z = F(d)$ (along the line of sight at the center of the screen), so in terms of the difference in logical-space distance:

$$
\Delta d = \frac{\Delta z}{F'(d)}, \qquad \frac{\Delta d}{d} = \frac{\Delta z}{z}\cdot\frac{(1 + d\,M)\ln(1 + d\,M)}{d\,M}
$$

With reversed-Z float32 perspective depth, $\Delta z / z$ is nearly constant across distance. Linear depth changes how precision is distributed along the view. Standard perspective projection cannot draw beyond $f_{hw}$.

### Numerical examples for perspective depth

The ratio $\Delta d / d$ of distinguishable distance differences, computed with the formulas above in double precision. Conditions: $n_c = 0.3$, $f_c = 1000$, $N = 0.3$ m ($M = 1$), default logical far, vertical field of view 60° and 16:9 (Omni's $n_{hw} = 0.3556$, $f_{hw} = 1000$), along the line of sight at the center of the screen. $\Delta D$ is an estimate taken as the larger of the storage step and the rounding when the depth value is computed once in float (the larger term of the formula × $2^{-24}$). It does not include rounding in the mapping computation.

| Distance $d$ | Standard (float32, reversed Z) | Omni (float32, reversed Z) | Standard (24 bit, standard Z) | Omni (24 bit, standard Z) |
| --- | --- | --- | --- | --- |
| 1 m | $9.9\times10^{-8}$ | $1.2\times10^{-7}$ | $2.0\times10^{-7}$ | $2.3\times10^{-7}$ |
| 10 m | $6.2\times10^{-8}$ | $1.9\times10^{-7}$ | $2.0\times10^{-6}$ | $1.5\times10^{-6}$ |
| 100 m | $7.8\times10^{-8}$ | $3.3\times10^{-7}$ | $2.0\times10^{-5}$ | $5.2\times10^{-6}$ |
| 900 m | $6.0\times10^{-8}$ | $7.0\times10^{-7}$ | $1.8\times10^{-4}$ | $1.1\times10^{-5}$ |
| $6.371\times10^{6}$ m (radius of the Earth) | Cannot be drawn | $9.3\times10^{-7}$ | Cannot be drawn | $5.9\times10^{-5}$ |
| $1.496\times10^{11}$ m (1 astronomical unit) | Cannot be drawn | $2.5\times10^{-6}$ | Cannot be drawn | $1.6\times10^{-4}$ |
| $9.461\times10^{15}$ m (1 light year) | Cannot be drawn | $2.6\times10^{-6}$ | Cannot be drawn | $3.3\times10^{-4}$ |
| $2^{95}$ m | Cannot be drawn | $4.1\times10^{-6}$ | Cannot be drawn | $1.0\times10^{-3}$ |

Which depth format is used is decided by the Graphics API (`UNITY_REVERSED_Z`) and the URP settings. This table is a calculation for comparing the formats.

### Try it

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-precision/index.html" title="Compare depth precision" loading="lazy" height="900"></iframe>

If the tool does not appear, [open it on its own](../../Shared/Interactive/depth-precision/index.html).

## Limits

- The comparison of depth precision is an estimate obtained only from the step of the depth value. It does not include the rounding of computing the mapping and projection in single precision, nor lines of sight at the edge of the screen ($z = F(d)\cos\theta$).
- In environments where the face-plane method cannot be used (logarithmic depth interpolation), a very long triangle seen close to the eye can lose depth because the interpolation runs out of digits ([Vertex transform and large triangles](vertex-transform.md)).
- The depth pass and color pass of a converted shader require Shader Model 4.5. They do not run on WebGL 2 or OpenGL ES 3.0, so the Player build stops if it contains a `RadialCamera`.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Encoding of depth and converting back from depth | `Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl` | `OmniRadialProjectedRawDepth`, `OmniRadialEncodeProjectedDepth`, `OmniRadialResolveMappedView` |
| Per-pixel depth, the weights for logarithmic depth interpolation, conservative depth | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialResolveFragmentDepth`, `OmniRadialDepthPosition`, `OmniRadialDepthInterpolationLog2Scale`, `OmniRadialRasterClip`, `OmniRadialConservativeDepthActive` |
| Compatibility entry point | `Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl` | `OmniConservativeFragmentDepth` |
| Why `normalize` is used | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | The comment on `RadialSampleRelativeExponent` |
| Depth in the face-plane method | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | `OmniFacePlaneDepth` |
| Physical depth for Fullscreen Graph | `Assets/Omni/Core/Runtime/Sharders/RadialScenePhysicalDepth.hlsl` | `OmniRadialPhysicalZBufferParams`, `OMNI_RADIAL_PHYSICAL_FAR` |
| Shader Graph depth and how Decals convert back | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `OmniRadialGraphFragmentDepth`, `OmniRadialDecalComputeWorldSpacePosition` |
| The depth contract (the same depth in every pass) | `Assets/Omni/Core/Documentation/ShaderApi.md` | The "Fragment depth" row |
| The design that gathers depth computation into one place in Core | `DevelopmentDocs/Plans/0.1.0/RadialDepthUnification.md` | "Proposed design" |

## Related

- [View Scale, near and far](view-scale-and-clipping.md): how $n_{hw}$ and $f_{hw}$ are chosen
- [Vertex transform and large triangles](vertex-transform.md): the methods for finding the point on the surface
- [How shadows are handled](shadows.md): the Screen Space Shadows replacement
- [Decal](../02_UserGuide/decals.md), [Depth Fade](../02_UserGuide/depth-fade.md): features that read depth
- [HLSL functions](../04_DeveloperGuide/hlsl-functions.md): writing depth from your own shaders
