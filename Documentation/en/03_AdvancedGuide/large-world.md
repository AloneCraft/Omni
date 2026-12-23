---
id: advanced.large-world
status: draft
description: How to build a large world in which the shape of objects and the precision of their positions do not degrade even far from the origin. It explains how to build the Logical Transform hierarchy, how to write positions, where to bake, and the setups to avoid, using values from a verification Scene.
translationOf: 3268abdadc26d77e
---
# Build a large world

What is feasible: **Core only (core)**. You can try the steps on this page with only the features of the Omni core package.

The standard Unity Transform holds positions as floats, so the farther you are from the origin, the coarser the position steps become. Omni keeps the source of truth for position in Logical coordinates (192-bit fixed point), and makes the values of the Unity Transform a display copy (proxy). This page explains how to build a world far from the origin while keeping precision.

## What you will build

Ten million meters (10,000 km) from the origin, there is a room with a desk, a cup and a book. The outlines of the cup and the book look the same as when they were placed near the origin.

Hold object size fixed and increase its distance from the origin. When the standard outline breaks up, compare its width with the spacing of adjacent float coordinates.

<iframe class="omni-interactive" src="../../Shared/Interactive/far-small-object/index.html" title="Move away from the origin without resizing the object" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/far-small-object/index.html)

This example has the same structure as Omni's verification Scene `Precision_FarFromOrigin` (under `Assets/Developer/Verification/Core/Examples` in the development project). In standard Unity, at a position 10 million m from the origin the float step is about 1 m, so the vertices of the desk, cup and book are rounded to 1 m steps. Omni draws the same room at its Logical position.

### Distance from the origin and distance from the camera

Even if a room is 10,000 km from the origin, a desk one meter in front of the camera still has a depth of about one meter. Distance from the origin affects the precision of Unity coordinates. Depth from the camera affects the depth buffer's ability to separate overlapping surfaces.

If outlines hold their shape but overlapping surfaces flicker, [explore two-plate errors](../../Shared/Interactive/largeworld-plate-gap/index.html). Enter the front distance and gap, then compare H2 D16, D24 and D32. Below the measured graph, select the two buttons for Renderer or BRG. One sample exceeds 25% mean error across draw orders and the other is at or below 25%. These samples bracket E25. Check both orders in your scene as you move the camera. [Depth buffer and depth precision](../05_TechnicalReference/depth.md) explains how a fixed position differs from the mean of 128 positions.

## Prerequisites

- The Omni core is installed ([Install](../01_QuickStart/install.md)).
- You can switch to Logarithmic Rendering ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)).
- Set the URP Rendering Path to Forward+ (see "Notes" below).

## Steps

### 1. Create the root of the world

1. Create an empty GameObject and name it `LogicalWorld`. Add `Omni/Logical Transform`.
2. Make everything in the world a child (or descendant) of this GameObject.

### 2. Create a frame for the far place

1. As a child of `LogicalWorld`, create an empty GameObject `Room Frame`. Add `Omni/Logical Transform`.
2. Set Position to (10000000, 0, 0) (10 million m from the origin).
3. Make the objects of the room children of this frame and place them at short distances from the frame. The positions of the desk, cup and book are values of a few meters.

You write the far position in one place only, the frame. The positions of the objects inside are differences from the frame, so they are small values.

### 3. Place the objects

1. Under the frame, place the floor, desk, cup and so on, each with a Logical Transform.
2. Enter the Position and Scale of each object in the Inspector, as a decimal number or in scientific notation. In the verification Scene, the cup is at (-0.3, 0.83, 1.9) from the frame and the book at (0.25, 0.79, 2.05). Small values like these are fine as they are.
3. Place the camera under the frame, or in the same world. Add a Logical Transform to the camera too.

Match the Camera's near and far to the size of the room. In the verification Scene, the logical near is 0.03 m and the logical far is 1,000 m.

### 4. Check the hierarchy rule

The Logical Transform hierarchy has one rule. **If a Logical Transform has an ancestor that is a Logical Transform, that ancestor must be its direct parent.**

```
Logical Transform                                      ○
Logical Transform → Transform                          ○
Logical Transform → Transform → Transform              ○
Logical Transform → Logical Transform                  ○ (direct parent and child)
Logical Transform → Transform → Logical Transform      × (a plain Transform in between)
```

