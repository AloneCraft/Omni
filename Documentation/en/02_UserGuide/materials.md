---
id: guide.materials
status: draft
description: "How Material references change when you switch between Standard and Logarithmic: how copies are matched to originals, the folder structure, and what you manage."
translationOf: 0ab6d9cbae0434d3
---
# Managing materials

Omni copies the original shader to make a logarithmic version, then changes references so that Materials use it. The original shader files are never changed.

## How it works

There are two ways a Material is switched. If the Material can be edited, only its Shader field changes. If it cannot, Omni makes a copy and points Scenes and Prefabs at the copy.

Switch between "Standard" and "Logarithmic" and between kinds of Material, and follow the thick arrows, which show the current references.

<iframe class="omni-interactive" src="../../Shared/Interactive/asset-mapping/index.html" title="How Material and Shader references switch" loading="lazy" height="760"></iframe>

If the figure does not appear, [open the interactive figure on its own](../../Shared/Interactive/asset-mapping/index.html).

| Kind of Material | How it is switched | Files that change |
| --- | --- | --- |
| An ordinary Material under `Assets/` | The same `.mat` stays in use. Only its Shader field changes | That `.mat` |
| A Unity built-in or Package Material, a Material inside a model (such as FBX) or a Shader Graph, a Material of 3D text (TextMesh Pro), a Material Variant, or a Material whose shader has a [registered substitute](shader-conversion.md#settings) | Omni makes a copy in `ManagedBuiltInMaterials` and replaces the references | Scenes and Prefabs that use the Material |
| A Material that has no usable logarithmic version | Omni makes a diagnostic copy (yellow-and-black stripes with a red X) in `DiagnosticMaterials` and replaces the references (Decals are an exception: one that cannot be converted stops the switch itself) | Scenes and Prefabs that use the Material |
| A Material that needs no conversion (full-screen shaders that do not depend on object positions, Skybox, the standard URP 2D shaders) | Nothing is done | None |
| A Material embedded in a Scene ("(Instance)") | The switch stops, because there is no original Asset. Assign a Material under `Assets/` to the Renderer | None |

In the "Project-wide" range, copies are made only for Material Variants, 3D text Materials, and Materials inside Shader Graphs under `Assets/`. For model, Package, and built-in Materials, open the Scene that uses them and switch with the "Open Scenes" range.

### How a copy is matched to its original

Omni does not save a list of what was replaced with what. It computes the match each time from the GUID of the original Asset.

| What Omni makes | Name and location | GUID | How the original is found |
| --- | --- | --- | --- |
| Logarithmic shader | Same relative path as the original ([Managing shaders](shaders.md#original-shaders-and-their-logarithmic-versions)) | Computed from the GUID of the original shader | By matching the GUID |
| Material copy | `<original GUID>_<ID inside the original file>.mat` | Computed from the GUID and ID of the original Material | By reading the file name |

This means the following.

- You can move or rename an original file without breaking the match. Move its `.meta` with it.
- If you delete `Assets/Radial`, the next switch makes the same items with the same GUIDs, and the references work again.
- If you delete the `.meta` of an original and its GUID changes, it is treated as a different Asset and the match is lost.

## What you manage

| Situation | Do | Do not |
| --- | --- | --- |
| Changing colors or textures | Edit the original Material. An ordinary Material under `Assets/` can be edited while it is logarithmic | Edit a copy whose original is under `Assets/` (the next switch restores the original values) |
| Changing a shader | Edit the original shader, then press "Update logarithmic Shader" in the [Shaders tab](omni-manager-shaders.md) or switch again. For a Shader Graph, delete the logarithmic file and then switch again | Edit a shader in `Assets/Radial` (the next update overwrites it) |
| Moving or renaming files | Move the original in the Project window of Unity | Rearrange the contents of `Assets/Radial` |
| Sharing with a team | Put `Assets/Radial`, including `.meta` files, under version control together with `ProjectSettings/Omni/RenderingMode.json` | Leave out the `.meta` files of the originals |
| You received the project without `Assets/Radial` | Switch once in the Omni Manager. The logarithmic shaders and copies are made again | Reassign the broken references by hand |

## Match a source material to its current shader

Select one material and compare its current state with the shader in use in the same row. Inspect the same row after restoring standard rendering.

![Match a source material to its current shader](../../Shared/Images/materials-tab.png)

This image shows an earlier version. The number and layout of the columns differ in the current version.

## Purpose

It lets you move between Standard and Logarithmic without breaking your own Materials. It explains in advance what is preserved, what changes, and what is created where.

## When to use it

- When you want to know what will happen to Materials before you switch.
- When you want to edit a Material after switching.
- When a team decides which files to put under version control.
- When you have deleted the folder of generated assets.

## Steps

The only operation is the switch at the top of the Omni Manager ([Omni Manager overview](omni-manager.md)).

1. Choose "Target scope". In "Switch to", choose "Logarithmic Rendering" (or "Standard Rendering" to go back) and press "Apply".
2. In the confirmation window, check the number of target Materials and the effect on shared Materials.
3. Press "Apply Logarithmic Rendering" or "Apply Standard Rendering".

You check the state in the [Materials tab](omni-manager-materials.md).

## Folder structure

A Material has no settings for switching. What Omni makes is kept together in `Assets/Radial`. These are the parts related to shaders and Materials.

```text
Assets/Radial/
├─ User/                     Logarithmic versions of your own shaders (originals in Assets/)
├─ Packages/                 Logarithmic versions of URP and other Package shaders
├─ Hlsl/                     Rewritten HLSL
├─ ManagedBuiltInMaterials/  Copies of Materials that cannot be edited
├─ DiagnosticMaterials/      Diagnostic display for Materials that cannot be converted
├─ VfxGraphs/                Shader Graphs used by VFX copies
└─ BRG/                      Materials and shaders for Scene BRG
```

- For the other folders, and the detailed reasons for version control, see [Files Omni creates in your project](../APIReference/Configuration/project-files.md).
- Omni bundles logarithmic versions of the standard URP Shaders for the Unity and URP combinations it has been tested with. A switch places them in `Assets/Radial`. Shaders that are not bundled are converted from the Shaders of your project.
- Only the rendering mode you chose (`Logarithmic` or `Standard`) is recorded, in `ProjectSettings/Omni/RenderingMode.json`.

## What happens when you change a setting

### Values kept in a switch

Omni touches nothing but the Shader field. What is preserved: textures with Scale and Offset, colors, numbers, Surface, Alpha Clip, Blend, Cull, ZWrite, Local Keywords, Passes, Instancing, GI, and the default or explicitly set Render Queue.

### When returning to Standard

- Omni returns only the Shader field of the Material to the original Shader. Values you changed while logarithmic rendering was active are kept.
- For a Material you did not edit in between, the contents of the `.mat` become exactly the same as before the switch. However, logarithmic values that an earlier version of Omni left in the Material are removed at the switch.
- A Material saved while logarithmic rendering was active may still hold logarithmic values. When you go back to Standard, Omni removes them and decides the Passes and Keywords again by the rules of the original Shader.
- Unity can mark a logarithmic Material as changed just because it was rendered. If you did not edit its values, Omni skips saving that Material and the `.mat` is not rewritten.
- You can go back even if the logarithmic Shader is gone, for example after you deleted `Assets/Radial` or opened the project on another PC. For Materials that were replaced with an Omni copy, Omni recreates the copy with the same GUID first, and then returns the references.
- If a switch stops partway, press the button again. It continues with the remaining Materials.
- If the original Shader is gone from the project, Omni shows the name of the Material and stops before the change. Assign a Shader to that Material, and then switch again.
- For your own Shader that supports logarithmic rendering but whose mapping to a Standard Shader cannot be determined, hover over "Logarithmic version status" to see the reason.

### Recreating and removing Omni copies

After you delete `Assets/Radial`, or open the project on another PC without `Assets/Radial`, the copies are missing, so the Material fields in Scenes and Prefabs look broken. At the next switch (including a switch back to Standard) and before a build that uses logarithmic rendering, Omni recreates the copies with the same GUIDs and the references come back. After that you can go back to Standard.

- A copy whose original is under `Assets/` is rebuilt from the original each time you switch to logarithmic rendering. To change its values, edit the original Material.
- For a copy of a built-in Material or a Package Material, Omni keeps your edits to the copy, because the original cannot be edited. These edits are lost if you delete `Assets/Radial`.
- Before a switch, Omni removes the diagnostic display of a Material that can now be converted, and copies that can no longer be used. The references are returned to the original Material. The number appears at the top of the Omni Manager, and the details appear in the Console.
- If the original Material is gone from the project, Omni shows the name of the copy and stops before the change. Assign another Material to the objects that use the copy, and then switch again.

### Updating and deleting generated assets

When you delete or move an original Shader or Material, Omni inspects the related generated assets in `Assets/Radial` while the Editor is idle. A generated asset whose original is gone and which is confirmed not to be referenced is moved to the OS trash. Those whose original cannot be confirmed, and those that are still referenced, are kept. The numbers and the reasons appear in the Console and at the top of the Omni Manager.

## Relationship to other features

- The process that creates Shaders is [Shader conversion](shader-conversion.md).
- Which Shaders have a logarithmic version is in [Managing shaders](shaders.md).
- Scene BRG creates a BRG Material for each Material ([Batched rendering tab](omni-manager-scene-brg.md)).

## Notes

- Before you update Omni, put `Assets/Radial` under version control or backup.
- Before you delete `Assets/Radial`, go back to Standard Rendering in the Omni Manager and check that the target Materials have returned to their standard Shaders.
- `Assets/Radial` is a place separate from the purchased package itself. Even when you update the package, your generated assets are not overwritten.
- A Material that became inconsistent because of a switch during Play is outside the range of the automatic switch. Manual edits to shaders in `Assets/Radial` are not kept. The logarithmic version of your own shader is overwritten at the next update.
- A switch failure, and a Material that got the diagnostic display, keep the reference to the original Material, so you can return them with "Standard Rendering".
- URP Water System 3.0.0 creates its water Material at runtime. When you open the scene containing the water surface and switch to Logarithmic Rendering, Omni generates a water Shader for Play Mode and the Player. Switching back to Standard Rendering restores the original water Shader.
- If a Material with the diagnostic display remains in a Scene you build, a logarithmic build stops.

## Related

- [Materials tab](omni-manager-materials.md)
- [Managing shaders](shaders.md)
- [Shader conversion](shader-conversion.md)
- [Omni Manager overview](omni-manager.md)
- [Basic workflow](basic-operations.md)
