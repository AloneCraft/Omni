---
id: guide.omni-manager-materials
status: draft
description: "The Omni Manager Materials tab: the shader in use, logarithmic version readiness, scene usage, and list filters."
translationOf: b2fad4c893a6bb45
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
2. Choose the scope under "Target" at the top, then use search to find Materials by name or Shader.
3. Click the "Problem" heading to put affected rows first. Hover over a problem to read the reason.

This tab has no buttons such as "Rescan", "Generate", "Validate", "Apply Radial" or "Revert". Generating, applying and restoring are gathered in the switch at the top of the Omni Manager ([Omni Manager overview](omni-manager.md)).

The list is updated automatically after you open or close a Scene, change the Hierarchy, change a Material or Shader Asset, use Undo and Redo, or end Play. While a Scene is switching, it keeps the previous list, and the notifications show "Applying Scene changes...". During compilation, during an Asset update and during a Play switch, it waits to update.

## Settings

### The toolbar at the top

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Search box | Filters by text | Empty | Any text |

The search text is kept after a Scene switch. If the selected row is missing from the updated list, its selection is cleared.

### Summary

| Row | Meaning |
| --- | --- |
| Renderers, Cameras, Radial Cameras | The number of target Renderers and Cameras, and the number of Cameras that have a RadialCamera |

### Columns of the list

The list has one row for each reference to a Material. Materials with the same name but different assets get separate rows. Runtime Materials held by a VFX Graph that are not Assets are not included in the list.

| Column | Meaning |
| --- | --- |
| Material | Click the name to select the asset in the Project window |
| Shader in use | The current Shader name. Bundled and custom Shaders have different icons. Hover to read the full name and generation source |
| Current Shader state | Standard, Logarithmic, or Conversion error / Diagnostic display. Materials that need no conversion, and broken references, are also distinguished |
| Logarithmic version status | Whether the logarithmic version is ready to use. See the table below |
| Usage | The number of Renderer slots that use it. Click the count to see the objects and slots in loaded Scenes |
| Problem | A short reason when a row needs attention, such as a failed conversion, a missing reference, or an outdated logarithmic Shader in use |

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

Other states you may see are: Update required, In use / Update required, Generating..., Generation failed, Conversion unsupported, and Missing reference. "In use" means that a logarithmic Shader is assigned to the Material.

Select a Material that uses your own Shader to see "Ask AI to Convert in Shaders Tab" in the list header. The button opens the corresponding row in the [Shaders tab](omni-manager-shaders.md).

## What happens when you change a setting

- Check the counts in the Shaders tab for items prepared automatically during the switch.
- If you change "Target" to "Project-wide", all the writable `.mat` files under `Assets/` enter the list. The following are not put in the list, and are shown separately as a count with a reason.
  - `Assets/Radial` (Omni's generated assets: Materials for BRG, Materials for management, and generated Materials). This is because counting them would make "Project-wide" always show "Mixed".
  - Materials whose Shader itself implements logarithmic rendering and has no Standard version. There is nothing to return to Standard and nothing to switch to logarithmic, so they are "Conversion not required / Excluded".
  - Materials in `Packages/`, Materials inside models, and read-only Materials.

## Relationship to other features

- When all the "Current Shader state" values are in place, the "Switch to" field at the top shows "Standard Rendering" or "Logarithmic Rendering". If there is at least one Material with the diagnostic display, it is "Logarithmic (warnings N)".
- The preparation state of Cameras, VFX and Renderers appears in the confirmation and the warnings of a switch. What the display at the top of this tab shows is only the Shader state of the Materials in the range you chose.
- How Materials are rewritten and restored is described in [Managing materials](materials.md).

## Notes

- The diagnostic display is drawn as yellow-and-black stripes with a red X. It is different from the magenta that Unity uses for a missing Shader.
- If Standard remains after a switch, it is not counted as complete. The stage (check, preparation, apply, post-check), the target and the reason appear at the top of the Omni Manager.
- Materials used in a comparison Scene (the comparison Scene of Verification) become "Conversion not required / Excluded" in a "Project-wide" switch.

## Related

![The Materials tab shows each Material and its current Shader on a single row, with a Problem column on the right.](../../Shared/Images/materials-tab.png)

This image shows an earlier version. The number and layout of the columns differ in the current version.

- [Omni Manager overview](omni-manager.md)
- [Managing materials](materials.md)
- [Shaders tab](omni-manager-shaders.md)
- [Managing shaders](shaders.md)
