---
id: guide.depth-fade
status: draft
description: How effects that use the Scene Depth node of Shader Graph (transparent water edges, highlighted intersections and so on) are handled under logarithmic rendering. The difference between an object's Graph and a full-screen Graph, how to use them, and the range that has not been checked.
translationOf: 8d8f7444ef08c0ec
---
# Depth fade (effects that read scene depth)

With the **Scene Depth** node of Shader Graph, you can read the distance to an object drawn on the screen and change the look by the difference from the distance to your own surface. Examples are making the edge of water transparent, or making the intersection with an object glow. With logarithmic rendering (Radial), Omni converts the Scene Depth value back to a **physical (unmapped) distance**. So you can use it with the same way of building as standard URP.

## Inspect opacity at contact

Drag the floor left or right to change its gap from the particle. Change "Camera to particle" to move both away while keeping the gap. In the right picture the opacity changes too, because the depth difference and the fade width are in different units.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=fade" title="Inspect opacity at contact" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=fade)

## Purpose

- To let a Graph that reads Scene Depth be used with the same way of building as standard URP.
- To prevent wrong results, such as water becoming too transparent or reflections disappearing, that would come from using the mapped depth (values that shrink the farther away they are) as it is.

## When to use

- To fade the edge of a water surface or a semi-transparent surface by its distance to the object behind it (Depth Fade).
- To make the line where objects intersect glow.
- To read the per-pixel distance in a full-screen effect (fog, motion blur, depth of field).

## How it works

For a fade width in metres, compare the water surface and the object behind it in the same units. With H2 active, the depth attachment stores encoded logical eye depth. Screen effects receive a texture converted to perspective depth in mapped space. Both values require conversion before you can compare them with a distance in metres.

When the Scene Depth node in a converted Graph samples a perspective camera’s depth texture, Omni recovers depth in three steps.

1. Reconstruct the mapped position from the perspective depth in the sampling texture.
2. Invert the mapping and compute depth along the camera’s forward axis.
3. Encode this depth with the Graph’s depth parameters. Eye mode returns the depth in metres.

The implementation is `OmniRadialGraphPhysicalSceneDepth` in `RadialWarpNode.hlsl`. For a pixel where nothing is drawn (a pixel whose depth is at the far limit), it returns the value as it is.

## Difference between an object's Graph and a full-screen Graph

| | Object Graph (Lit, Unlit) | Full-screen Graph (Fullscreen) |
| --- | --- | --- |
| Scene Depth value | Regular depth texture sampling uses logical Near and Far. A mesh variant that fetches tile depth directly keeps the original depth parameters | Uses logical Near and Far for a converted perspective camera |
| Per-pixel depth output | The mesh surface determines depth. Lit and Unlit Graphs have no depth output block | Enable Depth Write to supply Eye, Linear01 or Raw. When H2 is active, Omni encodes physical eye depth with H2 |
| Passes where the replacement works | Passes that request Scene Depth, such as the color (Forward) Pass | The Fullscreen Pass |
| Passes where the replacement does not work | ShadowCaster, Meta, the Decal Projector | None |

In a full-screen Graph, the logical Far Clip setting affects the Linear01 depth and the distance of pixels where nothing is drawn ([Fog](fog.md)).

## Steps

### Fade the edge of water (Depth Fade)

1. In Shader Graph, make a Lit (or Unlit) Graph with Surface Type set to Transparent.
2. Subtract the W component of a **Screen Position** node (Mode: Raw) from a **Scene Depth** node (Sampling Mode: Eye), using a Subtract node. That is, from Scene Depth (the distance to the object behind), subtract the distance to your own surface.
3. Divide the result by the fade distance (in metres) and clamp it to 0 to 1 with Saturate. Multiply this into Alpha (or the color).
4. Turn on Depth Texture on the Camera you use (or in the URP settings).
5. Switch to Logarithmic Rendering ([Switching to logarithmic rendering](../01_QuickStart/switch-to-radial.md)). Omni converts the Graph for logarithmic rendering.
6. In the Shaders tab of the Omni Manager, check the warnings for this Graph.

