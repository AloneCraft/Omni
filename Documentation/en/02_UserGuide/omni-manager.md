---
id: guide.omni-manager
status: draft
description: "The layout of the Omni Manager window: switching the rendering mode, the change review screen, the notifications area, the four tabs and the buttons at the top."
translationOf: 4189e4126feb2105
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

### Switching

1. In "Target", choose the range to switch.
2. In "Desired rendering mode", choose "Standard Rendering" or "Logarithmic Rendering".
3. Press "Review changes". The confirmation window opens.
4. Read the contents and press "Apply Logarithmic Rendering" (or "Apply Standard Rendering" when going back to Standard). To cancel, press "Back".

If the target changes while the confirmation window is open, "The changes were updated. Review them before applying." appears. Press "Review latest changes", look again, and then apply.

### The confirmation window

The "Review rendering changes" window shows the following.

| Section | Contents |
| --- | --- |
| Current → After applying | The current rendering state and the rendering state after applying |
| Switch target | The number of Materials to switch, and the number of Cameras where RadialCamera is added, enabled or disabled |
| Project-wide rendering settings | Settings marked "These settings also affect other Scenes in the project." The automatic RadialCamera setup, and the rendering effects (camera motion, contact shading, screen-space shadows) |
| Breakdown | The contents for each target |
| Detailed diagnostics | The detailed reasons for Materials that cannot be converted, and so on |

A change to a shared Material also affects the other Scenes that use the same Material.

When you press Apply, the following processes run in sequence.

1. Inspect Cameras, Renderers, Terrains, Decals, VFX and Materials.
2. Create only the custom Shaders that are needed. Re-import VFX that have no patch.
3. Check the compilation of what was created, and the logarithmic rendering contract.
4. After everything is ready, add and enable RadialCamera, and assign the logarithmic Shaders to the Materials.
5. Check Cameras, Materials, VFX and the restore records once more, and finish.

### Current rendering state

| Display | Meaning |
| --- | --- |
| Processing... | In the middle of a switch |
| Scanning... | Inspecting the targets |
| Standard | All targets are Standard |
| Radial | All targets are logarithmic, and all target Cameras have an enabled RadialCamera |
| Logarithmic (warnings N) | N Materials cannot be converted and are shown with the diagnostic display. The rest are logarithmic |
| Mixed rendering (only part has been switched) | Standard and logarithmic are mixed, or a Camera does not meet the conditions |
| No switch targets | There is no Camera, Material or VFX to target |

"Radial" is shown only when the actual state is checked after a switch has finished. Choosing a switch is not counted as success.

### Notifications

In the "Notifications (N)" section, warnings and results appear in order of severity.

- With "Copy" on each row, you can copy the contents and details of that row. With "Copy all", you can copy everything at once.
- You can read long details by opening "Details".
- Some rows have a button, such as "Open Shaders tab", "Open Scene BRG tab" or "Open Known Behaviours".
- When there are no notifications, "No notifications" appears. The position of the tabs below does not move whether or not there are notifications.

The main notifications are as follows.

| Notification | Meaning |
| --- | --- |
| Switched to logarithmic rendering. Materials that cannot be converted are shown with the diagnostic Shader | The switch finished, but Materials that cannot be converted are shown with the diagnostic display |
| Rendering switch did not start | It stopped before starting. Nothing has changed |
| Rendering switch did not complete at … | It failed partway. The stage and the reason are shown |
| Scene BRG setup failed at … | Scene BRG setup failed. See the [Scene BRG tab](omni-manager-scene-brg.md) |
| AI requests pending: N / Converted, not confirmed: N | The number of requests to convert your own Shaders with AI. Handled in the [Shaders tab](omni-manager-shaders.md) |
| Orphaned generated assets: moved to trash N / kept (referenced) N / … | The result of cleaning up generated assets whose original Shader or Material was deleted |

