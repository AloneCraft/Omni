---
id: technical.picking
status: draft
description: How selecting objects by clicking in the Scene View (GPU ID picking) uses the same projection and depth contract as the display, and how results are split into Hit, Miss and Unavailable and applied to the selection.
translationOf: 80f1adf88dce87c0
---
# Picking and selection

Omni's Scene View **draws a per-object ID on the GPU with the same projection and depth as the screen, and selects the object whose ID is at the clicked pixel**. The result is split into three: `Hit` (something was hit), `Miss` (it was checked and nothing is there) and `Unavailable` (it could not be checked). `Unavailable` is never treated as a click on empty space.

For the operations, see [Working in the Scene View](../02_UserGuide/scene-view.md) (User Guide).

## Compare an empty click with an unavailable result

Start with A selected. Try a background click, an unreadable ID and an overlay click. Only a confirmed miss without a modifier clears the selection.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=pick" title="Compare an empty click with an unavailable result" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=pick)

## Key points

- Unity's standard picking tests hits at the position of the Unity Transform. An object after the mapping appears at a position different from its Transform, so the standard test cannot select it. Omni draws IDs with the same shader processing as the display and tests with that.
- Only a `Miss` with no modifier key asks to clear the selection. `Unavailable` does not change the selection.
- Picking is an Editor feature. It is not included in the Player.

## Symbols

| Symbol | Meaning |
| --- | --- |
| `Hit` | The clicked pixel held the ID of a selectable object |
| `Miss` | Candidates were drawn and checked, and nothing was hit. Or there were 0 candidates because of the user's settings (hidden, picking disabled, and so on) |
| `Unavailable` | It could not be checked. Drawing was not ready, drawing failed, preparing candidates failed, and so on |

Inside the implementation, the GPU result is held as `Hit`, `Miss`, `NotReady` and `RenderError`. `NotReady` and `RenderError` correspond to `Unavailable`.

## Definition

### The flow up to selecting

1. **Check whether the point is over UI.** When a UI Toolkit overlay, a toolbar or another panel covers the input point, the input is treated as an operation on that UI, not on the Scene.
2. **Collect candidates.** A Renderer that matches any of the following is left out of the candidates. Colliders are not needed.
   - The Renderer is disabled, the GameObject is inactive, it is hidden in the Scene View, or picking is disabled for it
   - The camera's Culling Mask does not include its Layer
   - It is not on an Omni draw path (under Radial control, or Scene BRG)
   - It has no Mesh or Material
   - Its drawing pose in logical coordinates cannot be resolved
   - The Material's shader has no selection Pass (`ScenePickingPass`)
3. **Draw IDs.** The candidates are drawn with the same projection and depth as the display (see "Implementation formulas" below). Objects in front hide objects behind, so the ID of the frontmost object remains.
4. **Read the pixel.** The ID of the pixel at the clicked position is read and turned back into an object.

When there are 0 candidates, the result is `Miss` if the only reasons for leaving objects out were the user's settings (hidden, picking disabled, inactive, Layer, excluded, out of scope). If even one object was left out because of the Mesh or Material, the drawing pose, or the preparation of the selection Pass, the result is `Unavailable`.

