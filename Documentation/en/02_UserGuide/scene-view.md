---
id: guide.scene-view
status: draft
description: "The Omni Overlay in the Scene View: moving and focusing (the F key), selection and Picking, and comparison display of Standard and Logarithmic (objective and subjective, before and after the warp)."
translationOf: d93abadd51bd77b6
---
# Working in the Scene View

Omni adds to the Scene View a viewpoint that moves in Logical coordinates, and a comparison display of Standard and Logarithmic. Each Scene View keeps its own state separately.

## The Omni overlay in Scene View

Look in the overlay for camera and coordinate fields. To pick a scene object, move the pointer off the overlay before clicking.

![The Omni overlay in Scene View](../../Shared/Images/scene-view-omni-overlay.png)

## Purpose

It lets you move around and select huge coordinates and small objects in the Scene View without getting lost. It lets you compare how Standard Rendering and Logarithmic Rendering look, inside the same Scene View.

## When to use it

- When you move the Scene View viewpoint to an object in a distant place.
- When you select small or distant objects by clicking.
- When you compare the world compressed by the logarithm with the world at its true positions.

## Steps

### Open the Overlay

The controls are gathered in the Omni Overlay of the Scene View (titled `Omni`). If you cannot see it, turn on `Show Overlays` in the `Overlays` menu of the Scene View, and turn on `Omni` in the list. When you hide the Overlay, the view returns to the standard display, and operations in progress end. When you show it again, you can continue the operations.

### Move the viewpoint

| Operation | Movement |
| --- | --- |
| F, or a double-click in the Hierarchy | Moves the viewpoint close to the selected object (framing). If you press it again on the same object, it switches alternately between a far distance and a near distance |
| Mouse wheel | Approach and retreat. One step of movement is proportional to the distance. The nearer you are, the finer the movement; the farther, the larger |
| Middle button drag | Pan. The point on the surface you grabbed follows the cursor one to one |
| Alt + left button drag | Orbit around the current point of interest |
| Right button drag | Look around. The basis of rotation is decided by "RMB Rotation Basis" in the Overlay |
| Right button + W, A, S, D, Q, E | Flight |

F moves to the object Unity currently has selected in any of the standard display, the logarithmic display based on the source camera, and the logarithmic display centered on the Scene View itself.

