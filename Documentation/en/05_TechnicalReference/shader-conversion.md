---
id: technical.shader-conversion
status: draft
description: How Omni analyzes a shader, chooses rules, injects the mapping, depth and lighting code, checks the result and writes the output; the conversion guarantee verdicts (guaranteed, validated only, unconvertible); per-version converters; and how generated files and GUIDs are managed.
translationOf: 47acc380bbedadfb
---
# Shader analysis, conversion and injection

Omni converts URP shaders for logarithmic rendering **inside the user's project**. This page defines the conversion flow, what is converted, the guarantee verdicts, and how generated files and GUIDs are handled.

For the steps to operate it, read [Shader conversion](../02_UserGuide/shader-conversion.md) (User Guide). For how to write your own shaders, read [Make your own shaders work](../04_DeveloperGuide/custom-shaders.md).

## Trace the conversion of your shader

Start with **Lit → Lighting**. Pull the camera back while the lamp and sphere stay put. If the sphere dims under Plain mapping, open **Lighting position** to see the generated code. Switch to Omni and check the distance at the same surface point. To inspect your material, search for its shader and select a pass under **Input and generated result**.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit" title="Trace the conversion of your shader" loading="lazy" height="830"></iframe>

[Open the shader index on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Lit)

Select **Use the captured point-light layout** to restore the sphere, eye and lamp to their relative positions in the capture. Inspect the sphere and floor under **Captured in Unity**, then move the camera in the diagram and watch the attenuation. Explore the [long triangle from the camera](../../Shared/Interactive/long-triangle/index.html) or [move the light itself](../../Shared/Interactive/lighting-space/index.html) for a different view.
## Key points

- Conversion happens when you switch to Logarithmic Rendering and before a Player Build that uses it. Nothing is generated ahead of time at import or at Editor startup.
- The flow is "analyze → choose rules → rewrite and inject → check → output". If anything does not match at any step, that source shader is not converted (a partly converted result is never counted as a success).
- The guarantee is that **the conversion reproduces**: if the input is the same as the verified one, the output is the same as the verified one. It is not a guarantee that the result looks right.

## Symbols

| Symbol or name | Meaning |
| --- | --- |
| Source | The input of the conversion. The original shader (`.shader`), Shader Graph (`.shadergraph`) or VFX Graph (`.vfx`), together with all the includes it loads |
| Rule set | The version of the conversion rules. There is one per family: `Urp.17_7` (URP ShaderLab), `UrpGraph.17_7` (URP Shader Graph), `Vfx.17_7` (VFX Graph), `Tmp.Ugui2_7` (TextMesh Pro). A published rule set is never rewritten; to fix something, a new rule set is added |
| Fingerprint | The SHA-256 of a file's contents, computed after normalizing line endings and the BOM |
| Contract version | The version of Omni's HLSL (under `Assets/Omni/Core/Runtime/Sharders`). When it changes, the rows of the guarantee table no longer match |
| Guarantee table | `Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json`. Sets of a verified (source fingerprint, rule set, contract version) and the expected output fingerprint |

## Definition

### The conversion flow

![A diagram in which .shader, .shadergraph and .vfx pass through stages 1 to 5, and stage 6 matches fingerprints and splits into three verdicts: ✓, ! and ✕. Dotted lines run from 2 and 4 to ✕ and to a yellow-and-black striped mark with a red ×.](../../Shared/Diagrams/shader-conversion-pipeline.svg)