If a plain Transform is placed in between, that Transform's position drops out of the logical composition. The Unity hierarchy actually applies that position, so the logical value and the drawn position drift apart.

You can check in code whether the hierarchy satisfies the rule.

```csharp
using Omni.Logical;
using UnityEngine;

public static class HierarchyCheck
{
    public static void Run()
    {
        foreach (var logical in Object.FindObjectsByType<Omni.Logical.Transform>(FindObjectsSortMode.None))
        {
            if (!TransformHierarchy.IsValid(logical, out Omni.Logical.Transform offending))
            {
                Debug.LogWarning(TransformHierarchy.DescribeViolation(logical, offending), logical);
            }
        }
    }
}
```

### 5. When baking light (bake)

1. Bake Lightmaps, Light Probes and Reflection Probes with the layout placed near the origin (inside the safe zone; the default is 10,000 m).
2. After baking, move them to the far place. Moving them with a display Root is fine.

Unity's baking computes with the positions of the Unity Transform (float), so if you bake far from the origin, the positions are rounded and the light positions and shadows drift.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Source of truth for position | Logical coordinates (Q95.96) | A float has a step of about 1 m at 10 million m from the origin (about 1 mm at 10,000 m). Logical coordinates have a resolution of about 1.26×10⁻²⁹ m and can hold up to ±3.96×10²⁸ m |
| Write the far position in one place, the frame | `Room Frame` | The positions of the objects inside stay small values |
| Connect parents and children directly between Logical Transforms | Do not put a plain Transform between them | To prevent positions from dropping out of the logical composition |
| Move an object at runtime | Write to the Logical Transform | The Unity Transform is a display copy. Outside the safe zone, representable values retain float precision. Play Mode does not automatically import direct edits into logical coordinates |
| Write values from code | Write `LocalPosition` and call `SyncUnityTransform` | It rewrites the Logical value and updates the proxy. Calculate with `Scalar` as it is |

## Results

- Even in a room 10 million m from the origin, the outlines of the desk, cup and book look the same as when they were placed near the origin.
- Even when you move the camera in the room, objects do not jitter in 1 m steps.

## Notes

- Unity physics (Rigidbody, Collider) runs in float. When you use physics far from the origin, see [Work with physics](../04_DeveloperGuide/physics.md).
- **Use Scene BRG (batched drawing) with Forward+.** While there is a camera whose Renderer is Forward, Scene BRG is stopped and drawing goes through the normal Renderer. This is because point lights, spot lights and their shadows do not reach objects drawn by Scene BRG. Details are in [Scene BRG](../02_UserGuide/scene-brg.md).
- Objects that use Light Probes are drawn by Scene BRG. In a Scene that moves a display Root, before a Player Build, the correspondence between the Root and the baked space is checked, and the build stops if they do not match.
- **Subdivide a very large single surface.** If one triangle spans the range where the mapping bends strongly (beyond about 1/M in logical distance), coverage and depth break. For the floor of one Scene, dividing it into 200×200 gave the same picture as standard.
- **Very long objects also have a limit.** A column made by stretching a small Mesh with a Logical scale is drawn correctly up to a length of 10²¹ m. Columns of 10²⁴ m or more break.
- **Do not bake a far position into a Mesh's vertices.** A Mesh whose vertices are offset by 10⁸ m or more from the Mesh origin loses its thickness at the float step. Place far positions with Logical positions.
- A tilted column of 10⁹ m or more breaks its coverage when you approach. Subdivide long tilted objects.
- In the Editor or with `UNITY_ENABLE_CHECKS` enabled, `HasDetectedConflictingWriter` becomes true when the synchronization check finds a difference from the last local pose written. A change that has already returned to the original value by the time of the check leaves no difference to detect.
- DOTS / Entities Graphics objects are outside the scope of Omni 0.1's logarithmic rendering.

## Related

- [Tutorials and what is feasible today](index.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Scene BRG (batched drawing)](../02_UserGuide/scene-brg.md)
- [Precompute (Bake) tab](../02_UserGuide/omni-manager-bake.md)
- [Work with logical and render coordinates](../04_DeveloperGuide/logical-and-render-coordinates.md)
- [Numeric and geometric limits](../05_TechnicalReference/limits.md)
- [Work with astronomical distances](astronomical-distances.md)
