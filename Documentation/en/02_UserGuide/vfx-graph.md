---
id: guide.vfx-graph
status: draft
description: Which VFX Graph outputs can be drawn in Logarithmic Rendering, the logarithmic copies, how to read the status, and how VFX far from the origin are handled, with their limits.
translationOf: afe970d09d77ab64
---
# VFX Graph

Omni makes a copy of each VFX Graph Asset, adds logarithmic (Radial) processing to the copy, and draws the VFX in Logarithmic Rendering with it. The original `.vfx` does not change. Making the copies and swapping them in are automatic.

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
2. In the Omni Manager, switch to "Logarithmic Rendering". Copies of the VFX that the Scene uses are created under `Assets/Radial`.
3. The VFX status shown at the top of the Omni Manager shows the number prepared and the number needed.

Edit the original `.vfx` as usual. When you save it, the copy is rebuilt. Do not edit the copy directly.

### VFX that Scene references do not show

| How it is loaded | What to do |
| --- | --- |
| Resources | Nothing for a Player build. The copy is made before the build, and swapped in at runtime. To see it in Play mode in the Editor, create the copy first |
| Addressables, AssetBundle | Create the copy, and register it (the `.vfx` under `Assets/Radial`) yourself. Load the copy when you draw in logarithmic rendering. To load a Prefab, add the label `OmniVfxCopy` to the Prefab and assign the copy to its `VisualEffect` |

Create the copies with the following steps.

1. Open the Shaders tab of the Omni Manager.
2. Open "VFX without a logarithmic copy: N / M", and check the paths.
3. Press "Create N logarithmic copies". The copies of all the VFX in the list are created.

The AssetBundle assignment and labels of a copy stay when Omni rebuilds the copy (they are lost if you delete the copy).

When you build a Scene into an AssetBundle, Omni checks each Scene separately. The build of a Scene that uses logarithmic rendering stops if a VFX has no usable copy. Call `OmniRadialBuildPreparation.Prepare(new[] { scenePath })` first. For a Scene that does not use logarithmic rendering, Omni swaps in only the copies that exist. A missing copy does not stop the build.

### Assigning a copy in a Prefab yourself

To assign a logarithmic copy in a Prefab yourself, first add the label `OmniVfxCopy` to the Prefab. Without the label, Omni restores the original VFX when the Prefab is saved.

### VFX created from a Prefab at runtime

A VFX switches to its logarithmic copy at the end of the frame in which it was created, if it comes from a Prefab that a component in a built Scene refers to, or from a Prefab in Resources. A VFX in a Prefab loaded through Addressables or an AssetBundle does not switch. Assign the copy as described in "Assigning a copy in a Prefab yourself" above.

A `VFXEventAttribute` created before the switch is no longer valid, and sending it throws an exception. Call `OmniVfxCopyTable.UseCopy(effect)` before you create the attribute, or before you send an event in that same frame.

```csharp
VisualEffect effect = Instantiate(prefab).GetComponent<VisualEffect>();
Omni.OmniVfxCopyTable.UseCopy(effect);
VFXEventAttribute attribute = effect.CreateVFXEventAttribute();
effect.SendEvent("Hit", attribute);
```

When there is no usable copy, `UseCopy` does nothing and returns `false`.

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
- The old Decal output (`VFXDecalOutput`) and outputs that use the Scene Depth Difference node of Shader Graph are not supported. No copy is made, and the reason appears in the Console.
- Outputs for HDRP are left out of the copy. URP does not draw them.

The verification Scenes have a mechanism that captures and scores whether the standard and logarithmic images match. This page does not give the results of that scoring. To see the verified results, open the verification Scenes in your environment ([Verification Hub](verification-hub.md)).

## How the copies work

- A copy is the original `.vfx` with one Custom HLSL block, a public feature, added to each rendering output. No non-public feature of VFX Graph is used.
- The added processing takes effect only when drawing with a logarithmic rendering camera. With a camera that has no `RadialCamera`, the copy gives the same image as the original.
- Scene files store only references to the original VFX. The copy is swapped in only for the display while you edit in logarithmic rendering, during Play, and inside a Player build.
- Shader Graphs that read scene depth, and other VFX placed inside (Subgraph), are also copied when needed.
- The copy is rebuilt when the original `.vfx`, a Shader Graph it uses, or the version of Unity or a package changes.
- After a copy is imported, Omni checks for shader errors, the number and names of the rendering passes, and whether the logarithmic processing is present.
- The runtime Materials that VFX Graph holds, which are not Assets, do not appear in the Material list of the Omni Manager. Check them by VFX status.
- When an output or node of an unknown form is found, or the check fails, Omni stops without using the copy and gives the reason (Fail Closed). This can also happen when a Unity update changes the VFX Graph templates.

