---
id: guide.omni-manager-shaders
status: draft
description: The Shaders tab of Omni Manager covers logarithmic Shader status, view-direction warnings, VFX without a logarithmic copy, and AI conversion requests.
translationOf: a4d684de6b189cb2
---
# Shaders tab

The "Shaders" tab shows the Shaders used by Scenes and Assets and the state of their logarithmic versions. You can generate the logarithmic version of the selected Shader and select the result in the Project window.

The detected Unity version, the project's URP version, and the Omni compatibility result appear below the diagnostics toolbar. The developer controls for choosing an Omni converter by hand are inside "Compatibility details".

## Purpose

Check which Shaders have a logarithmic version and which versions are missing, out of date, or could not be converted. The tab also shows VFX that need logarithmic support.

## When to use it

- After a switch, when you want to check the state of a particular Shader.
- When a Shader Graph view-direction warning appears and you want to check its contents.
- When your own Shader could not be converted and you want to send an AI a request to fix it.
- When a VFX does not show up in logarithmic rendering, to find the VFX that have no logarithmic copy.

## Steps

1. In the row of tabs of the Omni Manager, choose "Shaders".
2. Choose the list range: "Used in Scene" (only the Shaders used by loaded Scenes) or "All Assets".
3. Click a count to filter by format or status, or use the search box. Choose "Show all" to clear the filters.
4. Select a row and choose "Show details" or "AI conversion request" above the list. Click the "Problem" heading to put affected rows first.

The list shows Status, Source Shader, Format, Relative Path, Usage and Problem. The Problem column shows reasons such as a failed conversion, an invalid reference or a view-direction warning.

### Generate the selected Shader's logarithmic version

1. Use "All Assets" to find Shaders that aren't used in the open Scenes. Select the target row and choose "Generate logarithmic Shader" above the list. If the row is out of date, choose "Update logarithmic Shader".
2. When generation or update succeeds, Unity selects the logarithmic Shader asset in the Project window. For a row with a ready version, choose "Select logarithmic Shader in Project".
3. To load the Shader through Addressables, add the selected logarithmic asset to an Addressables group.

Single-Shader generation prepares the selected Shader and the files it needs for conversion. Use the rendering switch at the top to change Material assignments and the Scene rendering mode.

### Status

| Status | Meaning |
| --- | --- |
| Exists | The file of the logarithmic version exists. Whether it is in use is shown in the use-count column |
| Native | The Shader itself implements the logarithmic transform, so it does not need to be created (it is judged by whether it declares `_RadialGlobal_UseRadialTransform`) |
| Created on switch | The logarithmic version is missing. Use "Generate logarithmic Shader" or the rendering switch to create it |
| Logarithmic version needs updating | The generated version differs from the current converter output. Use "Update logarithmic Shader" or the rendering switch to update it |
| Invalid | It references a Shader with the same name as an Omni logarithmic Shader but a different GUID |
| Skip | Not a target of conversion |

Choose "Review rendering switch" to confirm changes for the scope selected at the top.

### Summary (Scene Summary)

The summary groups Shader counts by format, logarithmic version and items that need review. Click a count to show its rows.

### View Direction Warnings and "Marked as Handled"

In a Shader Graph, Omni replaces the view direction (such as the View Direction node) with the logical view direction instead of the physical one, inside the converted copy. If a use that cannot be replaced remains, it becomes a warning.

1. In the list, select the row of a Shader Graph that has a warning. It is marked "View-direction warning. Select the row for details."
2. In the details, check the use that stays with the raster view direction.
3. When you have fixed the Graph, press "Mark as Handled". This stops the warning for the Graph in its current contents. The record is saved in a project Asset and can be shared through version control.
4. When you edit the Graph, the warning comes back. With "Remove Handled Mark" you can remove them one at a time. With "Clear All Handled Marks" you can remove all of them (you can undo this).

"Mark as Handled" is your declaration. It does not mean that Omni has verified that it is correct.

### VFX without a logarithmic copy

This section shows the number of VFX in the project (including Packages) that have no logarithmic copy, and their paths. VFX that you do not use can stay without one.

