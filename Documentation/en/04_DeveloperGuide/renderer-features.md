---
id: developer.renderer-features
status: draft
description: "The rules for when your own Renderer Feature or full-screen Pass reads the scene depth: the functions and steps that turn the mapped value in the depth buffer back into a physical (logical) position and depth."
translationOf: 12b9d1426b90df56
---
# Integrate with an existing rendering setup

When your own Renderer Feature or full-screen Pass (post-processing, or a screen-space effect such as SSAO) reads the scene depth, Radial puts **values different from the standard** in it. This page describes the rules, and how to turn the values back into physical (logical) positions.

## Use physical scene depth in a fullscreen effect

Move the surface past the 8 m boundary. The fullscreen vertices still cover the screen while the effect must read the physical depth behind its pixel.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen" title="Use physical scene depth in a fullscreen effect" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen)

## Key points

- For a Radial camera, the depth buffer holds **mapped (render space) depth**. It is not the physical depth in logical space (unmapped). The exception is `activeDepthTexture` of a camera with H2 enabled, which holds logical-space eye depth encoded with H2 ([Depth](../05_TechnicalReference/depth.md)).
- A distance obtained the standard way (`SampleSceneDepth` → `LinearEyeDepth`) is a mapped distance. If you compare it with physical distances, or use it as a physical position, the result is off.
- When you need a physical position, reconstruct the **mapped position** from depth, and use the per-camera values to **turn it back into a physical position**.
- For Shader Graph's Fullscreen, the converter inserts this conversion automatically ([Working with Shader Graph](shader-graph.md)). For hand-written full-screen shaders and C# Renderer Features, you do it.

## Rules

1. Check whether the current camera is Radial. If it is not Radial, use the standard processing as it is (`OmniRadialScreenEnabled()`).
2. From the depth (`rawDepth`), reconstruct the **mapped view-space position** (`OmniRadialResolveMappedViewFromAttachment` when you read `activeDepthTexture` directly, `OmniRadialResolveMappedView` when you read a copy already converted to perspective depth).
3. Rotate the view-space position with `_OmniRadialCamera_ViewRow0` to `2` into the **mapped position relative to the camera**.
4. Turn the mapped relative position back into the **physical (logical) position relative to the camera (the eye)** with `OmniRadialScreenToPhysicalCameraRelative`.
5. Do not add it back to an absolute world coordinate. Subtracting huge coordinates in float breaks precision. Use the relative position as it is.

