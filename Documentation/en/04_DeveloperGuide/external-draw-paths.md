---
id: developer.external-draw-paths
status: draft
description: How to connect drawing paths outside the Renderers that Omni collects (such as your own GPU-driven drawing) with ExternalDrawPaths, and what those paths do not have (Picking, comparison display, shadows).
translationOf: 47b67091cbcd0795
---
# Connect your own GPU-driven drawing

Omni collects the scene's Renderers, Terrain, and BRG (Batch Renderer Group), applies the logarithmic mapping, and draws them. Omni cannot find **drawing paths outside that** (GPU-driven drawing that uses buffers made by a Compute Shader, drawing that uses `Graphics.RenderMeshIndirect`, and so on). This page shows how to connect such a path through the public entry point `ExternalDrawPaths`.

## Key points

- Do not build your own code that writes per-camera values. Register the conditions you need with `ExternalDrawPaths.Register`.
- There are two ways to register. One is to **register only the conditions and queue the drawing yourself**. The other is to **register a drawing function and have Omni call it**.
- An external path **does not have** (at present) the pre-deformation view of the comparison display, Wireframe, correspondence-point lines, Picking, or the shadows that Omni manages.
- When the Scene View comparison display is hiding the real object, you must not draw. Omni cannot stop the drawing of an external path, so read `ExternalDrawPaths.SuppressesComparisonTargets` and comply yourself.

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=rendering&amp;mode=1" title="Connecting your own draw path" loading="lazy" height="360"></iframe>

If the figure does not appear, [open the interactive figure on its own](../../Shared/Interactive/api-map/index.html?area=rendering&mode=1).

## Prerequisites

