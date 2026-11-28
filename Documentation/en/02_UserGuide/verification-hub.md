---
id: guide.verification-hub
status: draft
description: "How to use the Verification Hub (Hub.unity) to check rendering in your environment: switching Case, Preset and Execution Path, A/B comparison, where Captures are saved, and how to read the per-feature Scenes."
translationOf: b8da374c7f6d75af
---
# Verify rendering with the Verification Hub

The Verification Hub is a Scene that checks rendering, depth, scale, VFX, ECS/BRG and Camera state in a project with Omni installed, using the same operations every time. Use it to find where things diverge when the display is not what you expected.

## Purpose

It checks, with real images and numbers, whether Omni renders correctly in your environment (Unity, URP, Graphics API). The results are saved as images and JSON, so they also serve as evidence when you report a problem.

## When to use it

- After installing Omni, when you want to check that distant objects are drawn correctly.
- After changing the Unity or URP version, when you want to check that rendering has not changed.
- When the display is not what you expected and you want to narrow down the cause.

## Steps

1. Set the project's Render Pipeline Asset to URP.
2. Open `Assets/Omni/Core/Verification/Hub.unity`. The Scene in the package is read-only, so a confirmation dialog appears when you open it. You can open it as it is. If you want to change and save the Scene, duplicate it into Assets and then open it.
3. Enter Play Mode.
4. In the panel at the top left of the screen, choose the Case, the Preset, the Execution Path and the Renderer.
5. With A and B, compare at the same time the picture with all the needed features enabled and the picture with only the chosen diagnostic feature disabled.
6. With "Capture", save the current image and the result JSON.

The results are saved here.

| Where it ran | Save location |
| --- | --- |
| Editor | `Logs/OmniRenderingRegression` in the project |
| Player | `Application.persistentDataPath/OmniRenderingRegression` |

Do not judge from the image alone. Also check the result's `status` and `reason`, the Renderer you requested, the Renderer that was actually selected, and the number of objects drawn.

## Settings

The words on the screen appear in Japanese or English to match the Editor language. The panel title is "Omni Rendering Regression" (in Japanese, "Omni 描画回帰テスト").

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Case | What to check. The leading letters of a name are the area: DEP is depth, SHD is shadows, VFX is particles. There are also the series BUF, MOT, ALP, LIT, SCL, DEC, ECS, CAM and ED | Check on the screen | The Cases of each series |
| Preset | The Camera scale and the near and far ranges. P-STD is a standard human size | Check on the screen | The Presets of each Case |
| Execution Path | How objects are made and drawn: GameObject, ECS/Omni BRG, VFX, ECS/VFX hybrid, Entities Graphics | Check on the screen | The paths available in your environment |
| Renderer | The URP Renderer to check. The pass or fail verdict is decided by comparing Forward and Forward+ | Check on the screen | Forward, Forward+ |
| Diagnostic Mask | Narrows the rendering features that are enabled. Use it when you look for the cause of a difference | Check on the screen | Combinations of rendering features |
| A (reference), B (candidate) | A enables all the needed features. B disables only the chosen diagnostic feature | Check on the screen | A, B |
| Play, Pause, Rewind, Step | Operate the deterministic clock. Rewind goes back to the start and Step advances by exactly one fixed frame | Check on the screen | The four operations |
| Capture | Saves images of the screen, the depth, and the difference between Forward and Forward+, and scores the result as pass or fail | None | None |

The default values of the panel items have not been checked on the screen. Please look at the actual screen and correct this page.

The status display on the screen shows the Renderer you requested and the Renderer actually selected separately.

## What happens when you change a setting

- Smoke, Regression, Stress and Performance are not copies of the Scene. They are combinations of Case, Preset, Renderer, Execution Path and instance count. They use the same Scene and the same pass criteria.
- There are three verdicts. `Passed` means the measurements defined for that Case are within tolerance. `Unsupported` means the Renderer or Execution Path you chose cannot be checked in the current environment. `Failed` means that one of the Scene, the drawn objects, the Renderer selection or the measured values does not meet the conditions.
- An image where only the background matches is not evidence of a pass. First check `renderedSampleCount` and that the target objects are actually drawn.

## Relationship to other features

