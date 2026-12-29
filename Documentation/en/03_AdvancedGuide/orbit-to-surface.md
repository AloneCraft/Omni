---
id: advanced.orbit-to-surface
status: draft
description: Using the Moon demo as teaching material, this page explains how to approach continuously from orbital height down to the sand and rocks of the surface (automatic choice of terrain detail, fetching heights, a logical near proportional to altitude, and advancing at the pace the ground can keep up with). It requires the experimental VirtualGeometry.
translationOf: edf6c16f965071c8
---
# Descend from orbit to the surface

What is feasible: **Needs experimental features (experimental)**. The terrain on this page is drawn with the experimental VirtualGeometry and Streaming. **Experimental features are not officially supported.** The API and behavior can change. What this page says is meant to help you understand what happens inside the Moon demo and to give you a starting point for trying it in your own project. It is not a guaranteed specification.

The Moon demo (`Assets/Samples/Omni/<version>/Demos/Moon/Moon.unity`) approaches continuously with one camera, from an orbit where the whole Moon is visible down to a sandy ground with the eye 1 cm above it. This page explains how the terrain is assembled, how heights are fetched and how the camera is set up, based on how the demo is built. The demo's parts (types starting with `Moon`) are not public API.

## What you will build

It starts with the round shape of the whole Moon. As the altitude drops, mountains and craters come into view, and finally, just above the ground, you see the bumps of the sand and the horizon. One orbit takes about 3 minutes, and the distance to the camera changes from 5,000 km to 1 cm.

These WebGPU captures are from the Moon demo. The orbital silhouette gives way to a horizon and local relief. In the walkthrough, track camera altitude separately from terrain data loading.

![The lunar outline from orbit](../../Shared/Images/moon-orbit.webp)

![Relief and horizon near the lunar surface](../../Shared/Images/moon-ground.webp)

## Prerequisites

- The Omni core and the experimental features package `com.alonecraft.omni.experimental` are installed. For how to install it, see [Experimental features](../02_UserGuide/experimental-features.md).
- Rendering is Direct3D 12 on Windows or WebGPU on the web. Other graphics APIs are not supported. The URP Rendering Path is Forward or Forward+, and MSAA is not used.
- A `Virtual Geometry` Renderer Feature is added to the URP Renderer (Add Renderer Feature). Set the Depth Copy Shader to `Hidden/Universal Render Pipeline/CopyDepth`.
- Find the Moon scene under `Demos/Moon` after [importing the large demos](../01_QuickStart/install.md).
- The demo Scenes we distribute are in the Standard Rendering state. If nothing appears after you open the Scene, switch to Logarithmic Rendering in the Omni Manager ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)).

## What the demo does

| Part | How the demo builds it |
| --- | --- |
| Terrain | The Moon's GameObject has a Logical Transform, a spherical terrain (`PlanetHeightTerrainSource`) and placement in Logical coordinates (`OmniPlanetPlacement`). It has no sphere mesh |
| How detail is chosen | The terrain is divided into a quadtree of cells, and cells whose on-screen error is larger than the target (`targetPixels`, 4 pixels in the demo) are refined. The maximum number of divisions is 30. With the eye 1 cm up, one pixel at the feet is about 0.0145 mm, so this depth is needed |
| Height data | NASA LRO LOLA data (about 1.9 km per pixel) is baked into files per cell (packs), and only what is needed is fetched. Windows reads files, and the web reads with HTTP range requests |
| Finer than the real data | Cells deeper than the finest level of the pack (level 4, where one quad is about 2.7 km) interpolate the level 4 heights and add detail (wavelengths around 5 km) and sand bumps (wavelengths of 1 m or less) procedurally |
| Color | Image tiles per cell (LROC) are fetched with the same mechanism. Until they arrive, the nearest ancestor's tile is used, and if there is none, gray. It is never filled with a fake image |
| Camera | A script (`MoonOrbitTour`) orbits while changing the distance and the angle of depression |
| Logical near | 1% of the altitude. The lower limit is 0.1 mm. It is written to the `RadialCamera` Near Clip every frame |
| When the ground cannot keep up | In the section lower than 30 m altitude, the orbit slows down until the fine cells arrive. No fake ground is made where heights have not arrived |

## Steps

This is the overall flow for trying it in your own Scene. You build it with only the experimental feature parts, without using the demo's parts.

### 1. Make VirtualGeometry usable

