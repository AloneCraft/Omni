---
id: guide.terrain
status: draft
description: How Unity Terrain is drawn with Logarithmic Rendering (patches that are not saved), the limit of 4 layers, what is shown with 5 or more layers, how trees and grass (detail) are handled, and how to check when it is not displayed well.
translationOf: fed515bdea99954e
---
# Terrain and vegetation

This page explains how to draw the ground surface of Unity Terrain with Logarithmic Rendering, and how trees and grass are handled.

## Inspect terrain and tree coverage separately

Seeing terrain patches does not establish that trees or their shadows are present. Identify the surface and vegetation separately, then check patches, trees and details in your scene.

![Inspect terrain and tree coverage separately](../../Shared/Images/terrain-near.webp)

## Purpose

To draw a Terrain with a Logarithmic Rendering camera while keeping the same look as standard URP. The ground surface of a standard Terrain cannot interpret vertex mapping. So Omni draws the ground surface with "small Mesh pieces (patches) that are not saved".

## When to use

- When you place a large Terrain in a Logarithmic Rendering Scene.
- When you plant trees and grass on a Terrain and show them with Logarithmic Rendering.
- When a Terrain is not displayed, or only the ground appears and the trees and grass do not.

## Steps

1. Open a Scene that uses a Terrain Material (Terrain Lit).
2. In the Omni Manager, choose "Logarithmic Rendering" and apply it. The Terrain Material is switched to the logarithmic variant. The default Terrain Material that standard Unity has cannot be rewritten, so a managed copy is made in `Assets/Radial`.
3. A vegetation mapping table (`RadialTerrainVegetationBinding`) is attached automatically to a Terrain that has trees or grass (detail). Logarithmic variants of the Materials used by tree Prefabs and Mesh grass are made in `Assets/Radial/TerrainVegetation`. The original Terrain Data, Prefabs and Materials do not change.
4. Check with a camera that has `RadialCamera`.

The `Verification/Examples` scenes listed here belong to the development project. For a scene you can open in the distributed package, use the [Quick Start sample](../01_QuickStart/sample-scene.md).

As verification Scenes, there are `Assets/Developer/Verification/Core/Examples/Terrain_Vegetation.unity` and a Scene for each Terrain shader (`Shader_13_TerrainLit`, `Shader_14_TerrainLitAdd`, `Shader_15_TerrainLitBase`, `Shader_16_TerrainLitBasemapGen`). The numbers of the results seen in these Scenes are not given on this page.

## The ground surface (patches)

- Terrain Data is always the source of truth. A patch is a by-product for drawing, and is saved neither in the Scene nor as an asset.
- When the Material that draws the ground surface supports logarithmic rendering, Omni draws the ground surface with patches.
- The ground surface of the standard Terrain is hidden only after all the patches have been made. If a patch could not be made, the display of the standard Terrain remains.
- When you change the height (Heightmap) or the holes (Holes), only the patches that overlap the changed area are rebuilt at the next draw. A hole is expressed by not emitting the triangles of that quad.
- A patch is drawn outside the Terrain, so Omni copies from the Terrain Data the control texture and the layer values that the ground shader reads (`_Control`, `_Splat0` to `_Splat3`, tiling and so on).
- For a Shader Graph terrain (Terrain Lit), the Base Map Distance of the Terrain is not used while a logarithmic camera draws, and distant areas are drawn with the same Graph. This is because the URP shader for areas beyond the Base Map Distance does not apply the mapping. The value in the Terrain settings does not change.
- While a camera that does not apply the mapping (a camera without `RadialCamera`, an orthographic projection and so on) is drawing, the patches are hidden only for that camera, and the standard Terrain is drawn.

## The limit of 4 layers

A patch draws **up to 4 layers**, which the base Pass of the ground surface draws in one go. For the 5th and later layers, the standard Terrain overlays them with an additional Pass (Terrain Lit Add), but a patch does not draw this.

So that an image with some layers missing is not shown, **a Terrain with 5 or more layers does not make patches, and the standard Terrain is displayed**. While this is the case, the logarithmic mapping is not applied. To draw it logarithmically, make the Terrain layers 4 or fewer.

## Trees and grass

Trees and grass (detail) are drawn by a path separate from the ground surface. Drawable objects that are not saved are made from the Terrain Data.

