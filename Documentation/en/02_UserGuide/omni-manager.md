---
id: guide.omni-manager
status: draft
description: "The layout of the Omni Manager window: switching the rendering mode, the change review screen, the notifications area, the four tabs and the buttons at the top."
translationOf: 2ddaf5d0e7d76f2e
---
# Omni Manager overview

The Omni Manager is a window that handles switching the rendering mode and the state of Materials, Shaders, Scene BRG and baking in one place.

## Purpose

It lets you switch between Standard Rendering and Logarithmic Rendering in one place, after reviewing the changes. The result of a switch, and points that need attention, appear as notifications in the same window.

## When to use it

- When you switch from Standard Rendering to Logarithmic Rendering, or switch back.
- When you check the state of Materials, Shaders and Scene BRG after a switch.
- When a switch has stopped and you want to read the reason.

## Steps

### Open it

You cannot open the Omni Manager from a menu. Open it with the "Omni Manager" checkbox in the Omni Overlay of the Scene View. When you close the window, the checkbox is also cleared. If you cannot see the Overlay, turn on `Show Overlays` and `Omni` in the `Overlays` menu of the Scene View ([Open the Omni Manager](../01_QuickStart/omni-manager.md)).

The minimum size of the window is 600 wide and 400 high.

### Layout of the window

The window is made of the following three parts, from the top.

1. **Rendering mode switch** (the frame at the top left) and the **notifications** area (to its right, or below)
2. **The row of tabs**, and the buttons at its right end
3. **The contents of the tab**

![The Omni Manager window. 1 is the rendering-mode switch at the upper left and the notification area at the upper right, 2 is the row of tabs and the buttons at its right end, and 3 is the contents of the tab (here, the Materials tab).](../../Shared/Images/omni-manager-annotated.png)

### Switch panel

The switch panel has the following rows, from top to bottom. The number of rows does not change with the state.

| Row | Contents |
| --- | --- |
| Available now | Whether this project can switch to logarithmic rendering. "Check again" checks Unity and the packages again |
| Open Scene cameras | The current rendering mode and counts of standard and logarithmic cameras |
| Assets changed by Omni | Assets that Omni changed when switching. How many remain in the whole project. "Show list" opens the list |
| Target | The range to switch. For open Scenes, the active Scene is shown first. The tooltip and confirmation screen list all target Scenes |
| Target Materials | Counts of standard and logarithmic Materials in the selected scope. Hover to see the project-wide exclusions and reasons |
| Switch to | Choose Standard Rendering or Logarithmic Rendering and press "Apply" to review the changes |
| Reason | Explains when "Apply" is unavailable, for example while the material scan is running or when a verification record is missing |
| Auto-add RadialCamera | See "Settings" below |

### Switching

1. In "Target", choose the range to switch.
2. In "Switch to", choose "Logarithmic Rendering" or "Standard Rendering" and press "Apply". The confirmation window opens.
3. Read the contents and press "Apply Logarithmic Rendering" (or "Apply Standard Rendering" when going back to Standard). To cancel, press "Back".

If the target changes while the confirmation window is open, "The changes were updated. Review them before applying." appears. Press "Review latest changes", look again, and then apply.

### The confirmation window

The "Review rendering changes" window shows the following.

| Section | Contents |
| --- | --- |
| Current → After applying | The current rendering state and the rendering state after applying |
| Switch target | The number of Materials to switch, and the number of Cameras where RadialCamera is added, enabled or disabled |
| Project-wide rendering settings | RadialCamera automation and screen-space shadows, as applicable to the project |
| Breakdown | The contents for each target |
| Detailed diagnostics | The detailed reasons for Materials that cannot be converted, and so on |

A change to a shared Material also affects the other Scenes that use the same Material.

When you press Apply, the following processes run in sequence.

1. Inspect Cameras, Renderers, Terrains, Decals, VFX and Materials.
2. Create only the custom Shaders that are needed. Make the logarithmic copies of VFX, and rebuild those that are out of date.
3. Check the compilation of what was created, and the logarithmic rendering contract.
4. After everything is ready, add and enable RadialCamera, and assign the logarithmic Shaders to the Materials.
5. Check Cameras, Materials, VFX and the restore records once more, and finish.

### Current rendering state in the confirmation window

| Display | Meaning |
| --- | --- |
| Processing... | In the middle of a switch |
| Scanning... | Inspecting the targets |
| Standard | All targets are Standard |
| Radial | All targets are logarithmic, and all target Cameras have an enabled RadialCamera |
| Logarithmic (warnings N) | N Materials cannot be converted and are shown with the diagnostic display. The rest are logarithmic |
| Mixed rendering (only part has been switched) | Standard and logarithmic are mixed, or a Camera does not meet the conditions |
| No switch targets | There is no Camera, Material or VFX to target |

"Logarithmic" is shown only when the actual state is checked after a switch has finished. Choosing a switch is not counted as success.

### When you cannot switch to logarithmic rendering

"Available now" shows one of the following.

