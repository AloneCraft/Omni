---
id: guide.vfx-graph
status: draft
description: Which VFX Graph outputs can be drawn in Logarithmic Rendering, the patch applied at every import, how to read the status, and how VFX far from the origin are handled, with their limits.
translationOf: e81c1276ff40d3ed
---
# VFX Graph

Omni adds logarithmic (Radial) processing to the display shaders of VFX Graph, and draws VFX in Logarithmic Rendering. The addition is done automatically at every VFX import. No operation is needed.

With Logarithmic Rendering and automatic RadialCamera setup enabled, scenes containing only prepared VFX outputs also get a RadialCamera when opened, played, or built. Convert any eligible standard materials remaining in the scene first.

## Trace a Lit Quad output

Switch between the Clip and World hooks. One places the output on screen, while the other supplies a physical position for lighting.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=VFX%20URP%20Lit%20Quad" title="Trace a Lit Quad output" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=VFX%20URP%20Lit%20Quad)

## Purpose

The goal is to preserve the position, shape and brightness of VFX Graph particles, lines and strips when you switch from a standard camera to a logarithmic rendering camera (`RadialCamera`). Built-in planar and mesh outputs with identifiable physical vertices calculate a depth per pixel in eye-centered perspective views to correct occlusion boundaries. This works with the existing Flipbook colors and textures. Shader Graph outputs, orthographic projection, and viewpoints away from the center of the mapping use their existing depth paths.

For example, when you draw letters and their outlines on separate quads, a surface behind the letters can show through. When you layer opaque Unlit outputs with alpha clipping and depth writes enabled in the same particle system, Omni corrects texture interpolation in supported perspective views. For layered Flipbook quads with frame blending disabled, Omni also computes depth per pixel. You can keep the original draw order.

## When to use it

- When you place VFX Graph effects such as a star's accretion disk or smoke in a Logarithmic Rendering Scene.
- When, after switching to Logarithmic Rendering, a VFX is not drawn or its position is off.
- When you place a VFX very far from the origin (the Logical Transform is outside the safe range).

## Steps

Normally you do nothing. It is prepared in the following flow.

1. Install the VFX Graph package (`com.unity.visualeffectgraph`). It is installed as a dependency of Omni itself.
2. In the Omni Manager, switch to "Logarithmic Rendering". Among the VFX that the Scene uses, those without a patch are re-imported automatically.
3. The VFX status shown at the top of the Omni Manager shows the number prepared and the number needed.

VFX that are loaded only from Resources, Addressables or code are not re-imported automatically. Re-import them with the following steps.

1. Open the Shaders tab of the Omni Manager.
2. In the "Unpatched VFX: N (of M)" section, check the VFX without a patch.
3. Use the listed path to find the `.vfx` asset in the Project window, then right-click and choose "Reimport". For a VFX used by a Prefab, choose the `.vfx` asset the Prefab references.

## Supported outputs

The `Verification/Examples` scenes listed here belong to the development project. For a scene you can open in the distributed package, use the [Quick Start sample](../01_QuickStart/sample-scene.md).

The following outputs are set up to be checked one by one in the verification Scenes (`Assets/Developer/Verification/Core/Examples/Vfx_01` to `Vfx_17`). Each Scene compares a near group and a far group of particles with standard, logarithmic and reference samples side by side.

| Kind | Output (verification Scene) |
| --- | --- |
| Unlit | Quad (`Vfx_01`), Triangle (`Vfx_02`), Octagon (`Vfx_03`), Mesh (`Vfx_04`), Cube (`Vfx_05`), Quad Strip (`Vfx_06`), Line (`Vfx_07`), Line Strip (`Vfx_08`), Point (`Vfx_09`), Soft Particle (`Vfx_10`) |
| Shader Graph | Quad (`Vfx_11`), Strip (`Vfx_12`) |
| Static Mesh | Static Mesh (`Vfx_13`) |
| URP Lit | Quad (`Vfx_14`), Mesh (`Vfx_15`), Quad Strip (`Vfx_16`) |
| URP Decal | Decal (`Vfx_17`) |

- Line, Line Strip and Point are one pixel wide. They look small from the default viewpoint.
- The verification record says that in the original Module Scene of Unity 6.6, the particles of Cube (`Vfx_05`) could not be confirmed in either Standard or logarithmic. In `Vfx_05_UnlitCube`, which puts Standard and logarithmic side by side, both were confirmed in the record. This record was not rechecked when this page was written.
- The Six-way and Sphere outputs have nothing to verify, because VFX Graph 17.6 / URP 17.6 has no output Context type for them.
- URP 2D VFX (Graphs for Sprites) are not converted to logarithmic.

The verification Scenes have a mechanism that captures and scores whether the standard and logarithmic images match. This page does not give the results of that scoring. To see the verified results, open the verification Scenes in your environment ([Verification Hub](verification-hub.md)).

## What happens at import

