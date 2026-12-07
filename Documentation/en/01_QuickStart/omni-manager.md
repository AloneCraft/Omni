---
id: quickstart.omni-manager
status: draft
description: How to open the Omni Manager from the Omni Overlay in the Scene View, and how to show the Overlay when it is hidden.
translationOf: 5fc1e754bf732e00
---
# Open the Omni Manager

The Omni Manager is the window that gathers Omni's settings in one place. You also switch to logarithmic rendering here. You cannot open it from a menu. Open it with the checkbox on the Omni Overlay in the Scene View.

## Steps

### 1. Find the Overlay with the guide box

When you open `QuickStart.unity`, the guide box appears at the lower left of the Scene View.

1. Click "Show me the Omni overlay" in the guide box.
2. In the Scene View, the Omni Overlay is outlined.

### 2. Open the Omni Manager

1. Find the Omni Overlay in the Scene View. The title of the Overlay is `Omni`.
2. Turn on the `Omni Manager` checkbox in the Overlay.
3. The `Omni Manager` window opens.

The checkbox and the window are linked. If you close the window, the checkbox is turned off too.

![The Omni Overlay in the Scene View. From the top: the RMB rotation reference, the RadialCamera field (a note that standard rendering is in use, and a button to switch the whole project to logarithmic rendering), the Omni Manager checkbox, and the position and angle fields.](../../Shared/Images/scene-view-omni-overlay.png)

## If the Overlay is not visible

1. Open the `Overlays` menu in the Scene View.
2. Turn on `Show Overlays`.
3. Turn on `Omni` in the list.

After you close the guide box, you can still show `Omni` from the same `Overlays` menu.

## What you see when the window opens

![Omni Manager with QuickStart loaded. The buttons to switch to logarithmic rendering and restore standard rendering are at the upper left. Notifications are at the upper right. The Materials tab lists four standard Materials.](../../Shared/Images/omni-manager-first-open.png)

Captured in Unity 6000.6.8f1 with URP 17.6.0. The capture environment lacked a validation record, so the switch button is disabled in the image. Check Available now and Notifications for the status in your own project.

The rendering mode switch is at the top of the window.

| Item | Meaning |
| --- | --- |
| Rendering switch | The heading of the switch area |
| Available now | Whether this project can switch to logarithmic rendering. `Check again` checks it again |
| Open Scenes | The current state of the target scope. One of `Standard`, `Logarithmic`, `Logarithmic (warnings N)` or `Mixed rendering` (only some objects have been switched). The row name changes when the target is project-wide |
| Assets changed by Omni | Assets that Omni changed when switching. How many remain in the whole project. This is not the number of Git changes. `Show list` opens the list |
| Target scope | The range to switch. Choose `Open Scenes` or `Project-wide (writable Assets)` |
| Switch to Logarithmic Rendering / Restore Standard Rendering | Opens a window that shows the changes before you switch. When a button cannot be pressed, the reason appears in the row just below |

- At the top right or at the bottom of the window, there is a `Notifications (N)` area. Warnings and the results of switching appear here. When you cannot switch to logarithmic rendering, the detailed reason also appears here.
- The tabs at the bottom are `Materials`, `Shaders`, `Precompute (Bake)` and `Batched rendering (BRG)`.
- This Quick Start uses only the switch at the top and the `Materials` tab. For the other tabs, see [Omni Manager](../02_UserGuide/omni-manager.md).

`QuickStart.unity` is saved in the standard rendering state. You can leave the target as `Open Scenes`.

## If something goes wrong

- If nothing opens when you turn on the `Omni Manager` checkbox, check the Console for errors.
- The Omni Manager does not accept a switch during Play mode (`Cannot switch during Play Mode`). Stop Play before you use it.

## Related

- [Switch to logarithmic rendering (convert materials)](switch-to-radial.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
- [Scene View operations](../02_UserGuide/scene-view.md)
