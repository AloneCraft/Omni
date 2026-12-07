---
id: guide.light-probes
status: draft
description: How to attach and check the components (OmniLightProbeSpace, OmniAdaptiveProbeVolumeSpace and others) that let Light Probes and APV baked near the origin be read correctly even where the display Root has been moved.
translationOf: ba0b0d0998737bcf
---
# Light Probes, APV and lightmaps

This page explains the components that let the brightness of Light Probes and APV (Adaptive Probe Volume, Light Probes laid out automatically) baked near the origin be read correctly even where the **display Root** has been moved. There are two sets of components. Both go on the display Root (the parent GameObject that groups the objects you move).

## Purpose

Light Probes and APV are notes of brightness placed in space. A note is looked up at the position of the **place where it was baked**. In a Scene that uses logarithmic rendering, however, you may move objects together with their Root for display. If the lookup is made with the objects moved, they read the notes for a place other than the one that was baked, and their brightness changes. The components put the display position back to the baked position before the lookup.

## Move a room and look up its lighting

The upper room shows where the light was baked. The lower room shows what gets displayed. Move the slider to shift the lower room and its sphere together. An 8 m shift puts the sphere at 10 m, and the arrow still points to the probe at 2 m in the baked room. Choose “Only the display root turns” to see why a translation alone can no longer align the sample positions.

<iframe class="omni-interactive" src="../../Shared/Interactive/authoring-examples/index.html?case=probe" title="Move a room and look up its lighting" loading="lazy" height="570"></iframe>

## When to use

- When you move a room baked near the origin to another place for display (a Scene that moves the display Root).
- When you draw, with Scene BRG (Forward+), a Scene that has objects lit by Light Probes.
- When you move the display Root in a Scene that uses APV.

The components are not needed in these cases.

- When you do not move the display Root (the objects are displayed where they were baked).
- When you use Lightmaps only. There is no component for Lightmaps. A Lightmap is tied to the object, so it should move together with the Root. This was not checked when this page was written (unverified).

## Components

| Component | Role | Where to attach |
| --- | --- | --- |
| `OmniLightProbeSpace` | Puts the display position back to the position in the space where the Light Probes were baked | The display Root |
| `OmniLightProbeSpaceRequirement` | Saves in the Scene the promise that "this Root needs the component above". If the component disappears, the build stops and you notice | The same Root as `OmniLightProbeSpace` |
| `OmniAdaptiveProbeVolumeSpace` | Reflects the translation of the display Root in the World Offset of URP's APV | The same Root (a Volume is attached too) |
| `OmniAdaptiveProbeVolumeSpaceRequirement` | Saves the promise that the APV component is needed | The same Root |
| `OmniLightingSpace` | Converts between Logical coordinates and the finite space used for baking | For verification. Product rendering does not read it |

For API details, see [`OmniLightProbeSpace`](../APIReference/CSharp/Runtime/lighting/omni-light-probe-space.md), [`OmniAdaptiveProbeVolumeSpace`](../APIReference/CSharp/Runtime/lighting/omni-adaptive-probe-volume-space.md) and others.

## Steps

### 1. Decide the display Root

Group the objects of the room you move under one empty GameObject. This is the display Root. When you move the room, move only this Root.

### 2. Attach the Light Probe components

1. Select the display Root in the Hierarchy.
2. In the Inspector, use Add Component to add `Omni Light Probe Space`.
3. Add `Omni Light Probe Space Requirement` to the same Root too.
4. Decide the **Baked Space Root**.
   - If you baked around the origin (0, 0, 0), leave it empty (it stands for the Unity world origin).
   - If the room had a different parent when it was baked, put that GameObject here. Use an object in the same Scene as the display Root.

The Inspector shows the **Baked Space Root** field, a heading "Light Probe space validation", and a **Validate** button. The value of `Omni Light Probe Space Requirement` is not shown in the Inspector. Write it with the repair in step 3 below, or from a script.

### 3. Check with Validate

1. Press **Validate** in the Inspector. Pressing it does not change the Scene.
2. The result shows `Scene:`, `State:`, `Target renderer count:`, `Reason:`, `Probe range:` (the range of the baked Light Probes) and `Current sample range:` (the range of positions where objects now read brightness). When the component can be added, `Predicted sample range after repair:` is shown too.
3. Act according to the state.

| State | What to do |
| --- | --- |
| Normal, Not applicable | Do nothing |
| Missing (can be repaired safely) | Press "Confirm and add Light Probe space..." and press "Add" in the confirmation dialog. The component and the promise are added, and Baked Space Root is empty (the origin) |
| Missing candidate (manual check needed) | The place to add it cannot be narrowed to one. Look at the candidates with "Select candidate Root" and do step 2 yourself |
| Explicit contract violation | The promise and the component settings do not match. Make Baked Space Root the same as in the promise. As it is, the Player build stops |

