---
id: guide.scene-brg
status: draft
description: What Scene BRG (batched rendering) draws in batches, which Renderers are included and which are not, how to prepare BRG Materials, and how to tell whether it is on or off.
translationOf: db36c95e94138868
---
# Scene BRG (batched rendering)

Scene BRG is Omni's rendering path that passes the Mesh Renderers of the loaded Scenes to the GPU in batches through Unity's BatchRendererGroup (BRG). It works with both Standard Rendering and Logarithmic Rendering.

## Check whether a renderer joined the batch

Read the active backend in the batching tab, then inspect material preparation for the renderer you care about. An active backend can still have renderers that do not meet the eligibility rules below.

![Check whether a renderer joined the batch](../../Shared/Images/scene-brg-tab.png)

## Purpose

To draw a large number of Mesh Renderers quickly while keeping the rules of Logarithmic Rendering (mapping, depth, lighting).

## When to use

- When you want to reduce the rendering load in a Scene with a large number of objects.
- When the Omni Manager shows "Scene BRG preparation failed".
- When the look does not change although you changed a Material.
- When you want to take a particular Renderer out of batched rendering.

## How it works and what it solves

Unity's BatchRendererGroup gathers many objects into one GPU buffer and draws them with few commands. As it is, it cannot be used for logarithmic rendering. It holds object positions as `float` matrices, so far objects lose precision. Also, the test that skips objects outside the screen (culling) does not work correctly on positions after compression. Scene BRG solves this as follows.

### Keeping nearby objects in shape far from the origin

Imagine a house about 12 m in front of the camera. Move both one light year from the origin and the house is still about 12 m ahead. Rounding both world positions to `float` before subtraction can erase the entire 12 m gap.

For camera-relative rendering, Scene BRG subtracts the 192-bit Logical positions on the CPU, then sends the difference to the GPU as a mantissa and an exponent. It also sends the high and low parts of the camera position in object space for ray–plane intersections. Moving the house a light year away from the camera itself increases the relative distance and reduces the precision available for small details.

Below the diagram, choose the “One light-year” mark in “Distance from the origin”. In “Round, then subtract”, the house collapses to a single point and only the dashed outline remains. In “Subtract, then round (Omni)”, the house keeps its shape. Drag a picture sideways to move the camera. The dashed outline is the true shape, the solid outline is the drawn shape, and “Largest vertex shift” is the vertex position error. To see how often the farther of two overlapping surfaces wins the depth test, open [the two-plate error rate and E25 diagram](../../Shared/Interactive/largeworld-plate-gap/index.html).

<iframe class="omni-interactive" src="../../Shared/Interactive/camera-relative/index.html" title="Drawing a nearby object far from the origin" loading="lazy" height="760"></iframe>

If the diagram does not appear, [open the interactive diagram on its own](../../Shared/Interactive/camera-relative/index.html).

### Differences are kept per camera

"The difference from the camera" depends on the camera. The Scene View and the Game View have different values. Scene BRG keeps each camera's differences in a separate area of the same buffer (up to 64 cameras). It tells cameras apart by the Camera component, not by the Camera's GameObject. Replacing the camera on the same GameObject does not mix in old values.

When only the camera moves, even stationary Logical objects change position relative to it. Scene BRG updates the relative positions and the high and low parts of the viewpoint for that camera. This takes CPU time and transfers data to the GPU. When there are many objects, the Unity Job System and Burst split the calculation across CPU cores. Rotating the camera in place lets Scene BRG reuse the same relative positions if the objects stay still.

### Data is laid out per item

Inside the buffer, data is not grouped per object. It is laid out per item: "matrices", "lightmap positions", "Light Probe coefficients", "differences from the camera" (a layout called SoA). The first entry is an all-zero sentinel, and real objects start at the second entry. If an object without values is drawn by mistake, nothing appears.

### Culling is separated before and after compression

