---
id: guide.forward-and-forward-plus
status: draft
description: The difference between URP's two Rendering Paths (Forward and Forward+) in how additional lights are handled, how Omni behaves, how to choose and set them, and that using Deferred stops the build.
translationOf: 657eeb94f1b7f9f5
---
# Forward and Forward+

Of URP's Rendering Paths, Omni supports **Forward+ and Forward**. If you are unsure, choose Forward+. Deferred and Deferred+ are not supported, and using them stops a Player build.

## Purpose

To know how point lights and spot lights (additional lights) hit objects differently in the two Rendering Paths, and to choose the one that suits the Scene.

## When to use

- When you want point lights or spot lights to light the objects of batched rendering (Scene BRG).
- When you notice that "only point lights do not hit".
- When a Player build stopped because of Deferred.

## Differences

| | Forward+ | Forward |
| --- | --- | --- |
| Main light (directional light) and its shadows | Hits | Hits |
| Point lights and spot lights and their shadows (objects of batched rendering) | Hits | Does not hit |
| Batched rendering (Scene BRG) | Can be used | Stops, and normal rendering is used |
| State | Supported | Supported (with the limit above) |

- Forward passes additional lights to the shader through a per-object light list. Objects drawn with BatchRendererGroup do not have this list. Forward+ divides the screen and assigns lights to the divisions, so it needs no list.
- **This is a limit of standard URP, not specific to Omni.** Even with a plain BatchRendererGroup that does not go through Omni, the contribution of point lights and spot lights was 0 in Forward. In Forward+ it was 0.97 and 0.93 (ratios with normal rendering as 1) (Unity `6000.6.4f1`, URP 17.6, verification Scene `Fixtures/Lighting/ForwardLightingPaths.unity`).
- Unity itself also says that the GPU Resident Drawer, which uses the same BatchRendererGroup, works only with a Forward+ or Deferred+ Renderer.

## How Omni behaves

While a Forward camera (Game View or Scene View) exists, Omni stops Scene BRG and draws with the normal Renderer. In normal rendering, additional lights and their shadows hit the objects, so wrong lighting is not produced. When that camera is gone, Scene BRG is made again.

While Forward is in use, a note to the following effect is shown in the demo HUD and in the Omni Manager.

> Rendering note: this camera uses URP Forward. In Forward, Unity cannot pass point lights, spot lights and their shadows to the objects of batched rendering (BRG), so Omni has switched to normal rendering. The selection of reflections and Light Probes may differ from standard. To use batched rendering, use Forward+.

In normal rendering, the selection of reflections and Light Probes may differ from standard.

## How to choose

| Goal | Choose |
| --- | --- |
| The speed of batched rendering, and all lights | Forward+ |
| A Scene where the main light is enough and batched rendering is not needed | Forward is fine. You do not need to do anything |
| Deferred, Deferred+ | Cannot be used. Change to Forward+ |

## Steps

1. In Project Settings > Graphics and Quality, open the URP asset you use.
2. Select the Renderer of that asset (a Universal Renderer asset).
3. Set the Rendering Path in the Inspector to Forward+.

## Settings

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Rendering Path (Renderer asset) | How additional lights are passed | As set in the URP asset | Forward, Forward+ (Deferred and Deferred+ are not supported) |

## Result of changing the settings

- When you change from Forward to Forward+, point lights, spot lights and their shadows also hit the objects of batched rendering, and Scene BRG is used.
- When you change from Forward+ to Forward, Scene BRG stops and normal rendering is used. Additional lights hit, but the selection of reflections and Light Probes may differ from standard.
- If a Deferred Renderer exists, even if it is not in use, a Player build of a Scene that contains `RadialCamera` stops. The reason is that when even one Deferred Renderer exists, URP adds a GBuffer Pass to all shaders and multiplies the variants. Set the Renderers of the URP assets referenced by the quality levels in the build to Forward or Forward+.

## Verification Scenes

The development scenes `Lighting_Forward` and `Lighting_ForwardPlus` compare the same layout. In the distributed package, place one point light and one object in your scene and try these settings on the active Renderer Data.

| Action | What to look for |
| --- | --- |
| Select Forward+ | A point light illuminates an eligible object with Scene BRG enabled |
| Switch to Forward with the layout unchanged | Omni Manager reports the switch to ordinary rendering. The ordinary Renderer still receives the point light |

## Relation to other features

- For batched rendering, see [Scene BRG](scene-brg.md); for the idea of lighting, [Lighting](lighting.md).
- Draw a Scene that has objects lit by Light Probes with Scene BRG (Forward+) ([Light Probes, APV and Lightmaps](light-probes.md)).

## Notes

- While Forward is in use, Scene BRG stops. In a Scene with many objects, the load may change (not measured).
- You cannot make the way point lights hit match the look of Forward. This is the same limit as standard URP.

## Related

- [Scene BRG](scene-brg.md)
- [Render pipeline settings](rendering-pipeline.md)
- [Build](build.md)
- [Rendering and lighting symptoms](../Support/Troubleshooting/rendering-and-lighting.md)
- [Compatibility table](../Support/Compatibility/index.md)
