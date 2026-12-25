---
id: api.shader-injection
status: draft
description: The directives that Omni's converter reads (statements that reject a conversion, per-pass diagnostics, defines that turn off a hook, and so on), and the specifications of the assets you register.
translationOf: 97caef1e511e461c
---
# Shader injection API

This is a list of the specifications that users can touch for Shader conversion and injection. For how to use them, see [Use the Shader conversion and injection mechanism](../../04_DeveloperGuide/shader-injection.md). For the rules, see [Make a custom Shader compatible](../../04_DeveloperGuide/custom-shaders.md).

## Match source assets to generated output

Before looking up a registration field, identify which side will be regenerated. Edit the authoring shader or graph on the source side.

![Match source assets to generated output](../../../Shared/Diagrams/shader-conversion-before-after.svg)

## Assets to register

These assets are created from the Create menu. The detailed fields of each type are in the generated API reference.

| Asset | Create menu | Role | Default location | Type page |
| --- | --- | --- | --- | --- |
| `OmniRadialShaderSubstitutes` | `Omni/Radial Shader Substitutes` | Registers a replacement for a Shader that cannot be converted | Where you created it | [Type page](../CSharp/Editor/conversion/omni-radial-shader-substitutes.md) |
| `OmniCustomShaderConversionConfirmations` | `Omni/Custom Shader Conversion Confirmations` | Keeps the "confirmed" status of your own Shaders and approvals of detections | `Assets/Settings/Omni/` | [Type page](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md) |
| `OmniRadialGraphWarningAcknowledgements` | `Omni/Radial Graph Warning Acknowledgements` | Marks the line-of-sight warnings of a Shader Graph as confirmed | `Assets/Settings/Omni/` | [Type page](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md) |

### Conditions for `OmniRadialShaderSubstitutes`

| Condition | Result if not met |
| --- | --- |
| For the original (`source`), exactly one replacement (`substitute`) is chosen | If the tables disagree, the conversion is refused and the reason is shown |
| The replacement is not empty and is not the original itself | The conversion is refused and the reason is shown |
| The name of the replacement does not start with `Hidden/` | The conversion is refused and the reason is shown |
| The replacement declares all the Properties of the original with the same names and types (Float and Range count as the same kind) | The conversion is refused and the missing items are shown as the reason |
| The replacement passes the normal validation as a URP Shader | No conversion |

This applies only to your own Shaders in `Assets/` or `Packages/`. It has no effect on Materials that use Unity's built-in Shaders.

## Shader preprocessor macros

| Name | Space and role | Notes |
| --- | --- | --- |
| `OMNI_RADIAL_MODE_SMOOTHLOG` | Applies the mapping (value 0.0) | Passed as `mode` to a function in `RadialWarp.hlsl` |
| `OMNI_RADIAL_MODE_IDENTITY` | Does not apply the mapping (value -1.0) | A marker value that Omni supplies for drawing that is not Radial |
| `OMNI_RADIAL_HOOKS_DISABLED` | In a defined Pass, the vertex hook (replacement of URP functions) is not enabled | Omni defines this automatically for `ShadowCaster`, `Meta`, the Projector Pass of Decals, and Fullscreen Graphs. Using it by defining it yourself is not documented |
| `OMNI_RADIAL_EXPECT_ACTIVE` | A marker that the converter inserts a vertex hook into this Shader | If it is defined and Core.hlsl has not been read first, `RadialVertexInject.hlsl` reports an error. The converter inserts it, so you do not need to write it yourself |

Naming rules: properties that are global or per instance use `_RadialGlobal_*`, functions, types, and tags use `OmniRadial*`, and macros use `OMNI_RADIAL_*`.

## Directives the converter reads

The names the converter counts as vertex functions are `GetVertexPositionInputs`, `TransformObjectToHClip`, and `TransformWorldToHClip`. You must not `#define` or `#undef` these three.

