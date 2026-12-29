---
id: developer.custom-shaders
status: draft
description: The rules for making your own shaders (hand-written ShaderLab / HLSL) work with Omni's logarithmic rendering, how to choose a method, what to do when a shader cannot be converted, and how to confirm that it works.
translationOf: 5641ca8897a9fe6c
---
# Make your own shaders work

This is a guide to drawing your own shaders correctly with logarithmic rendering (Radial). The conclusions come first.

- For a new shader, make **Shader Graph your first choice** ([Working with Shader Graph](shader-graph.md)).
- For a hand-written shader, write it so that it **calls as they are** the URP functions that build clip coordinates (`TransformObjectToHClip`, `GetVertexPositionInputs`). Omni's converter inserts the mapping into those calls.
- **Passing the conversion and drawing correctly in logarithmic rendering are different things.** Even with no diagnostics in the Console, that is no evidence that the shader is warped. Open the generated shader and check it (see "Confirm that it works" later).

## Prerequisites

- The target is URP **Forward and Forward+**. Deferred, 2D, Built-in Render Pipeline, and HDRP shaders are out of scope.
- "Conversion" means that, when you switch to logarithmic rendering, Omni generates a Radial-ready **copy** without rewriting the original shader. The original file does not change. If you return to standard rendering, the original shader is used again.
  - Copies of shaders and Shader Graphs are created under `Assets/Radial/User/`, and copies of URP Pass files under `Assets/Radial/Hlsl/`.
- Your own shaders do not get a "conversion guarantee" verdict like the standard URP shaders. Instead, the Shaders tab of the Omni Manager makes a machine judgement and shows it with a status icon ([Ask an AI to convert a shader](ai-shader-conversion.md)). Passing the machine judgement is also not proof that it looks correct.
- A convention about coordinates: values in unmapped (logical) space can be huge. When you handle positions, view vectors, and distances in a shader, be aware whether the value is unmapped or mapped (render space). The `positionWS` that `GetVertexPositionInputs` returns is, in Radial, the **mapped position relative to the camera**, not a physical world position.

## Which method to choose

