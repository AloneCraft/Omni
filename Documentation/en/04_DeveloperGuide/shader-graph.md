---
id: developer.shader-graph
status: draft
description: "The rules for converting a Shader Graph for Omni's logarithmic rendering: the Custom Function entry points, the nodes the converter replaces automatically, the nodes it cannot replace and the warnings, and the limits on depth."
translationOf: fcd4ac1c413797d9
---
# Working with Shader Graph

For a new effect, make Shader Graph your first choice. Omni's converter inserts the mapping mechanically into the structure of the Graph (which node uses which value), so it fails less often than with hand-written shaders. However, this recommendation is a judgment from the documentation and from the kinds of failure; there is no record that measured and compared conversion success rates.

When you switch to logarithmic rendering, the converter makes a **copy of the Graph**, and the Material references it. The original Graph does not change. The copy is created under `Assets/Radial/User/` (if it comes from Assets) or `Assets/Radial/Packages/<package name>/` (if it comes from Packages).

## Graphs that can be converted

| Kind of Graph | Conversion | Limit |
| --- | --- | --- |
| URP Lit, URP Unlit | Possible | A node is inserted that passes the vertex position to the mapping |
| URP Fullscreen | Possible (a dedicated path) | Vertices are not converted. Scene Depth is turned back into physical depth |
| URP Decal | Possible (a dedicated path) | The Projector Pass does not map vertices |
| A Graph in the old format (Master Node) | Not possible | It stops and shows the reason and the fix. Open the Graph in the Shader Graph window and save it again, then convert it |
| Six-Way, Terrain Lit | Possible | |
| Canvas / UI, 2D Sprite | Not possible | Stops with a reason |
| A Graph with no URP SubTarget (HDRP, Built-in, VFX only) | Not possible | Stops with a reason |
| A Sub Graph by itself | Not converted by itself | It is used inside the parent when the parent Graph is converted |

VFX Graph is handled by a different mechanism from Shader Graph ([VFX Graph](../02_UserGuide/vfx-graph.md)).

## How to write a Graph

- Set the Target to **Universal**, and build it as Lit or Unlit (Fullscreen for the whole screen, Decal for projection).
- In a Lit Graph, **do not delete the Emission block**. Deleting it does not stop the conversion, but only the logical view vector for PBR is not injected, and the physical view vector remains.
- In Fullscreen, **do not delete the Base Color block**. When you enable Depth Write, also do not delete the depth block that matches its Depth Write Mode (Eye / Linear01 / Raw). If you delete it, the conversion stops.
- For Decal, set Active Targets in Graph Settings to **one Universal (Material = Decal)**, and enable either Affect BaseColor or Affect Emission.
- Compute vertex deformation **in Object space**. A round trip out to World and back to Object goes through Unity's float matrices, so precision breaks at huge coordinates. For calculations that need a position, make `Position` (Object) your first choice.
- Set the Graph precision to `Single`.

## View direction (View Direction)

The view vector that URP passes to a Graph does not become the logical view vector in Radial (because it is a direction computed from the mapped world position). So the converter replaces it **inside the copy of the Graph**, as follows.

| How the Graph uses it | What the converter does |
| --- | --- |
| The `View Direction` node (Object, View, World, Absolute World) | Replaces it with a Custom Function for the logical view vector |
| `Fresnel Effect`, `Reflection Probe`, and `Sample Reflected Cubemap` with the view input unconnected | Connects the logical view vector |
| Fullscreen and Decal Graphs | No replacement and no warning. You check the position and the view vector |

The following uses **cannot be fixed and give a warning**.

- `View Direction` in Tangent space
- `View Vector` (its length becomes the raster distance)
- `Parallax Mapping`, `Parallax Occlusion Mapping`
- A view vector inside a Sub Graph (including nested ones). Add a Vector3 input to the Sub Graph and connect the parent's `View Direction` to it.

The warning appears in the Console at every conversion, and also in the Shaders tab of the Omni Manager. For a Graph that you have fixed, or that you have confirmed is fine as the result, select its row in the Shaders tab and press "Mark as Handled", and the warning stops. This is your declaration, not a verification. If you edit the Graph, the record no longer matches and the warning comes back. The record is kept in an `OmniRadialGraphWarningAcknowledgements` asset (by default in `Assets/Settings/Omni/`) and can be shared with Git.

The logical view vector assumes a perspective camera (with an orthographic camera the direction is not constant).

## Trace the distance a node receives

This example applies an effect only within eight metres at the centre pixel. Move the surface beyond that boundary and switch between Plain mapping and Omni. Watch what happens to the mask when the units change. Select Fullscreen to inspect the screen-depth path, or Decal to test whether the sample lies inside the projector volume.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=SceneDepth" title="Trace the distance a node receives" loading="lazy" height="830"></iframe>

[Open the Graph experiment on its own](../../Shared/Interactive/shader-conversion/index.html?shader=SceneDepth)

## Scene Depth

With H2 active, the depth attachment holds H2-encoded logical eye depth for depth testing. In a converted Graph, Scene Depth recovers physical depth from the perspective sampling copy. Select **Eye** to compare depths in metres. **Raw** uses the Graph’s own depth parameters, so do not apply H2 decoding again.

