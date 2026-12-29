---
id: guide.shader-graph
status: draft
description: "How to use Materials made with Shader Graph in Logarithmic Rendering: the kinds of Graph that can be converted, the sample Scenes, the limits on depth, and the meaning of view-direction warnings and Marked as Handled."
translationOf: a0ad5a923f08b787
---
# Shader Graph

Omni converts Shader Graphs (URP Lit, Unlit, Fullscreen and Decal) into copies for Logarithmic Rendering in your environment. When you make your own effects, we recommend starting from Shader Graph rather than a hand-written `.shader`. This is because conversion can work mechanically from the structure of the Graph (which node uses which value).

## Compare view vectors in a graph

Move the observing eye sideways. Compare the physical view vector with the difference between two mapped positions before inspecting a reflection or rim effect.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=SpeedTree9_URP" title="Compare view vectors in a graph" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=SpeedTree9_URP)

## Purpose

It lets Materials made with Shader Graph be drawn correctly in Logarithmic Rendering, even at far distances. It explains in advance the kinds of Graph that can be converted, and what conversion does not add (depth specification).

## When to use it

- When you make your own effects such as planets, stars and black holes.
- When you use Materials of the Shader Graphs bundled with URP in logarithmic rendering.
- When a view-direction warning appears.

## Steps

1. **Make a Graph.** Set the Target to `Universal` and make a Lit or Unlit. Use Fullscreen for full-screen effects, and Decal for projection.
2. **Make a Material.** Make a Material that uses the Graph and assign it to an object.
3. **Switch to logarithmic.** In the Omni Manager, switch to Logarithmic Rendering. Conversion runs automatically and a copy is created in `Assets/Radial/User`. The original Graph does not change. If you change the original Graph later, press "Update logarithmic Shader" in the [Shaders tab](omni-manager-shaders.md) or switch again (editing alone does not rebuild it). Do not edit the copy by hand. An update overwrites it.
4. **Check.** Check the appearance on the actual screen at far distances. In the "Shaders" tab of the Omni Manager, check things such as view-direction warnings ([Shaders tab](omni-manager-shaders.md)).

### Graphs that can be converted

| Kind | Conversion |
| --- | --- |
| URP Lit, Unlit | Possible |
| Fullscreen | Possible |
| Decal | Possible |
| TextMesh Pro Graphs (TMP_SDF-URP Lit, Unlit) | Possible |
| Formats older than Shader Graph 10 (Master Node) | Not possible. Open the Graph in the Shader Graph window and save it again, then convert it. For a Graph inside a package, copy it to `Assets` first. On Unity versions that Omni bundles shaders for, the three `AutodeskInteractive` Graphs of URP are available already converted |
| Six-Way, Terrain Lit | Possible |
| Canvas, UI, 2D Sprite, Graphs for non-URP only | Not possible. It gets the diagnostic display, with a reason |

### TextMesh Pro text

TextMesh Pro 3D text can be drawn in logarithmic rendering without the Graphs above. The default text Shaders (`Distance Field`, `Mobile/Distance Field` and their SSD versions) switch automatically to Omni's logarithmic text Shader when you switch to Logarithmic Rendering.

- Bold, color, outline, underlay, glow and bevel settings carry over as they are.
- Omni creates a copy of the Material under `Assets/Radial` and uses it only for 3D text. The original Material, the font and UI text do not change.
- To change how the text looks, go back to Standard Rendering and edit the original Material. The next switch updates the copy.
- As with the standard text, fog does not apply and no shadow is cast.
- Text that a script creates after the switch uses the original Material of the font. To draw it in logarithmic rendering, assign the copied Material to `fontSharedMaterial`.
- Special Shaders such as Overlay, Bitmap, Surface and Sprite are not replaced. Use the TMP_SDF-URP Lit or Unlit Graph.

### Rules to follow when making one

