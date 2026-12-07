---
id: developer.logical-and-render-coordinates
status: draft
description: How to map a Logical position to a render position and back (RadialSettings.TryMap, TryUnmap), and how to read the information of the camera being rendered (RadialViewRegistry), shown with code examples and the rule of not converting to float early.
translationOf: dec00b8edd2f1f7d
---
# Working with logical and render coordinates

Omni has two kinds of coordinates. **Logical coordinates** (unmapped) are positions exactly as Logical coordinates hold them. **Render coordinates** (mapped) are positions relative to the camera after the logarithmic mapping is applied. This page shows how to move between the two in code, and the rule for converting to `float`.

## Key points

- Logical coordinates are held as `Scalar`, `Position3`, and `Vector3`. Render coordinates are held as `float3`.
- `RadialSettings.TryMap` maps a logical relative position to a render relative position, and `TryUnmap` maps it back. For distances only, use `TryMapDistance` and `TryUnmapDistance`.
- What is mapped is the **position relative to the camera (the center of the mapping)**. Absolute positions are not mapped.
- Read the center of the mapping, the settings, and the near and far of the camera being rendered with `RadialViewRegistry.TryGetCurrent`.
- Do not convert huge absolute coordinates to `float` early. Find the difference in Logical form first, and then convert.

### View the same grid from the side to compare deformation

![A square grid in logical space, mapped per vertex, and mapped with one scale at its origin](../../Shared/Diagrams/rigid-anchor-grid.svg)

All three panels show a schematic side view. The Radial Camera eye is to the left, and the bottom arrow runs from nearer to farther away. The orange diamond marks **the grid object's local origin**. The two mapped grids are aligned at that point and shown at the same magnification.

| Diagram label | What the panel shows |
| --- | --- |
| **Logical** | The square grid before mapping. |
| **Per vertex** | The result of mapping each vertex by its own distance from the camera. The near and far edges compress by different amounts. The label describes the vertex mapping method. The diagram shows the deformation from the side. In Unity an observer camera can also show the mapped shape from outside. |
| **Rigid anchor** | The object origin is mapped once, and the scale computed at that origin is applied to every vertex. The grid keeps its shape. [RadialRigidAnchor](../APIReference/CSharp/Runtime/components/radial-rigid-anchor.md) selects this approximation for a Renderer. |

## View the same point in logical space and render space

**`E` is the eye position and `P` is the position of a point on the object.** On the left, both are absolute coordinates measured from the logical world origin. `p = P − E` is the displacement from eye to point, and `d = |p|` is its length, the distance. On the right the eye is the origin `(0, 0, 0)` of the mapped space. The mapped displacement `p′` keeps the direction, while its length changes from `d` to `F(d)`.

<iframe class="omni-interactive" src="../../Shared/Interactive/coordinate-notation/index.html" title="Match logical and render coordinate symbols to the diagram" loading="lazy" height="640"></iframe>

[Open the coordinate diagram on its own](../../Shared/Diagrams/coordinate-spaces.svg)

For example, an eye at `E = (1000, 0, 0) m` and an object point at `P = (1003, 4, 0) m` give `p = (3, 4, 0) m` and a distance `d = 5 m`. The unit vector `û = (0.6, 0.8, 0)` gives the direction. The mapped point `p′` lies `F(5)` units along that direction. In this example the eye is also the mapping center. See [Coordinate spaces](../05_TechnicalReference/coordinate-spaces.md) for observer cameras, where these positions can differ.

The bottom row follows the same calculation from CPU to GPU.

1. **CPU: `P`, `E`, and `p`.** Each `Q95.96 × 3` represents one fixed-point number for each of X, Y and Z, with 1 sign bit, 95 integer bits and 96 fractional bits per component. The CPU subtracts `P − E` at that precision.
2. **GPU input: `m · 2ᵉ`.** The displacement is encoded as a three-component floating-point mantissa `m` and one shared base-2 exponent `e`. In this example `m = (0.75, 1, 0)` and `e = 2`. Multiplying each component by 4 gives the original displacement.
3. **GPU: `p′` and `SV_Position`.** The GPU applies the camera rotation `R` and projection matrix `P_proj` to the mapped position `p′` to obtain the clip coordinates `SV_Position`. The separate lighting branch uses the unmapped displacement to obtain the physical position `p_phys`.

| | Logical coordinates (unmapped) | Render coordinates (mapped) |
| --- | --- | --- |
| Type | `Omni.Logical.Scalar`, `Position3`, `Vector3` | `float3` (`Unity.Mathematics`) |
| Precision | Q95.96 fixed point (192 bits) | `float` (single precision) |
| Unit | m | Unity distance units |
| What it represents | A position in the scene | The position relative to the camera after mapping |
| Where it is used | `Omni.Logical.Transform`, CPU decisions | GPU drawing, proxy |