- **When nothing is selected.** Flight is at the same speed as standard Unity (the Speed of the Scene View's Camera settings; change it with right button + wheel). The wheel approaches by a fixed proportion of the distance to the surface under the cursor. When there is nothing under the cursor, it uses the point of interest as the basis.
- **When something is selected.** The flight speed matches the distance to the surface of the selected object. It is slower the nearer you are and faster the farther you are. With right button + wheel you can double or halve it one step at a time. You do not pass through the mesh faces of the selected object. You stop in front of the face, and the rest slides along the face. The reason for stopping appears in the speed gauge.
- **A Scene as large as space.** If you fly with nothing selected, you may not move enough for the coordinates to visibly change. When it takes an hour or more to reach a nearby object, the Overlay shows a hint that selecting an object makes the speed match the distance.
- **Key bindings.** The flight keys follow the `3D Viewport/Fly Mode …` bindings in Unity's Shortcuts. When you hold two opposite keys, you move toward the key pressed last. If you bind `Scene View/FPS Look` to something other than the right button, Unity's standard flight is used.
- **Stop midway.** While flying or looking around, pressing Esc or moving the focus to another window stops you on the spot. Press the right button again to continue.

### Select

Click in the Scene View to select an object. Picking distinguishes `Hit` (it hit something), `Miss` (there was nothing) and `Unavailable` (it could not be judged). Only when you click where there is nothing (`Miss`) is the selection cleared. When it could not be judged (`Unavailable`), or when you click on UI such as the Overlay, the selection is not cleared.

If you click and cannot select, or no outline appears, check the following.

- The Renderer is disabled, the GameObject is inactive, it is hidden in the Scene View, or it is set so that it cannot be selected.
- The Layer is not in the Camera's Culling Mask.
- It is not on Omni's drawing path (a Renderer taken out of the Warp).
- It has no mesh or Material.
- It is an object under a Logical Transform with an invalid value.
- The Material's Shader has no Pass for selection (`ScenePickingPass`).

Some objects can be selected but show no orange outline. These are objects that have no `MeshFilter` (such as `SkinnedMeshRenderer`), meshes with more than 20,000 vertices (they are drawn with a simplified mesh), and text labels. The outline of an Entity appears when you turn on `Selection Outline` in the `Gizmos` menu at the top of the Scene View.

When you place the pointer over an object, the frontmost Renderer is shown with a cyan outline. The selection does not change. While you are moving the viewpoint, the judging is paused.

### Compare Standard and Logarithmic (comparison display)

From "RadialCamera" in the Overlay, choose the source RadialCamera. If you choose "Standard Camera", that Scene View gets the normal display. If you choose a RadialCamera, it gets a logarithmic display that uses its settings. The default when you open a Scene View is chosen from the RadialCameras that are actually drawn, by the same rule as the Game View (the one with the larger `depth`).

The following items appear only while a RadialCamera is chosen.

| Setting | Meaning |
| --- | --- |
| Viewpoint | Objective or Subjective |
| Source Inspector | Opens or closes the Inspector of the source RadialCamera in a separate window. When you close the window with the ×, the check is also cleared |
| Position Sync | Matches the eye position of the Scene View to the source Camera every frame. It also follows during Play. It does not change the direction, so you can look from every direction with the X, Y and Z of the view gizmo |
| Align Rotation | Matches once to the direction and vertical field of view of the current source Camera. When the source is Orthographic, only the direction is matched |
| Before Warp, After Warp | The method of the comparison display. Appears only for Objective |
| Fit Both Sides | Lowers the eye once, keeping the direction, to a position where both Before Warp and After Warp fit. Appears only for Objective |
| Connect Corresponding Points | Connects the corresponding vertices of Before Warp and After Warp with lines. Appears only for Objective |

#### Objective and subjective

- **Objective.** It keeps the position of the source Camera as the center of compression. You view that compressed world from outside, from the viewpoint of this Scene View. Objects After Warp shrink toward the source Camera, and become smaller the farther the eye is.
- **Subjective.** It applies the settings of the source RadialCamera to this Scene View. You see the objects in logical space from the Scene View itself.

#### Before Warp and After Warp

| Setting | Method |
| --- | --- |
| Before Warp | The true position of objects, without the mapping. Choose from None (hidden), Wireframe, and Shading (with shading) |
| After Warp | The look after the mapping is applied. None, Wireframe, Shading |

- If you set both Before Warp and After Warp to None and also turn off "Connect Corresponding Points", the number of comparison targets is 0. The background, the grid, and the gizmos of Cameras and Lights remain.
- The comparison display is a change made only while the Scene View is drawing. It does not change the Renderer's enabled state, the GameObject's active state, or the saved data of the Scene.

### The coordinate fields

The coordinate fields of the Overlay show the Logical position and angles, which are the source of truth. They do not show the values of the Unity Transform (the finite copy). When you enter a value and press Enter, the Camera moves to that position. Enter the position as a finite decimal number or in scientific notation. You can also add a unit (`km`, `au`, `ly` and so on). Note that `1 m` (with a space) is 1 metre and `1m` (without a space) is 1 millimetre ([Place objects](../01_QuickStart/place-objects.md)).

### "Controls and Display" in the Omni Overlay

Open "Controls and Display" in the Omni Overlay to change the detailed settings of the viewpoint operations.

| Setting | Meaning | Default |
| --- | --- | --- |
| Show Safety Boundary Faces | Shows the finite safety boundary of the Scene View as semi-transparent faces in X, Y and Z. For normal editing, leave it off | Off |
| Grid Base (10^n m) | The base size (lower limit) of one grid cell. It thins out in powers of 10 to match the apparent spacing on the screen | 0 (1 m) |
| Flight speed | When nothing is selected, the standard Unity Speed. When something is selected, the speed step (one step is double. Here from -10 to +10) | With nothing selected, Unity's setting. Check the speed step for a selection on the screen |
| Flight Time to Target (s) | When something is selected, makes the speed such that the distance to the surface is covered in about this many seconds | 2.5 seconds |
| Wheel Approach per Notch | When something is selected, the proportion by which one notch shortens the remaining distance to the surface | Shorten by 5% (leave 95%) |
| Invert Look X, Invert Look Y | Inverts the direction of looking around with the right button | Off |
| Reset Grid to Defaults | Returns the display and color of the plane to the defaults | None |

## Settings

### RMB Rotation Basis

The basis of rotation when you look around with the right button.

| Value | Meaning |
| --- | --- |
| World Lock | Uses the world Y axis for horizontal rotation. Near straight up or straight down, to prevent tilt (roll), it switches smoothly to the camera's up direction at the moment you pressed the right button |
| View Lock | Always uses the camera's up direction at the moment you pressed the right button for horizontal rotation |
| Roll Lock | Keeps the tilt at the moment you pressed the right button and changes only the pitch and yaw. The pitch stops at ±89.9° |

The default is World Lock.

## What happens when you change a setting

- If you set the RadialCamera choice to "Standard Camera", that Scene View gets the normal display. It does not affect other Scene Views.
- When you hide the Overlay, the viewpoint position, direction and zoom are kept, and only the screen tilt (roll) is adjusted to the standard Unity up direction.
- When you turn on "Position Sync", the viewpoint position follows the source Camera.

## Relationship to other features

- The source RadialCamera is explained in [Managing cameras](camera.md).
- If Standard Materials remain, the Overlay shows a warning, a "Switch Project to Logarithmic Rendering (Omni Manager)" button, and a "Select Object" button. The former opens the Omni Manager and marks "Project-wide" and "Logarithmic Rendering" with a frame. The switch is not executed until you choose it in the Omni Manager.
- When there is no RadialCamera at all in the loaded Scenes, that Scene is shown with standard drawing.
- The contract of Picking, Hit, Miss and Unavailable is in [Picking and selection](../05_TechnicalReference/picking.md).

## Notes

- Several Scene Views do not share the selection state.
- An object selected in the Scene View is shown in the Hierarchy window you used last. Even a locked Hierarchy window moves its display if it is the one used last.
- Right after you switch Scenes, only when none of the new Scene's objects is on screen and they are far away, it frames once automatically. It does not move automatically in the middle of an input operation.
- In the comparison display, the objects that can be shown at the same time with Standard shading (Shading) are up to 256, nearest first. This is because showing thousands at once stops the GPU. For what was cut off, the Overlay shows "N items are not rendered due to the load limit".
- The lines connecting corresponding points are limited to a number that can be read. At most 12 per object (96 while selected), and up to 1,500 per frame.
- A feature that shows the reason in the Scene View when a click does nothing does not exist yet. Check the cause with the list above.

## Related

- [Managing cameras](camera.md)
- [Logical Transform](logical-transform.md)
- [Omni Manager overview](omni-manager.md)
- [Observer camera](observer-camera.md)
- [Picking and selection](../05_TechnicalReference/picking.md)