| Target | Handling |
| --- | --- |
| Trees (Tree) | The Mesh of the Prefab and the Billboard LOD are made into drawable objects. The display distance follows the Tree Distance of the Terrain |
| Mesh grass (detail) with "Use GPU Instancing" on | Drawn with the logarithmic version of the Prefab's Material, using the position, rotation and scale of each plant. Shaders that use the object position (grass that shrinks with distance, wind and so on) behave as in standard URP. It follows Detail Distance and Density. When the Terrain is so far from the origin that Unity coordinates cannot draw it correctly, the plants are drawn grouped by patch, and shaders that use the object position look different |
| Mesh grass (detail) with the Grass render mode | Drawn with the logarithmic version of the Prefab's Material, grouped by patch. It follows Detail Distance and Density |
| Mesh grass (detail) with "Use GPU Instancing" off and the Vertex Lit render mode | Drawn with the logarithmic version of the detail shader that standard URP uses (`TerrainDetailLit`). As in standard URP, it uses only the main texture of the Material, casts no shadows, and ignores smoothness, normal maps, alpha clipping and the Material color. Turn on "Use GPU Instancing" if you need them |
| Texture grass and Billboard grass | Drawn with Omni's grass shader (`Omni/RadialTerrainGrass`). It supports wind, waving, Billboard expansion, Alpha Clip and double-sided. URP Fog also applies. It only receives shadows and does not cast them. Texture grass draws each plant with two crossed quads, so it looks denser than standard URP, which uses one |

- Trees and grass for which a logarithmic Material cannot be made are left out, **only that kind (prototype)**. The other vegetation is drawn, and the reason for leaving it out is shown in the Console as `[Omni] Terrain vegetation was partially prepared:`.
- A Scene that was already switched to Logarithmic Rendering keeps drawing these details with the previous Material until you switch it again in Omni Manager.
- When there is no vegetation mapping table, or the Terrain Data has changed and it is out of date, the standard trees and grass (`drawTreesAndFoliage`) are hidden only while that camera draws, and a warning is shown in the Console. If you do the switch again in the Omni Manager, the mapping table is attached again.
- Confirmation by real rendering is set up to be done in `Terrain_Vegetation`. That the Materials could be converted does not mean that real rendering or the Player has been accepted.

## Settings

There are no Terrain-specific Omni settings in the Inspector. The fields you use are those of Unity's Terrain.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Number of Terrain Layers | The layers overlaid on the ground surface | As set in the Terrain | Up to 4 (5 or more shows the standard Terrain) |
| Tree Distance | The distance at which trees are drawn | As set in the Terrain | The range of Unity's Terrain |
| Detail Distance, Detail Density | The distance and density at which grass is drawn | As set in the Terrain | The range of Unity's Terrain |
| `RadialIdentityWarp` (optional) | Draws with the mapping set to the identity | Not attached | Attached / not attached |

## Result of changing the settings

- With 5 or more layers, no patches are made and the standard Terrain is displayed. When you reduce them to 4 or fewer, it is drawn with patches.
- Changing Detail Distance or Tree Distance changes the distance at which the vegetation is visible.
- When you attach `RadialIdentityWarp` to a Terrain, even a camera that applies the mapping draws that Terrain with the logarithmic shader and the mapping set to the identity. It is a marker for comparing standard URP, the logarithmic identity and logarithmic side by side with the same camera in the same frame. An identity Terrain does not make patches and is drawn with its actual Transform.

## Relation to other features

- The Materials of a Terrain are switched to the logarithmic variants by the switch to logarithmic rendering, like other Materials ([Materials in the Omni Manager](omni-manager-materials.md)).
- If you assign a Terrain shader (Terrain Lit and so on) to a Mesh Renderer, it is drawn by batched rendering (Scene BRG) with a Material whose inputs have been converted ([Scene BRG](scene-brg.md)).
- SpeedTree trees do not go into Scene BRG and are drawn by normal rendering ([Scene BRG](scene-brg.md)).
- For shadows, see [Shadows](shadows.md).

## Notes

- When the Terrain Material of a Terrain under `Omni.Logical.Transform` does not support logarithmic rendering, that Terrain is not displayed by `RadialCamera` (a warning is shown in the Console). Switch it in the Omni Manager first.
- A Terrain that has a Terrain Material supporting logarithmic rendering is hidden in the standard Scene View (guidance is shown in the Console). Switch to the logarithmic Scene View.
- Whether patches have LOD (switching by distance) was not checked when this page was written (unverified).
- Acceptance of using a Terrain in a Player has not been checked on this page (unverified).

## Related

- [Materials in the Omni Manager](omni-manager-materials.md)
- [Scene BRG](scene-brg.md)
- [Shadows](shadows.md)
- [Limitations](limitations.md)
- [Rendering and lighting symptoms](../Support/Troubleshooting/rendering-and-lighting.md)
