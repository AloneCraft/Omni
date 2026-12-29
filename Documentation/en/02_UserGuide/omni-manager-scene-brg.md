---
id: guide.omni-manager-scene-brg
status: draft
description: "The Batched rendering (BRG) tab of the Omni Manager: how to read the setup state, the operations to recheck and to generate all BRG Materials, how to read a failure, and how to take a Renderer out of Scene BRG."
translationOf: 8c630ae2a7e00abe
---
# Batched rendering (BRG) tab

The "Batched rendering (BRG)" tab is for viewing the setup state of Scene BRG (the path that draws the MeshRenderers of a Scene in batches with Unity's BatchRendererGroup), and for redoing the setup if needed.

## Purpose

Scene BRG draws by creating a BRG Material for each original Material of a Renderer. This tab lets you check whether this setup is complete, and read the cause when it fails.

## When to use it

- When a notification says that the Scene BRG setup failed.
- When you changed a Material or Shader with a script before saving it, and want to reflect that value in the BRG Material.
- Before a build, when you want to create in advance the BRG Materials for all the Scenes in Build Settings.

## Steps

Normally, the setup is done without you doing anything. BRG Materials are created automatically for the loaded Scenes (including inactive objects) at the next Editor update after you open or close a Scene, change an Asset, use Undo, start Play, or switch between Standard and Logarithmic, even when the Omni Manager is not open.

To check the state in the tab, do the following.

1. In the row of tabs of the Omni Manager, choose "Batched rendering (BRG)".
2. Read "Status:" at the very top.
3. To redo the setup, press a button in the "Actions" section.

### How to read the status

| Status | Meaning |
| --- | --- |
| Ready | The BRG Materials that the loaded Scenes need, and their list (manifest), are in place. "No further action is needed." appears |
| Preparing… | A setup has been scheduled, or is running |
| Failed (Scene BRG updates stopped) | The setup failed. The reason appears |
| Not required (Legacy backend) | Drawing does not use BRG Materials |
| Not checked yet | Not checked yet |

"Ready" means that the BRG Materials are in place. It does not show that the GPU accepted all the drawing. If Unity refuses to draw with BRG for a reason such as "does not support the SRP Batcher", an error appears in the Console.

### backend

"Backend:" shows how drawing is done now.

| Display | Meaning |
| --- | --- |
| BatchRendererGroup (product) | Draws with Scene BRG. BRG Materials are needed |
| Legacy (for verification) | Draws with the original Renderers. BRG Materials are not needed for drawing |

While there is a Camera that draws with a URP Forward (not Forward+) Renderer, Scene BRG is not used and drawing is done with Legacy. This is because in Forward, point lights and spot lights do not light BRG objects. Standard URP has the same limit. This is not a failure. A notification in the Omni Manager says so. When you use Scene BRG, use a Forward+ Renderer ([Forward and Forward+](forward-and-forward-plus.md)).

### The latest check

| Row | Meaning |
| --- | --- |
| Last check: #N time · trigger · range | The serial number of the check, the time, what started the check (automatic, Manager, Build Settings full generation, Play start, automation command), and the range |
| Target Materials, updated BRG Materials | Numbers |
| Backend at check | How drawing was done when the check ran |
| Target Scenes | The Scenes that were checked |

### The content of a failure

When a failure happens, the following appears.

| Row | Meaning |
| --- | --- |
| Stage | The stage that failed. Collecting Materials, reading the manifest, resolving the original Material, preparing the logarithmic Material, resolving the BRG source Shader, converting the BRG Shader, importing the BRG Shader, writing the BRG Material, finalizing the manifest, Render Objects compatibility |
| Original Material, original Shader, BRG source Shader | The target that failed. With "Ping" you can show where it is in the project |
| Reason | The reason for the failure |
| Affected Renderers (N) | The Renderers that use that Material. "No renderer in the loaded Scenes uses this material." may also appear |

Until the setup succeeds, Scene BRG does not take over or update Renderers (Fail Closed). This is a separate result from whether the Material switch succeeded.

## Settings

### The buttons in the Actions section

| Button | Meaning | Default | Range |
| --- | --- | --- | --- |
| Check open Scenes and rebuild batched-rendering Materials when needed | Checks the BRG Materials of the loaded Scenes, recreates missing and outdated ones, and copies all BRG Materials again from the original Materials. Also use it when you want to reflect Material values that a script changed before saving | None | None |
| Generate for Build Settings Scenes… | Creates all the BRG Materials of the enabled Scenes in Build Settings and of the loaded Scenes, and rebuilds the manifest from that set. It opens the build Scenes as a preview, so it takes time. A confirmation appears when you press it | None | None |

Both run at the next safe Editor update. You cannot press them during Play or during compilation. While one is waiting to run, "A request is waiting for the next safe editor update." appears.

## What happens when you change a setting

- After a recheck / regenerate, if the status becomes "Ready", Scene BRG can be used. If it stays failed, read the content of the failure and fix the original Material and Shader.
- A failure for a Shader that cannot have a logarithmic version (for example, a stencil-only Shader with no program) is not repeated by the automatic setup until the Editor reloads scripts (compilation and so on). The same error is not repeated in the Console either. When you fix that Shader, or register a substitute Shader (`OmniRadialShaderSubstitutes`), the next automatic setup tries again. To try right away, press "Check open Scenes and rebuild batched-rendering Materials when needed".

## Relationship to other features

- BRG Materials are created in `Assets/Radial/BRG` for each GUID of the original Material, and are shared by all Scenes that use the same Material. They are needed while drawing with BRG, in both Standard and Logarithmic Rendering.
- The logarithmic Shaders are created by [Shader conversion](shader-conversion.md). The Shader of a BRG Material is made from the logarithmic version of the original Material's Shader, so the logarithmic Shader is prepared even in Standard Rendering.
- Standard Windows x64 Players use Unity MeshRenderer by default. Enable **Include Scene BRG in standard Windows x64 Player builds** in the Scene BRG tab of Omni Manager to check the URP assets for the target quality levels and use Scene BRG for eligible renderers. This setting does not affect logarithmic builds.

### Taking a Renderer out of Scene BRG

The following Renderers are not put into Scene BRG, and are drawn through the ordinary Radial MeshRenderer path. Only that Renderer is taken out. Scene BRG for the whole Scene does not stop. The full list of conditions, including Renderers in a `LODGroup`, is in [Scene BRG](scene-brg.md).

| Condition | Reason |
| --- | --- |
| You attached `RadialSceneBatchRendererExclusion` | You take it out yourself |
| It has a MaterialPropertyBlock set by something other than Omni (for example, a Renderer where an Animator writes `material.*`) | BRG cannot express it. The MaterialPropertyBlock is kept |
| It uses a Material that is not a persistent Asset (for example, a copy made by `Renderer.material`) | A BRG Material cannot be made |
| You attached `RadialIdentityWarp` | Scene BRG has no mechanism for switching an object to the identity mapping |
| It uses SpeedTree 7, SpeedTree 7 Billboard, SpeedTree 8, or their logarithmic versions | They do not support the SRP Batcher, and BatchRendererGroup refuses to draw them |
| The Shader Graph depends on the SpeedTree 8 or 9 wind HLSL | Wind history and Scene BRG transforms use the same DOTS constant buffer, so Omni uses the regular radial renderer |

To take one out, attach `RadialSceneBatchRendererExclusion` (Add Component) to the object's GameObject. It has no settings. When you toggle it enabled and disabled, Scene BRG is rebuilt.

## Notes

- When preparing Scene BRG for standard rendering in the Editor or a standard Windows x64 Player with Scene BRG enabled, Omni can generate a DOTS-compatible Shader in `Assets/Radial/BRG/StandardOverrides` for a Render Objects Override Material that uses an eligible fixed-function Shader with `ColorMask 0` in every Pass. Omni assigns a temporary Material to the rendering Pass and restores the original binding when you turn off Scene BRG. The source Material and Renderer Feature settings stay unchanged.
- Preparation stops before overwriting a manually edited output file. The existing compatibility requirements still apply to Override Shader and logarithmic rendering.

- When a URP Render Objects (Renderer Feature) draws objects again with a different Material or Shader, that Pass also draws the Scene BRG objects. It must support DOTS instancing, and in logarithmic rendering it must also have Omni's Radial projection. If a Render Objects does not meet this, Scene BRG stops, and the reason shows what to fix and how.
- When you replace the Material, Mesh or similar settings of a Renderer at run time, only that Renderer returns to normal rendering. When you rewrite the values of the original Material, they are applied and the Renderer stays in batched rendering. For details, see [Scene BRG](scene-brg.md#changing-renderers-and-materials-at-run-time).
- When you look for a cause from symptoms such as nothing showing on screen, or light and shadows not reaching objects, see [Support](../Support/index.md).

## Related

![The Batched rendering (BRG) tab. The state is ready, the backend is BatchRendererGroup (product), and there are two buttons to regenerate BRG Materials and the result of the last check.](../../Shared/Images/scene-brg-tab.png)

- [Omni Manager overview](omni-manager.md)
- [Scene BRG (batched rendering)](scene-brg.md)
- [Forward and Forward+](forward-and-forward-plus.md)
- [Shader conversion](shader-conversion.md)
