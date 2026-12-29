---
id: technical.view-scale-and-clipping
status: draft
description: The meaning of View Scale M = Camera near ÷ logical near, why the logical near plane cannot be one hardware plane, the safe near and the center under-clip, and how the logical far and the actual far are chosen.
translationOf: 4a6d7b6bede0bc09
---
# View Scale, near and far

Omni's logarithmic rendering treats the camera's near and far separately in logical space (unmapped) and in render space (mapped). This page defines how the View Scale $M$ is determined and where the near and far surfaces actually clip.

The mapping itself is defined in [The radial logarithmic mapping](radial-mapping.md).

## Key points

- $M = n_c / N$. $n_c$ is the Near in the Camera Inspector (render space), and $N$ is `RadialCamera.nearClip` (logical space, in m). Omni does not rewrite $n_c$.
- When you add a `RadialCamera`, its logical near starts at the Camera's Near. Re-enabling the same component keeps any later edits. Reopening the scene also keeps values saved in the scene.
- The mapping also compresses the very near range, so the logical near plane cannot be represented by a single hardware near plane. Omni places the hardware near at a position $n_{hw}$ that does not over-clip the corners of the screen. As a result, at the center of the screen things remain slightly in front of the logical near (the center under-clip).
- The logical far $L$ takes effect in two ways: a per-object test (a sphere in logical space) and the hardware far (chosen from the mapped distance $F(L)$). With the face-plane method, and on cameras with H2 enabled, pixels are also clipped at the logical far plane.

## Symbols

| Symbol | Meaning | Unit |
| --- | --- | --- |
| $n_c$ | Near in the Camera Inspector (`Camera.nearClipPlane`). Render space | Unity distance units |
| $f_c$ | Far in the Camera Inspector (`Camera.farClipPlane`). Render space | Unity distance units |
| $N$ | Logical near (`RadialCamera.nearClip`). Logical space | m |
| $L$ | Logical far (`RadialCamera.farClip`). Logical space | m |
| $M$ | View Scale. $M = n_c / N$ | Unity distance units ÷ m |
| $F(d)$ | The mapping. $F(d) = \log_2(1 + d\,M)$ | Unity distance units |
| $\theta$ | Angle between a pixel's line of sight and the camera's forward direction | rad |
| $\theta_c$ | $\theta$ at the corner pixel of the screen (the diagonal of the frustum) | rad |
| $n_{hw}$, $f_{hw}$ | The near and far used in the GPU projection matrix during rendering. Render space | Unity distance units |

## Definition

### View Scale

$$
M = \frac{n_c}{N}, \qquad \log_2 M = \log_2 n_c - \log_2 N
$$

- $n_c$ is the value the user sets in the Inspector. The near ($n_{hw}$) that Omni synchronizes to the Camera only while rendering is a result of the mapping, so it is never fed back into the numerator of $M$.
- Making $N$ smaller makes $M$ larger, and near things are drawn larger. For example, with $n_c = 0.1$ and $N = 10^{-9}$ m, $M = 10^{8}$, and the near surface stands for 1 nm in logical space. You can draw extremely small objects without lowering the Camera's near.
- The mapping starts to bend at a logical distance of about $1/M$. $M$ multiplies the distance before it enters the mapping, so changing $M$ moves the bend with it.

### The logical near plane

The logical near is not a sphere of distance from the center of the mapping (the eye). It is a plane perpendicular to the camera's forward direction.

$$
\text{visible} \iff (\mathbf{P} - \mathbf{E}) \cdot \hat{\mathbf{f}} \ge N
$$

$\mathbf{P}$ is a point of the object, $\mathbf{E}$ is the eye, and $\hat{\mathbf{f}}$ is the camera's forward direction (logical space).

### Why one hardware plane cannot represent it

On the line of sight of a pixel at angle $\theta$, the point that meets the logical near plane is at distance $N / \cos\theta$ from the eye. The mapping does not change direction, so the depth of that point after mapping (its component along the forward direction in render space) is:

$$
z_{N}(\theta) = F\!\left(\frac{N}{\cos\theta}\right)\cos\theta
$$