- Cameras that are not logarithmic skip objects outside the screen with the same plane test as Unity.
- Logarithmic cameras, and shadows, picking and selection outlines, do not use the plane test and output every object. Positions after compression cannot be tested correctly with planes. Drawing everything is chosen over hiding something by mistake.
- In both cases, Scene BRG first checks that every object's Bounds are finite numbers. If a value is broken, it stops without drawing.
- Visibility is computed once with Burst, and the same result is used both to count objects and to write the draw commands.

### Materials are drawn with a copy per original Material

Drawing with BRG needs a BRG variant of the shader. Scene BRG makes one BRG Material per original Material GUID and shares it across every Scene that uses the same Material. The original Material's values are copied into the copy. The draw order (Render Queue) is copied too, because Unity resets the Render Queue to the default when the shader changes.

During Play and in a Player, Scene BRG draws with an in-memory copy of that BRG Material. When a value of the original Material changes, the new value is written to the in-memory copy. The BRG Material asset is not modified.

### A problem in one Renderer does not stop everything

A Renderer that batch drawing cannot represent (one with an external MaterialPropertyBlock, SpeedTree, and so on) stays on normal drawing by itself. Batch drawing for the whole Scene does not stop. During Play and in a Player, the same applies to a Renderer whose Material has no BRG Material (a copy made by `Renderer.material`, for example).

On the other hand, when preparing the BRG Materials itself fails, Scene BRG does not take over Renderers until it succeeds (Fail Closed). This avoids showing a plausible but wrong image.

## How to tell whether it is on or off

The "Batched rendering (BRG)" tab of the Omni Manager shows the current backend (the rendering method).

| Display | Content |
| --- | --- |
| BatchRendererGroup (product) | Drawn with Scene BRG |
| Legacy (for verification) | Drawn with the original Renderer. Scene BRG is not used |

While there is a camera that draws with a Forward (not Forward+) Renderer, Scene BRG is not used and Legacy is used ([Forward and Forward+](forward-and-forward-plus.md)). When that camera is gone, Scene BRG is made again.

## Renderers that are included and not included

Scene BRG automatically collects the Mesh Renderers of the loaded normal Scenes. It does not collect the following Renderers, and leaves them on the path of the normal Radial Mesh Renderer. Only that Renderer drops out; Scene BRG for the whole Scene does not stop.

