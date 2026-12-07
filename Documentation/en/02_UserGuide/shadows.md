---
id: guide.shadows
status: draft
description: How far real-time shadows reach, how to use Virtual Shadows to keep distant shadows fine, its components (Scene Switch, Dynamic Caster), and its limits.
translationOf: fa0a785a7e077d13
---
# Shadows

Even in logarithmic rendering (Radial), shadows appear with the URP shadow settings. If you want fine shadows even far away, you can add Omni's Virtual Shadows (virtual shadow maps). This page explains in which space shadows are decided, and how to use Virtual Shadows and its limits.

## Trace a shadow from the light

Move the camera back and watch the footprint on the floor. The caster and receiver need to agree on physical coordinates.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit&amp;topic=shadow" title="Trace a shadow from the light" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Lit&topic=shadow)

## Purpose

- To produce shadows with the same settings as standard URP (shadow distance, Cascade and so on).
- To keep the edges of shadows fine from near to far. Standard Cascade shadows do not appear outside their range, and even inside the range their edges can look stair-stepped. Virtual Shadows makes a fine shadow image only where it is needed, so that there is one shadow image pixel for each pixel on the screen.

## When to use it

- When you want the sun's shadow far from the origin, or in scenery that spreads far.
- When the edge of the sun's shadow looks stair-stepped nearby.
- When you want shadows of moving objects to appear correctly far away (Dynamic Caster).

## In which space shadows are decided

Omni **maps the positions** of objects (it compresses logical distance into render distance), but it does **not map shadows**.

- The side that casts shadows (the ShadowCaster Pass) makes the shadow image at the physical position (unmapped, logical space), without mapping.
- The side that receives shadows converts the pixel position back to the physical position before it looks up the shadow image. If it looked up with the mapped position as it is, shadows would look shifted every time the camera moves.
- Values such as the shadow distance use the URP settings as they are. Since the side that casts shadows does not map, the shadow distance can be read as acting in physical distance (confirmation on the screen is not verified).

The implementation is in `RadialShadowSpace.hlsl` and `RadialShadowCasterPass.hlsl`. How the shadow distance appears on the screen can be seen, with standard and logarithmic side by side, in the verification Scenes `Lighting_RealTimeShadow` (shadows falling on the floor and wall behind a pillar) and `Lighting_VirtualShadowDistance` (the limit of Cascade shadows). This page does not guarantee, with numbers, the degree of agreement on the screen (not verified).

## Steps

### Use standard shadows

1. Set the URP Renderer, and the Shadow Type (Hard Shadows or Soft Shadows) of the Lights you use, the same way as in standard URP.
2. Use a Forward+ Renderer. With a Forward Renderer, the shadows of point lights and spot lights do not hit Scene BRG objects ([Forward and Forward+](forward-and-forward-plus.md)).

### Use Virtual Shadows

1. Select the URP Renderer asset and add `OmniVirtualShadowsFeature` with Add Renderer Feature. You can add only one to a Renderer.
2. Decide where to use it. Either of the following:
   - Turn on **Enabled By Default** of the Feature (use it in all Scenes).
   - Attach **Omni/Rendering/Virtual Shadows Scene Switch** (Add Component) to a GameObject in the Scene where you want to use it (use it in that Scene only).
3. Set the Shadow Type of the main light (Directional Light) to Hard Shadows or Soft Shadows.
4. Attach **Omni/Rendering/Virtual Shadows Dynamic Caster** to objects that move or change shape. Once attached, only the shadow images that overlap that object's range are redrawn immediately. When the shape changes at the same position (for example, when you rebuild a mesh), call `MarkChanged` from a script.

```csharp
using UnityEngine;

public class RebuildShadowExample : MonoBehaviour
{
    [SerializeField] private Omni.OmniVirtualShadowDynamicCaster caster;

    // Call this after the mesh is rebuilt.
    public void OnMeshRebuilt()
    {
        caster.MarkChanged();
    }
}
```

The display name in the Add Renderer Feature list has not been checked on the screen (not verified). Search by the type name `OmniVirtualShadowsFeature`.

## Settings