| Display | Meaning |
| --- | --- |
| Logarithmic rendering is available. | The Omni converter has been confirmed in the same environment. The confirmation window shows only this switch's targets |
| Logarithmic rendering is available. The first switch asks you to confirm the Omni converter. | The first switch. The confirmation window shows a converter section and a section for this switch's targets |
| Unity or URP changed. … | The environment changed since the last confirmation. Confirm the converter again |
| A short cause (for example, URP … is not verified) | Omni cannot settle on one Omni converter. The causes are in the next table |
| Preparing the Omni converter. … | The converter is being compiled and checked. Assets are not changed until it finishes |

When you cannot switch, the "Available now" row shows the cause in short, with a "Reasons and fixes" button. Pressing it scrolls the notifications to that item. The notification says what happened, why, and what to do, in that order. When a version differs, the value Omni verified and the value in this project appear side by side.

| Short text | Cause | What to do |
| --- | --- | --- |
| Unity … is not verified | Omni has not verified this Unity version yet | Use the verified Unity version, or wait for an Omni version that supports it |
| URP … is not verified | The URP version differs from the verified one | Set URP to the verified version in Package Manager. "Open Package Manager" in the notification opens it |
| URP contents differ from the verified ones | The version is the same, but the URP contents differ. It was edited or copied into the project | Restore the package and install it again from Package Manager |
| … is not verified, … contents differ from the verified ones | A related package, such as Shader Graph, differs in version or contents | Set it to the verified version in Package Manager, or restore it |
| URP is not installed, … is not installed | A package used for verification is missing | Add it in Package Manager |
| Not verified in this exact environment | The versions and contents match, but there is no rendering verification for this Unity build | Use the Unity build Omni verified, or wait for an Omni update |
| Meets an unsupported condition | The project meets a condition Omni does not support | Change that setting, or keep using standard rendering |
| No Omni compatibility list, Cannot read the compatibility list, Omni differs from its compatibility list | The Omni installation is incomplete or damaged | Reinstall Omni |
| Possible Omni bug | More than one converter matches | Copy the status and report it |
| Could not check compatibility | The check failed partway | Press "Check again". If it continues, report it |

You can still choose "Standard Rendering" to restore converted assets, or open "Show list" to inspect the records. Use "Copy" on the notification to include the cause, Unity version, and resolved packages in a support report.

### Assets changed by Omni

Switched Materials are recorded in the ledger in `Assets/Radial/Mappings`. The number of records is not the number of Git changes. If a Material is put back without the ledger, only the record may remain.

"Show list" opens the list. Opening the list changes nothing. The bar at the top has the back arrow on the left, and "Check Git again" and "Restore project-wide to Standard Rendering…" on the right.

| Column | Contents |
| --- | --- |
| Name | The recorded asset. Click to highlight it in the Project window |
| Current state | Still logarithmic, Already restored (record only), Neither (changed by hand), Uses the Omni copy, Asset not found |
| Kind | Material rewritten, Replaced with an Omni copy, Replaced with a diagnostic copy. Rows replaced with a copy do not rewrite the original Material |
| Original → logarithmic | The names of the original Shader and the logarithmic Shader |
| Git | Uncommitted changes, No changes, Not added to Git, Ignored by Git, Cannot check. Without Git, it shows "Cannot check" |

Use these to decide.

- **Commit**: rows that are "Still logarithmic", when you keep logarithmic rendering. Include `ProjectSettings/Omni/Generated.manifest.json` in the same commit.
- **Restore**: when you stop using logarithmic rendering. Use "Restore project-wide to Standard Rendering…", not Git. The target becomes project-wide and the usual confirmation window opens.
- **Hold**: when a row is "Neither" or Git shows "Cannot check". Close with the back arrow at the upper left without changing anything.

Rows that are "Already restored" need neither a commit nor a restore.

### Notifications

In the "Notifications (N)" section, warnings and results appear in order of severity.

When switching to Logarithmic Rendering, Omni updates the shared URP settings. Camera motion vectors describe motion between frames for TAA and motion blur. SSAO uses depth to shade contact areas. A notification appears when a setting needs attention.

- For a custom Shader, the notification shows its name and location. Choose **Review custom setting** and decide whether to keep it or use **Open settings** to restore the URP default. Choose **Check again** after restoring the setting.
- If Omni fails to prepare or connect a Shader, **Report Issue** previews the feature, failed step, diagnostic details, and versions of Unity, URP, and Omni. When the setting blocks **Apply**, the link beside it opens the relevant notice.
- Player builds containing a RadialCamera validate the shared settings required by Omni.

- With "Copy" on each row, you can copy the contents and details of that row. With "Copy all", you can copy everything at once.
- You can read long details by opening "Details".
- Some rows have a button, such as "Open Shaders tab", "Open Batched rendering tab", "Open Package Manager" or "Open Known Behaviours".
- When there are no notifications, "No notifications" appears. The position of the tabs below does not move whether or not there are notifications.

The main notifications are as follows.