| Condition | Reason |
| --- | --- |
| `RadialSceneBatchRendererExclusion` is attached | An explicit marker to exclude it |
| It has a MaterialPropertyBlock set by something other than Omni (a Renderer whose `material.*` is written by an Animator, for example) | It cannot be expressed in batched rendering |
| It uses a Material that is not a persistent asset (a copy made by `Renderer.material`, for example) | A BRG Material cannot be made |
| `RadialIdentityWarp` is attached | There is no mechanism to switch to the identity for each Instance |
| Listed in a `LODGroup` on the same GameObject or one of its ancestors | Excluded from automatic Scene BRG registration so regular rendering preserves Unity's LOD selection and CrossFade |
| A SpeedTree Material (URP's SpeedTree 7, SpeedTree 7 Billboard, SpeedTree 8 and their logarithmic variants) | It falls outside the rules of the SRP Batcher, and BatchRendererGroup refuses to draw it |
| Uses a Shader Graph Material that depends on the SpeedTree 8 or 9 wind HLSL | Wind history and the Scene BRG transforms use the same DOTS constant buffer |
| It has more Materials than its Mesh has Submeshes (except in a static batch) | Unity draws the extra Materials on top of the last Submesh. Batched rendering draws only one Material for each Submesh |
| A patch that is rebuilt every time near a long triangle (`OmniNearPatch`) | Its shape keeps changing |
| It is under a hidden GameObject that is not saved | Not a target of automatic collection |

Renderers that have no Material at all, and Renderers that do not yet have a Mesh, are not collected either.

A Particle System or VFX is not a Mesh Renderer, so it is not included. The ground surface of a Terrain is drawn with dedicated patches ([Terrain and vegetation](terrain.md)).

There is an entry point for putting Mesh Renderers created by code at run time into batched rendering, but it is outside the official public API.

## Changing Renderers and Materials at run time

During Play and in a Player, Scene BRG checks the settings of the Renderers it draws and the values of their original Materials at the end of `LateUpdate`. Changes made by scripts and animations appear in the same frame.

| What you change | Result |
| --- | --- |
| `Renderer.enabled`, `GameObject.SetActive` | Applied. The Renderer stays in batched rendering |
| Position, rotation or scale | Applied. The Renderer stays in batched rendering. Depending on the execution order of the script that makes the change, it can appear one frame late |
| Values of the original Material (`sharedMaterial`), such as colors and textures | Applied. The Renderer stays in batched rendering |
| Shadow casting, Layer, Mesh, a replaced Material, or a MaterialPropertyBlock | Only that Renderer returns to normal rendering |
| Values of `Renderer.material` | Unity makes a copy of the Material, so only that Renderer returns to normal rendering |
| Render Queue or Shader of the original Material | Only the Renderers that use that Material return to normal rendering |
| `Renderer.forceRenderingOff` | Not applied. Omni uses it to hide the original Renderer. To hide an object, use `Renderer.enabled` |

- Renderers that return to normal rendering are still drawn correctly in Logarithmic Rendering. The next time Scene BRG is rebuilt (when a Scene is loaded, for example), they go back to batched rendering if they meet the conditions. Renderers that use a Material whose Shader was replaced stay on normal rendering until you restore the original Shader.
- In large Scenes, changes other than `Renderer.enabled` are checked over several frames and can appear up to 7 frames late. This applies to receiving shadows, the Rendering Layer Mask, and the second and later Materials when there are more than 256 Renderers, to the other Renderer settings when there are more than 4,096 Renderers, and to the values of the original Materials when there are more than 64 Materials. A Material whose values keep changing is checked every frame from the second change.
- When you replace the Materials or Meshes of many Renderers at run time, attach `RadialSceneBatchRendererExclusion` from the start to avoid the work of taking them out of batched rendering.
- While a Renderer with a [Logical Transform](logical-transform.md) uses normal rendering, Omni assigns an in-memory copy of its Material. When you change the original Material, only the changed values are copied. `Renderer.sharedMaterial` returns the copy, and values written directly to the copy also appear.
- Omni detects changes to values listed in the `Properties` block of the Shader, keywords, enabled Passes and the Render Queue. If you write only values that are not in `Properties` (with `SetMatrix` or `SetFloatArray`, for example) to the original Material later, they do not appear.
- For a Renderer in batched rendering, `Renderer.isVisible` stays `false`, and `OnBecameVisible` is not called.

## Steps

Normally you do nothing. Even if the Omni Manager is not open, the BRG Materials of the loaded Scenes are prepared automatically after a Scene is opened or closed, an asset changes, an Undo, the start of Play, or the switch between Standard and Logarithmic.

To prepare them again by hand, use "Operations" in the "Batched rendering (BRG)" tab of the Omni Manager. Either one runs at the next safe Editor update. They cannot run during Play or compilation.

| Button | Content |
| --- | --- |
| Re-check and regenerate BRG Materials of loaded Scenes | Checks the BRG Materials of the loaded Scenes, rebuilds the missing and the outdated ones, and copies everything again from the original Materials. Also use it when you want Material values changed before saving to be reflected |
| Generate for everything, including the Scenes in Build Settings... | Makes the BRG Materials of the enabled Scenes in Build Settings and of the loaded Scenes, and rebuilds the manifest with that set. It takes time |

For the detailed screens, see [Scene BRG in the Omni Manager](omni-manager-scene-brg.md).

## BRG Materials

Scene BRG draws with BRG Materials made for each original Material.

- They are made in `Assets/Radial/BRG` for each GUID of the original Material. All the Scenes that use the same Material share them.
- As long as it draws with Scene BRG, BRG Materials are needed in both standard and logarithmic. They are not needed in Legacy.
- Even when a Terrain shader (Terrain Lit and so on) is assigned to a Mesh Renderer, it is drawn with a BRG Material whose inputs have been converted.

## Preparation state

Check it in the "Scene BRG" row at the top of the Omni Manager and in the "Batched rendering (BRG)" tab.

| State | Meaning |
| --- | --- |
| Ready | The BRG Materials and the manifest that the loaded Scenes need are all in place |
| Preparing... | Preparation has been scheduled or is running |
| Failed (Scene BRG updates are stopped) | Preparation failed. The stage, the original Material, the Shader, the reason and the affected Renderers are shown |
| Not needed (Legacy backend) | Drawing does not use BRG Materials |
| Not checked | Not checked yet during this Editor session |

While preparation is failing, Scene BRG does not take over or update Renderers until it succeeds (Fail Closed).

"Ready" shows that the BRG Materials are in place. It does not show that the GPU has accepted every draw. When Unity refuses to draw for a reason such as "not SRP Batcher compatible", an error is shown in the Console.

When Play starts, the same verification is done while still in edit mode. If it does not pass, it rebuilds (at most 2 times) and verifies again. If it still does not pass, the preparation for Play is stopped with a reason. If it keeps stopping, press "Re-check and regenerate" above.

## Culling and Layers

- The Camera's Culling Mask is respected. Unity does not narrow BRG drawing by the Culling Mask, so Scene BRG checks the Layer and excludes objects.
- Only the Views of non-logarithmic cameras are culled with Unity's planes.
- The Views of logarithmic cameras, and Views other than cameras (shadows, Picking, the selection outline), do not cull with planes and output all the targets. This is because the compressed positions cannot be judged with planes.

## Reflection Probes and Light Probes

- When drawing for a Reflection Probe being baked, only the Reflection Probe Static objects are drawn. For a Realtime Probe, a Probe that includes Dynamic Objects, and during Play, all the targets are drawn.
- For Light Probe interpolation, the position in the baked space is used, not the display position. For a Scene that moves the display Root, see [Light Probes, APV and Lightmaps](light-probes.md).

## Settings

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| `RadialSceneBatchRendererExclusion` | A marker (Component) that takes a Renderer out of batched rendering | Not attached | Attached / not attached |
| Buttons in the "Batched rendering (BRG)" tab | Regenerating BRG Materials | Runs only when pressed | Button |

## Result of changing the settings

- When the look does not change although you rewrote a Material value in Edit Mode, the BRG Material is still old. Changes that are not saved are not reflected in the copy. Press "Check open Scenes and rebuild batched-rendering Materials when needed". If you save the Material, the changes are reflected without pressing it.
- For changes made during Play and in a Player, see "Changing Renderers and Materials at run time" above.
- When you attach `RadialSceneBatchRendererExclusion`, only that Renderer uses normal rendering.

## Relation to other features

- For the Rendering Path, see [Forward and Forward+](forward-and-forward-plus.md); for shadows, [Shadows](shadows.md).
- Build preparation is in [Build](build.md).

## Notes

- The first Play right after a switch may stop with "BRG sidecar is stale" or "BRG sidecar is incomplete". Press Play again. If it keeps stopping, regenerate in the "Batched rendering (BRG)" tab of the Omni Manager.
- SpeedTree uses normal rendering. Watch the load when you place a large amount of it (not measured).
- In a Player build, Omni temporarily sets BatchRendererGroup Variants in the Graphics settings to Keep All ([Render pipeline settings](rendering-pipeline.md)).

## Related

- [Scene BRG in the Omni Manager](omni-manager-scene-brg.md)
- [Forward and Forward+](forward-and-forward-plus.md)
- [Terrain and vegetation](terrain.md)
- [Build](build.md)
- [Limitations](limitations.md)