| Kind of shader you wrote | Method to choose | Reason and notes |
| --- | --- | --- |
| URP HLSL (Unlit, effects) that builds vertices with `TransformObjectToHClip` or `GetVertexPositionInputs` | Leave it to automatic conversion, and only check | The vertex mapping and the Pass for Scene View selection are added. Per-pixel depth is also added to Passes written in the usual form (not to Passes that move vertices, use a geometry shader, or write `SV_Depth` themselves) |
| URP HLSL that builds vertices with its own matrix (such as `mul(UNITY_MATRIX_VP, …)`) | Fix how it is written | Clip coordinates built with your own matrix are not mapped. Often no warning appears |
| A custom Lit that computes lighting itself (in the `.shader` or in your own `.hlsl`) | Change it to include URP's Pass files, move it to Shader Graph's Lit, or write it as Unlit | Calling lighting that uses a position, such as `UniversalFragmentPBR`, point lights or shadows, is rejected. A Pass that uses only `GetMainLight()` without shadows can be converted |
| Built-in style with only CGPROGRAM, Surface Shader, or `UnityCG.cginc` | Move to Shader Graph. If that is too heavy, write a URP HLSL shader under another name and register it as a substitute shader | Rejected. The original shader does not change |
| Fixed-function that writes color (`SetTexture`, `Lighting`, `Fog`, `GrabPass`) | Create a separate URP HLSL shader with the same Properties and register it as a substitute shader | Rejected |
| Fixed-function that does not write color (Stencil only, and so on) | Leave it to automatic conversion, and only check | The converter adds a vertex program and a depth program. The conditions are in a later section |
| Per-pixel depth is needed (ray marching, volumes) | Consider Shader Graph's Fullscreen (Depth Write) | Hand-written conversion does not add the depth that your Pass computes |
| Calling `SampleSceneDepth` in a hand-written shader | For physical eye depth, use Scene Depth (Eye) in a converted Shader Graph | With H2 active, the standard sampling copy contains mapped perspective depth. A hand-written read omits the Graph’s conversion to physical depth |
| Hand-written full-screen (post-processing, Blit) | Move the kind that uses URP's post-processing header to Shader Graph's Fullscreen | A Pass that reaches the post-processing header is not converted and passes through |
| 2D, Deferred-only, HDRP-only | Cannot be supported | Out of scope |
| TextMesh Pro ShaderLab (`TextMeshPro/…`; default 3D text [switches automatically](../02_UserGuide/shader-graph.md#textmesh-pro-text)) | Use the Lit / Unlit Shader Graph of TMP_SDF-URP, or register a substitute shader | Rejected with guidance |

## How to write a hand-written shader

Omni's conversion inserts the logarithmic mapping into the calls to the functions with which URP builds vertex positions. If you build vertices through those functions, the shader can be converted automatically.

## Can you spot a missed vertex hook?

Move the Unlit vertex beyond the far plane and toggle Standard and Omni. Try Plain mapping to see the vertex that missed the hook. Once you see why a nearby object can hide the mistake, inspect the pass list and compare its calls and includes with your own pass. Select Lit to find out why lighting needs a different position.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Unlit" title="Can you spot a missed vertex hook?" loading="lazy" height="830"></iframe>

[Open the vertex experiment on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Unlit)

### Always follow these

1. Do not start the shader name with `Hidden/`. It is treated as an internal tool and is excluded from conversion (it also cannot be used as a substitute shader). Also avoid names that start with `Omni/Radial/`, and names that are the same as the shaders bundled with Omni.
2. Write drawing code in `HLSLPROGRAM` (and the shared part in `HLSLINCLUDE`). In the URP SubShader, do not use `CGPROGRAM`, `CGINCLUDE`, Surface Shader, `UnityCG.cginc`, or `UnityObjectToClipPos`.
3. We recommend that you put in a URP SubShader and add `"RenderPipeline"="UniversalPipeline"`. It is fine to line up a fallback SubShader for Built-in after it.
4. Include `Core.hlsl` in the form `#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"`, **with quotation marks, outside any `#if`**, and before the call to the vertex function. The `<…>` form, and an include that is only inside an `#if`, are not recognized.
5. Build the vertex clip coordinates with `TransformObjectToHClip(positionOS)` or `GetVertexPositionInputs(positionOS).positionCS`. These ways of writing are **not mapped**: `mul(UNITY_MATRIX_VP, …)`, `mul(UNITY_MATRIX_MVP, …)`, `UnityObjectToClipPos`, `TransformWorldToHClip(TransformObjectToWorld(…))`.
   - In particular, the `TransformWorldToHClip` form stays unmapped **with no warning**.
   - However, the `ShadowCaster` and `Meta` Passes are outside the scope of mapping. They keep the original clip transform as it is.
6. Do not `#define` or `#undef` `GetVertexPositionInputs`, `TransformObjectToHClip`, or `TransformWorldToHClip`. If you do, injection into that Pass stops and an error appears in the Console.
7. Put every Property other than Textures and Samplers (including `_ST` and `_TexelSize`) in `CBUFFER_START(UnityPerMaterial)`, and use the same declaration in every Pass. If you put them outside, the shader may not be drawn in Scene BRG.

### Guidelines for writing

- We recommend that you write `#pragma target 4.5` in each Pass. Omni raises a setting below 4.5 to 4.5 only in Passes that include the URP Pass files it duplicates by logical path. It does not touch other Passes.
- Write `#pragma vertex name` on a line by itself. Make the vertex function the one-argument form `return type name(type argument)`.
- For your own `#include`, writing a logical path such as `Assets/…` or `Packages/…` is the reliable way.
- Do not confine the Core.hlsl include and the call to the vertex function inside a single external `.hlsl`. The insertion position disappears, and that Pass is not mapped.
- For a Pass that needs lighting, include URP's `LitForwardPass.hlsl` and similar files directly inside the `.shader`. Going through your own `.hlsl` is not replaced. If you do not need lighting, write it as Unlit.
- Have a person check calculations that depend on `positionWS` (noise, distance, fog, shadows, random numbers). The `positionWS` in Radial is a mapped value.
- Do not borrow another shader with `UsePass` or `Dependency`. A borrowed Pass can be drawn without being mapped. Copy the Pass you borrow into your own shader.
- Do not mix Passes that have a program with fixed-function Passes that have none in the same shader. The fixed-function side is not mapped, with no warning.
- Do not add too many `#pragma multi_compile` / `shader_feature` sets (a Player Build stops at 65,536 variants per Pass and stage, and 500,000 in total).
- If one large surface is distorted greatly, coverage and depth can break. Build it with the surface split up.

### Conditions under which fixed-function that does not write color is converted automatically

The converter adds a vertex program and a depth program and converts only when **all** of the following are met. If they are not met, it is rejected with a reason.

- Every Pass writes no color (a constant `ColorMask 0`).
- The only commands are drawing state (`Cull`, `ZWrite`, `ZTest`, `ZClip`, `Offset 0, 0`, `Blend`, `BlendOp`, `ColorMask`, `AlphaToMask Off`, `Conservative`, `Stencil`) and `Name` / `Tags` / `LOD`.
- `LightMode` is unspecified, or is `SRPDefaultUnlit` / `UniversalForward` / `UniversalForwardOnly`.

The actual drawing at stencil positions has not yet been checked on a real device.

## What to do when it cannot be converted

Try these in order.

1. Move to Shader Graph (the first choice for a new shader).
2. Fix it to follow the rules above.
3. Register a **substitute shader** (next section).
4. Have an AI rewrite it (a last resort). See [Ask an AI to convert a shader](ai-shader-conversion.md).
5. Accept that it cannot be supported (2D, Deferred-only, HDRP-only, Built-in-specific features).

The rejection messages and their meanings are collected in the [Shader Injection API](../APIReference/ShaderInjection/index.md).

### Register a substitute shader

1. Create a URP HLSL shader under another name that declares every Property of the original shader with the same name and the same type (Float and Range count as the same kind). Do not start the name with `Hidden/`.
2. Create an asset with `Create > Omni > Radial Shader Substitutes`, and register the original (source) and the substitute.
3. Switch to logarithmic rendering. Omni generates the Radial version from the substitute shader.

The detailed specification is in [Using the shader conversion and injection system](shader-injection.md).

This registration works only for your own shaders in `Assets/` or `Packages/`. It does not work for materials that use shaders built into Unity (such as `Legacy Shaders/…`). In that case, write a shader in URP HLSL with the same Properties and **replace the material's shader with it**.

## Confirm that it works

A conversion-guarantee verdict is not given to your own shaders, so you confirm it yourself. **A single check is weak. You can say "it works" when several checks agree.**

### Static checks

1. **Look at the Console.** Right after generation, there must be 0 Warnings / Errors for your shader in the `[OmniShaderGen]` and `[RadialConverter]` lines. After you change a `.shader`, press "Update logarithmic Shader" in the Shaders tab or switch again. After you change a `.shadergraph`, delete the matching file under `Assets/Radial/User/` and then switch again (in both cases, editing alone does not regenerate it).
2. **Open the generated file.** Open the `.shader` under `Assets/Radial/User/` at the path relative to the original Assets, and check the following.
   - Each Pass that calls the vertex function (except `ShadowCaster` and `Meta`) has one `#define OMNI_RADIAL_EXPECT_ACTIVE 1` and one include of `RadialVertexInject.hlsl`.
   - Properties has `_RadialGlobal_UseRadialTransform` (if it is missing, no Pass at all was injected).
   - No Pass that builds vertices with `UsePass`, your own clip transform, or `TransformWorldToHClip` remains.
3. **Look at the Omni Manager.** In the Materials tab, the state of your Material is "Logarithmic", and there is no notice of a failed switch.

### Drawing checks

4. Place the object **outside the real-coordinate sphere** (by default ±10,000 m on each axis, centered on the origin), and compare its position, apparent size, depth order, and brightness with a reference sphere of the same color in the standard URP Lit. If only your shader disappears, is cut off, or differs in color or brightness, it is not supported.
5. **A match at close range is not a pass.** The mapping shrinks only the distance without changing the direction, so even a shader that is not warped can look the same at close range.
6. In both of the images you compare, the target must really be drawn. A match of only the background is not evidence.
7. Make it intersect a standard Lit mesh, and confirm there are no holes or flicker in the depth.
8. In the Scene View, you can really click and select it, and the hover outline matches its position.
9. Shadows do not slide when the camera moves.
10. Repeat with Forward and Forward+, and in the Scene View / Game View / Player.
11. The Player Build does not stop, and in the real Player the same object is also drawn correctly.

## What the product does not judge

- Your own shaders get no "guaranteed" or "validated only" verdict.
- Hand-written lighting that does not use URP functions is not detected, such as lighting computed from a light position in your own Property. For URP lighting functions, Omni also checks the included files.
- There is no entry point that scores the images of your own shaders automatically. It is manual work comparing by eye, and numerical tolerances are not defined either.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| What the conversion adds, the rules, static and drawing checks | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | "How to write a hand-written shader", "How to decide it works with logarithmic rendering" |
| The conversion path, fixed-function conversion, substitute shaders | `DevelopmentDocs/RadialGenerator.md` | "Conversion path", "Fixed-function" |
| Checking substitute shaders | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute`, `Select`, `TryMatchProperties` |
| Replacing the vertex functions | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | The `#define` of `GetVertexPositionInputs` and `TransformObjectToHClip` |

The rules in this page are written from a reading of the old document and the converter's code. Each one has not been run again in Unity to confirm it.

## Related

- [Working with Shader Graph](shader-graph.md)
- [Using the HLSL functions](hlsl-functions.md)
- [Using the shader conversion and injection system](shader-injection.md)
- [Ask an AI to convert a shader](ai-shader-conversion.md)
- [Shader Injection API](../APIReference/ShaderInjection/index.md)
- [Shader conversion (user guide)](../02_UserGuide/shader-conversion.md)
- [Depth storage and the sampling copy](../05_TechnicalReference/depth.md)
