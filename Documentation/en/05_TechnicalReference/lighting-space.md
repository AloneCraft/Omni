---
id: technical.lighting-space
status: draft
description: Rasterization uses the mapped position while lighting uses the unmapped (physical) position, how normals and view directions are handled, how lights are placed, the spaces of Light Probes, APV and Lightmaps, and stopping on paths that cannot be given physical lighting data.
translationOf: 13f4c4969b226b22
---
# The space lighting is evaluated in

In Omni's logarithmic rendering, where a pixel is drawn (rasterization) and how that pixel is lit (lighting) are computed in different spaces. This page defines the position, normal and view direction passed to lighting, and shows how the spaces of baked lighting data correspond.

## Key points

- Rasterization uses the mapped position $\mathbf{p}'$, and lighting uses the unmapped physical position $\mathbf{p}_{\text{phys}}$. Normals and view directions also use unmapped values. A normal transformed by the mapping's Jacobian is not used for lighting.
- For an egocentric Camera the mapping preserves the direction of the line of sight, so the lighting result is the same as in standard rendering. Inside the safe zone, position, occlusion, lighting, shadows and Lightmaps are guaranteed to produce the same image as standard rendering.
- A Lit path that cannot be given physical lighting data correctly stops without producing plausible-looking lighting (Fail Closed).

## Symbols

| Symbol | Meaning | Space |
| --- | --- | --- |
| $\mathbf{p}$ | Difference from the eye to the point on the pixel's surface | Logical space (unmapped) |
| $\mathbf{p}'$ | $\hat{\mathbf{u}}\,F(\lVert\mathbf{p}\rVert)$. The raster position | Render space (mapped) |
| $\mathbf{p}_{\text{phys}}$ | $\mathbf{p} + \mathbf{c}_{\text{unity}}$. The position for lighting, shadows and probes | Physical position (in the form of Unity world coordinates) |
| $\mathbf{c}_{\text{unity}}$ | Position of the Unity Camera (`_WorldSpaceCameraPos`) | Unity world coordinates |
| $\mathbf{n}$ | Unmapped normal | Logical space |
| $\mathbf{v}$ | Direction from the surface to the eye, $-\mathbf{p}/\lVert\mathbf{p}\rVert$ | Logical space |
| $\mathbf{L}$ | Position of a light | Physical position |

## Definition

### The two spaces

![Left is render space (mapped). SV_Position and SV_Depth are written at the point p′ on the line of sight from the eye E. Right is logical space (unmapped). At the point p on the same line of sight, lighting uses the normal n, the light direction l = L − p and the view direction v = −(p − E).](../../Shared/Diagrams/lighting-evaluation-space.svg)

