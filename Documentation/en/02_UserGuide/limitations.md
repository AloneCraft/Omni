---
id: guide.limitations
status: draft
description: A list that gathers the limits of each logarithmic rendering feature in one place. Each row links to the page that has the detailed explanation.
translationOf: 10fdde01e46d559e
---
# Limitations

This is a list that gathers the limits of each feature in one place. **The explanations are not repeated here.** The page each row links to has the cause, the difference from standard Unity, and the workaround.

## Purpose

To know in advance what cannot be done and what to be careful about.

## When to use

- When you check the limits before adopting a feature.
- When you think "this may be a bug", and first look here for a match.

## Steps

1. In the tables below, find the row for the feature you use.
2. Open the detailed page from the link in the right column.
3. When searching by symptom, you can also use [Troubleshooting](../Support/Troubleshooting/index.md).

## Rendering and lighting

| Limit | In a few words | Detailed page |
| --- | --- | --- |
| In Forward, point lights and spot lights do not hit the objects of batched rendering | A limit of standard URP. Use Forward+ | [Forward and Forward+](forward-and-forward-plus.md), [Rendering and lighting symptoms](../Support/Troubleshooting/rendering-and-lighting.md) |
| Deferred and Deferred+ are not supported | Using them stops a Player build | [Forward and Forward+](forward-and-forward-plus.md), [Build](build.md) |
| When you move the display Root, the Light Probe lighting differs from standard | Attach the dedicated components and draw with Scene BRG | [Light Probes, APV and Lightmaps](light-probes.md) |
| Lightmaps, Light Probes and Reflection Probes are baked near the origin | If baked at a far place, light and shadows shift | [Lighting](lighting.md), [Light Probes, APV and Lightmaps](light-probes.md) |
| A way of drawing that cannot be given physical lighting stops without showing lighting | It does not show a plausible-looking image (Fail Closed) | [Lighting](lighting.md) |
| A very large single surface covers nearby objects | Build it divided into small pieces | [Numerical and geometric limits](../05_TechnicalReference/limits.md), [Rendering and lighting symptoms](../Support/Troubleshooting/rendering-and-lighting.md) |
| A very long Mesh, or one shifted far away, breaks | There are upper limits on the length and on the vertex shift | [Numerical and geometric limits](../05_TechnicalReference/limits.md) |
| A huge sphere of Jupiter or Saturn class looks angular | There is no established workaround | [Numerical and geometric limits](../05_TechnicalReference/limits.md) |

## Materials and shaders

