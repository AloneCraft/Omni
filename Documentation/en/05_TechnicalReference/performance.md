---
id: technical.performance
status: draft
description: A qualitative account of the work Omni's logarithmic rendering adds compared with standard URP rendering (CPU, vertices, pixels, build) and how to measure performance. Measured comparisons under matched conditions are not published yet.
translationOf: b0daa0260cc4000e
---
# Performance characteristics and benchmarks

This page explains **where Omni's logarithmic rendering adds work** compared with standard URP rendering, and shows how to measure it in your own Scene.

**About numbers**: At the time this page was written (2026-11-28), no measurement comparing standard and logarithmic rendering with the same machine, version, Scene and Run ID has been published. For that reason no benchmark numbers are given. The increases are described qualitatively.

## Key points

- The main candidates for cost are writing per-pixel depth (`SV_Depth`) and the per-pixel recomputation of the mapping that it needs. A shader that writes `SV_Depth` cannot use the GPU's early depth test (early-Z).
- The CPU prepares the mapping values once per camera, and writes per-Renderer values for objects such as those under a Logical Transform. The cost grows with the number of cameras and the number of such objects.
- On a mapping camera, culling becomes conservative (fewer objects are removed), and Scene BRG does not remove objects with culling planes.

## Symbols

| Symbol | Meaning |
| --- | --- |
| $N_c$ | Number of cameras drawn in one frame (Game View, Scene View, Reflection Probe cameras, and so on) |
| $N_p$ | Number of objects that get per-Renderer values written (objects under a Logical Transform, special objects) |
| $N_v,\ N_f$ | Number of vertices, number of pixels (fragments) |

## Definition

### Added work

This is the list of added work, with standard URP rendering as the baseline. The amounts vary greatly with the Scene.

| Where | Added work | How it grows |
| --- | --- | --- |
| CPU (per camera) | Resolving the source of the mapping, deciding the hardware near and far, distributing the values shared by the camera, publishing the ViewSnapshot | Proportional to $N_c$ |
| CPU (per object) | Composing the pose of objects under a Logical Transform (192-bit fixed point), writing the mantissa and exponent values (MaterialPropertyBlock) | About $N_c \times N_p$. Ordinary opaque MeshRenderers are not scanned per camera |
| CPU (culling) | Builds conservative bounds per camera and hands them to Unity's standard culling. Because the box always contains the mapped position, fewer objects can be removed than in standard | Proportional to the number of objects |
| CPU (special objects) | Moving distant Point / Spot Lights, and cutting out the long triangles of [OmniNearPatch](../APIReference/CSharp/Runtime/components/omni-near-patch.md) (double precision) | Proportional to the number of targets |
| GPU (vertex) | The mapping computation (including $\log_2$ and $2^{x}$), and values for returning face attributes to physical perspective interpolation | Proportional to $N_v$ |
| GPU (pixel) | Recomputing the mapping to get depth, restoring the physical position and view ray, and writing `SV_Depth` | Proportional to $N_f$. Larger with more overdraw |
| GPU (depth pre-pass) | Every Pass that writes depth (DepthOnly, DepthNormals) also writes `SV_Depth` with the same mapping | Proportional to the pixel count of the depth Passes |
| GPU (face-plane method) | In a face-plane method SubShader, the intersection of the face plane and the view ray is computed per pixel | Proportional to the pixel count of the target Materials |
| GPU (Scene BRG) | For mapping cameras, shadows and picking, objects are not removed with culling planes, and all resident objects are output | Proportional to the number of resident objects |
| Build | For each URP shader, at most three: the original, the Radial version and the one for Scene BRG. The Radial version adds a selection Pass. The number of keywords is the same as the original | Addition to the number of shaders (not multiplication) |
| Editor | Generating shaders at the switch to logarithmic, and preparing Materials for Scene BRG | The first switch is heavy. There is no measurement under controlled conditions |

- Turning Radial on or off is done by a run-time value, not by a keyword. So the number of variants does not double because of Radial. Instead, the cost of `SV_Depth` and the per-pixel recomputation remains even for cameras that do not map and for objects that use the identity.
- The mapping and depth do not change with quality level. Omni has no quality tiers, so there is no setting that simplifies the mapping to make it faster.

### Ways to reduce it

For none of these has the size of the effect been measured. Measure before and after in your own Scene.

| Method | Purpose |
| --- | --- |
| Use Forward+ for the URP Renderer | While any camera is drawn with a Forward Renderer, Scene BRG is not used and regular Renderers draw. With Forward+, Scene BRG can draw ([Forward and Forward+](../02_UserGuide/forward-and-forward-plus.md)) |
| Bake in Omni Manager | Baking is optional processing to make drawing lighter. Drawing works unbaked ([Precompute (Bake) tab](../02_UserGuide/omni-manager-bake.md)) |
| Make the URP settings that affect variants the same across quality levels | URP keeps variants for the union of all quality levels of the build target. Render Scale, shadow resolution, distance and cascade count, Soft Shadows quality, MSAA and HDR precision do not add variants. Whether Soft Shadows is on, additional light shadows, Light Layers, Terrain Holes, LOD Cross Fade, Rendering Path and Renderer Features should be made the same |
| Split large faces only as much as needed | Splitting is to fix the appearance ([Numerical and geometric limits](limits.md)). Splitting too much adds vertices |
| Take out objects that do not suit Scene BRG | Keep them on the regular path with [RadialSceneBatchRendererExclusion](../APIReference/CSharp/Runtime/components/radial-scene-batch-renderer-exclusion.md) |

