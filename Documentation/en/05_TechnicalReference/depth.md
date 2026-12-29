---
id: technical.depth
status: draft
description: One step of the depth buffer and the distance at which two surfaces can be told apart. Compare standard Unity with H2 D16, D24 and D32, check when H2 applies, and learn how passes write and recover the same depth.
translationOf: 68d1b8296903e3fc
---
# Depth buffer and depth precision

For each pixel, the depth buffer stores a code that tells which surface is in front. Two surfaces closer together than one step of that code cannot be ordered.

On eligible Direct3D 12 cameras, Omni uses an encoding called **H2**. It divides the range from logical Near to logical Far by equal ratios, so depth is equally fine relative to distance, near or far.

<iframe class="omni-interactive" src="../../Shared/Interactive/largeworld-plate-gap/index.html" title="Can depth tell two surfaces apart?" loading="lazy" height="860"></iframe>

[Open the figure on its own](../../Shared/Interactive/largeworld-plate-gap/index.html)

## Key points

- With the same logical Near and Far, one D24 step is about 1/256 of a D16 step, and one D32 step is about 1/63 of a D24 step.
- Depth is computed per pixel and written to `SV_Depth`. Every pass that writes depth writes bit-for-bit the same value.
- Changing the format cannot recover precision lost in coordinate or intersection calculations.

## How it differs from standard Unity

A lower line means finer separation. Standard projection gets coarser with distance and draws nothing beyond Far. The H2 lines stay flat.

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-precision/index.html" title="How fine depth is at each distance" loading="lazy" height="780"></iframe>

[Open the figure on its own](../../Shared/Interactive/depth-precision/index.html)

## When H2 applies

A camera uses H2 when it meets all of the following. Any other camera falls back to the legacy method.

| Item | Condition |
| --- | --- |
| Graphics API | Direct3D 12 |
| Camera | A non-stereo Game camera with logarithmic mapping centered on its own `RadialCamera`. The eye and culling center coincide. Finite perspective projection |
| Logical Near and Far | Near is positive. Far is finite and at least twice Near. The logarithm of View Scale is finite |
| URP | Standard Forward or Forward+. Tile Only and GPU Resident Drawer occlusion culling in cameras are disabled |
| Required features | Rendering to R32 float and the depth copy shader |
| Output target | A 2D color Render Texture, if you specify one |

The Renderer's Depth Attachment Format also limits the Depth Texture Format used for a prepass.

| Depth Attachment Format | Allowed Depth Texture Format |
| --- | --- |
| D16 | D16, D24, D32 float |
| D24 | D24, D32 float |
| D32 float | D32 float |

Omni resolves Default to the actual format before checking. Unity may substitute another format on some devices, so check the format in use. Stencil does not affect the H2 step.

### Stacked cameras

In a Camera Stack, the Clear Depth setting of the Overlay camera decides the method.

| Clear Depth | Method |
| --- | --- |
| Enabled | The camera ignores the depth of earlier cameras, so it uses H2 when the other conditions are met |
| Disabled | This camera and every camera drawn before it use the legacy method |

Cameras that share depth use the same rendering Far, the farthest value any of them needs. Each camera still clips at its own logical Far. Disabled Overlay cameras are ignored.

### The legacy method

Eligible D24 cameras store render-space depth in even steps (linear). Other cameras use projected depth (perspective). Identity and observer views also use the legacy method.

The next figure shows two plates captured with the legacy method. Move the divider to compare the two draw orders.

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-format-test/index.html" title="Where draw order alone changes the color" loading="lazy" height="680"></iframe>

[Open the figure on its own](../../Shared/Interactive/depth-format-test/index.html)

### Launch arguments

These work only in the Editor and Development Builds.

| Argument | Effect |
| --- | --- |
| `-omniLegacyDepth` | Uses the legacy method for comparison |
| `-omniH2Experimental` | Tries H2 on Vulkan, WebGPU and Metal after checking reversed Z, an 8 KiB constant buffer and render formats. Activation and behavior are not guaranteed |

The number of bits that the WebGPU D24 equivalent uses internally depends on the implementation.

## When overlapping surfaces flicker

When two surfaces share a code, the one drawn last shows. The boundaries between codes shift as the camera moves, so the result flickers.