Objects that are not mapped (objects not under Omni's control) are selected by drawing GPU IDs with the same projection contract as standard Unity. Even if the GPU ID finds nothing, an object that is mapped is not selected again by the position of its Unity Transform.

### Applying the result to the selection

| Result | No modifier key | Shift | Ctrl (Command on macOS) |
| --- | --- | --- | --- |
| `Hit` | Select only that object | Add to the selection | Toggle the selection |
| `Miss` | Clear the selection | Do not change the selection | Do not change the selection |
| `Unavailable` | Do not change the selection | Do not change the selection | Do not change the selection |

- On `Unavailable`, there is no automatic retry and no periodic redraw. It waits for the next input.
- The source of truth for the selection is Unity's `Selection`. For objects in Entities Graphics, selection keeps Unity's standard `EntitySelectionProxy`.

### Hover and middle-button drag

- **Hover**: The frontmost object is decided with the same ID, projection and depth as the pixel at the tip of the pointer, and its outline is drawn. It does not snap to surrounding pixels. While the viewpoint, projection and Scene do not change, the ID image drawn for all candidates is reused. If drawing fails, the result is `Unavailable` and no outline is shown.
- **Click**: The hover result is not used. The IDs are drawn again in that frame and tested.
- **Middle-button drag (pan)**: The object and the surface point under the pressed pixel are decided the same way, and that point is moved to follow the cursor. It does not start on `Unavailable`. When the background is hit, it pans normally around the current pivot.

### When the selection outline appears

Even if they can be selected, Omni draws no outline for the following objects.

- Objects with no `MeshFilter` (`SkinnedMeshRenderer`, objects that are only Scene BRG instances, and so on)
- A Mesh with more than 20,000 vertices (a simplified Mesh is drawn instead)
- Selections that are not GameObjects, such as Entities (left to Unity's standard outline; turn on `Selection Outline` in the Scene View `Gizmos` menu)

## Implementation formulas

The selection Pass produces position and depth with the same functions as the display Pass.

| Quantity | Display Pass | Selection Pass |
| --- | --- | --- |
| Raster position | Mapped clip position | The same function (`OmniRadialInvariantLogicalClip`, or `OmniRadialInvariantObjectClip` for objects without a Logical Transform) |
| Depth | The per-pixel mapped depth from `OmniRadialResolveFragmentDepth` | The same function |
| Material with a face-plane method SubShader | Builds depth from the intersection of the face plane and the view ray | Builds depth from the same intersection (pixels where no intersection can be made are not drawn) |
| Color | The lighting result | The object's ID (`unity_SelectionID`) |

For the depth formulas, read [Depth buffer and depth precision](depth.md); for the face-plane method, read [Vertex transform and large triangles](vertex-transform.md). For objects in Scene BRG, an ID of the same format is made from the Entity ID and the submesh index.

Because the display and the selection use the same formulas, an object that is visible on the mapped screen is the one that gets selected.

## Limits

- When objects at the same position with the same depth overlap, such as LOD0 and LOD1, hover and click do not always return the same object.
- Objects drawn by an external draw path ([Connect your own GPU-driven drawing](../04_DeveloperGuide/external-draw-paths.md)) are not subject to picking, and the result is `Unavailable`.
- The reasons an object cannot be selected and an outline cannot be drawn currently appear only in the diagnostic log, not in the Scene View.
- The Player has no picking feature. Logic for selecting objects in a running game is something you build.

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| Position, depth and color of the selection Pass | `Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl` | `OmniPickingVert`, `OmniPickingPickFrag`, `OmniPickingSelectionFrag`, `OmniPickingFacePlaneDepth` |
| Kinds of GPU results, reasons for leaving out candidates, handling of 0 candidates | `Assets/Omni/Core/Editor/Overlay/OmniSelfCenteredRadialGpuPicker.cs` | `PickStatus`, `CandidateRejection`, `ResolveNoCandidateResult` |
| How `Hit`, `Miss` and `Unavailable` are decided and applied to the selection | `Assets/Omni/Core/Editor/Overlay/Logical/LinearReferenceMeshRenderer.cs` | `ResolveSelfCenteredRadialClick`, `ApplySelfCenteredClickResolution` |
| The vertex limit for outlines | `Assets/Omni/Core/Editor/Viewport/OmniSelectionOutline.cs` | `HighDensityVertexLimit` (20000) |
| Hover, middle-button drag, outline conditions | `DevelopmentDocs/SceneViewNavigation.md` | "Picking and selection", "Operations" |
| Rules for clearing the selection and UI covering | `DevelopmentDocs/OmniUniversalInvariants.md` | "Picking and input" |

## Related

- [Working in the Scene View](../02_UserGuide/scene-view.md): the list of operations (User Guide)
- [Depth buffer and depth precision](depth.md): the depth shared by selection and display
- [The fail-closed policy](fail-closed.md): the idea of not counting an unverifiable result as success
- [Technical differences from standard Unity rendering](differences-from-urp.md): differences from standard picking