| Stage | What it does | When it does not match |
| --- | --- | --- |
| 1 Analyze | Splits the source into ShaderLab or Shader Graph, and examines SubShaders, Passes, vertex and fragment entry points, includes and Properties at syntax boundaries | Not converted |
| 2 Choose rules | Chooses a rule set from the installed package versions. Example: `Urp.17_7` is URP 17.7.0 or later and earlier than 17.8.0 | If only a retired rule set matches, or none does, it is unconvertible |
| 3 Rewrite and inject | Inserts vertex mapping, per-pixel depth, physical lighting data and selection Passes (see "What is rewritten" below) | If the anchors to replace are not found, it is unconvertible |
| 4 Check | Checks that the output has the required Passes, Properties, tags, and the depth and lighting contracts | Unconvertible |
| 5 Output | Writes under `Assets/Radial`. GUIDs are computed from the GUID of the original Asset (see "Generated files and GUIDs" below) | — |
| 6 Match | Compares the source and output fingerprints and the contract version with a row of the guarantee table and assigns a verdict | — |

A Material that is unconvertible is not replaced by a similar shader by guesswork. It is shown as a **diagnostic display** of yellow-and-black stripes with a red ×, and Omni Manager shows which Material cannot be converted and why ([The fail-closed policy](fail-closed.md)).

### What is converted

| Kind | Handling | Main limits |
| --- | --- | --- |
| URP standard shaders (17 hand-written ones, including Terrain Lit) | Converted shaders are bundled for each combination of Unity and URP versions (see the section on URP profiles below) | — |
| Shader Graph Lit, Unlit, Six-Way and Terrain Lit | General injection. In the copy of the Graph that is generated, view nodes are replaced with the logical view | Tangent-space View Direction, View Vector, Parallax nodes, and views inside Sub Graphs cannot be replaced and produce a warning ([Working with Shader Graph](../04_DeveloperGuide/shader-graph.md)) |
| Shader Graph Fullscreen and Decal | Dedicated paths | Fullscreen does not transform vertices. Scene Depth is converted back to physical depth |
| Graphs in the old format (Master Node) | Not injected | Stops and shows the reason and the fix (save the Graph again) |
| Canvas, UI and 2D Sprite SubTargets, and Graphs with only a non-URP Target | Not converted | Stops with a reason |
| VFX Graph | A logarithmic copy is made, with a Custom HLSL block added to each rendering output | Compute work such as sorting is outside the scope ([VFX Graph](../02_UserGuide/vfx-graph.md)) |
| TextMesh Pro | Converts TMP's Shader Graphs (TMP_SDF-URP Lit / Unlit). Default 3D text is not converted. It moves to a material copy that uses a bundled shader with the same calculation (`Omni/Radial/TextMeshPro/Distance Field`) | TMP's other ShaderLab shaders are not converted |
| Fixed-function shaders that do not write color (for example ones that write only Stencil) | Converted by appending a program to the end of each Pass | Fixed-function code that computes color (`SetTexture` and the like) is rejected with a reason |
| URP 2D shaders | Not converted (out of scope) | — |
| Shaders that cannot be converted | A replacement URP shader can be specified in the registry [OmniRadialShaderSubstitutes](../APIReference/CSharp/Editor/conversion/omni-radial-shader-substitutes.md) | The replacement shader must have all of the source's Properties with the same names and types |
| Your own shaders and Graphs | Outside the conversion guarantee. A machine verdict is given instead (see "Machine verdict for your own shaders" below) | — |

When switching open scenes, Omni also checks serialized references on MonoBehaviour components. If a reference points to a material embedded in a Fullscreen Shader Graph, Omni switches that reference to the logarithmic material and restores the original reference when switching back to standard rendering.

### What is rewritten

| Target | Content |
| --- | --- |
| Vertex | Connects the processing that moves from object space to camera-relative, mapped clip space to the URP vertex entry point (`RadialVertexHooks.hlsl`) |
| Depth | In the Forward, DepthOnly and DepthNormals Passes and the selection and picking Passes, writes the depth computed per pixel to `SV_Depth`. Every Pass that writes depth writes the same depth ([Depth buffer and depth precision](depth.md)) |
| Lighting | Makes the position and normal used for lighting the unmapped physical values. A Lit path that cannot receive physical lighting data is not converted |
| Shadows and Meta | The ShadowCaster and Meta Passes are not mapped and are drawn in physical space ([How shadows are handled](shadows.md)) |
| Surface patterns | Returns values that vary over a surface, such as UVs, to physical perspective interpolation |
| Selection | Adds `ScenePickingPass` and `SceneSelectionPass` ([Picking and selection](picking.md)) |
| Long triangles | Lit, SimpleLit, BakedLit and Unlit have a face-plane method SubShader first and a logarithmic depth interpolation SubShader after it. The face-plane method needs DXC and barycentrics; on environments that cannot use it (WebGPU and others), Unity chooses the later SubShader ([Vertex transform and large triangles](vertex-transform.md)) |

