---
id: developer.hlsl-functions
status: draft
description: The load order of Omni's public HLSL includes, and how to use the mapping, inverse-mapping, and screen-space functions. For each function, it shows whether its inputs and outputs are in unmapped (logical) space or mapped (render) space.
translationOf: cfc339531bfaa3e1
---
# Using the HLSL functions

Omni keeps the HLSL used for logarithmic rendering as include files in `Assets/Omni/Core/Runtime/Sharders/` (the folder name is `Sharders`, spelled exactly like this). This page shows how to use them, stating explicitly **which space each input and output value is in**.

- **Unmapped (logical space)**: values in the world of Logical coordinates. They can be huge.
- **Mapped (render space)**: values after passing through the mapping $F(d) = \log_2(1 + d\,M)$. They are in Unity distance units and fit within a finite size. For the mapping, see [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md).

Normally you do not need to call these functions yourself. For hand-written shaders the converter takes care of the mapping, and for Shader Graph the nodes that the converter inserts do ([Make your own shaders work](custom-shaders.md), [Working with Shader Graph](shader-graph.md)). This page is for when you read the converter's output, when you write screen-space processing ([Integrate with an existing rendering setup](renderer-features.md)), and when you reproduce the mapping calculation in your own code.

## Feed rasterisation and lighting from the same vertex

Open Raster position and Lighting position in turn and compare the excerpts. Use the same approach below: identify the input space and the consumer before choosing a function.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit" title="Feed rasterisation and lighting from the same vertex" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Lit)

## Public includes and load order

| File | Role | Loaded |
| --- | --- | --- |
| `RadialWarp.hlsl` | The only implementation of the mapping formula. It does not handle absolute coordinates | Can be loaded alone. `RadialInject.hlsl` and `RadialScreenSpace.hlsl` load it |
| `RadialInject.hlsl` | Per-camera data (the packet), and the shared implementation of coordinate conversion and depth reconstruction | After Core.hlsl |
| `RadialVertexHooks.hlsl` | Connects URP's vertex entry points to the Radial projection | After `RadialInject.hlsl`. **Do not load it alone** |
| `RadialVertexInject.hlsl` | The entry point that loads `RadialInject.hlsl` and `RadialVertexHooks.hlsl` in this order | After Core.hlsl (and `LitInput.hlsl`), before each Pass's implementation |
| `RadialObjectMotionVectors.hlsl` | A dedicated entry point that makes Motion Vectors from the current and previous-frame positions | Only in the MotionVectors Pass. Do not reuse it in an ordinary Forward Pass |
| `RadialMotionSpace.hlsl` | The Motion Vectors position calculation shared by the file above and Shader Graph | Do not include it directly |
| `RadialWarpNode.hlsl` | The entry point for Shader Graph's Custom Function | The Graph loads it |

Write the include paths using the package location.

```hlsl
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialVertexInject.hlsl"
```

The list of files is in [Include files](../APIReference/HLSL/includes.md).

### Load-order rules

1. Load `Core.hlsl` (URP) first. When `OMNI_RADIAL_EXPECT_ACTIVE` is defined and Core.hlsl has not been loaded first, `RadialVertexInject.hlsl` makes it a compile error.
2. Load `RadialVertexInject.hlsl` after Core.hlsl (and `LitInput.hlsl`) and before the Pass's implementation.
3. Loading `RadialVertexHooks.hlsl` before `RadialInject.hlsl` causes an error.

### Functions that the vertex hooks replace

`RadialVertexHooks.hlsl` uses macros to replace the following URP functions with Radial functions. It is active only when Core.hlsl has been loaded and `OMNI_RADIAL_HOOKS_DISABLED` is not defined.

| URP function | Replaced by | Space of the output |
| --- | --- | --- |
| `TransformObjectToHClip(positionOS)` | `OmniWarpObjectToHClip` | Clip coordinates (the projected value of the mapped position) |
| `GetVertexPositionInputs(positionOS)` | `OmniGetVertexPositionInputs` | `positionCS`: mapped. `positionWS`: relative to the camera and **mapped**. It is not a physical world position |
| `GetVertexNormalInputs` | `OmniGetVertexNormalInputs` | Normals and tangents are in the logical basis |
| `TransformObjectToWorldNormal`, `TransformObjectToWorldDir` | `OmniGetLogicalObjectToWorldNormal`, `OmniGetLogicalObjectToWorldDir` | Normals and directions in the logical basis |
| `GetWorldSpaceViewDir`, `GetWorldSpaceNormalizeViewDir` | The view vector for Radial | The physical (logical) view vector |
| `TransformWorldToHClip(positionWS)` | `OmniWarpWorldToHClip`, only on the Shader Graph path | In a hand-written shader it is **not replaced** (it stays unmapped) |

Omni defines `OMNI_RADIAL_HOOKS_DISABLED` automatically in the `ShadowCaster` and `Meta` Passes, the Decal Projector Pass, and Fullscreen Graphs. The mapping is not applied to these Passes. This define is internal to Omni, so do not define it in your own Shaders.

## Mapping functions (`RadialWarp.hlsl`)

`mode` selects Smooth Log (`OMNI_RADIAL_MODE_SMOOTHLOG`, 0) or identity mapping (`OMNI_RADIAL_MODE_IDENTITY`, −1). `log2ViewScale` is the base-2 logarithm of the View Scale applied before mapping.

