---
id: guide.camera
status: draft
description: RadialCamera's logical near, logical far and View Scale, how to read the Inspector diagnostics, switching between Standard and Logarithmic with RadialCameraToggle, cameras to exclude from the switch, and how multiple cameras are handled.
translationOf: 23e21a11dc1cfc90
---
# Managing cameras

In Logarithmic Rendering you attach `RadialCamera` to a Camera. RadialCamera holds how far it draws (the logical near and the logical far), and from these the strength of the mapping (View Scale) is decided.

## Purpose

For each Camera, you decide the range of distance to draw, and how much larger to draw things that are near. This page also explains the Component for comparing Standard and Logarithmic from the same viewpoint during Play.

## When to use it

- When near objects are cut off, or distant objects are not drawn.
- When you want to change the Near of a Camera.
- When you want to compare Standard and Logarithmic during Play or in a Player.
- When you want to keep a Camera that stays standard Unity in the same Scene.

## Steps

### Attach RadialCamera

Normally you do not need to attach it. When you switch to Logarithmic Rendering in the Omni Manager, Omni adds it to the target Cameras and enables it ([Omni Manager overview](omni-manager.md)). When you go back to Standard, it is disabled. A RadialCamera you attached yourself is not deleted.

To attach it from code, use `RadialCamera.GetOrAdd(camera)`. In the Editor, when you delete the Camera, the RadialCamera is deleted with it.

```csharp
using Omni;
using UnityEngine;

Camera camera = Camera.main;
RadialCamera radial = RadialCamera.GetOrAdd(camera);
```

### Change the logical near and the logical far

1. Select the Camera that has a RadialCamera.
2. In "Clipping Planes" in the Inspector, enter "Near" and "Far" in meters.

For Near and Far you can enter expressions as well as numbers (for example `0.3`, `1e3`, `2 * pi`).
Select **Set Logical Far to 93 Billion Light-years** to use that distance for the camera's logical far.
For supported perspective cameras in Logarithmic Rendering, Omni derives the render far from the logical far and View Scale, and includes any greater distance required by lights or auxiliary rendering.

### Compare Standard and Logarithmic (RadialCameraToggle)

1. Attach `Omni/Radial Camera Toggle` (Add Component) to the Camera that has a RadialCamera.
2. Play. Switch between Standard and Logarithmic with the button at the top left of the screen, with a key (F8 by default), or with the API.

Only the enabled and disabled state of the RadialCamera is switched. While it is disabled, Radial Materials are drawn without the mapping, so they look the same as Standard. A change made during Play is reverted when Play ends, and is not saved in the Scene.

```csharp
using Omni;
using UnityEngine;

var toggle = Camera.main.GetComponent<RadialCameraToggle>();
toggle.SetRadialEnabled(false); // draw with Standard rendering
```

### Cameras to exclude from the switch

When you want to keep a Camera that draws as standard Unity, attach `Omni/Radial Switch Excluded Camera` (`RadialSwitchExcludedCamera`) to that Camera. Child Cameras are also excluded from the target. No RadialCamera is attached to this Camera, and it draws as standard Unity. Use it when you compare Standard and Omni side by side in the same Scene. It has no settings.

## Settings

