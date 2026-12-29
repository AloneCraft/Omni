---
id: guide.performance
status: draft
description: The settings that affect load under logarithmic rendering (Rendering Path, Scene BRG, shader variants, shadows) and how to investigate. Numbers that have not been measured are not given.
translationOf: 411692e6ac05586b
---
# Performance

This page explains the settings that affect the load of logarithmic rendering (Radial) and how to investigate the load. **Numbers that have not been measured are not given.** This page has no measured values for frame time or memory. When you need numbers, measure them with your own Scene and device.

## Purpose

- To know the settings that affect load, so that you can decide the order in which to check them.
- To know how to investigate the load.

## When to use

- When it has become heavy after switching to logarithmic rendering.
- When a Player Build has stopped because of the number of shader variants.
- When you decide the settings for shadows and batched rendering.

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=performance" title="Where the extra cost goes" loading="lazy" height="360"></iframe>

If the figure does not appear, [open the interactive figure on its own](../../Shared/Interactive/api-map/index.html?area=performance).

## Settings that affect the load

Mainly the direction of the effect is given. Speed has been measured only for overdraw in logarithmic rendering and for the CPU load of Scene BRG.

| Setting | Effect | Basis |
| --- | --- | --- |
| URP Rendering Path (Forward+ or Forward) | While a Forward camera exists, Scene BRG (batched rendering) stops and normal rendering is used. Use Forward+ also when you want point lights and spot lights to hit the objects of batched rendering | Confirmed by implementation and verification ([Forward and Forward+](forward-and-forward-plus.md)) |
| Scene BRG | Batched rendering draws objects with the same Material together. SpeedTree is not included (it is drawn one by one). In normal rendering, per-object CPU work runs on the main thread. With 1,000 or more objects, the CPU load was much smaller with Scene BRG | Confirmed in the implementation and in development-side measurements (1,000 and 10,000 copies of the same object) ([Scene BRG](scene-brg.md)) |
| Number of shader variants (Player Build) | A converted shader becomes at most 3 in total: the original URP shader plus the logarithmic version and the version for batched rendering. The number of variants changes with the URP settings (table below). | A development-side record of the variant policy. This record shows how the combinations grow, and gives no numbers |
| Shadows (Directional main light) | For Virtual Shadows, the load changes with the settings for the number of pages and redrawing. The default storage is a depth of 8192×8192 pixels (256 MB) | Calculated from the setting values ([Shadows](shadows.md)). The load is unmeasured |
| Baking (Lightmap, Light Probe) | Baked lighting reduces the computation of real-time light and shadows. This is a general property of Unity, not a value measured with Omni | [Light Probes, APV and Lightmaps](light-probes.md) |
| Depth Priming | Every Pass that writes depth writes the same depth, so even with it enabled, pixels are not lost. Whether enabling it is faster is unmeasured, and there is no recommendation | Confirmed in the implementation (speed unmeasured) |
| Logarithmic rendering itself | Logarithmic rendering computes the mapping per pixel and writes depth. The GPU therefore cannot discard hidden pixels early (early-Z). Where many objects overlap, the load is larger than in standard rendering | Measured ([Measured overdraw](../05_TechnicalReference/performance.md#measured-overdraw)). The amount in ordinary Scenes is unmeasured |

## Shader variants

In a Player Build, URP makes as many shader variants (combinations of a shader) as there are combinations of the settings in use. Many variants increase the build time and memory. An Omni build stops when it exceeds the following limits.

| Limit | Value |
| --- | ---: |
| The number of variants of one Shader, Pass and stage (vertex, pixel), after removing unneeded combinations | 65,536 |
| The total number of variants in the whole build | 500,000 |

Among URP settings, those that affect the number of variants and those that do not are as follows (the result of reading the build code of URP 17.7.0 in Unity 6000.7.1f1).

| Settings that do not affect it (may differ by quality level) | Settings that affect it (if they differ by quality level, they are added up) |
| --- | --- |
| Render Scale, Upscaling (other than Point), shadow resolution, distance, number of Cascades and bias, Soft Shadows quality, MSAA, HDR precision, Volume values | Whether Soft Shadows is on, shadows of additional lights, Light Layers, Terrain Holes, LOD Cross Fade, Fast sRGB, Blending and Box Projection of Reflection Probes, APV, Rendering Path, Renderer Features (SSAO, SSR, Volumetric Fog, Decal and so on; a feature that is added and active counts even if a Volume turns the effect off) |

- The union of the combinations of the URP assets and Renderers referenced by all the quality levels of the build target remains. If you make the differences between quality levels with settings that do not affect it, the variants do not increase.
- The number of keywords Omni adds is aimed at 0 per Shader (the exceptions are `OMNI_TMP_MOBILE` and `OMNI_TMP_SCREEN_DERIVATIVES` of the Shader that draws 3D text; only the combinations used by Materials remain. Opaque Unlit Shader Graphs that read Scene Color also get `OMNI_GRAPH_FACE_PLANE`, which doubles the variants of that Pass).
- If even one Deferred Renderer exists, the variants increase even if it is not in use, and an Omni build stops ([Build and environment symptoms](../Support/Troubleshooting/build-and-platform.md)).

## How to investigate

1. **Look at the Scene BRG state**: in the Batched rendering (BRG) tab of the Omni Manager, look at whether batched rendering is enabled, the number of Materials included, and the reason it is stopped ([Scene BRG](scene-brg.md)).
2. **Use the Profiler**: Omni's markers appear in Unity's Profiler. Their names start with Omni. The main ones are below. The markers are defined in code. It has not been fully confirmed which marker appears under which conditions (unverified).

   ```text
   Omni.Radial.Camera.Prepare            カメラの準備
   Omni.Radial.Culling                   カリング
   Omni.Radial.Render.Bindings           描画の値の設定
   Omni.Logical.Transform.World          Logical Transform のワールド変換
   Omni.Saturn.BRG.Culling               Scene BRG のカリング
   Omni.Saturn.BRG.InstanceWrite         Scene BRG の物体の値の書き込み
   ```

3. **Use the Frame Debugger**: look at the number of draw calls and the shaders in use.
4. **Measure side by side with standard**: measure the same Scene with Standard Rendering and look at the difference from logarithmic. Omni's Verification Hub and the Scene comparison tools check that renderings match; they do not measure speed ([Verification Hub](verification-hub.md)).

## Result of changing the settings

- **Changing from Forward to Forward+**: Scene BRG can be used, and point lights and spot lights hit the objects of batched rendering too.
- **Making the differences between quality levels with settings that do not affect it**: the variants do not increase.
- **Lowering Pages Per Frame of Virtual Shadows**: the load of one frame goes down. In exchange, fine shadows take longer to fill in ([Shadows](shadows.md)).

## Relation to other features

- The settings of [Scene BRG](scene-brg.md), [Shadows](shadows.md) and [Forward and Forward+](forward-and-forward-plus.md) directly affect the load.
- The technical specification (the formulas for computing the mapping) is in the [technical specification of performance](../05_TechnicalReference/performance.md).

## Notes

- **This page has no measured values for frame time, memory or the number of variants.** There are values measured on the development side (records for a specific device, Scene and version), but they do not apply to your environment, so they are not given.
- The load of Virtual Shadows in a Windows Player has not been measured.
- On WebGPU (Web), the load has only been measured in Edge with a small scene of two plates. It has not been measured with large numbers of objects.
- When you give numbers, write the device, the Unity and URP versions, the Scene and the measurement conditions together.

## Related

- [Scene BRG](scene-brg.md)
- [Shadows](shadows.md)
- [Forward and Forward+](forward-and-forward-plus.md)
- [Light Probes, APV and Lightmaps](light-probes.md)
- [Post-processing and Motion Vectors](post-processing.md)
- [Technical specification of performance](../05_TechnicalReference/performance.md)
- [Troubleshooting: Build and environment symptoms](../Support/Troubleshooting/build-and-platform.md)