For the formula of the mapping and the meaning of $M$ (View Scale), see [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md). `TryMap` computes that formula on the CPU. It keeps the direction and maps only the distance.

## Map a logical position to a render position

Find the position relative to the center of the mapping (normally the camera position) and pass it to `RadialSettings.TryMap`. Create `RadialSettings` from the current values of a `RadialCamera` with `RadialSettings.FromDriver(radialCamera)`.

```csharp
using Omni;
using Unity.Mathematics;
using UnityEngine;
using L = Omni.Logical;

public static class MapExample
{
    public static bool TryMapToRender(
        Camera camera, L.Transform target, out float3 mapped)
    {
        mapped = float3.zero;
        RadialCamera radial = camera.GetComponent<RadialCamera>();
        L.Transform eye = camera.GetComponent<L.Transform>();
        if (radial == null || eye == null)
        {
            return false;
        }

        // 1. Find the position relative to the camera, staying in logical coordinates
        if (!eye.TryGetWorld(out L.Position3 eyePosition, out _, out _) ||
            !target.TryGetWorld(out L.Position3 targetPosition, out _, out _) ||
            !L.Position3.TryDifference(targetPosition, eyePosition, out L.Vector3 relative))
        {
            return false;
        }

        // 2. Map. The input is the unmapped relative position; the output is the mapped relative position
        RadialSettings settings = RadialSettings.FromDriver(radial);
        return settings.TryMap(relative, out mapped);
    }
}
```

`TryMap` returns `false` when the input or the result is not finite. When it fails, `mapped` is 0.

## Map a render position back to a logical position

`TryUnmap` turns a relative position in render coordinates back into a logical relative position. It is the inverse of `TryMap`. The result is an `Omni.Logical.Vector3`. Adding it to the position of the center of the mapping gives the logical absolute position.

```csharp
using Omni;
using Unity.Mathematics;
using L = Omni.Logical;

public static class UnmapExample
{
    public static bool TryUnmapToLogical(
        RadialSettings settings, in L.Position3 center, float3 mapped,
        out L.Position3 position)
    {
        position = L.Position3.Zero;
        return settings.TryUnmap(mapped, out L.Vector3 relative) &&
               L.Position3.TryAdd(center, relative, out position);
    }
}
```

The precision of the recovered position is set by the fact that render coordinates are `float`. For a farther object the mapping compresses the distance more, so the logical distance that one `float` step corresponds to is larger. **Do not save the recovered value as the source of truth for the original position.** The source of truth is the Logical Transform's values.

## Map and unmap distances only

When you do not need the direction, you can map only the distance.

| Direction | Method | Input | Output |
| --- | --- | --- | --- |
| Logical → render | `RadialSettings.TryMapDistance` | A `Scalar` distance (0 or more) | A `float` render distance |
| Render → logical | `RadialSettings.TryUnmapDistance` | A `float` render distance (0 or more) | A `Scalar` logical distance |
| Scale factor | `RadialSettings.TryGetLog2Scale` | A `Scalar` distance | The $\log_2$ of render distance ÷ logical distance |
| Position and scale factor together | `RadialSettings.TryProject` | A relative position | The render relative position, and the $\log_2$ of the scale factor |

```csharp
using Omni;
using UnityEngine;
using L = Omni.Logical;

public static class DistanceMapExample
{
    public static void Run()
    {
        var settings = new RadialSettings(0f); // log2(M) = 0, that is, M = 1

        if (L.Scalar.TryParse("1000", out L.Scalar km) &&
            settings.TryMapDistance(km, out float rendered))
        {
            Debug.Log(rendered); // About 9.967 (logical 1 km, with M = 1)

            if (settings.TryUnmapDistance(rendered, out L.Scalar back))
            {
                Debug.Log(back); // About 1000
            }
        }
    }
}
```

The `RadialSettings` constructor takes `log2(M)` as its argument. Do not pass $M$ itself.

## Read the information of the camera being rendered

You can read the center of the mapping, the settings, the near and far, and the values passed to the GPU for the camera being rendered with `RadialViewRegistry.TryGetCurrent`. Pass the camera's `EntityId` (`camera.GetEntityId()`).

```csharp
using Omni;
using Omni.Rendering.Radial;
using UnityEngine;
using UnityEngine.Rendering;

public static class ViewSnapshotProbe
{
    public static void Start()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    public static void Stop()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
    }

    private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        // Returns only values published for the current frame. Returns false for values from a previous frame
        if (!RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot view))
        {
            return;
        }

        Debug.Log(
            $"{camera.name}: 写像の中心 = {view.WarpCenter}, " +
            $"論理 Near = {view.NearClip}, 論理 Far = {view.FarClip}, " +
            $"Radial 有効 = {view.IsRadialActive}");
    }
}
```

These are the main fields of `ViewSnapshot`.

