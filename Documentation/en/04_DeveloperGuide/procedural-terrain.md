---
id: developer.procedural-terrain
status: draft
description: How to use the entry point (IPlanetHeightProvider) that passes your own height function to the experimental VirtualGeometry feature. It is an experimental API, is not officially supported, and may change.
translationOf: c37458f4237457bf
---
# Connect procedural terrain generation

> **This is an experimental API. It is not officially supported.** Type names, namespaces, locations, and behavior may change without notice. Bug fixes and compatibility across versions are also not promised. This page is a clue for understanding what happens in the experimental-feature demos and for trying it in your own project. It is not a guaranteed specification. For how experimental features are positioned, see [Experimental features](../02_UserGuide/experimental-features.md).

The experimental VirtualGeometry (VG) feature draws a planet's surface only as finely as the screen needs. The **height** of the surface is returned by the function `IPlanetHeightProvider` that you pass in. With this entry point, you can connect your own procedural generation (noise, measured data, rules) to VG terrain.

## Why neighbouring terrain cells must agree on height

Imagine two terrain cells meeting at the lunar horizon. A query at their common boundary must return the same height from either cell, including after the camera returns and just one cell is rebuilt.

![Relief and horizon near the lunar surface](../../Shared/Images/moon-ground.webp)

## Prerequisites

- Experimental features are distributed as a separate package from Omni itself, `com.alonecraft.omni.experimental`. Install Omni itself first, and then install `Omni.Experimental-<version>.tgz` of the same version from Package Manager with "Add package from tarball".
- The experimental assemblies are **not referenced automatically** (`autoReferenced: false`). To use them from your own scripts, add the following assembly to `Assembly Definition References` of the asmdef on the using side.

  ```text
  Omni.VirtualGeometry.Runtime
  ```
- Add the Renderer Feature `Virtual Geometry` to the URP Renderer, and put `Hidden/Universal Render Pipeline/CopyDepth` in the Depth Copy shader.
- Make the terrain Material from a `.vgshader` (a shader made by adding a VG Pass to the original shader). You can create it with the menu `Assets/Virtual Geometry Shaderを作成`.
- The targets for drawing are Windows (Direct3D 12) and Web (WebGPU), with URP Forward and Forward+. MSAA, XR, and Deferred are out of scope.
- When you launch Unity with `-batchmode -nographics` and the log shows `Renderer: Null Device`, VG skips creating its GPU render passes. You can still test the height function on the CPU. Omit `-nographics` to check terrain rendering or depth.

## The contract for returning heights

```csharp
public interface IPlanetHeightProvider
{
    double MaximumAbsoluteHeightMeters { get; }
    double SampleHeightMeters(double unitX, double unitY, double unitZ, double spacingMeters);
}
```

| Member | Meaning |
| --- | --- |
| `MaximumAbsoluteHeightMeters` | An upper bound (m) of the absolute value of the height. It is included in the range used to select terrain cells (Cell) |
| `SampleHeightMeters` | Returns the height (m) above a sphere of radius R. The direction is a **unit vector** `(unitX, unitY, unitZ)` in the planet's local coordinates. `spacingMeters` is the mesh spacing, used as a band limit that drops wavelengths too short to represent at that spacing (0 means the full band) |

The contract to keep:

- **Always return the same value for the same arguments.** The assumption is that the shape does not change even when a Cell is rebuilt.
- Calls come from the main thread. If it can be called from several threads at once (the call does not change any state), also implement `IThreadSafePlanetHeightProvider`. VG then builds the Cells of that source on worker threads. In environments that cannot use threads, such as WebGL, it builds them on the main thread within the frame's budget.
- If you want to use a height for normals that is separate from the shape, implement `IPlanetShadingHeightProvider`. If you do not, normals are also computed from the same height as the shape.
- A Cell for which no value can be returned is not built, and its parent Cell keeps being drawn. It is not filled with a plausible-looking fake height.

The spaces of the coordinates: the input direction is a unit vector in the planet's local coordinates (a direction in logical space, not a target of the mapping), and the output is a height in m. The origin of a terrain Cell is found exactly in Logical coordinates, and vertices are positions relative to the Cell's origin, so precision is kept even for huge terrain.

