---
id: technical.shadows
status: draft
description: That the side that casts shadows (ShadowCaster) and the side that receives them are computed at the same physical position, the replacement of Screen Space Shadows, shadow culling, and the scope and status of Virtual Shadow Maps.
translationOf: ae1e3a28ba4473db
---
# How shadows are handled

In Omni's logarithmic rendering, shadows are built at the unmapped physical position and looked up at the physical position. This page defines the spaces of the shadow-casting side and the receiving side, the handling of Screen Space Shadows, shadow culling, and the scope of Virtual Shadow Maps.

## Separate the viewing camera from the shadow caster

Fix the light and blocker and move only the camera. Compare the floor coordinate of the physical shadow with the result of mixing in display positions.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit&amp;topic=shadow" title="Separate the viewing camera from the shadow caster" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Lit&topic=shadow)

## Key points

- The side that casts shadows (the ShadowCaster pass) does not apply the mapping and draws the shadow map at the physical position. The receiving side also builds shadow coordinates at the physical position recovered for each pixel. Both use the same function, `OmniRadialShadowPhysicalPosition`.
- URP's Screen Space Shadows recovers a position from the depth buffer and looks up the shadow map, so with mapped depth the shadows would disappear. Omni replaces it with a generated Radial-aware shader. If it cannot be replaced, the Player build stops.
- Virtual Shadow Maps is an Omni Renderer Feature that draws the shadow of the main light (Directional) finely over a wide range of distances. It is disabled by default and is enabled per Scene.

## Symbols

| Symbol | Meaning | Space |
| --- | --- | --- |
| $\mathbf{p}_{\text{phys}}$ | $(\mathbf{P} - \mathbf{E}) + \mathbf{c}_{\text{unity}}$. The position used for shadow computation | Physical position |
| $\mathbf{c}_{\text{unity}}$ | Position of the Unity Camera (`_WorldSpaceCameraPos`) | Unity world coordinates |
| $S$ | URP's shadow matrix (from world coordinates to shadow coordinates) | |
| $\mathbf{p}'$ | The mapped position (the raster position) | Render space |

## Definition

### The side that casts shadows

$$
\mathbf{x}_{\text{shadow}} = \operatorname{Clamp}\!\left(P_{\text{light}}\,\operatorname{Bias}\!\left(\mathbf{p}_{\text{phys}},\, \mathbf{n},\, \mathbf{l}\right)\right)
$$

- The position is $\mathbf{p}_{\text{phys}}$. The mapping is not applied.
- The normal $\mathbf{n}$ is the unmapped normal. The light direction $\mathbf{l}$ is the direction of the light for a Directional light, and $\operatorname{normalize}(\mathbf{L} - \mathbf{p}_{\text{phys}})$ for point lights and spot lights.
- $\operatorname{Bias}$ and $\operatorname{Clamp}$ are URP's `ApplyShadowBias` and `ApplyShadowClamping`.

The ShadowCaster pass of a converted shader replaces URP's standard `ShadowCasterPass.hlsl` with Omni's replacement (`RadialShadowCasterPass.hlsl`). In the ShadowCaster pass of a custom shader, `TransformObjectToWorld` and `GetVertexPositionInputs` are replaced so that they return the physical position. The ShadowCaster of Shader Graph is aligned to the same position.

### The side that receives shadows

$$
\mathbf{s} = S\,\mathbf{p}_{\text{phys}}
$$

