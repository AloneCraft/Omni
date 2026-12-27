---
id: guide.omni-manager-bake
status: draft
description: "The Precompute (Bake) tab of the Omni Manager: what baking precomputes, when to use it, how to bake the active Scene and all loaded Scenes, how to read the state, and when it must be updated."
translationOf: bc9df679111af61c
---
# Precompute (Bake) tab

The "Precompute (Bake)" tab runs an optional precomputation that makes logarithmic rendering lighter. You can render without baking.

## Purpose

It precomputes and saves the static data of the objects in a Scene that does not depend on the camera. It is an optimization that reduces the load at run time.

## When to use it

- After you have checked the rendering result, when you want to make it lighter still.
- When you run a Scene with many objects in logarithmic rendering.

You do not need to bake first. Check that rendering is correct, and then use it if needed.

## Steps

1. In the row of tabs of the Omni Manager, choose "Precompute (Bake)".
2. To bake the current Scene, press "Bake Active Scene".
3. To bake all open Scenes, press "Bake All Loaded Scenes".
4. The "Active Scene" section shows the bake state. The Unity Console shows the operation result.

Baking needs an enabled RadialCamera. Without one, the bake buttons cannot be pressed, and the reason appears in the row just below them. Switch to Logarithmic Rendering first ([Omni Manager overview](omni-manager.md)). When only other open Scenes have one, only "Bake All Loaded Scenes" can be pressed.

### What baking precomputes

Baking saves only the following materials, which do not depend on the camera.

- The classification of each object (Renderer) by distance from the camera: near field (NearField), mid field (MidField) and far field (FarField). An object that is far enough relative to its size is treated as far field.
- Groups that gather far-field objects that are near each other.
- An estimate of reflection probe error.

It does not save the coordinates after the logarithmic mapping is applied. The camera moves every frame, so they would become invalid immediately.

### The Active Scene section

When the Scene has been baked, the following appears.

| Row | Meaning |
| --- | --- |
| Target Renderer count | The number of Renderers baked, with the breakdown into near, mid and far field |
| Far-field group count | The number of far-field groups, and the number of Renderers gathered into groups |
| Maximum reflection probe error estimate | A diagnostic estimate. It is an estimate separate from PBR lighting |
| Warp settings at bake time | The RadialCamera settings when it was baked |
| Asset | The saved Asset. With "Select" you can show it in the Project |

When it has not been baked, "Scene name has not been baked yet." appears.

## Settings

This tab has no numeric settings. It has two buttons.

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Bake Active Scene | Bakes the active Scene | None | None |
| Bake All Loaded Scenes | Bakes all the loaded Scenes. Scenes that are not loaded are excluded | None | None |

The result of baking is saved in `Assets/Radial/Bake/<Scene GUID>.RadialBake.asset`. The name and the GUID of the file are decided by the GUID of the Scene, so they stay the same when you delete the file and bake again. Two Scenes with the same name get separate files. A file from before, named after the Scene, stays in use as it is. An empty GameObject with `RadialBakeBinding` is added to the Scene.

## What happens when you change a setting

- If you change the contents of the Scene or the RadialCamera settings after baking, the bake becomes out of date. Bake again, as with a Lightmap bake.
- Even if baking fails, the switch to logarithmic does not fail. The result is treated as "logarithmic switch complete, optimization incomplete".
- When you go back to Standard Rendering, the empty GameObject with `RadialBakeBinding` is removed.

## Relationship to other features

- The result of baking is used by culling at run time and by the far-field cache.
- Baking is an optional optimization, separate from the switch to logarithmic.

## Notes

- Changing the Scene does not rebuild the bake. When you change the Scene, press the button again.
- When you switch to logarithmic, an out-of-date registered bake is rebuilt automatically. The Console shows `[RadialSwitch] Bake needed` with a reason.
- Objects that you moved, or whose Mesh you replaced, after baking are not hidden by the bake. If the number of objects no longer matches the bake, the bake is not used to hide objects.
- This document has not measured how large the effect of baking is. No numbers are given.

## Related

![The Precompute (Bake) tab. It shows a note that baking is optional, buttons to bake the current scene, and a note that the scene has not been baked yet.](../../Shared/Images/bake-tab.png)

- [Omni Manager overview](omni-manager.md)
- [Managing cameras](camera.md)
- [Performance](performance.md)