$F$ is a concave function through the origin ($F(x)/x$ decreases in $x$), so $z_N(\theta)$ gets smaller as $\theta$ gets larger. The mapped logical near is a curved surface that lies farthest at the center of the screen. The hardware near is a plane, so the two cannot be made to coincide. Even with $M = 1$ the mapping is not the identity (the slope at the origin is $1/\ln 2$), so this difference is always present.

![The upper half of the view frustum seen from the side. Left is logical space: the logical near plane (blue) and the position where the hardware near actually clips (orange). Right is render space: the hardware near plane (orange) and the curve obtained by mapping the logical near plane (blue). The two touch at the corner of the screen. Values: n_c = 0.3, N = 0.3, field of view 60°, 16:9.](../../Shared/Diagrams/logical-near-and-camera-near.svg)

### The safe near

So that no point beyond the logical near plane is clipped at any pixel, Omni sets the hardware near to the value at the corner of the screen.

$$
\cos\theta_c = \frac{1}{\sqrt{1 + t_v^2 + t_h^2}}, \qquad t_v = \tan\frac{\phi_v}{2},\; t_h = t_v \cdot a
$$

$$
n_{hw} = F\!\left(\frac{N}{\cos\theta_c}\right)\cos\theta_c
$$

$\phi_v$ is the vertical field of view and $a$ is the aspect ratio (width ÷ height). For a Camera that uses a Physical Camera lens, the corner of the asymmetric frustum is obtained from the projection matrix and used for $\cos\theta_c$.

At a pixel at angle $\theta$, the depth in logical space at which the hardware near actually clips is:

$$
z_{\text{clip}}(\theta) = \cos\theta \cdot F^{-1}\!\left(\frac{n_{hw}}{\cos\theta}\right) \le N
$$

Equality holds at the corner of the screen ($\theta = \theta_c$). At other pixels, points in front of the logical near also remain unclipped.

### Center under-clip

At the center of the screen ($\theta = 0$), the amount by which the clip position moves in front of the logical near is expressed as a ratio. It is the value shown in the Inspector as Center Under-clip.

$$
u = 1 - \frac{F^{-1}(n_{hw})}{N}
$$

Since $N\,M = n_c$, $F(N/\cos\theta_c) = \log_2(1 + n_c/\cos\theta_c)$. Therefore $n_{hw}$ and $u$ are **determined only by the Camera near $n_c$ and the field of view, and do not depend on the logical near $N$**. When $n_c$ is well below 1, the mapping is close to a uniform magnification near the origin, so $u$ approaches 0.

### Shaders that clip at the logical near per pixel

The converted URP shaders (Lit, Simple Lit, Baked Lit, Unlit and their depth and normals passes) do not rely on the hardware near. They clip at the logical near plane in the pixel shader.

- The vertex shader sets the clip-space $z$ to $w/2$ so that the hardware does not clip at near and far (`OmniRadialLogicalNearRasterClip`, and `OmniFacePlaneRasterClip` in the face-plane method).
- The pixel shader obtains the logical-space depth $(\mathbf{P}-\mathbf{E})\cdot\hat{\mathbf{f}}$ of the point on the pixel's surface and discards the pixel if it is in front of $N$. On the far side, with the face-plane method and on cameras with H2 enabled, it discards pixels beyond the logical far plane. Otherwise it discards pixels whose mapped depth exceeds the hardware far (the fourth argument `true` of `OmniRadialResolveFragmentDepth`, and `OmniFacePlaneDepth`).

This processing works on a perspective Camera whose eye is at the center of the mapping (the observer camera, orthographic projection and rigid-anchored objects are excluded). A shader without this processing, and a Shader Graph when H2 is disabled, is clipped at the hardware near $n_{hw}$, so things remain in front by the amount of the center under-clip.

### Logical far

The logical far $L$ takes effect on two paths.

1. **Per-object test (CPU)**: An object is not drawn if it can be proven that the distance from the eye to the nearest point of its bounding box is greater than $L$. The comparison is a distance in logical space (a sphere). When the test cannot decide, it leans toward drawing.
2. **Hardware far (GPU)**: The far is chosen so that the mapped distance $F(L)$ falls inside the projection range.

$$
f_{\text{need}} = \min\!\left(1.05\,F(L),\; 10^{6}\right)
$$