For VFX that use a Shader Graph with `Output Single Mesh`, only the shader reference inside the copy is pointed to the generated version of that Shader Graph. The same applies to a `.shader`; if it has no logarithmic version yet, the version is created together with the copy. If it cannot be created, the reason is reported. The original `.vfx`, Shader Graph and `.shader` do not change.

## How to read the status

| Status | Meaning |
| --- | --- |
| `Ready` | All the needed VFX copies exist and have passed the check |
| `NeedsGeneration`, `Generating` | A copy is needed, or is being made |
| `Stale`, `Faulted` | A copy is out of date, or cannot be made. A Player build stops if the VFX goes into a logarithmic build (used by any Scene in the build, or in Resources) |

## Space and lighting

The spatial contract of VFX is the same as for logarithmic Lit of a Mesh.

| Processing | Position used |
| --- | --- |
| Rasterization (clip, view, clip of the previous frame) | The camera-relative position after the mapping (render space) |
| Lighting, shadows, additional lights, APV, reflections | The physical position before the mapping (logical space) |
| Sorting by distance in World space | The "target − viewpoint" distance after the mapping |
| Processing that uses scene depth (Soft Particle, Decal output) | Converts the depth after the mapping back to physical distance before comparing |

- The URP Lit output lights at the physical position. If a rendering pass without the logarithmic processing is found, that copy is not used, and the reason is reported (Fail Closed).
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
| VFX without a logarithmic copy: N / M | Of all the VFX in the project (M), the number that have no logarithmic copy (N). VFX that you do not use can stay without one | Counted automatically | 0 or more |
| Create N logarithmic copies | Creates the copies of all the VFX in the list. Not available during Play | — | — |
| Move These Copies to the Trash… | After a confirmation, moves the copies whose original VFX no longer exists to the trash. Shown only when there are such copies | — | — |

## What happens when you change a setting

- When you save the original VFX, or a Shader Graph or `.shader` it uses, the copy is rebuilt automatically.
- If you edit a copy directly, Omni stops without overwriting it and asks you to edit the original VFX. If you delete the copy, it is rebuilt the next time it is needed.
- A copy used only through Addressables, an AssetBundle, or a Prefab with the label `OmniVfxCopy` is not rebuilt automatically after you delete it. Create it again with "Create N logarithmic copies" in the Omni Manager. The AssetBundle assignment and labels of the copy are lost, so set them again.
- If the copy of a VFX in use cannot be made, switching to logarithmic and Player builds stop with the name of the VFX and the reason. A build checks the VFX of every Scene in the build, including Scenes without `RadialCamera`, and of Resources.
- Play mode in the Editor does not stop when there is no usable copy. That VFX is drawn at a wrong position and depth, and a warning appears in the Console.
- When an original VFX no longer exists, its copy is not deleted automatically. This lets Scenes and Prefabs that refer to the copy recover if the original comes back. If you do not need the copies, move them to the trash with the button in the Omni Manager. Copies that were edited directly and copies used by open Scenes are left out.

## Relationship to other features

- Preparation for switching and for Player builds is handled by the [Omni Manager overview](omni-manager.md) and [Building a player](build.md).
- For Soft Particle and effects that read scene depth, see [Soft particles](soft-particles.md) and [Depth fade (effects that read scene depth)](depth-fade.md).
- Particle System (the older particles) is in [Particles](particles.md).

## Notes

- The MaterialPropertyBlock of a Renderer does not reach the shader of a VFX output.
- The VFX Renderer does not accept overrides of `Renderer.bounds` and `localBounds`. Culling is always done with the VFX's own Bounds.
- VFX used in logarithmic rendering are imported twice, once for the original and once for the copy. The first switch takes longer.
- When you save the Scene while editing in logarithmic rendering, the VFX particles start over from the beginning.
- While you edit a VFX Graph, the logarithmic display does not change. Saving applies the change to the copy.
- While drawing in logarithmic rendering, reading `VisualEffect.visualEffectAsset` in code returns the copy, not the original. Change code that compares it with the original Asset.
- When you press "Edit" on a `VisualEffect` during logarithmic display, the copy opens, not the original. To edit, press "Open the Original VFX" at the top of the Inspector. When you double-click a copy in the Project window, the original VFX opens.
- If Prefabs are not saved as text (Force Text in Asset Serialization), Omni cannot restore the original VFX in a saved Prefab that contains a copy.
- Behavior with Addressables and AssetBundle is not verified.
- This page gives no numbers (such as the degree of image agreement).

## Related

- [Omni Manager overview](omni-manager.md)
- [Lighting](lighting.md)
- [Particles](particles.md)
- [Decals](decals.md)
- [Verification Hub](verification-hub.md)
- [Limitations](limitations.md)
