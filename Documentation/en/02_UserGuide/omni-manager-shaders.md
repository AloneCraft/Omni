---
id: guide.omni-manager-shaders
status: draft
description: "The Shaders tab of the Omni Manager: the state of the logarithmic version of each Shader, view-direction warnings and Marked as Handled, installing and restoring rendering effects (Camera Motion Vectors, SSAO), unpatched VFX, and requesting AI conversion of your own Shaders."
translationOf: d40d89c11cf8b7ea
---
# Shaders tab

The "Shaders" tab is for checking the Shaders used by Scenes and Assets, and the state of their logarithmic versions. The switch at the top creates the logarithmic versions, so there is no button for creating them.

The detected Unity version, the project's URP version, and the Omni compatibility result appear below the diagnostics toolbar. The developer controls for choosing an Omni converter by hand are inside "Compatibility details".

## Purpose

You check in a list which Shaders have their logarithmic version in place, and which are missing, out of date or cannot be converted. The tab also handles the shared URP Shaders (Camera Motion Vectors, SSAO) and the preparation of logarithmic versions of VFX.

## When to use it

- After a switch, when you want to check the state of a particular Shader.
- When a Shader Graph view-direction warning appears and you want to check its contents.
- When your own Shader could not be converted and you want to send an AI a request to fix it.
- When you want to install Camera Motion Vectors or SSAO by hand, or restore them.
- When a VFX does not show up in logarithmic rendering, to find the unpatched VFX and re-import them.

## Steps

1. In the row of tabs of the Omni Manager, choose "Shaders".
2. Choose the list range: "Used in Scene" (only the Shaders used by loaded Scenes) or "All Assets".
3. With "Show", narrow down by choosing All, Needs preparation or Problems. You can also narrow down by text such as a name.
4. When you select a row in the list, the details appear below.

The columns of the "Shader list" are Status, Source Shader, Relative path and Usage. The source shader name has the same icon as in the Project window, which differs between Shader Graphs and hand-written shaders (`.shader`).

### Status

| Status | Meaning |
| --- | --- |
| Exists | The file of the logarithmic version exists. Whether it is in use is shown in the use-count column |
| Native | The Shader itself implements the logarithmic transform, so it does not need to be created (it is judged by whether it declares `_RadialGlobal_UseRadialTransform`) |
| None | There is no logarithmic version yet |
| Needs Regeneration | What was created does not match the output of the current converter |
| Invalid | It references a Shader with the same name as an Omni logarithmic Shader but a different GUID |
| Skip | Not a target of conversion |

The "Show only items that need generation" filter narrows the list to "None" and "Needs Regeneration" only.

### Summary (Scene Summary)

The numbers of Total, Hand-Written, ShaderGraph, Generated, None, Needs Regeneration, Invalid references and Skip appear. The numbers of "View Direction Warnings" and "Marked as Handled" also appear here.

### View Direction Warnings and "Marked as Handled"

In a Shader Graph, Omni replaces the view direction (such as the View Direction node) with the logical view direction instead of the physical one, inside the converted copy. If a use that cannot be replaced remains, it becomes a warning.

1. In the list, select the row of a Shader Graph that has a warning. It is marked "View-direction warning. Select the row for details."
2. In the details, check the use that stays with the raster view direction.
3. When you have fixed the Graph, press "Mark as Handled". This stops the warning for the Graph in its current contents. The record is saved in a project Asset and can be shared through version control.
4. When you edit the Graph, the warning comes back. With "Remove Handled Mark" you can remove them one at a time. With "Clear All Handled Marks" you can remove all of them (you can undo this).

"Mark as Handled" is your declaration. It does not mean that Omni has verified that it is correct.

### Rendering effects

This shows whether the shared URP Shaders are the Omni version. The Omni version converts the logarithmic depth back to the logical position before it calculates. If they are not the Omni version, a build of a Scene that contains RadialCamera stops.

| Item | Meaning |
| --- | --- |
| Camera motion vectors | Used by motion blur, TAA and the motion vector debug view |
| SSAO (ambient occlusion) | Used when the SSAO Renderer Feature is enabled |