| Field | Content |
| --- | --- |
| `WarpCenter` | The logical position of the center of the mapping (`Position3`) |
| `Eye` | The logical position of the eye (`Position3`) |
| `NearClip`, `FarClip` | The logical near and far (`Scalar`) |
| `RenderNearClip`, `RenderFarClip` | The near and far for rendering (`float`) |
| `Settings` | The `RadialSettings` of that view. It can be used with `TryMap` |
| `GpuFrame` | The values passed to the GPU (`GpuFrame`) |
| `IsRadialActive` | `true` when the mapping is enabled for that camera |
| `IsEyeAtWarpCenter` | `true` when the eye and the center of the mapping are the same (`false` for the observer camera) |
| `IsFailOpen` | `true` when it falls to the side of showing everything because culling is not possible |

- **Values from a previous frame are not returned.** When `TryGetCurrent` returns `false`, treat it as having no value.
- **At the point where `TryGetCurrent` returns `true`, the drawing preparation for that camera is finished.** There is no guarantee whether your own handler on `beginCameraRendering` is called before or after Omni's processing (not verified). When it returns `false`, do nothing and wait for the next frame. When you add your own drawing, use the registration in [Connect your own GPU-driven drawing](external-draw-paths.md); it is called after the drawing preparation.
- In `RadialViewRegistry`, `TryGetCurrent` is the only entry point listed in the API reference.

## Do not convert to float early

Converting logical coordinates to `float` is limited to three situations.

1. **The boundary with drawing, the proxy, and the GPU.** This is the mapped relative position (`TryMap`), or a small value after making it relative to the camera.
2. **A small difference made relative to the camera.** Find the difference in Logical form with `Position3.TryDifference`, and then convert with `Vector3.TryToFloat3`.
3. **Numbers for display.** For example, text in the UI, where precision is not needed.

Avoid writing it like this.

```csharp
// Bad example: it converts the absolute positions to float first, and then finds the difference
if (a.TryToFloat3(out float3 fa) && b.TryToFloat3(out float3 fb))
{
    float3 difference = fa - fb; // With huge positions, small differences disappear
}
```

```csharp
// Good example: find the difference in Logical form, and convert to float once it is small
if (L.Position3.TryDifference(a, b, out L.Vector3 difference) &&
    difference.TryToFloat3(out float3 small))
{
    // small keeps its precision as the difference between the two points
}
```

The precision of a `float` is about 1 mm at 10,000 m, about 7.8 mm at 100,000 m, and about 6.3 cm at 1,000,000 m. At 1 astronomical unit ($1.5\times10^{11}$ m), one step is about 16 km ($2^{14}$ m). The resolution that Logical coordinates hold ($2^{-96}$ m) is lost at the moment you convert to `float`.

The value that Unity's `Transform` holds as `float` is a proxy made from the Logical Transform. If you read Unity's `transform.position` and use it in calculations, the same problem occurs. The source of truth for position is the value of `Omni.Logical.Transform`.

## Notes

- **Pass `TryMap` a position relative to the center.** If you pass an absolute position, the result is not meaningful.
- **The center of the mapping is not always the camera position.** With the observer camera, the center of the mapping and the eye are different. To check, read `ViewSnapshot.WarpCenter` and `IsEyeAtWarpCenter`.
- **The mapping is separate for each camera.** When there are several cameras, use the `RadialSettings` made from that camera's `RadialCamera` (or `ViewSnapshot.Settings`).
- **Do not use `TryMap` for a camera that does not map (no `RadialCamera`, disabled, or orthographic).** For that camera, the relative position is used for drawing as it is. Tell them apart with `IsRadialActive`.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Mapping and unmapping | `Assets/Omni/Core/Runtime/RadialSettings.cs` | `TryMap`, `TryUnmap`, `TryMapDistance`, `TryUnmapDistance`, `TryProject`, `TryGetLog2Scale`, `FromDriver` |
| Information about the camera being rendered | `Assets/Omni/Core/Runtime/Render/RadialViewRegistry.cs` | `TryGetCurrent` |
| What the information contains | `Assets/Omni/Core/Runtime/Rendering/Radial/ViewSnapshot.cs` | `WarpCenter`, `Settings`, `IsRadialActive`, `IsEyeAtWarpCenter` |
| Values passed to the drawing side | `Assets/Omni/Core/Documentation/ShaderApi.md` | "External draw paths" |
| Safe range (the range that needs a proxy) | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit` |

## Related

- [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md)
- [RadialSettings (API reference)](../APIReference/CSharp/Runtime/components/radial-settings.md)
- [RadialViewRegistry (API reference)](../APIReference/CSharp/Runtime/rendering/radial-view-registry.md)
- [Using the runtime API](runtime-api.md)
- [Connect your own GPU-driven drawing](external-draw-paths.md)
