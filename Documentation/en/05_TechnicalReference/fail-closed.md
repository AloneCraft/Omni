---
id: technical.fail-closed
status: draft
description: Omni's policy of stopping, rather than producing a plausible-looking image, on any path that cannot be confirmed to draw correctly, and the list of stopping conditions (Player Build, switching to logarithmic, drawing, picking).
translationOf: f0fc3355a794f5f1
---
# The fail-closed policy

On any path that **cannot be confirmed to draw correctly, Omni stops instead of producing a plausible-looking image**. This is called fail closed. When it stops, it gives the reason and leaves the original state in place. This page lists the stopping conditions by stage.

## When may picking change the selection?

Start with an object selected. Compare confirmed background with insufficient picking evidence. Neither produces a new hit, but only a confirmed empty click can clear the current selection under the normal selection operation.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=pick" title="When may picking change the selection?" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=pick)

## Key points

- Even when the picture looks right, depth, lighting, culling or picking may be breaking the space contract. Omni does not present such a state as a success.
- There are four stages where it stops: Player Build, switching to Logarithmic Rendering, drawing, and picking and input.
- Conversely, for decisions that only reduce how much is drawn (culling and the like), when correctness cannot be confirmed Omni leans toward **drawing everything** (fail open). This is so that something that should be visible is never removed.

## Symbols

| Term | Meaning |
| --- | --- |
| Fail closed | When something cannot be confirmed, leaning toward stopping, not drawing, or not reporting success |
| Fail open | When something cannot be confirmed, leaning toward letting everything through. In Omni it is used only for processing that reduces how much is drawn (culling) and for the hardware near |
| A build that uses logarithmic | A build for which the Omni Manager has Logarithmic recorded, or in which any Scene to be built has an enabled RadialCamera, a RadialCameraToggle, a reference such as a Prefab that contains a RadialCamera, or a reference to a generated file under `Assets/Radial` |

## Definition

### What stops a Player Build

The following checks are made for logarithmic builds. Standard Windows x64 builds with Scene BRG enabled also check BRG compatibility and shader variants. When it cannot be determined whether logarithmic is used (for example, Scenes are not saved as text), the build is treated as using logarithmic and checked.

#### Build target and Graphics API

Radial shaders need Shader Model 4.5 (equivalent to OpenGL ES 3.1). A Player has no mechanism for returning Materials to the original URP shaders, and stopping Radial at run time would not fix the display, so the build is stopped.

| Condition | How to fix |
| --- | --- |
| Android, iOS, tvOS, visionOS | Build for Windows, macOS, Linux, or Web with WebGPU |
| On Web, Auto Graphics API is enabled, or there is an API other than WebGPU | In Player Settings > Web > Other Settings, turn off Auto Graphics API and leave only WebGPU |
| The Graphics API list contains OpenGL ES 3.0 | Remove it from the list |
| macOS uses OpenGL Core | Use Metal |

The support status is in [Requirements](../00_Overview/requirements.md).

#### URP settings

| Condition | How to fix |
| --- | --- |
| The current Render Pipeline is not URP | Use a URP asset in the Graphics settings |
| Any URP asset referenced by a quality level of the build target has a Deferred or Deferred+ Renderer (it stops even if unused) | Change that Renderer to Forward+ or Forward, or remove that quality level from the build target |
| The Renderer list of a URP asset contains a Renderer from `Assets/Developer` or `Assets/Omni/Experimental` | Remove it from the list |
| The Renderer of a RadialCamera's camera cannot be resolved, is a 2D Renderer, or is not a Universal Renderer | Use a Forward or Forward+ Universal Renderer. Draw 2D with a separate camera that has no RadialCamera |
| SSAO is enabled and is disconnected from Omni's SSAO | Apply Logarithmic Rendering in Omni Manager. If a setting needs attention, follow the notice at the top |
| The Screen Space Shadows Renderer Feature is enabled and is not connected to Omni's version | Connect it in the same way |
| The shared Camera MotionVectors shader is not Omni's | Apply Logarithmic Rendering in Omni Manager. If a setting needs attention, follow the notice at the top |
| A Render Objects override Material or shader is incompatible with Scene BRG | Fix the override according to the reason in the error |
| Strip Unused Variants in URP Global Settings is disabled | Enable it |
| BatchRendererGroup Variants cannot be set to Keep All (Omni sets it to Keep All during a build with Scene BRG and restores it afterward) | Set BatchRendererGroup Variants in Project Settings > Graphics to Keep All |
| The variants of one shader's Pass or stage exceed 65,536, or the total for the whole build exceeds 500,000 | Make the settings that affect variants the same across quality levels ([Performance characteristics and benchmarks](performance.md)) |