- When the switch to logarithmic finishes, both are connected to the Omni version automatically. They are not removed when you go back to Standard (the Omni version does the same calculation as Standard on a Camera without RadialCamera).
- If someone else has set a value other than the URP default, it is not overwritten. The reason appears in the warning at the top of the Omni Manager.
- To operate by hand, open "Change manually". It has the buttons "Install Omni Shader", "Restore URP Shader" and "Install both Omni versions". The result appears in the log inside the tab.
- The status is shown as "✔ Omni version" or "Omni version needs setup".

For a Renderer that uses the URP Screen Space Shadows Renderer Feature, the switch to logarithmic automatically replaces that Feature's Shader with the Omni version (`Hidden/Omni/Radial Screen Space Shadows`). When you go back to Standard, it is restored. If someone else has set a different Shader, it is not overwritten, and the reason appears in a warning.

### Unpatched VFX

The "Unpatched VFX: N (of M)" section shows the number of VFX in the project (including Packages) whose display Shader has no logarithmic patch, and their paths.

- Omni re-imports automatically only the VFX used by loaded Scenes and by the logarithmic Scenes in Build Settings.
- When you use a VFX with RadialCamera that is loaded only from Resources, Addressables or code, press "Reimport All Unpatched VFX…". After a confirmation, they are re-imported together in one go. The result of the re-import appears in the log inside the tab.
- After a re-import, some unpatched VFX may remain. These are outputs that Omni does not support, or patch failures. See `[Omni VFX]` in the Console.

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

When you select a row, an "AI Conversion" section appears under the list. It has the first failure, the details of the verdict, copying of prompts for chat and for agents, importing the AI's reply, re-judging, marking as confirmed, approving a false positive, and restoring from quarantine. For the procedure and the writing rules, read [Ask an AI to convert a shader](../04_DeveloperGuide/ai-shader-conversion.md) and [Make your own shaders work](../04_DeveloperGuide/custom-shaders.md).

If even one request is pending or unconfirmed, the notification at the top of the Omni Manager shows "AI requests pending: N / Converted, not confirmed: N".

## Settings

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| List range | The range of Shaders to inspect | Used in Scene | Used in Scene, All Assets |
| Show | Filters the rows | All | All, Needs preparation, Problems |
| Search box | Filters by the path of the original Shader and so on | Empty | Any text |
| Change manually (rendering effects) | Installing and restoring Camera Motion Vectors and SSAO | Closed | Open, closed |

## What happens when you change a setting

- If you choose "All Assets", Shaders that no Scene uses also enter the list. The inspection takes longer.
- When you press "Mark as Handled", the view-direction warning of that Graph stops. When the contents of the Graph change, the warning comes back.
- If you set Camera Motion Vectors and SSAO to "Restore URP Shader", a build of a Scene that contains RadialCamera stops until you connect them to the Omni version again.

## Relationship to other features

- The Shaders in the list are used by the Materials in the [Materials tab](omni-manager-materials.md).
- How conversion works is in [Shader conversion](shader-conversion.md), and the support for the standard URP Shaders is in [Managing shaders](shaders.md).
- The display of the conversion guarantee (guaranteed, validated only, cannot convert) appears in the notifications at the top and in `[OmniConversion]` in the Console.

## Notes

- Building the list and the judging both happen outside screen drawing. The position of the list does not move with the contents of the section below.
- TextMesh Pro ShaderLab Shaders (such as `TMP_SDF`) cannot be converted. Use the TMP_SDF-URP Lit or Unlit Shader Graph, or register a substitute Shader in `OmniRadialShaderSubstitutes`.
- A Shader to which the converter could not add the logarithmic transform in even one Pass (for example, a water Shader that reads the scene depth) is drawn without becoming logarithmic even when the switch finishes. For this reason it gets the diagnostic display. Check it together with the AI conversion verdict in this section.
- During Play and during compilation, you cannot do operations such as re-importing VFX.

## Related

![The Shaders tab. It shows the URP profile, rendering effects, scene summary counts, and the shader list (state, source shader, relative path, use count).](../../Shared/Images/shaders-tab.png)

- [Omni Manager overview](omni-manager.md)
- [Materials tab](omni-manager-materials.md)
- [Managing shaders](shaders.md)
- [Shader conversion](shader-conversion.md)
- [Shader Graph](shader-graph.md)
- [VFX Graph](vfx-graph.md)