After a repair, the Scene is not saved automatically. Check it and then save (to cancel, use Undo).

To attach them from a script, there are Editor entry points ([`OmniLightProbeSpaceAuthoring`](../APIReference/CSharp/Editor/lighting/omni-light-probe-space-authoring.md), [`OmniAdaptiveProbeVolumeSpaceAuthoring`](../APIReference/CSharp/Editor/lighting/omni-adaptive-probe-volume-space-authoring.md)).

### 4. When you use APV, attach the APV components too

1. Add `Omni Adaptive Probe Volume Space` to the same Root. If `Omni Light Probe Space` and `Volume` are missing, they are attached together with it.
2. Add `Omni Adaptive Probe Volume Space Requirement` too.
3. Set the **Volume** on the same Root as follows.

| Field | Value |
| --- | --- |
| Mode | Global |
| Weight | 1 |
| Priority | The maximum (`float.MaxValue`, so that it takes effect after the other Volumes) |
| Blend Distance | 0 |
| Profile | Create a new one (its contents may be empty. The component adds the World Offset at run time) |

If these conditions are not met, the component removes the World Offset. It does not rewrite the shared Profile asset; it changes only the copy made at run time.

### 5. Move it and check

1. Change the Position of the display Root by a large amount (for example Z = −2000).
2. In the Scene View or Game View, check that the brightness of the objects does not change.
3. Enter Play mode and check that the error `Omni APV space mapping is unavailable:` does not appear in the Console. If it does, read the reason that follows.

| Reason (shown in the Console in English) | Meaning and fix |
| --- | --- |
| `An active APV space mapping is required.` | There is no active component |
| `APV worldOffset cannot represent multiple active mappings.` | Two or more components are active. Keep only one |
| `The APV worldOffset Volume must be active, global, full-weight, zero-blend, and at the reserved priority.` | The Volume settings differ from the table in step 4 |
| `The APV baked-space root must belong to the display root scene.` | Baked Space Root is an object in another Scene |
| `APV worldOffset requires matching display and baked-space basis.` | The display Root and the baked-space Root differ in rotation or scale. Only translate the Root |
| `APV display or baked-space matrix is non-finite or singular.`, `APV worldOffset is non-finite.` | Infinity or 0 has entered a position or scale. Fix the Transform values |

## Settings

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Baked Space Root (`OmniLightProbeSpace`) | The origin of the space where the Light Probes were baked | Empty (the Unity world origin) | A Transform in the same Scene as the display Root, or empty |
| Mode, Weight, Priority, Blend Distance of the Volume (APV) | The conditions of the dedicated Volume that applies the World Offset | Set by you as in the table of step 4 | As in the table. Other values make it drop out |

## Result of changing the settings

- Changing Baked Space Root changes the space in which the display position is looked up again. If it points to a Root other than the baked space, objects read the brightness of a place other than the one that was baked.
- When you translate the display Root, the APV World Offset follows. If you rotate or scale it, the shift cannot be expressed by the World Offset, and the component removes its override.
- When you add the components and the Validate state becomes "Normal", Light Probe interpolation is done at the position in the baked space (for Mesh Renderers drawn with Scene BRG).

## Relation to other features

- The processing that puts Light Probe interpolation back into the baked space is built in only for Mesh Renderers drawn with Scene BRG. Normal rendering (Legacy) keeps Unity's standard interpolation. Draw a Scene that has objects lit by Light Probes with Scene BRG (Forward+) ([Scene BRG](scene-brg.md), [Forward and Forward+](forward-and-forward-plus.md)).
- When you bake Reflection Probes, bake them with Omni's Scene BRG too.
- Before a Player build, Scenes that have a promise (Requirement) are inspected. If a component is missing, or its settings differ from the promise, the build stops ([Build](build.md)).
- For lighting as a whole, see [Lighting](lighting.md).

## Notes

- Lightmaps, Light Probes and Reflection Probes are baked in a layout placed near the origin (inside the 10,000 m safe zone). After baking, moving to a far place with the display Root is not a problem.
- You may enable `OmniAdaptiveProbeVolumeSpace` on only one object in all the loaded Scenes.
- Wider support around Light Probes is planned for 0.2 (this is a plan, not a current feature).
- This page does not have videos or Inspector images yet.

## Related

- [Lighting](lighting.md)
- [Scene BRG](scene-brg.md)
- [Build](build.md)
- [Limitations](limitations.md)
- [Rendering and lighting symptoms](../Support/Troubleshooting/rendering-and-lighting.md)
