---
id: guide.decals
status: draft
description: How to use the URP Decal Projector with Logarithmic Rendering, the supported uses (verification Scenes Decal_*), the conditions for your own Decal Shader Graph, and how to check when nothing is drawn.
translationOf: 8a7c389d1c8bc921
---
# Decals

This page explains how to use the URP Decal Projector with Logarithmic Rendering. A Decal projects a pattern into a box-shaped region and applies it to the surfaces that receive it.

## Is the receiver inside the projector volume?

Move the floor sample through the 5–9 m box. Compare the decal boundary with the reconstructed position, then open the Unity capture to inspect the checker footprint.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Decal" title="Is the receiver inside the projector volume?" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Decal)

## Purpose

To make the projected region and the pattern position the same as in standard URP, so that patterns can be applied to floors and walls with Logarithmic Rendering too.

## When to use

- When you project dirt, signs, scorch marks and the like onto floors and walls.
- When you apply a Decal to a surface at a far place (away from the origin).
- When you use your own Shader Graph for Decals with Logarithmic Rendering.

## Steps

1. Add the Decal Renderer Feature to the URP Renderer. The precondition is the same as in standard URP.
2. Place a Decal Projector and assign the URP Decal Material (by default `Decal.mat`).
3. In the Omni Manager, choose "Logarithmic Rendering" and apply it. A logarithmic variant of the default URP Decal Graph (`Decal.shadergraph`) is made in `Assets/Radial`, and the Material is switched.
4. Check with a camera that has `RadialCamera`.

## Supported uses

The `Verification/Examples` scenes listed here belong to the development project. For a scene you can open in the distributed package, use the [Quick Start sample](../01_QuickStart/sample-scene.md).

The following uses are arranged so that each can be compared side by side in a verification Scene (`Assets/Developer/Verification/Core/Examples/`).

| Scene | What to look at |
| --- | --- |
| `Decal_ProjectedChecker` | The projected checkerboard pattern and the position of its edges |
| `Decal_CheckerFootprint` | The orange and blue projection regions against the yellow marker |
| `Decal_AmbientOcclusion` | The darkened parts of the projected region (Ambient Occlusion) |
| `Decal_MetallicAndSmoothness` | The difference in highlights inside and outside the projection region |
| `Decal_NormalBlend` | Shading that blends the surface normal and the Decal normal |
| `Decal_NormalReplace` | Shading in which the Decal normal replaces the surface normal |
| `Vfx_17_URPDecal` | The Decal output of VFX Graph ([VFX Graph](vfx-graph.md)) |

- In each Scene, compare the standard and logarithmic columns. The result numbers are not given on this page.
- Support for each Technique of the Decal Renderer Feature (DBuffer and Screen Space) has not been checked (unverified).

## How it works with Logarithmic Rendering

- In the Pass for the Decal Projector, the vertices are not mapped. The depth of the box's clip position is fixed to the far plane, and the position of the receiving surface is restored from the Scene depth and converted back to a physical position with the inverse mapping. When the viewpoint is away from the center of the mapping (the objective view of the Scene View and so on), the box is drawn as a full-screen quad.
- The Pass for Decals applied to a Mesh (the DBuffer Mesh and so on) maps the vertices, the same as other shaders.
- For the idea of the mapping, see [Definition of the radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md).

## Settings

The Decal settings of URP can be used as they are. There are no Omni-specific settings.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Material (Shader) of the Decal | The pattern to project and its properties | URP's `Decal.mat` | The default URP Decal Graph, or your own Decal Graph that meets the conditions |
| Active Targets of your own Graph | The pipeline the Graph targets | Universal only (Material = Decal) | Conversion stops with anything else |
| Affect Base Color / Affect Emission of your own Graph | What the pattern changes | As set in the Graph | Enable at least one of them |

Conversion stops unless your own Decal Graph meets these conditions.

- Active Targets in Graph Settings is Universal only, and Material is Decal.
- Either Affect Base Color or Affect Emission is enabled.
- There is only one Alpha block.

For details, see [Making your own shaders work with logarithmic rendering](../04_DeveloperGuide/custom-shaders.md) and [Shader Graph](shader-graph.md).

## Result of changing the settings

- Your own Decal Graph is not rebuilt just because you edited it. To rebuild it, delete the file with the same relative path under `Assets/Radial/User/` and then do the switch again.
- When you change the position or size of a Decal Projector, the projection region moves by the same rules as standard. One of the verification Scenes is set up to check that the pattern position does not change when you change View Scale.

## Relation to other features

- In the stages of conversion assurance, the default URP Decal Graph is at the "validated only" stage ([Shader conversion](shader-conversion.md)).
- A Decal reads the Scene depth, so when you use it together with effects that involve depth, also see [Depth Fade](depth-fade.md).
- How to compare the verification Scenes is described in the [Verification Hub](verification-hub.md).

## How to check when nothing is drawn

Check in this order.

1. Check that the switch to logarithmic rendering did not stop. If a Decal cannot be converted, Omni stops the switch without changing anything and shows the reason in the Omni Manager notifications and the Console.
2. Check that the URP Renderer contains the Decal Renderer Feature (a precondition of standard URP).
3. Check that the Rendering Path is Forward or Forward+. Deferred / Deferred+ is not supported ([Forward and Forward+](forward-and-forward-plus.md)).
4. Open a verification Scene (such as `Decal_ProjectedChecker`) and see whether the projection appears in the standard and logarithmic columns. If it does not appear there either, the cause may be your environment.
5. Read the errors and warnings in the Console.

In past verification, an event was recorded in which the floor or the Decal was temporarily not drawn right after opening Scenes one after another or switching the Renderer. It did not reproduce with the same steps, and the cause is not confirmed. When it happens, report it with the Scene name, the Renderer and the steps ([Reporting an issue](../Support/Troubleshooting/report-an-issue.md)).

## Notes

- A Decal restores the position from the Scene depth. It may not be applied to a surface that does not write depth (such as a semi-transparent one). This is the same property as standard URP.
- Decals on 2D (Sprite and so on) rendering are out of scope.
- During Play, a Decal Projector newly placed far away can take up to about 0.25 seconds to appear.

## Related

- [VFX Graph](vfx-graph.md)
- [Shader Graph](shader-graph.md)
- [Shader conversion](shader-conversion.md)
- [Reporting an issue](../Support/Troubleshooting/report-an-issue.md)
- [Limitations](limitations.md)
