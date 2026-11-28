---
id: quickstart.place-objects
status: draft
description: Create a sphere, add a Logical Transform, and place it 1 light year away. Shows the ways to enter values and where expressions and units can be used.
translationOf: 3df95120ddd8a797
---
# Place objects

Create your own sphere, add a `Logical Transform`, and place it 1 light year away. Enter the position and size as numbers in the `Logical Transform` Inspector.

## Prerequisites

- You have applied [Switch to logarithmic rendering (convert materials)](switch-to-radial.md).
- `QuickStart.unity` is open, and the `RadialCamera` on `Main Camera` is enabled.

## What Logical Transform is

Omni keeps the position and size exactly, as fixed-point values held by `Logical Transform`. This is the source of truth. The Unity Transform is a finite display copy (proxy), not the source of truth. A huge distance such as 1 light year cannot be held exactly in the Unity Transform, so you enter it in `Logical Transform`.

## Steps

### 1. Create a sphere

1. Right-click an empty area in the Hierarchy.
2. Select `3D Object > Sphere`.
3. Name it `My Star`.

Do not make it a child of `Bodies`. Create it at the root.

![The Hierarchy. Under QuickStart are Directional Light, Main Camera and Bodies (four spheres), and the newly created My Star is selected at the root.](../../Shared/Images/place-hierarchy-my-star.png)

### 2. Add Logical Transform

1. Select `My Star`.
2. Press `Add Component` in the Inspector.
3. Search for `Logical Transform`, and select `Omni/Logical Transform`.

Because the object is at the root, no confirmation dialog appears.

![The Inspector right after adding Logical Transform. The Transform at the top is read-only and says it is managed by LogicalTransform. The Logical Transform below has Position, Rotation and Scale fields.](../../Shared/Images/place-inspector-added.png)

### 3. Enter the position

Enter the following in the `Position` fields of `Logical Transform` in the Inspector. Confirm each field with Enter.

| Field | Input |
| --- | --- |
| X | `0` |
| Y | `0` |
| Z | `9460730472580800` |

The Z value is 1 light year (9.4607304725808 × 10^15 m). The following notation gives the same value.

- `9.4607304725808e15` (scientific notation)

### 4. Enter the size

Enter `1892146094516160` in each of X, Y and Z of `Scale`. This is one fifth of the distance, the same size as `Star-sized 1 light year` in the Quick Start.

Turn on the lock button on the left of `Scale`. Then, when you change one axis, the same factor is applied to the other axes.

![The Inspector after entering 1 light year in Position Z and 1892146094516160 in Scale. The Logical Transform fields hold the values, and a note says the Transform holds a reduced-precision value because it is outside the safe range.](../../Shared/Images/logical-transform-inspector.png)

### 5. Add a Material

The Material of a new sphere is the standard URP Lit. While `RadialCamera` is enabled, an object under `Logical Transform` with a standard Material is not shown, for safety. Add a logarithmic Material.

1. In the Project window, open `Assets/Samples/Omni Samples/<version>/Quick Start/Materials`.
2. Drag `Star_sized_1_light_year` onto `My Star` in the Hierarchy.

If you keep the standard Material, apply [Switch to logarithmic rendering (convert materials)](switch-to-radial.md) again. The new Material is switched to the logarithmic version.

## Input formats

The formats you can use depend on the field.

| Place | Number | Expression | Unit |
| --- | --- | --- | --- |
| `Logical Transform` `Position`, `Scale` | Allowed (decimal, and scientific notation with `e`) | Not allowed | Not allowed. Enter in m |
| `RadialCamera` `Near`, `Far` | Allowed | Allowed (`+ - * / ^`, `pi`, `sqrt`, `min`, `max`, and so on) | Not allowed. Enter in m |
| Coordinate fields of the Omni Overlay in the Scene View (the eye position in the Scene View) | Allowed | Not allowed | Allowed (`nm`, `μm`, `mm`, `cm`, `m`, `km`, `au`, `ly`, `pc`, SI prefixes) |

- If you enter a string that cannot be parsed in a `Logical Transform` field, it is ignored without any message. The original value remains.
- `Rotation` is a standard Unity `float` field.
- In the coordinate fields of the Scene View, `1 m` (with a space) is 1 metre, and `1m` (without a space) is 1 millimetre. Be careful.

## Result

- The `Position` Z of `My Star` in `Logical Transform` is `9460730472580800`.
- A sphere of the same size as `Star-sized 1 light year` is placed 1 light year in front of the Camera. How it looks on screen is checked on the next page, [Check the result](check-result.md).

The Unity Transform is a display copy (proxy). Edit the position, rotation and size in `Logical Transform`.

## If something goes wrong

- If the sphere does not appear, check in the `Materials` tab whether the Material of `My Star` is the logarithmic version ([Check that your shaders are supported](supported-shaders.md)).
- If you add `Logical Transform` to an object under a parent that has no `Logical Transform`, such as `Bodies`, a confirmation appears: "The parent object has no LogicalTransform. Attach LogicalTransform up to the root?" Press `OK (Add)` to add it to the parents too. Press `Cancel` to undo the component you added.
- When you add it from code, do not call `AddComponent` directly. Use `Omni.Logical.Transform.AddTo`. If the parents do not have it, it is added from the root in order. No confirmation dialog appears.

```csharp
using UnityEngine;

public static class AddLogicalTransformExample
{
    public static void Run(GameObject target)
    {
        Omni.Logical.Transform.AddTo(target);
    }
}
```

## Related

- [Check the result](check-result.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Precision and representation of logical numbers](../05_TechnicalReference/logical-numbers.md)
- [Logical Transform (API)](../APIReference/CSharp/Runtime/components/logical-transform.md)
