---
id: technical.differences-from-urp
status: draft
description: A single table of the differences between standard URP rendering and Omni's logarithmic rendering in projection, depth, culling, shadows, Motion Vectors, picking, lighting, shaders, post-processing and supported environments, linked to the detailed pages.
translationOf: a8b50c9de1291537
---
# Technical differences from standard Unity rendering

This page puts the differences between standard URP rendering and Omni's logarithmic rendering (Radial) in a single table. The detailed explanation for each row is on the page in the right-hand column.

Omni's mapping **keeps the direction from the camera and maps only the distance, logarithmically** ([The radial logarithmic mapping](radial-mapping.md)). So the silhouettes and overlaps in the picture seen from a camera at the center of the mapping are the same as standard. The differences appear in depth, the position used for lighting, culling, and the mechanisms that handle them.

## Compare subtraction at large world coordinates

Keep camera and object close to one another far from the origin. Compare rounding before subtraction with computing the small offset first.

<iframe class="omni-interactive" src="../../Shared/Interactive/camera-relative/index.html" title="Compare subtraction at large world coordinates" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/camera-relative/index.html)

## Key points

- The position of a mapped object (render space) differs from the position of the Unity Transform. Standard mechanisms that depend on position (culling, picking, restoring position from depth, `Renderer.bounds`) cannot be used as they are, so Omni replaces them.
- Depth is computed per pixel and written with `SV_Depth`. It is not the standard depth, which is perspective-projected at the vertices and interpolated.
- Lighting, shadows and Light Probes are computed at the unmapped physical position, not at the mapped position.

## Symbols

| Term | Meaning |
| --- | --- |
| Standard | Drawing with the original URP shaders and Unity's standard mechanisms ("Standard Rendering" in Omni Manager) |
| Logarithmic | Drawing with Omni's Radial shaders, with the mapping applied ("Logarithmic Rendering" in Omni Manager) |
| Unmapped, logical space | The space of the true position and size of an object |
| Mapped, render space | The space the GPU uses for rasterization |

## Definition

### List of differences

| Item | Standard URP | Omni (logarithmic) | Detailed page |
| --- | --- | --- | --- |
| Source of truth for coordinates | The Unity Transform (`float`) | Logical (192-bit fixed point). The Unity Transform is a display copy | [Coordinate spaces](coordinate-spaces.md), [Logical numbers and precision](logical-numbers.md) |
| Vertex transform | The Object → World → View → Clip matrices | Receives the camera-relative difference as a mantissa and exponent, maps the distance with $F(d) = \log_2(1 + d\,M)$, and then projects | [The rendering pipeline](rendering-pipeline.md), [Vertex transform and large triangles](vertex-transform.md) |
| Projection near and far | Uses the Camera's near and far as they are | Sets a hardware near and far only while drawing. The near leans toward the side that does not clip anything behind the logical near (the center of the screen is kept a little nearer), and the far-to-near ratio is at most $2^{20}$ | [View Scale, near and far](view-scale-and-clipping.md) |
| Orthographic projection | As usual | Not mapped (identity) | [The radial logarithmic mapping](radial-mapping.md) |
| Depth | The interpolated vertex depth (fixed-function depth) | Writes the depth computed per pixel with `SV_Depth`. Every Pass that writes depth (Forward, DepthOnly, DepthNormals, Picking) writes the same value | [Depth buffer and depth precision](depth.md) |
| Depth Priming | Writes depth first, then draws color with ZTest Equal | Uses the same mechanism. It holds because every Pass writes the same depth | [Depth buffer and depth precision](depth.md) |
| Restoring position from depth (Decal, Soft Particle, Scene Depth in Fullscreen) | Reads depth as a physical distance | Applies the inverse mapping to the mapped depth to return it to a physical distance before use | [Decals](../02_UserGuide/decals.md), [Soft particles](../02_UserGuide/soft-particles.md) |
| Culling | Removes by the Renderer bounds and the frustum planes | Passes conservative per-camera bounds that always contain the mapped position. Scene BRG does not remove with planes for mapping cameras, shadows and picking | [The rendering pipeline](rendering-pipeline.md) |
| `Renderer.bounds` | The physical extent | A conservative box that is rewritten for each camera that draws. Not used for physical tests | [The rendering pipeline](rendering-pipeline.md) |
| Lighting | Computed at the World position of the vertex or pixel | Computed at the unmapped physical position and normal. A Lit path that cannot receive physical lighting data is not converted | [The space lighting is evaluated in](lighting-space.md) |
| Point / Spot Lights far from the origin | Light at the position of the Unity Transform | For each camera that draws, moved to a position near the camera and then lit | [The space lighting is evaluated in](lighting-space.md) |
| Light Probes and APV | Interpolated at the object's World position | For Scene BRG objects, interpolated at a physical point in the space where the Probes were baked. In a Scene that moves the display Root, the correspondence is specified with a space component | [Light Probes, APV and Lightmaps](../02_UserGuide/light-probes.md) |
| Shadows | The ShadowCaster and the receiving side use the World position | Both use the same physical position. The ShadowCaster and Meta Passes are not mapped | [How shadows are handled](shadows.md) |
| Screen Space Shadows | Restores the World position from depth and traces shadows | Shadows vanish with Radial depth, so the Renderer Feature's shader is replaced with the Radial version. An enabled Feature that is not connected stops a build that uses logarithmic | [How shadows are handled](shadows.md) |
| SSAO | Reads depth and normals as physical values | Replaced with the Radial SSAO | [Post-processing and motion vectors](../02_UserGuide/post-processing.md) |
| Object Motion Vectors | Computes velocity from the current and previous frame matrices | Computes velocity from the mapped positions obtained with the camera values of the current and previous frames. With no history, it does not make a false velocity | [Post-processing and motion vectors](../02_UserGuide/post-processing.md) |
| Camera Motion Vectors | URP's shared shader | Replaced with Omni's shared shader. A camera that does not map gets the same calculation as standard. The first frame and when there is no history give velocity 0. The XR version is not supported | [Post-processing and motion vectors](../02_UserGuide/post-processing.md) |
| Motion Blur | URP's Motion Blur | URP's Motion Blur blends without looking at depth. For a Scene that needs a blur that looks at depth, use `OmniMotionBlur` and `OmniMotionBlurFeature` | [Post-processing and motion vectors](../02_UserGuide/post-processing.md) |
| Picking (Scene View) | Tests hits at the position of the Unity Transform | Draws GPU IDs with the same projection and depth as the display and tests with that. Splits the result into `Hit`, `Miss` and `Unavailable` | [Picking and selection](picking.md) |
| Shaders | The original URP shaders | Radial versions of the standard URP shaders are bundled; versions of your own shaders are generated in the user's environment (both are placed in `Assets/Radial`). A Material that cannot be converted gets the diagnostic display | [Shader analysis, conversion and injection](shader-conversion.md) |
| Rendering Path | Forward, Forward+, Deferred, Deferred+ | Forward and Forward+ only. Scene BRG is not used while a Forward camera exists | [Forward and Forward+](../02_UserGuide/forward-and-forward-plus.md) |
| 2D (Sprites and the like) | As usual | Not mapped. 2D under a Logical Transform is not drawn by a mapping camera | [Limitations](../02_UserGuide/limitations.md) |
| DOTS / Entities Graphics | As usual | Out of scope in 0.1. When detected, the switch and the build stop | [The fail-closed policy](fail-closed.md) |
| Supported environments | Environments where URP runs | Shader Model 4.5 or higher. Mobile, WebGL 2, OpenGL ES 3.0 and macOS OpenGL stop a build that uses logarithmic | [Requirements](../00_Overview/requirements.md) |

