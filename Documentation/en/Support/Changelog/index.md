---
id: support.changelog
status: draft
description: The list of changes in each Omni version.
translationOf: 1b5801a4db7016e8
---
# Changelog

These are the changes in each Omni version. This page is generated from `CHANGELOG.md` in the repository.

For the steps to take when upgrading, see the [Migration guide](../Migration/index.md).

<!-- BEGIN GENERATED:changelog (generated; do not edit) -->
## [Unreleased]

- Omni Core: `ExternalDrawPaths.Register` lets render paths outside the collected Renderers (for example GPU-driven custom draws) join the per-camera preparation without writing their own camera packet.

## [0.1.0]

First public release.

- Omni Core (`com.omni.rendering`): Logical coordinates (fixed-point position, rotation and scale), the Radial (logarithmic) projection for the Scene View, Game View and Player, Scene BRG batching, the shader and material converter, the Omni Manager, and the Verification Hub.
- Quick Start is available on the Samples tab of the Asset Store Core package. GitHub Releases can also provide it as Omni Samples (`com.omni.rendering.samples`).
- The Asset Store demo download (`.unitypackage`) adds EarthToMoon, SolarSystem and CosmicScale to an existing project. Install Core and the matching Omni Experimental UPM package (`com.omni.rendering.experimental`) before importing it.
- The package declares Unity 6000.6 as its minimum installation version and depends on URP 17.6, Input System 1.20, Timeline, VFX Graph, Cinemachine, and Unity.Mathematics. The editor Console and Omni Manager warn when the installed Unity and URP combination has no matching formal acceptance record.
- Newer Unity or URP / Shader Graph / VFX Graph versions than the conversion rules were verified for (for example Unity 7.0 with URP 17.7) are not supported yet. Omni warns about them at editor start (once per version combination), in the Omni Manager notice panel, and before a switch to Radial; when a conversion fails on such a version, the failure detail now says the installed version is newer than the verified range.
- License: Omni is proprietary software under the Omni Commercial License (`LICENSE.md`, included in each package).
<!-- END GENERATED:changelog -->