| Function | Input (space) | Output (space) |
| --- | --- | --- |
| `RadialMapLog2ScaledDistance(log2ScaledDistance)` | $\log_2(d\,M)$. $d$ is the logical distance (unmapped) | The mapped distance $F$ |
| `RadialUnmapLog2Distance(mappedDistance, mode, log2ViewScale)` | The mapped distance $F$ | The $\log_2$ of the logical distance $d$ (unmapped). -126 if $F \le 0$ |
| `RadialUnmapDistance(…)` | Same as above | The logical distance $d$ (m, unmapped). The exponent is limited to ±126 |
| `RadialMapRelativeExponent(mantissa, exponent, mode, log2ViewScale)` | A vector relative to the center of the mapping (unmapped), in the form `mantissa × 2^exponent` | The mapped relative vector (float3) |
| `RadialUnmapRelativeExponent(mappedRelative, …, out mantissa, out exponent)` | A mapped relative vector | Returns the logical relative vector (unmapped) as `mantissa × 2^exponent` |
| `RadialUnmapRelative(mappedRelative, …)` | A mapped relative vector | Returns the logical relative vector (unmapped) as a float3. A huge value does not fit in a float |
| `RadialSampleRelativeExponent(mantissa, exponent, …)` | A logical relative vector (unmapped) | `RadialMapSample`: `mappedRelative` (mapped), `direction` (direction, dimensionless), `log2Distance` (the $\log_2$ of the logical distance), `log2TangentialScale` and `log2RadialScale` (the $\log_2$ of the local scale factors) |
| `RadialAddExponentVectors(…)` | Two logical relative vectors (unmapped) | Their sum (unmapped). It aligns them to the larger exponent and adds |
| `RadialApplyJacobianForward(logicalDirection, sample)` | A logical direction vector (unmapped) | A mapped direction vector (the length is not normalized). It multiplies the tangential and radial directions by the local scale factors |
| `RadialApplyJacobianInverseTranspose(logicalNormal, sample)` | A logical normal (unmapped) | A mapped normal (normalized) |

### Usage example

```hlsl
// Map a relative position in logical space (unmapped) to a relative position after mapping.
// relativeMantissa × 2^relativeExponent is the position relative to the center of the mapping (m).
float3 mapped = RadialMapRelativeExponent(
    relativeMantissa, relativeExponent,
    OMNI_RADIAL_MODE_SMOOTHLOG, log2ViewScale);

// Go back from the mapped relative position to the logical distance (m, unmapped).
float d = RadialUnmapDistance(length(mapped), OMNI_RADIAL_MODE_SMOOTHLOG, log2ViewScale);
```

### Rules to follow

- **The input and output are always "a vector relative to the center of the mapping".** Do not pass an absolute world coordinate. `RadialWarp.hlsl` does not handle absolute coordinates, the camera position, or Unity's view matrix at all.
- Keep huge values as `mantissa × 2^exponent`, and do not expand them into absolute float values early.
- Do not add a huge camera translation to a mapped value.
- `RadialUnmapRelative` and `RadialUnmapDistance` return a float, so when you handle huge distances, use `RadialUnmapRelativeExponent`, which carries an exponent.

## Screen-space functions (`RadialScreenSpace.hlsl`)

The depth buffer holds **mapped** depth. Full-screen processing such as URP's SSAO uses these functions to turn a position reconstructed from depth back into a physical (logical) position. This file uses only per-camera values (`_OmniRadialCamera_*`), so full-screen processing that cannot read per-Material values can use it. For detailed usage, see [Integrate with an existing rendering setup](renderer-features.md).

| Function | Input (space) | Output (space) |
| --- | --- | --- |
| `OmniRadialScreenEnabled()` | None | Whether the current camera is Radial (bool) |
| `OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative)` | The mapped position relative to the eye (camera) | The physical (logical) position relative to the eye (m, unmapped) |
| `OmniRadialScreenToMappedCameraRelative(physicalCameraRelative)` | The physical position relative to the eye (unmapped) | The mapped position relative to the eye |
| `OmniRadialScreenPhysicalLinearEyeDepth(physicalCameraRelative, standardLinearEyeDepth)` | The physical relative position, and the standard linear eye depth | The physical eye depth (m). If not Radial, it returns the standard value |
| `OmniRadialScreenPositionVS(standardPositionVS, physicalCameraRelative)` | The standard view-space position, and the physical relative position | The physical view-space position. If not Radial, it returns the standard value |

`RadialScreenSpace.hlsl` is not in the list of public includes (in the API reference). The location of the file and the function names may change.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Mapping, inverse mapping, local scale factors | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | `RadialMapLog2ScaledDistance`, `RadialUnmapLog2Distance`, `RadialSampleRelativeExponent`, `OMNI_RADIAL_MODE_*` |
| The shared implementation and includes | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OMNI_RADIAL_INJECT_INCLUDED` |
| Vertex hooks | `Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl` | `OmniGetVertexPositionInputs`, `OmniWarpObjectToHClip`, the `#define` lines at the end |
| The vertex entry point | `Assets/Omni/Core/Runtime/Sharders/RadialVertexInject.hlsl` | `OMNI_RADIAL_EXPECT_ACTIVE`, `OMNI_RADIAL_HOOKS_DISABLED` |
| Screen space | `Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl` | `OmniRadialScreenToPhysicalCameraRelative` and others |
| The list of contracts | `Assets/Omni/Core/Documentation/ShaderApi.md` | "Existing includes and entry points" |

## Related

- [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md)
- [Make your own shaders work](custom-shaders.md)
- [Working with Shader Graph](shader-graph.md)
- [Integrate with an existing rendering setup](renderer-features.md)
- [Mapping functions (API reference)](../APIReference/HLSL/radial-warp.md)
- [Include files (API reference)](../APIReference/HLSL/includes.md)
