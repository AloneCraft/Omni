---
id: guide.rendering-pipeline
status: draft
description: The URP asset and Renderer settings Omni assumes, the conditions under which a Player build stops, and the settings to keep the same across quality levels so that shader variants do not multiply.
translationOf: 6df8c6e175c56a60
---
# Render pipeline settings

Omni runs on top of the project's URP (Universal Render Pipeline). It has no quality profiles or quality settings of its own. You adjust quality with the project's URP asset and Quality Settings. The mapping and the depth do not change with the quality level.

## Purpose

To know what the URP asset and the Renderer must satisfy when you use Logarithmic Rendering, and what to keep the same when you use several quality levels.

## When to use

- When you check the project's URP settings before introducing Logarithmic Rendering.
- When a Player build has stopped (the reasons are in the table below).
- When you use several quality levels and the number of shader variants (combinations) grows too large.

## Preconditions

| Item | Content |
| --- | --- |
| Pipeline | URP. A Player build stops with anything other than URP |
| Rendering Path | Only Forward and Forward+ are supported. Deferred and Deferred+ are not supported |
| Shader Model | 4.5 or higher (equivalent to OpenGL ES 3.1). For the supported Graphics APIs, see [Platform compatibility](platforms.md) |
| 2D Renderer | Not supported. It stops when a logarithmic camera uses a 2D Renderer |
| Strip Unused Variants in URP Global Settings | Enable it. If it is disabled, a Player build of a Scene that contains `RadialCamera` stops |
| BatchRendererGroup Variants (Project Settings > Graphics) | Omni sets it to Keep All automatically during a Player build with Scene BRG, and puts it back afterwards. If it does not become Keep All, the build stops |

For the correspondence between URP and Unity versions, see the [compatibility table](../Support/Compatibility/index.md).

## Steps

1. In Project Settings > Graphics and Quality, check the URP asset you use.
2. Set the Rendering Path of that URP asset's Renderer to Forward+ (or Forward) ([Forward and Forward+](forward-and-forward-plus.md)).
3. Check that Strip Unused Variants in URP Global Settings is enabled.
4. If the Renderer has a Render Objects feature, check "Render Objects" below.

## Conditions under which a Player build stops

The following checks apply to logarithmic builds. Standard builds with [Scene BRG](omni-manager-scene-brg.md) enabled check override passes for standard projection and verify BRG shader variants.

| Condition | What to do |
| --- | --- |
| The URP asset used by a quality level in the build has a Deferred / Deferred+ Renderer (the same even if it is not in use) | Set the Rendering Path to Forward+ (or Forward). For quality levels you do not need in that build, remove them from that build in Project Settings > Quality |
| The Renderer list of a URP asset in the build contains an Omni development or experimental Renderer | Remove it from the Renderer List |
| Strip Unused Variants is disabled | Enable it |
| The variants of one Pass and stage exceed 65,536, or the total exceeds 500,000 | Review "Settings to keep the same across quality levels" below |
| A Render Objects override pass lacks DOTS instancing or the required projection | Check the override material and the selected pass |
| Materials or VFX that cannot be converted remain | Fix the cause in the Omni Manager, or return to Standard Rendering |

How to read the Console messages when it stops is in [Build](build.md).

## Render Objects

Render Objects redraws objects in its Layer Mask with the selected pass. Scene BRG requires DOTS instancing on that pass. Logarithmic rendering requires Radial projection. Standard rendering uses standard projection.

## Settings to keep the same across quality levels

URP keeps shader variants as the **union** of the URP assets of all the quality levels in the build. If settings differ by quality level, the variants multiply.

| Setting | Effect on variants | Recommendation |
| --- | --- | --- |
| Render Scale, shadow resolution, distance and Cascade count, Soft Shadows quality, MSAA, HDR precision, Volume values | None | May differ by quality level |
| Whether Soft Shadows is on, shadows of additional lights, Light Layers, Terrain Holes, LOD Cross Fade, Rendering Path, Renderer Features (SSAO, Decal and so on) | Yes | Keep the same across the quality levels of the same build |

If you do not keep them the same, the variants multiply, and you may hit Omni's limit (65,536 per Pass and stage).

## Settings

There are no Omni-specific settings here. The URP settings in the table above are the subject.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Rendering Path | How additional lights are passed | As set in the URP asset | Forward, Forward+ |
| Strip Unused Variants | Removes unused variants | URP's default | Enable it |
| BatchRendererGroup Variants | Whether to keep the Scene BRG variants | Kept only when Entities Graphics is present | Keep All during a build with Scene BRG (automatic) |

## Result of changing the settings

- If you set the Rendering Path to Forward, Scene BRG stops and normal rendering is used.
- If the Renderer Features differ by quality level, the variants multiply, and the build time and size grow. Measured numbers are not given on this page.

## Relation to other features

- For batched rendering, see [Scene BRG](scene-brg.md); for builds, [Build](build.md); for load, [Performance](performance.md).
- For post-processing Renderer Features (SSAO and so on), see [Post-processing and Motion Vectors](post-processing.md).

## Notes

- Recommended values for Depth Priming and MSAA have not been decided yet. This page does not recommend them.
- Omni provides no quality presets (Low, High and so on).

## Related

- [Forward and Forward+](forward-and-forward-plus.md)
- [Build](build.md)
- [Platform compatibility](platforms.md)
- [Performance](performance.md)
- [Rendering pipeline (technical reference)](../05_TechnicalReference/rendering-pipeline.md)
