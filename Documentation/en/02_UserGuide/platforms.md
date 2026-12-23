---
id: guide.platforms
status: draft
description: How Omni handles each build target and Graphics API (stop or not stop), and the Player Settings needed for Web (WebGPU). The support status table is in the compatibility table.
translationOf: 848250bab9066876
---
# Platform compatibility

Logarithmic rendering shaders need Shader Model 4.5 (equivalent to OpenGL ES 3.1). A target that does not support it stops **at the start** of a Player build.

**The support status table (supported, unverified, unsupported) is in the [compatibility table](../Support/Compatibility/index.md).** This page does not repeat the table. It explains how Omni behaves for each target and how to set things up.

## Purpose

To check whether a Logarithmic Rendering Player can be made for your build target, and to know the settings needed.

## When to use

- When you check how a new build target (Web, macOS and so on) is handled before building for it.
- When a build has stopped on an unsupported target.
- When you build for Web (WebGPU).

## How Omni handles each target

This is the behavior when the build of the target has a Scene that contains `RadialCamera`.

| Target | Omni's behavior |
| --- | --- |
| A verified target ("supported" in the compatibility table) | Can be built |
| An unverified target ("unverified" in the compatibility table) | The build is not stopped. Operation has not been checked |
| Mobile (Android, iOS), tvOS, visionOS | The build stops |
| WebGL 2 (Auto Graphics API is enabled, or something other than WebGPU is included) | The build stops |
| The Graphics APIs include OpenGL ES 3.0 | The build stops |
| On macOS, the Graphics APIs include OpenGL | The build stops (use Metal) |

For which target is in which state, see "Build targets and Graphics APIs" in the [compatibility table](../Support/Compatibility/index.md).

The Console message when it stops contains the target and how to fix it. For mobile, for example, it says "Omni 0.1 does not support logarithmic rendering on ...". The list of messages is in [Build](build.md).

## Steps

### Build for Web (WebGPU)

1. In Build Settings, set the build target to Web.
2. Open Project Settings > Player > Web > Other Settings.
3. Clear **Auto Graphics API**.
4. Make the Graphics APIs list **WebGPU only**. Remove WebGL 2 from the list.
5. Build.

If Auto Graphics API stays enabled, or something other than WebGPU remains in the list, the build stops with the message "Omni Radial shaders require Shader Model 4.5, which WebGL 2 cannot run".

To run WebGPU, you need a browser that supports WebGPU (Chrome, Edge and so on).

### Build for macOS

The Graphics API uses Metal. If you include OpenGL for macOS, the build stops. Metal is unverified.

### Build for Windows

Direct3D 12 is the accepted path. Direct3D 11 is not supported (the build is not stopped).

## Settings

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Auto Graphics API (Player Settings) | Chooses the target's Graphics API automatically | The default for each platform | Enabled / disabled (disable it for Web) |
| Graphics APIs (Player Settings) | The Graphics APIs included in the build | The default for each platform | Web: WebGPU only. macOS: Metal. Do not include OpenGL ES 3.0 |

## Result of changing the settings

- On Web, clearing Auto Graphics API and leaving only WebGPU passes the build check.
- Adding OpenGL ES 3.0, or OpenGL for macOS, to the Graphics APIs stops the build.

## Relation to other features

- For the build procedure and the conditions under which it stops, see [Build](build.md).
- For the Rendering Path, see [Forward and Forward+](forward-and-forward-plus.md); for URP settings, [Render pipeline settings](rendering-pipeline.md).
- The correspondence of Unity and URP versions is in the [compatibility table](../Support/Compatibility/index.md).

## Notes

- The main verification environment is the Windows Editor and Player.
- Web acceptance was done with the demo. Acceptance of the product's integrated rendering regression on WebGPU has not been done since the move to Unity 6.6 (a development record).
- Even if a build passes on an unverified target, operation is not guaranteed.
- This page does not promise plans to widen the supported environments.

## Related

- [Compatibility table](../Support/Compatibility/index.md)
- [Build](build.md)
- [Build and environment symptoms](../Support/Troubleshooting/build-and-platform.md)
- [Limitations](limitations.md)
