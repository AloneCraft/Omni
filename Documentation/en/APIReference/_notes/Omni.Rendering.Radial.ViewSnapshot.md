---
description: "A read-only value holding the Radial view state for one camera render: mapping center, eye position, frustum, near and far, and GPU values."
---
`ViewSnapshot` is an immutable value Omni creates when it prepares to render one camera. BRG and external drawing paths do not read values back from `Shader.SetGlobal*`. They use this value, which they get from [RadialViewRegistry.TryGetCurrent](api:Omni.RadialViewRegistry).

Each position or distance lives in a different space depending on its name. `WarpCenter`, `Eye`, `NearClip`, `FarClip` and the frustum are in **Logical space (before mapping)**. `RenderNearClip`, `RenderFarClip` and `GpuFrame` are in **render space (after mapping)**. For the difference between the spaces, see [Coordinate spaces](doc:technical.coordinate-spaces).

```csharp
using Omni;
using Omni.Rendering.Radial;
using UnityEngine;

if (RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot view) &&
    view.IsRadialActive)
{
    // Build a position relative to view.WarpCenter (Logical) and map it
}
```

<!-- members -->

### CameraInstanceId

The `EntityId` of this view's camera (`Camera.GetEntityId()`).

### ViewId

The `EntityId` that corresponds to the `BatchCullingContext.viewID` passed by BRG culling.

### ViewKey

`ViewId` converted to an integer with `EntityId.ToULong`. It is the view key used by BRG.

### FrameRevision

A number that grows each time `RadialViewRegistry` publishes. Use `Matches` to check that a value belongs to the same render.

### UnityFrameIndex

The Unity frame number in which this value was published. `TryGetCurrent` returns only values whose number equals the current frame.

### ViewKind

The kind of view (`Camera`, `SceneView`, `Preview`, `Reflection` or `Other`). BRG draws only `Camera`; for the others it skips culling and falls back to showing everything.

### WarpCenter

The center of the Radial mapping. It is a position in Logical space (before mapping), and distances are measured from this point. It is normally the rendering camera's position, but with an observer camera it differs from the rendering camera's eye.

### Frustum

The view frustum in Logical space, passed to BRG's CPU culling. Its origin is the same as `Eye`, not `WarpCenter`.

### Eye

The position of the rendering camera's eye. It is a Logical-space value (before mapping) and equals the frustum origin. It is a separate value from `WarpCenter`, and the two differ with an observer camera.

### NearClip

The logical near clip, a distance in Logical space (in meters). When it is used for CPU exclusion, it has been rounded toward the smaller side to be safe.

### FarClip

The logical far clip, a distance in Logical space (in meters).

### RenderNearClip

The near clip in render space (after mapping), in Unity render distance units.

### RenderFarClip

The far clip in render space (after mapping), in Unity render distance units.

### Settings

The settings used to compute the mapping on the CPU. The type is [RadialSettings](api:Omni.RadialSettings).

### GpuFrame

The camera-relative GPU values passed to BRG shaders and to external drawing paths. The type is [GpuFrame](api:Omni.Rendering.Radial.GpuFrame).

### IsRadialActive

`true` if the Radial mapping is enabled for this camera. For a camera where it is `false`, draw the relative position as it is, without mapping.

### IsEyeAtWarpCenter

`true` if the rendering camera's eye is at the mapping center. It is decided from the relationship of the Radial source (self-centered or observer), not by comparing positions.

### IsFailOpen

`true` when culling cannot be done and the renderer must fall back to showing everything.

### IsBatchCameraView

`true` for a normal camera that BRG may draw. This means `ViewKind` is `Camera` and `IsCullingDataUsable` is also `true`.

### IsCullingDataUsable

`true` if every input needed for exact culling is available. That means `IsFailOpen` is `false`, the frustum and `GpuFrame` are usable, and the logical and render near and far values are positive and finite.

### CanUseShellCulling

`true` if exact exclusion by the Radial shell (the distance range) is allowed. This means `IsCullingDataUsable`, `IsRadialActive` and `IsEyeAtWarpCenter` are all `true`. With an observer camera, distance from the eye alone cannot prove visibility, so it is `false`.

### CanUseConeCulling

`true` if you may exclude objects using the side planes of the normal view frustum. This means `IsCullingDataUsable` is `true` and either the mapping is off or the eye is at the mapping center. With an observer camera and the mapping on, the visible region after mapping does not match the normal frustum, so it is `false`.

### ViewSnapshot

Creates a draft of the view state. `RadialViewRegistry` assigns `FrameRevision` and `UnityFrameIndex` when it publishes, so right after creation they are 0 and -1. Normally you do not create one yourself. You receive the one Omni created through `TryGetCurrent`.

### Matches

`true` if `viewId` and `frameRevision` match this value's `ViewId` and `FrameRevision`.