Camera MotionVectors and SSAO are connected automatically by the switch to logarithmic. If a non-standard URP value was set, Omni does not overwrite it, so connect them by hand.

#### Shaders and Scenes

| Condition | How to fix |
| --- | --- |
| The diagnostic display from a conversion error has not been undone | In Omni Manager, choose "Standard Rendering" to undo it |
| In the preparation before the build, a family has the conversion guarantee verdict "unconvertible" | Look at the anchor that failed under `[OmniShaderGen]` in the Console, and set the package to a version within the rule set range ([Shader analysis, conversion and injection](shader-conversion.md)) |
| A Scene to be built, or an asset in Resources, refers to a logarithmic shader or an Omni copy of a Material that no longer exists | Build again from Build Settings. Omni recreates it with the same GUID. If you call `BuildPipeline.BuildPlayer` directly, call `OmniRadialBuildPreparation.Prepare()` before it. If the build still stops, the original Material no longer exists, so assign another Material |
| The logarithmic copy of a VFX used by a Scene to be built, or in Resources, is missing, out of date, or failed the check | See the reason in the Console, fix the original VFX, and build again from Build Settings. If you call `BuildPipeline.BuildPlayer` directly, call `OmniRadialBuildPreparation.Prepare()` before it ([VFX Graph](../02_UserGuide/vfx-graph.md)) |
| A Scene that contains an enabled RadialCamera and a Scene that contains a DOTS SubScene go into the same Player | Split them into separate Players. 0.1 does not apply logarithmic rendering to DOTS / Entities Graphics drawing |
| At a Root that has `OmniLightProbeSpaceRequirement`, the Light Probe space contract is not met | Check the Omni Light Probe Space of the Root again ([Light Probes, APV and Lightmaps](../02_UserGuide/light-probes.md)) |
| At a Root that has `OmniAdaptiveProbeVolumeSpaceRequirement`, the APV space contract is not met | Check the APV space components of the Root |
| In a build judged not to use logarithmic, a processed Scene had an enabled RadialCamera | Check the RadialCamera in the Scene. A Scene outside the judgment is judged again and stops |

### What stops the switch to Logarithmic Rendering

| Kind | Example | Result |
| --- | --- | --- |
| DOTS / Entities Graphics | A loaded Scene has a SubScene, or an Entities Graphics drawing Entity | Stops before touching any Scene, Material or Camera |
| Comparison Scene | A comparison Scene is open | Stops before touching anything. Close it and then apply |
| VFX preparation fails | The logarithmic copy of a VFX cannot be prepared | Stops before changing the Scene |
| Material preparation does not pass | Generation or compilation fails and the preparation plan cannot be made | Stops before changing Cameras and Materials |
| A Decal Projector Material cannot be converted | A Decal before conversion shows a displaced picture under Omni depth | Stops before changing the Scene |
| Another Material cannot be converted | There is no logarithmic shader, or generation or compilation failed | Only that slot gets the diagnostic display, and the switch completes as "conversion errors, diagnostic display shown" |

The diagnostic display is a pattern of yellow-and-black diagonal stripes with a red ×. The reference to the original Material stays, and you can restore it with "Standard Rendering". A Lit path that cannot receive physical lighting data is treated as a conversion failure.

### What is not drawn when drawing

| Target | Condition for not drawing | Display |
| --- | --- | --- |
| A Renderer under a Logical Transform | On a mapping camera, the Material is not Radial-compatible | Not drawn. Generate and apply in Omni Manager |
| A 2D Renderer under a Logical Transform | A camera with an enabled RadialCamera | Not drawn, only on that camera |
| A VFX far from the origin | A non-Radial camera, a shadow, or a Decal output | Not drawn |
| Camera MotionVectors | The first frame, or there is no previous-frame information | Velocity is set to 0 |
| Scene BRG | A camera is drawn with a Forward Renderer | Scene BRG is not used, and regular Renderers draw |
| Scene BRG | Preparing the BRG Material failed | Does not take over the Renderers until it succeeds |
| Scene BRG | The bounds of a resident object are not finite | Drawing stops (treated as an internal fault) |
| A Point or Spot Light far from the origin | The camera is outside the light's range and the light only reaches faraway objects | Does not light. A check reports it |

### Picking and input