When the Unity or URP version is newer than the range Omni has verified, "Omni has not been verified for the installed Unity / package versions." appears. The display of the conversion guarantee is in [Managing shaders](shaders.md).

## Settings

### Top

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Target | The range to switch | Open Scenes | Open Scenes, Project-wide (writable Assets) |
| Desired rendering mode | The mode to switch to | Shown to match the current state (Standard Rendering if all target Materials are Standard, otherwise Logarithmic Rendering) | Standard Rendering, Logarithmic Rendering |
| Auto-add RadialCamera (opened Scenes / Play / Build) | While Logarithmic Rendering is recorded, adds RadialCamera to Cameras and enables it automatically when you open a Scene, play, or build | On automatically when the switch finishes | On, off |

The two values of "Target" are as follows.

- **Open Scenes**: The Materials and Cameras of the loaded Scenes, including inactive objects. It does not include Preview Scenes, Prefab Stages, or temporary Editor-only objects.
- **Project-wide (writable Assets)**: Independent, writable `.mat` files under `Assets/`. Materials in `Packages/`, Materials inside models, and read-only Materials are counted, with a reason, in the "excluded" number.

### Right of the tabs

| Button | Meaning |
| --- | --- |
| Report Issue | Opens a screen for reporting a rendering problem together with a captured image |
| Place Observer Camera | Places in the Scene an observer camera that views the transformed world from another direction. Uses Cinemachine ([Observer camera](observer-camera.md)) |
| Refresh icon | Refreshes the current tab |

When the window is narrow (less than 680 wide), these buttons move to the row below the tabs.

### Buttons that appear depending on the situation

| Button | When it appears |
| --- | --- |
| Recover Materials | When a Material restore that stopped partway remains and the saved contents can be verified |
| Continue Grass conversion, Restore Grass and standard rendering | When the Grass conversion has stopped partway. Choose the range where you started the switch, then press |

### Tabs

| Tab | Contents |
| --- | --- |
| Materials | The list and state of Materials. [Materials tab](omni-manager-materials.md) |
| Shaders | The list of Shaders, the conversion state, and rendering effects. [Shaders tab](omni-manager-shaders.md) |
| Bake Optimization | Optional performance optimization. [Bake tab](omni-manager-bake.md) |
| Scene BRG | The Scene BRG setup state. [Scene BRG tab](omni-manager-scene-brg.md) |

## What happens when you change a setting

- When you change "Target", the display of a switch failure disappears, and the lists and states are counted again over the range you chose.
- Turning off "Auto-add RadialCamera" does not remove a RadialCamera that is already attached. Removing it is done by switching to "Standard Rendering".
- The record of Logarithmic Rendering is saved in `ProjectSettings/Omni/RenderingMode.json`.

## Relationship to other features

- The process that creates Shaders in a switch is [Shader conversion](shader-conversion.md).
- The RadialCamera attached to a Camera is explained in [Managing cameras](camera.md).
- The Overlay in the Scene View also has an operation to open the Omni Manager, and a button that guides you to Logarithmic Rendering ([Working in the Scene View](scene-view.md)).

## Notes

- During Play, during compilation, during an Asset update, and while the list is being inspected, you cannot press "Review changes".
- After you fix a Material shown with the diagnostic display, bringing the Omni Manager to the front automatically converts again only the ones that were fixed.
- Rendering with DOTS and Entities Graphics is outside Logarithmic Rendering in Omni 0.1. If a loaded Scene has a SubScene, the switch stops with a reason before it touches any Camera or Material.
- While a comparison Scene (the comparison Scene of Verification) is open, switching "Open Scenes" to Logarithmic stops.

## Related

- [Basic workflow](basic-operations.md)
- [Materials tab](omni-manager-materials.md)
- [Shaders tab](omni-manager-shaders.md)
- [Scene BRG tab](omni-manager-scene-brg.md)
- [Bake tab](omni-manager-bake.md)
- [Quick Start: Switch to logarithmic rendering (convert materials)](../01_QuickStart/switch-to-radial.md)
