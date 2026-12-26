---
id: api.configuration-project-files
status: draft
description: A list of the files that Omni creates in your project. It explains the role of each file in Assets/Radial and ProjectSettings/Omni, whether to put it under version control, and what happens if you delete it.
translationOf: 8fa884122e5cf7dd
---
# Files Omni creates in your project

The core of Omni is inside the package (`Packages/com.alonecraft.omni`). This page lists the files that Omni creates **outside the package**, that is, in your project, and the files it rewrites.

## List

| Location | Contents | Version control |
| --- | --- | --- |
| `Assets/Radial/` | Generated items such as converted Shaders, managed Materials, bakes, and sidecars for Scene BRG | Commit |
| `ProjectSettings/Omni/Generated.manifest.json` | The GUIDs of generated items and their correspondence with the original Assets | Commit |
| `ProjectSettings/Omni/RenderingMode.json` | The rendering mode you chose (standard or logarithmic) | Commit |
| `ProjectSettings/OmniEditorSettings.asset` | Settings of the Omni Editor (display language, default values for the Scene View, and so on) | Commit if you share it |
| `Assets/Settings/Omni/*.asset` | Records of "confirmed" status for your own Shaders and Shader Graphs | Commit |
| `UserSettings/Omni/AiConversion/` | Work records of requests to AI for Shader conversion | Do not commit (personal records) |
| `Logs/Omni…` | Results and captured images of verification Scenes | Do not commit |
| `Library/OmniVfxCopyVerified.txt` | A record of the VFX copies that passed the check | Do not commit |

`Assets/Radial` and `ProjectSettings/Omni` are outside the Omni package. Updating Omni does not overwrite them. **Before you update Omni, put these two folders under version control or into a backup.**

## Assets/Radial

This is the root where Omni puts generated items. Materials under `Assets/Radial` are not targets of switching between standard and logarithmic rendering, and they are not counted in the Omni Manager.

| Folder or file | Created when | Contents |
| --- | --- | --- |
| `User/` | Switching to logarithmic rendering (Shader generation) | Converted versions of your own Shaders and Shader Graphs. The path under the original `Assets/` or `Packages/` is kept |
| `Hlsl/` | Switching to logarithmic rendering | Your own includes (HLSL) that needed conversion |
| `Project/`, `Packages/` | Preparing Scene BRG, switching to logarithmic rendering, and similar | Logarithmic Materials made from the original Materials, and logarithmic copies (`.vfx`) made from the original VFX. If the original is in `Assets/`, it is placed under `Project/`; if it is in `Packages/`, it is placed under `Packages/`, keeping the original path. Only for VFX copies, `Resources` in the path becomes `Resources_Omni`, so that Unity does not treat it as a Resources folder |
| `VfxGraphs/` | Switching to logarithmic rendering | Copies of the Shader Graphs that VFX copies use. Made only for those that read scene depth |
| `ManagedBuiltInMaterials/` | Switching (applying) | Managed Materials. Copies of Materials that cannot be rewritten (built into Unity, inside a package, inside a model or a Shader Graph, used by 3D text, or Material Variants). Named `<original GUID>_<number inside the original file>.mat` |
| `DiagnosticMaterials/` | Switching (applying) | Diagnostic Materials used in place of Materials that cannot be converted. Named in the same way as managed Materials |
| `Bake/<Scene name>.RadialBake.asset` | Baking | Bake data for each Scene |
| `Resources/RadialBakeRegistry.asset` | Baking | Correspondence between Scenes and bake data. Read from `Resources` at runtime |
| `BRG/Materials/`, `BRG/Shaders/` | Preparing Scene BRG | Sidecars (Material and Shader) for each original Material. Named `<GUID>_BRG.mat` and `<GUID>_BRG.shader` |
| `BRG/Hlsl/` | Preparing Scene BRG | HLSL for terrain-type Shader inputs, converted for BRG |
| `BRG/Editor/RadialBrgMaterialManifest.asset` | Preparing Scene BRG | Correspondence between original Materials and sidecars |
| `Diagnostics/` | "Export Report" in "Omni Shader Diagnostic" | Shader diagnostic results (`<Shader name>.omni-shader-diagnostic.json`). Created only when needed |

- Generated items that are confirmed to have lost their original file and that nothing refers to are moved to the OS recycle bin when the Editor is idle. In version control, they appear as deletions. Only converted Shaders, sidecars, managed Materials, and diagnostic Materials are removed. Bake records are not removed.
- When you return to "Standard Rendering", the references are restored to the original Materials. Diagnostic Materials are removed. In the "entire project" scope, only the managed Materials that are copies of Materials in that scope are removed. In the "loaded Scenes" scope, they are kept, because other Scenes may still refer to them.
- Copies of Materials inside a model (such as FBX), Package Materials, and built-in Materials are not in the "entire project" scope. Open the Scenes that use them and go back in the "loaded Scenes" scope.
- The old `Assets/Radial/Generated.manifest.json` used by earlier versions is read only during the first migration. Omni neither rewrites nor deletes this file.

