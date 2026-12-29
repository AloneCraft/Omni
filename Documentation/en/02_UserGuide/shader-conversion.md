---
id: guide.shader-conversion
status: draft
description: "What shader conversion does from the user's point of view: when it runs, what it adds, where the output goes, and how failure looks. For the rules on how to write shaders, it points to the Developer Guide."
translationOf: f1f9068b0d3f9378
---
# Shader conversion

Conversion is the process that makes a copy of the original Shader that can be used in Logarithmic Rendering, without rewriting the original. Omni does it automatically at the time of a switch.

## Purpose

A standard Shader draws by placing vertices at their standard positions. To draw in Logarithmic Rendering, those positions have to be moved by the logarithmic mapping. Conversion makes a copy of the original Shader with that processing added.

## When to use it

- When you want to know what a switch creates.
- When you want to check whether your own Shader was converted.
- When you want a clue after "Cannot convert" or the diagnostic display appears.

## Steps

Normally you do nothing. When you switch to Logarithmic Rendering in the Omni Manager, only the Shaders that are needed are created automatically. No manual advance generation is needed.

1. In "Switch to" of the Omni Manager, choose "Logarithmic Rendering" and press "Apply".
2. Read the contents in the confirmation window and press "Apply Logarithmic Rendering".
3. Check the state of the created Shaders in the [Shaders tab](omni-manager-shaders.md).

### When it runs

| Situation | Conversion |
| --- | --- |
| Switching from Standard to Logarithmic | Runs. Only the Shaders that are needed |
| Before a Player build that uses logarithmic rendering | Runs. Missing logarithmic versions are created. Bundled versions are used as they are. If you changed your own Shader, update it first with "Update logarithmic Shader" |
| Asset import, Editor startup, Play, builds that do not use logarithmic rendering | Does not run |

A build that uses logarithmic rendering is one where any of the following holds: the Omni Manager has Logarithmic recorded, any of the Scenes being built has an enabled RadialCamera or RadialCameraToggle, or it references an Asset that Omni created in `Assets/Radial`.

When you call `BuildPipeline.BuildPlayer` from your own script, call `Omni.Editor.Build.OmniRadialBuildPreparation.Prepare` before it (the argument is the paths of the Scenes to build; if omitted, the Scenes enabled in Build Settings). In the build log, `[Omni][Build Preparation]` shows the verdict of the conversion guarantee, one line per family.

### Where it goes

| What is created | Location |
| --- | --- |
| Logarithmic versions of standard URP Shaders | `Assets/Radial` |
| Logarithmic versions of your own Shaders and Shader Graphs | `Assets/Radial/User` |
| Custom HLSL that needs conversion | `Assets/Radial/Hlsl` (keeps the original logical path) |

- The original Shader and HLSL files are not rewritten. Package includes that you have not changed are not duplicated; they reference the original `Packages/...`.
- When you go back to Standard, it returns to the original Shader.
- The GUIDs of generated Shaders and HLSL are computed from the GUID of the original Asset. They stay the same even if you delete `Assets/Radial` and regenerate, or move the original file, so references do not break. The same applies to the copies of Materials that Omni creates. However, if you edited a copy of a built-in Material or a Package Material yourself, those edits are lost when you delete `Assets/Radial` ([Managing materials](materials.md)).
- If a Shader used by a Material that was saved in the logarithmic state is missing from `Assets/Radial`, Omni creates it again when you switch to logarithmic and before a build.
- The generated text does not contain dates or absolute paths of the machine it was developed on.
- Do not edit generated assets by hand. Edits to the logarithmic version of your own Shader are overwritten at the next update. If you edit a bundled version, it no longer matches, and Omni stops before switching or building.

## Settings

Conversion itself has no settings. The settings that change what is converted are the following two.

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| `OmniRadialShaderSubstitutes` | An Asset that registers the Shader to use instead of a Shader that cannot be converted, as a pair with the original. Create it with Create > Omni > Radial Shader Substitutes in the Project window | None | Pairs of original (source) and substitute |
| "Mark as Handled" for Shader Graph | Stops the view-direction warning by your declaration | None | [Shaders tab](omni-manager-shaders.md) |

## What happens when you change a setting

### What conversion adds

![Before and after conversion. On the left is the original Shader, with three Passes (P1, P2, P3). On the right is the generated copy, where W, D and L are added to each Pass, and S and G are added.](../../Shared/Diagrams/shader-conversion-before-after.svg)

P3 in the figure is an example of a Pass to which nothing is added (such as ShadowCaster). The symbols in the figure are as follows. What is added changes with the shape of the Shader and with what conversion could actually inject.

