---
id: support.troubleshooting-not-visible
status: draft
description: The causes and fixes for when the demo shows nothing, yellow-and-black stripes appear, a SpeedTree does not join batch rendering, or changing a Material has no effect.
translationOf: 04e95939abf4b864
---
# Nothing shows or nothing changes

This page covers symptoms where nothing appears, a diagnostic display appears, or nothing changes after you make a change.

## Find the material of an invisible object

Select the affected material first. A diagnostic state leads to conversion details. A Standard state calls for checking whether the scene switch was applied.

![Find the material of an invisible object](../../../Shared/Images/materials-tab.png)

## I opened the demo, but nothing appears

- **Symptom**: When you open the demo Scene, nothing appears in the Game View or during Play.
- **Cause**: The demo is distributed in the standard rendering state. The Scene is saved with RadialCamera still enabled. While the Material is still standard, objects under a Logical Transform are not displayed in the Radial view. Objects with unsupported Materials are hidden for safety.
- **How to check**: When you open the Scene, a guide appears in the Scene View.
- **Fix**: Open the Omni Manager from the Omni Overlay in the Scene View. Press "Switch to Logarithmic Rendering", then press "Apply Logarithmic Rendering" in the confirmation window. The Materials switch to logarithmic versions. To go back, use "Restore Standard Rendering" in the same way.
- **In standard Unity**: This is specific to Omni and does not occur in standard Unity.

## Materials that cannot be converted show yellow-and-black stripes with a red X

- **Symptom**: The Manager shows "Conversion error: diagnostic display is active", and some Materials are drawn as yellow-and-black stripes with a red X. They are not magenta.
- **Cause**: A Shader that is not in the conversion compatibility table is not replaced with a guessed similar Shader, so that a wrong look is not shown. Special TextMesh Pro Shaders (such as Overlay and Bitmap) and fixed-function Shaders that build colors with `SetTexture` and similar calls cannot be converted.
- **How to check**: The Manager shows which Material cannot be converted and why. The Material concerned has been replaced with a dedicated diagnostic Material. It is not restored automatically.
- **Fix**: You can go back with "Standard Rendering". To fix it, see [Shader conversion](../../02_UserGuide/shader-conversion.md) and [Custom shader support](../../04_DeveloperGuide/custom-shaders.md). Default TextMesh Pro 3D text switches automatically. For special TextMesh Pro Shaders, use the Shader Graph for TMP_SDF-URP Lit or Unlit, or register a replacement Shader.
- **In standard Unity**: Magenta is the display Unity uses when it cannot find a Shader, and it is a different thing. The stripes are Omni's diagnostic display.

## SpeedTree does not join batch rendering (Scene BRG)

- **Symptom**: The SpeedTree looks normal, but it is drawn with normal rendering instead of batch rendering.
- **Cause**: In URP, the place where SpeedTree Shaders store Material values is outside the rules of the SRP Batcher. BatchRendererGroup therefore rejects the drawing.
- **How to check**: Omni identifies SpeedTree by an exact match of the Shader name. It excludes SpeedTree from Scene BRG and draws it with normal Radial rendering.
- **Fix**: You do not need to do anything. Only watch the load when you place a large number of them.
- **In standard Unity**: Not supporting the SRP Batcher is the same in standard Unity.

## I changed the Material, but the look does not change

- **Symptom**: You change the values of a Material, but the screen does not change. Replacing `sharedMaterial` from a script is not reflected.
- **Cause**: Scene BRG creates a copy of each original Material (a BRG Material) and draws with the copy. Changes that are not saved do not reach the copy. It also does not detect when a script replaces the Material of a Renderer.
- **How to check**: If you only rewrite the properties of a Material, the change is reflected. Separate whether the cause is an unsaved change or a replaced Renderer.
- **Fix**: In the "Batched rendering (BRG)" tab of the Omni Manager, press "Check open Scenes and rebuild batched-rendering Materials when needed". When you replace the Material from a script, call `RadialSceneBatchRendererService.RequestRebuild()`.
- **In standard Unity**: Standard Renderers do not have this problem. It is a behavior specific to Omni, caused by the Scene BRG mechanism.

## Related

- [Troubleshooting](index.md)
- [Rendering and lighting symptoms](rendering-and-lighting.md)
- [Scene BRG](../../02_UserGuide/scene-brg.md)
- [Materials](../../02_UserGuide/materials.md)
- [Report an issue](report-an-issue.md)