### RadialCamera

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Near | The logical near. How many meters in logical space the near plane of the Camera stands for | The Near of the Camera it is added to (0.3 m by Unity's default) | A positive value. 0 is treated as the Camera's Near, and a negative value as 0.3 m |
| Far | The logical far. Objects farther than this are not drawn | The Logical upper limit (about 3.96×10²⁸ m). When Omni Manager adds the component automatically, it is the Far of the original Camera | A positive value greater than Near. 0 or less is rounded to the default |

- Near and Far are distances in logical space, in m. They are separate values from the Unity Camera's "Clipping Planes" (render space).
- If Far is Near or less, the range to draw is empty. A warning "Far must be greater than Near." appears in the Inspector.

### View Scale (M)

M is not an input field of RadialCamera. It is decided automatically from the Camera's Near and the logical near.

$$
M = \frac{\text{Camera Near}}{\text{logical Near}}
$$

- M is the factor applied to the distance before it is passed to the mapping. The smaller the logical near, the larger M becomes, and the larger near things are drawn.
- Compression starts at a logical distance of about $1/M$.
- Even with M = 1, the mapping is not the identity. The slope near the origin is $M / \ln 2$.
- By default, the Camera's Near is 0.3 m and the logical near is also 0.3 m, so M = 1.

![The upper half of the view frustum seen from the side, comparing the logical near plane with where the hardware near actually clips.](../../Shared/Diagrams/logical-near-and-camera-near.svg)

The mapping formula and the meaning of M are in [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md).

### Inspector diagnostics

The "Diagnostics" of the RadialCamera Inspector is read-only. It shows the values that are actually in effect.

| Setting | Meaning |
| --- | --- |
| Fractional Bits | The number of bits in the fractional part of the fixed point |
| Minimum Fixed-Point Unit | The smallest length that can be represented |
| View Scale (M), log2(View Scale) | M, and its log2 |
| View Scale Source | M = Camera Near ÷ Logical Near |
| Camera Near Clip, Logical Near, Camera Far Clip | The Near and Far of the Camera, and the logical near |
| Logical Distance of Camera Near Clip, Logical Distance of Camera Far Clip | How many meters in logical space the Camera's actual clip planes correspond to. If they differ from the Near and Far you set, clipping happens nearer than the setting |
| Logical Near Clip Plane | The distance of the logical near |
| Safe Render Near (internal) | The render Near that actually enters the projection |
| Clip Method | "Hardware plane matches Logical" (orthographic projection), or "conservative" (perspective projection) |
| Frustum Corner cos | The cosine of the angle between a corner of the view frustum and the line of sight |
| Center Under-clip | The proportion by which the shape in front of the near plane remains slightly at the center of the screen |
| Automatic Render Far (Base) | The mapped logical far with a margin. Additional rendering requirements and projection limits are applied at render time |
| Applied Render Far (Last Frame) | The far used when Omni overrode the projection in the last rendered frame |
| Logical Distance Where Compression Starts (S / M) | The distance where compression starts |
| Active Camera | The target Camera |

#### Center Under-clip

The logarithmic mapping also compresses the very near range, so a single hardware near plane cannot represent the logical near plane exactly. Omni places the hardware near on the safe side so that the corners are not over-clipped. For this reason drawing is never over-clipped, but at the center of the screen the shape slightly in front of the logical near remains. That proportion is the "Center Under-clip". Converted URP Lit and similar shaders clip at the logical near per pixel, so nothing remains with them. With orthographic projection no mapping is applied, so the planes match.

### RadialCameraToggle

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Target | The RadialCamera to switch. If empty, the RadialCamera on the same GameObject | Empty | RadialCamera |
| Show Button | Whether to show a button at the top left of the screen during Play | On | On, off |
| Theme | The UI Toolkit theme of the button | None | ThemeStyleSheet |
| Sorting Order | The order of the button. The larger, the nearer the front | 1000 | Integer |
| Toggle Key | The key that switches each time it is pressed. Appears only when the Input System is present. With `None`, no key is used | F8 | Key |

The button shows "Logarithmic Rendering: ON" or "Logarithmic Rendering: OFF". When there is no target, it shows "RadialCamera not found" and cannot be pressed. The button is created only during Play.

## What happens when you change a setting

- **Make Near smaller.** M becomes larger, and near things are drawn larger. The distance where compression starts becomes nearer.
- **Make Near larger.** M becomes smaller.
- **Make Far smaller.** Objects farther than that are no longer drawn.
- **Disable RadialCamera.** The mapping is not applied, and the view looks the same as Standard.

## Relationship to other features

- **Multiple Cameras.** The logical near, the logical far and the View Scale are kept for each Camera. A projection that was changed temporarily while drawing one Camera returns to that Camera's original value. The state of another Camera is not shared.
- **Observer camera.** No RadialCamera is attached to an observer camera ([Observer camera](observer-camera.md)). The Omni Manager does not attach one either.
- **Scene View.** The Scene View draws by borrowing the RadialCamera settings of the Scene ([Working in the Scene View](scene-view.md)).
- **Orthographic Cameras.** The mapping is always the identity.
- **Logical Transform.** The objects that RadialCamera applies the mapping to are those under a [Logical Transform](logical-transform.md).

## Notes

- An object with a Standard Material placed under a Logical Transform is not shown on the screen of a Camera whose RadialCamera is enabled. Switch to Logarithmic first.
- Whether you reopen the Scene without saving, open another Scene, or build, a RadialCamera that the Omni Manager added automatically is not saved in the Scene. While Logarithmic Rendering is recorded, Omni adds it again when you open, when you play, and when you build.
- Cameras that are not targets of the switch are hidden Cameras that are not saved (such as the internal Camera of the Scene View), the frame Camera of an observer Rig, and Cameras with `RadialSwitchExcludedCamera` attached.
- If the logical near is 0 or less, the mapping does not hold. 0 is drawn as the Camera's Near, and a negative value as 0.3 m.

## Related

- [RadialCamera API](../APIReference/CSharp/Runtime/components/radial-camera.md)
- [RadialCameraToggle API](../APIReference/CSharp/Runtime/components/radial-camera-toggle.md)
- [View Scale, near and far](../05_TechnicalReference/view-scale-and-clipping.md)
- [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md)
- [Observer camera](observer-camera.md)
- [Omni Manager overview](omni-manager.md)