The conversion keeps the original Passes (indices and names), Properties, render state, RenderQueue and keyword sets. The keyword sets are the same as the source for each Pass and stage. Omni adds only the contract Properties, the `OmniRadial` tag and the selection Passes.

## Implementation formulas

### Verdicts

A verdict is given only to conversions that go through the generator. The targets are URP standard shaders, the Decal Graph, SSAO, the Graphs shipped with URP, the original TMP Graphs and VFX outputs.

| Verdict | Condition | Display | Drawing and building |
| --- | --- | --- | --- |
| Guaranteed | The source and output fingerprints and the contract version match a row of the guarantee table | None | Continues |
| Validated only | All anchor and contract checks passed, but a fingerprint differs from the guarantee table (a different Unity or package version, a file that was edited, a version newer than the rule set range, an unreadable guarantee table, and so on) | A warning at the top of Omni Manager, `[OmniConversion]` in the Console, and the build log. It points to the files that differ | Continues. Check the rendering by eye |
| Unconvertible | An anchor does not match, a contract check failed, or only a retired rule set matches | An error at the top of Omni Manager and an error in the Console | A switch shows the diagnostic display. A Player Build that uses logarithmic rendering stops |

- When a package version newer than the rule set range is found, the newest rule set is tried. If all anchors and checks pass, the verdict is "validated only".
- When the guarantee table is broken, the whole table is not used and not one "guaranteed" is given.
- For a source that is unconvertible, an old generated file made earlier is not used either.
- At the time this page was written, the guarantee table covers only one environment: Unity 6000.7.1f1 with the built-in URP configuration (`com.unity.render-pipelines.universal-config`). On patch versions with no matching converter, the switch stops before any verdict. Even with a matching converter, rows whose contents differ become "validated only".

### Per-version converters (URP profiles)

A **URP profile** is a verified converter together with the converted URP shaders, for one pair of a full Unity version and a URP version. The pairs that ship are listed in the JSON under `VersionedUrp~/Compatibility` in the package (at the time this page was written, one pair: `6000.7.1f1-URP17.7.0`).

When switching rendering in Omni Manager, Omni uses the detected Unity version and the project's URP to resolve exactly one verified candidate. Review the converter setup and rendering changes on the first switch and when the environment or candidate changes.

Use "For developers: choose an Omni converter manually" under "Compatibility details" in the "Shaders" tab to inspect and manually activate candidates. The candidates are ordered as follows.

| Rank | Display | Meaning |
| --- | --- | --- |
| 1 | Exact match and rendering verified | The Unity version, the dependency versions and their contents match, and there is a record that rendering was verified in this environment |
| 2 | Rendering verified in this environment | There is a record that rendering was verified in this environment |
| 3 | Same dependency contents, rendering unverified | The contents of the dependency packages match, but rendering has not been verified |
| 4 | Compatibility evidence available | There is a record of evidence about the differences |
| 5 | Suggested by version proximity | The versions are close |
| 6 | Experimental candidate | The series is different |
| — | Unavailable | Cannot be chosen (the reason is shown) |

