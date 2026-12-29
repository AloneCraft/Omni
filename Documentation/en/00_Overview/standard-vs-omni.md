---
id: overview.standard-vs-omni
status: draft
description: This page compares standard Unity rendering (URP) and Omni's logarithmic rendering in a table, showing what changes and what stays the same. It also explains how to view the same Scene side by side.
translationOf: 303de12f3942734e
---
# How Omni differs from standard Unity rendering

Even when you use Omni's logarithmic rendering, **the way things look up close does not change**. What changes is how distant objects are drawn and the range of distances you can work with. Materials and Lights use the same Unity assets as before.

![A diagram showing Unity and Omni side by side. On the left, Unity's position scale becomes coarser the farther you are from the origin, and distances must fit within one range from Near to Far. On the right, Omni's position scale is the same everywhere, and distances are compressed logarithmically and drawn with one camera.](../../Shared/Diagrams/standard-vs-omni.svg)

## What stays the same

| Item | Details |
| --- | --- |
| How things look up close | Because the direction from your eye is not changed, outlines, overlaps of objects, and positions on screen are the same as in standard rendering |
| Materials and Shaders | Standard URP Materials, Shader Graph, VFX Graph, Terrain, and others are converted to logarithmic versions for use. Omni creates the logarithmic versions automatically, and the original assets are kept. For the range that can be converted, see the [Compatibility table](../Support/Compatibility/index.md) |
| Lights | Unity Lights are used. Lighting is calculated at the physical position before the mapping is applied |
| Going back | In the Omni Manager, select "Standard Rendering" to return to standard rendering |

## What changes

| Item | Standard Unity | Omni (logarithmic rendering) |
| --- | --- | --- |
| How positions are held | `float` in the Transform | Logical coordinates (192-bit fixed point) are the source of truth. The Transform is a display copy |
| Usable range | Roughly up to several tens of km from the origin | About ±3.96×10²⁸ m |
| How distant things look | Shrink in proportion to distance (the farther, the coarser the depth distinction) | Distances are compressed logarithmically when drawing. One camera can draw everything from a proton to a galaxy |
| Preparation for drawing | Not needed | You need to switch to logarithmic Shaders and Materials (done in the Omni Manager) |
| Files created | None | `Assets/Radial` and `ProjectSettings/Omni` ([Files Omni creates in your project](../APIReference/Configuration/project-files.md)) |
| Renderers you can use | Forward, Forward+, Deferred, and others | Only Forward and Forward+. Deferred is not supported |
| Environments you can use | Environments supported by URP | Requires Shader Model 4.5. Tested on Windows (Direct3D 12) and Web (WebGPU). Mobile is not supported |

"Several tens of km" is a general guide. The actual limit depends on how precise the positions need to be for your work.

## How heavy the drawing is

Logarithmic rendering adds the calculation that compresses objects to the vertex and pixel processing. Measured values compared with standard rendering are published only for an overdraw test, in [Performance characteristics and benchmarks](../05_TechnicalReference/performance.md). There are none for ordinary Scenes, because the conditions (machine, Scene, resolution) differ for each work. Switch between standard and logarithmic rendering in your own work to check.

## See the difference yourself

You can compare the same Scene in standard and logarithmic rendering by using the Quick Start Scene.

1. In the Package Manager, import Quick Start from `In Project > Omni > Samples` and open `QuickStart.unity`.
2. Press "Show the Omni Overlay location" in the guidance in the Scene View, and open the Omni Manager shown in the frame.
3. At the top, in "Switch to", choose "Logarithmic Rendering" and press "Apply". Then apply it from the confirmation window.
4. Compare a nearby object with a distant star. When you are done, select "Standard Rendering" and go back using the same steps.

For detailed steps, see [Quick Start](../01_QuickStart/index.md).

## Related

- [The problems Omni solves](problems.md)
- [Radial logarithmic rendering, intuitively](radial-log-rendering.md)
- [Limitations](limitations.md)
- [Technical reference: technical differences from standard URP](../05_TechnicalReference/differences-from-urp.md)
