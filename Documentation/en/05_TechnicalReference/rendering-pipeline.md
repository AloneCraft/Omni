---
id: technical.rendering-pipeline
status: draft
description: How Omni prepares the mapping values per camera, hands them to regular Renderers, Scene BRG, Terrain, VFX and external draw paths, and draws on the GPU, with the split of work between CPU and GPU.
translationOf: d69d1557a0c3b770
---
# The rendering pipeline

Omni **prepares the mapping values once per camera on the CPU, and every draw path reads the same values to apply the mapping on the GPU**. This page defines that flow and the CPU/GPU split, to the extent you need to build your own rendering.

The mapping formula itself is in [The radial logarithmic mapping](radial-mapping.md).

## Key points

- The mapping values (the center of the mapping, the View Scale $M$, and the hardware near and far) are fixed per camera, just before URP renders the camera. Even if a Game View and a Scene View exist in the same frame, their values do not mix.
- The CPU computes the **difference** between an object and the center of the mapping in high precision (unmapped, logical space) and passes it as a finite mantissa and a power-of-two exponent. From these values the GPU maps the vertices, computes per-pixel depth, and does lighting at the physical position.
- There are five draw paths (regular Renderers, Scene BRG, Terrain, VFX Graph, external draw paths). Every path satisfies the same space contract (position, depth, lighting, picking).

## Symbols

| Symbol | Meaning | Unit |
| --- | --- | --- |
| $\mathbf{p}$ | Position of a point on an object (logical space, unmapped) | m |
| $\mathbf{c}$ | Center of the mapping. Normally the position of the camera that is rendering (logical space, unmapped) | m |
| $\Delta\mathbf{p}$ | Position relative to the center. $\Delta\mathbf{p} = \mathbf{p} - \mathbf{c}$ (unmapped) | m |
| $\mathbf{m},\ k$ | The mantissa (three single-precision components) and the exponent (an integer) when $\Delta\mathbf{p}$ is written as $\mathbf{m}\cdot 2^{k}$ | none |
| $M$ | View Scale. $M = n / n_L$ ($n$ is the camera near, $n_L$ is the logical near) | Unity distance units ÷ m |
| $n_{hw},\ f_{hw}$ | The hardware near and far set on the camera only while drawing (render space) | Unity distance units |
| $\mathbf{p}'$ | Mapped relative position (render space) | Unity distance units |

## Definition

### The flow

![A flow diagram with stages 1 to 4 and 5a to 5e in the CPU band and stages 6 to 9 in the GPU band. A dotted line runs from 3 to 5b.](../../Shared/Diagrams/pipeline-flow.svg)

| Stage | What happens | Space |
| --- | --- | --- |
| 1 | The source of truth for position, rotation and scale (`Position3`, `Quaternion`, [Logical Transform](../02_UserGuide/logical-transform.md)). Huge absolute coordinates are kept as they are | Logical space |
| 2 | Per-camera preparation. Decides the source of the mapping and whether to map, and sets the hardware near and far | — |
| 3 | Distribution of values. Distributes the per-camera values (the camera packet) to shaders and publishes an identical [ViewSnapshot](../APIReference/CSharp/Runtime/rendering/view-snapshot.md) | Unmapped difference |
| 4 | Unity's standard culling. Uses conservative bounds made per camera (a box that always contains the mapped positions) | Render space |
| 5a to 5e | Each draw path hands the values to its objects and issues draw commands (table below) | — |
| 6 | Vertex mapping $\mathbf{p}' = \hat{\mathbf{u}}\,F(d)$ | Render space |
| 7 | Writes the depth computed per pixel to `SV_Depth` ([Depth buffer and depth precision](depth.md)) | Render space |
| 8 | Lighting is computed at the unmapped physical position ([The space lighting is evaluated in](lighting-space.md)) | Physical position |
| 9 | Game View, Scene View, Player, and picking in the Scene View ([Picking and selection](picking.md)) | — |

The dotted line from 3 to 5b means that Scene BRG culling reads the ViewSnapshot by the Entity ID of the camera component. The unit is the Camera component, not the Camera GameObject.

### Per-camera preparation (stage 2)

The preparation runs just before URP renders the camera (`beginCameraRendering`).

1. **Decide the source of the mapping.** Search in the following order and use the first one found.
   1. The camera's own enabled [RadialCamera](../APIReference/CSharp/Runtime/components/radial-camera.md)
   2. A registered observer camera ([RadialObserverRig](../APIReference/CSharp/Runtime/observer/radial-observer-rig.md) and others; the center of the mapping and the eye are at different positions)
   3. The mapping source the Editor gives to the Scene View