- The pixel position on the receiving side is mapped. The mapping changes how much it compresses by the distance from the Camera, so building shadow coordinates from the mapped position would make shadows slide over the ground every time the Camera moves. Shadow coordinates are therefore built from the physical position.
- For $\mathbf{p}_{\text{phys}}$, the value recovered **per pixel** is used ([The space lighting is evaluated in](lighting-space.md#position)). If shadow coordinates built at the vertices were interpolated, they would point to a different point on the original surface on a large triangle.
- When Screen Space Shadows is used (`_MAIN_LIGHT_SHADOWS_SCREEN`), the screen-space shadow image is looked up by pixel position. This image uses the same screen coordinates as the raster pixels (mapped), so it is not converted to the physical position.

The casting side and the receiving side use the same formula, so even when the Unity `Transform` is only a copy outside the safe zone, both and URP's shadow matrices lie in the same space.

### Screen Space Shadows

URP's Screen Space Shadows (a Renderer Feature) recovers the world position from the depth buffer with `unity_MatrixInvVP` and looks up the shadow map at that position. The depth buffer contains mapped depth, so as it stands the lookup fails and shadows disappear.

Omni replaces the shader reference held by the Feature with a generated Radial-aware shader (`Hidden/Omni/Radial Screen Space Shadows`). This shader recovers the position as follows.

1. It recovers the mapped difference from the Camera using only the inverse projection and the Camera rotation.
2. It turns this into a logical-space difference with the inverse mapping (keeping it as a mantissa and an exponent).
3. It aligns the exponents and adds "center − world origin" to get the world position.

Absolute world coordinates are never built along the way. This is because adding a small mapped distance to a large absolute position and then subtracting would make the inverse mapping amplify the lost mantissa digits. For a Camera that does not use logarithmic rendering, URP's original computation is used as it is.

- If there is an enabled Screen Space Shadows Feature that has not been replaced, the Player build is stopped if it contains a `RadialCamera` (Fail Closed).
- If URP's form (the marker of the replacement, the type and fields of the Feature) differs from what is expected, it stops without writing anything. It does not overwrite shaders owned by something else.

### Shadow culling

URP selects the objects that cast shadows by overlap between the light's frustum and their bounds. If only the mapped bounds (near the Camera) were passed, objects at their physical positions would not be selected and shadows would be missing.

- When there is a Directional Light with shadows, the bounds passed to Unity's standard culling also include the unmapped (physical) range.
- When there is a point light or spot light with shadows, URP tests the frustum with the position of the Unity `Transform`. Only during that time, the MeshRenderers and the lights' `Transform`s outside the safe zone are placed, for each rendering Camera, at "the position of the Unity Camera + the logical-space difference" (a display copy; the Logical source of truth is not changed).
- For views other than the Camera (such as shadows), Scene BRG cannot test the mapped position against planes, so it emits every resident object.

## Virtual Shadow Maps

Virtual Shadow Maps (`OmniVirtualShadowsFeature`) is a Renderer Feature that draws the shadow of the main light with a paged virtual shadow map, so that the edge of the shadow is about one pixel in size both near and far. The result is written to URP's screen-space shadow (`_ScreenSpaceShadowmapTexture`, `_MAIN_LIGHT_SHADOWS_SCREEN`), so URP Lit, shaders generated by Omni, and custom shaders that receive screen-space shadows can receive it unchanged.

### Scope

| Item | Value |
| --- | --- |
| Target light | The main light (Directional) only |
| Target Camera | The main Game Camera (`Camera.main`). The Scene View and other Cameras keep URP's cascaded shadows |
| Number of levels | 16. The half-width of level 0 is 4 m, and each level doubles it (the half-width of level 15 is about 131 km) |
| Virtual size of one level | 128 × 128 pages, each page 128 × 128 texels (16 384² texels) |
| Storage for physical pages | Default 64 × 64 pages (8192² depth. 256 MB at 32 bit) |
| Pages drawn per frame | Default 64 (the limit is lifted when half or more of the requested pages are missing) |
| Texels per pixel | Default 1.33 |

### Coordinates

- The page lattice is fixed in light-direction coordinates at the Camera's Logical position. If it were fixed in Unity coordinates, objects and the lattice would drift apart every time the Camera moves in a Scene where the world side is moved.
- A position is split into the number of a $2^{16}$ m cell and a position inside the cell, and the position inside the cell is used in double precision. Positions farther than $2^{40}$ m from the origin cannot be represented by a lattice in double precision, so they are not used and a warning is given (URP's cascaded shadows stay in effect).
- Objects that cast shadows are drawn at the physical position, as with URP's ShadowCaster. The receiving side recovers the physical position from depth and looks it up (the same recovery as in Screen Space Shadows above).

### Enabling it

- It is disabled by default. It works only in Scenes that have `OmniVirtualShadowsSceneSwitch`. If the Feature's "Use in all Scenes" is enabled, it works in all Scenes.
- When it cannot be used (no random writes, WebGPU, no main light, no shadows), it does nothing, leaves URP's cascaded shadows in effect, and warns once with the reason. It does not produce plausible-looking shadows.
- Attach `OmniVirtualShadowDynamicCaster` to moving objects and objects whose shape changes. When the bounds move by 1 mm or more, the overlapping pages are redrawn.

### Status

Virtual Shadow Maps has been checked, at the development stage, in the development Editor's verification Scenes and in the demo. The following have not been checked, or are known limitations (as recorded on 2026-11-12).

- Acceptance on a Windows Player is not done.
- The load (the time to draw pages, the memory for storage) has not been measured.
- There is no blurring of shadow edges (soft shadows).
- Terrain and Mesh of Virtual Geometry do not cast shadows into the pages.
- Whether Scene BRG objects are drawn into the pages without omissions has not been checked in detail.

## The forms the implementation evaluates

- Physical position: the mantissa of the logical-space difference is multiplied by $2^{\operatorname{clamp}(e, -80, 80)}$ to convert it back to `float`, and `_WorldSpaceCameraPos` is added. This limit keeps infinity from being passed to the ShadowCaster for distant objects outside the shadow frustum.
- The shadow coordinates of the receiving side are built with `TransformWorldToShadowCoord` from the physical position recovered at the pixel (`OmniGetFragmentShadowCoordTrue`). When they are built at the vertices, the physical position saved by the vertex shader is used (`OmniGetShadowCoordTrue`).

## Limits

- Even if comparison images of shadows match, that is not evidence that the shadows are correct. Omni's verification checks, with a control that has shadows and one that has none, that the number of shadow pixels matches before and after a huge move.
- The copies for shadow culling of point lights and spot lights are placed only while there are additional lights with shadows.
- The scope and status of Virtual Shadow Maps are as in "Status" above.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Shadow coordinates on the receiving side | `Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl` | The header comment, `OmniGetShadowCoordTrue`, `OmniGetFragmentShadowCoordTrue` |
| The pass on the casting side | `Assets/Omni/Core/Runtime/Sharders/RadialShadowCasterPass.hlsl` | `GetShadowPositionHClip` |
| Replacing the ShadowCaster of a custom shader | `Assets/Omni/Core/Runtime/Sharders/RadialShadowCasterHooks.hlsl` | `OmniRadialShadowCasterVertexPositionInputs` |
| Physical position | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialShadowPhysicalPosition`, `OmniRadialObjectToLogicalCameraRelative` |
| How Screen Space Shadows recovers the position | `Assets/Omni/Core/Runtime/Sharders/RadialScreenSpaceShadows.hlsl` | `OmniRadialScreenShadowsWorldPosition`, `OmniRadialScreenShadowsReconstructWorldPosition` |
| The ShadowCaster of Shader Graph | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `OmniRadialShadowVertexPositionInputs` |
| Shadow culling, Fail Closed for Screen Space Shadows | `DevelopmentDocs/OmniUniversalInvariants.md` | "Coordinates and conversion to finite values", "Rendering and lighting" |
| Including the physical range in the culling bounds | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `ResolveIncludeUnwarpedCullingVolume`, `EncapsulateShadowedAdditionalLights` |
| Settings and scope of Virtual Shadow Maps | `Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowsFeature.cs`, `OmniVirtualShadowClipmap.cs`, `OmniVirtualShadowsSceneSwitch.cs` | `Settings`, `OmniVirtualShadowSettings.Default`, `m_EnabledByDefault`, `TrySplitLattice` |
| Design and status of Virtual Shadow Maps | `DevelopmentDocs/Plans/0.1.0/VirtualShadowMaps.md` | "Coordinates", "Built-in status", "Known anomalies and what has not been checked yet" |

## Related

- [The space lighting is evaluated in](lighting-space.md): the physical position and normals
- [Depth buffer and depth precision](depth.md): how a position is recovered from depth
- [Shadows](../02_UserGuide/shadows.md): the explanation for users
- [OmniVirtualShadowsSceneSwitch](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadows-scene-switch.md), [OmniVirtualShadowDynamicCaster](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadow-dynamic-caster.md): the components of Virtual Shadow Maps
- [Renderer Features](../04_DeveloperGuide/renderer-features.md): integrating a Renderer Feature
