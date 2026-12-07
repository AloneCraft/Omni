---
id: overview.use-cases
status: draft
description: This page explains, using the demos included with Omni as examples, the kinds of projects Omni suits (space and astronomy, descent to a planet, scale education, huge structures) and the kinds it does not suit.
translationOf: e974cca7929871c9
---
# Use cases

Omni is best for **works that show the difference in size itself**. It is not suitable for every use. Check both sides before you buy.

This page does not list customer case studies. The only examples are the demos included with Omni.

## Cross scales with one camera

Compare the camera image with the outside view while near and distant objects remain visible. Try this when deciding whether a shot in your project needs both scales at once.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="Cross scales with one camera" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/radial-world-explorer/index.html)

## Good fits

| Use | What you can do | Example (included demo) |
| --- | --- | --- |
| Showing space and astronomy | View the bodies of the solar system at their real sizes and distances | [SolarSystem](demos.md#solarsystem) |
| Descent to a planet | Move the camera continuously from orbit down to near the surface | [EarthToMoon](demos.md#earthtomoon) |
| Scale education | Show differences in size in order, from a proton to the universe | [CosmicScale](demos.md#cosmicscale), [CosmicHierarchy](demos.md#cosmichierarchy) |
| Huge structures | Connect a distant view to fine detail | VoidMegastructure (experimental. See [Demo scenes](demos.md#experimental-demos)) |

The reason it suits these uses is that it holds positions with high precision and can draw everything from close up to far away with one camera ([The problems Omni solves](problems.md)).

## Thinking by type of work

- **Science visualization, education, planetarium shows, and video.** If the goal is to show differences in size, Omni's strengths show.
- **Games set in space or on planets.** Omni supports positions and drawing. However, the gameplay systems (physics and collision) stay as they are in Unity. Integration with physics is under verification in 0.1.
- **You already have a URP project and assets.** You can add Omni without moving to another engine. Omni converts Materials and Shaders to logarithmic versions ([How Omni differs from standard Unity rendering](standard-vs-omni.md)).

## Poor fits

| Use | Reason |
| --- | --- |
| Works for smartphones or tablets | Android and iOS are not supported (Shader Model 4.5 is required) |
| 2D works | 2D drawing (such as Sprites) is not made logarithmic |
| Works that use the Deferred Renderer | Not supported. The build stops |
| Works that use HDRP or the Built-in pipeline | Only URP is supported |
| Ordinary large worlds up to several tens of km | Standard Unity can handle these. If a method such as shifting the origin is enough, you may not need Omni |
| Works that put photo-like looks first | Omni is good at drawing differences in size. The finish is decided by the quality of Unity Materials and Lights |

For a list of environments and features that are not supported, see [Limitations](limitations.md) and [Requirements](requirements.md).

## Try it before you decide

You can check for yourself with the demos and Quick Start. The demos are described in [Demo scenes](demos.md).

## Related

- [Demo scenes](demos.md)
- [Limitations](limitations.md)
- [Requirements](requirements.md)
- [Advanced Guide](../03_AdvancedGuide/index.md)