- Make the gap wider than one step at the farthest distance you view it from.
- For closely spaced surfaces, check that the nearer one stays visible in both draw orders, including at screen edges and while the camera moves.
- Coordinate calculations can also lose the depth difference before it is stored. Suspect this when surfaces flicker even though the gap is wider than one step.

### Error rate and E25

Let $s$ be one step and $g$ the gap. With evenly distributed positions, the two surfaces share a code with probability $\max(0,1-g/s)$. Only one of the two draw orders then shows the rear surface, so the **error rate** is half of that.

**E25** is the gap at which the error rate is 25%. In theory it is half a step. These values are for a logical Near of 0.1 m, a Far of $2^{95}$ m and a distance of 50 km.

| Format | Theoretical step | Theoretical E25 | Measured E25 (Renderer) | Measured E25 (BRG) |
| --- | ---: | ---: | ---: | ---: |
| H2 D16 | 52.02 m | 26.01 m | 25.81–25.86 m | 25.81–25.86 m |
| H2 D24 | 20.31 cm | 10.16 cm | 10.08–10.10 cm | 10.23–10.27 cm |
| H2 D32 | 3.224 mm | 1.612 mm | 1.606–1.612 mm | 1.599–1.603 mm |

Measurements average 128 positions and both draw orders. The left value exceeded 25% and the right value did not. A single position gives a different result, depending on how close it is to a boundary between codes. In one D16 example the threshold was about 7.33–7.35 m.

Other distances and the test conditions are under “Compare with measurements” in the first figure. The gain from D24 to D32 is about 5.98 bits in theory and 5.97–5.98 bits in the mean of four measured distances.

### Sky and background

As in standard URP, the sky is drawn after opaque objects. With H2 D32, Omni pushes the depth of the sky to the far end while the sky is drawn, so that the projected depth of the sky does not hide objects in front. If a custom Renderer Feature draws the sky, check its depth encoding.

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

For logical Near $N$, Far $L$ and depth $d$, H2 computes $i=\mathrm{round}(K\ln(d/N)/\ln(L/N))$. D16 uses $K=65534$ and stores $65535-i$. D24 uses $K=16777214$ and stores the integer $16777215-i$. D32 uses $K=1056964608$ and stores the bit pattern `asfloat(0x3f800000u - i)`. Zero marks the background. The gap between consecutive decoded values is $d((L/N)^{1/K}-1)$.

The following formulas describe the previous encodings.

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
| Face-plane method | The plane equation of the surface is built from the values of the triangle's 3 vertices, and its intersection with the pixel's line of sight is found | Direct3D 12 and Vulkan when fragment shader barycentrics are enabled |
| Logarithmic depth interpolation | The vertex positions are recovered, by perspective interpolation, as a point on the original triangle | Everything else (WebGPU, Metal and so on) |

The face-plane method measures the depth of the intersection along the forward axis of the camera before mapping, and discards hits in front of logical Near or beyond logical Far.

Both methods use the same mapping and projection to convert the point to depth. On Vulkan, Unity may leave fragment shader barycentrics disabled even when the GPU supports them. Converted URP Lit shaders then use logarithmic depth interpolation. For very long triangles viewed up close, this can produce larger errors than the face-plane method.

![The three passes that write depth (DepthOnly, DepthNormals, ForwardLit) write the same D(p) to SV_Depth, which goes into the depth buffer Z. DecalProjector and ScreenSpaceShadows, which read Z, convert it back to the physical position p with the inverse mapping. Fullscreen Graph reads it as a physical distance with _ZBufferParams based on the logical near and far.](../../Shared/Diagrams/depth-pipeline.svg)

### Every pass writes the same value

URP's Depth Priming draws only depth first, and the color pass uses `ZTest Equal` (only pixels whose depth is equal are drawn). If the `SV_Depth` of the color pass differs from that of the depth pass by even 1 ulp, that pixel is not drawn. The following rules therefore apply.

- Every pass that writes depth finds depth with the same function (`OmniRadialResolveFragmentDepth`, and `OmniFacePlaneDepth` in the face-plane method).
- `precise` is applied to the intermediate values so that the compiler does not rewrite them into a different instruction sequence for each pass.
- Direction normalization is written as `normalize` ($\mathbf{v}\cdot\operatorname{rsqrt}(\mathbf{v}\cdot\mathbf{v})$), and the form $\mathbf{v}/\lVert\mathbf{v}\rVert$ is not used. The latter compiles to a different instruction sequence in each pass, and depth could drift by a few ulp.
- A Shader Graph pass also carries the value that depth is derived from in a single varying and writes depth with the same formula.
- Even for a Camera that does not use logarithmic rendering, the clip coordinates are computed with the same `precise` function as in the depth pass.

