---
id: technical.depth
status: draft
description: Compare H2 D16, D24 and D32 with standard and legacy depth. Measure two-plate error and E25, and learn how passes write and recover the same depth.
translationOf: cf4ebc534b4bf286
---
# Depth buffer and depth precision

Omni uses H2 by default on eligible Direct3D 12 cameras. H2 stores the depth of the surface before mapping, measured along the camera's forward axis. It divides the range from logical Near to logical Far into a geometric progression. Doubling the distance doubles the width of one step.

[Explore two-plate errors](../../Shared/Interactive/largeworld-plate-gap/index.html) · [Compare relative precision across distances](../../Shared/Interactive/depth-precision/index.html)

## Key points

- The pixel shader reconstructs a point on the surface and writes the camera's encoded depth to `SV_Depth`.
- Every pass that writes depth (DepthOnly, DepthNormals, the color pass, Picking) computes the same formula in the same order and writes bit-for-bit the same value. This is so that no pixels are lost under URP's Depth Priming (depth is drawn first, and the color pass uses `ZTest Equal`).
- At the same logical Near and Far, the theoretical H2 step for D24 is about 1/256 of the D16 step. The D32 float step is about 1/63 of the D24 step. Encoding cannot recover precision lost in coordinate or intersection calculations.

## When H2 applies

With logical Near at 0.1 m and Far at $2^{95}$ m, one H2 D16 step at 50 km is about 52 m. At a gap of about 26 m, sampling positions uniformly within a step should give both plates the same depth code at about half the positions. If the last draw wins a tie, the average error across both draw orders is about 25%. The fraction of incorrect pixels at a fixed viewpoint can differ.

Direct3D support is limited to version 12. Vulkan, WebGPU and Metal are experimental targets. In the Editor or a Development Build, `-omniH2Experimental` enables H2 evaluation subject to reversed Z, an 8 KiB constant buffer and the required render formats. The flag does not guarantee activation or full feature support. The physical precision of the WebGPU D24 equivalent depends on the implementation.

- Use a standalone, non-stereo Game camera with logarithmic mapping centered on its own RadialCamera. The eye and culling center must coincide. Stacked cameras must also meet the conditions below. Use a finite perspective projection, positive logical Near, finite logical Far at least twice Near, and a finite logarithm of View Scale.
- Use Direct3D 12 for default activation. All targets require standard URP Forward or Forward+. Disable Tile Only and GPU Resident Drawer occlusion culling in cameras. Rendering to R32 float and the depth copy shader must be supported. If you specify a target, use a 2D color Render Texture.
- A D16 Depth Attachment Format allows D16, D24 or D32 float for the prepass. Stencil does not change the H2 distribution at a given depth precision. Check the actual format because Unity may substitute another format on your device.
- For a D24 Depth Attachment Format on the Renderer, the Depth Texture Format used for a prepass must be D24 or D32 float. A D32 float attachment requires a D32 float prepass. Omni resolves Default before checking the formats.

In a Camera Stack, each camera is decided by whether it shares depth with another camera.

- An Overlay camera with Clear Depth enabled does not use the depth of earlier cameras. It uses H2 when the other conditions are met.
- An Overlay camera with Clear Depth disabled compares against the depth of earlier cameras. That camera and every camera drawn before it use the previous encoding, so that the compared values have the same form. Cameras after it can use H2 if every later camera has Clear Depth enabled.
- Cameras that share depth use the same rendering Far, the farthest value any of them needs. Depth comparisons therefore stay correct when only some of the stacked cameras render shadows. Each camera still clips at its own logical Far.
- Disabled Overlay cameras are ignored.

Other cameras use the previous encoding for the entire camera. Eligible D24 cameras retain uniform render-space depth steps. Other configurations use projected depth. Identity and observer views do not use H2. To compare the previous encoding, launch the Editor or a Development Build with `-omniLegacyDepth`. Release builds ignore this argument.

With logical Near at 0.3 m and Far at $2^{95}$ m, one theoretical H2 step at 50 km is about **51.2 m** for D16, **20.0 cm** for D24 and **3.17 mm** for D32 float. The two-plate test measures the fraction of overlapping pixels that incorrectly show the rear plate. It averages this fraction across both draw orders. The **E25** interval spans a gap where the average exceeds 25% and one where it falls to 25% or below. For example, 50% in one order and 0% in the other average to 25%. The interval depends on camera position. It differs from the theoretical step width and does not guarantee stable separation.