## Implementation formulas

Not applicable. This page describes where costs are and how to measure them, and has no formulas.

## How to measure

### Compare standard and logarithmic in the same Scene

1. Prepare the Scene to measure. Close the Scene View, or draw only the Game View while measuring (to fix $N_c$).
2. Apply "Standard Rendering" in Omni Manager and measure.
3. Apply "Logarithmic Rendering" and measure with the same camera position and the same screen size.
4. Measuring in a Development Build Player, not in the Editor, keeps Editor work out of the numbers.

Also keep the following conditions the same, and record them.

- The machine (CPU, GPU), Graphics API, Unity version, URP version and Omni version
- Screen resolution, quality level, the URP Renderer (Forward or Forward+), and the Depth Priming setting
- The number of warm-up frames and the number of frames measured. Look at the median and the 95th percentile, not the mean

### Profiler markers

Omni's CPU work carries Unity Profiler markers (ProfilerMarker). The main ones are as follows.

```text
Omni.Radial.Camera.Prepare            カメラごとの準備の全体
Omni.Radial.Camera.ContextResolve     写像の元の解決
Omni.Radial.Camera.Projection         投影、Near・Far、カリングの準備
Omni.Radial.Camera.RelativeFrame      カメラ相対の基準の作成
Omni.Radial.View.Publish              ViewSnapshot の公開
Omni.Radial.Camera.RendererTraversal  Renderer ごとの値の書き込みのための走査
Omni.Radial.Camera.Bounds.Build       保守的な Bounds の作成
Omni.Radial.Camera.PropertyBlock      MaterialPropertyBlock の書き込み
Omni.Logical.Transform.World          Logical Transform の親子の合成
Omni.Logical.RenderPose               描画の姿勢の組み立て
```

What each marker covers (the block above keeps the Japanese descriptions, because the translation check requires the code block to match the Japanese page):

- Omni.Radial.Camera.Prepare: the whole per-camera preparation
- Omni.Radial.Camera.ContextResolve: resolving the source of the mapping
- Omni.Radial.Camera.Projection: preparing projection, near and far, and culling
- Omni.Radial.Camera.RelativeFrame: making the camera-relative reference
- Omni.Radial.View.Publish: publishing the ViewSnapshot
- Omni.Radial.Camera.RendererTraversal: the scan for writing per-Renderer values
- Omni.Radial.Camera.Bounds.Build: making the conservative bounds
- Omni.Radial.Camera.PropertyBlock: writing the MaterialPropertyBlock
- Omni.Logical.Transform.World: composing Logical Transform parents and children
- Omni.Logical.RenderPose: assembling the drawing pose

GPU cost is seen per Pass with Unity's Frame Debugger and a GPU profiler (each vendor's tool). To see the effect of `SV_Depth`, choose a viewpoint with a lot of overdraw (a direction in which many objects overlap).

### Measurements planned in development

Omni's development plans the following measurements. When results are available, they will be added to this page together with the conditions and a Run ID.

- The GPU time difference between a Radial shader with Radial disabled and the original URP shader
- The difference with and without `SV_Depth` (in a Scene with overdraw)
- The difference with and without Depth Priming
- Direct3D 12 on Windows, and WebGPU on the Web

## Limits

- This page has no measured comparison under matched conditions.
- The gain from `SV_Depth`, the per-pixel recomputation of the mapping and Depth Priming, evaluating both sides of a branch, and the cost of values that the fragment stage does not read have not been measured yet.
- When the Scene View and the Game View are drawn at the same time, the per-camera preparation runs twice. Do not treat a measurement taken in the Editor as the performance of a Player.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Names of the Profiler markers | `Assets/Omni/Core/Runtime/Diagnostics/OmniPerformanceMarkers.cs` | `RadialCameraPreparation`, `RadialCameraContextResolve`, `RadialCameraProjection`, `RadialCameraRelativeFrame`, `RadialViewPublish`, `TransformWorld`, `RenderPose` and others |
| The processing where markers are placed | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `PrepareCamera`, `OnBeginCameraRenderingCore` |
| Candidates for cost (`SV_Depth`, per-pixel recomputation), why Radial is not a keyword, how the number of shaders grows | `DevelopmentDocs/ShaderVariantPolicy.md` | "Radial drawing", "Structure of the increase", "Measurement plan" |
| The relation between quality settings and variants | Same file | "Division among quality, capability and content" |
| Not using past performance values as pass thresholds, and how to keep records | `DevelopmentDocs/Verification.md` | "Principles of evidence", "Run records" |
| Scene BRG is not used with a Forward camera | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | Item 1 |

## Related

- [Performance](../02_UserGuide/performance.md): settings for performance (User Guide)
- [The rendering pipeline](rendering-pipeline.md): where the work happens
- [Depth buffer and depth precision](depth.md): why `SV_Depth` is written
- [Scene BRG (batched rendering)](../02_UserGuide/scene-brg.md): the path that draws in batches