- The Hub uses its own URP Asset (`Settings/OmniVerification_URP.asset`). Only during Play, it switches the active URP Asset to this one, and when Play ends it switches back. It does not rewrite the project's Quality and Graphics settings.
- The ECS paths (the `ECS` series, ECS/Omni BRG, ECS/VFX hybrid) need `com.unity.entities`. The VFX paths need `com.unity.visualeffectgraph`. In an environment without them, these paths become `Unsupported`, with a reason.
- Switching to Logarithmic Rendering is done in the [Omni Manager overview](omni-manager.md). When you check the Hub in a Player, switch to Logarithmic first.

### When checking in a Player

Before building, do the following.

1. Switch to Logarithmic Rendering in the Omni Manager.
2. Check in the "Camera MotionVectors / SSAO" section of the Shaders tab that the Camera MotionVectors and SSAO Shaders are connected to the Omni versions. The switch in step 1 connects them automatically. If someone else has set a value other than the URP default, it is not overwritten. Check the warning at the top of the Omni Manager and press "Install Omni Shader" in that section. If they are not connected, a build of a Scene that contains RadialCamera stops with a reason.
3. In Project Settings, add one quality level in Quality, and set `Settings/OmniVerification_URP.asset` as its Render Pipeline Asset. URP looks only at the URP Asset of the quality levels included in the build when it strips Shader variants. Without this, the variants for the features of the dedicated Asset that the Hub switches to during play (such as Decal) are stripped, and in the Player the Decal shows as a magenta error.
4. Add `Hub.unity` to Build Settings and build.

In a Player, you operate from the panel at the top left of the screen.

## Per-feature Scenes (Examples)

Scenes for narrowing a Hub result down to a small setup are in `Assets/Omni/Core/Verification/Examples`. Each Scene can be opened on its own and checked in both the Scene View and Play. Start the overall check from the Hub, and use these when you narrow down the cause.

The first part of the name is what it checks.

| Name starts with | What it checks |
| --- | --- |
| `Precision_` | Shape breakdown far from the origin |
| `Depth_` | The order of overlapping surfaces |
| `Distance_` | How things look from near to far |
| `Scale_` | Shapes from millimeters to planet size |
| `LargeObject_` | Outlines near a large object |
| `Lighting_` | Distant light sources, shadows and reflections |
| `Decal_` | The projection range of a Decal |
| `Vfx_` | The kinds of VFX output |
| `Shader_` | The standard URP Shaders, one at a time. For support, see [Managing shaders](shaders.md) |
| `ShaderGraph_` | The Shader Graphs bundled with URP, one at a time |
| `GraphEffect_` | Samples of effects made with Shader Graph. [Shader Graph](shader-graph.md) |
| `Coordinates_` | Logical Transform parent and child |
| `Terrain_` | Terrain and vegetation |
| `Texture_` | Textures at a high View Scale |
| `Axes_` | Comparisons that change one condition at a time |
| `Rendering_` | Agreement with Standard for nearby objects |

The first comparison Scene is `Distance_FarSurfaceSeparation.unity`. When you double-click it in the Project window, the shared Scene `3Cameras.unity` also opens with it. In the Game View before Play, it shows standard Unity, Omni logarithmic and a CPU reference side by side from the same viewpoint. The upper row is two surfaces 472 m apart at 50 km. You check whether the green behind appears inside the blue surface. The lower row is a control for comparison, at a near distance of 12 m.

The result of the three-column capture is recorded in `image-comparison.txt`. For outlines, the distance is measured to the nearest outline on the other side, at the boundary between background and foreground. Color difference is measured with CIEDE2000, and 5 or more is the guide for a diagnosis.

## Notes

- The Hub is a tool for judging whether rendering passes or fails. Settings that adjust the appearance are made in the Omni Manager and in each Component.
- In the comparison Scene, the logarithmic column swaps the saved Materials to the logarithmic version only while the Scene is open. It is not a change to the Scene. While a comparison Scene is open, switching "Open Scenes" to Logarithmic in the Omni Manager stops with a reason. Close the comparison Scene before you switch.
- Environments other than Windows and Direct3D 12 have not been checked. For the range that has been checked, see [Platform compatibility](platforms.md).
- When you report a rendering problem, you can submit it together with the captured images from "Report Issue" in the Omni Manager.

## Related

- [Basic workflow](basic-operations.md)
- [Omni Manager overview](omni-manager.md)
- [Managing shaders](shaders.md)
- [Quick Start: Check your environment](../01_QuickStart/check-environment.md)
