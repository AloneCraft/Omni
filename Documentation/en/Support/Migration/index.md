---
id: support.migration
status: draft
description: Update an existing Timeline project and verify an upgrade of Unity and URP.
translationOf: ba85979d188caf4b
---
# Migration guide

## When you upgrade Omni

Projects using Timeline tracks from the previous Core need the matching Omni Timeline package. Follow [Install](../../01_QuickStart/install.md) to resolve Core and the integration together. Use the following checks for generated shaders.

Before you upgrade, we recommend that you switch back to Standard Rendering and save, and then switch to logarithmic again after the upgrade. If Materials still use logarithmic Shaders created by the previous version, switching to a [URP profile](../../05_TechnicalReference/shader-conversion.md) may stop. If it stops, Omni shows the name of what uses them.

| Prerequisite | Content |
| --- | --- |
| Generated files are separate from the package itself | The bundled logarithmic versions of the standard URP Shaders, and the versions converted from your own Shaders, are saved in `Assets/Radial`. This location is separate from the purchased package, so updating the package does not overwrite them. |
| The GUIDs of generated files are computed | The GUIDs of converted Shaders, Material copies, and bake data are computed from the GUID of the original Asset or Scene. They stay the same when you delete `Assets/Radial` and create the files again. Bake data from before that is named after the Scene is used as it is, with its GUID unchanged |
| Old generated files are shown as "Logarithmic version needs updating" | In the Shaders tab of the Omni Manager, the state of each generated Shader is shown as one of `Exists`, `Native`, `Created on switch` or `Logarithmic version needs updating`. `Logarithmic version needs updating` means the generated file no longer matches the output of the current generator. |

### Moving from the earlier 0.1.0 released on GitHub

The earlier 0.1.0 released on GitHub used the package name `com.omni.rendering` and required Unity 6000.6. The current package, `com.alonecraft.omni`, has a different name, so it does not replace the old one automatically.

1. In the original Unity version, choose the project-wide scope under "Target scope", apply Standard Rendering, and save. This step is required for a project that was switched to logarithmic rendering with the earlier version.
2. Put the project under version control or make a backup.
3. Remove `com.omni.rendering` in Package Manager.
4. Open the project in the supported Unity version, and install the current version by following [Install](../../01_QuickStart/install.md).
5. Switch to Logarithmic Rendering again.

This migration has not been tested from start to finish (not verified). Always work on a copy or a project that has a backup.

## When you upgrade Unity and URP

Omni's conversion rewrites the source text of URP Shaders. If the version of URP, Shader Graph or VFX Graph changes, the places to rewrite may no longer match, and the conversion may stop.

### Check these first

1. Check in the [Compatibility matrix](../Compatibility/index.md) that the version you are upgrading to is within the supported range. The supported range for 0.1.0 is the Unity 6000.7 series, URP 17.7.x, Shader Graph 17.7.x and VFX Graph 17.7.x. The lowest Unity version that the package manifest specifies is 6000.7.1f1, which is also the version used for development and verification. To switch to logarithmic rendering, the versions and contents of Unity and URP must match a bundled converter. The only converter now is for 6000.7.1f1 with URP 17.7.0.
2. **Unity 7.0 is not supported.** In the developers' check (Unity 7000.0.0a8 and URP 17.7.0, 2026-10-13), 39 of the 66 URP Package Samples Materials (36 Lit, 2 Particles Unlit and 1 fixed-function 3DText) showed the diagnostic display, and SSAO was not applied either.
3. Before you upgrade, commit your work to version control. Include `Assets/Radial`.

### Steps

1. Switch the Unity Editor to the version you are upgrading to, and open the project. Depending on the Unity version, the Library may not be readable, and you may be asked to rebuild it. (In development, when a Unity patch version was raised, the message "Corrupted Library Detected" appeared, and the Library was rebuilt.)
2. If the version is outside the supported range, Omni shows a warning.
   - When the Editor starts, a `[Omni]` warning appears in the Console once per Editor start for each combination of versions.
   - While the version is outside the range, the warning keeps appearing in the notification panel of the Omni Manager.
   - The same warning appears just before you switch to logarithmic rendering.
   - **On a version with no matching converter, neither the switch to logarithmic rendering nor a build that uses it starts.** This version of Omni has a converter only for Unity 6000.7.1f1 with URP 17.7.0. You can keep using Standard Rendering.
3. Open the Omni Manager, and check the state of the generated files in the Shaders tab.
   - The guarantee level of the conversion appears in the notifications at the top and in `[OmniConversion]` in the Console, as one of "Guaranteed", "Validated only" or "Cannot convert". See [Shader conversion](../../02_UserGuide/shader-conversion.md).
   - The guarantee rows were made only with Unity 6000.7.1f1 and URP 17.7.0 (2026-12-28). The guarantee is checked by a fingerprint of the Shader contents. Even in an environment with a matching converter, items whose contents differ from the verified ones become "Validated only". In that case, drawing and the build do not stop.
4. Regenerate the files marked `Logarithmic version needs updating` by switching to logarithmic rendering (in "Switch to", choose "Logarithmic Rendering", press "Apply", and apply it from the confirmation window).
5. If you use Scene BRG, press "Check open Scenes and rebuild batched-rendering Materials when needed" in the Batched rendering (BRG) tab of the Omni Manager.
6. Switching to Logarithmic Rendering connects the Omni version of SSAO automatically. If it needs attention, check the notification at the top of Omni Manager.
7. Compare Standard and Logarithmic Rendering in the [Quick Start Scene](../../01_QuickStart/sample-scene.md) and in your own Scenes.
8. Make a Player Build, start it, and check it.

### When conversion stops

- In the Console, check the `[OmniShaderGen]` messages to find the places where the conversion rules did not match.
- A Material that cannot be converted does not use an old logarithmic version. It shows the diagnostic display (yellow-and-black stripes with a red X), and the Player Build also stops. See [Nothing shows or nothing changes](../Troubleshooting/not-visible.md).
- If you cannot keep using logarithmic rendering, you can go back to the standard Shaders with "Standard Rendering".
- After that, either return Unity and URP to a version within the supported range, or wait for an Omni version that supports them.

### When the first Play stops

After you upgrade, only the first Play may stop with "BRG sidecar is stale" or "BRG sidecar is incomplete". Press Play again. If it keeps stopping, regenerate in the Batched rendering (BRG) tab ([Operation and state symptoms](../Troubleshooting/operation-and-state.md)).

## Not yet verified

- There is no mechanism that guarantees several Unity patch versions at the same time. The guarantee row applies to the versions that were verified. On patch versions with no matching converter, the switch to logarithmic rendering does not start.
- The actual operation of upgrading Omni (such as replacing the package) has not been verified (not verified).
- How combinations of Omni Core and experimental package (`com.alonecraft.omni.experimental`) versions are handled has not been verified (not verified).

## Related

- [Compatibility matrix](../Compatibility/index.md)
- [Supported environments](../../00_Overview/requirements.md)
- [Shader conversion](../../02_UserGuide/shader-conversion.md)
- [Omni Manager Shaders](../../02_UserGuide/omni-manager-shaders.md)
- [Omni Manager Scene BRG](../../02_UserGuide/omni-manager-scene-brg.md)
- [Build](../../02_UserGuide/build.md)
- [Known issues](../KnownIssues/index.md)
- [Troubleshooting](../Troubleshooting/index.md)
