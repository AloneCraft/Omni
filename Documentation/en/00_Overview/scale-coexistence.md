---
id: overview.scale-coexistence
status: draft
description: This page explains why a nanometre-sized object and a planet can be placed in the same Scene, and gives the usable range (about ±3.96×10²⁸ m, position precision about 1.26×10⁻²⁹ m). It includes a development capture and a sample you can open in the distributed package.
translationOf: 52e6defbc1430103
---
# Huge and tiny scales in one scene

In Omni, you can place nanometre-sized objects and planets **in the same Scene, in the same space**. You still use one camera. You do not need separate Scenes or stacked cameras.

## Why this works

There are two reasons.

1. **Positions are held with the same precision everywhere.** Omni holds positions as 192-bit fixed point (Logical coordinates). The precision of a position does not change even when you are far from the origin. A Unity `float` becomes coarser the farther it is from the origin.
2. **Distances are compressed when drawing.** Near objects keep their shape, and distant objects are compressed so that they fit on the same screen ([Radial logarithmic rendering, intuitively](radial-log-rendering.md)).

The next diagram compares how a small object far away looks in Unity's `float` and in Omni's Logical. Move "Distance from the origin" to the right, and the `float` shape on the left breaks and finally collapses into points. Drag across a picture to move the object and see the `float` position jump in steps.

<iframe class="omni-interactive" src="../../Shared/Interactive/far-small-object/index.html" title="How does a small object far away look?" loading="lazy" height="820"></iframe>

If the diagram does not appear, [open the interactive diagram on its own](../../Shared/Interactive/far-small-object/index.html).

## Usable range

| Item | Value |
| --- | --- |
| Position range | About ±3.96×10²⁸ m (less than 2⁹⁵ m) |
| Position precision | About 1.26×10⁻²⁹ m (2⁻⁹⁶ m). The same everywhere |

The radius of the observable universe is about 4.4×10²⁶ m, which fits within this range. A proton (about 10⁻¹⁵ m) can also be placed with the same precision.

Position precision and the precision you see on screen are different things. When drawing to the screen, the values are converted to finite values that the GPU can handle. The precision on screen depends on the camera settings and the resolution.

Calculations that might overflow do not silently round or stop at a limit. They return a failure.

## Checking with verification Scenes

The image shows the development verification scene. The table lists scale comparisons from that project. To switch rendering modes in the distributed package, [import the Quick Start sample](../01_QuickStart/sample-scene.md) and open `QuickStart.unity`.

![Verification scene containing spheres at nanometre and metre scales](../../Shared/Images/nanometres-metres.webp)

| Scene | What you see |
| --- | --- |
| `Scale_NanometresAndMetres.unity` | The shape of a nanometre object and the shape of a metre object |
| `Scale_MillimetresAndMetres.unity` | The shape of an object about 1 mm and the shape of an object about 1 m |
| `Scale_EightMetresToPlanetSize.unity` | The outlines of spheres 8 m, 4,096 m, and 16,777,216 m in diameter |

The [CosmicScale](demos.md#cosmicscale) demo shows, while the camera keeps moving backward, everything from a proton to the observable universe.

## Things to note

- **Position precision and visual precision are different.** Even if positions are held finely, the shape of an object (its Mesh vertices) is still held as `float`. Do not bake positions far from the origin into the Mesh. Place them with the position of the Logical Transform instead.
- **Very large surfaces and very long objects may need to be split.** For details, see [Limitations](limitations.md) and [Known issues](../Support/KnownIssues/index.md).

## Related

- [The problems Omni solves](problems.md)
- [Radial logarithmic rendering, intuitively](radial-log-rendering.md)
- [Technical reference: how numbers are represented](../05_TechnicalReference/logical-numbers.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
