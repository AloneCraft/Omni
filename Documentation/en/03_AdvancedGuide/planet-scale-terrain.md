---
id: advanced.planet-scale-terrain
status: draft
description: Steps for building terrain for a planet with a radius of millions of meters, using the experimental VirtualGeometry. The component that returns heights, how to place the terrain, the settings, capacity limits, and how to investigate when nothing is drawn.
translationOf: 74f0faac06ee4bcb
---
# Build planet-scale terrain

What is feasible: **Needs experimental features (experimental)**. **Experimental features are not officially supported.** Type names, namespaces, locations and behavior can change. Bug fixes and compatibility across versions are not promised. This page is a starting point for trying it in your own project.

VirtualGeometry (VG) is a mechanism in which the GPU chooses, for each small chunk of triangles (a cluster), the detail the screen needs and draws it. Combined with logarithmic rendering, it can draw terrain the size of a moon or planet, from the overall shape seen from space to the relief at your feet, within the on-screen error. The source of truth for coordinates is the Logical coordinates, so precision does not drop even on very wide surfaces.

## What you will build

A sphere with a radius of 1,737,400 m is displayed as terrain with relief. When the camera approaches, only the parts you can see become finer.

The Moon demo shows a distant horizon and local relief at different levels of detail. The height provider below receives both the direction on the sphere and the required sample spacing.

![Relief and horizon near the lunar surface](../../Shared/Images/moon-ground.webp)

## Prerequisites

- The Omni core and the experimental features package `com.alonecraft.omni.experimental` (display name Omni Experimental) are installed. For how to install it, see [Experimental features](../02_UserGuide/experimental-features.md). The VG parts are compiled as soon as you install it.
- Rendering is Direct3D 12 on Windows or WebGPU on the web. URP is Forward or Forward+. MSAA, XR, cameras other than the Base of a Camera Stack, and cameras other than the Game View and Scene View are not supported.
- To check how the terrain looks in an automated test, omit `-nographics` when launching Unity. On Windows, specify `-force-d3d12` and check the startup log to see which device rendered the scene.
- Burst, Collections and VFX Graph, which VG uses, are installed.
- In the asmdef of the script that uses it, add the experimental features assembly to `Assembly Definition References`. The experimental features assembly is not referenced automatically (`autoReferenced: false`).
- You can switch to Logarithmic Rendering ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)).

## Steps

### 1. Add VG to the Renderer

1. Select the URP Renderer you use.
2. From `Add Renderer Feature`, add `Virtual Geometry`.
3. Set the Depth Copy Shader to `Hidden/Universal Render Pipeline/CopyDepth`.

If even one Renderer Feature has not been confirmed as compatible, VG does not draw. The ones you can use together are SSAO, Decal, Render Objects, Full Screen Pass, OmniMotionBlur and OmniVirtualShadows.

### 2. Create the terrain Material

1. Choose the Shader to use for the terrain.
2. Choose the menu `Assets/Virtual Geometry Shaderを作成` (create a Virtual Geometry Shader). A `.vgshader` is created. It is a Shader with a VG Pass added to the original Passes. Converted versions of URP Lit, Simple Lit, Complex Lit and Unlit are included.
3. Create a Material from the `.vgshader`.

### 3. Write the component that returns heights

Heights come from `IPlanetHeightProvider`. The value you return is the height (m) above a sphere of radius R. The input is a unit vector in the planet's local coordinates. `spacingMeters` is the mesh spacing, and you can use it for band limiting, to drop wavelengths too short to be represented at that spacing (0 means the full band).

```csharp
using VirtualGeometry.World;

// Heights of a planet with relief. Always returns the same value for the same arguments.
public sealed class WavyHeights : IThreadSafePlanetHeightProvider
{
    // Upper bound of the absolute height (m). It goes into the range used for choosing cells.
    public double MaximumAbsoluteHeightMeters => 8000.0;

    public double SampleHeightMeters(double unitX, double unitY, double unitZ, double spacingMeters)
    {
        double wave = System.Math.Sin(unitX * 40.0)
                    * System.Math.Sin(unitY * 40.0)
                    * System.Math.Sin(unitZ * 40.0);
        return wave * MaximumAbsoluteHeightMeters;
    }
}
```

- It always returns the same value for the same arguments. This is the condition for the shape not changing even when cells are rebuilt.
- A component that does not change state can implement `IThreadSafePlanetHeightProvider`, which lets the work of building cells go to a worker. A component that does not implement it is called from the main thread.

### 4. Place the terrain

