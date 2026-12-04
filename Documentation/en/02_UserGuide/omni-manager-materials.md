---
id: guide.omni-manager-materials
status: draft
description: "The Materials tab of the Omni Manager: how to read the list and state of Materials, how to filter the display, the Details section, and the fact that applying and restoring are gathered in the switch at the top."
translationOf: 6b1e088b8d95eda5
---
# Materials tab

The "Materials" tab is for viewing the list of Materials that can be switched, and their current state. It is a view-only tab and has no switching controls.

## Purpose

You check in a list which Materials are Standard, which are logarithmic, and which could not be converted and are shown with the diagnostic display. You can also see which objects in which Scenes use that Material.

## When to use it

- When the switch shows "Mixed" or "Logarithmic (warnings N)", to find the Material that causes it.
- Before a switch, to check the number of Materials that will be targeted.
- To find out which objects in which Scenes use a given Material.

## Steps

1. In the row of tabs of the Omni Manager, choose "Materials".
2. With "Show" at the top, narrow down the list.
3. Type in the search box at the top right to narrow down by Material name and so on.
4. When you select a row in the list, the contents of that Material appear in "Details" below.

This tab has no buttons such as "Rescan", "Generate", "Validate", "Apply Radial" or "Revert". Generating, applying and restoring are gathered in the switch at the top of the Omni Manager ([Omni Manager overview](omni-manager.md)).

The list is updated automatically after you open or close a Scene, change the Hierarchy, change a Material or Shader Asset, use Undo and Redo, or end Play. While a Scene is switching, it keeps the previous list, and the notifications show "Applying Scene changes...". During compilation, during an Asset update and during a Play switch, it waits to update.

## Settings

### The toolbar at the top

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Show | Filters the rows shown in the list | All | All, Needs preparation, Problems |
| Search box | Filters by text | Empty | Any text |

The filter and the search text are kept after a Scene switch. Only the selection of a row that is not in the list after the switch is cleared.

### Summary

| Row | Meaning |
| --- | --- |
| Switch target | The contents of "Target" at the top. "Loaded Scenes: N (…)", or the number of targets and exclusions for the whole project |
| Materials in the list N, Standard N, Radial N | The numbers in the list |
| Renderers, Cameras, Radial Cameras | The number of target Renderers and Cameras, and the number of Cameras that have a RadialCamera |

### Columns of the list

The list has one row for each reference to a Material. Materials with the same name but different assets get separate rows. Runtime Materials held by a VFX Graph that are not Assets are not included in the list.

| Column | Meaning |
| --- | --- |
| Material | The name of the Material |
| Shader in use | The current Shader |
| Current Shader state | Standard, Radial, or Conversion error / Diagnostic display. Materials that need no conversion, and broken references, are also distinguished |
| Usage | The number of Renderer slots that use it |

### The Details section

| Setting | Meaning |
| --- | --- |
| Asset path | The location of the Material file |
| Source Shader | The Shader on the Standard side |
| Logarithmic Shader | The corresponding Shader on the logarithmic side |
| Logarithmic version status | Whether the logarithmic version can be used. See the table below |
| Generation source | The original, when that Material is a generated asset |
| Scene / Object / Slot | The places in loaded Scenes where it is used. When there are none, "No usage in loaded Scenes." |

The value of "Logarithmic version status" is decided by the combination with the kind of Shader.

| Kind | Value |
| --- | --- |
| Custom / Standard | Not generated, Generated / Not in use |
| Custom / Logarithmic | In use |
| URP / Standard | URP converted / Not in use |
| URP / Logarithmic | In use (URP converted) |
| BuiltinRP / Standard | Can be switched only when there is an exactly matching counterpart |
| Diagnostic / Logarithmic | Conversion error / Diagnostic display |
| Conversion not required / Excluded | Full-screen Shaders that do not depend on the position of objects (Fullscreen, Blit) and Skybox |

Other states you may see are: Needs update, In use / Needs update, Generating..., Generation failed, Conversion not supported, Broken reference, and Hand-edited / Needs confirmation. "In use" means that a logarithmic Shader is assigned to the Material.

For a Material that uses your own Shader, an "Ask AI to Convert in Shaders Tab" button appears in the details. When you press it, you move to the row of that Shader in the [Shaders tab](omni-manager-shaders.md).

## What happens when you change a setting

- If you set "Show" to "Needs preparation", only the Materials that do not have a logarithmic version yet appear. If you set it to "Problems", only the ones that cannot be converted or have broken references appear.
- If you change "Target" to "Project-wide", all the writable `.mat` files under `Assets/` enter the list. The following are not put in the list, and are shown separately as a count with a reason.
  - `Assets/Radial` (Omni's generated assets: Materials for BRG, Materials for management, and generated Materials). This is because counting them would make "Project-wide" always show "Mixed".
  - Materials whose Shader itself implements logarithmic rendering and has no Standard version. There is nothing to return to Standard and nothing to switch to logarithmic, so they are "Conversion not required / Excluded".
  - Materials in `Packages/`, Materials inside models, and read-only Materials.

## Relationship to other features

- When all the "Current Shader state" values are in place, the row for the target scope at the top becomes "Standard" or "Logarithmic". If there is at least one Material with the diagnostic display, it is "Logarithmic (warnings N)".
- The preparation state of Cameras, VFX and Renderers appears in the confirmation and the warnings of a switch. What the display at the top of this tab shows is only the Shader state of the Materials in the range you chose.
- How Materials are rewritten and restored is described in [Managing materials](materials.md).

## Notes

- The diagnostic display is drawn as yellow-and-black stripes with a red X. It is different from the magenta that Unity uses for a missing Shader.
- If Standard remains after a switch, it is not counted as complete. The stage (check, preparation, apply, post-check), the target and the reason appear at the top of the Omni Manager.
- Materials used in a comparison Scene (the comparison Scene of Verification) become "Conversion not required / Excluded" in a "Project-wide" switch.

## Related

![The Materials tab. It shows the counts of switch targets, the material list (Material, shader in use, current shader state, use count), and the details area below.](../../Shared/Images/materials-tab.png)

- [Omni Manager overview](omni-manager.md)
- [Managing materials](materials.md)
- [Shaders tab](omni-manager-shaders.md)
- [Managing shaders](shaders.md)