- At every import, Omni applies a logarithmic patch to the display shader of each VFX (an import hook for VFX).
- The patch takes effect only when drawing with a logarithmic rendering camera. Drawing with a camera that has no `RadialCamera` does not change.
- VFX that were imported before you installed Omni have no patch. The ones in use are re-imported while idle, such as when you open or save a Scene, and at the switch to logarithmic.
- When Omni's shader injection changes, VFX are also re-imported.
- The runtime Materials that VFX Graph holds, which are not Assets, do not appear in the Material list of the Omni Manager. Check them by VFX status.
- The patch uses an internal call of VFX Graph 17.6 as its foothold. In a version where that call cannot be found, it stops without applying the patch (Fail Closed).

For VFX that use a Shader Graph with `Output Single Mesh`, open a scene that references the VFX and switch rendering modes in Omni Manager. Logarithmic Rendering imports the generated Shader Graph, and switching back to Standard restores the original Shader Graph. The `.vfx` file and its GUID are the same in both modes.

## How to read the status

| Status | Meaning |
| --- | --- |
| `Ready` | All the drawing shaders of the needed VFX have the patch applied |
| `NeedsGeneration`, `Generating` | A patch is needed, or is being applied |
| `Stale`, `Faulted` | The patch is out of date, or cannot be applied. A Player build of a Scene that contains `RadialCamera` stops |

## Space and lighting

The spatial contract of VFX is the same as for logarithmic Lit of a Mesh.

| Processing | Position used |
| --- | --- |
| Rasterization (clip, view, clip of the previous frame) | The camera-relative position after the mapping (render space) |
| Lighting, shadows, additional lights, APV, reflections | The physical position before the mapping (logical space) |
| Sorting by distance in World space | The "target − viewpoint" distance after the mapping |
| Processing that uses scene depth (Soft Particle, Decal output) | Converts the depth after the mapping back to physical distance before comparing |

- The URP Lit output lights at the physical position. For a Pass that has no mark for passing the physical lighting data, the patch is not applied, and it is reported as unsupported with a reason. It never lights without the physical lighting data (Fail Closed).
- The Decal output maps the vertices of the volume, and restores the position of the receiving surface back to the physical position with the inverse mapping.
- With an output that maps only the vertices, the depth inside a quad does not strictly follow the curved surface after the mapping. For this reason the color shifts a little at the edge of a Soft Particle (the line of intersection with the receiving surface).

For the way lighting is handled, see [Lighting](lighting.md).

## VFX far from the origin

When the Logical Transform of the same GameObject as the VFX is outside the safe range, Omni draws that VFX with the same mapping as the precise path for Meshes.

- A table number is assigned to each VFX. The maximum is 32. For the 33rd and later, a warning appears in the Console that the position may look off.
- As a mark that represents the number, a point within 0.5 m of the origin is put in the Unity Transform. The rotation stays the logical pose.
- Things that are not covered: outputs for non-logarithmic cameras, shadows and Decals (they are not drawn), the case where the VFX GameObject itself has no Logical Transform (including when only the parent has one), calculations that use Unity coordinates such as World-space gravity, and orientation toward the camera position.
- Other components that read the substitute Transform (such as audio sources) will have the wrong position.
- Because the mark is placed near the origin, from a camera inside the safe range but away from the origin, it may not be drawn unless the origin is in view.

As a verification Scene there is `Assets/Developer/Verification/Core/Fixtures/Vfx/FarLogicalAccretionDisk.unity` (a disk of particles at 1e20 m from the origin. If you turn logarithmic off, it is not drawn).

## Settings

VFX Graph has no Omni-specific settings. The Omni Manager operations are as follows.

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Unpatched VFX: N (of M) | Of all the VFX in the project, the number that have no patch | Counted automatically | 0 or more |

## What happens when you change a setting

- Each time you edit a VFX and it is re-imported, the patch is applied again automatically.
- A VFX that does not get the patch even after re-import (for example, because it uses an unsupported output) is not tried again while idle, as long as its contents stay the same. Switching and Player builds stop. The reason appears in `[Omni VFX]` in the Console.

## Relationship to other features

- Preparation for switching and for Player builds is handled by the [Omni Manager overview](omni-manager.md) and [Building a player](build.md).
- For Soft Particle and effects that read scene depth, see [Soft particles](soft-particles.md) and [Depth fade (effects that read scene depth)](depth-fade.md).
- Particle System (the older particles) is in [Particles](particles.md).

## Notes

- The MaterialPropertyBlock of a Renderer does not reach the shader of a VFX output.
- The VFX Renderer does not accept overrides of `Renderer.bounds` and `localBounds`. Culling is always done with the VFX's own Bounds.
- VFX that are loaded only from Resources, Addressables or code do not get the patch automatically and are drawn without the mapping. Switching does not stop either. Re-import them with the steps above.
- This page gives no numbers (such as the degree of image agreement).

## Related

- [Omni Manager overview](omni-manager.md)
- [Lighting](lighting.md)
- [Particles](particles.md)
- [Decals](decals.md)
- [Verification Hub](verification-hub.md)
- [Limitations](limitations.md)
