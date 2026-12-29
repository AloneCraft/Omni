---
id: guide.shaders
status: draft
description: Where original Shaders and their logarithmic versions are kept, the list of standard URP Shaders that support Logarithmic Rendering (with the matching verification Scenes), the three levels of conversion guarantee (guaranteed, validated only, cannot convert), and the Shaders that are not converted.
translationOf: 9405a36e1daa780d
---
# Managing shaders

To draw in Logarithmic Rendering, the Shader of a Material has to support the logarithmic mapping. This page explains how original shaders and their logarithmic versions correspond, the list of standard URP Shaders for which Omni creates logarithmic versions, and the three levels of conversion guarantee.

## Original shaders and their logarithmic versions

Omni copies the original shader and adds the logarithmic processing to the copy. The original file is not changed. The copy is placed under `Assets/Radial`, at the same relative path as the original.

| Original location | Location of the logarithmic version | Example |
| --- | --- | --- |
| Shaders and Shader Graphs in `Assets/` | `Assets/Radial/User/` | `Assets/Art/Rock.shader` → `Assets/Radial/User/Art/Rock.shader` |
| Shaders and Shader Graphs in `Packages/` | `Assets/Radial/Packages/` | `Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader` → `Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader` |
| HLSL that has to be rewritten | `Assets/Radial/Hlsl/` | `Assets/Art/Rock.hlsl` → `Assets/Radial/Hlsl/Assets/Art/Rock.hlsl` |

