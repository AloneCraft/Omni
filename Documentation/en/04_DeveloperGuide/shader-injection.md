---
id: developer.shader-injection
status: draft
description: "The entry points of Omni's conversion and injection system that you can use: registering substitute shaders, the confirmation records, the messages that reject a conversion, and where generated files go and how their GUIDs are managed."
translationOf: 8e06db97d41ab796
---
# Using the shader conversion and injection system

When you switch to logarithmic rendering, Omni generates **copies** of shaders and Shader Graphs. This page describes only the entry points of that system that you can use. It does not describe the inside of the converter.

There are four entry points you can touch.

| Entry point | Purpose |
| --- | --- |
| `OmniRadialShaderSubstitutes` (Create menu) | Register a substitute for a shader that cannot be converted |
| `OmniCustomShaderConversionConfirmations` (Create menu) | Keep the confirmations of your own shaders, and the approvals of detections |
| `OmniRadialGraphWarningAcknowledgements` (Create menu) | Mark the view-direction warnings of a Shader Graph as handled |
| The messages that reject a conversion, and the per-Pass diagnostics | Find out why a conversion does not go through |

The list of specifications is in the [Shader Injection API](../APIReference/ShaderInjection/index.md).

## Locate where a conversion stops

Trace a failed shader from input analysis through pass processing to generated-output checks. Locate the diagnostic before deciding to register a substitute.

![Locate where a conversion stops](../../Shared/Diagrams/shader-conversion-pipeline.svg)

## How originals and generated files relate

- The references to the original shaders, Shader Graphs, Materials, and Scenes are the **source of truth**.
- Generated shaders, duplicated Pass files, and generated Materials are **derived files**. Do not fix only the derived files directly. Fix the original and regenerate.
- A copy does not rewrite the original. If you return to standard rendering, the original shader is used again.
- If you edit a generated file by hand, the fingerprint of the output no longer matches, and Omni stops overwriting it.
- After regeneration, GUIDs, Scene and Prefab references, and the Material's RenderQueue, Keywords, Passes, and Properties are kept. A conversion that cannot keep them is not treated as a success.

### Where generated files go

| Content | Location |
| --- | --- |
| Copies of your own shaders and Shader Graphs | `Assets/Radial/User/` (the relative path with the original `Assets/` or `Packages/` removed) |
| Copies of Shader Graphs from Packages | `Assets/Radial/Packages/<package name>/` |
| Duplicated URP Pass files | `Assets/Radial/Hlsl/` (the original logical path is kept) |
| The GUID ledger | `ProjectSettings/Omni/Generated.manifest.json` |

The GUIDs of converted Shaders, and of the copies under `Assets/Radial/Hlsl`, are computed only from the GUID of the original Asset and the kind of copy. Omni writes the `.meta` file with that GUID before it writes the file, so even if you commit Materials saved in the logarithmic state, the references do not break in another clone. Missing Shaders are created again when you switch to logarithmic and before a build.

The ledger records the GUIDs of generated Materials and bake records for each path. **If a Scene references generated Materials, include `Generated.manifest.json` in version control.**

The contents of `Assets/Radial/` themselves can be regenerated, so by default they are not included in version control.

## Register a substitute shader (`OmniRadialShaderSubstitutes`)

In place of a shader that cannot be converted (fixed-function that writes color, Built-in style, and so on), register a URP HLSL shader with the same appearance.

1. Create the substitute shader. There are three conditions.
   - Declare every Property of the original shader with the **same name and the same type** (Float and Range are treated as the same kind).
   - Do not start the name with `Hidden/`.
   - It passes ordinary URP validation.
2. Create an asset with `Create > Omni > Radial Shader Substitutes`, and add pairs of the original (`source`) and the substitute (`substitute`) to Entries.
3. Switch to logarithmic rendering. Only when switching Materials, the Radial version is generated from the substitute shader. The original shader and its file do not change.

In these cases it gives a reason and does not convert.

- The tables contradict each other (a different substitute is registered for the same original).
- The substitute is empty, or is the original itself.
- The substitute's name starts with `Hidden/`.
- A Property is missing, or its type is different.

The registration works only for your own shaders in `Assets/` or `Packages/`. It does not work for Materials that use shaders built into Unity (only the built-in support table is consulted). In that case, replace the Material's shader with one written in URP HLSL.

## Confirmation records

### Your own shaders (`OmniCustomShaderConversionConfirmations`)