With a skybox and H2 D32, Omni draws the sky into the color target before opaque objects. This prevents a projected sky depth from covering foreground objects encoded with H2. If a custom Renderer Feature draws the background, check its draw order and depth encoding.

## Why thin plates swap order in LargeWorld.unity

In the development project, open `Omni → Verification → LargeWorld Depth Resolution` and select **E25 一覧** to compare saved plate measurements. To overlay the results, open Game View and select `Omni → Verification → LargeWorld Depth Resolution in Game View`. The distributed Core does not include this tool.

With `LargeWorld.unity` active, the line above the table shows the current depth from Main Camera to the center of the red plate and the center-to-center spacing of the red and blue plates. Both measurements are projected along the camera's viewing direction and change as you turn the camera. The spacing does not subtract plate thickness.

**測定距離** is the camera distance used for the gap search. **E25 板間隔** brackets the gap where the fraction of pixels showing the rear plate, averaged over both draw orders, crosses 25%. Choose a fixed gap under **距離探索の指定すき間** to see its measured distance interval under **E25 到達距離**. These fixed-position results do not track the live scene or guarantee separation throughout the interval. Select **統計 E25** for the average across 128 positions.

In **性能**, choose the object count, camera motion and rendering path. This tab shows saved timings. The counts beside GPU time indicate valid measurements and issued samples. Transfer figures cover relative coordinates and the H2 table only.

When the gap is smaller than one depth step at the plates' distance, both plates can round to the same value at some camera positions. As the camera moves, one plate may cross a rounding boundary first, making the nearer plate visible again. Compare how often the rear plate appears and how often pixels change color during motion separately. The rear plate can appear less often while the image flickers more.

In `LargeWorld.unity`, a nearer red plate and a farther blue plate cover the same pixels. When both depths round to the same value, the Reversed-Z `GreaterEqual` test lets the last draw determine the visible color. A GPU trace taken after the origin shift found red and blue swapping in the pair placed roughly 50 km ahead with a 5 cm gap. In some pixels, single-precision calculations of the mapped position lost or reversed the depth difference before the depth buffer stored it.

In perspective views, the face-plane method uses the same ray for all surfaces at a pixel and maps the distance to each intersection. This reduces depth reversals caused by rounding when computing a direction from each intersection. Mapped distances or depth values can still round to the same number. For closely spaced plates, check that the nearer surface stays visible in both draw orders.

The face-plane method measures the depth of each intersection along the forward axis of the camera before mapping. It discards hits in front of the logical near plane or beyond the logical far plane. This clips a large floor crossing the far plane pixel by pixel.

### Explore two-plate errors

Start at **50 km with a 5 cm gap and H2 D24**. Switch between “Red → blue” and “Blue → red.” The center color models one fixed viewpoint. When the two depths tie, the last plate drawn wins. Switching the order leaves the average error across both orders unchanged.

Select **E25** to set the gap to about half a theoretical step. E05 and E01 target 5% and 1% mean error. Switch to D16 and D32 at the same distance to see how many steps the same gap covers. The upper section contains saved measurements. Changes to the calculator below leave these measurements intact.

In **Measured error**, the horizontal axis shows the gap and the vertical axis shows the mean error across both draw orders. Circles mark Renderer, diamonds mark production BRG, and the dashed line models evenly distributed positions. Clear “Zoom to E25” to see the full range of sampled gaps. Use the slider to select individual observations where points overlap.

**To see how the mean reaches 25%**, select 50 km, the 128-position mean, and H2 D24. Choose the right-hand Renderer button. At a gap of about 10.096 cm, drawing the front plate first gave 50% error. Drawing the back plate first gave 0%. Their mean was 25%. A separate depth comparison showed 50% correctly ordered, 50% tied, and 0% reversed. Draw order mattered because the plate drawn last won each tie.

Open **Compare measured gaps for 25%, 5% and 1% error** below the graph. At 1 au with production BRG and H2 D32, the upper ends of the measured intervals are about 4.79 km, 8.66 km and 9.49 km, averaged over 128 positions. At a fixed position 50 km away, a single jump can cross several thresholds. Check both endpoint errors in each row.

