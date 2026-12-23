---
id: overview.requirements
status: draft
description: The key Unity, URP, Graphics API, and build target requirements for using Omni 0.1. The detailed tables are in the Compatibility section of Support. The version numbers come from the same sources as those tables.
translationOf: 64a8f8c44859f7b1
---
# Requirements

These are the key requirements for the environment that Omni 0.1 supports. For the detailed tables, see the [Compatibility table](../Support/Compatibility/index.md). The numbers come from the same sources as that table.

## Key points

- **Unity 6000.6 and URP 17.6** are the target versions.
- Windows (Direct3D 12) and Web (WebGPU) have been tested as targets.
- **Smartphones (Android and iOS) are not supported.**
- **Only Forward and Forward+** are supported. Deferred is not supported.
- Unity 7.0 (URP 17.7) is not supported.

## Unity and package versions

| Item | Version |
| --- | --- |
| Unity (minimum) | 6000.6.0f1 |
| Unity (version used for development and testing) | 6000.6.12f1 |
| Universal RP | 17.6.0 |
| Shader Graph, Visual Effect Graph | 17.6.0 |
| Input System | 1.20.1 |
| Timeline, Cinemachine | 6.6.0 |

URP, Input System, Visual Effect Graph and uGUI are Core dependencies. Timeline, Cinemachine and Entities are optional integrations.

The minimum version (6000.6.0f1) is the oldest version that can be installed. It does not mean that every feature has been tested with this version. Logarithmic rendering needs a converter matching your Editor patch and package contents. The matrix lists representative tests for five patches from 6000.6.8f1 through 6000.6.12f1, each with two URP Config variants.

Unity 6000.7 with URP 17.7 is under evaluation. Our rendering diary describes an experiment in that environment. See the matrix for current support.

### About newer versions

Omni makes logarithmic versions by rewriting the source of URP Shaders. In Unity or URP versions newer than the tested ones, the positions of the rewrites may not match, and conversion may stop.

Outside the supported range, the Editor warns at startup and just before switching to logarithmic rendering. Conversion requires exactly one converter matching the actual Editor and URP combination. Even a project that meets the minimum installation version cannot start conversion without a matching converter.

## Build targets and Graphics APIs

Logarithmic Shaders require Shader Model 4.5.

| Build target | Status |
| --- | --- |
| Windows (Direct3D 12) | Supported |
| Web (WebGPU only) | Supported (tested with the demo). Turn off Auto Graphics API and remove WebGL 2 from the list |
| Windows (Direct3D 11) | Not supported (the build is not stopped) |
| macOS (Metal), Linux, consoles | Not verified (the build is not stopped) |
| Android, iOS, tvOS, visionOS | Not supported (the build stops) |
| WebGL 2, OpenGL ES 3.0, OpenGL on macOS | Not supported (the build stops) |

The Editor has been tested on Windows. This document does not include Editor test results on other operating systems.

## Rendering Path

| Rendering Path | Status |
| --- | --- |
| Forward | Supported (there are limits on how point lights and spotlights are handled) |
| Forward+ | Supported |
| Deferred, Deferred+ | Not supported (the build stops) |

## What to read next

- [Compatibility table](../Support/Compatibility/index.md) (tables for each version and each build target)
- [Limitations](limitations.md)
- [Known issues](../Support/KnownIssues/index.md)

## Related

- [What is Omni](index.md)
- [What is in the box](packages.md)
- [Quick Start: Check your environment](../01_QuickStart/check-environment.md)