This is the usual way of building it in standard URP. There is nothing to change for Omni. The fade distance acts in physical (unmapped) metres.

### Use it in a full-screen effect

1. Make a Fullscreen Shader Graph and read the per-pixel distance with a Scene Depth node.
2. Assign that Material to the Full Screen Pass Renderer Feature of the Renderer.
3. Switch to Logarithmic Rendering. Omni converts the Graph and converts the Scene Depth value back to a physical distance.

The sample is the verification Scene `GraphEffect_FullscreenDepth` (a sphere and a ring drawn by full-screen ray tracing intersect the floor, pillar and box meshes by depth).

## Settings

Depth Fade has no Omni settings. The following are standard URP settings.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Sampling Mode of the Scene Depth node | Eye (forward depth in metres), Linear01 (0 to 1), Raw (encoded with the Graph’s depth parameters) | As set in Shader Graph | Eye, Linear01, Raw |
| Depth Texture of the Camera | Needed to read Scene Depth | As set in the Camera | On or off |
| Logical Far Clip of RadialCamera (`farClip`) | In a full-screen Graph, decides the basis of Linear01 and the distance of pixels where nothing is drawn | About 3.96×10²⁸ m (practically unlimited). When Omni Manager adds the component automatically, it is the Far of the original Camera | A value larger than the logical Near Clip |

## Result of changing the settings

- **Raw mode** returns the converted Scene Depth value for the Graph. Do not apply H2 decoding a second time. Use Eye for a fade width in metres.
- **Using Linear01 (full-screen Graph)**: if you leave the logical Far Clip at its default, the value is close to 0 at most pixels. To build an effect decided by distance, set the logical Far Clip or use Eye.

## Relation to other features

- **Soft particles**: the same idea (converting depth back to a physical distance) is also used for Soft Particles in VFX Graph ([Soft particles](soft-particles.md)).
- **Decals**: the Decal Projector is outside this replacement and restores the position of the receiving surface by another method ([Decals](decals.md)).
- **Shader Graph conversion**: for the range of Graph conversion and how to read the warnings, read [Shader Graph](shader-graph.md).
- **Post-processing**: for the standard effects that read depth (SSAO and so on), read [Post-processing and Motion Vectors](post-processing.md).

## Notes

- **An object Graph cannot output depth.** In an effect that draws the inside of a shell mesh by ray tracing (a black hole, a volumetric nebula), what is in front and what is behind is decided by the depth of the shell's surface. An object inside the shell that is behind the center should be hidden, but it is not. Make the shell a size that does not overlap other objects, or use a full-screen Graph.
- In a **Graph that does not request Scene Depth**, the replacement is not applied. Put a Scene Depth node in the Graph so that it requests the depth texture. Merely calling `SampleSceneDepth` inside a Custom Function does not request the depth texture.
- With an **orthographic camera**, the replacement does not work and the depth stays at its original value.
- In a **rendering where the eye is not at the center of the mapping** (the observer camera, the comparison display in the Scene View), Scene Depth in an object Graph is supported in the implementation (it corrects for the shift of the eye position and converts back), but it has not been checked (unverified).
- Whether a **Graph that uses the matrix of a Transform node for an object farther than the safe zone (10 km)** is drawn correctly has not been checked (unverified).
- For the **Scene Color node** and the contents of a Custom Function, there are no static checks or warnings. If you use them, check on a real screen at long distances.

## Related

- [Soft particles](soft-particles.md)
- [Fog](fog.md)
- [Shader Graph](shader-graph.md)
- [Decals](decals.md)
- [Post-processing and Motion Vectors](post-processing.md)
- [The depth buffer and depth precision](../05_TechnicalReference/depth.md)
- [When building a Shader Graph (developer guide)](../04_DeveloperGuide/shader-graph.md)