1. Add the `Virtual Geometry` Renderer Feature to the URP Renderer.
2. If there is a Renderer Feature whose compatibility has not been confirmed, VG does not draw. The ones you can use together are SSAO, Decal, Render Objects, Full Screen Pass, OmniMotionBlur and OmniVirtualShadows.

### 2. Place a spherical terrain

1. Create an empty GameObject and make it inactive.
2. Add `Omni.Logical.Transform`, `PlanetHeightTerrainSource` and `OmniPlanetPlacement`.
3. Call `Configure(heights, radius, maximumLevel, targetPixels)`. For the Moon the radius is 1737400 m. Pass a component that returns heights (`IPlanetHeightProvider`) as `heights`. If it is `null`, the sphere has height 0.
4. Assign a Material based on a `.vgshader` to the terrain's Material.
5. Make the GameObject active.

The component that returns heights always returns the same value for the same arguments. How to build one is described in [Build planet-scale terrain](planet-scale-terrain.md).

### 3. Change the logical near in proportion to altitude

Match the logical near to the altitude so that high up and just above the ground look equally close. The demo uses the following formula.

$$\text{logical near} = \max(10^{-4}\,\text{m},\ 0.01 \times \text{altitude})$$

From a script, write a `Scalar` to the `nearClip` of `RadialCamera`.

```csharp
using Omni;
using Omni.Logical;
using UnityEngine;

public static class NearByAltitude
{
    // Change the logical near to match the altitude (m). Same as the demo: 1% of the altitude, lower limit 0.1 mm.
    public static void Apply(RadialCamera radial, double altitudeMeters)
    {
        double near = System.Math.Max(1e-4, altitudeMeters * 0.01);
        if (Scalar.TryFromDouble(near, out Scalar value))
        {
            radial.nearClip = value;
        }
    }
}
```

### 4. Match the approach speed to the ground

1. When the altitude is low, slow the progress until the fine cells arrive.
2. The reason a terrain cannot be used does not appear in the Console. When it cannot be drawn, read `UnsupportedReason(camera)` and `OmniPlanetPlacement.LastFailure`.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Keep the terrain's position in Logical coordinates | `OmniPlanetPlacement` | To place positions a few millimeters at your feet accurately on a sphere with the Moon's radius (about 1.7 million m). The origin of a cell is computed in Logical coordinates, and vertices are held relative to the cell origin |
| `targetPixels` | 4 (demo). The experimental default is 2 | A larger value is coarser and lighter. Detail is decided starting from the cells with the largest on-screen error |
| Make the logical near proportional to altitude | 1% of the altitude, lower limit 0.1 mm | Even when the altitude changes by orders of magnitude, the closeness relative to the screen stays the same. The mapping is logarithmic, so making the near smaller does not squeeze the depth |
| Wait until the ground arrives | Below 30 m altitude | Do not fill places that have not arrived with a plausible fake height |
| Lower limit of the logical near | 0.1 mm | So that the feet (about the bottom 40% of the screen) are not clipped with the eye 1 cm up. With the earlier lower limit of 0.05 m they were clipped |

## Results

- From orbit to the ground, the terrain shows no holes or abrupt switches. Where fine cells are not ready in time, the parent's coarse cell keeps being drawn.
- Just above the ground, you see the sand bumps and the horizon.

## Notes

- **When capacity is exceeded, holes open without any message.** Whatever exceeds what can be drawn in one frame (16 Mi indices by default) is discarded, and black holes open. The terrain prevents this by automatically lowering the amount it selects.
- **If there are not enough cells, the terrain stays coarse.** When there are several cameras or surfaces, review the number of cells (`poolCapacity`) and the GPU budget.
- On the web (WebGPU), cells and the draw frame must fit in 128 MiB (about 900 cells).
- The demo's height files (`StreamingAssets/MoonPacks`) are generated in the Editor and are not in the repository. To try it in your own project, prepare the source to fetch from and the contents yourself.
- This page does not list measured numbers (traffic or fps). They are not necessarily the same in an environment with different conditions.

## Related

- [Tutorials and what is feasible today](index.md)
- [Build planet-scale terrain](planet-scale-terrain.md)
- [Travel from the Earth to the Moon](earth-to-moon.md)
- [Experimental features](../02_UserGuide/experimental-features.md)
- [Camera](../02_UserGuide/camera.md)
- [View Scale, near and far](../05_TechnicalReference/view-scale-and-clipping.md)