### Version control

Put all of `Assets/Radial`, including the `.meta` files, under version control.

- Scenes and Prefabs refer to managed Materials and diagnostic Materials by GUID. A Scene also refers to bake data by GUID. Without them, the references break.
- The GUIDs of managed Materials and diagnostic Materials are computed from the GUID of the original Material. If the files are missing, Omni recreates them with the same GUIDs at a switch and before a build that uses logarithmic rendering, so the references come back. However, edits you made yourself to a copy of a built-in or package Material are lost if the file is missing.
- Converted Shaders and sidecars can be regenerated. Their GUIDs are computed from the GUID of the original Asset, so they stay the same. The GUIDs of bake records depend on `Generated.manifest.json`. It is safer to keep generated items from the same point in time as the Scenes.
- You do not need to commit the diagnostic results in `Diagnostics/`.

### If you delete it

If you delete `Assets/Radial`, the references in Materials, Scenes, and Prefabs that used the generated items break. Converted Shaders are recreated with the same GUIDs when you switch to logarithmic rendering. For managed Materials and diagnostic Materials, Omni finds the original Materials from the references that remain in Scenes and Prefabs, and recreates the files with the same GUIDs at a switch and before a build that uses logarithmic rendering. Even after you delete `Assets/Radial`, "Standard Rendering" returns both the Shaders and the references. For bake records, the same GUIDs are restored when they are recreated, if `ProjectSettings/Omni/Generated.manifest.json` remains.

## ProjectSettings/Omni/Generated.manifest.json

This file records the paths and GUIDs of the Materials and bake records in `Assets/Radial`, and their correspondence with the original Assets. The GUIDs of converted Shaders and HLSL are computed from the GUID of the original Asset, so they are not recorded here. It is not a Unity Asset, so Unity does not import it.

| Item | Details |
| --- | --- |
| Written by | The processes that create generated items (creating Materials, baking, preparing Scene BRG, and so on) |
| Contents | JSON. `version`, and for each generated item, `path`, `guid`, and the original Asset's `sourceGuid`, `sourceLocalId`, and `sourceName` |
| How it is used | When regenerating a generated item, the recorded GUID is used, so it is recreated with the same GUID |
| Version control | Commit |

If saving fails, the top of the Omni Manager shows a notice that the save is pending, along with a retry button ("Retry manifest save"). If the record of a new generated item cannot be saved, that conversion is not treated as successful.

## ProjectSettings/Omni/RenderingMode.json

This file records the rendering mode you chose when switching between standard and logarithmic rendering.

| Item | Details |
| --- | --- |
| Written by | Completion of a switch |
| Contents | JSON. `{ "mode": "Logarithmic" }` or `{ "mode": "Standard" }` |
| How it is used | While `Logarithmic` is set, RadialCamera is added automatically to the target Camera when a Scene is opened, when Play starts, and when a Player is built |
| When the file is missing | Treated as a state where nothing is recorded (not set) |
| Version control | Commit. Without it, RadialCamera is not added automatically in other environments |

A RadialCamera that was added automatically is not written to the Scene file, even if you save the Scene.

## ProjectSettings/OmniEditorSettings.asset

These are the Omni Editor settings shared across the project. Omni saves them when you change a setting.

| Item | Details |
| --- | --- |
| Contents | Display language, default values for the Scene View (Near and Far, grid, flying speed, approach operation, the reference for right-button look-around, and so on) |
| Version control | Commit if the team uses the same settings. It also contains personal preferences such as movement speed |

For the settings screen, see the Overlay section of [Menus and shortcuts](editor-menus-and-shortcuts.md).

## Assets/Settings/Omni

These are Assets that record the results that a person has checked during the conversion of your own Shaders and Shader Graphs. Omni creates them when they are needed.

| File | Contents |
| --- | --- |
| `OmniCustomShaderConversionConfirmations.asset` | Records of "confirmed" for your own Shaders, and of approving a machine detection as a false positive |
| `OmniRadialGraphWarningAcknowledgements.asset` | Records of Shader Graphs with line-of-sight warnings during conversion that a person has checked and marked as "confirmed" |

Both are shared through version control. Please commit them. If you do not, other people will have to repeat the same checks.

## UserSettings/Omni/AiConversion

This is the work record when you ask AI to convert a Shader from the Omni Manager. `UserSettings` is the place for personal settings, so do not put it under version control.

| Location | Contents |
| --- | --- |
| `<GUID of the original Shader>/request.json` | Record of the request |
| `<GUID of the original Shader>/judge.json` | Result of the machine judgement |
| `<GUID of the original Shader>/result.json` | Result written by the AI |
| `<GUID of the original Shader>/snapshots/<count>/` | Copies of the files at the time of the request |

"Restore from snapshot" uses these copies ([Ask AI to convert a Shader](../../04_DeveloperGuide/ai-shader-conversion.md)).

## Logs