- **Do not delete the Emission block (Lit).** Conversion does not stop if you delete it. However, with no warning, only the logical view direction for PBR stops being added.
- **In Fullscreen, do not delete the Base Color block.** When you enable Depth Write, do not delete the depth block that corresponds to its Depth Write Mode either. If you delete it, conversion stops.
- **For Decal, make Active Targets a single Universal.** This is so that conversion does not stop.
- **Take the view direction with the View Direction node.** Object, View or World are all fine, and conversion replaces it with the logical view direction. The logical view direction is also connected to Fresnel Effect, Reflection Probe and Sample Reflected Cubemap whose view-direction input is not connected. In Fullscreen and Decal Graphs there is neither replacement nor warning.
- **Compute vertex deformation in Object space.** A round trip that goes out to World and back to Object passes through Unity's float matrices, and precision breaks at huge coordinates.
- **Read depth with the Scene Depth node.** With H2 active, Omni supplies a perspective depth copy for screen effects. Select **Eye** in the converted Graph to compare physical depths in metres.
- **Write heavy processing in the HLSL of a Custom Function node (Type = File).** Name the function `FunctionName_float` and set the Graph precision to Single. Pass position, view direction, normal, depth and time as arguments from the input nodes.
- **Make global values such as time into Graph properties.** Set the Scope of that property to Global.

### Samples

Samples to follow when you make your own effects are in the verification Scenes.

| Scene | Contents |
| --- | --- |
| `BlackHole` | Gravitational lensing of a black hole. Star field, photon ring, accretion disk |
| `Nebula` | A ring-shaped planetary nebula. A procedurally generated volume, with no photographs |
| `Star` | A stellar surface. Granulation, sunspots, flares, limb darkening |
| `Planet` | The Moon. Custom Function, Sample Texture 2D, lighting Custom Function |
| `DepthMarch` | A sample that writes depth in full screen. A sphere and a ring intersect the floor, pillar and box meshes by depth |

The `Verification/Examples` scenes listed here belong to the development project. For a scene you can open in the distributed package, use the [Quick Start sample](../01_QuickStart/sample-scene.md).

These are in `Assets/Developer/Verification/Core/Fixtures/Shaders/GraphSamples`. `GraphEffect_BlackHole`, `GraphEffect_Nebula`, `GraphEffect_Star`, `GraphEffect_Planet` and `GraphEffect_FullscreenDepth` in `Assets/Developer/Verification/Core/Examples` are Scenes that line up the same kinds of effects in Standard and Logarithmic for comparison (their contents are separate from the samples above). Object samples are lined up in three columns (from the left: the Shader Graph before conversion, Radial identity, Radial logarithmic).

- If the Shader Graph and Radial identity look the same, conversion has not changed the appearance.
- The difference between Radial identity and Radial logarithmic is the effect of the logarithmic mapping alone. The mapping compresses only the distance, without changing the direction seen from the camera.
- The columns are side by side, so the viewing angle differs a little from column to column. This is why the phase of the Moon differs between columns.

The Scene saves only the Materials before conversion. The two Radial columns are swapped, when the Scene is opened, to copies made in your environment. They are returned just before saving, so it is not a change to the Scene. If conversion was not possible, that column is not drawn and the reason appears in the Console.

There are also verification Scenes for the Graphs bundled with URP (such as `ShaderGraph_AutodeskInteractive`) ([Managing shaders](shaders.md)).

## Settings

Shader Graph has no Omni-specific settings. The only setting is "Marked as Handled" for view-direction warnings, handled in the Shaders tab.

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Marked as Handled | Stops the view-direction warning for the current contents of the Graph. The record is saved in a project Asset and can be shared through version control | Not checked | Handled, not checked |

## What happens when you change a setting

### View-direction warnings

Conversion cannot fix the following uses, and they become warnings.

- View Direction in Tangent space
- View Vector
- Parallax Mapping, Parallax Occlusion Mapping
- A view direction inside a Sub Graph (including nested ones)

When a warning appears, in the Radial copy that view direction stays the raster view direction instead of the logical view direction. The warning appears at conversion time and in the Shaders tab.