- A profile is chosen automatically only when there is no record of a manual choice and exactly one candidate is "Exact match and rendering verified". With zero or two or more, nothing is chosen automatically.
- To activate a profile manually, press "Activate selected profile". For a candidate whose rendering has not been verified, one confirmation is shown.
- "Restore previous URP profile" returns the converter and shaders to the previous state. Material references are restored by switching the rendering method.
- When a profile is activated, shaders that were already converted into `Assets/Radial` are backed up and then replaced with the shaders of the profile. Copies that you edited by hand are replaced in the same way.
- If a Material or another asset still uses a shader whose GUID would change, Omni stops without changing anything and shows the name of what uses it. Switch back to Standard Rendering and save, then switch to logarithmic again.

### Generated files and GUIDs

| Item | Location | Version control |
| --- | --- | --- |
| Converted shaders and Graphs (from Assets) | `Assets/Radial/User/...` | Yes |
| Converted shaders and Graphs (from Packages) | `Assets/Radial/Packages/<package name>/...` | Yes |
| Materials and shaders for Scene BRG | `Assets/Radial/BRG/...` | Yes |
| Omni copies of Materials | `Assets/Radial/ManagedBuiltInMaterials/...`, `Assets/Radial/DiagnosticMaterials/...` | Yes |
| Bake data | `Assets/Radial/Bake/...` | Yes |

- Put the whole `Assets/Radial` folder, including the `.meta` files, under version control. Converted shaders can be created again, but with the whole folder the project looks the same as soon as it is opened on another PC.
- The GUIDs of converted shaders and Graphs, and of the copies under `Assets/Radial/Hlsl`, are computed only from the GUID of the original Asset and the kind of copy. The original path is not used, so moving the original file does not change them. The `.meta` is written with that GUID before the file is written. GUIDs of copies that already exist are not changed.
- If a shader used by a Material that was saved in the logarithmic state is missing, switching to logarithmic and the preparation before a build find the original shader with the same computation and create it again.
- The GUIDs of Material copies and bake data are also computed, from the GUIDs of the original Material and of the Scene. Omni keeps no record of which GUID was given to which file. References from Scenes do not break when the files are regenerated.
- You can commit the `.mat` and `.unity` files that were rewritten by switching to logarithmic as they are. Another environment creates generated files with the same GUIDs by the same calculation, so it can resolve the references.
- At switch preparation, a generated `.shader` is compared with the output of the current rule set and regenerated if it differs. The copy of your own `.shadergraph` is not regenerated while it still exists. Bundled versions are used as they are.
- The preparation before a Player Build that uses logarithmic rendering requests a check and regeneration once per Editor domain even if the generated files are already complete (bundled versions are checked and used as they are), and writes the verdict for each family to the build log. If anything is unconvertible, the build stops. From a build script, call `Prepare` of [OmniRadialBuildPreparation](../APIReference/CSharp/Editor/build/omni-radial-build-preparation.md).
- When you return to standard rendering, Omni finds the original shader by a computation from the GUID of the logarithmic shader, and returns only the shader field of the Material. There is no record for each Material, so reverting with Git causes no inconsistency. There is no record for Materials replaced with an Omni copy either. Omni finds the original Material from the original GUID in the file name of the copy.

### Machine verdict for your own shaders

Your own shaders and Graphs that you can edit get a machine verdict instead of a conversion guarantee, and a status icon appears in the "Shaders" tab of Omni Manager.

| Kind | What is checked |
| --- | --- |
| ShaderLab | The tag for the supported Render Pipeline, the injection diagnostics for each Pass, detection of projections that bypass the mapping (such as `UnityObjectToClipPos`), generation, agreement between the generated file and the conversion result, and compiling all Passes |
| Shader Graph | A shape check, injection, warnings about how the view is used, compiling, and a warning when the HLSL of a Custom Function reads the camera position directly |

For a custom shader that fails the verdict, there is a procedure for asking an AI to convert it ([Ask an AI to convert a shader](../04_DeveloperGuide/ai-shader-conversion.md)).

### Grass drawn with indirect commands

