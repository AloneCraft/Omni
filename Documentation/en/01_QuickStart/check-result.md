---
id: quickstart.check-result
status: draft
description: Press Play and check that near and distant objects are visible at the same time. How to compare with standard rendering, and where to look when the result differs.
translationOf: b9522d9d8894ee6b
---
# Check the result

Press Play and check that the nearby sphere and the distant bodies are visible in the Game View at the same time. This page also explains how to compare with standard rendering, and where to look if the result differs from what you expect.

## Prerequisites

- You have completed [Place objects](place-objects.md).
- `Current rendering state` in the Omni Manager is `Logarithmic`.

## Steps

### 1. Press Play and look

1. Press the Play button at the top of the Editor.
2. Look at the Game View.
3. Check that these are visible at the same time.
   - The 2 m sphere 10 m away (`Sphere 10 m`)
   - The hill 10 km away (`Hill 10 km`)
   - The body 1 million km away (`Moon-sized 1 million km`)
   - The body 1 light year away (`Star-sized 1 light year`) and `My Star`, which you placed
4. Stop Play.

The distances range from 10 m to 1 light year, a difference of about 15 orders of magnitude. Logarithmic rendering compresses the distance logarithmically, so everything fits on one screen. The direction does not change, so each body appears at the same position on the screen.

### 2. Compare with standard rendering (optional)

You can switch between standard and logarithmic rendering from the same viewpoint during Play.

1. Stop Play.
2. In the Inspector of `Main Camera`, press `Add Component`, and add `Omni/Radial Camera Toggle`.
3. Press Play.
4. Press the button at the upper left of the screen, or the F8 key, to switch between standard and logarithmic rendering.

- Only the enabling and disabling of `RadialCamera` changes. When it is disabled, the view looks the same as standard rendering.
- A change made during Play is undone when you stop Play. It is not saved to the Scene.
- In a Scene that still has standard Materials, first apply [Switch to logarithmic rendering (convert materials)](switch-to-radial.md). An object with a standard Material is not shown while `RadialCamera` is enabled.

### 3. Check the Console

Before and after Play, check that the Console has no warnings or errors that start with `[Omni]`.

## If the result differs from what you expect

| Symptom | Where to look |
| --- | --- |
| Nothing appears | Is `RadialCamera` enabled? Is the Material the logarithmic version? ([Check that your shaders are supported](supported-shaders.md)) |
| The first Play right after switching stops | Press Play again. If it keeps stopping, regenerate from the `Scene BRG` tab of the Omni Manager |
| Some parts show yellow and black stripes | This is the diagnostic display ([Check that your shaders are supported](supported-shaders.md)) |
| The Scene returns to standard after reopening | `RadialCamera` is a change to the Scene. To keep it, add it by hand and save the Scene |
| Light or shadows do not apply | Set the URP Renderer's Rendering Path to Forward+ ([Initial setup](initial-setup.md)) |

### Check with the Verification Hub

This is a Scene that compares the rendering paths in a project where Omni is installed.

1. In the Project window, open `Packages/com.omni.rendering/Verification/Hub.unity`. The package Scene is read-only, so a confirmation appears. You can open it as it is.
2. Press Play.
3. Switch `Case`, `Preset`, `Execution Path` and `Renderer Request` at the upper left of the screen.
4. Press `Capture` to save the current image and the result as JSON.

`Unsupported` in the Hub shows a path that cannot be checked in that environment. It is not a bug. You can ignore `Unsupported` for features you do not use. For details, see [Verification Hub](../02_UserGuide/verification-hub.md).

### If the problem remains

See [Troubleshooting](../Support/Troubleshooting/index.md). The steps for capturing and reporting a rendering problem are in `Documentation/IssueReporting.md` in the package.

## Related

- [Next steps](next-steps.md)
- [Verification Hub](../02_UserGuide/verification-hub.md)
- [Troubleshooting](../Support/Troubleshooting/index.md)
- [Known issues](../Support/KnownIssues/index.md)