For supported perspective cameras in Logarithmic Rendering, Omni uses $f_{\text{need}}$ as the base render far and includes requirements from lights or auxiliary rendering. The authored Camera Far $f_c$ is restored after rendering.
When URP shadows are enabled for a camera, Omni also accounts for the shorter of the URP Asset's Shadow Distance and the authored Camera Far when determining the render far.

For monoscopic game cameras using automatic projection with Forward, the authored Camera Far also limits the main light's shadows when it is within the configured shadow distance. Omni retains the logarithmic depth projection and the expanded culling volume used to select visible objects.

$$
\frac{f_{hw}}{n_{hw}} > 2^{20} \;\Rightarrow\; f_{hw} = n_{hw}\cdot 2^{20}
$$

- The last formula is an upper limit that keeps the single-precision perspective projection matrix from degenerating. It protects the near and shrinks only the far.
- On a Camera that renders with the mapping, when the far is too short only for the range lit by point lights and spot lights, the ratio limit is relaxed to $2^{22}$ and the far is extended to the depth the light needs.
- When Forward+ reflection probe blending and the atlas are enabled, Omni preserves probes whose entire influence volume would fall beyond the shortened rendering far plane. This applies to probes that intersect the authored camera frustum and respects the authored far plane and the usual projection precision limit. The logical far still controls how far objects are drawn.
- The hardware far is a plane. Unless it is shrunk by the limits ($10^{6}$ and the ratio limit), $f_{hw}$ is at least 5% beyond $F(L)$, so the far never clips a point inside the logical far sphere. Conversely, a point slightly outside the logical far can remain as a pixel (when neither the per-object test nor the per-pixel clip at the logical far removes it).

The default logical far is the largest representable value (about $3.96\times10^{28}$ m), which is effectively unlimited.

When Omni Manager automatically adds a `RadialCamera` to an ordinary game camera, it initializes the logical far plane from the original Far value. For example, a 10 m limit stays at 10 m after conversion. Increase the logical far distance to see farther. Later changes to the original Far do not propagate. Manual attachment and cameras with an `Omni.Logical.Transform` on the camera or an ancestor keep the default. Existing `RadialCamera` settings are preserved.

## The forms the implementation evaluates

- $M$ is not formed as a real number. $\log_2 M = \log_2 n_c - \log_2 N$ is computed in single precision (`EffectiveLog2ViewScale`). If the value is not finite, it is set to 0 ($M = 1$).
- $n_{hw}$ is computed in the $\log_2$ domain. $\log_2(N/\cos\theta_c) = \log_2 N - \log_2\cos\theta_c$ is fed into the mapping, and the result is multiplied by $\cos\theta_c$ and a rounding margin $(1 - 10^{-6})$.

$$
n_{hw} = F\!\left(2^{\,\log_2 N - \log_2 \cos\theta_c}\right)\cos\theta_c\,(1 - 10^{-6})
$$

- When it cannot be determined (`RadialCamera` is disabled, the field of view is invalid, or a value is not finite), the Camera's near is used as it is.
- $n_{hw}$ and $f_{hw}$ are put into the projection matrix only while each Camera renders, and are restored afterward. When the result of the mapping matches the Camera's values (the identity region), they are not overwritten.
- In the logical Scene View, the Near and Far properties are also synchronized so that the frustum Unity's CPU culling builds matches the GPU projection.

## Limits

- An orthographic Camera does not map, so the near handling on this page applies only to perspective Cameras.
- The absolute upper limit of the hardware far is $10^{6}$. On cameras whose render far comes from the logical far, a larger $f_c$ is not used as the base render far.
- The per-object logical far test works on a Camera whose eye is at the center of the mapping (egocentric display). It is not used for the observer camera.

## Numerical examples

Values computed from the formulas above in double precision. For a vertical field of view of 60° and an aspect ratio of 16:9, $\theta_c = 49.66°$ and $\cos\theta_c = 0.64728$.