## Pass your own heights

```csharp
using VirtualGeometry.World;

// A simple height decided only by direction. The values are for illustration.
public sealed class MyHeights : IThreadSafePlanetHeightProvider
{
    public double MaximumAbsoluteHeightMeters => 1000.0;

    public double SampleHeightMeters(double unitX, double unitY, double unitZ, double spacingMeters)
    {
        return 1000.0 * System.Math.Sin(unitX * 40.0) * System.Math.Cos(unitY * 40.0);
    }
}
```

Add these three to the GameObject that makes the terrain.

1. Logical Transform (the source of truth for position is Logical)
2. `PlanetHeightTerrainSource` (the spherical terrain)
3. `OmniPlanetPlacement` (puts it onto Omni's Logical coordinates and Radial drawing)

```csharp
var planet = new GameObject("VG の惑星");
planet.SetActive(false);
Omni.Logical.Transform.AddTo(planet);
var source = planet.AddComponent<VirtualGeometry.World.PlanetHeightTerrainSource>();
planet.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
source.Material = vgMaterial; // A Material made from a .vgshader
source.Configure(new MyHeights(), radius: 1737400f, maximumLevel: 16, targetPixels: 2f);
planet.SetActive(true);
```

Arguments of `Configure`:

| Argument | Meaning |
| --- | --- |
| `heights` | The source of heights. If `null`, a sphere with height 0 |
| `radius` | The radius (m). The example is the radius of the Moon |
| `maximumLevel` | The upper limit on the number of subdivisions |
| `targetPixels` | The screen error allowed (pixels). A larger value is coarser and lighter |

There is a namespace called `VirtualGeometry.Omni`, so write Omni's types starting from `global::Omni`.

## Combine components

Components for assembling heights are provided in `VirtualGeometry.World`.

| Component | Role |
| --- | --- |
| `PlanetZeroHeightProvider` | A sphere with height 0 everywhere |
| `PlanetAmplifiedHeightProvider` | Adds, to a base height (such as real data), details with wavelengths shorter than its band. It is a sum of octaves of 3D gradient noise, and the Hurst exponent sets the roughness |
| `PlanetLayeredHeightProvider` | A layer that rewrites the height only in part (local measurements, flattening, an island) |
| `PlanetAxisMappedHeightProvider` | When the orientation of the body's local coordinates differs from the source's, it rotates the direction before asking |

## When it is not drawn well

The reasons do not appear in the Console. You read them yourself.

- Terrain: `UnsupportedReason(camera)`, `OmniPlanetPlacement.LastFailure`
- Drawing capacity: anything beyond what can be drawn in one frame (by default 16 Mi indices) is **silently dropped**, and black holes appear. Terrain prevents this by lowering the amount it selects automatically, but in a Player the overflow diagnostic does not work.
- If there are not enough sections, fine Cells are not built and the coarse ones remain (`StarvedRequests` increases).

## Limits

- The terrain height is a function that returns a double on the CPU. The design does not keep a separate formula on the GPU.
- When there are several surfaces or several cameras, review the number of sections and the GPU budget.
- The types used here are not in the official public API in the API reference.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The contract for heights | `Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetHeightProvider.cs` | `IPlanetHeightProvider`, `IThreadSafePlanetHeightProvider`, `IPlanetShadingHeightProvider`, `PlanetAmplifiedHeightProvider` |
| The spherical terrain | `Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetHeightTerrainSource.cs` | `Configure` |
| Placement | `Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Omni/OmniPlanetPlacement.cs` | `OmniPlanetPlacement` |
| Usage and limits | `DevelopmentDocs/VirtualGeometryUsage.md` | "Terrain created at run time" |
| How experimental features are positioned | `Assets/Omni/Core/Documentation/ExperimentalFeatures.md` | "VirtualGeometry" |

## Related

- [Experimental features](../02_UserGuide/experimental-features.md)
- [Planet-scale terrain](../03_AdvancedGuide/planet-scale-terrain.md)
- [Procedural generation](../03_AdvancedGuide/procedural-generation.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