| Quantity | Rasterization (mapped) | Lighting (unmapped) |
| --- | --- | --- |
| Position | $\mathbf{p}'$ (`SV_Position`, `SV_Depth`) | $\mathbf{p}_{\text{phys}}$ |
| Normal, tangent | Not used | $\mathbf{n}$, the tangent (transformed by the inverse transpose of the object's basis and by the basis) |
| View direction | Not used | $\mathbf{v} = -\mathbf{p}/\lVert\mathbf{p}\rVert$ |
| Shadow coordinates | With Screen Space Shadows, the pixel position | Built from $\mathbf{p}_{\text{phys}}$ |

### Position

$$
\mathbf{p}_{\text{phys}} = (\mathbf{P} - \mathbf{E}) + \mathbf{c}_{\text{unity}}
$$

$\mathbf{P} - \mathbf{E}$ is the logical-space difference converted back to `float`, and $\mathbf{c}_{\text{unity}}$ is the position of the Unity Camera. Inside the safe zone, this is the same point as `TransformObjectToWorld`. Outside the safe zone, even though the Unity `Transform` is only a copy, the side that casts shadows, the side that receives them and URP's shadow matrices lie in the same space.

**It is found per pixel.** If the physical positions of the vertices were interpolated, they would be interpolated on the mapped triangle, so on a large triangle they would point to a different point on the original surface. Omni recovers the point on the pixel's surface in the same way as for depth and builds $\mathbf{p}_{\text{phys}}$ from it (`OmniRadialReconstructPhysicalWorldPosition` with logarithmic depth interpolation, and the value of the intersection $\mathbf{X}$ plus $\mathbf{c}_{\text{unity}}$ with the face-plane method).

### Normal and view direction

$$
\mathbf{n} = \operatorname{normalize}\!\left(B^{-\mathsf T}\,\mathbf{n}_{\text{OS}}\right), \qquad \mathbf{v} = -\frac{\mathbf{P} - \mathbf{E}}{\lVert\mathbf{P} - \mathbf{E}\rVert}
$$

$B$ is the basis from object coordinates to logical space, and $\mathbf{n}_{\text{OS}}$ is the object-space normal.

- A normal transformed by the inverse transpose of the mapping's Jacobian $J$ ([The radial logarithmic mapping](radial-mapping.md#local-scale-factors)) is used only by diagnostic displays that show the mapped shape. URP's normal entry point (`GetVertexNormalInputs`) is replaced so that it returns the unmapped normal.
- The view direction is built not from the mapped position but from the logical-space difference. If it were built from the mapped position, the on-screen position compressed by the mapping would mix into the view direction.
- The `View Direction` node of Shader Graph is replaced at conversion time with a Custom Function that returns the unmapped view direction.

For an egocentric Camera the mapping preserves the direction of the line of sight, so $\mathbf{v}$ points in the same direction as in standard rendering.

### Position of lights

Lights are also placed at physical positions.

- A point light or spot light outside the safe zone is placed, for each rendering Camera, at "the Camera's original position + the logical-space difference" (a display copy).
- URP discards lights farther than the far, so for a Camera that renders with the mapping, the far is extended to the range lit by point lights and spot lights (up to the near-to-far ratio limit of $2^{22}$. [View Scale, near and far](view-scale-and-clipping.md#logical-far)).
- Additional lights in Forward (not Forward+) are passed in a per-object list, so the bounds passed to Unity's standard culling also include the unmapped range.

### Space of baked lighting data

Baked lighting data is looked up with coordinates in a finite space (the baked space). In a Scene where the display Root has been moved, components state explicitly how the display space corresponds to the baked space.

| Data | Component | How the correspondence is made |
| --- | --- | --- |
| Light Probe | [OmniLightProbeSpace](../APIReference/CSharp/Runtime/lighting/omni-light-probe-space.md), [OmniLightProbeSpaceRequirement](../APIReference/CSharp/Runtime/lighting/omni-light-probe-space-requirement.md) | Maps local coordinates of the display Root to coordinates of the Root in the baked space (`OmniLightProbeSpace.TryToBakedPosition`). Scene BRG interpolates Light Probes at this physical point |
| APV (Adaptive Probe Volume) | [OmniAdaptiveProbeVolumeSpace](../APIReference/CSharp/Runtime/lighting/omni-adaptive-probe-volume-space.md), [OmniAdaptiveProbeVolumeSpaceRequirement](../APIReference/CSharp/Runtime/lighting/omni-adaptive-probe-volume-space-requirement.md) | Maps only the translation, using URP's official `ProbeVolumesOptions.worldOffset` |
| Baked spaces of Reflection Probes, APV and Lightmaps | [OmniLightingSpace](../APIReference/CSharp/Runtime/lighting/omni-lighting-space.md) | Takes the difference from the Logical origin and then converts it to finite coordinates (`OmniLightingSpace.TryToLightingPosition`, and the reverse is `OmniLightingSpace.TryToLogicalPosition`) |

The APV correspondence is not applied in these cases (`OmniAdaptiveProbeVolumeSpace.TryEvaluate` returns the reason and removes the override).

- The display Root and the Root of the baked space differ in rotation or scale (by more than $10^{-5}$)
- Two or more valid APV correspondences exist at the same time
- The dedicated Volume is not enabled, Global, weight 1, blend 0 and at the reserved priority (`OmniAdaptiveProbeVolumeSpace.DedicatedVolumePriority`)

The shared Profile asset of a Volume is not rewritten; only the run-time copy is changed.

The Legacy path (rendering that does not use Scene BRG) keeps Unity's standard Light Probe interpolation and does not map to the baked space.

Lightmap UVs keep perspective interpolation based on the unmapped clip $w$, not the mapped clip $w$. Changing View Scale does not make the texture on the same surface slide.

## Fail Closed

On paths that cannot be given physical lighting data correctly, rendering stops without producing a lighting result.

- The URP Renderers that are supported are only Forward and Forward+. Deferred, Deferred+ and custom Renderers stop the Player build if it contains a `RadialCamera`.
- While there is a Game View or Scene View Camera rendered with a Forward Renderer, drawing uses Legacy and not Scene BRG (because BRG objects cannot read the per-object additional light list).
- When the display space and the baked space are different Roots, and the correspondence of `OmniLightProbeSpaceRequirement` and `OmniLightProbeSpace` does not match, or the correspondence of `OmniAdaptiveProbeVolumeSpaceRequirement` does not hold, it stops before the Player build.
- The mapping, depth and how lighting data is passed do not change with the quality level.

## The forms the implementation evaluates

- View direction: $\mathbf{P} - \mathbf{E}$ is built as a mantissa and an exponent, the mantissa is normalized, and the sign is inverted (`OmniRadialObjectToLogicalViewDirection`). If the length is 0, the direction opposite to the Camera's forward direction is used.
- Physical position: the mantissa is multiplied by $2^{\operatorname{clamp}(e, -80, 80)}$ to convert it back to `float`, and `_WorldSpaceCameraPos` is added (`OmniRadialShadowPhysicalPosition`).
- Normal: `TransformObjectToWorldNormal`, `TransformObjectToWorldDir` and `GetWorldSpaceNormalizeViewDir` are replaced with macros that return the unmapped basis and view direction.

## Limits

- Only lights that have a Logical ancestor can be re-placed. A light outside the safe zone that has no Logical ancestor cannot be re-placed, and the verification tool (`OmniValidator`) reports it.
- A point light that lights only the range beyond the far-to-near ratio limit ($2^{22}$) does not light anything.
- APV can map only translation.
- The Legacy path does not map to the baked space of Light Probes. To get correct Light Probe lighting in a Scene where the display Root has been moved, use the Scene BRG path.

## Numerical examples

The distance to a light when a point light is directly above a point on the floor at height $h_L$. The correct computation measures from $\mathbf{p}_{\text{phys}}$, and the wrong one measures from the mapped position $\mathbf{p}'$. Eye height 1.6 m, $M = 1$. Computed with the mapping formula in double precision.

| Horizontal distance to the point on the floor | $h_L$ | Correct distance | Distance measured from the mapped position |
| --- | --- | --- | --- |
| 10 m | 2 m | 2 m | 6.64 m |
| 100 m | 5 m | 5 m | 93.41 m |
| 1000 m | 20 m | 20 m | 990.2 m |

If the range the light reaches is $3h_L$, the distance measured from the mapped position is outside the range in every row, and URP's distance attenuation $\tfrac{1}{d^2}\bigl(1 - (d^2/r^2)^2\bigr)^2$ becomes 0. A point that the correct computation lights becomes completely dark.

## Try it

Move the position of the light and the View Scale to compare a picture lit at the unmapped position with a wrong picture lit with mapped values. The silhouettes in the two pictures are the same; only the brightness differs.

<iframe class="omni-interactive" src="../../Shared/Interactive/lighting-space/index.html" title="Lighting is computed at the unmapped position" loading="lazy" height="980"></iframe>

If the tool does not appear, [open it on its own](../../Shared/Interactive/lighting-space/index.html).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Physical position, view direction, per-pixel position reconstruction | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialShadowPhysicalPosition`, `OmniRadialObjectToLogicalViewDirection`, `OmniRadialObjectToLogicalNormal`, `OmniRadialReconstructPhysicalWorldPosition`, `OmniRadialReconstructLogicalViewDirection` |
| Replacing URP's entry points (normal and view direction) | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | `OmniGetVertexNormalInputs`, `OmniGetLogicalVertexNormalInputs`, `OmniGetMappedVertexNormalInputs`, `OmniGetRadialAwareNormalizeViewDir` |
| The lighting position in the face-plane method | `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` | `OmniFacePlanePhysicalPosition`, `OmniFacePlaneViewDirection` |
| Space of Light Probes | `Assets/Omni/Core/Runtime/Lighting/OmniLightProbeSpace.cs`, `OmniLightProbeSpaceRequirement.cs` | `TryToBakedPosition`, `BakedSpaceRoot` |
| Space of APV | `Assets/Omni/Core/Runtime/Lighting/OmniAdaptiveProbeVolumeSpace.cs`, `OmniAdaptiveProbeVolumeSpaceContract.cs` | `TryEvaluate`, `TryRefreshNow`, `DedicatedVolumePriority`, `BasisTolerance` |
| Correspondence between the baked space and Logical | `Assets/Omni/Core/Runtime/Lighting/OmniLightingSpace.cs` | `TryToLightingPosition`, `TryToLogicalPosition` |
| Re-placing lights, extending the far | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `ResolveProjectionFarRequirement`, `TryGetPositionalLightFarRequirement`, `ResolveIncludeUnwarpedCullingVolume` |
| The lighting guarantees, Fail Closed, handling of Forward | `DevelopmentDocs/OmniUniversalInvariants.md` | "Rendering and lighting" |
| Distance attenuation of point lights (URP) | URP's `ShaderLibrary/RealtimeLights.hlsl` | `DistanceAttenuation` |

## Related

- [Lighting](../02_UserGuide/lighting.md): the explanation for users
- [Light Probes](../02_UserGuide/light-probes.md): settings for the baked space
- [Forward and Forward+](../02_UserGuide/forward-and-forward-plus.md): how to choose a Renderer
- [How shadows are handled](shadows.md): the space of shadows
- [Coordinate spaces](coordinate-spaces.md): how the physical position is built
- [The fail-closed policy](fail-closed.md): the list of conditions that stop rendering