- **How to tell them apart**: The logarithmic version of a hand-written shader you can select in a Material has a name that starts with `Omni/Radial/`. Example: `Omni/Radial/Art/Rock`.
- **Match**: The GUID of the logarithmic version is computed from the GUID of the original shader. No list of matches is saved. Material references stay intact when you move the original, or delete and recreate the logarithmic version.
- **One to one**: Each original shader has one logarithmic version. Materials that use the same shader use the same logarithmic version.
- **To change it**: Edit the original shader, then press "Update logarithmic Shader" in the [Shaders tab](omni-manager-shaders.md) or switch again. For a Shader Graph, delete the logarithmic file and then switch again. Do not edit the logarithmic version by hand. Edits to the logarithmic version of your own shader are overwritten at the next update. If you edit a bundled version, it no longer matches and cannot be used.
- **When it cannot be converted**: No logarithmic version is used, and the Material gets the diagnostic display. Fix the shader, or [register a substitute](shader-conversion.md#settings).

To see how Material references change, use the [figure in Managing materials](materials.md#how-it-works).

**Trace one Lit shader.** [Open the conversion comparison](../../Shared/Interactive/shader-conversion/index.html), choose Lit, and switch between ForwardLit and ShadowCaster. As you read the table, identify whether a pass supplies the raster position, lighting inputs, or the position used to draw a shadow.

## Purpose

It lets you find out in advance whether the Shader of your Material can be used in Logarithmic Rendering, and what happens when it cannot.

## When to use it

- When you check whether a URP Shader you use supports logarithmic rendering.
- When the Omni Manager shows "Validated only" or "Cannot convert" and you want to know what it means.
- When you want to see how each Shader looks in the verification Scenes.

## Steps

The `Verification/Examples` scenes listed here belong to the development project. For a scene you can open in the distributed package, use the [Quick Start sample](../01_QuickStart/sample-scene.md).

1. Find the Shader you use in the support list (the table below).
2. The verification Scenes exist only in the Omni development project. To see one, open `Shader_NN_Name.unity` in `Assets/Developer/Verification/Core/Examples`. Each Scene has three columns: the original URP on the left, Radial identity in the center, and Radial logarithmic on the right ([Verify rendering with the Verification Hub](verification-hub.md)).
3. Check the state in the "Shaders" tab of the Omni Manager ([Shaders tab](omni-manager-shaders.md)).

## Settings

### Standard URP Shaders

Omni provides logarithmic versions of 17 hand-written standard URP Shaders (including the four TerrainLit ones). There are also nine Shader Graphs bundled with URP (the Autodesk Interactive, Arnold, 3ds Max and SpeedTree variants), and the Decal Shader Graph.

| Verification Scene | URP Shader | Kind |
| --- | --- | --- |
| `Shader_01_BakedLit` | `BakedLit.shader` | Hand-written |
| `Shader_02_ComplexLit` | `ComplexLit.shader` | Hand-written |
| `Shader_03_Lit` | `Lit.shader` | Hand-written |
| `Shader_04_SpeedTree7` | `Nature/SpeedTree7.shader` | Hand-written |
| `Shader_05_SpeedTree7Billboard` | `Nature/SpeedTree7Billboard.shader` | Hand-written |
| `Shader_06_SpeedTree8` | `Nature/SpeedTree8.shader` | Hand-written |
| `Shader_07_ParticlesLit` | `Particles/ParticlesLit.shader` | Hand-written |
| `Shader_08_ParticlesSimpleLit` | `Particles/ParticlesSimpleLit.shader` | Hand-written |
| `Shader_09_ParticlesUnlit` | `Particles/ParticlesUnlit.shader` | Hand-written |
| `Shader_10_SimpleLit` | `SimpleLit.shader` | Hand-written |
| `Shader_11_SpatialMappingOcclusion` | `SpatialMappingOcclusion.shader` | Hand-written |
| `Shader_12_SpatialMappingWireframe` | `SpatialMappingWireframe.shader` | Hand-written |
| `Shader_13_TerrainLit` | `Terrain/TerrainLit.shader` | Hand-written (one of the four TerrainLit Shaders) |
| `Shader_14_TerrainLitAdd` | `Terrain/TerrainLitAdd.shader` | Hand-written (same as above) |
| `Shader_15_TerrainLitBase` | `Terrain/TerrainLitBase.shader` | Hand-written (same as above) |
| `Shader_16_TerrainLitBasemapGen` | `Terrain/TerrainLitBasemapGen.shader` | Hand-written (same as above) |
| `Shader_17_Unlit` | `Unlit.shader` | Hand-written |
| `ShaderGraph_AutodeskInteractive` | `AutodeskInteractive.shadergraph` | Shader Graph |
| `ShaderGraph_AutodeskInteractiveMasked` | `AutodeskInteractiveMasked.shadergraph` | Shader Graph |
| `ShaderGraph_AutodeskInteractiveTransparent` | `AutodeskInteractiveTransparent.shadergraph` | Shader Graph |
| `ShaderGraph_SpeedTree8_PBRLit` | `Nature/SpeedTree8_PBRLit.shadergraph` | Shader Graph |
| `ShaderGraph_SpeedTree9_URP` | `Nature/SpeedTree9_URP.shadergraph` | Shader Graph |
| `ShaderGraph_ArnoldStandardSurface` | `Runtime/Materials/ArnoldStandardSurface/ArnoldStandardSurface.shadergraph` | Shader Graph |
| `ShaderGraph_ArnoldStandardSurfaceTransparent` | `Runtime/Materials/ArnoldStandardSurface/ArnoldStandardSurfaceTransparent.shadergraph` | Shader Graph |
| `ShaderGraph_PhysicalMaterial3DsMax` | `Runtime/Materials/PhysicalMaterial3DsMax/PhysicalMaterial3DsMax.shadergraph` | Shader Graph |
| `ShaderGraph_PhysicalMaterial3DsMaxTransparent` | `Runtime/Materials/PhysicalMaterial3DsMax/PhysicalMaterial3DsMaxTransparent.shadergraph` | Shader Graph |
| `Decal_*` (such as Decal_ProjectedChecker) | `Decal.shadergraph` (the URP default Decal. Used by the URP default `Decal.mat`) | Shader Graph (Decal) |

- The name of the logarithmic Shader made from the Decal Graph is `Omni/Radial/com.unity.render-pipelines.universal/Shaders/Decal` (a different name from the URP original `Shader Graphs/Decal`).
- Similar names alone do not make a match.
- A standard URP Shader that is not in the conversion list is not replaced with a similar Shader. Materials that use it get the diagnostic display.

### What each shader is for, and how it was made logarithmic

The hard part of making a shader logarithmic is that **the position on screen and the position used for lighting become different**. The position on screen is the position after the distance is compressed (after mapping). Lighting must be computed at the true position before compression (the physical position), or light directions and shadows go wrong. For every shader, Omni rewrites it to keep these two apart.

The next diagram compares lighting computed at the physical position (the same rule as Omni) with lighting computed at the position after mapping. The shape is the same; only the brightness changes.

<iframe class="omni-interactive" src="../../Shared/Interactive/lighting-space/index.html" title="The space where lighting is computed" loading="lazy" height="900"></iframe>

If the diagram does not appear, [open the interactive diagram on its own](../../Shared/Interactive/lighting-space/index.html).

Three measures are common to every shader:

- **Rewrite only when the original text matches exactly.** For each URP version, the original text at each rewrite location is fixed. If it does not match, Omni does not make a partly rewritten shader; it fails. This avoids making a plausible but wrong shader.
- **Every pass that writes depth writes the same depth.** URP may draw depth first and then, in the color pass, paint only the pixels whose depth is equal (Depth Priming). If the depth differs even slightly between passes, color is not painted and the object disappears.
- **Patterns (UVs) are interpolated to point at the true point on the surface.** Interpolating at the compressed position makes patterns slide across the surface.

The role and measures per family are as follows.

| Family | Shader | Role | What was done especially for logarithmic rendering |
| --- | --- | --- | --- |
| Basic | `Lit` | The standard physically based look | Separates the screen position from the lighting position. Has an intersection-method SubShader first, for long triangles |
| Basic | `ComplexLit` | Lit plus a clear coat layer and more | Separates the screen position from the lighting position |
| Basic | `SimpleLit` | A light-weight look (not physically based) | Same as Lit. Has an intersection-method SubShader |
| Basic | `BakedLit` | Lit only by baked light (Lightmaps, Light Probes) | Separates the screen position from the lighting position. Has an intersection-method SubShader |
| Basic | `Unlit` | No lighting | Rewrites only the screen position and depth. Has an intersection-method SubShader |
| Particles | `ParticlesLit`, `ParticlesSimpleLit`, `ParticlesUnlit` | Particle System particles | URP 17.7 particles make the vertex position before the function Omni replaces. As it was, only the depth and selection passes were not compressed, color was not painted, and particles almost disappeared. Omni aligns them to use the replaced function |
| Trees | `SpeedTree7`, `SpeedTree7Billboard`, `SpeedTree8` | SpeedTree trees and far billboard trees | Splits the tree-specific passed values into the screen position and the lighting position. They do not support the SRP Batcher, so they are not put on Scene BRG |
| Terrain | `TerrainLit` | Terrain surface (up to 4 layers) | The surface is drawn with Omni patches. Patches are drawn outside the Terrain, so the layer textures and splat values are copied from the TerrainData by Omni itself |
| Terrain | `TerrainLitAdd` | Additional layers from the 5th | Aligned to the same depth rule. Omni patches support up to 4 layers; a Terrain with 5 or more layers is drawn as a Unity Terrain |
| Terrain | `TerrainLitBase` | Draws the distance with one texture (basemap) | Aligned to the same depth rule |
| Terrain | `TerrainLitBasemapGen` | Makes the basemap | A copy is made as part of the Terrain shader set, but no logarithmic processing is added (it is not a shader that draws to the screen) |
| AR | `SpatialMappingOcclusion` | Hides what is behind with the shape of real objects (writes depth only) | Connects the per-pixel computed depth to the pass that writes depth |
| AR | `SpatialMappingWireframe` | Shows the shape of real objects as lines | Same as above |

The Terrain `DepthNormals` pass is fixed especially so that it writes the same depth as the color pass. With Depth Priming this pass draws depth first, and any difference makes the surface color drop out.

The nine Shader Graphs and Decal connect the same rules into the shader made from the Graph ([Shader Graph](shader-graph.md), [Decals](decals.md)).

### The three levels of conversion guarantee

The guarantee means that the conversion is reproducible. If the input of the conversion is the same as what was verified, the output is the same as what was verified. It is not a guarantee that the appearance is correct.

| Level | Meaning | How it is shown on screen | Rendering and builds |
| --- | --- | --- | --- |
| Guaranteed | The same conversion as for the pair of Unity and packages that Omni verified | Nothing is shown | Can be used |
| Validated only | All the conversion checks passed. However, the Unity or package version, or the file contents, differ from what was verified, so reproducibility of the conversion cannot be confirmed (this does not mean an error in appearance was found) | The warning at the top of the Omni Manager, `[OmniConversion]` in the Console, and the build log show the versions and the files that differ | Can be used as it is |
| Cannot convert | It could not be converted to logarithmic | That Material gets the diagnostic display. The old logarithmic version is not used | A build that uses logarithmic rendering stops |

- The environment in which the guarantee table was made is only the pair of Unity 6000.7.1f1 and the built-in `com.unity.render-pipelines.universal-config` (the default of the Unity 6.7 URP template).
- The judgment is decided by the file contents, not by the Unity version string. A file whose contents are the same as in 6000.7.1f1 is "Guaranteed", and if there is a different file it is "Validated only". "Validated only" does not stop rendering or builds. However, on Unity or URP versions that do not match a bundled converter, the switch and the build do not start in the first place ([Omni Manager overview](omni-manager.md)).
- If you embed an old template `universal-config` in the project, the ShaderLab Shaders become "Validated only".
- The guarantee table has a "Guaranteed" record, for the pair of Unity 6000.7.1f1 and URP 17.7.0, for the 17 hand-written Shaders above, the nine Shader Graphs bundled with URP, and one item for VFX templates.
- The Decal and TMP_SDF-URP Shader Graphs, and the SSAO, screen-space shadow (`ScreenSpaceShadows`) and terrain detail (`TerrainDetailLit`) Shaders, stop at "Validated only" in the current guarantee table.
- When "The conversion guarantee table cannot be read" appears, reinstall Omni. Until then, nothing is treated as guaranteed.

The guarantee display is attached only to the standard URP Shaders, the Graphs bundled with URP, the original TextMesh Pro Graphs, and VFX. Your own Shaders and Shader Graphs have no conversion guarantee verdict. Check the state of your own with the state icon in the Shaders tab.

### Not converted

| Target | Handling |
| --- | --- |
| URP standard 2D Shaders (Lit and Unlit for Sprite and Mesh2D, Sprite Mask), and the internal Light and Shadow Shaders of Renderer2D | Not converted, and not given the diagnostic display either. They stay standard. In the Omni Manager they are "Conversion not required / Excluded" |
| Hand-written full-screen (Fullscreen, Blit) Shaders that do not depend on the position of objects, and Skybox | Not included as targets of conversion |
| TextMesh Pro Overlay, Bitmap, Surface and Sprite Shaders (default text [switches automatically](shader-graph.md#textmesh-pro-text)) | Not converted; refused. The Mobile versions stay standard. Use the TMP_SDF-URP Lit or Unlit Shader Graph, or register a substitute Shader in `OmniRadialShaderSubstitutes` |
| Deferred-only Shaders, HDRP, and Built-in Render Pipeline Shaders | Not targets (the only exception is some of Unity's built-in Particle Materials; see [Migrate an existing project](../03_AdvancedGuide/migrate-existing-project.md)) |
| Built-in-style Shaders that are CGPROGRAM only | Conversion is refused. Move them to Shader Graph, or register a substitute Shader |

Omni also converts Fullscreen Shader Graphs that use depth to calculate distance, such as fog. With H2 active, Scene Depth reads the perspective copy for screen effects and recovers physical eye depth. Skipping conversion can make distant fog look too thin.

## What happens when you change a setting

- When you change the Unity or URP version, the switch to logarithmic rendering and builds that use it do not start if there is no matching converter. Even with a matching converter, items whose contents differ change to "Validated only". In that case, conversion and rendering can still be used as they are.
- When Unity or URP becomes newer than the range Omni has verified (17.7.x for URP, Shader Graph and VFX Graph, and the Unity 6000.7 series for Unity), conversion may stop. This is because Omni rewrites the source of URP Shaders as strings. Unity 7.0 is not supported.

## Relationship to other features

- The process that creates the logarithmic versions is [Shader conversion](shader-conversion.md).
- How Materials are swapped is in [Managing materials](materials.md).
- How to use Shader Graph is in [Shader Graph](shader-graph.md).
- VFX that use URP standard Shaders are in [VFX Graph](vfx-graph.md).

## Notes

- SpeedTree Shaders (SpeedTree7, SpeedTree7Billboard, SpeedTree8) do not support the SRP Batcher. The Renderers that use them are not put into Scene BRG, and are drawn through the ordinary Radial MeshRenderer path.
- "Guaranteed" does not mean that the rendered appearance is correct. Check it by eye in the verification Scenes.
- Omni has checked Shader support in Windows with Direct3D 12. For other environments, see [Platform compatibility](platforms.md).

## Related

- [Shader conversion](shader-conversion.md)
- [Shaders tab](omni-manager-shaders.md)
- [Managing materials](materials.md)
- [Platform compatibility](platforms.md)
- [Verify rendering with the Verification Hub](verification-hub.md)