| Symbol | What is added | Contents |
| --- | --- | --- |
| W | Vertex mapping | Inserts the logarithmic mapping into the calls of the functions that produce the vertex position (`TransformObjectToHClip`, `GetVertexPositionInputs`). The functions that return the normal and the view direction are also replaced with logarithmic ones |
| D | Per-pixel depth | Writes the depth after the mapping for each pixel (`SV_Depth`). It goes into the color, DepthOnly and DepthNormals Passes |
| L | Physical lighting | Calculates lighting at the true position, not after the mapping. It goes into the Passes of Lit, SimpleLit, BakedLit, Particles Lit and SimpleLit, SpeedTree 7 and 8, and TerrainLit |
| S | Pass for Scene selection | Passes for selecting by clicking in the Scene View (Picking and SceneSelection) |
| G | Properties | Properties for logarithmic drawing that start with `_RadialGlobal_` |

Other handling:

- The ShadowCaster and Meta Passes get neither the mapping nor depth.
- The `UniversalGBuffer` Pass (for Deferred) is renamed to `OmniRadialUnsupportedGBuffer`. Deferred is not supported.
- A fixed-function Shader that does not write color (such as a stencil-only one) is converted by adding the mapping and depth programs to each Pass. A fixed-function Shader that writes color cannot be converted.
- For Lit and Unlit Shader Graphs, the vertex position and the replacement of the View Direction node with the logical view direction are added. A use that cannot be replaced becomes a warning ([Shader Graph](shader-graph.md)).
- Your own depth calculations (such as ray marching) and corrections to the depth buffer values the Shader reads are not added to hand-written Shaders.

### How failure looks

| What you see | Meaning |
| --- | --- |
| Drawn as yellow-and-black stripes with a red X (diagnostic display) | The Shader of that Material could not be converted. The original Material is preserved, and you can go back with "Standard Rendering" |
| In the Omni Manager notifications, "Switched to logarithmic rendering. Materials that cannot be converted are shown with the diagnostic Shader" | The switch finished, but there are Materials with the diagnostic display |
| `[OmniShaderGen]` lines in the Console | A clue to the places that were missed |
| `[OmniConversion]` lines in the Console | The verdict of the conversion guarantee |
| A build that uses logarithmic rendering stops | Something that cannot be converted remains. A Material with the diagnostic display is in a Scene being built |

The main reasons for refusal and how to fix them:

| Reason | How to fix it |
| --- | --- |
| A Built-in Render Pipeline Shader (CGPROGRAM, Surface Shader) | Move it to Shader Graph, or register a substitute Shader |
| A Shader for a pipeline other than URP | Make it a URP Shader |
| A fixed-function Shader that writes color | Make a URP Shader with the same properties and render state, and register it as the substitute |
| Your own inline Lit | Rewrite it to include the URP Pass files, or move to a Shader Graph Lit |
| The name starts with `Hidden/` | Change the name. It is treated as an internal tool and is not converted |
| Omni's generated assets, bundled Shaders | Not converted |

### When conversion passed but nothing is warped

Even when conversion succeeds, the mapping may not enter some Passes. In cases like the following, a Pass without the mapping remains with no error and no warning. Nothing appearing in the Console is not evidence that the mapping went in. Open the generated Shader and check.

- A Pass that builds vertices with its own matrix (such as `mul(UNITY_MATRIX_VP, ...)`).
- A Pass that does not reach the URP Pass files.
- The `ShadowCaster` and `Meta` Passes (they are not subject to the mapping).
- A full-screen Pass that reaches the URP post-processing header.

A Shader into which the mapping could not be injected in any Pass (for example, a water Shader that reads the scene depth) gets the diagnostic display.

## Relationship to other features

- How Materials are swapped is in [Managing materials](materials.md).
- Which Shaders are supported is in [Managing shaders](shaders.md).
- The rules for making your own Shaders support logarithmic rendering are in the Developer Guide: [Make your own shaders work](../04_DeveloperGuide/custom-shaders.md). How to have an AI rewrite them is in [Ask an AI to convert a shader](../04_DeveloperGuide/ai-shader-conversion.md).
- How conversion works is in the Technical Reference, [Shader analysis, conversion and injection](../05_TechnicalReference/shader-conversion.md).

## Notes

- The targets are Forward and Forward+ in Unity 6.7 (6000.7) and URP 17.7. Deferred, 2D, Built-in and HDRP Shaders are not targets. Converted Passes need Shader Model 4.5.
- "The conversion passed" and "it renders correctly in logarithmic" are separate things. Check rendering on the actual screen at far distances.
- The conversion of hand-written Shaders works by inserting the mapping into the calls of the functions with which URP produces the vertex position. A Shader that builds vertices without going through those functions gets no mapping.
- If Unity or URP is newer than the range Omni verified, the rewrite positions may not match and conversion may stop ([Managing shaders](shaders.md)).

## Related

- [Managing shaders](shaders.md)
- [Shaders tab](omni-manager-shaders.md)
- [Shader Graph](shader-graph.md)
- [Make your own shaders work](../04_DeveloperGuide/custom-shaders.md)
- [Ask an AI to convert a shader](../04_DeveloperGuide/ai-shader-conversion.md)