2. **Decide which cameras do not map.** In any of the following cases, the identity (the do-not-map value) is distributed. The values are not left undistributed; the identity is written, so that the previous camera's values do not remain.
   - Logarithmic rendering is disabled
   - No source of the mapping is found
   - The camera is orthographic
3. Cameras of the Preview and Reflection types also receive the do-not-map value.
4. **Things moved before culling.** Point Lights and Spot Lights far from the origin are temporarily placed near that camera. For a long triangle that has [OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md), the part near the viewpoint is cut out on the CPU.
5. **Decide the hardware near and far.** The near is leaned toward the side that does not clip anything behind the logical near, and the far is widened until the target fits ([View Scale, near and far](view-scale-and-clipping.md)). Both are set only while drawing and are restored when drawing ends.

### Draw paths (stage 5)

| Path | Target | How values are received | Main conditions |
| --- | --- | --- | --- |
| 5a Regular Renderer | MeshRenderer and others that have a Radial-compatible Material | An ordinary opaque MeshRenderer is drawn with only the values shared by the camera and Unity's object matrix (Renderers are not scanned per camera). Objects under a Logical Transform and special objects get the mantissa and exponent written into a per-Renderer MaterialPropertyBlock | An object under a Logical Transform whose Material is not Radial-compatible is not drawn by a mapping camera ([The fail-closed policy](fail-closed.md)) |
| 5b Scene BRG | Draws the Scene's Renderers together with BatchRendererGroup ([Scene BRG (batched rendering)](../02_UserGuide/scene-brg.md)) | Per-object values are placed in a GPU buffer and the ViewSnapshot is read at culling time | Not used while any camera is drawn with a URP Forward Renderer; 5a draws instead ([Forward and Forward+](../02_UserGuide/forward-and-forward-plus.md)) |
| 5c Terrain | The surface of a Terrain | Creates and draws patches that are not saved | A Terrain with five or more layers gets no patches and is drawn as a Unity Terrain. Patches are hidden while no camera maps ([Terrain and vegetation](../02_UserGuide/terrain.md)) |
| 5d VFX Graph | The output of a Visual Effect | Code injected into the output shader at import reads the values shared by the camera. A VFX far from the origin reads its values from a per-camera table (at most 32 entries) | A Renderer's MaterialPropertyBlock does not reach the VFX output ([VFX Graph](../02_UserGuide/vfx-graph.md)) |
| 5e External draw path | Your own drawing that Omni does not collect | Register the requirements with `ExternalDrawPaths.Register` and use the per-camera values ([Connect your own GPU-driven drawing](../04_DeveloperGuide/external-draw-paths.md)) | Picking, shadows managed by Omni and part of the comparison display cannot be used on an external path |

### CPU and GPU split

![A diagram with expressions 1 to 5 in the CPU column and 6 to 10 in the GPU column. Arrows from 2, 3 and 4 go to the GPU column, passing m, k, log₂M, n_hw and f_hw.](../../Shared/Diagrams/gpu-cpu-split.svg)

| No. | Side | What it does |
| --- | --- | --- |
| 1 | CPU | Computes the difference $\Delta\mathbf{p}$ between the object and the center of the mapping in 192-bit fixed point (Q95.96) ([Logical numbers and precision](logical-numbers.md)) |
| 2 | CPU | Splits $\Delta\mathbf{p}$ into the mantissa $\mathbf{m}$ and the exponent $k$. Huge absolute coordinates are never made `float` |
| 3 | CPU | Computes $\log_2 M$. $M$ itself is not passed |
| 4 | CPU | Decides the hardware near and far. Keeps the far-to-near ratio at $2^{20}$ or less ([Numerical and geometric limits](limits.md)) |
| 5 | CPU | Builds the conservative bounds handed to Unity's standard culling |
| 6 to 8 | GPU | For each vertex, computes the mapping quantity $x$ and the mapped distance $F$, then projects to clip space |
| 9 | GPU | For each pixel, computes the mapping again and writes depth |
| 10 | GPU | Computes lighting at the physical position. Normals are transformed by the inverse transpose of the Jacobian $J$ |

## Implementation formulas

### Values shared by the camera

The curve value distributed to shaders (`_OmniRadialCamera_Curve`, and `_RadialGlobal_*` on the Material side) has the following four components ([Global properties](../APIReference/ShaderProperties/globals.md)).

| Component | Value |
| --- | --- |
| x | The mapping coefficient $S$. Always 1 |
| y | Whether to map. 0 = map (`OMNI_RADIAL_MODE_SMOOTHLOG`), −1 = do not map (`OMNI_RADIAL_MODE_IDENTITY`) |
| z | Reserved (0) |
| w | $\log_2 M$ |