### What stays the same

The following are built to be the same as standard. If they differ, it is a bug in Omni.

- The silhouettes, occlusion order and on-screen sizes of objects seen from a camera at the center of the mapping (the first-person view of the Game View and the Scene View).
- Inside the safe zone (10,000 m from the origin), position, occlusion, lighting, shadows and lightmaps give the same screen as standard.
- The picture from a camera that does not map (a camera without a RadialCamera, orthographic).

## Implementation formulas

Not applicable. The formulas are on the pages for each row.

## Limits

- The table is based on the implementation of Omni 0.1. It has not been verified that things work as the table says with any combination other than Unity 6000.7.1f1 and URP 17.7.0.
- Objects drawn by an external draw path lack picking, shadows managed by Omni, and part of the comparison display ([Connect your own GPU-driven drawing](../04_DeveloperGuide/external-draw-paths.md)).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Division of modules, draw paths, mapping values | `DevelopmentDocs/Architecture.md` | "Draw paths", "Data flow" |
| Space contracts per Pass, depth, Motion Vectors, lighting | `Assets/Omni/Core/Documentation/ShaderApi.md` | The table at the top |
| Depth Priming and the Passes that write depth, ShadowCaster and Meta, replacing Motion Vectors | `DevelopmentDocs/RadialGenerator.md` | "Drawing, depth and lighting" |
| Shadows, Screen Space Shadows, SSAO, Motion Blur, Light Probes, and that the inside of the safe zone matches standard | `DevelopmentDocs/OmniUniversalInvariants.md` | "Drawing and lighting" |
| Scene BRG culling | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs` | `ShouldFailOpenCullingView` |
| Orthographic cameras are not mapped | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `OnBeginCameraRenderingCore` |
| Picking | `Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl` | `OmniPickingVert` |
| Checks of the build target and Rendering Path | `Assets/Omni/Core/Editor/Build/OmniBuildTargetCapabilityValidator.cs`, `Assets/Omni/Core/Editor/Build/OmniForwardRenderingPathValidator.cs` | `TryValidate`, `TryValidateRenderingMode` |

## Related

- [How Omni differs from standard Unity rendering](../00_Overview/standard-vs-omni.md): an explanation without formulas (product introduction)
- [How to read the technical reference](index.md): the conventions for symbols
- [The fail-closed policy](fail-closed.md): the list of stopping conditions
- [Numerical and geometric limits](limits.md): the conditions where things start to break down
