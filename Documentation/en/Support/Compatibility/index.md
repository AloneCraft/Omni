---
id: support.compatibility
status: draft
description: The support status of Unity and URP versions, build targets and graphics APIs, and rendering paths.
translationOf: 58eb19fd1c1e3259
---
# Compatibility matrix

This is the support status of Omni 0.1.0. There are five states.

| State | Meaning |
| --- | --- |
| Supported | Verified and officially supported |
| Partially supported | Works with limitations (the limitations are stated) |
| Experimental | Distributed but not officially supported; may change |
| Not supported | Does not work; in most cases the build or the switch stops |
| Not verified | Not blocked, but not confirmed to work |

## Unity and URP versions

<!-- BEGIN GENERATED:compatibility-versions (generated; do not edit) -->
### Versions used for development and verification

Omni is developed and verified with this combination.

| Item | Version |
| --- | --- |
| Unity | `6000.6.12f1` |
| Universal RP | `17.6.0` |
| Shader Graph | `17.6.0` |
| Visual Effect Graph | `17.6.0` |
| Input System | `1.20.1` |
| Timeline (optional) | `6.6.0` |
| Cinemachine (optional) | `6.6.0` |
| Burst | `2.0.0` |
| Mathematics | `1.4.0` |
| Entities (optional) | `6.6.0` |
| Entities Graphics (optional) | `6.6.0` |

### Minimum Unity version declared by the package

The package can be installed into Unity `6000.6.0f1` or newer. Being installable does not mean every feature is verified on that version.

### Bundled shader converters

A converter applies when the contents of the resolved URP and related packages match its requirements. “Verified” means conversion, restoration, and representative Direct3D 12 rendering were checked in the Grass test copy. Full corpus and Player acceptance are tracked separately.

| Unity | Universal RP | URP Config | Shader Graph | Conversion targets | Representative rendering |
| --- | --- | --- | --- | --- | --- |
| `6000.6.8f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.8f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.9f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.9f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.10f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.10f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.11f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.11f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.12f1` | `17.6.0` | `17.6.0` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.6.12f1` | `17.6.0` | `17.0.1` | `17.6.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | Verified |
| `6000.7.1f1` | `17.7.0` | `17.7.0` | `17.7.0` | ShaderLab, Shader Graph, Terrain, SSAO, Screen Space Shadows | No record |

### Unity and URP series (from Unity)

Each Unity version maps to a URP series (checked on 2026-11-27).

| Unity | Universal RP | Source |
| --- | --- | --- |
| 6000.0 | 17.0 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.0/manual/index.html> |
| 6000.1 | 17.1 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.1/manual/index.html> |
| 6000.2 | 17.2 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.2/manual/index.html> |
| 6000.3 | 17.3 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.3/manual/index.html> |
| 6000.4 | 17.4 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.4/manual/index.html> |
| 6000.5 | 17.5 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.5/manual/index.html> |
| 6000.6 | 17.6 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.6/manual/index.html> |
| 6000.7 | 17.7 | <https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@17.7/manual/index.html> |

### Combinations observed locally (including unsupported versions)

These are observations only and do not imply support.

| Unity | Universal RP | How it was observed |
| --- | --- | --- |
| `7000.0.0a8` | `17.7.0` | `projectLockFile` |
| `7000.0.0a16` | `17.7.0` | `editorBundledPackage` |
<!-- END GENERATED:compatibility-versions -->

## Build targets and graphics APIs

The logarithmic rendering shaders require Shader Model 4.5 (equivalent to OpenGL ES 3.1). A Player build of a scene that contains a `RadialCamera` stops at the start of the build when the target is not supported.

| Build target and graphics API | State | Notes |
| --- | --- | --- |
| Windows (Direct3D 12) | Supported | Accepted |
| Web (WebGPU only) | Supported | Accepted with the demos. Turn off Auto Graphics API and remove WebGL 2 from the list |
| Windows (Direct3D 11) | Not supported | The build is not blocked |
| macOS (Metal) | Not verified | The build is not blocked |
| Linux (Vulkan, OpenGL Core) | Not verified | The build is not blocked |
| Consoles | Not verified | The build is not blocked |
| Android, iOS, tvOS, visionOS | Not supported | The build stops |
| WebGL 2, OpenGL ES 3.0, OpenGL on macOS | Not supported | Below Shader Model 4.5, so the build stops |

## Rendering paths

| Rendering path | State | Notes |
| --- | --- | --- |
| Forward | Supported | While a Forward camera exists, Scene BRG (batched rendering) is turned off and regular rendering is used ([Rendering and lighting symptoms](../Troubleshooting/rendering-and-lighting.md)) |
| Forward+ | Supported | Scene BRG is available too |
| Deferred, Deferred+ | Not supported | The build stops |

## Items not yet in this matrix

The following are not in this matrix yet. See the respective pages.

- Per-shader support: [Managing shaders](../../02_UserGuide/shaders.md)
- Per-feature lighting support: [Lighting](../../02_UserGuide/lighting.md)
- Per-effect support: the individual pages of the User Guide

## Sources

| Content | File |
| --- | --- |
| Version tables | `ProjectSettings/ProjectVersion.txt`, `Packages/manifest.json`, `Packaging/packages.json`, `Assets/Omni/Core/VersionedUrp~/Compatibility`, `Assets/Omni/Core/Documentation/UrpCompatibility.json` (generated) |
| Build targets and graphics APIs, rendering paths | `Assets/Omni/Core/Documentation/README.md`, `Assets/Omni/Core/Documentation/KnownBehaviours.md` |
