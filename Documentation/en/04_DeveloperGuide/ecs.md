---
id: developer.ecs
status: draft
description: ECS (DOTS) and Entities Graphics are not supported by logarithmic rendering in Omni 0.1, and both the switch and the Player Build stop. This page separates what is implemented, the research demos, and the 0.2.0 plan.
translationOf: d3636f0d49ea58d7
---
# Working with ECS (DOTS)

**Omni 0.1 does not support logarithmic rendering of objects drawn with DOTS and Entities Graphics.** If you switch to logarithmic rendering in a project that has SubScenes or Entities Graphics drawing, the switch stops and shows a reason. The Player Build also stops if a camera that uses logarithmic rendering and a SubScene are in the same build.

In standard Unity, DOTS and Entities Graphics work normally. Only Omni's logarithmic rendering stops.

## Behavior in 0.1

| Situation | Result |
| --- | --- |
| When switching to logarithmic rendering, the Scene has a SubScene or Entities Graphics drawing | The switch stops. Cameras, Materials, and VFX are not touched |
| In a Player Build, a camera that uses logarithmic rendering and a SubScene are in the same build | The build stops |
| You put DOTS objects in a separate Scene | That Scene is not a target of logarithmic rendering. It can be used with standard drawing |

What you do: put DOTS objects in a separate Scene, or treat them as outside the scope of 0.1. In an environment where the Entities package is not installed, this check always passes.

The state is also described in [Known issues](../Support/KnownIssues/index.md).

## Paths you can use with DOTS in 0.1

Inside Omni there is a path that passes objects from Entities and Systems to Omni's batched rendering (BatchRendererGroup, BRG). It is an ECS path, but it **is not the Entities Graphics drawing path** (as the 0.2.0 plan document says). There is no public procedure in 0.1 for users to use this path.

A path that draws outside the Renderers Omni collects (such as your own GPU-driven drawing) can be connected with `ExternalDrawPaths`. The VoidDebris demo of the experimental features draws blocks that fly with DOTS (Entities and Unity Physics) through this path. This demo does not use Entities Graphics. This is because 0.1 stops logarithmic rendering of objects drawn with DOTS. For the procedure, see [Connect your own GPU-driven drawing](external-draw-paths.md).

## Research demos (experimental features)

The experimental features include **research demos** that try whether objects drawn with DOTS can be drawn with logarithmic rendering. **They are not officially supported** ([Experimental features](../02_UserGuide/experimental-features.md)).

- `DotsRadialResearchBase.unity`: Lines up the logarithmic variants of 17 standard URP 3D shaders using DOTS drawing data. You change the number of Entities to add (0, 4,096, 16,384, 65,536) and the share that moves every frame (0, 1, 10, 100%) with buttons on the screen.
- `DotsRadialRouteComparison.unity`: Compares the same objects drawn with GameObjects and drawn with DOTS.

To use them, add `com.unity.entities` and `com.unity.entities.graphics` in Package Manager, and import the sample "DOTS Radial Research". In a project that does not have them, this part is not compiled (no error appears; it just does not work).

Limits of the demos:

- Behavior in the Player and on the Web has not been confirmed.
- If you use the non-DOTS version of the same logarithmic shader in the same Editor session, the DOTS exhibit turns magenta. It returns if you restart the Editor.
- The menu that rebuilds the demo Scenes is for developers and is not in the distribution.

## The 0.2.0 plan (a plan, not an implementation)

As work for 0.2.0 and later, there is a plan to connect Unity's standard Entities Graphics to Omni's Logical / Radial drawing. **The content of this page is an outline of the plan. It is not included in 0.1, and it is not necessarily implemented.** The schedule and content may change.

Connection points in the plan:

- Make an Entity's Logical position, rotation, and scale the source of truth, and do not convert huge absolute values early into the float of `LocalToWorld`.
- Separate the finite Transform that Entities Graphics uses from the camera-relative Logical / Radial data that shaders use.
- Identify the connection points where the bounds (RenderBounds, chunk and world bounds, CPU / GPU culling) match Radial's visible range.
- Supply the Material properties and the per-camera Radial data with the same frame and version.
- Pass the current and previous-frame Logical state of objects and cameras to Motion Vectors.

Acceptance conditions of the plan (planned):

- Run the same cases as the GameObject and Omni BRG paths, in both Forward and Forward+.
- State does not leak with a normal camera, with several Omni cameras, or when the order of cameras is swapped.
- Verify the actual Passes of Depth, DepthNormals, Shadow, and Motion Vectors.
- Run in the Editor's Play Mode and on Windows Standalone (Direct3D 12). Unsupported platforms are recorded as not run or not supported.

The plan is that the VFX path that passes from an Entity to a VisualEffect is shown as Hybrid, and is not consolidated into Entities Graphics native drawing.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The check that stops 0.1 | `Assets/Omni/Core/Editor/Build/OmniDotsRadialGuard.cs` | `OmniDotsRadialGuard`, `IDetector` |
| The description of known behavior | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | "Using DOTS / Entities Graphics stops the switch" |
| The research demos, VoidDebris | `Assets/Omni/Core/Documentation/ExperimentalFeatures.md` | "DOTS Radial research demos", "VoidDebris demo" |
| The 0.2.0 plan | `DevelopmentDocs/Plans/0.2.0/OmniEntitiesGraphicsIntegration.md` | "Required connections", "Acceptance conditions" |

## Related

- [Connect your own GPU-driven drawing](external-draw-paths.md)
- [Experimental features](../02_UserGuide/experimental-features.md)
- [Known issues](../Support/KnownIssues/index.md)
- [Limitations](../02_UserGuide/limitations.md)