<iframe class="omni-interactive" src="../../Shared/Interactive/largeworld-plate-gap/index.html" title="Measured and theoretical two-plate errors and E25" loading="lazy" height="1800"></iframe>

[Open the chart on its own](../../Shared/Interactive/largeworld-plate-gap/index.html)

### How much space to leave between the plates

Here are the results at 50 km for a logical Near of 0.1 m and Far of $2^{95}$ m. Let $s$ be the width of one step and $g$ the gap. With positions evenly distributed within a step and no depth inversions, the tie rate is approximately $\max(0,1-g/s)$. Only one draw order shows the rear plate on a tie, so the mean error across both orders is half the tie rate.

| Format | Theoretical step | Theoretical E25 | Measured E25, Renderer | Measured E25, production BRG |
| --- | ---: | ---: | ---: | ---: |
| H2 D16 | 52.02 m | 26.01 m | 25.81–25.86 m | 25.81–25.86 m |
| H2 D24 | 20.31 cm | 10.16 cm | 10.08–10.10 cm | 10.23–10.27 cm |
| H2 D32 | 3.224 mm | 1.612 mm | 1.606–1.612 mm | 1.599–1.603 mm |

We measured LargeWorld with Unity 6000.6.12f1, Direct3D 12, a GeForce RTX 4060 Ti, Lit and View Scale 1. Run IDs were `20261221-055655-462` for Renderer and `20261221-060002-724` for production BRG. We averaged the two draw orders at each of 128 positions per format and then averaged across positions. The lower endpoint exceeded 25% error and the upper endpoint reached 25% or less. The interval width reflects the search resolution.

**A fixed viewpoint can give a different result.** At a single position under the same conditions, Renderer D16 crossed the threshold at about 7.33–7.35 m (run `20261221-055138-085`). The distance to the next code depends on where the plate lies within the current bin. The measured E25 reach section holds the gap constant and shows a local interval across the 25% threshold. Some samples farther away may meet the threshold again.

**The gain from D24 to D32** is the base-2 logarithm of the D24 E25 gap divided by the D32 E25 gap. A 6-bit gain corresponds to a gap about 1/64 as wide. The theoretical gain is about 5.9773 bits. Giving equal weight to 50 km, 1 au, 1 light-year and about 80% of the logical limit, the mean was 5.9695–5.9780 bits for Renderer and 5.9680–5.9758 bits for production BRG. At about 80% of the limit, the BRG result uses the corrected ray test for large objects. The two D32 intervals meet at one endpoint. The fixed-position result shown at that distance predates the correction. These results cover only the four measured distances. Expand the test conditions in the chart for the run IDs.

The horizontal axis shows forward distance from logical Near to Far and the vertical axis shows the gap in cm. Each curve represents one depth step. Move the handle horizontally for distance and vertically for gap. The legacy options compare storage steps for linear D24 and perspective D32. Their noise pattern is illustrative. Check both draw orders in your scene, including screen edges and camera motion.

## Compare D24 and D32 steps with two plates

Imagine two plates covering the same pixel. To keep the nearer one visible, the values written to the depth buffer must still differ. The figure starts with H2. Change Encoding to Legacy Omni to see how much finer H2 makes the D32 step. Legacy GPU captures shows images recorded before H2, where you can swap which plate was drawn last.

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-format-test/index.html" title="How close can two plates be before they tie?" loading="lazy" height="940"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/depth-format-test/index.html)

This worked example fixes Near at 0.1 m, View Scale at 1 and the plate at a compressed view depth of 11.75 m (a logical distance of about 3.44 km). Step lengths are in render space. The H2 logical Far is the distance whose mapped value times 1.05 equals Render Far, up to the representable limit of $2^{95}$ m.

| Render Far | Method | One D24 step | One D32 float step | D32 advantage |
| --- | --- | ---: | ---: | ---: |
| 20 m | H2 | 1.33 µm | 0.0212 µm | 63.0 times (5.98 bits) |
| 20 m | Legacy (D24 linear, D32 perspective) | 1.19 µm | 0.32 µm | 3.71 times (1.89 bits) |
| 100 m | H2 | 5.86 µm | 0.0930 µm | 63.0 times (5.98 bits) |
| 100 m | Legacy (D24 linear, D32 perspective) | 5.95 µm | 0.64 µm | 9.27 times (3.21 bits) |

