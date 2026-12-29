---
id: advanced.migrate-existing-project
status: draft
description: Steps for adding Omni to an existing URP project and switching to logarithmic rendering. It explains what to check before you start, how Built-in RP Materials are handled, and the common pitfalls (custom shaders, Deferred, other components that write the Transform, and Terrain with 5 or more layers).
translationOf: 98fe72820c1900cd
---
# Migrate an existing project to Omni

What is feasible: **Core only (core)**. You can try the steps on this page with only the features of the Omni core package.

You add Omni to an existing URP project and switch to logarithmic rendering. Omni bundles logarithmic versions of the standard URP shaders. Your own shaders and others are converted in your environment. What cannot be converted is not replaced with something similar by guesswork; it appears as the diagnostic display.

## What you will build

Your existing Scene is displayed with logarithmic rendering. In the switch panel of the Omni Manager, the `Switch to` field shows `Logarithmic Rendering`, and any Materials that could not be converted can be found by the diagnostic display.

Record the source shader name, switch rendering mode, then inspect the same material row. Revisit the row after restoring Standard to check the reference.

![The Materials tab after switching](../../Shared/Images/materials-tab.png)

This image shows an earlier version. The number and layout of the columns differ in the current version.

## Prerequisites

- The project uses URP. A Built-in Render Pipeline project must first be moved to URP (see "Built-in RP Materials" below).
- The Unity and URP versions are within Omni's supported range. The minimum Unity is `6000.7.1f1`. The development and verification versions are Unity `6000.7.1f1` and URP `17.7.0`. The conversion rules rewrite the source of URP's shaders, so in a version newer than the verified one (URP `17.7.0`) the rewrite positions may not match and the conversion may stop. Check support in [Platform compatibility](../02_UserGuide/platforms.md).
- The Rendering Path of the URP Renderer is **Forward or Forward+**. Deferred and Deferred+ are outside the scope of Omni 0.1.
- The target platform is Windows (Direct3D 12) or the web (WebGPU). A build stops if its settings include Android, iOS, WebGL 2, OpenGL ES 3.0 or macOS OpenGL.
- You have version control or a backup.

## Steps

### 1. Take a backup before you start

1. Put the project under version control, or copy it.
2. Omni creates generated files in the following places. Put them under version control.
   - `Assets/Radial`: things generated from your URP, such as the logarithmic versions of Shaders
   - `ProjectSettings/Omni/RenderingMode.json`: a record of the chosen rendering mode

Before you update Omni as well, put `Assets/Radial` under version control or into a backup.

### 2. Check the Renderer and the environment

1. Open the URP asset used by the quality level of the build target, and set the Renderer's Rendering Path to Forward or Forward+. Even if the Renderer of an unused quality level is Deferred, the build stops.
2. In Build Settings, check the target platform.
3. Check that the Scene has no SubScene or Entities Graphics drawing. If it does, the switch to logarithmic stops and shows the reason.

### 3. Install Omni

1. In the Package Manager, choose `Omni-<version>.tgz` with `Add package from tarball...` ([Install](../01_QuickStart/install.md)). Core installs URP, the Input System and Visual Effect Graph as dependencies. Add the matching Omni Timeline extension if you use high-precision Timeline tracks.
2. Check the errors in the Console.

### 4. Switch to logarithmic rendering

1. Open the Scene you want to switch. Open the Omni Manager.
2. In `Switch to`, choose `Logarithmic Rendering` and press `Apply`.
3. Read the contents, such as `Materials to switch: N`. Shared Materials and project-wide rendering settings are also reflected in other Scenes that use the same ones.
4. Press `Apply Logarithmic Rendering` and wait for it to finish. The first time you apply, it takes time because the bundled logarithmic versions are imported and your own shaders are converted.
5. After applying, check the Console.

The detailed operation is in [Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md).

### 5. Find the Materials shown by the diagnostic display

1. In the Scene View and the Game View, look for objects shown in yellow-and-black stripes with a red X. These are the Materials that could not be converted (they are not magenta).
2. In the `Materials` and `Shaders` tabs of the Omni Manager, read the reasons.
3. How to fix them is in "Common pitfalls" below.

### 6. Decide how to place positions

Omni's high precision works on objects that have `Omni/Logical Transform`. If you place things far away, very large things or very small things, add a Logical Transform and place them in Logical coordinates ([Logical Transform](../02_UserGuide/logical-transform.md), [Build a large world](large-world.md)).

The Logical Transform hierarchy has a rule. If a Logical Transform has an ancestor that is a Logical Transform, that ancestor must be its direct parent.

## Built-in RP Materials

Move a Built-in RP project to URP first. Use Unity's standard conversion feature to URP.

Omni automatically moves to URP only Unity's built-in Materials that use the following Built-in Particle Shaders. Materials under `Assets/` are not covered even with the same Shaders, so move them to URP first with Unity's conversion feature. It leaves this to URP's Material Upgrader and does not rewrite the original Materials; it applies the upgrade to a copy of Omni's managed Material.