The rule for the transform that writes depth is applied to a set of passes. It is never put into the color pass alone.

### Points and lines that do not write depth

Even with `ZWrite Off`, depth-tested points and lines need the same depth encoding as the target. Comparing projected depth directly with H2 can make an orbit behind a planet appear in front of it. When H2 is active, the SolarSystem demo encodes logical eye depth per pixel for minor-body points and orbit lines and supplies it through `SV_Depth`. The depth buffer stays unchanged.

### Code that reads depth

For H2 and linear depth, Omni keeps the attachment for depth tests and supplies a perspective-encoded sampling texture to standard URP effects. Avoid passing raw H2 values directly to `LinearEyeDepth`.

When a custom Render Graph pass reads `activeDepthTexture` directly, use point sampling and reconstruct the value with `OmniRadialResolveMappedViewFromAttachment`. Test for an exact zero to identify the H2 background. Very small positive D32 values can still represent geometry. Skip attachment decoding for copies already converted to perspective depth.

| Reader | How it converts back |
| --- | --- |
| Decal Projector | Recovers the mapped relative position using only the inverse projection and the Camera rotation, turns it into a logical-space difference (mantissa and exponent) with the inverse mapping, and then converts it back to a world position |
| Screen Space Shadows | Replaced with a generated Radial-aware shader that converts back in the same way as above ([How shadows are handled](shadows.md)) |
| Scene Depth in Fullscreen Graph | Recover physical depth from the perspective sampling copy. Pass the converted `SampleSceneDepth` value to `LinearEyeDepth` with `_ZBufferParams` based on logical Near and Far to get eye depth in metres |
| Depth Write in Fullscreen Graph | Recover physical eye depth from Eye, Linear01 or Raw and write it using the scene’s encoding. With H2 active, `OmniH2EncodeEye` encodes this depth |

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

### Previous encodings

$$
D = \operatorname{saturate}\!\left(\frac{x_z}{x_w}\right)
$$

Perspective depth comes directly from the projected values. Linear depth comes from the pixel's view-space depth and the camera's coefficients. Near and far clipping use the projected values.

### Conservative depth (selected Materials only)

An object whose Material enables it explicitly sets the clip-space $z$ of its vertices to $w/2$ so that the hardware does not clip at near and far, and the pixel shader tests the true near and far. $x, y, w$ are unchanged, so pixel positions and perspective interpolation do not change. The converted URP shaders use this path to clip at the logical near plane ([View Scale, near and far](view-scale-and-clipping.md#shaders-that-clip-at-the-logical-near-per-pixel)).

## Depth precision

### Distinguishable distance difference with previous encodings

For linear depth, a depth value step of $\Delta D$ resolves a render-space difference of $\Delta D\,(f_{hw}-n_{hw})$. D32 float has a value-dependent $\Delta D$. For perspective depth, the difference is:

$$
\Delta z = \frac{\Delta D}{\lvert dD/dz \rvert} = \Delta D\,\frac{z^2\,(f_{hw} - n_{hw})}{n_{hw}\,f_{hw}}
$$

In standard perspective projection, $z = d$. In Omni, $z = F(d)$ (along the line of sight at the center of the screen), so in terms of the difference in logical-space distance:

$$
\Delta d = \frac{\Delta z}{F'(d)}, \qquad \frac{\Delta d}{d} = \frac{\Delta z}{z}\cdot\frac{(1 + d\,M)\ln(1 + d\,M)}{d\,M}
$$

With reversed-Z float32 perspective depth, $\Delta z / z$ is nearly constant across distance. Linear depth changes how precision is distributed along the view. Standard perspective projection cannot draw beyond $f_{hw}$.

The figure under “How it differs from standard Unity” shows values at each distance.

## Limits

- The theoretical curves estimate storage precision. They exclude intersection errors and off-center rays. The standard and legacy perspective curves also estimate rounding in single-precision depth calculations.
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
