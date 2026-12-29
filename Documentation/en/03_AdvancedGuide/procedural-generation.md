---
id: advanced.procedural-generation
status: draft
description: Using the experimental PcgWfc and the VoidMegastructure demo as teaching material, this page explains how to build a layout that gives the same result every time from a version and a seed. It includes advancing little by little within a per-frame time budget, and a setup that shows each cell with a VirtualObject.
translationOf: 7028d949ef847995
---
# Work with procedural generation

What is feasible: **Needs experimental features (experimental)**. **Experimental features are not officially supported.** Type names, namespaces, locations and behavior can change. Bug fixes and compatibility across versions are not promised. This page is a starting point for understanding what happens inside the demo and for trying it in your own project. It is not a guaranteed specification.

PcgWfc is a foundation for procedural generation that places things from rules. What exists today is the mechanism that decides places and puts things there (PCG). The mechanism that fills a grid with rules between neighbors (WFC) does not exist yet.

## What you will build

A giant nested box structure floats in the void. From far away it is a 10 km mass, as you approach it splits into fine shapes, and closer still you can see chips 0.5 m across. With the same version and seed, the same structure appears every time you come back.

These captures of Void Megastructure show faint clusters at a distance and individual faces and gaps up close. It is this arrangement that should repeat when you return with the same version and seed.

![Clusters of structures at 10 km](../../Shared/Images/procedural-far.webp)

![Structure faces and gaps at 50 m](../../Shared/Images/procedural-near.webp)

## Prerequisites

- The Omni core and the experimental features package `com.alonecraft.omni.experimental` (display name Omni Experimental) are installed. For how to install it, see [Experimental features](../02_UserGuide/experimental-features.md).
- To use PcgWfc you need Burst and Collections.
- In the asmdef of the script that uses it, add the experimental features assembly to `Assembly Definition References`. The experimental features assembly is not referenced automatically (`autoReferenced: false`).
- Import the VoidMegastructure demo by selecting `Omni Experimental` in the Package Manager and choosing `Void Megastructure and Debris` in the `Samples` tab. The import destination is `Assets/Samples/Omni Experimental/<version>/`.

## The ideas behind PcgWfc

| Idea | Content |
| --- | --- |
| The same key gives the same result | With the same version and seed, the result is the same regardless of the order of creation or the number of threads |
| It can be advanced little by little | It advances within a per-frame time budget, so it works even on the web, where threads cannot be used |
| It does not depend on Omni | The foundation (`PcgWfc.Core`, `PcgWfc.Pcg`) does not reference Omni, Entities or rendering |
| It has no shape | A placed record holds only the prototype index and the pose. Turning it into a shape is up to the user |

That the same world appears every time you come back is the foundation for showing an endless world in logarithmic rendering.

## Steps

### 1. Build rules and try them

This is the shortest way to use it. It scatters points, varies their size and orientation, and chooses what to place.

```csharp
using PcgWfc.Pcg;
using Unity.Mathematics;
using UnityEngine;

public sealed class PcgTry : MonoBehaviour
{
    void Start()
    {
        var graph = new PcgGraph(
            new ScatterNode(id: 1, spacing: 2, minDistance: 3),
            new RandomizeNode(id: 2, minScale: 0.8f, maxScale: 1.2f),
            new SpawnNode(id: 3, prototypes: new[] { 0, 1 }));

        PcgInstance[] items = PcgSimple.Generate(graph, new double3(0, 0, 0), new double3(100, 0, 100), seed: 1234);
        Debug.Log("置いた数: " + items.Length);
        if (items.Length > 0)
        {
            Debug.Log("最初の 1 つ: 原型 " + items[0].Prototype + "、ID " + items[0].StableId);
        }
    }
}
```

- The index of a component (`id`) becomes part of the key to the result. Do not change it.
- If you run it again with the same version and seed, you get the same count and the same IDs. If you change the seed, they change.

### 2. Advance little by little

To advance within a per-frame time budget, use `PcgGenerator`.