| Notification | Meaning |
| --- | --- |
| Switched to logarithmic rendering. Materials that cannot be converted are shown with the diagnostic Shader | The switch finished, but Materials that cannot be converted are shown with the diagnostic display |
| Rendering switch did not start | It stopped before starting. Nothing has changed |
| Rendering switch did not complete at … | It failed partway. The stage and the reason are shown |
| Scene BRG setup failed at … | Scene BRG setup failed. See the [Batched rendering tab](omni-manager-scene-brg.md) |
| Cannot switch to logarithmic rendering. Why: … | Why you cannot switch to logarithmic rendering, and what to do. "Details" holds the environment that was checked |
| AI requests pending: N / Converted, not confirmed: N | The number of requests to convert your own Shaders with AI. Handled in the [Shaders tab](omni-manager-shaders.md) |
| Orphaned generated assets: moved to trash N / kept (referenced) N / … | The result of cleaning up generated assets whose original Shader or Material was deleted |

When the Unity or URP version is newer than the range Omni has verified, "Omni has not been verified for the installed Unity / package versions." appears. The display of the conversion guarantee is in [Managing shaders](shaders.md).

## Settings

### Top

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Target | The range to switch | Open Scenes | Open Scenes, Project-wide (writable Assets) |
| Auto-add RadialCamera (opened Scenes / Play / Build) | While Logarithmic Rendering is recorded, adds RadialCamera to Cameras and enables it automatically when you open a Scene, play, or build | On automatically when the switch finishes | On, off |

The two values of "Target" are as follows.

- **Open Scenes**: The Materials and Cameras of the loaded Scenes, including inactive objects. It does not include Preview Scenes, Prefab Stages, or temporary Editor-only objects.
- **Project-wide (writable Assets)**: Independent, writable `.mat` files under `Assets/`. Materials in `Packages/`, Materials inside models, and read-only Materials are counted, with a reason, in the "excluded" number.

### Right of the tabs

| Button | Meaning |
| --- | --- |
| Report Issue | Opens the report window to review comparison images and environment information and send it to Omni support |
| Place Observer Camera | Places in the Scene an observer camera that views the transformed world from another direction. Uses Cinemachine ([Observer camera](observer-camera.md)) |
| Refresh icon | Refreshes the current tab |

When the window is narrow (less than 680 wide), these buttons move to the row below the tabs.

### Buttons that appear depending on the situation

| Button | When it appears |
| --- | --- |
| Recover Materials | When a Material restore that stopped partway remains and the saved contents can be verified |
| Continue Grass conversion | When the switch could not resume automatically. Choose the original scope and review the changes before continuing |
| Restore Grass and standard rendering | After Grass is applied or when restoration stopped partway. Choose the original scope before pressing |

When matching bundled Shaders cover the selected targets, the switch needs no converter C# compilation. If both Grass and the converter need preparation, Unity compiles them together. After your first confirmation, the switch resumes automatically once Unity finishes reloading. If the target scope, open scenes, or converter changes, the switch stops and shows the reason. If application is interrupted, follow the recovery guidance shown in the Manager.

### Tabs

| Tab | Contents |
| --- | --- |
| Materials | The list and state of Materials. [Materials tab](omni-manager-materials.md) |
| Shaders | The list of Shaders, the conversion state, and rendering effects. [Shaders tab](omni-manager-shaders.md) |
| Precompute (Bake) | An optional preparation that makes logarithmic rendering lighter. [Precompute (Bake) tab](omni-manager-bake.md) |
| Batched rendering (BRG) | The setup state of Scene BRG, which draws many objects quickly together. [Batched rendering tab](omni-manager-scene-brg.md) |

## What happens when you change a setting

- When you change "Target", the display of a switch failure disappears, and the lists and states are counted again over the range you chose.
- Turning off "Auto-add RadialCamera" does not remove a RadialCamera that is already attached. Removing it is done by "Restore Standard Rendering".
- The record of Logarithmic Rendering is saved in `ProjectSettings/Omni/RenderingMode.json`.

## Relationship to other features

- The process that creates Shaders in a switch is [Shader conversion](shader-conversion.md).
- The RadialCamera attached to a Camera is explained in [Managing cameras](camera.md).
- The Overlay in the Scene View also has an operation to open the Omni Manager, and a button that guides you to Logarithmic Rendering ([Working in the Scene View](scene-view.md)).

## Notes

- "Apply" is disabled during Play, compilation, Asset updates, and the Material scan. The reason appears below "Switch to".
- After you fix a Material shown with the diagnostic display, bringing the Omni Manager to the front automatically converts again only the ones that were fixed.
- Rendering with DOTS and Entities Graphics is outside Logarithmic Rendering in Omni 0.1. If a loaded Scene has a SubScene, the switch stops with a reason before it touches any Camera or Material.
- While a comparison Scene (the comparison Scene of Verification) is open, switching "Open Scenes" to Logarithmic stops.

## Related

- [Basic workflow](basic-operations.md)
- [Materials tab](omni-manager-materials.md)
- [Shaders tab](omni-manager-shaders.md)
- [Batched rendering tab](omni-manager-scene-brg.md)
- [Precompute (Bake) tab](omni-manager-bake.md)
- [Quick Start: Switch to logarithmic rendering (convert materials)](../01_QuickStart/switch-to-radial.md)
