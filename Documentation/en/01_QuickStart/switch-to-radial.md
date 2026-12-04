---
id: quickstart.switch-to-radial
status: draft
description: How to choose logarithmic rendering in the Omni Manager, review the changes and apply them, what gets created, and how to return to standard rendering.
translationOf: 9b5942b97d85692a
---
# Switch to logarithmic rendering (convert materials)

Choose the rendering mode in the Omni Manager, review the changes, and apply them. Omni switches the Materials in the Scene to logarithmic Shaders, and adds a `RadialCamera` to the Camera and enables it.

## Prerequisites

- The Omni Manager is open. See [Open the Omni Manager](omni-manager.md).
- `QuickStart.unity` is open.
- You are not in Play mode.

## Steps

### 1. Press the switch button

`Available now` at the top of the Omni Manager tells whether this project can switch to logarithmic rendering. When Omni cannot settle on one Omni converter, `Switch to Logarithmic Rendering` cannot be pressed, and the cause appears in short. Press `Reasons and fixes` to read in the notifications why you cannot switch and what to do. Standard rendering still works as it is, and Omni does not change any assets.

1. Set `Target scope` in the Omni Manager to `Open Scenes`.
2. Press `Switch to Logarithmic Rendering`.

### 2. Review the changes

The `Review rendering changes` window opens. Read the following.

| Display | Meaning |
| --- | --- |
| `Current: …  →  After applying: …` | The current state, and the state after applying |
| `Switch target` | The name and number of the target Scene |
| `Materials to switch: N` | The number of Materials that will be switched to logarithmic versions |
| `RadialCamera: add to N, enable on M` | The change made to the Cameras |
| `Project-wide rendering settings` | Settings that go into the URP asset. They also apply to other Scenes |
| `Breakdown`, `Detailed diagnostics` | Details, which are collapsed |

Changes to shared Materials and to the project-wide rendering settings also apply to other Scenes that use them. If your project only uses the Quick Start, you can ignore this.

To close the review window, press `Back`.

### 3. Apply

1. The first time you switch, or after an environment change, review the converter setup and press `Apply converter and switch`. With the same environment and converter, press `Apply Logarithmic Rendering`.
2. Wait until the process finishes. During the process, the Omni Manager shows `Processing...`.
3. When it finishes, the `Open Scenes` row changes to `Logarithmic`. If some Materials cannot be converted, it shows `Logarithmic (warnings N)`.

When Omni prepares the converter, it waits for compilation and loading before switching the rendering mode. If the reviewed scope changes in the meantime, review the latest changes.

### 4. Check the Console

After applying, check that the Console has no errors or warnings. If there is a warning that starts with `[Omni]`, read it.

## What gets created

Applying runs the following steps in one sequence.

1. Analyze the Cameras, Renderers, Terrains, Decals, VFX and Materials.
2. Generate only the Shaders that are needed.
3. Compile the generated files and check the logarithmic rendering contract again.
4. After everything is ready, add `RadialCamera` and enable it, and apply the logarithmic Shaders to the Materials.
5. Check the Cameras, Materials and VFX, and the ledger used for restoring, and then update the completion status.

| Location | Contents |
| --- | --- |
| `Assets/Radial` | Logarithmic Shaders and other files generated from your project's URP |
| `Assets/Radial/Mappings` | Ledger for restoring each Material's Shader to the original |
| `ProjectSettings/Omni/RenderingMode.json` | Record of the chosen rendering mode (`Logarithmic` or `Standard`) |
| `ProjectSettings/Omni/Generated.manifest.json` | GUIDs of the generated files, and their mapping to the original assets |

- Omni does not include logarithmic versions of the standard URP Shaders. They are created from the URP Shaders in your environment.
- `Assets/Radial` is separate from the purchased package. Updating the package does not overwrite it.
- In a project where a Scene refers to Materials that Omni generated, include `ProjectSettings/Omni/Generated.manifest.json` in version control and backups.

## Return to standard rendering

1. Press `Restore Standard Rendering` in the Omni Manager.
2. In the confirmation window, press `Apply Standard Rendering`.

This puts back the original Shaders of the Materials, and disables `RadialCamera`. A `RadialCamera` that you added by hand is not deleted.

## Result

- The `Open Scenes` row is `Logarithmic`.
- The Scene View and the Game View show the nearby spheres and the distant bodies.

To check how it looks, see [Check the result](check-result.md). To check for Materials that could not be converted, see the next page, [Check that your shaders are supported](supported-shaders.md).

## If something goes wrong

- A `RadialCamera` is a change to the Scene. If you reopen the Scene without saving, it is lost. After the switch completes, Omni records the chosen mode. When a Scene is opened, when Play starts, and when you build, Omni adds `RadialCamera` automatically. A `RadialCamera` added automatically is not written out even if you save the Scene. To keep it, add it by hand and save. For details, see [Materials tab](../02_UserGuide/omni-manager-materials.md).
- If the switch stops before it applies, the reason appears in the Omni Manager notifications.
- If conversion does not finish, or nothing appears on screen, see [Troubleshooting](../Support/Troubleshooting/index.md).

## Related

- [Check that your shaders are supported](supported-shaders.md)
- [Managing materials](../02_UserGuide/materials.md)
- [Shader conversion](../02_UserGuide/shader-conversion.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