```csharp
using PcgWfc;
using PcgWfc.Pcg;
using Unity.Mathematics;
using UnityEngine;

public sealed class PcgBudgeted : MonoBehaviour
{
    PcgGenerator generator;

    void Start()
    {
        var graph = new PcgGraph(
            new ScatterNode(id: 1, spacing: 2, minDistance: 3),
            new SpawnNode(id: 2, prototypes: new[] { 0 }));

        generator = new PcgGenerator(graph, PcgExecutionMode.Inline); // With Worker it advances with a Job
        var region = new RegionId(PcgSimple.SpaceId, PcgContext.AllLevels, 0, 0, 0);
        generator.Begin(new GenerationKey(version: 1, seed: 1234), region,
            new RegionBounds(new double3(0, 0, 0), new double3(100, 0, 100)));
    }

    void Update()
    {
        if (generator == null) return;

        // Up to 2 milliseconds per frame.
        PcgStatus status = generator.Step(budgetMilliseconds: 2);
        if (status == PcgStatus.Ready)
        {
            Debug.Log("できた: " + generator.Instances.Length);
            generator.Dispose();
            generator = null;
        }
        else if (status == PcgStatus.Failed)
        {
            Debug.LogError("失敗: " + generator.FailureReason);
            generator.Dispose();
            generator = null;
        }
    }
}
```

### 3. See the cells and points in the Scene

Add `PcgWfc Preview` (`PcgWfcPreview`) to an empty GameObject. The cells, the placed points and the no-placement areas are drawn in the Scene. If you change the values (version, seed, cell side, spacing, minimum distance and so on), it is rebuilt. Each cell is built separately, so you can check by eye that points do not overlap or go missing at the borders.

### 4. See the nested giant structure (VoidMegastructure demo)

1. Open `VoidMegastructure.unity` of the imported demo (it is placed in `Assets/Samples/Omni Experimental/<version>/Void Megastructure and Debris/VoidMegastructure/`).
2. Press Play. Among the cells around the origin, the structure is built only where there is a box.
3. As you approach, only the near parts become finer and split into the small cells of the next layer.

The demo is built as follows.

| Part | How the demo builds it |
| --- | --- |
| Shape | A box 4,096 m on a side is divided in a nested way, at most 13 times, by rules (`SubdivideNode` and `SubdivisionRules`) |
| Cells | One VirtualObject (VO) per cell. It switches the level of detail by the size on the screen (pixels) |
| Layers of cells | With `tiers`, you decide, for each layer, the cell size, the detail, and the pixel size at which the level goes up (the default is 2 layers) |
| How it advances | The generation of cells advances little by little with `PcgGenerator` |
| Limits | At most 150,000 boxes and 1.5 million triangles per cell. A cell that exceeds them is not built, with the reason shown as a warning, and is displayed at the next coarser level. It is never a shape cut off partway |
| Shadows | It fits within 10 km near the origin, so the structure itself does not use the Radial mapping. Shadows use virtual shadow maps |

The main settings of the demo (`VoidMegastructure`) are `version` (default 1), `seed` (default 20261122), `cellSize` (default 4096), `maxDivision` (default 13), `viewExtent` (default 4096) and `material` (required). Without `material`, nothing can be built.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Make the key `version` and `seed` | For example 1 and 1234 | With the same key, the result is the same regardless of order or number of threads. Even when rebuilt, the world does not change |
| Make decisions with integers | Round field values to integers before comparing | To avoid the result varying between environments because of floating-point error. If a field returns a non-finite value, it becomes `PcgStatus.Failed` |
| Advance with a time budget | `Step(budgetMilliseconds)` | Does not stall a frame. Works even on the web, where threads cannot be used |
| Fix the component indexes | `id` | A component's index becomes a key for the random numbers. If you change it, other results change too |
| Use one VO per cell | VoidMegastructure | To switch the level of detail by the cell's size on the screen. It is decided by pixels, not distance, so the same order of levels works even when the apparent size changes |

## Results

- With the same version and seed, you get points with the same count and the same IDs.
- In the demo, you see everything from the distant mass to the fine nearby shapes without a seam.

## Notes

- **When you change the rules and the result changes, the user raises the version (`version`).** If you do not, the same key gives a different result.
- To run, under Burst, a component that takes a field by type argument, you need `[assembly: RegisterGenericJobType(typeof(FieldFilterNode<your field>.FilterJob))]`.
- WFC (the mechanism that fills a grid with rules between neighbors) does not exist yet.
- The VoidDebris demo (which cuts out part of the giant structure and sends tens of thousands of blocks flying) needs Entities, Unity Physics and Entities Graphics. In a project that does not have them, this part is not compiled (no error appears; it just does not run).
- When you place procedurally generated objects in a Scene with logarithmic rendering, place them under a Logical Transform. When you place them at large coordinates, see [Build a large world](large-world.md).

## Related

- [Tutorials and what is feasible today](index.md)
- [Work with LOD](lod.md)
- [Experimental features](../02_UserGuide/experimental-features.md)
- [Connect to procedural terrain generation](../04_DeveloperGuide/procedural-terrain.md)
- [Build planet-scale terrain](planet-scale-terrain.md)