- `Particles/Standard Unlit`
- `Particles/Standard Surface`
- `Legacy Shaders/Particles/VertexLit Blended`

Other Built-in Shaders (Legacy Shaders and so on) remain unsupported and appear as the diagnostic display. For built-in Materials without an exact counterpart, the Material name, Shader, where it is used and the reason appear in the Omni Manager.

## Common pitfalls

| Symptom | Cause | How to fix it |
| --- | --- | --- |
| The build stops, citing the Renderer | There is a Deferred or Deferred+ Renderer, including ones of unused quality levels | Set the Renderers of the build target's quality levels to Forward or Forward+ |
| Some Materials appear as yellow-and-black stripes with a red X | A Shader that cannot be converted. It is not replaced with a similar Shader by guesswork | For your own Shader, see [Support custom shaders](../04_DeveloperGuide/custom-shaders.md). Default TextMesh Pro text switches automatically. Special text Shaders such as Overlay cannot be converted. Use the TMP_SDF-URP Lit / Unlit Shader Graphs, or register a replacement Shader in `OmniRadialShaderSubstitutes` |
| The switch stops. The reason is "embedded Material" | The Scene has an embedded Material ("(Instance)") and there is no original asset | Assign a Material asset under `Assets/` to the Renderer |
| The switch stops. There is a SubScene or Entities Graphics | Omni 0.1 does not target DOTS / Entities Graphics for logarithmic rendering | Separate the DOTS objects into another Scene, or treat them as out of scope |
| A warning about a component that writes the Transform appears | The Logical Transform is the only writer of the Unity Transform. Cinemachine Brain, vcams, CharacterController and non-kinematic Rigidbodies try to write the same Transform and conflict | Make the Rigidbody kinematic. Move the CharacterController to another GameObject. For coexisting with Cinemachine or physics, see [Work with other assets](../04_DeveloperGuide/third-party-assets.md) and [Work with physics](../04_DeveloperGuide/physics.md) |
| A Terrain with 5 or more layers is displayed as the Unity Terrain as it is | Omni's drawing surface for Terrain draws only the 4 layers of the base Pass. For a Terrain with 5 or more layers, it does not make the surface and displays the Unity Terrain as it is | Make it 4 layers or fewer |
| With Forward, point lights and spot lights do not hit batched objects | Forward cannot pass the list of point lights to batched drawing (BatchRendererGroup). The same is true in standard Unity | Set the Rendering Path to Forward+. If it stays Forward, Omni stops batched drawing and goes back to normal drawing |
| 2D (Sprite and so on) does not become logarithmic | 2D Shaders and Renderer2D are outside the scope of Omni 0.1 | For far-away 2D, draw it into a RenderTexture with another camera that has no RadialCamera, and composite it with the main camera |
| When you reopen the Scene, it returns to standard | RadialCamera is a change to the Scene and is lost unless saved | Turn on `Auto-add RadialCamera (opened Scenes / Play / Build)` in the Omni Manager. To keep it saved, add it by hand and save |
| You changed a Material but the look does not change | Batched rendering makes a copy for each original Material and draws it. Unsaved changes are not reflected in the copy | In the `Batched rendering (BRG)` tab of the Omni Manager, press `Check open Scenes and rebuild batched-rendering Materials when needed` |
| The conversion stops because of a version difference | The rules that rewrite the source of URP's shaders assume the verified version `17.7.0` | Match the verified version. In newer versions the conversion may stop |

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Logarithmic versions of the standard URP shaders | Bundled for each combination of Unity and URP versions | So that converted shaders for another version are never used. When no combination matches, the switch does not start |
| Show what cannot be converted as the diagnostic display | Yellow-and-black stripes with a red X | So that a wrong appearance is not shown. It does not automatically revert |
| Separate the generated files into `Assets/Radial` | Outside the purchased package | They are not overwritten even when the package is updated |
| Exclude Deferred | Forward / Forward+ only | Omni 0.1 supports only Forward and Forward+. If even one Deferred Renderer exists, URP adds a GBuffer Pass to every Shader even if it is not used |

## Results

- In the switch panel of the Omni Manager, the `Switch to` field shows `Logarithmic Rendering`. When there are Materials that cannot be converted, it is `Logarithmic (warnings N)`.
- The converted Scene is displayed with logarithmic rendering.
- To go back to standard, choose `Standard Rendering` and apply it with the same steps.

## Notes

- Switching changes shared Materials and project-wide rendering settings. It is reflected in other Scenes too. Put the project under version control before you switch.
- How objects without a Logical Transform look has not been confirmed on this page.
- Measured performance figures are not listed on this page. Measure performance before and after switching in your own Scene ([Performance](../02_UserGuide/performance.md)).
- The list of environments that have been checked is in the [compatibility table](../Support/Compatibility/index.md).

## Related

- [Tutorials and what is feasible today](index.md)
- [Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)
- [Switching Materials and Shaders](../02_UserGuide/materials.md)
- [Shader conversion](../02_UserGuide/shader-conversion.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
- [Limitations](../02_UserGuide/limitations.md)
- [Troubleshooting](../Support/Troubleshooting/index.md)