These are the items of `OmniVirtualShadowsFeature`. The names are the Inspector display (Unity's tidied version of the names in code).

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Enabled By Default | When on, used in all Scenes. When off, used only in Scenes that have a Virtual Shadows Scene Switch | Off | On, off |
| Pages Per Frame | The upper limit of shadow pages (blocks of 128×128 pixels) drawn in one frame. The total of missing pages and stale pages | 64 | 1 or more |
| Burst When Mostly Missing | When half or more of the needed pages do not exist yet (right after startup, right after the camera jumps), removes the limit and draws everything in one frame | On | On, off |
| Physical Pages Per Axis | The number of pages on one side of the place where drawn pages are stored. At 64, 8192×8192 pixels at 32-bit depth (256 MB) | 64 | 8 to 64 (values outside the range are rounded) |
| Texels Per Pixel | The number of shadow image pixels per screen pixel. The larger, the finer. Levels step by factors of 2, so the actual value is between this value and double it | 1.33 | 0.25 to 4 (values outside the range are rounded) |
| Maximum Anisotropy | On ground seen at a shallow angle, by how many times at most the elongation of the pixel is matched to the finer side | 4 | 1 to 16 (values outside the range are rounded) |
| Minimum Depth Bias Meters | The lower limit (m) of how far objects that cast shadows are pushed away from the light. It prevents surfaces at almost the same height as the receiver from casting a mottled shadow | 0.02 | No limit |
| Refresh Pages Per Frame | The number of already-drawn pages that are redrawn in one frame (oldest first). It lets the shadows of moving objects without a Dynamic Caster catch up with a delay | 8 | 0 or more (0 means no redrawing) |
| Light Change Degrees | If the direction of the light changes by more than this angle (degrees), all the drawn pages are redrawn | 0.01 | No limit |

The following values are fixed, not settings (constants in the code).

- The number of levels is 16. The finest level covers a half-width of 4 m centered on the camera, in light coordinates, and doubles with each level. The half-width of the coarsest level is 4 × 2¹⁵ m (about 131 km).
- One level is 128×128 pages, and one page is 128×128 pixels.

## What happens when you change a setting

- **Raise Texels Per Pixel**: The edges of shadows become finer. The number of pages needed grows roughly as the square. When the storage (Physical Pages Per Axis) runs short, everything is made coarser by up to 2 levels to fit. If it still does not fit, a warning that shadows will be missing is given in the Console only once.
- **Raise Physical Pages Per Axis**: The storage grows, and shadows are less likely to go missing. Memory also grows (256 MB at 64).
- **Lower Pages Per Frame**: The load of one frame goes down, but when the camera moves, fine shadows are delayed until they are complete.
- **Set Refresh Pages Per Frame to 0**: The shadows of moving objects without a Dynamic Caster stay at their old positions.
- **Raise Light Change Degrees**: When the light moves slowly, redrawing becomes less frequent. In exchange, while the angle moved stays within this value, shadows stay in the old direction.

## Relationship to other features

- **Scene BRG**: Whether Scene BRG (batched drawing) objects are drawn into the Virtual Shadows pages without gaps has not been checked in detail (not verified). It has been checked that shadows appear.
- **Forward and Forward+**: The limit on shadows of point lights and spot lights is a limit when batched drawing is used in Forward. It is a separate matter from the Virtual Shadows of the main light.
- **Screen-space shadows**: Virtual Shadows writes its result into the URP screen-space shadows. URP Lit, shaders generated by Omni, and shaders that receive screen-space shadows can receive it as it is. A shader you write yourself must look up the screen-space shadows at the raster pixel position (if you project the physical coordinates with the camera matrix, they will not line up with the pixels after the mapping).
- **Virtual Geometry (experimental feature)**: Virtual Shadows is one of the Renderer Features that has been confirmed to work together with Virtual Geometry. However, whether the shadows of meshes drawn by Virtual Geometry go into the pages has not been checked (not verified. [Experimental features](experimental-features.md)).

## Notes

- **The target is only the Game main camera (`Camera.main`).** The Scene View and other cameras stay with URP Cascade shadows.
- **When it cannot be used**, Virtual Shadows does nothing and stays with URP Cascade shadows. The reason appears once in the Console. Reasons include: random writes (UAV) are not available, WebGPU (not supported), no main light or no shadows, and the camera is too far from the origin (more than 2⁴⁰ m). It does not make plausible shadows (Fail Closed).
- **The target light is only the main light (Directional).** It does not work for the shadows of additional lights.
- **There is no blurring of the shadow boundary (soft shadows).**
- **For 1 to 3 frames right after startup, Cascade shadows are used.** This is because the fine shadow pages wait for a readback from the GPU.
- **The shadows of moving objects without a Dynamic Caster** stay at their old positions, with redrawing in the order of Refresh Pages Per Frame, until all pages have gone around once.
- **Objects on a frame that moves inside the Logical world (such as a celestial body in orbit)** move relative to the shadow pages even when they look still, so the pages become stale every frame. There is no mechanism to fix the pages to the frame.
- **Acceptance testing on a Windows Player has not been done.** The load (the time to draw pages) has not been measured either. No numerical guidance is given.
- **Light Probe and Lightmap shadows**: Baked shadows are not covered by this page ([Light Probes, APV and lightmaps](light-probes.md)).
- **Unconverted custom shaders and SpeedTree** have a shadow-casting Pass that does not support logarithmic, so far from the origin (outside the safe range) they are in a different space from the receiving side.

## Related

- [Forward and Forward+](forward-and-forward-plus.md): shadows of point lights and spot lights
- [Lighting](lighting.md): the space lighting is evaluated in
- [Light Probes, APV and lightmaps](light-probes.md)
- [Experimental features](experimental-features.md)
- [How shadows are handled (Technical Reference)](../05_TechnicalReference/shadows.md)
- [OmniVirtualShadowsSceneSwitch](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadows-scene-switch.md)
- [OmniVirtualShadowDynamicCaster](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadow-dynamic-caster.md)
- [Troubleshooting: Rendering and lighting symptoms](../Support/Troubleshooting/rendering-and-lighting.md)