The physical eye depth (the distance along the camera's direction) is available from `OmniRadialScreenPhysicalLinearEyeDepth`.

## Example

The following is the function with which Omni's own virtual shadow shader (`OmniVirtualShadows.shader`) finds a pixel's position relative to the camera (m, physical).

```hlsl
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.alonecraft.omni/Runtime/Sharders/RadialScreenSpace.hlsl"

// The pixel's position relative to the camera (the eye) (m, physical).
float3 VsmCameraRelative(float2 uv, float deviceDepth)
{
    if (!OmniRadialScreenEnabled())
    {
        // A camera that is not Radial: the standard reconstruction
        float4 positionCS = ComputeClipSpacePosition(uv, deviceDepth);
        float4 positionVS = mul(UNITY_MATRIX_I_P, positionCS);
        positionVS.xyz /= positionVS.w;
        return mul((float3x3)UNITY_MATRIX_I_V, positionVS.xyz);
    }
    // The mapped view-space position
    float3 mappedView = OmniRadialResolveMappedViewFromAttachment(UNITY_MATRIX_I_P,
        ComputeClipSpacePosition(uv, deviceDepth),
        OmniRadialRawDepthFromNdc(deviceDepth), OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
    // The mapped position relative to the camera (world axes)
    float3 mappedCameraRelative =
        _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
        _OmniRadialCamera_ViewRow1.xyz * mappedView.y +
        _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
    // Turn it back into the physical relative position
    return OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative);
}
```

The original shader includes `RadialScreenSpaceShadows.hlsl` (which loads `RadialScreenSpace.hlsl` inside). The example above is shown with the include changed to `RadialScreenSpace.hlsl`. URP's SSAO is also rewritten with the same functions (`OmniRadialScreenPhysicalLinearEyeDepth`, `OmniRadialScreenToPhysicalCameraRelative`) and supports Radial.

### Per-camera values

Full-screen processing cannot read per-Material values (a MaterialPropertyBlock). So `RadialScreenSpace.hlsl` uses only per-camera global values.

| Name | Content |
| --- | --- |
| `_OmniRadialCamera_State` | When `x` exceeds 0.5, this camera is Radial. `z` is the kind of eye |
| `_OmniRadialCamera_Curve` | The mapping arguments (`S`, `mode`, `reserved`, `log2ViewScale`) |
| `_OmniRadialCamera_EyeRelative` | The eye's position relative to the center of the mapping (`xyz` is the mantissa, `w` is the exponent. Logical space) |
| `_OmniRadialCamera_ViewRow0` to `2` | The rows of the world-to-view rotation, without translation |

The list is in [Global properties](../APIReference/ShaderProperties/globals.md).

## Handle Scene Depth on the physical basis

In Shader Graph's Fullscreen, Scene Depth is returned as depth on the **physical basis** (`RadialScenePhysicalDepth.hlsl`). The physical basis takes the near surface as the logical Near Clip and the far surface as the logical Far Clip.

- Radial does not draw objects farther than the logical Far Clip, so a pixel where nothing is drawn is always "the farthest".
- If you used the camera's drawing far as the basis, the depth of celestial bodies farther than far would fall outside the range, and the sky would be read as nearer. This basis avoids that.
- The default logical Far Clip is effectively unlimited (about 3.96e28 m). When Omni Manager adds the component automatically, it is the Far of the original Camera. If you want an effect decided by distance, such as fog, to match the standard camera's far, set the RadialCamera's Far Clip.

`OmniRadialPhysicalZBufferParams(logicalNear, logicalFar)` in `RadialScenePhysicalDepth.hlsl` returns the `_ZBufferParams` of this basis. `OmniRadialEncodePhysicalRawDepth(physicalEyeDepth, params)` writes a physical distance as a depth value on that basis.

## Combining with other systems

- **Render Objects** (URP's Renderer Feature): when you override a Material or shader, the shader used for the override must meet the same requirements as Scene BRG (`#pragma multi_compile _ DOTS_INSTANCING_ON` or `#pragma multi_compile DOTS_INSTANCING_ON`, `UNITY_VERTEX_INPUT_INSTANCE_ID` in the vertex input, and the Radial include). If something is missing, the Player Build check may stop.
- **SSAO**: Omni rewrites URP's SSAO with the functions above to support it.
- On renderers using **CQF Volumetric Fog 0.5.91**, switching to Radial connects a shader that reconstructs the fog ray and uses physical depth for blur and upsampling. Sky pixels retain the authored fog calculation. Switching back to Standard restores the original shader.
- For the built-in graph in **Meryuhi FullScreenFog 0.2.0**, Omni reconstructs the fog's world position in physical space from the Omni depth value. For projects using the package's overlay renderer, Radial uses a generated renderer copy in the project. Switching back to Standard reconnects the original renderer.
- For **paths that draw outside the Renderers Omni collects** (such as `Graphics.RenderMeshIndirect`), see [Connect your own GPU-driven drawing](external-draw-paths.md).

## Limits

- `RadialScreenSpace.hlsl`, `RadialScenePhysicalDepth.hlsl`, and `RadialDepthEncoding.hlsl` are not in the list of public includes (in the API reference). The location of the files and the function names may change.
- For your own C# Renderer Features, there is no list of combinations that have been confirmed. For Renderer Features whose compatibility has not been confirmed, check their behavior yourself.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| From a mapped position to a physical position | `Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl` | `OmniRadialScreenToPhysicalCameraRelative`, `OmniRadialScreenToMappedCameraRelative`, `OmniRadialScreenPhysicalLinearEyeDepth` |
| Reconstructing the view-space position from depth | `Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl` | `OmniRadialResolveMappedView`, `OmniRadialResolveMappedViewFromAttachment`, `OmniRadialRawDepthFromNdc` |
| Depth on the physical basis | `Assets/Omni/Core/Runtime/Sharders/RadialScenePhysicalDepth.hlsl` | `OmniRadialPhysicalZBufferParams`, `OmniRadialEncodePhysicalRawDepth` |
| A real example of use | `Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadows.shader` | `VsmCameraRelative` |
| The SSAO rewrite | `Assets/Omni/Core/Editor/Manager/Hlsl/HlslSsaoFamilyRewrite.cs` | The calls to `OmniRadialScreen*` |
| Replacing Fullscreen's Scene Depth | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `OmniRadialGraphPhysicalSceneDepth` |
| The conversion rules | `DevelopmentDocs/RadialGenerator.md` | "Fullscreen" |

## Related

- [Using the HLSL functions](hlsl-functions.md)
- [Working with Shader Graph](shader-graph.md)
- [Connect your own GPU-driven drawing](external-draw-paths.md)
- [Depth after mapping](../05_TechnicalReference/depth.md)
- [Global properties](../APIReference/ShaderProperties/globals.md)
