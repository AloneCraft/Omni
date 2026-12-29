---
id: support.troubleshooting-rendering
status: draft
description: "The causes and fixes for five symptoms: lights do not light objects, the build stops, Light Probe brightness differs, a large surface covers nearby objects, and a huge sphere looks angular."
translationOf: 44c938008ddd57bf
---
# Rendering and lighting symptoms

This page lists five symptoms that often look like bugs in rendering and lighting, with their causes and fixes. Behaviors that also occur in standard Unity are not changed on the Omni side. So these pages describe workarounds.

## Isolate a distance-space error in shading

Compare the same geometry on both sides and read its distance to the lamp. Distinguish this space-mixing example from the renderer settings and light limits discussed below.

<iframe class="omni-interactive" src="../../../Shared/Interactive/lighting-space/index.html" title="Isolate a distance-space error in shading" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../../Shared/Interactive/lighting-space/index.html)

## With Forward, point lights, spotlights and their shadows do not light objects

- **Symptom**: With the URP Renderer set to Forward, point lights, spotlights and their shadows do not light objects drawn in batches (Scene BRG). Only the main directional light (and its shadow) lights them.
- **Cause**: Forward passes point lights and spotlights to the shader as a per-object light list. Objects drawn with BatchRendererGroup do not have this list. Forward+ divides the screen into tiles and assigns lights to them, so it does not need the list.
- **How to check**: Check that the Rendering Path of the Renderer in the URP asset is Forward. While a Forward camera exists, Omni stops Scene BRG and draws with the normal Renderer (Legacy). In normal rendering, point lights, spotlights and their shadows do light objects.
- **Fix**: If you want fast batch rendering and all the lights, set the Rendering Path to **Forward+**. If Forward is fine for you, you do not need to do anything. However, in normal rendering, reflections and the choice of Light Probes may differ from standard Unity.
- **In standard Unity**: The behavior is the same. Even when a plain BatchRendererGroup draws the standard URP/Lit without Omni, point lights and spotlights did not light objects in Forward (verification Scene `ForwardLightingPaths`, Unity 6000.6.4f1, URP 17.6). The light contribution, with normal rendering as 1, is as follows.

  | Renderer | Main light | Point light | Spotlight |
  | --- | --- | --- | --- |
  | Forward | 0.95 (lit) | 0.00 (not lit) | 0.00 (not lit) |
  | Forward+ | 0.95 (lit) | 0.97 (lit) | 0.93 (lit) |

  Shadows behave the same way. With Forward, shadows of point lights and spotlights are not drawn.

For details, see [Forward and Forward+](../../02_UserGuide/forward-and-forward-plus.md).

## Using a Deferred/Deferred+ Renderer makes the build stop

- **Symptom**: The Player Build of a Scene that contains a RadialCamera stops, citing a Deferred or Deferred+ Renderer. It also stops because of a Renderer in a quality level that is not used.
- **Cause**: When one Deferred Renderer exists, URP adds the GBuffer pass to every shader, even unused ones, and increases the number of shader variants (versions that differ in their keyword combinations). Omni 0.1 supports only Forward and Forward+.
- **How to check**: The message shown when the build stops lists the URP asset to fix (its Renderer and asset path) and the quality level.
- **Fix**: Set the Renderer of the URP asset that the build quality level refers to, to Forward or Forward+.
- **In standard Unity**: Deferred itself can be used in standard Unity. What does not work is combining it with Omni's logarithmic rendering.

## Light Probe lighting differs from standard when the display Root is moved