Shaders do not read x and z.

### Per-object values

$$
\Delta\mathbf{p} = \mathbf{p} - \mathbf{c} \quad(\text{computed in logical-space fixed point}), \qquad \Delta\mathbf{p} = \mathbf{m}\cdot 2^{k}
$$

The quantity the GPU feeds into the mapping is $x = \log_2\lVert\mathbf{m}\rVert + k + \log_2 M$. The formulas from here on are the same as "The forms the implementation evaluates" in [The radial logarithmic mapping](radial-mapping.md).

- The object's Unity Transform (`float`) is a display copy (proxy), not the source of truth. The position of an object far from the origin is not derived from the Unity Transform.
- The camera position is not passed to the GPU as `float` absolute coordinates either. Projection uses only the per-object relative position and a camera-relative reference.
- An external draw path can create the same per-object values with `Omni.Rendering.Radial.DrawTransform.TryCreate`.

### Renderer bounds

While mapping is active, `Renderer.bounds` can vary by camera. For intersection, containment and distance tests, use the physical bounds from before the rendering overrides.

In URP Forward, a monoscopic perspective camera centered on its own warp uses physical bounds for meshes that Unity can safely cull at the normal drawing distances. This includes a `SkinnedMeshRenderer` with an ordinary Unity skeleton and only opaque materials. Omni uses the current bounds that follow the bones or the custom bounds set by the application. This prevents an expanded culling box from selecting a distant Reflection Probe. A skeleton with any transparent material keeps the mapped center for sorting.

For a standard Renderer using per-camera bounds with Light Probes set to `Blend Probes`, no Anchor Override, and no static lightmap, Omni preserves the original bounds center. The culling box expands around that center to contain the mapped geometry. Unity uses that center to sample Light Probes.

## Limits

- The only URP Renderers supported are Forward and Forward+. Deferred and Deferred+ cannot be used ([The fail-closed policy](fail-closed.md)).
- While any camera is drawn with a URP Forward Renderer, Scene BRG is not used. Forward's additional lights are passed as a per-object list, and BatchRendererGroup objects cannot read that list.
- Drawing with DOTS and Entities Graphics is outside logarithmic rendering in 0.1.
- XR camera MotionVectors are not supported.
- 2D Renderers (Sprites and the like) are not mapped.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The order of per-camera preparation, how the mapping source is decided, the conditions for the identity | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `OnBeginCameraRendering`, `OnBeginCameraRenderingCore` |
| Ordinary MeshRenderers drawn with shared values only; writing the MaterialPropertyBlock | Same file | The class comment, `WriteRadialTransformParameters`, `WriteGpuFrameParameters` |
| Moving distant lights | `Assets/Omni/Core/Runtime/Render/RadialLightPresentation.cs` | `Prepare` |
| Cutting out long triangles | `Assets/Omni/Core/Runtime/Render/OmniNearPatchSystem.cs` | `Prepare` |
| The per-camera ViewSnapshot | `Assets/Omni/Core/Runtime/Render/RadialViewRegistry.cs` | `TryGetCurrent` |
| Scene BRG culling | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs` | `ShouldFailOpenCullingView` |
| Scene BRG is not used while a Forward camera exists | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchRendererService.cs` | `FindForwardPerObjectLightCamera`, `BlockForForwardRendering` |
| Terrain patches | `Assets/Omni/Core/Runtime/Render/RadialTerrainPatchRegistry.cs` | `RadialTerrainBackendState` |
| The table for distant VFX | `Assets/Omni/Core/Runtime/Render/RadialVfxAnchorTable.cs` | `Capacity` (32) |
| The entry point for external draw paths | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs` | `Register` |
| Conservative bounds | `Assets/Omni/Core/Runtime/Render/RadialRendererBoundsRegistry.cs` | The class comment |
| Components of the curve value | `DevelopmentDocs/Architecture.md` | "Draw paths" |
| Division of modules and data flow | `DevelopmentDocs/Architecture.md` | "Data flow" |

## Related

- [The radial logarithmic mapping](radial-mapping.md): the formulas for stages 6 and 7
- [Coordinate spaces](coordinate-spaces.md): logical space and render space, camera-relative
- [View Scale, near and far](view-scale-and-clipping.md): how the hardware near and far are decided
- [Technical differences from standard Unity rendering](differences-from-urp.md): the list of differences from standard URP
- [Render pipeline settings](../02_UserGuide/rendering-pipeline.md): choosing between draw paths (User Guide)
- [Connect your own GPU-driven drawing](../04_DeveloperGuide/external-draw-paths.md): build 5e yourself