D32 float values crowd toward zero, and legacy perspective depth left many of them unused. H2 assigns distance to the order of the values instead of their size, so all 1,056,964,608 D32 steps are spread by equal ratios. D24 has 16,777,214 steps, so the difference is $\log_2(1056964608 / 16777214) \approx 5.98$ bits at every distance.

For D24 alone, legacy linear depth can be slightly finer at this distance. H2 keeps the relative step size even from near to far.

The legacy GPU plate test held diagnostic Far at 101. Swapping draw order changed 238 pixels with D32 perspective and 911 with D32 linear, versus 1,070 with D24 perspective and 911 with D24 linear. For each format, legacy Omni used the encoding with fewer changed pixels: perspective for D32 and linear for D24. The H2 measurements are in the plate-gap section above. In custom passes, use the same camera encoding when reading and writing depth.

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

### Numerical examples for legacy depth

The ratio $\Delta d / d$ of distinguishable distance differences, computed with the formulas above in double precision. Conditions: $n_c = 0.3$, $f_c = 1000$, $N = 0.3$ m ($M = 1$), default logical far, vertical field of view 60° and 16:9 (Omni's $n_{hw} = 0.3556$, $f_{hw} = 99.75$), reversed Z, along the line of sight at the center of the screen. $\Delta D$ is an estimate taken as the larger of the storage step and the rounding when the depth value is computed once in float (the larger term of the formula × $2^{-24}$). It does not include rounding in the mapping computation.

| Distance $d$ | Standard (D32 float) | Legacy Omni (D32 float, perspective) | Standard (D24) | Legacy Omni (D24, linear) |
| --- | --- | --- | --- | --- |
| 1 m | $9.9\times10^{-8}$ | $1.2\times10^{-7}$ | $2.0\times10^{-7}$ | $8.2\times10^{-6}$ |
| 10 m | $6.2\times10^{-8}$ | $1.9\times10^{-7}$ | $2.0\times10^{-6}$ | $4.5\times10^{-6}$ |
| 100 m | $7.8\times10^{-8}$ | $3.2\times10^{-7}$ | $2.0\times10^{-5}$ | $4.1\times10^{-6}$ |
| 900 m | $6.0\times10^{-8}$ | $7.0\times10^{-7}$ | $1.8\times10^{-4}$ | $4.1\times10^{-6}$ |
| $6.371\times10^{6}$ m (radius of the Earth) | Cannot be drawn | $9.3\times10^{-7}$ | Cannot be drawn | $4.1\times10^{-6}$ |
| $1.496\times10^{11}$ m (1 astronomical unit) | Cannot be drawn | $1.5\times10^{-6}$ | Cannot be drawn | $4.1\times10^{-6}$ |
| $9.461\times10^{15}$ m (1 light year) | Cannot be drawn | $2.2\times10^{-6}$ | Cannot be drawn | $4.1\times10^{-6}$ |
| $2^{95}$ m | Cannot be drawn | $3.9\times10^{-6}$ | Cannot be drawn | $4.1\times10^{-6}$ |

Which depth format is used is decided by the Graphics API (`UNITY_REVERSED_Z`) and the URP settings. This table assumes Direct3D 12 with reversed Z and no H2. With H2 and the same logical Near and Far, $\Delta d / d$ is about $4.0\times10^{-6}$ for D24 and $6.3\times10^{-8}$ for D32 float at every distance.

### Try it

The vertical axis shows one step divided by distance. Lower curves indicate finer separation. Keep logical Near and Far fixed and vary the distance. The three H2 curves stay flat while the step and estimated E25 gap in the table grow in proportion to distance. The format selector applies to standard and legacy perspective depth.

<iframe class="omni-interactive" src="../../Shared/Interactive/depth-precision/index.html" title="Compare depth precision" loading="lazy" height="1190"></iframe>

If the tool does not appear, [open it on its own](../../Shared/Interactive/depth-precision/index.html).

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
