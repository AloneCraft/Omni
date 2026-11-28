---
id: support.migration
status: draft
description: Steps for upgrading Omni, and for upgrading Unity and URP. Version 0.1.0 is the first release, so there is no migration between Omni versions yet.
translationOf: e17fe3a872b955d5
---
# Migration guide

This page summarizes the steps for upgrading versions. It describes two cases separately.

- **When you upgrade Omni**: 0.1.0 is the first version, so **no migration between versions applies**.
- **When you upgrade Unity and URP**: There are steps for this.

## When you upgrade Omni

**Not applicable (0.1.0 is the first version).** No upgrade from 0.1.0 to a later version has been done yet. If a change that requires migration appears (for example, a need to regenerate generated files), the steps for each version will be written in this section. The change is also recorded in the changelog (`CHANGELOG.md`).

The following three items are the current specifications, and they are prerequisites when you upgrade.

| Prerequisite | Content |
| --- | --- |
| Generated files are separate from the package itself | The logarithmic versions that Omni creates from the URP Shaders in your project are saved in `Assets/Radial`. This location is separate from the purchased package, so updating the package does not overwrite them. |
| The manifest keeps the GUIDs of generated files | `ProjectSettings/Omni/Generated.manifest.json` records the correspondence between the GUIDs of generated files and the original Assets. In a project where a Scene refers to generated Materials and similar, include this file in version control and backups. Even if you delete the generated folder, the same GUIDs are restored at regeneration as long as the manifest remains. The old `Assets/Radial/Generated.manifest.json` remains as the source for the first migration read, but Omni does not rewrite or delete it. |
| Old generated files are shown as "Needs Regeneration" | In the Shaders tab of the Omni Manager, the state of each generated Shader is shown as one of `Done`, `Omni-Ready`, `Not Generated` or `Needs Regeneration`. `Needs Regeneration` means the generated file no longer matches the output of the current generator. |

## When you upgrade Unity and URP

Omni's conversion rewrites the source text of URP Shaders. If the version of URP, Shader Graph or VFX Graph changes, the places to rewrite may no longer match, and the conversion may stop.

### Check these first

1. Check in the [Compatibility matrix](../Compatibility/index.md) that the version you are upgrading to is within the supported range. The supported range for 0.1.0 is the Unity 6000.6 series, URP 17.6.x, Shader Graph 17.6.x and VFX Graph 17.6.x. The lowest Unity version that the package manifest specifies is 6000.6.0f1, and the version used for development and verification is 6000.6.8f1.
2. **Unity 7.0 (URP 17.7.0) is not supported.** In the developers' check (Unity 7000.0.0a8 and URP 17.7.0, 2026-10-13), 39 of the 66 URP Package Samples Materials (36 Lit, 2 Particles Unlit and 1 fixed-function 3DText) showed the diagnostic display, and SSAO was not applied either.
3. Before you upgrade, commit your work to version control. Include `Assets/Radial` and `ProjectSettings/Omni/Generated.manifest.json`.

### Steps

1. Switch the Unity Editor to the version you are upgrading to, and open the project. Depending on the Unity version, the Library may not be readable, and you may be asked to rebuild it. (In development, when a Unity patch version was raised, the message "Corrupted Library Detected" appeared, and the Library was rebuilt.)
2. If the version is outside the supported range, Omni shows a warning.
   - When the Editor starts, a `[Omni]` warning appears in the Console once per Editor start for each combination of versions.
   - While the version is outside the range, the warning keeps appearing in the notification panel of the Omni Manager.
   - The same warning appears just before you switch to logarithmic rendering.
   - **The warning does not stop the conversion.** The conversion is attempted, and if it does not match, it stops (Fail Closed).
3. Open the Omni Manager, and check the state of the generated files in the Shaders tab.
   - The guarantee level of the conversion is shown as one of "Guaranteed", "Validated only" or "Cannot convert". See [Shader conversion](../../02_UserGuide/shader-conversion.md).
   - In the developers' record (2026-11-14), the guarantee row matches exactly only for Unity 6000.6.8f1. For other patch versions, a "Validated only" warning appears, but drawing and the Build do not stop. The guarantee is checked by a fingerprint of the Shader contents. So even with the same version string, if the contents change in a patch version, the result may be "Validated only".
4. Regenerate the files marked `Needs Regeneration` by switching to logarithmic rendering (select "Logarithmic Rendering", press "Review changes", and then apply it).
5. If you use Scene BRG, press "Recheck / regenerate loaded Scene sidecars" in the Scene BRG tab of the Omni Manager.
6. If you use SSAO, check in the "Camera MotionVectors / SSAO" section of the Shaders tab that the Omni version of SSAO is connected. If URP's internal types have changed, it cannot connect and stops (Fail Closed). In that case, follow the guidance in the Console.
7. Check the drawing paths in the [Verification Hub](../../02_UserGuide/verification-hub.md).
8. Make a Player Build, start it, and check it.

### When conversion stops

- In the Console, check the `[OmniShaderGen]` messages to find the places where the conversion rules did not match.
- A Material that cannot be converted does not use an old logarithmic version. It shows the diagnostic display (yellow-and-black stripes with a red X), and the Player Build also stops. See [Nothing shows or nothing changes](../Troubleshooting/not-visible.md).
- If you cannot keep using logarithmic rendering, you can go back to the standard Shaders with "Standard Rendering".
- After that, either return Unity and URP to a version within the supported range, or wait for an Omni version that supports them.

### When the first Play stops

After you upgrade, only the first Play may stop with "BRG sidecar is stale" or "BRG sidecar is incomplete". Press Play again. If it keeps stopping, regenerate in the Scene BRG tab ([Operation and state symptoms](../Troubleshooting/operation-and-state.md)).

## Not yet verified

- There is no mechanism that guarantees several Unity patch versions at the same time. The guarantee row applies to the versions that were verified. Patch versions that are not supported show "Validated only".
- The actual operation of upgrading Omni (such as replacing the package) has not been verified, because 0.1.0 is the first version (not verified).
- How combinations of Omni Core and experimental package (`com.omni.rendering.experimental`) versions are handled has not been verified (not verified).

## Related

- [Compatibility matrix](../Compatibility/index.md)
- [Supported environments](../../00_Overview/requirements.md)
- [Shader conversion](../../02_UserGuide/shader-conversion.md)
- [Omni Manager Shaders](../../02_UserGuide/omni-manager-shaders.md)
- [Omni Manager Scene BRG](../../02_UserGuide/omni-manager-scene-brg.md)
- [Build](../../02_UserGuide/build.md)
- [Known issues](../KnownIssues/index.md)
- [Troubleshooting](../Troubleshooting/index.md)