- **Symptom**: In a Scene where the display Root has been moved away from where the Light Probes were baked, the brightness of objects lit by Light Probes differs from standard Unity.
- **Cause**: The process that maps the Light Probe interpolation back to the position in the baked space exists only for MeshRenderers drawn with Scene BRG. Normal rendering (Legacy) keeps the standard Unity interpolation.
- **How to check**: Check whether the object is drawn with Scene BRG, in the "Batched rendering (BRG)" tab of the Omni Manager.
- **Fix**: In a Scene that has objects lit by Light Probes, draw them with Scene BRG (Forward+). When you bake Reflection Probes, bake them with Omni's Scene BRG too. In a Scene that moves its display Root, check the correspondence between the Root and the baked space before the Player Build, and stop the build if they do not match. Extending the correspondence for Light Probes is planned for ver0.2. This is a plan and is not implemented yet.
- **Where to bake**: Bake Lightmaps, Light Probes and Reflection Probes with the placements near the origin (inside the 10,000 m safety zone). Unity bakes with positions in its Transform (float), so baking far from the origin rounds the positions, and the light positions and shadows shift. Moving the baked objects far away later with a display Root is not a problem.
- **In standard Unity**: Standard Unity does not use this way of moving Roots, so the symptom does not occur. It is specific to Omni.

For details, see [Light Probes](../../02_UserGuide/light-probes.md).

## A very large flat surface covers nearby objects

- **Symptom**: A very large surface, such as a floor made by scaling Unity's standard Plane 50 times, covers nearby objects and platforms. Sometimes nothing appears.
- **Cause**: When one triangle spans a range where the mapping bends strongly (beyond about 1/M in logical distance), the per-vertex mapping breaks coverage and depth.
- **How to check**: In the verification Scene `Fixtures/Depth/D04_HugeFloorLimit`, you can examine the difference that depends on the number of subdivisions.
- **Fix**: Build large surfaces by subdividing them finely. For the floor of one Scene, splitting it into 200 by 200 gave the same image as standard.
- **In standard Unity**: This does not happen. It is specific to Omni (Radial) and is treated as a known limit.

### Limit for very long objects

In Scene BRG on DX12, depth is built from the intersection of the surface and the line of sight (the face-plane method), and the distance to the surface is measured in Mesh coordinates. (Normal rendering with the converted URP Lit and similar shaders uses the same method. The values below were measured with Scene BRG.) A column made by stretching a small Mesh with a Logical scale is drawn correctly up to 10²¹ m long. The following cases break (verification Scene `Fixtures/Depth/D06_FacePlanePrecisionLimit`, checked in Edit Mode on 2026-11-13).

- A column 10²⁴ m or longer. It becomes a thin line or is not drawn at all.
- A Mesh whose vertices are offset 10⁸ m or more from the Mesh origin. Its thickness is crushed by the float steps. Do not bake positions far from the origin into the Mesh. Place them at Logical positions instead.
- A column 10⁹ m or longer that is tilted. As you approach it, coverage breaks, and it covers a wide area of the screen. Vertex positions are float, so the position of an edge joining distant vertices shifts by about "length × 6×10⁻⁸". Split long, tilted objects.

## A huge sphere, Jupiter-sized or Saturn-sized, looks angular

- **Symptom**: When you approach a huge sphere the size of Jupiter or Saturn, the sphere looks angular, like a box.
- **Cause**: The ratio of the magnification in the depth direction to the magnification in the sideways direction changes greatly with distance. A method that warps each vertex cannot avoid this mathematically.
- **How to check**: If the sphere still looks angular even when it is finely subdivided, this is the symptom.
- **Fix**: No proven workaround exists. Accept it as a known limit. Another method that keeps the shape would shift the spacing between separate spheres. So it was not adopted, in favor of accurate spacing.
- **In standard Unity**: This does not happen. It is specific to Omni.

## Related

- [Troubleshooting](index.md)
- [Nothing shows or nothing changes](not-visible.md)
- [Forward and Forward+](../../02_UserGuide/forward-and-forward-plus.md)
- [Light Probes](../../02_UserGuide/light-probes.md)
- [Technical reference: Limits](../../05_TechnicalReference/limits.md)
- [Known issues](../KnownIssues/index.md)
- [Report an issue](report-an-issue.md)
