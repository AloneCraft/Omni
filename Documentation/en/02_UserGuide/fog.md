---
id: guide.fog
status: draft
description: "At what distance URP Fog is computed under logarithmic rendering: converted Shaders put the physical position into the same formula as standard, what has been checked, and how to use full-screen fog."
translationOf: 3a24272855a19859
---
# Fog

Standard URP Fog (the fog set in Environment in the Lighting window) also works with logarithmic rendering (Radial). However, **the distance at which** the fog strength is computed differs by shader type. This page separates what was confirmed by reading the implementation from what has not been confirmed.

## Purpose

- To know whether fog works with the same settings as standard URP (Mode, Color, Start, End, Density) and with the same sense of distance.
- To know how to use full-screen fog (a Full Screen Pass and a Fullscreen Shader Graph) with logarithmic rendering.

## When to use

- When the fog looks different in density after you switch a standard Scene to logarithmic rendering.
- When you want full-screen fog to act on distant celestial bodies and scenery too.

## In which space the fog distance is decided

Standard URP Fog is computed from the **depth** seen from the camera (the distance along the camera's forward direction, not the straight-line distance to the line of sight) minus Near. For Linear, Start and End act on this value; for Exponential, Density does.

With logarithmic rendering, objects are drawn at their mapped (render-space) positions. If the fog were computed from the mapped depth, distant fog would look thinner than in standard, because the mapped depth shrinks the farther away it is. So Omni does the following for each shader type.

| Path | Where the fog is computed | State |
| --- | --- | --- |
| Converted URP Lit (Forward), Simple Lit, Unlit, Baked Lit | Per pixel, from the **physical (unmapped) position** | Confirmed by a test. A panel 300 m away was rendered straight ahead and 40 degrees to the side, with Linear and Exponential Squared, and gave the same colour as standard URP |
| Texture grass and Billboard grass on a Terrain | Per pixel, from the **physical position** | Confirmed by a test. The grass shader on a panel 300 m away, straight ahead and 40 degrees to the side, with Linear, Exponential and Exponential Squared, gave the same colour as standard URP Simple Lit. Unverified on screen with grass planted on a Terrain |
| Converted URP Terrain Lit, SpeedTree 8, SpeedTree 7 | Per pixel, from the **physical position** | Confirmed in the implementation. Unverified on screen |
| Converted URP Particles Lit, Particles Simple Lit, Particles Unlit | Per pixel, from the **physical position** | Confirmed in the implementation. Unverified on screen |
| The Fog node in Shader Graph | From the physical world position and the View matrix (a standard URP function) | Read from the implementation's description. Unverified on a real screen at long distances |
| Fog that a full-screen Graph (Fullscreen) computes from Scene Depth | Converts the Scene depth back to a physical distance, then computes | Confirmed in the implementation. Read "Full-screen fog" below |

The standard shaders of URP 17.7 compute fog per pixel, from the depth of the pixel (URP's `BlendDistanceFog`). Shaders converted by Omni pass the depth computed from the physical position to the same fog formula, instead of the mapped depth (for example, URP's `BlendDistanceFogFromEyeDepth`).

The next diagram stands four identical posts at different distances and compares how thick the fog is on each. The graph at the top shows the real distance to a post (horizontal axis) and the fog density (vertical axis). Drag a number on the graph to change that post's distance. The three pictures below draw the same four posts with the fog of standard URP, the logarithmic Shader converted by Omni, and fog computed from the depth after mapping. Standard and Omni pass "the real distance to the post" to the fog formula, so they fade the same way. The depth after mapping stays small even far away, so using it as is leaves far posts without fog. This diagram is drawn with the same formula; it does not run the real Shaders.

<iframe class="omni-interactive" src="../../Shared/Interactive/fog-space/index.html" title="Standard fog and logarithmic fog, with the same settings" loading="lazy" height="720"></iframe>

If the diagram does not appear, [open the interactive diagram on its own](../../Shared/Interactive/fog-space/index.html).

## Steps

### Use standard Fog

1. Open Window > Rendering > Lighting and turn on Fog in the Environment tab.
2. Set Mode (Linear, Exponential, Exponential Squared), Color, Start and End (Linear), and Density (Exponential types) in the same way as in standard URP. The unit of distance is the physical (unmapped) metre.
3. In the Scene View and Game View, compare how it looks with Standard Rendering and with Logarithmic Rendering.

### Use full-screen fog

1. In a Fullscreen Shader Graph, build the fog with the Scene Depth node.
2. Assign that Material to the Full Screen Pass Renderer Feature of the Renderer.
3. Switch to Logarithmic Rendering. Omni converts the Graph for logarithmic rendering. The depth that the Scene Depth node reads is converted from the mapped depth back to a physical distance.
4. In a Scene where you want the fog to act far away, set the logical Far Clip (`farClip`) of RadialCamera to the distance where you want the fog to stop (see the next section).

## Settings

The fog fields are the standard URP settings. Omni adds no settings of its own. There is one Omni setting that matters for logarithmic rendering.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Fog (Lighting window) | Whether fog is on, Mode, Color, Start and End, Density | As set in Unity | As set in Unity |
| Logical Far Clip of RadialCamera (`farClip`) | The distance of the far plane (m, logical space) when full-screen fog and similar read Scene Depth. Pixels where nothing is drawn (the sky, for example) are read as being at this distance | About 3.96×10²⁸ m (the largest representable value, practically unlimited). When Omni Manager adds the component automatically, it is the Far of the original Camera | A value larger than the logical Near Clip |

## Result of changing the settings

- **Leaving the logical Far Clip at its default**: the "far plane" of Scene Depth becomes extremely far. The value of depth scaled from 0 to 1 (Linear01 Depth) is a ratio to the far plane, so it is close to 0 at almost every pixel. A Graph that decides the fog density from Linear01 depth shows almost no fog.
- **Setting the logical Far Clip to the distance where you want the fog to stop**: Linear01 depth becomes a ratio to that distance. You can build fog with the same feel as setting the Camera's Far in standard URP. Pixels where nothing is drawn are treated as the farthest point (this distance).
- **A Graph that builds fog from Eye depth (in metres)**: it is not affected by the logical Far Clip. The physical distance is used as it is.

## Relation to other features

- **Depth Fade**: it is the same in that it reads Scene Depth. For the difference between an object's Graph and a full-screen Graph, read [Depth Fade](depth-fade.md).
- **View Scale and Near/Far**: the logical Far Clip also affects culling (the range beyond which nothing is drawn). Read [View Scale and Near/Far](../05_TechnicalReference/view-scale-and-clipping.md).
- **Shader types**: for the shaders that can be converted and those that cannot, read [Shader conversion](shader-conversion.md).

## Notes

- If, on a path marked "unverified" in the table above, you feel the fog density differs from standard, either replace that shader with a Lit that computes fog from the physical position, or use full-screen fog.
- How full-screen fog looks in a rendering where the eye is not at the center of the mapping (the observer camera, the comparison display in the Scene View) has not been checked (unverified).
- On the development side, there is a record that full-screen fog gave an image close to standard in an external sample Scene (Oasis). This Scene is not in the distribution, so you cannot reproduce it in your environment. No numbers are given.
- A procedure for checking pixel-by-pixel agreement of a Scene that contains fog, using a verification Scene in the distribution, has not been prepared yet.

## Related

- [Depth Fade](depth-fade.md)
- [Soft particles](soft-particles.md)
- [Post-processing and Motion Vectors](post-processing.md)
- [The depth buffer and depth precision](../05_TechnicalReference/depth.md)
- [The space in which lighting is evaluated](../05_TechnicalReference/lighting-space.md)
- [Troubleshooting](../Support/Troubleshooting/index.md)
