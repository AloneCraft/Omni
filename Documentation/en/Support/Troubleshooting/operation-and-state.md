---
id: support.troubleshooting-operation
status: draft
description: The causes and fixes for when the Scene returns to standard after saving, the first Play after switching stops, keys do not work without Play, or the Verification Hub shows many Unsupported results.
translationOf: 910df2b72a04f602
---
# Operation and state symptoms

This page covers symptoms where the state after an operation is not what you expected.

## Distinguish selecting a mode from applying it

Check the active scene and rendering mode before choosing a symptom below. Compare temporary Play mode experiments separately from saved Editor settings.

![Distinguish selecting a mode from applying it](../../../Shared/Images/omni-manager-first-open.png)

## I selected logarithmic rendering, but after saving it returns to standard / the Camera settings disappear

- **Symptom**: You switched, but when you reopen the Scene it returns to standard rendering. Or the RadialCamera settings are lost when Play ends.
- **Cause**: The RadialCamera on the Camera is a change to the Scene. It is lost if you reopen the Scene without saving, open a different Scene, or make a Player Build. Materials are assets, so they are saved.
- **How to check**: Check whether "Auto-add RadialCamera (opened Scenes / Play / Build)" is turned on at the top of the Omni Manager.
- **Fix**: If it is on, you do not need to do anything. When the switch completes, Omni records the chosen mode. It adds the RadialCamera automatically when a Scene opens, at Play, and at Player Build. The automatically added part is not written out, even if you save the Scene. If you want to keep it saved, add the RadialCamera by hand and save the Scene.
- **In standard Unity**: Losing unsaved Scene changes when you reopen the Scene is the same as in standard Unity.

## The first Play right after switching stops

- **Symptom**: Only the first Play right after a conversion or a Shader change may stop with "BRG sidecar is stale" or "BRG sidecar is incomplete".
- **Cause**: Right after a conversion, saving or importing the BRG Materials may not finish in time for the check at Play.
- **How to check**: The two messages above appear in the Console. If it stops repeatedly, the reason is shown, such as the saved Hash and the current Hash.
- **Fix**: Press Play again. If it keeps stopping, regenerate in the "Batched rendering (BRG)" tab of the Omni Manager. When Play starts, Omni runs the same check while still in edit mode, and rebuilds if the check does not pass (up to 2 times).
- **In standard Unity**: This is a mechanism specific to Omni and does not exist in standard Unity.

## Keys do not work when I open the demo without Play

- **Symptom**: Even if you open the demo in the Game View without Play, keys such as Space, the arrow keys, L, M and F3 do not work. Movement stops when the Editor is in the background.
- **Cause**: When it is not playing, the Unity Game View does not pass keyboard input to the game. Only the mouse reaches it. When the Editor is in the background, the game's updates do not run.
- **How to check**: Press Play and see whether the keys work.
- **Fix**: Press Play, and then operate the demo. Keep the Editor in the foreground. Omni has no special handling for this.
- **In standard Unity**: The same. This is standard Unity behavior.

## The Verification Hub shows many "Unsupported" results

- **Symptom**: When you open the Verification Hub in the Omni development project, more "Unsupported" items are listed than "Passed".
- **Cause**: "Unsupported" means the selected Renderer or execution path cannot be checked in the current environment. It is not a bug. The count increases when optional dependencies are not installed, such as Entities and Cinemachine.
- **How to check**: For each Case, the reason it cannot be checked is shown.
- **Fix**: Install only the dependencies of the features you use. You can ignore the Unsupported results for features you do not use.
- **In standard Unity**: The Verification Hub is a tool of the Omni development project. It is not in standard Unity or in the distributed packages.

## Related

- [Troubleshooting](index.md)
- [Omni Manager](../../02_UserGuide/omni-manager.md)
- [Batched rendering tab](../../02_UserGuide/omni-manager-scene-brg.md)
- [Verification Hub](../../02_UserGuide/verification-hub.md)
- [Report an issue](report-an-issue.md)