Picking in the Scene View splits its result into `Hit`, `Miss` and `Unavailable` ([Picking and selection](picking.md)).

- Only an actual `Miss` with no modifier key asks to clear the selection.
- On `Unavailable`, on input over UI, and on a `Miss` with a modifier key, the selection is not cleared.
- When the hover display could not be made, it is `Unavailable` and no outline is shown.
- A middle-button drag does not start on `Unavailable`.

### What leans toward drawing everything (fail open)

- For a mapping camera's drawing, shadows, picking and selection outline, Scene BRG does not remove objects with culling planes, because a mapped position cannot be tested with a plane. Only a camera that does not map removes with Unity's planes.
- The hardware near leans toward the side that does not clip anything behind the logical near ([View Scale, near and far](view-scale-and-clipping.md)).
- When the comparison of two logical shells (distance ranges) is undecided because the computation failed, they are treated as visible.
- When culling with physical bounds could hide visible geometry, a mapping camera uses a conservative box that contains the mapped positions. See [Renderer bounds](rendering-pipeline.md) for the conditions that allow physical bounds in Forward.

## Implementation formulas

Not applicable. This page is a policy and a list of conditions, and has no formulas.

## Limits

- On Direct3D 11 on Windows, which is not supported, and on environments whose support has not been verified (Metal on macOS, Vulkan on Linux and the like), the build is not stopped. It has not been verified that drawing is correct there ([Requirements](../00_Overview/requirements.md)).
- Fail closed stops only on conditions that can be checked. Passing every check does not prove that the picture is correct in every Scene.
- The reasons it stopped appear in the build error, the Console, and the top of Omni Manager. The reasons an object cannot be selected in the Scene View are currently not shown on screen.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Checks of build target and Graphics API | `Assets/Omni/Core/Editor/Build/OmniBuildTargetCapabilityValidator.cs` | `TryValidate` |
| Checks for URP being required, Deferred, development Renderers, 2D Renderers, SSAO, Screen Space Shadows, Camera MotionVectors and Render Objects | `Assets/Omni/Core/Editor/Build/OmniForwardRenderingPathValidator.cs` | `OnProcessScene`, `TryValidateBuildTargetRenderers`, `DescribeDevelopmentRenderers`, `ValidateCamera` |
| Strip Unused Variants, diagnostic display, BatchRendererGroup Variants, the variant limits | `Assets/Omni/Core/Editor/Build/OmniShaderBuildPolicy.cs` | `TryValidateStripSetting`, `TryValidateNoDiagnosticState`, `TryValidateBrgStrippingSetting`, `PerStageLimit` (65536), `TotalLimit` (500000) |
| Judging a build that uses logarithmic | `Assets/Omni/Core/Converter/OmniBuildRadialScope.cs` | `IsStandardPlayerBuild` |
| Preparation before the build and stopping on "unconvertible" | `Assets/Omni/Core/Editor/Build/OmniRadialBuildPreparation.cs` | `Prepare` |
| DOTS check | `Assets/Omni/Core/Editor/Build/OmniDotsRadialGuard.cs` | `TryValidateLoadedScenesForRadial` |
| VFX copy check | `Assets/Omni/Core/Converter/RadialVfxBuildValidator.cs`, `OmniVfxCopyInspector.cs` | — |
| Checks before the switch, completing with the diagnostic display | `Assets/Omni/Core/Editor/Manager/RadialRenderingSwitch.cs` | `TrySwitchToRadial`, `SwitchOutcome.CompletedWithConversionErrors`, `DescribeUnconvertibleDecalMaterials` |
| Scene BRG culling and faults | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs` | `ShouldFailOpenCullingView`, `EnterFatalFault` |
| How logical shells are compared | `Assets/Omni/Core/Runtime/Render/RadialShellPolicy.cs` | `RadialShellRelation` |
| Contracts for Light Probes and APV, Screen Space Shadows, Motion Vectors and distant lights | `DevelopmentDocs/OmniUniversalInvariants.md` | "Drawing and lighting", "BRG and cache" |
| Symptoms users see and what to do | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | Items 1, 2, 6, 7 and 14 to 16 |

## Related

- [Building a player](../02_UserGuide/build.md): the build steps (User Guide)
- [Build and platform symptoms](../Support/Troubleshooting/build-and-platform.md): how to fix a build that stopped
- [Nothing shows or nothing changes](../Support/Troubleshooting/not-visible.md): how to investigate objects that are not drawn
- [Numerical and geometric limits](limits.md): limits for cases that do not stop but break down
