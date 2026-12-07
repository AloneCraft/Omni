---
id: quickstart.initial-setup
status: draft
description: "The settings you need before you start using Omni: set the URP Renderer to Forward+, and check the Graphics API for builds."
translationOf: 24f6628847d1b65c
---
# Initial setup

The only setting you need first is the Rendering Path of the URP Renderer. If you only use the Editor, you do not need any other settings.

## Why the setting is needed

Omni uses a system that draws objects in batches (Scene BRG). If the URP Renderer stays on Forward, this system stops and objects are drawn by the normal Renderer. In that case no wrong lighting appears, but point lights, spotlights and their shadows do not apply to the objects drawn in batches. This is the same behavior as standard Unity.

| Renderer Rendering Path | How Omni handles it |
| --- | --- |
| Forward+ | Recommended. Batch drawing is fast, and all lights can be used |
| Forward | Works. Omni stops Scene BRG and returns to normal drawing |
| Deferred, Deferred+ | Not supported. Building a Player with a Scene that contains a RadialCamera stops |

For details, see [Forward and Forward+](../02_UserGuide/forward-and-forward-plus.md).

## Steps

### 1. Find the URP asset

1. Open `Edit > Project Settings`, and select `Graphics`.
2. Look at the render pipeline asset field. This is the URP asset you checked in [Check your environment](check-environment.md).
3. Click the asset in the field, and the asset is highlighted in the Project window.

| Render Pipeline Asset for the active Quality level | Asset to open |
| --- | --- |
| An asset is assigned | That Quality override → its Renderer Data |
| Empty | The default URP asset in Graphics → its Renderer Data |

### 2. Set the Renderer's Rendering Path to Forward+

1. In the Project window, select the URP asset.
2. In the Inspector, select the Renderer you use (`Universal Renderer Data`) from `Renderer List`.
3. Set `Rendering Path` in the Inspector to `Forward+`.

If you use a different URP asset for each Quality level, set the same value in the asset for each level you use. When you build a Player, the Renderer of every URP asset that the build's Quality level refers to must be Forward or Forward+. A Deferred Renderer in a level you do not use also stops the build.

### 3. Check the Graphics API (only when you build)

See step 4 of [Check your environment](check-environment.md). Use Direct3D 12 for Windows, and WebGPU only for Web.

## Settings you do not need to change

- Omni has no quality profile or quality settings of its own. Adjust quality with the project's URP asset and Quality Settings.
- The SSAO and motion vector settings that Omni needs are set automatically by Omni when you [switch to logarithmic rendering](switch-to-radial.md).

## If something goes wrong

- If Forward is fine for you, you do not need to change anything. The Omni Manager shows a notification with the reason Scene BRG is stopped.
- If nothing appears on screen, lights do not apply, or the build stops, see [Troubleshooting](../Support/Troubleshooting/index.md).

## Related

- [Open the sample scene](sample-scene.md)
- [Forward and Forward+](../02_UserGuide/forward-and-forward-plus.md)
- [Rendering pipeline settings](../02_UserGuide/rendering-pipeline.md)
