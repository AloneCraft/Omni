---
id: guide.basic-operations
status: draft
description: Omni's everyday workflow (create a Scene, switch to Logarithmic Rendering, place objects, check, build), and what is preserved when you move between Standard and Logarithmic Rendering.
translationOf: 0973ad3a21a9ed7b
---
# Basic workflow

Everyday work with Omni is a loop of five steps. This page explains that workflow, and what is preserved when you move between Standard Rendering and Logarithmic Rendering.

![The everyday workflow. 1 Create a Scene, 2 Switch the rendering mode, 3 Place objects, 4 Check, 5 Build. A dotted line from 4 back to 3 shows that you check and place again.](../../Shared/Diagrams/workflow-overview.svg)

## Purpose

This page lets you work with Omni in order without getting lost. Detailed settings are on the pages linked from each step.

## When to use it

- When you create an Omni Scene for the first time.
- When you compare a Scene under Standard Rendering and Logarithmic Rendering.
- When you build a Scene that uses Logarithmic Rendering.

## Steps

1. **Create a Scene.** Create an ordinary URP Scene. Add a Logical Transform to the parent that holds your objects ([Logical Transform](logical-transform.md)). The camera stays an ordinary Unity Camera.
2. **Switch to Logarithmic Rendering.** Open the Omni Manager from the Omni Overlay in the Scene View. Choose the target scope. In "Switch to", choose "Logarithmic Rendering" and press "Apply". Review the changes, then press "Apply Logarithmic Rendering" ([Omni Manager overview](omni-manager.md)).
3. **Place objects.** Enter the place you want in the Logical Transform "Position". Even when you place an object far away, Omni keeps the Unity Transform in step.
4. **Check.** In the Scene View, compare how things look under Standard and Logarithmic Rendering with the Overlay ([Working in the Scene View](scene-view.md)). During Play, `RadialCameraToggle` switches between Standard and Logarithmic from the same viewpoint ([Managing cameras](camera.md)). To check that rendering is correct in your environment, use the [Quick Start Scene](../01_QuickStart/sample-scene.md).
5. **Build.** Build from Build Settings. For a build that needs Logarithmic Rendering, Omni regenerates the logarithmic Shaders before the build. For the supported build targets, see [Platform compatibility](platforms.md).

To go back to Standard Rendering, choose "Standard Rendering" in step 2 and press "Apply Standard Rendering".

## Settings

You choose the following three Omni Manager settings in this workflow. Their meaning and range are in [Omni Manager overview](omni-manager.md).

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Target | The range to switch | Open Scenes | Open Scenes, Project-wide (writable Assets) |
| Switch to | Choose a mode and press "Apply" to review the changes. Reasons that prevent applying appear below | Shows the current state until you choose a mode | Standard Rendering, Logarithmic Rendering |
| Auto-add RadialCamera (opened Scenes / Play / Build) | Whether to add RadialCamera to Cameras automatically while Logarithmic Rendering is on | On automatically when the switch finishes | On, off |

If the switch is incomplete, the current state reads "Mixed rendering". Choose "Standard Rendering" to restore standard rendering or "Logarithmic Rendering" to continue switching, then press "Apply" to review the changes.

## What happens when you change a setting

When you move between Standard and Logarithmic, Omni handles things as follows.

| What | What is preserved |
| --- | --- |
| Material files | Ordinary Materials under `Assets/` are not duplicated. Only the Shader is switched, keeping the same `.mat` and the references the Renderer holds. For Materials in Packages, built-in Materials and Materials inside an FBX, Omni makes a copy and replaces the references ([Managing Materials](materials.md)) |
| Material values | Textures with Scale and Offset, colors, numbers, Surface, Alpha Clip, Blend, Cull, ZWrite, Local Keywords, Passes, Instancing, GI, and the default or explicitly set Render Queue |
| When returning to Standard | Only the Shader field of the Material goes back to the original Shader. Values you changed while logarithmic rendering was active are kept |
| Camera | Logarithmic Rendering adds RadialCamera and enables it. Returning to Standard disables it. A RadialCamera you added yourself is not deleted |

See [Managing materials](materials.md) for details.

A switch is not considered successful until it is shown as complete. After the process, the Omni Manager checks the Cameras and Materials again and shows one of "Standard", "Radial" or "Mixed".

## Relationship to other features

- The Shaders created by the switch are made by [Shader conversion](shader-conversion.md).
- You can see the state of the switched Materials in the [Materials tab](omni-manager-materials.md).
- The details of Logarithmic Rendering are in [The radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md).

## Notes

- You cannot switch the rendering mode during Play. Switch in Edit Mode.
- A RadialCamera on a Camera is a change to the Scene. However, while Logarithmic Rendering is recorded, Omni adds it again automatically when you open a Scene, start Play, or build. If the Scene still has Standard Materials, it is not added automatically.
- An object with a Standard Material placed under a Logical Transform is not shown on the screen of a Camera whose RadialCamera is enabled. Switch to Logarithmic first.
- When you call `BuildPipeline.BuildPlayer` from your own script, call `Omni.Editor.Build.OmniRadialBuildPreparation.Prepare` before it. If you do not, the logarithmic variants may be incomplete and the build may stop.
- Rendering with DOTS and Entities Graphics is outside Logarithmic Rendering in Omni 0.1. If a loaded Scene has a SubScene, the switch stops and shows the reason.

## Related

- [Quick Start](../01_QuickStart/index.md)
- [Omni Manager overview](omni-manager.md)
- [Managing materials](materials.md)
- [Managing cameras](camera.md)
- [Verify rendering with the Verification Hub](verification-hub.md)
- [How to use this guide](index.md)