- Drawing is URP Forward or Forward+.
- Objects on an external path need a shader that supports logarithmic rendering. They solve the values for mapping, depth, and physical lighting from the per-object values (the non-DOTS path of `RadialInject.hlsl`). For shader support, see [Make your own shaders work](custom-shaders.md).
- The Camera that maps must have a `RadialCamera` ([Control Omni from C#](csharp-control.md)).

| Who issues the draw? | Register on enable | On disable |
| --- | --- | --- |
| Your own draw path | A function returning camera requirements | Call `Dispose()` on the registration |
| Omni schedules the draw stage | Draw settings and `Draw(context)` | Call `Dispose()` on the registration |

## Method 1: register the conditions and queue the drawing yourself

`ExternalDrawPaths.Register(Func<ExternalDrawRequirements>)` registers participation in the per-camera preparation. It is unregistered when you call `Dispose` on the returned `IDisposable` (it is safe to call `Dispose` any number of times).

`ExternalDrawRequirements` has three values.

| Value | Meaning |
| --- | --- |
| `None` | Do nothing for this camera |
| `CameraPacket` | Enable the per-camera values (`_OmniRadialCamera_*`) |
| `SceneViewContent` | Declare that the real shape is shown in the Scene View. `CameraPacket` is also enabled |

- The function is called on the main thread for each camera. Make it light, and make it not throw. If it throws, a log is written and that registration is removed automatically.
- You cannot request the "camera-relative instance data" for BRG.
- If you pass `null`, it is an `ArgumentNullException`.

```csharp
using System;
using Omni;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class MyGpuDraw : MonoBehaviour
{
    private IDisposable m_Registration;

    private void OnEnable()
    {
        // Have Omni enable the Radial camera values and drawing even in a Scene View that has no Omni Renderer
        m_Registration = ExternalDrawPaths.Register(() => ExternalDrawRequirements.SceneViewContent);
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        m_Registration?.Dispose();
        m_Registration = null;
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        // Do not draw for a camera where the comparison display is telling it to hide the real object
        if (ExternalDrawPaths.SuppressesComparisonTargets(camera))
        {
            return;
        }

        // Queue your own drawing here (such as registering a ScriptableRenderPass)
    }
}
```

### Write the per-object values

An object on an external path writes its per-object values into a `MaterialPropertyBlock` every time it is drawn.

| Step | API |
| --- | --- |
| Read the information of the camera being rendered | `RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot)` |
| Make the object's logical pose | `RenderPose.TryCreate(position, basis, precisionGuaranteed, out RenderPose)` |
| Make the per-object transform from the center of the mapping and the object's pose | `DrawTransform.TryCreate(in Position3, in RenderPose, out DrawTransform)` |
| Write the transform | `RadialGlobalRenderSystem.WriteRadialTransformParameters(block, in drawTransform)` |
| Write the camera values | `RadialGlobalRenderSystem.WriteGpuFrameParameters(block, in viewSnapshot.GpuFrame)` |

`DrawTransform` is a value that splits the camera-relative position and basis into a mantissa and a power-of-2 exponent. It is not saved in Scenes or Prefabs.

```csharp
using Omni;
using Omni.Rendering.Radial;
using UnityEngine;
using L = Omni.Logical;

public static class ExternalDrawValues
{
    // pose is the logical pose of the object to draw. block can be reused every time.
    public static bool TryWrite(
        Camera camera, in L.RenderPose pose, MaterialPropertyBlock block)
    {
        // Returns only values published for the current frame. If false, do not draw in this frame
        if (!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot view) ||
            !view.IsRadialActive)
        {
            return false;
        }

        if (!DrawTransform.TryCreate(view.WarpCenter, pose, out DrawTransform drawTransform))
        {
            return false;
        }

        block.Clear();
        RadialGlobalRenderSystem.WriteRadialTransformParameters(block, drawTransform);
        RadialGlobalRenderSystem.WriteGpuFrameParameters(block, view.GpuFrame);
        return true;
    }

    // Make a pose from a logical position (no rotation, no scaling)
    public static bool TryCreatePose(in L.Position3 position, out L.RenderPose pose)
    {
        return L.RenderPose.TryCreate(position, L.Matrix3x3.Identity, true, out pose);
    }
}
```

At the point where `TryGetCurrent` returns `true`, the drawing preparation for that camera is finished. Check that your code in `beginCameraRendering` is not set up to be called before Omni's processing (the order is not guaranteed. It is not verified). When it returns `false`, do not draw and wait for the next frame. If you read it inside `RecordRenderGraph` of a URP `ScriptableRenderPass`, it is called after the preparation.

## Method 2: register a drawing function and have Omni call it

`ExternalDrawPaths.Register(in ExternalDrawSettings, Action<ExternalDrawContext>)` registers a drawing function. Omni chooses the camera and the drawing stage, and calls the function.

- When you register, you pass the owner, the object's logical pose, its logical AABB, its layer, the stages to submit in (`ExternalDrawStage`: `DepthNormals`, `OpaqueColor`), and the projections it supports (`ExternalDrawProjection`: `Standard`, `Radial`).
- It is not called if the camera's Culling Mask does not include the given layer. It is not called if the logical AABB is outside that camera's range.
- The `ExternalDrawContext` passed when it is called holds the camera, the `ViewSnapshot` (`View`), the registered settings, the current stage, and the place to submit draw commands (`Commands`).
- With the returned `ExternalDrawRegistration`, you can do `Update(settings)` (update the settings; the owner cannot be changed) and `Dispose()` (unregister).
- If the function throws, a log is written and that registration is removed.
- The targets are Forward or Forward+ in the Game View and the Scene View.
- While there is at least one registration, the condition `SceneViewContent` is registered automatically.

```csharp
using System;
using Omni;
using UnityEngine;
using L = Omni.Logical;

public sealed class MyManagedDraw : MonoBehaviour
{
    [SerializeField] private Mesh m_Mesh;
    [SerializeField] private Material m_Material;

    private ExternalDrawRegistration m_Registration;
    private MaterialPropertyBlock m_Block;

    private void OnEnable()
    {
        m_Block = new MaterialPropertyBlock();

        // Make the object's logical pose and a logical AABB that includes displacement (Extents is half the size)
        var logical = L.Transform.AddTo(gameObject);
        if (!logical.TryGetWorld(out L.Position3 position, out _, out _) ||
            !L.RenderPose.TryCreate(position, L.Matrix3x3.Identity, true, out L.RenderPose pose) ||
            !L.Scalar.TryParse("100", out L.Scalar half) ||
            !L.Aabb.TryCreate(position, new L.Vector3(half, half, half), out L.Aabb bounds))
        {
            return;
        }

        var settings = new ExternalDrawSettings(
            this, pose, bounds, gameObject.layer,
            ExternalDrawStage.OpaqueColor,
            ExternalDrawProjection.Standard | ExternalDrawProjection.Radial);

        m_Registration = ExternalDrawPaths.Register(settings, Draw);
    }

    private void OnDisable()
    {
        m_Registration?.Dispose();
        m_Registration = null;
    }

    private void Draw(ExternalDrawContext context)
    {
        if (!context.View.IsRadialActive)
        {
            return; // How to draw for a camera that does not map is omitted here
        }

        if (!Omni.Rendering.Radial.DrawTransform.TryCreate(
                context.View.WarpCenter, context.Settings.Pose,
                out Omni.Rendering.Radial.DrawTransform drawTransform))
        {
            return;
        }

        m_Block.Clear();
        RadialGlobalRenderSystem.WriteRadialTransformParameters(m_Block, drawTransform);
        RadialGlobalRenderSystem.WriteGpuFrameParameters(m_Block, context.View.GpuFrame);

        // Queue draw commands on Unity's RasterCommandBuffer
        context.Commands.DrawMesh(m_Mesh, Matrix4x4.identity, m_Material, 0, 0, m_Block);
    }
}
```

:::note[About the types in this method]
`ExternalDrawSettings`, `ExternalDrawContext`, `ExternalDrawRegistration`, `ExternalDrawStage`, and `ExternalDrawProjection` are `public` in the code, but are not yet in the API reference (the reference covers only `Register` and `SuppressesComparisonTargets`). The shape of this method may change in a future version.
:::

## What an external path does not have

At present, an external path **does not have** the following. There is not yet a common entry point that handles these for external paths too.

| Item | Content |
| --- | --- |
| The pre-deformation display of the comparison display | An external path does not automatically draw the "before deformation" view of the Scene View comparison display |
| Wireframe | Not drawn for an external path |
| Correspondence-point lines | Omni does not know the points of an external path |
| Picking | Selection by clicking becomes `Unavailable` |
| Shadows that Omni manages | Objects on an external path do not cast Omni's shadows |

There are three entry points for an external path to handle the pre-deformation display of the comparison display and the correspondence-point lines itself (`DrawsStandardComparison`, `CreateStandardComparisonFrame`, `RegisterComparisonPoints`, all members of `ExternalDrawPaths`). However, they are not yet in the API reference. If you use them, assume there is no guarantee that they will keep the same shape.

## Notes

- **Do not draw for a camera where `SuppressesComparisonTargets` is `true`.** Omni hides its own Renderers, Terrain, and BRG, but it cannot stop an external path. Whether or not the shader is logarithmic, every path that draws outside the collection of Renderers must comply.
- **Do not forget to call `Dispose` on the return value of `Register`.** If you do not unregister, it keeps taking part in the drawing preparation.
- **Keep buffers that the GPU already references until you have finished using them, even after you call `Dispose`.**
- **An object whose shader does not support logarithmic rendering is not drawn correctly while `RadialCamera` is enabled.** For how to support it, see [Make your own shaders work](custom-shaders.md).
- **Do not build your own "writing of camera values".** If you go through the registration, Omni manages it.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Registering and unregistering conditions, suppressing the comparison display | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs` | `Register`, `ExternalDrawRequirements`, `SuppressesComparisonTargets`, `DrawsStandardComparison`, `RegisterComparisonPoints` |
| The form that registers a function and has it called | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.Managed.cs` | `Register`, `ExternalDrawSettings`, `ExternalDrawContext`, `ExternalDrawRegistration`, `ScheduleManagedDraws` |
| The public entry points, and what is not provided | `Assets/Omni/Core/Documentation/ShaderApi.md` | "External draw paths" |
| Per-object values | `Assets/Omni/Core/Runtime/Rendering/Radial/DrawTransform.cs`, `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `DrawTransform.TryCreate`, `WriteRadialTransformParameters`, `WriteGpuFrameParameters` |
| When it was added | `CHANGELOG.md` | The `ExternalDrawPaths.Register` entry |

## Related

- [ExternalDrawPaths (API reference)](../APIReference/CSharp/Runtime/rendering/external-draw-paths.md)
- [ExternalDrawRequirements (API reference)](../APIReference/CSharp/Runtime/rendering/external-draw-requirements.md)
- [RadialViewRegistry (API reference)](../APIReference/CSharp/Runtime/rendering/radial-view-registry.md)
- [Working with logical and render coordinates](logical-and-render-coordinates.md)
- [Make your own shaders work](custom-shaders.md)
- [Integrate with an existing rendering setup](renderer-features.md)
