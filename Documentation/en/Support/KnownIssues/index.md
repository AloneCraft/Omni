---
id: support.known-issues
status: draft
description: Bugs that are not fixed yet, and areas that have not been verified. Each item includes its conditions, impact and workaround. Only items that affect users are listed.
translationOf: 3e0f34db1ccbfb38
---
# Known issues

This page lists the bugs in Omni 0.1.0 that are not fixed yet, and the areas whose behavior has not been verified. For each item, it gives the conditions, the impact and the workaround.

- Internal development notes are not included. Only items that affect users are listed.
- **Behavior as designed** that often looks like a bug (such as the yellow-and-black stripe display, or nothing appearing when you open the demo) is not listed here. It is in [Troubleshooting](../Troubleshooting/index.md).
- When an item is fixed, it is removed from this page and recorded in the changelog (`CHANGELOG.md`).

## Try a depth-order reversal on a large face

Inspect the pixels where the floor meets the wall. Locate the disagreement, then match the depth method to the workarounds below.

<iframe class="omni-interactive" src="../../../Shared/Interactive/long-triangle/index.html" title="Try a depth-order reversal on a large face" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../../Shared/Interactive/long-triangle/index.html)

## Status terms

| Status | Meaning |
| --- | --- |
| Not fixed | The cause is known, but it has not been fixed yet. |
| Under investigation | The symptom has been confirmed, but the cause is not yet decided. |
| Suspected (not reproduced) | The implementation suggests the problem, but it has not been reproduced on screen. |
| Not verified | The behavior has not been checked. This does not stop use. |
| Planned for 0.2.0 | A plan. It is not in 0.1.0. |

## List

