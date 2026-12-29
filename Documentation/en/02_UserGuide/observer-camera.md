---
id: guide.observer-camera
status: draft
description: What RadialObserverRig is for, how to place it, its layouts and settings, and what to keep in mind. It pulls back from the logarithmically compressed world with another camera. Needs Cinemachine and the Input System.
translationOf: 5fb55a0c67c4e24d
---
# Observer camera

The observer camera is a Rig (a group of cameras) for viewing from the outside the world compressed by Logarithmic Rendering. Without changing the picture the main camera sees, you can check with another camera how that world is compressed and placed.

## Distinguish the observer from the mapping centre

Follow the same objects in the camera and outside views. Directions from the mapping centre are preserved, while the outside view reveals compressed spacing.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="Distinguish the observer from the mapping centre" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/radial-world-explorer/index.html)

## Purpose

In Logarithmic Rendering, distant objects are drawn compressed to near the main camera. The observer camera views that compressed world from outside the main camera. It lets you use the same contract as the "Objective" comparison display of the Scene View with a camera in the Game View or a Player.

## When to use it

- When you want to show people the shape of the compressed world (for example, an overhead view in a demo).
- When you look for distant objects that move strangely over time.
- When you want to check the compressed world from each angle in still images.

## Steps

### Place it

1. Press "Place Observer Camera" at the right of the row of tabs of the Omni Manager.
2. In a project without Cinemachine, a confirmation to install it appears. When you press "Install", the Cinemachine package is added. After the scripts recompile, press "Place Observer Camera" again.
3. A `RadialObserverRig` Prefab is placed in the Scene. If you have a GameObject selected in the Hierarchy, it is placed as its child.

You cannot place it from the "GameObject" menu.

To run the Rig, you need the following.

| Requirement | Version |
| --- | --- |
| Cinemachine (`com.unity.cinemachine`) | 3.0.0 or later. Install it in the project when using observer cameras |
| Input System (`com.unity.inputsystem`) | 1.0.0 or later |
| A main camera with a RadialCamera | It becomes the source to observe |

In an environment without Cinemachine and the Input System, the observer camera Components are not compiled.

### View

When you Play, observation frames appear in a corner of the screen.

- The orbit frame turns slowly and automatically. You can turn it by dragging with the right button over the frame. You can change the distance with the wheel. After a set time since the last operation, it returns to automatic orbiting.
- The fixed frames view from set angles (Front, Right, Top, Iso).

While the source RadialCamera is disabled, destroyed or not found, the frames disappear. At the bottom right of the screen it shows that Radial is OFF. When you enable Radial, the frames come back (for example, with F8 of RadialCameraToggle).

### Structure

```text
RadialObserverRig       Rig 本体(登録、レイアウト、枠取り)
 ├─ Focus               すべての枠が共有する注視点
 └─ Slot_*              Orbit / Front / Right / Top / Iso の 5 つの枠
     ├─ Camera          Camera と、Cinemachine の Brain
     └─ VCam            Cinemachine の Virtual Camera と、操作の Component
```

Do not rebuild the Rig's Prefab by hand.

## Settings

### RadialObserverRig

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Source | The RadialCamera to observe. If empty, it looks once every 0.5 seconds for the MainCamera's RadialCamera, or else for a RadialCamera in the Scene | Empty | RadialCamera |
| Distance In Scale | How many times the Radial scale S the distance from the center to the observer camera is. S is currently 1, so it equals the distance in render space | 40 | 5 to 200 |
| Layout | How the frames are arranged | OrbitWipe | OrbitWipe, FixedGrid, Combined |
| Corner | The corner of the screen the frames are placed against | BottomRight | BottomRight, BottomLeft, TopRight, TopLeft |
| Orbit Wipe Area | The side of the orbit frame in OrbitWipe. A ratio to the width and height of the screen | 0.3 | 0.05 to 1 |
| Grid Area | The side of the area that FixedGrid and Combined occupy. A ratio to the width and height of the screen | 0.6 | 0.1 to 1. Up to 1 for FixedGrid, up to 0.8 for Combined |
| Base Depth | The basis of `Camera.depth` for the observation frames. Each frame adds its frame number to this value. Make it larger than the depth of the main camera | 10 | A number |
| Include Unwarped Culling Volume | Also includes the ordinary view frustum in the observation culling. The same setting as the comparison display of the Scene View | On | On, off |
| Run In Edit Mode | When on, registers and shows the frames in Edit Mode too | Off | On, off |
| Focus | The point of interest shared by all frames. Make it a direct child of the Rig | Set in the Prefab | Transform |
| Slots | The array of observation frames | Set in the Prefab (five) | An array of RadialObserverSlot |