- In Fullscreen, it works even without a Scene Depth node.
- In Lit / Unlit, it works only when the Graph requires the depth texture (when there is Scene Depth, Scene Depth Difference, or a Sub Graph that uses depth).
- `SampleSceneDepth` inside a Custom Function is not replaced in a Lit / Unlit Graph that has no Scene Depth-type node. The reliable way is to pass the output of a Scene Depth node to the Custom Function as an argument.
- If you read depth from a Texture you copied yourself, it cannot be turned back into physical depth and does not match the standard.
- In perspective, Scene Depth uses the RadialCamera's logical Far Clip for empty pixels and when an unavailable depth texture returns the far-depth fallback. Eye gives physical distance, and Linear01 gives the fraction of the logical Far Clip. Set the RadialCamera's Far Clip to match the standard camera's far distance for effects such as fog. Enable the URP depth texture for effects that need the depth of actual surfaces, such as fading water where it meets terrain.

### Per-pixel depth (SV_Depth)

URP Lit and Unlit Graphs have no per-pixel depth output block. The converter adds depth output to passes that write depth (colour, DepthOnly, DepthNormals, Scene selection and Picking). The mesh surface and the encoding used by each pass determine the depth value.

An effect that draws its contents by ray tracing (a black hole, a volumetric nebula) draws on the mesh of an outer shell, so the depth order against objects inside the shell may not match. Make the shell a size that does not overlap other objects, or use Fullscreen's Depth Write.

## Custom Function

Use Custom Function (Type = File) for heavy processing. The entry points are in `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl`, and every function has a `_float` version and a `_half` version.

| Function | Input (space) | Output (space) | Who places it |
| --- | --- | --- | --- |
| `RadialKeepObjectPosition` | `PositionOS`: Object space (unmapped). The other 10 are arguments that keep the declaration | Passes the Object-space position through as it is. The vertex hook does the actual mapping | The converter (Lit / Unlit) |
| `RadialGetLogicalViewDirection` | `PositionOS`: Object space (unmapped) | The normalized logical view direction (from the surface toward the camera) | The converter (Lit with Emission) |
| `RadialPreserveEmission` | The logical view vector and the original Emission | Passes Emission through as it is. Saves the logical view vector to the fragment | The converter (Lit with Emission) |
| `RadialPreserveDecalAlpha` | The original Alpha | Passes it through as it is. Enables the Projector's depth reconstruction | The converter (Decal) |
| `RadialPreserveFullscreenColor` | The original color | Passes it through as it is. Enables the replacement of Scene Depth with physical depth | The converter (Fullscreen) |
| `RadialFullscreenDepth` | The screen position, the physical depth, and Mode (0 = Eye, 1 = Linear01, 2 = Raw) | Value for the active depth encoding. With H2 enabled, Omni encodes physical eye depth using H2 | The converter (Fullscreen with Depth Write enabled) |

**The converter adds these to the copy of the Graph automatically. You do not need to place them yourself.** The functions that pass values through as they are exist so that the Graph keeps this include, and so that the replacements inside the include (the vertex hooks and the depth reconstruction) take effect. The list is in [Custom Function (API reference)](../APIReference/ShaderGraph/custom-functions.md).

### When you write your own Custom Function

- **Pass position, view vector, normal, depth, and time as arguments from input nodes.**
- Name the function `functionName_float`.
- To pass time or similar globally, declare it as a Graph property and set Scope to Global.
- Do not read `GetWorldSpaceViewDir` and similar functions directly in HLSL. Whether the include replaces them depends on the order of includes, and the value after replacement is not always the logical view vector.
- In Fullscreen, the converter loads the Custom Function (File) HLSL after the replacements. Pass the value from `SampleSceneDepth` to `LinearEyeDepth(raw, _ZBufferParams)` to obtain physical depth along the camera’s forward axis.

## Nodes with no check and no warning

The following nodes have **no static check and no warning**. If you use them, always confirm on a real screen at long distance: `Position` (World, Absolute World, View), `Camera`, `Object`, `Transform`, `Screen Position`, `Scene Color`, the contents of a Custom Function, `Fog`.

## Samples

There are five sample scenes in `Assets/Developer/Verification/Core/Fixtures/Shaders/GraphSamples/`.

| Scene | Content |
| --- | --- |
| `BlackHole.unity` | The gravitational lensing of a black hole (Unlit) |
| `Nebula.unity` | A ring nebula (Unlit. A volume you walk inside the shell of) |
| `Star.unity` | The surface of a star (Unlit) |
| `Planet.unity` | The Moon (Unlit. Custom Function and Sample Texture 2D) |
| `DepthMarch.unity` | A sphere and a ring drawn by full-screen ray tracing intersect with meshes through depth (Fullscreen, Depth Write) |

Each scene lines up three columns: the Graph before conversion, Radial identity (no mapping applied), and Radial logarithmic.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Custom Function entry points, depth, view vector | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `RadialKeepObjectPosition_float`, `RadialFullscreenDepth_float`, `OmniRadialGraphPhysicalSceneDepth` |
| The range of Graph conversion, view-vector warnings | `DevelopmentDocs/RadialGenerator.md` | "What Shader Graph conversion can do" |
| The list of contracts | `Assets/Omni/Core/Documentation/ShaderApi.md` | "Existing includes and entry points" |
| Samples and the limits on depth | `Assets/Omni/Core/Documentation/ShaderGraphSamples.md` | "Limits on depth" |
| How to write a Graph | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | "How to write a Shader Graph" |

## Related

- [Make your own shaders work](custom-shaders.md)
- [Using the HLSL functions](hlsl-functions.md)
- [Using the shader conversion and injection system](shader-injection.md)
- [Shader Graph and your own shaders (user guide)](../02_UserGuide/shader-graph.md)
- [Custom Function (API reference)](../APIReference/ShaderGraph/custom-functions.md)