| Item | Impact | Status |
| --- | --- | --- |
| [Depth breaks for very long objects and very large surfaces](#depth-breaks-for-very-long-objects-and-very-large-surfaces) | Long objects and large surfaces are drawn in front of nearby objects. | Depends on the drawing path and environment |
| [A huge sphere looks angular](#a-huge-sphere-looks-angular) | The shape of Jupiter-sized or Saturn-sized spheres. | Not fixed (known limit) |
| [Distant-only lights do not light objects](#distant-only-lights-do-not-light-objects) | Distant point lights and spotlights, seen from a camera outside their range. | Not fixed (warning shown) |
| [Shadows of SpeedTree and unconverted custom Shaders far from the origin](#shadows-of-speedtree-and-unconverted-custom-shaders-far-from-the-origin) | Shadows fall into a different space when outside the safety zone. | Not fixed |
| [The VFX cube output cannot be confirmed in the verification Module Scene](#the-vfx-cube-output-cannot-be-confirmed-in-the-verification-module-scene) | VFXBasicCubeOutput | Under investigation |
| [Batch rendering is rejected due to cbuffer layout in the non-DOTS Shader](#batch-rendering-is-rejected-due-to-cbuffer-layout-in-the-non-dots-shader) | After an Editor reload | Planned for 0.2.0 |
| [Light Probe baked-space support](#light-probe-baked-space-support) | Drawing other than Scene BRG, in Scenes where the display Root has been moved | Planned for 0.2.0 |
| [The first switch to logarithmic rendering is slow](#the-first-switch-to-logarithmic-rendering-is-slow) | Large projects, where the first switch takes time | Under investigation |
| [Fine differences in Terrain grass and trees](#fine-differences-in-terrain-grass-and-trees) | Origin of the wind motion, and differences in outlines | Under investigation |
| [Areas not verified](#areas-not-verified) | See the table below. | Not verified / suspected (not reproduced) |

## Depth breaks for very long objects and very large surfaces

- **Symptom**: A long object made by stretching one Mesh with a Logical scale (a long column or a cable), or a very large single surface (such as Unity's standard Plane scaled 50 times), is drawn in front of nearby objects. Sometimes nothing appears.
- **Conditions**:
  - **Large surfaces**: When one triangle spans a range where the mapping bends strongly (about 1 ÷ View Scale or more in logical distance). Because the mapping works per vertex, coverage and depth break in the middle of the surface.
  - **Long objects**: In the developers' observation (the Moon-side cable in EarthToMoon, checked in the Editor), a 500 km span was correct when split into pieces of 50 km or less, and it broke at 200 km or more. The cause is that the GPU interpolates the positions held at the vertices inside a triangle, and float precision runs out. Which stage of the GPU loses the precision has not been confirmed.
  - In the verification Scene `Fixtures/Depth/D06_FacePlanePrecisionLimit` (2026-11-13, Edit Mode), in Scene BRG on DX12, columns up to 10²¹ m long were drawn correctly. Columns of 10²⁴ m or more, Meshes whose vertices are offset 10⁸ m or more from the Mesh origin, and tilted columns 10⁹ m or longer, broke.
- **Impact**: The shape breaks visibly. This does not happen in standard Unity.
- **Workaround**: Build large surfaces by subdividing them finely. For example, splitting one Scene's floor into 200 by 200 gave the same image as standard. Split long objects into sections. Place objects far from the origin at Logical positions, not baked into the Mesh.
- **Status**: Depends on the drawing path.
  - **Scene BRG (batch rendering) on DX12**: Depth is built per pixel from the intersection of the surface and the line of sight (the face-plane method). Long objects are drawn correctly up to the limits of the verification Scene above.
  - **Normal rendering (generated Lit and other Shaders)**: The converted URP Lit, Simple Lit, Baked Lit and Unlit use the face-plane method on Direct3D 12 and Vulkan. The limits above were measured with Scene BRG, not with normal rendering. Shaders without the face-plane method, and environments such as WebGPU and Metal, are not fixed.

## A huge sphere looks angular

- **Symptom**: When you approach a huge sphere the size of Jupiter or Saturn, the sphere looks angular, like a box.
- **Cause**: The ratio of the magnification in the depth direction to the magnification in the sideways direction changes greatly with distance. A method that warps each vertex cannot avoid this.
- **Workaround**: No proven workaround exists. Another method that keeps the shape would shift the spacing between separate spheres, so it has not been adopted, in favor of accurate spacing.
- **Status**: Not fixed (accept it as a known limit).

## Distant-only lights do not light objects

- **Symptom**: A point light or spotlight that is meant to light only distant objects (for example, a range of 5×10⁷ m placed 10⁸ m away) does not light them when the camera is outside the light's range.
- **Cause**: Unity discards lights that are beyond the Far plane of the camera. Omni extends the Far plane of the camera that draws with the mapping to the far end of the light's range. Lights beyond the limit of this extension (the ratio to Near and 10⁶ m) cannot be handled. When the camera is inside the light's range, the light is shown as a directional light only while it is drawn.
- **Impact**: No lighting appears. Omni's validator (`OmniValidator`) shows a warning. The shadow of a light shown as a directional light is drawn only when that light is chosen as the URP main light.
- **Workaround**: Use the light at a distance where the camera is inside the light's range. Or use a directional light.
- **Status**: Not fixed (shown as a warning, as a limit).

## Shadows of SpeedTree and unconverted custom Shaders far from the origin

- **Symptom**: Far from the origin (outside the safety zone), the shadows of SpeedTree and of custom Shaders that Omni has not converted fall into a different space from the receiving surface, so they are misplaced.
- **Workaround**: Convert custom Shaders with Omni before you use them ([Shader conversion](../../02_UserGuide/shader-conversion.md)). For SpeedTree, check the shadows before you use it outside the safety zone.
- **Status**: Not fixed.

## The VFX cube output cannot be confirmed in the verification Module Scene

- **Symptom**: The VFX Graph `VFXBasicCubeOutput` (cube output) drew zero pixels in the verification Module Scene, at both near and far distances, during Play in Unity 6.6.
- **Checked**: In another verification Scene with the same output (`Vfx_05_UnlitCube`), the cube is drawn in both Edit and Play, and its shape and color matched the CPU reference. It was also not drawn with the Omni patch removed, so the Omni patch was confirmed not to be the cause. The cause is thought to lie in Unity 6.6's VFX Graph (the experimental output) or in how the verification Scene is built, but this is not confirmed. In the guarantee-table scoring with Unity 6000.7.1f1 and URP 17.7.0 (2026-12-28), standard and logarithmic rendering also both drew zero pixels.
- **Workaround**: For cube output, check standard and logarithmic drawing in the Scene you use.
- **Status**: Under investigation.

## Batch rendering is rejected due to cbuffer layout in the non-DOTS Shader

- **Symptom**: After the non-DOTS version of the same logarithmic Shader is reloaded within one Editor session, Entities Graphics or Scene BRG rejects drawing with the reason "not SRP Batcher compatible". The Console shows `Material property is found in another cbuffer than UnityPerMaterial`.
- **Cause**: In the non-DOTS version, the shared logarithmic include declares values in its own cbuffer. The SRP Batcher requires the same `UnityPerMaterial` cbuffer.
- **Workaround**: Restarting the Editor may avoid the problem. However, this only hides the cause. It is not a fix.
- **Status**: The generator is planned to be fixed in 0.2.0. Not supported in 0.1.0.

## Light Probe baked-space support

- **Content**: In 0.1.0, the Light Probe reference position in normal rendering (Legacy) was fixed. For Mesh Renderers drawn with Scene BRG, the interpolation position is mapped back to the baked space ([Light Probes](../../02_UserGuide/light-probes.md)). Integration into the remaining paths (normal rendering, Skinned Mesh and Light Probe Proxy Volume) is planned for 0.2.0.
- **Current limit**: The center of the reference position for moving objects is not updated after it is applied.
- **Workaround**: For Scenes with objects lit by Light Probes, draw them with Scene BRG (Forward+). Bake Lightmaps and Light Probes near the origin (inside the 10,000 m safety zone). See [Rendering and lighting symptoms](../Troubleshooting/rendering-and-lighting.md).
- **Status**: Planned for 0.2.0.

## The first switch to logarithmic rendering is slow

- **Symptom**: The first time you switch a project to "Logarithmic Rendering", it may take a long time.
- **Checked**: In the developers' measurement, a large sample project (Unity 6000.6.4f1) took 112 seconds to switch. Part of this time was spent reimporting VFX. This figure is from a version before logarithmic copies of VFX were used. The current version, which uses copies, has not been measured yet. It imports each VFX used in logarithmic rendering twice, once for the original and once for the copy. The main cause of the remaining time has not been decided.
- **Workaround**: Assume that the first switch takes time, and do it at a break point in your work. In a project that uses VFX, you can check the number of VFX without a logarithmic copy in the Shaders tab of the Omni Manager.
- **Status**: Under investigation.

## Fine differences in Terrain grass and trees

- **Symptom**: When Terrain grass and trees are drawn with logarithmic rendering, small differences remain compared with standard. In the cases checked, with the wind stopped and shadows off, the color difference of the grass is small.
- **Still to be checked**: The origin of the wind motion; differences in the placement and outline of grass; differences with wind on; reconversion and reload; and confirmation in the Scene View, the Game View and the Player.
- **Status**: Under investigation.

## Areas not verified

These do not stop anything, but their behavior has not been verified. When you use them, compare the look of standard and logarithmic rendering.

| Area | What it covers | Details |
| --- | --- | --- |
| Scene BRG Object Motion Vectors (RadialCamera enabled) | Confirmed with standard rendering. Not verified with RadialCamera enabled. | [Post-processing and Motion Vectors](../../02_UserGuide/post-processing.md) |
| Observer camera drawing | Contract tests of the code and Prefab pass. Drawing checks are not verified, such as whether the observer camera actually draws its target during Play. | [Observer camera](../../02_UserGuide/observer-camera.md) |
| Fog | Whether fog on the Terrain Lit, SpeedTree 7 and 8, and Particles Shaders has the same density as standard URP (the implementation computes it from the physical position; unverified on screen). | [Fog](../../02_UserGuide/fog.md) |
| Particle System Soft Particles | Checked with VFX Graph. Particle System is not verified. | [Soft Particles](../../02_UserGuide/soft-particles.md) |
| Virtual Shadows | Acceptance on the Windows Player and the load measurement have not been done. | [Shadows](../../02_UserGuide/shadows.md) |
| Web (WebGPU) | Acceptance-tested with the demo. Product drawing regression tests have not been done. | [Compatibility matrix](../Compatibility/index.md) |
| When the Camera's Near is set very small (suspected) | From the implementation, when the product of View Scale M and the logical distance d·M is very small, the precision of the GPU mapping may drop. If Near is 0.1 or more, the error is about 10⁻⁶ relative, which is not expected to matter. At 0.001 or less, flickering between overlapping close surfaces may appear. Not reproduced. | [Definition of the radial logarithmic mapping](../../05_TechnicalReference/radial-mapping.md) |

## Related

- [Troubleshooting](../Troubleshooting/index.md)
- [Report an issue](../Troubleshooting/report-an-issue.md)
- [Compatibility matrix](../Compatibility/index.md)
- [Limitations](../../02_UserGuide/limitations.md)
- [Migration guide](../Migration/index.md)