### Layouts

| Name | Contents | Good for |
| --- | --- | --- |
| OrbitWipe | Places one orbit frame small in a corner of the screen | Looking for anomalies that change over time |
| FixedGrid | Places the four fixed frames large, in 2×2 | Still checks from each angle, image comparison |
| Combined | Places the orbit frame large, and the four fixed frames in a column beside it | Checking from each angle while seeing the whole |

The frames fit inside the screen and do not overlap each other.

### Frames (RadialObserverSlot)

There are five frames in the Prefab.

| Number | Frame | Kind | Yaw | Pitch |
| --- | --- | --- | ---: | ---: |
| 0 | Orbit | Orbit | 0 | 25 |
| 1 | Front | Fixed | 0 | 0 |
| 2 | Right | Fixed | 90 | 0 |
| 3 | Top | Fixed | 0 | 89 |
| 4 | Iso | Fixed | 45 | 35.264 |

The Camera field of view (Field Of View) of a frame is 50 degrees for the orbit frame and 35 degrees for the four fixed frames in the Prefab (5 to 120).

### Controls of the orbit frame (RadialObserverOrbit)

| Setting | Meaning | Default |
| --- | --- | ---: |
| Spin Degrees Per Second | The speed of the automatic orbit (degrees per second). It is not affected by `Time.timeScale` | 12 |
| Resume Delay Seconds | The time (seconds) from the last operation until it returns to the automatic orbit | 3 |
| Drag Degrees Per Pixel | The rotation (degrees) per pixel of right-button drag. It works only while the mouse is inside the frame | 0.2 |
| Zoom Per Scroll Unit | The zoom per notch of the wheel | 0.0015 |

## What happens when you change a setting

- **Make Distance In Scale larger.** The observer camera moves away from the compressed world, and the world looks smaller.
- **Change Layout.** The number and size of the frames change.
- **Turn on Run In Edit Mode.** The frames are shown in Edit Mode too. In Edit Mode they update only when the Editor's player loop runs. To run it every frame, call `EditorApplication.QueuePlayerLoopUpdate`.
- **Distance to the camera.** It is not decided by the position or size of the target. The compressed world has a finite size, so it is viewed from a fixed distance.

## Relationship to other features

- The shape of the compressed world is in [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md). In the "See it in 3D" tool you can see the subjective and the objective side by side.
- The "Objective" mode of the Scene View produces the same view in the Editor without using the Rig ([Working in the Scene View](scene-view.md)).
- The switch does not add a RadialCamera to the Camera of an observer camera frame ([Managing cameras](camera.md)).

## Notes

- Do not attach a RadialCamera to an observer camera. If you do, that camera itself becomes the center, and it cannot see the main camera's compressed world. If one is attached, a warning appears in the Console and the frame is not registered.
- Do not place `Omni.Logical.Transform` under the Rig. Under the Rig is a finite render space with the center as origin, and it has no Logical coordinates.
- You cannot use an orthographic Camera. The mapping is always the identity, and you cannot see the compressed world. The fixed frames are also made with perspective projection.
- The Rig runs only in Play Mode. To run it in Edit Mode, turn on Run In Edit Mode.
- The GPU rendering of the observer camera (whether the target pixels are actually drawn, agreement with the Scene View's Objective, and the problem that Legacy Radial Renderers are visible during Play) has not been checked. This document does not guarantee the rendering result.
- The Cinemachine Virtual Camera is placed on a dedicated output channel for each frame (Channel01 to Channel05). That channel is removed from the other Brains that exist at the moment it is enabled. A Brain created after it is enabled is not affected.

## Related

- [RadialObserverRig API](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md)
- [RadialObserverSlot API](../APIReference/CSharp/Runtime/observer/radial-observer-slot.md)
- [RadialObserverOrbit API](../APIReference/CSharp/Runtime/observer/radial-observer-orbit.md)
- [Omni Manager overview](omni-manager.md)
- [Working in the Scene View](scene-view.md)