| Limit | In a few words | Detailed page |
| --- | --- | --- |
| A Material that cannot be converted appears as yellow-and-black stripes | It does not guess and replace it with a similar shader | [Shader conversion](shader-conversion.md), [Not visible or not changing](../Support/Troubleshooting/not-visible.md) |
| 2D (Sprite, Mesh2D) does not become logarithmic | It stays standard | [Managing shaders](shaders.md) |
| Only the default kinds of TextMesh Pro text switch automatically | For special kinds such as Overlay, use the Shader Graph version or register a substitute | [Shader Graph](shader-graph.md#textmesh-pro-text) |
| A URP newer than the version range may stop the conversion | URP 17.7.x is the verified version | [Compatibility table](../Support/Compatibility/index.md) |

## Batched rendering (Scene BRG)

| Limit | In a few words | Detailed page |
| --- | --- | --- |
| SpeedTree is not included in batched rendering | Normal rendering is used | [Scene BRG](scene-brg.md) |
| The look may not change even if you change a Material in Edit Mode | Rebuild the BRG Materials | [Scene BRG](scene-brg.md) |
| A Renderer whose Material, Mesh, Layer or shadow settings change at run time returns to normal rendering | It goes back to batched rendering at the next rebuild | [Scene BRG](scene-brg.md) |
| `Renderer.forceRenderingOff` is not applied | Use `Renderer.enabled` | [Scene BRG](scene-brg.md) |
| The first Play right after a switch may stop | Press Play again | [Scene BRG](scene-brg.md), [Operation and state symptoms](../Support/Troubleshooting/operation-and-state.md) |
| Particle System and VFX are not included in batched rendering | They are drawn with normal rendering | [Particles](particles.md), [VFX Graph](vfx-graph.md) |

## Effects

| Limit | In a few words | Detailed page |
| --- | --- | --- |
| VFX: MaterialPropertyBlock does not reach it. VFX far from the origin are limited to 32 | Some outputs have no verification target | [VFX Graph](vfx-graph.md) |
| Particle System: Simulation Space other than Local is unverified | Not checked | [Particles](particles.md) |
| Decals: support for each method of the Renderer Feature is unverified | There is a way to check when nothing is drawn | [Decals](decals.md) |
| Terrain: 5 or more layers show the standard Terrain | Up to 4 layers | [Terrain and vegetation](terrain.md) |
| Whether the patches that are not saved have LOD is unconfirmed | Not checked | [Terrain and vegetation](terrain.md) |

## Platforms and builds

| Limit | In a few words | Detailed page |
| --- | --- | --- |
| Android, iOS, tvOS, visionOS, WebGL 2, OpenGL ES 3.0 and OpenGL on macOS are not supported | It stops at the start of the build | [Platform compatibility](platforms.md), [Compatibility table](../Support/Compatibility/index.md) |
| Direct3D 11 is not supported. Metal, Linux and consoles are unverified | The build is not stopped | [Compatibility table](../Support/Compatibility/index.md) |
| DOTS / Entities Graphics is outside logarithmic rendering | It stops before the switch and before the build | [Build](build.md), [Experimental features](experimental-features.md) |
| It stops with Strip Unused Variants disabled, or with a setting that removes the BRG variants, and so on | Fix the setting | [Render pipeline settings](rendering-pipeline.md), [Build](build.md) |

## Operation and state

| Limit | In a few words | Detailed page |
| --- | --- | --- |
| Saving returns it to standard, or the Camera settings disappear | `RadialCamera` is a change to the Scene | [Operation and state symptoms](../Support/Troubleshooting/operation-and-state.md) |
| If you open a demo without pressing Play, the keys do not work | A specification of Unity's Game View | [Operation and state symptoms](../Support/Troubleshooting/operation-and-state.md) |
| Many "Unsupported" in the Verification Hub (only in the Omni development project) | Not a bug | [Verification Hub](verification-hub.md) |
| Nothing is shown when you open a demo | Demos are distributed with Standard Rendering. Switch to logarithmic | [Not visible or not changing](../Support/Troubleshooting/not-visible.md) |

## Others

| Limit | In a few words | Detailed page |
| --- | --- | --- |
| There is no window for making a `PoseBake` | Make it with a script | [Sequencer and Pose Bake](sequencer.md) |
| Experimental features are not officially supported | The API and behavior change | [Experimental features](experimental-features.md) |
| The celestial catalog asset has no dedicated editing window | Edit it in the Inspector | [Celestial catalog](celestial-catalog.md) |

## Settings

Not applicable. This page is a list and has no settings.

## Result of changing the settings

Not applicable. The settings that avoid each limit are on the linked pages.

## Relation to other features

Unfixed bugs that affect users are also listed in [Known issues](../Support/KnownIssues/index.md).

## Notes

- This list is the limits within the range that was checked. Something not being listed does not mean it is supported. Environments that have not been checked are "unverified" in the [compatibility table](../Support/Compatibility/index.md).
- Limits change by version. For those that have been fixed, check the linked pages and the [Changelog](../Support/Changelog/index.md).

## Related

- [Troubleshooting](../Support/Troubleshooting/index.md)
- [Known issues](../Support/KnownIssues/index.md)
- [Compatibility table](../Support/Compatibility/index.md)
- [Numerical and geometric limits](../05_TechnicalReference/limits.md)