| Directive | How the converter handles it |
| --- | --- |
| Shader name starts with `Hidden/` | Not converted |
| Shader name starts with `Omni/Radial/`, or is the same as a Shader bundled with Omni | Excluded as a generated or bundled item. A Material that refers to the same internal name with a different GUID is refused when switching |
| `RenderPipeline` tag is URP | Target of conversion |
| `RenderPipeline` tag is not URP | Refused |
| No `RenderPipeline` tag | Treated as URP if an include reaches a file in the URP or core package. Otherwise refused |
| `LightMode` is `UniversalGBuffer` (hand-written ShaderLab) | Renamed to `OmniRadialUnsupportedGBuffer` (Deferred is excluded) |
| `LightMode` is `ShadowCaster` or `Meta` | Not mapped, and left as it is |
| `Properties` contains `_RadialGlobal_UseRadialTransform` | Treated as a Shader that implements the Radial contract itself. No AI conversion judgement is shown |

## Statements that reject a conversion

A Shader that is not converted becomes a diagnostic Material (a display of the diagnosis) when you switch. The statements are in the original English. In the Japanese Editor, only the statements that have a translation appear in Japanese.

| Rejection statement (summary) | Meaning and what to do |
| --- | --- |
| `Built-in Render Pipeline Shader cannot be converted by Omni` | CGPROGRAM, Surface Shaders, and the like. Use a Shader Graph or a replacement Shader |
| `non-URP render pipeline Shader cannot be converted by Omni` | The `RenderPipeline` tag is not URP. If there is no tag, the HLSL does not reach URP or core |
| `Built-in Render Pipeline or non-source Shader is not supported by Omni conversion.` | The asset path is empty, or the file is not `.shader` or `.shadergraph` (such as Unity's built-in Shaders) |
| `Fixed-function Shader cannot be converted by Omni` | The fixed-function conditions are not met. A reason follows (writing a color, `Offset`, `LightMode`, instructions, and so on) |
| `Custom inline URP Lit Shader cannot prove Omni physical lighting and depth contracts` | A Pass computes lighting itself. The names of the Pass, function and file follow. Include URP's Pass file directly in the `.shader`, or use Shader Graph's Lit |
| `URP Forward pass cannot be converted because its Radial sidecar is unsupported` | The shape of the URP Pass file differs from what is expected. Check the URP version |
| `TextMesh Pro ShaderLab shaders … cannot be converted` | Use a Lit or Unlit Graph of TMP_SDF-URP, or register a replacement Shader |
| `Omni does not convert Hidden/ Shaders` | Change the name so that it does not start with `Hidden/`. It appears as the reason in the diagnostic Material after switching (it does not appear in the Console) |
| `Omni does not convert this Shader: it is an Omni-generated or bundled Omni Shader, or an asset owned by another tool.` | Shaders generated or bundled by Omni, and assets from other tools, are not targets of conversion |
| `URP Lit physical lighting contract is unavailable; conversion is aborted` | Only for Deferred (`UniversalGBuffer` only), or the `LightMode` of the GBuffer Pass cannot be identified |
| `ShaderLab could not be validated before Omni conversion` | The ShaderLab syntax cannot be read |
| `ShaderGraph is not a URP Shader and cannot be converted by Omni` | A Graph that is not for URP |
| `ShaderGraph uses a URP SubTarget whose Radial lighting contract is not verified (<name>)` | A SubTarget for Canvas or UI, or for 2D Sprites |
| `ShaderGraph has no URP SubTarget that Omni can make Radial` | A Target that is only HDRP, Built-in, or VFX |
| `[OmniShaderGen] Radial Lit sidecar generation failed for …` | A copy of the URP Pass file could not be made (an error in the Console) |
| `[OmniShaderGen] Wrapper generation failed:` | An exception occurred during generation (an error in the Console) |

Where the messages appear:

- Lines that start with `[OmniShaderGen]` are the main output when a Shader is generated by switching.
- `[RadialConverter]` is attached to Shader Graph conversion failures, line-of-sight warnings, and failures when copying or creating Materials.
- The diagnostic window heading `[Omni] Conversion aborted before writing assets because unsupported Shader inputs were found:` appears when you check a single Shader with the "Diagnostics" button on the Shaders tab (it does not appear in the Console).

## Per-pass diagnostics

The following are not rejections. The Shader is generated, but only that Pass is not mapped. The Console shows one diagnostic per Shader as a group.

| Diagnostic (result code) | Level | Condition |
| --- | --- | --- |
| `Unresolvable #include` (`FailedIncompleteIncludeGraph`) | Error | There is no include that unconditionally establishes the guard, such as `Core.hlsl` (or it is only inside `#if`), there is an unresolvable unconditional include, and other includes reach a file in URP or core |
| `A #define / #undef of the hijack target already exists` (`ConflictingHookRedefinition`) | Error | The name of a vertex function is `#define`d or `#undef`ed |
| `Writes its own clip transform` / `There is no call to any hijack target` (`UnsupportedNoHookCallSite`) | Warning | After `Core.hlsl`, there is no call that includes the name of a vertex function |
| `No #include unconditionally establishing … was found` (`FailedNoGuardReached`) | Warning | `Core.hlsl` is not included unconditionally. A Pass that reaches only core files also gets this |
| `UnsupportedInlineDepthUnverified` | Diagnostic | The depth of a hand-written inline Pass cannot be judged safely (macros, conditional branches, an existing `SV_Depth`, and so on). This diagnostic does not show that the drawing of that Pass is correct |

If a Shader has **no** injected Pass at all, `_RadialGlobal_UseRadialTransform` is not added, so the Radial contract is not met, and the Material preparation and the Scene BRG validation fail. Even when one or more Passes are injected, **only the Passes that were not injected** are drawn without the mapping.

### When there is no diagnostic but the mapping is not applied

In the following cases, **no error or warning appears**. A quiet Console does not mean everything is safe.

- A Pass that builds the vertex with `TransformWorldToHClip(TransformObjectToWorld(…))`.
- A Pass that builds the vertex with its own matrix (such as `mul(UNITY_MATRIX_VP, …)`), where the same Pass calls one of the three vertex functions above for a different purpose somewhere else.
- A Pass whose include does not reach a file in either the URP package or the core package.
- A Pass whose `LightMode` is `ShadowCaster` or `Meta`.
- A full-screen Pass that reaches URP's post-processing header.
- A fixed-function Pass that has no program, when it is in the same Shader as a Pass that has a program.
- A Pass that borrows a Pass of another Shader with `UsePass` (when the source is not a logarithmic version).

## Generated files

| Content | Location |
| --- | --- |
| Copies of your own Shaders and Shader Graphs | `Assets/Radial/User/` |
| Copies of Shader Graphs from Packages | `Assets/Radial/Packages/<package name>/` |
| Copies of URP Pass files | `Assets/Radial/Hlsl/` |
| GUID ledger | `ProjectSettings/Omni/Generated.manifest.json` |

The GUIDs of converted Shaders and HLSL copies are computed from the GUID of the original Asset and written to `.meta` before the file is written. The ledger records the GUIDs of generated Materials and bake records for each path. If you edit a generated file by hand, its output fingerprint no longer matches, and overwriting stops.

## Source basis

| Content | File | Function or constant |
| --- | --- | --- |
| Checking replacement Shaders | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `Select`, `TryMatchProperties` |
| Records of confirmations | `Assets/Omni/Core/Converter/OmniCustomShaderConversionConfirmations.cs` | `DefaultAssetPath` |
| Records of line-of-sight warnings | `Assets/Omni/Core/Converter/OmniRadialGraphWarningAcknowledgements.cs` | `DefaultAssetPath` |
| Rejection statements and diagnostics | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | "Statements that reject a conversion", "Per-pass diagnostics", "Cases that remain silently" |
| Conversion path and generated files | `DevelopmentDocs/RadialGenerator.md` | "Managing generated files", "Conversion path" |
| Defines | `Assets/Omni/Core/Runtime/Sharders/RadialVertexInject.hlsl`, `RadialWarpNode.hlsl`, `RadialWarp.hlsl` | `OMNI_RADIAL_HOOKS_DISABLED`, `OMNI_RADIAL_EXPECT_ACTIVE`, `OMNI_RADIAL_MODE_*` |

## Related

- [Use the Shader conversion and injection mechanism](../../04_DeveloperGuide/shader-injection.md)
- [Make a custom Shader compatible](../../04_DeveloperGuide/custom-shaders.md)
- [Public defines](../ShaderKeywords/defines.md)
- [Include files](../HLSL/includes.md)