In the Shaders tab of the Omni Manager, when you press "Mark as Confirmed" on one of your own shaders that has passed the machine judgement, the fingerprints of the original and the generated file are recorded in this asset. It can be shared with Git and supports Undo. The default location is `Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset`.

- If the original, an include that the shader reaches, or the generated file changes, the fingerprint no longer matches, and the state goes back from "Confirmed" to "Converted, not confirmed".
- "Approve as False Positive" approves one detection of the machine judgement by the fingerprint of the detected location. It applies only to that same code, and if the code changes, the detection comes back.
- A confirmation is your declaration. It is not proof that the appearance is correct.

### Shader Graph view-direction warnings (`OmniRadialGraphWarningAcknowledgements`)

This is a record that stops the view-direction warnings of a Graph that you have fixed, or that you have confirmed is fine as the result. The default location is `Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset`. It keeps a fingerprint of the Graph's contents (a SHA-256 with line endings normalized to LF), and if you edit the Graph, the warning comes back. You remove a record with "Remove Handled Mark" in the Shaders tab, or from the asset's Inspector.

## Messages that reject a conversion

A shader that cannot be converted is not converted, and at switch time it becomes a diagnostic Material (the diagnostic display). These are the main messages. The messages are in the original English; when the Editor is in Japanese, those that have a translation appear in Japanese.

| Rejection message (summary) | Meaning and what to do |
| --- | --- |
| `Built-in Render Pipeline Shader cannot be converted by Omni` | A Built-in style such as CGPROGRAM or Surface Shader. Use Shader Graph or a substitute shader |
| `non-URP render pipeline Shader cannot be converted by Omni` | The `RenderPipeline` tag is something other than URP. Use a URP shader |
| `Fixed-function Shader cannot be converted by Omni` | It does not meet the fixed-function conditions. A reason follows |
| `Custom inline URP Lit Shader cannot prove Omni physical lighting and depth contracts` | A Pass computes lighting itself. The names of the Pass, function and file follow. Include URP's Pass file directly in the `.shader`, or use Shader Graph's Lit |
| `URP Forward pass cannot be converted because its Radial sidecar is unsupported` | The shape of the URP Pass file is not what was expected. Check the URP version |
| `TextMesh Pro ShaderLab shaders … cannot be converted` | Use the Lit / Unlit Graph of TMP_SDF-URP, or register a substitute shader |
| `Omni does not convert Hidden/ Shaders` | Use a name that does not start with `Hidden/` |

Other rejection messages, and the per-Pass diagnostics, are collected in the [Shader Injection API](../APIReference/ShaderInjection/index.md).

To search the Console, lines that begin with `[OmniShaderGen]` are the main output. `[RadialConverter]` is attached to failures of Shader Graph conversion, view-direction warnings, and similar messages.

## Naming conventions

Omni's public identifiers follow the forms below. In your own shaders, do not use names of these forms for other purposes.

- Global / per-instance properties: `_RadialGlobal_*`
- Functions, types, and tags: `OmniRadial*`
- Preprocessor macros: `OMNI_RADIAL_*`

Aliases for old names are not added.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The conversion path, managing generated files, substitute shaders | `DevelopmentDocs/RadialGenerator.md` | "Managing generated files", "Conversion path" |
| Registering substitute shaders | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute`, `Select`, `TryMatchProperties` |
| The confirmation record | `Assets/Omni/Core/Converter/OmniCustomShaderConversionConfirmations.cs` | `Confirm`, `Evaluate`, `ApproveSilentHit`, `DefaultAssetPath` |
| The view-direction warning record | `Assets/Omni/Core/Converter/OmniRadialGraphWarningAcknowledgements.cs` | `DefaultAssetPath` |
| The GUID ledger | `Assets/Omni/Core/Converter/OmniGuidManifest.cs` | `ProjectSettings/Omni/Generated.manifest.json` |
| Rejection messages and diagnostics | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | "Messages that reject a conversion", "Per-Pass diagnostics" |

## Related

- [Make your own shaders work](custom-shaders.md)
- [Working with Shader Graph](shader-graph.md)
- [Working with third-party assets](third-party-assets.md)
- [Ask an AI to convert a shader](ai-shader-conversion.md)
- [Shader Injection API](../APIReference/ShaderInjection/index.md)
- [OmniRadialShaderSubstitutes (API reference)](../APIReference/CSharp/Editor/conversion/omni-radial-shader-substitutes.md)