Add the components to an inactive GameObject, configure them, and then activate it.

```csharp
using UnityEngine;
using VirtualGeometry.World;

public sealed class PlanetBuilder : MonoBehaviour
{
    [SerializeField] Material terrainMaterial; // A Material made from a .vgshader

    void Start()
    {
        var planet = new GameObject("惑星");
        planet.SetActive(false);

        // The source of truth for position is the Logical coordinates. Use AddTo when adding from code.
        global::Omni.Logical.Transform.AddTo(planet);

        var source = planet.AddComponent<PlanetHeightTerrainSource>();
        planet.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();

        // The component that returns heights, the radius (m), the maximum number of divisions, and the allowed on-screen error (pixels).
        source.Configure(new WavyHeights(), 1737400f, 20, 4f);
        source.Material = terrainMaterial;

        planet.SetActive(true);
    }
}
```

Because there is a namespace called `VirtualGeometry.Omni`, write Omni types starting from `global::Omni`.

### 5. Adjust the camera

1. Check that the camera has a `RadialCamera` ([Camera](../02_UserGuide/camera.md)).
2. Change the logical near according to the altitude. The method is in [Descend from orbit to the surface](orbit-to-surface.md).

## Settings

These are the main settings of the spherical terrain (`PlanetHeightTerrainSource`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `targetPixels` | 2 | The allowed on-screen error (pixels). A larger value is coarser and lighter |
| `maximumLevel` | 16 | The maximum number of divisions |
| `poolCapacity` | 1024 | The number of terrain cells that can be kept ready |
| `horizonCulling` | true | Do not draw beyond the horizon |
| `radius` | 1737400 | The radius (m). The default is the Moon |
| `gridQuads` | 64 | The grid detail of one cell (8, 16, 64) |
| `buildMillisecondsPerFrame` | 4 | The upper limit of time spent building vertices in one frame (ms) |

A wide flat floor can be made with `PlanarTerrainSource` (a plane). A plane has only height 0, so build terrain with height from a sphere.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Add `Omni.Logical.Transform` | `AddTo` | To make the Logical coordinates the source of truth for position. If you call `AddComponent` directly and the parent has none, a confirmation dialog appears and stops everything |
| Add `OmniPlanetPlacement` | Required | To place the terrain in Logical coordinates and draw it with the Radial mapping. In logarithmic rendering the depth follows the logarithmic mapping, so hidden-object removal (HZB) is not used and only things outside the view are removed |
| Return heights through `IPlanetHeightProvider` | The same value for the same arguments | So that the drawn vertices and the ground-contact queries at your feet use the same values |
| Do not build a cell that cannot return a value | Keep drawing the parent cell | So that the ground is not filled with a plausible fake height |

## Results

- From the whole sphere down to the relief where you approach, everything is drawn by one GameObject.
- The far side and anything beyond the horizon are not drawn.

## Notes

- **When capacity is exceeded, holes open without any message.** Whatever exceeds what can be drawn in one frame (16 Mi indices by default) is discarded, and black holes open. The terrain prevents this by automatically lowering the amount it selects. The diagnostic that counts overflow runs only in the Editor, not in a Player.
- **If there are not enough cells, the terrain stays coarse.** If `poolCapacity` is too small, fine cells are not built (`StarvedRequests` increases). When there are several cameras or surfaces, review the number of cells and the GPU budget.
- The reason nothing is drawn does not appear in the Console. For terrain, read `UnsupportedReason(camera)` and `OmniPlanetPlacement.LastFailure`.
- On WebGPU, cells and the draw frame must fit in 128 MiB (about 900 cells). In an environment where the GPU resource limits are not enough, nothing is drawn and the reason is recorded.
- When you use measured elevation, there is a Streaming component that fetches only the heights you need. It is an experimental feature, and its usage is in the Streaming section of [Experimental features](../02_UserGuide/experimental-features.md).
- The compute shaders and HLSL includes are hard-coded to the location `Packages/com.alonecraft.omni.experimental/VirtualGeometry/` inside the package. Do not move the package contents to `Assets` or elsewhere.
- The components that layer celestial body heights (local overrides, detail amplification and so on) are in `Runtime/World` of the VG assembly set.

## Related

- [Tutorials and what is feasible today](index.md)
- [Descend from orbit to the surface](orbit-to-surface.md)
- [Experimental features](../02_UserGuide/experimental-features.md)
- [Connect to procedural terrain generation](../04_DeveloperGuide/procedural-terrain.md)
- [Terrain and vegetation](../02_UserGuide/terrain.md)