| $n_c$ | $N$ | $M$ | $n_{hw}$ | $F(N)$ | $F^{-1}(n_{hw})$ | Center under-clip |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 0.3 | 0.3 m | 1 | 0.35562 | 0.37851 | 0.27953 m | 6.82 % |
| 0.3 | $10^{-3}$ m | 300 | 0.35562 | 0.37851 | $9.318\times10^{-4}$ m | 6.82 % |
| 0.1 | $10^{-9}$ m | $10^{8}$ | 0.13415 | 0.13750 | $9.745\times10^{-10}$ m | 2.55 % |

With the same $n_c = 0.3$ and $N = 0.3$ m, changing only the field of view gives 14.3 % at a vertical field of view of 90° (16:9) and 0.94 % at 30° (1:1).

The logical far is as follows. $f_{hw}$ assumes $f_c = 1000$, URP shadows enabled, Shadow Distance 50, and no extra requirement from lights or reflection probes.

| $M$ | $L$ | $F(L)$ | $f_{\text{need}}$ | $f_{hw}$ |
| --- | --- | ---: | ---: | --- |
| 1 | Default (about $3.96\times10^{28}$ m) | 95.000 | 99.750 | 99.750 |
| $10^{8}$ | Default | 121.58 | 127.65 | 127.65 |
| 1 | $10^{4}$ m | 13.288 | 13.952 | 50 (shadow distance) |

## Try it

Move Near, the field of view, the screen shape and the logical far to see how $n_{hw}$, the center under-clip and the far are determined. The figure shows the default case, $M = 1$.

<iframe class="omni-interactive" src="../../Shared/Interactive/view-scale-explorer/index.html" title="Near and far explorer" loading="lazy" height="1100"></iframe>

If the tool does not appear, [open it on its own](../../Shared/Interactive/view-scale-explorer/index.html).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Definition and derivation of $M$, the logical near plane, default values | `Assets/Omni/Core/Runtime/RadialCamera.cs` | `nearClip`, `farClip`, `EffectiveLog2ViewScale`, `DefaultNearClip`, `DefaultFarClip` |
| The angle at the corner of the screen, the safe near, the center under-clip | `Assets/Omni/Core/Runtime/Logical/NearClipMath.cs` | `TryGetPerspectiveCosMinAngle`, `TryGetSafeRenderNear`, `SafeRenderNearGuard`, `TryGetCenterUnderClipRatio`, `TryGetSignedNearDistance` |
| How the hardware near and far are chosen, the corner angle of a physical camera | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `UpdateClipPlaneOverride`, `ResolvePerspectiveSafeRenderNear`, `TryGetPhysicalPerspectiveCosMinAngle`, `TryGetRadialFarRequirement`, `FarClipMarginFactor` (1.05), `MaxFarClipPlane` ($10^6$) |
| Upper limits on the far-to-near ratio | `Assets/Omni/Core/Runtime/RadialProjectionContract.cs` | `MaxSafeCullingFarNearRatio` ($2^{20}$), `MaxSafeLightFarNearRatio` ($2^{22}$), `TryCondition` |
| The per-object logical far test | `Assets/Omni/Core/Runtime/Render/RadialShellPolicy.cs` | `TryClassifyBounds`, `ShouldRemainVisible` |
| The per-pixel logical near test | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialLogicalNearRasterClip`, `OmniRadialResolveFragmentDepth` |
| The test in the face-plane method | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | `OmniFacePlaneRasterClip`, `OmniFacePlaneDepth` |
| Writing into the converted URP shaders | `Assets/Omni/Core/Editor/Manager/Hlsl/HlslRadialDepthRewrite.cs` | `FragmentDepthAssignment` |
| How responsibilities for the values are divided | `DevelopmentDocs/LogicalNearClip仕様.md` | "Independent values and responsibilities", "Camera and restoration" |

## Related

- [The radial logarithmic mapping](radial-mapping.md): the mapping $F$ and its inverse
- [Depth buffer and depth precision](depth.md): the precision of depth built from $n_{hw}$ and $f_{hw}$
- [Vertex transform and large triangles](vertex-transform.md): per-pixel depth and clip coordinates that are not clipped by the rasterizer
- [Camera](../02_UserGuide/camera.md): settings in the Inspector
- [RadialCamera](../APIReference/CSharp/Runtime/components/radial-camera.md): `nearClip`, `farClip`, `SetViewScale`