- Omni makes copies automatically when you open or save a logarithmic Scene, when you switch to logarithmic, and before a Player build. Before a build, it makes the copies of the VFX used by every Scene in the build and in Resources.
- "Create N logarithmic copies" makes the copies of all the VFX in the list. Use it for VFX loaded only through Addressables, AssetBundle or code, and for VFX in Resources that you want to see in Play mode in the Editor.
- If there are copies whose original VFX no longer exists, their number and paths are also shown. "Move These Copies to the Trash…" moves them to the trash after a confirmation.
- For a VFX whose copy cannot be made, the reason appears in the Console. For Addressables and AssetBundle, see [VFX Graph](vfx-graph.md).

### Requesting AI conversion of your own Shader

On the row of your own Shader (a `.shader` or `.shadergraph` under `Assets/`, and in an embedded or local Package), an icon that shows the state of the AI request appears, separate from the status text.

| Icon | Meaning |
| --- | --- |
| Red | Cannot convert |
| Yellow | Requested from AI |
| Gray | The AI's verdict is "not supported" |
| Red with a number | Still cannot convert after the AI fixed it (the nth time) |
| Blue | Converted, not yet confirmed |
| Green | Confirmed |

Only what passes the machine check (up to generation and compilation) becomes blue. Even when it is "Exists", it is red if it did not pass the machine check.

Select a row and choose "AI conversion request" or "Show details" above the list to copy a prompt, import a reply, or run judgement again. When the state reads "Repair instructions received", select the row and choose "Show repair instructions". The popup displays numbered steps and has a "Copy instructions" button. Operation logs go to the Unity Console. For the procedure and the writing rules, see [Ask an AI to convert a shader](../04_DeveloperGuide/ai-shader-conversion.md) and [Make your own shaders work](../04_DeveloperGuide/custom-shaders.md).

If even one request is pending or unconfirmed, the notification at the top of the Omni Manager shows "AI requests pending: N / Converted, not confirmed: N".

## Settings

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| List range | The range of Shaders to inspect | Used in Scene | Used in Scene, All Assets |
| Summary count | Filters the rows that match a count | All | Format, logarithmic version, or items needing review |
| Search box | Filters by the path of the original Shader and so on | Empty | Any text |

## What happens when you change a setting

- If you choose "All Assets", Shaders that no Scene uses also enter the list. The inspection takes longer.
- When you press "Mark as Handled", the view-direction warning of that Graph stops. When the contents of the Graph change, the warning comes back.

## Relationship to other features

- The Shaders in the list are used by the Materials in the [Materials tab](omni-manager-materials.md).
- How conversion works is in [Shader conversion](shader-conversion.md), and the support for the standard URP Shaders is in [Managing shaders](shaders.md).
- The display of the conversion guarantee (guaranteed, validated only, cannot convert) appears in the notifications at the top and in `[OmniConversion]` in the Console.

## Notes

- Building the list and the judging both happen outside screen drawing. The position of the list does not move with the contents of the section below.
- Default TextMesh Pro 3D text switches automatically to Omni's logarithmic text Shader ([TextMesh Pro text](shader-graph.md#textmesh-pro-text)). The Overlay, Bitmap, Surface and Sprite Shaders cannot be converted. Use the TMP_SDF-URP Lit or Unlit Shader Graph, or register a substitute Shader in `OmniRadialShaderSubstitutes`.
- A Shader to which the converter could not add the logarithmic transform in even one Pass (for example, a water Shader that reads the scene depth) is drawn without becoming logarithmic even when the switch finishes. For this reason it gets the diagnostic display. Check it together with the AI conversion verdict in this section.
- During Play and during compilation, you cannot do operations such as making copies of VFX.

## Related

![The Shaders tab has filter counts by format and logarithmic version, actions above the list, and a Problem column on the right.](../../Shared/Images/shaders-tab.png)

- [Omni Manager overview](omni-manager.md)
- [Materials tab](omni-manager-materials.md)
- [Managing shaders](shaders.md)
- [Shader conversion](shader-conversion.md)
- [Shader Graph](shader-graph.md)
- [VFX Graph](vfx-graph.md)
