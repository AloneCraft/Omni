---
id: guide.lighting
status: draft
description: "How lighting works in Logarithmic Rendering: light, shadows and reflections are computed at the physical position before the mapping; how point lights and spot lights differ between Forward and Forward+; and that it stops when lighting cannot be produced correctly."
translationOf: 6b58d18cfeb965c7
---
# Lighting

In Logarithmic Rendering, the position drawn on the screen and the position where light is calculated are different. Omni does not mix the two. Light, shadows and reflections are calculated at the **physical position before the mapping** (logical space), and for drawing paths that cannot light correctly, **it stops without producing a picture** (Fail Closed).

## Move only the camera to check light attenuation

Pull the camera back while the lamp and sphere remain fixed. Compare the diagram with the generated code that preserves their distance.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit" title="Move only the camera to check light attenuation" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Lit)

## Purpose

The goal is that, even when distant objects are drawn compressed, they look with the same brightness, shadows and reflections as in standard Unity.

![The position in render space p′ = û·F(d) and the physical position p = û·d are not equal. Rasterization uses p′; light, shadows and reflections use p.](../../Shared/Diagrams/lighting-evaluation-space.svg)

- On the left (blue) is the position drawn on the screen (render space, mapped). It decides where things appear and which is in front.
- On the right (orange) is the position used for the lighting calculation (logical space, unmapped). It decides brightness, shadows, reflections and the distance from the light.

If light is calculated at the compressed position, the distance from the light changes and so brightness changes, the direction and length of shadows change, and reflections shift. And at first glance it still looks plausible. For this reason, Omni passes the shader information about the physical position (Physical Lighting Data) separately from the position it draws.

## When to use it

- When distant point lights, spot lights or starlight light nearby objects.
- When objects that cast shadows and objects that receive them are far from the origin.
- When you use Light Probes, APV, Lightmaps and Reflection Probes (see [Light Probes, APV and lightmaps](light-probes.md) for each).

## Steps

There is no operation to switch lighting to logarithmic. When you choose "Logarithmic Rendering" in the Omni Manager, the logarithmic shaders are made so that they receive the physical position ([Omni Manager overview](omni-manager.md)). You decide the following two things.

1. Set the Rendering Path of the URP Renderer to **Forward+** (see "Forward and Forward+" below).
2. Bake Lightmaps, Light Probes and Reflection Probes in a layout near the origin (inside the safe range of 10,000 m). Unity's baking calculates with `float` positions, so if you bake far away, positions are rounded and light and shadows shift.

## Forward and Forward+

| Renderer | Main light | Point lights, spot lights and their shadows |
| --- | --- | --- |
| Forward+ | Hits | Hits |
| Forward | Hits | Does not hit objects drawn in batches (Scene BRG) |

Forward passes additional lights as a "per-object light list". Objects drawn in batches (BatchRendererGroup) do not have that list. **This is a limit of standard URP, not specific to Omni.** It has been confirmed in verification that even with plain BatchRendererGroup, not going through Omni, the contribution of point lights and spot lights is 0 in Forward (Unity `6000.6.4f1`, URP 17.6. Verification Scene `Verification/Fixtures/Lighting/ForwardLightingPaths.unity`).

While there is a Forward camera, Omni stops batched drawing and draws with ordinary drawing. In ordinary drawing additional lights do hit, so it does not produce wrong lighting. However, ordinary drawing may choose reflections and Light Probes differently from Standard. For how they are chosen in detail, see [Forward and Forward+](forward-and-forward-plus.md).

## Verification Scenes

The `Verification/Examples` scenes listed here belong to the development project. For a scene you can open in the distributed package, use the [Quick Start sample](../01_QuickStart/sample-scene.md).

In `Assets/Developer/Verification/Core/Examples/` there are Scenes that compare standard, logarithmic and a CPU reference side by side.

| Scene | What to look at |
| --- | --- |
| `Lighting_Forward`, `Lighting_ForwardPlus` | Shading made by the main light and additional lights (for each Renderer path) |
| `Lighting_PointLightFarFromOrigin` | The light of a point light hitting the floor, at 320 million m from the origin |
| `Lighting_DistantPointAndSpot` | The color of a wall lit by a point light 3 km away and a spot light 20 km away |
| `Lighting_DistantStarlight` | Whether the light of a star outside the camera range lights the wall and the ground |
| `Lighting_RealTimeShadow`, `Lighting_VirtualShadowDistance` | Real-time shadows, and the limit of cascaded shadows ([Shadows](shadows.md)) |
| `Lighting_LightmapAndProbes`, `Lighting_BakedRoom` | Baked lighting and Light Probes |
| `Lighting_SpecularAndProbeReflections`, `Lighting_OverlappingReflectionProbes` | Specular reflection and Reflection Probes |
| `Lighting_SixWay` | Lighting of Six-Way Lit |

This table describes what each Scene is for. This page does not give the numerical comparison results of each Scene.

## Settings

There are no settings only for lighting on the Logarithmic Rendering side. The related settings are as follows.

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Rendering Path of the URP Renderer | How additional lights are passed | The project setting | Forward, Forward+ (Deferred and Deferred+ are not supported) |
| Bake position | The layout in which Lightmaps and Probes are baked | The project layout | Near the origin (inside the safe range of 10,000 m) is recommended |

## What happens when you change a setting

- If you change the Rendering Path from Forward to Forward+, point lights, spot lights and their shadows also hit the objects drawn in batches.
- If there is even one Deferred or Deferred+ Renderer, a Player build of a Scene that contains `RadialCamera` stops ([Building a player](build.md)).

## When lighting cannot be produced correctly (Fail Closed)

| Situation | What Omni does |
| --- | --- |
| A drawing path that cannot pass the physical position (Lit) | Does not produce lighting. For URP Lit in VFX, the patch is not applied and it is reported as unsupported with a reason |
| A shader that cannot be converted | Drawn with yellow-and-black stripes (diagnostic display) |
| There is a Deferred Renderer | Stops the Player build |

If a plausible picture appears, nobody notices the mistake. A clear stop lets you find the cause and fix it.

## Relationship to other features

- The component that aligns the lighting space is in [Light Probes, APV and lightmaps](light-probes.md). `OmniLightingSpace` is currently used only by verification Scenes and development code. Product rendering does not read it.
- Shadows are in [Shadows](shadows.md), and fog is in [Fog](fog.md).
- The technical background is in [The space lighting is evaluated in](../05_TechnicalReference/lighting-space.md) and [The fail-closed policy](../05_TechnicalReference/fail-closed.md).

## Notes

- In Forward, the way per-object Reflection Probes and Light Probes are chosen may differ from Standard (because ordinary drawing is used).
- The Earth demo does not light the ground with URP lights but with a dedicated sky calculation. This is how the demo is built, not the usual way to use lighting.
- A support table for each lighting feature is not ready yet. Only what can be checked in the verification Scenes above is written. What has not been checked is "not verified".

## Related

- [Light Probes, APV and lightmaps](light-probes.md)
- [Shadows](shadows.md)
- [Forward and Forward+](forward-and-forward-plus.md)
- [Rendering and lighting symptoms](../Support/Troubleshooting/rendering-and-lighting.md)
- [Compatibility matrix](../Support/Compatibility/index.md)