- For a Sub Graph, add a Vector3 input to the Sub Graph and connect the parent Graph's View Direction to it.
- When you have fixed it, press "Mark as Handled". This is your declaration. It does not mean that Omni verified it. Even if you fix a Sub Graph, the handled mark is not cleared automatically.
- When you edit the Graph, the handled mark is cleared and the warning comes back.
- The warning is about appearance, and is separate from the conversion guarantee (guaranteed, validated only). It also appears for Graphs that are guaranteed.
- Sub Graph warnings cover the Sub Graphs under `Assets` and in embedded Packages directly under the project's `Packages`. Sub Graphs inside Packages that come from a Registry (such as the Graphs bundled with URP) cannot be read, and no warning appears.

### Limits on depth

**Lit and Unlit Graphs.** URP Lit and Unlit have no per-pixel depth output block (`SV_Depth`). Omni obtains depth from the mesh surface and writes it in the format used by the pass. Graph nodes cannot override that depth.

Effects that draw their interior with ray tracing (black holes, volumetric nebulae) are drawn on the mesh of an outer shell, so the following differences appear.

| Effect | Hand-written Shader | Shader Graph |
| --- | --- | --- |
| Black hole | Writes the depth of the point on the pixel's line of sight at the same distance as the center, and compares with that depth. Objects inside the shell also correctly come in front of or behind the center | Transparent without writing depth, and compares on the back face of the shell. An object inside the shell that is behind the center should be hidden, but is not |
| Nebula | — | Adds the light from all the sections where the ray passes through the shell. Even when there is an object inside the shell, the light behind it is overlaid on the object |
| Star, Moon | — | They are opaque surfaces, so they come in front and behind correctly, with the same depth as ordinary meshes |

The way to avoid this is to make the shell of the effect a size that does not overlap other objects. When it cannot be helped, use a hand-written Shader or a Fullscreen Graph.

**Fullscreen Graphs.** When you enable **Depth Write** in the Graph settings, a block for one of Eye Depth, Linear01 Depth or Raw Depth (chosen with Depth Write Mode) appears, and you can write per-pixel depth. The sample is `DepthMarch`.

- For pixels that are not hit, use alpha 0 and a "far" depth. With the depth comparison (Less Equal), it does not overwrite what was already drawn.
- "Far" is a large value such as 1e30 for Eye Depth, 1 for Linear01 Depth, and the far value (`UNITY_RAW_FAR_CLIP_VALUE`) for Raw Depth. Do not use an Eye Depth equal to the Camera's far.
- If you read the depth of the floor inside ray tracing, enable the Camera's depth texture.
- With Depth Write enabled, Omni writes the depth supplied by the Graph using the scene’s encoding. If H2 is active, Omni encodes physical eye depth with H2. See [Depth Fade](depth-fade.md) for reading distance with Scene Depth.

## Relationship to other features

- How conversion works is in [Shader conversion](shader-conversion.md).
- View-direction warnings and "Marked as Handled" are handled in the [Shaders tab](omni-manager-shaders.md).
- The details of the rules for writing Shader Graphs are in the Developer Guide: [Working with Shader Graph](../04_DeveloperGuide/shader-graph.md).
- VFX Graph is in [VFX Graph](vfx-graph.md).

## Notes

- The following nodes have no static check or warning. When you use them, check on the actual screen at far distances: `Position` (World, Absolute World, View), `Camera`, `Object`, `Transform`, `Screen Position`, `Scene Color`, the contents of a Custom Function, `Fog`.
- Whether a Graph that uses the matrix of the Transform node renders correctly for objects beyond the safe range (10 km) has not been checked in the samples.
- Graphs for Canvas, UI and 2D Sprite, and Graphs for non-URP only, are not converted and get the diagnostic display. A build that uses logarithmic rendering stops if diagnostics remain.
- The names and operations on the Shader Graph screen change with the Unity version. Check in Unity.

## Related

- [Shader conversion](shader-conversion.md)
- [Managing shaders](shaders.md)
- [Shaders tab](omni-manager-shaders.md)
- [Working with Shader Graph](../04_DeveloperGuide/shader-graph.md)
- [VFX Graph](vfx-graph.md)