The results of verification Scenes are saved under `Logs` in the project. `Logs` is Unity's log folder, so do not put it under version control.

| Folder | What is created |
| --- | --- |
| `Logs/OmniRenderingRegression/<Run ID>/` | "Capture" from the Verification Hub. Result JSON, JUnit-compatible XML, and images |
| `Logs/OmniVfxModules/<Run ID>/` | Capture and scoring of VFX verification Scenes |
| `Logs/OmniShaderGraphModules/<Run ID>/`, `Logs/OmniShaderGraphSamples/<Run ID>/` | Capture and scoring of Shader Graph verification Scenes |

When you run the Verification Hub in a Player, results are saved to `OmniRenderingRegression` under `Application.persistentDataPath`.

## Library

`Library/OmniVfxCopyVerified.txt` is a record of the logarithmic VFX copies that passed the check. If you delete it, the copies are checked again the next time they are needed. `Library` is Unity's cache, so do not put it under version control.

## Project files that Omni rewrites

In addition to the generated items, Omni rewrites the following project files. Commit all of them to version control as usual.

| File | Process that rewrites it | Contents |
| --- | --- | --- |
| Materials (`.mat`) in `Assets/` | Switching between standard and logarithmic rendering | Changes the Shader of a Material to the logarithmic version, or back, keeping the same `.mat` |
| Scenes, and Assets that refer to Materials (such as Prefabs) | Switching between standard and logarithmic rendering | Replaces references to Materials that cannot be rewritten with managed Materials, and references to Materials that cannot be converted with diagnostic Materials. "Standard Rendering" restores them |
| Scenes | Switching between standard and logarithmic rendering | Adds RadialCamera to the target Camera and enables it (it is disabled in standard rendering). Recorded in Undo |
| Scenes | Baking | Creates a GameObject with RadialBakeBinding and makes it refer to the bake data |
| URP Global Settings Asset | Switching rendering modes | Shader references in the shared resources for camera motion vectors and SSAO |

## Before you remove Omni

At the top of the Omni Manager, switch back to "Standard Rendering", and check that the target Materials have returned to the standard Shaders.

## Source basis

| Content | File | Function or constant |
| --- | --- | --- |
| Paths of generated items | `Assets/Omni/Core/Converter/OmniGeneratedAssetPaths.cs` | `UserDataRoot`, `UserShaderRoot`, `PackagesRoot`, `UserHlslRoot`, `GuidManifestPath`, `LegacyGuidManifestPath`, `ManagedBuiltInMaterialRoot`, `ManagedDiagnosticMaterialRoot` |
| GUID records | `Assets/Omni/Core/Converter/OmniGuidManifest.cs` | `ManifestData`, `Entry` (`path`, `guid`, `sourceGuid`, `sourceLocalId`, `sourceName`) |
| Rendering mode record | `Assets/Omni/Core/Editor/Manager/OmniRenderingModeSettings.cs` | `DefaultPath`, `SetMode` |
| Editor settings | `Assets/Omni/Core/Editor/State/OmniEditorSettings.cs` | `FilePath` attribute |
| Bake | `Assets/Omni/Core/Editor/Manager/RadialBaker.cs`, `Assets/Omni/Core/Runtime/Bake/RadialBakeRegistry.cs` | `AssetPath`, `ResourcesPath` |
| BRG sidecars | `Assets/Omni/Core/Editor/BatchRendering/RadialSceneBrgEditorIntegration.cs` | `GeneratedRoot`, `MaterialsRoot`, `ShadersRoot`, `ManifestPath` |
| Cleaning up generated items whose original was lost | `Assets/Omni/Core/Editor/Manager/RadialOrphanGeneratedAssetSweeper.cs` | Class description (allow-list method) |
| Handling when returning to standard | `Assets/Omni/Core/Converter/OmniMaterialShaderSwitchService.cs` | Branch for `ReferenceScope.ProjectAssets` |
| Names and GUIDs of managed and diagnostic Materials | `Assets/Omni/Core/Converter/OmniMaterialCopies.cs` | `ComputeGuid`, `Write`, `FindMissing` |
| Records of confirmations | `Assets/Omni/Core/Converter/OmniCustomShaderConversionConfirmations.cs`, `OmniRadialGraphWarningAcknowledgements.cs` | `DefaultAssetPath` |
| Records of AI conversion requests | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionStore.cs` | `RelativeBaseDirectory` |
| Record of the VFX copy check | `Assets/Omni/Core/Converter/OmniVfxCopyInspector.cs` | `VerifiedPath` |
| Location and stamp of VFX copies | `Assets/Omni/Core/Converter/OmniVfxCopyLedger.cs` | `GetCopyPath`, `Stamp` |

## Related

- [Menus and shortcuts](editor-menus-and-shortcuts.md)
- [Ask AI to convert a Shader](../../04_DeveloperGuide/ai-shader-conversion.md)
- [User Guide: Omni Manager](../../02_UserGuide/omni-manager.md)
- [Support: Migration](../../Support/Migration/index.md)
