---
id: support.troubleshooting-build
status: draft
description: The causes and fixes for a build that stops on an unsupported platform, 2D that does not become logarithmic, and switching that stops when DOTS or Entities Graphics is present.
translationOf: 27e1674bebf27df7
---
# Build and platform symptoms

This page covers symptoms where the build stops, the environment is outside the supported range, or switching stops because of 2D or DOTS. If the build stops because of a Deferred Renderer, see [Rendering and lighting symptoms](rendering-and-lighting.md#using-a-deferreddeferred-renderer-makes-the-build-stop).

## The build stops on an unsupported platform

- **Symptom**: For a Scene that contains a RadialCamera, the build stops when the settings include Android, iOS, tvOS, visionOS, WebGL 2 or OpenGL ES 3.0.
- **Cause**: Radial shaders need Shader Model 4.5 (equivalent to OpenGL ES 3.1). Mobile platforms (Android, iOS, tvOS and visionOS) are not verified in 0.1, so Omni stops them as out of scope.
- **How to check**: The message shown when the build stops gives the reason and lists the current Graphics APIs. The build is stopped at its start.
- **Fix**: For the Web, use only WebGPU. In Player Settings, under the Web Other Settings, turn off Auto Graphics API and remove WebGL 2 from the list. For the list of supported platforms, see [Platforms](../../02_UserGuide/platforms.md) and the [Compatibility matrix](../Compatibility/index.md).
- **In standard Unity**: Standard URP also works on these platforms. This is a limit of Omni's logarithmic rendering.

## 2D (such as Sprite) does not become logarithmic

- **Symptom**: The logarithmic warp is not applied to 2D drawing such as Sprite and Mesh2D. While a RadialCamera is enabled, 2D Renderers under `Omni.Logical.Transform` are hidden for that camera only.
- **Cause**: In 0.1, 2D Shaders and Renderer2D are not targets of the logarithmic conversion.
- **How to check**: In the Omni Manager, the 2D Materials are shown as "no conversion needed / out of scope". They are neither converted nor shown with the diagnostic display, and they stay standard.
- **Fix**: For 2D that is far away, draw it into a RenderTexture with a camera that has no RadialCamera, and then composite it with the main camera.
- **In standard Unity**: 2D works normally in standard Unity.

## Switching stops when DOTS / Entities Graphics is used

- **Symptom**: When a SubScene or Entities Graphics drawing exists, switching to logarithmic rendering stops and shows the reason.
- **Cause**: In Omni 0.1, DOTS / Entities Graphics drawing is not a target of logarithmic rendering.
- **How to check**: Omni detects the SubScenes in the Scene and the Entities Graphics drawing in the Editor's World by counting them. It stops before it touches the Camera, Materials or VFX. In an environment without the Entities package, this check does not work.
- **Fix**: Move the DOTS objects into a separate Scene, or treat them as outside the 0.1 scope.
- **In standard Unity**: Standard DOTS and Entities Graphics can be used normally.

## Related

- [Troubleshooting](index.md)
- [Build](../../02_UserGuide/build.md)
- [Platforms](../../02_UserGuide/platforms.md)
- [Compatibility matrix](../Compatibility/index.md)
- [Limitations](../../00_Overview/limitations.md)
- [Report an issue](report-an-issue.md)