The grass in the Shading Rate sample projects world positions assembled from buffers. The converter corrects the W used for perspective interpolation in two recognized versions of the shader, identified by their full source. When the screen position and W agree within rounding tolerance, the converter uses X, Y and W from the ordinary projection while preserving logarithmic depth. After discarding transparent fragments, the shader computes depth from the interpolated physical position.

Other shaders that use the same buffer name do not automatically receive this conversion. Explicit depth output can limit early depth testing on the GPU.

## Limits

- The depth rewrite for a hand-written Pass targets only the ordinary URP way of writing. Forms that shift the position at the vertex and then project, that project from the world position, or that use tessellation or geometry shaders are not rewritten, and a diagnostic is shown.
- Arbitrary Custom Interpolators in Shader Graph are not returned to physical interpolation, because their meaning cannot be determined.
- The guarantee does not guarantee appearance. The Shader Graph view warning may also appear for a Graph that is guaranteed.
- There is no measured value, taken under controlled conditions, for the generation time of the first switch to logarithmic ([Performance characteristics and benchmarks](performance.md)).
- When a URP update changes includes, functions or Pass markers, the result is made unconvertible rather than converted partly.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The conversion flow, targets, rewriting of depth and lighting, locations of generated files | `DevelopmentDocs/RadialGenerator.md` | "Conversion path", "What Shader Graph conversion covers", "Drawing, depth and lighting" |
| Kinds of verdicts and their reasons | `Assets/Omni/Core/Converter/Guarantees/OmniConversionTypes.cs` | `OmniConversionVerdictKind`, `OmniVerdictReason` |
| Rule set ids and ranges | `Assets/Omni/Core/Converter/Guarantees/OmniConversionRules.cs` | `UrpRuleId`, `GraphRuleId`, `VfxRuleId`, `TmpRuleId` |
| The sentence that gives the meaning of the guarantee | `Assets/Omni/Core/Converter/Guarantees/OmniConversionReport.cs` | `GuaranteeMeaningText` |
| The guarantee table | `Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json` | — |
| URP profile ranking and automatic selection | `Assets/Omni/Core/Editor/VersionedConversion/UrpProfileCompatibility.cs` | `Rank`, `SelectAutomatically`, `Reason` |
| How a converter is chosen (Editor version and revision, agreement of dependency versions and contents) | `Assets/Omni/Core/Editor/VersionedConversion/VersionedConverterSelection.cs` | `TrySelect` |
| The conversion result for each Pass | `Assets/Omni/Core/Editor/VersionedConversion/ShaderConversionContract.cs` | `ShaderPassOutcome` |
| Computing the GUIDs of shader copies | `Assets/Omni/Core/Converter/OmniGeneratedShaderGuid.cs` | `Compute` |
| Recreating missing shaders | `Assets/Omni/Core/Converter/OmniMissingShaderCopies.cs` | `Restore` |
| Computing the GUIDs of Material copies | `Assets/Omni/Core/Converter/OmniMaterialCopies.cs` | `ComputeGuid` |
| Computing the GUID of bake data | `Assets/Omni/Core/Editor/Manager/RadialBaker.cs` | `ComputeBakeGuid` |
| Registering replacement shaders | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute` |
| The idea of the guarantee | `DevelopmentDocs/Plans/0.1.0/ShaderConversionGuarantee.md` | "Decision", "Design" |
| Words on screen | `Assets/Omni/Core/Localization~/ja.po` | "For developers: choose an Omni converter manually", "Activate selected profile" and others |

## Related

- [Shader conversion](../02_UserGuide/shader-conversion.md): the switching steps (User Guide)
- [Shaders tab](../02_UserGuide/omni-manager-shaders.md): how to read verdicts and warnings in Omni Manager
- [Using the shader conversion and injection system](../04_DeveloperGuide/shader-injection.md): the entry point for injection (Developer Guide)
- [Include files](../APIReference/HLSL/includes.md): the public includes
- [The fail-closed policy](fail-closed.md): how things stop when unconvertible
