---
id: guide.logical-transform
status: draft
description: "How to use Logical Transform: editing position, rotation and scale, the rules for entering numbers, the rules for parent and child, the fact that the Unity Transform is a display copy (proxy), and how to add it from code."
translationOf: 0753b00e497efc05
---
# Logical Transform

Logical Transform is a Component that keeps the source of truth for an object's position, rotation and scale with high precision. The Unity Transform becomes a display copy (proxy) made from it.

![Logical Transform is the source of truth, and the Unity Transform is a display copy. 1 is the 192-bit fixed-point source of truth, 2 is the 32-bit float copy. The scale on the right shows the range in which the copy can be treated as the source of truth (10 to the 4th power m).](../../Shared/Diagrams/logical-and-proxy.svg)

**Try a parent and child.** Give the parent identity rotation and unit scale. Set its X to 100 m and the child’s local X to 2 m. The child is at 102 m in world space. Move only the parent to 101 m and the child moves to 103 m while its stored local X stays at 2 m.

## Purpose

The Unity Transform keeps position as a 32-bit `float`. The farther you are from the origin, the coarser the spacing between representable positions becomes, and objects jitter or cannot be placed. For example, the spacing is about 1 mm at 10 km from the origin, about 6 cm at 1,000 km, and about 16 km at 1 astronomical unit.

Logical Transform keeps position as a 192-bit fixed-point number. The resolution is the same whatever the distance from the origin.

| Value | Format | Range and resolution |
| --- | --- | --- |
| Position and Scale | Q95.96 (192-bit fixed point) | About ±3.96×10²⁸ m. The resolution is 2⁻⁹⁶ m (about 1.26×10⁻²⁹ m) |
| Rotation | A Quaternion in Q1.126 (128-bit fixed point) | The error that rotation rounding adds to position is about 2×10⁻³⁸ times the distance for storage rounding alone, and about 10⁻²⁸ times or less after normalization or interpolation |

The format is fixed and does not change with settings.

Disabling and re-enabling the GameObject or Logical Transform preserves its logical position, rotation and scale. For example, two plates 50 km away retain their logical separation even when the single-precision coordinates in Unity cannot represent the gap.

## When to use it

- When you place objects at the scale of the solar system or a galaxy.
- When you put very small objects and very large objects in the same Scene.
- When you move objects far from the origin without jitter.

Even in a Scene that is only nearby, add a Logical Transform to the objects that go into Omni's logarithmic rendering.

## Steps

### Add the Component

1. Select the object's GameObject, and in the Inspector choose "Omni/Logical Transform" from "Add Component".
2. If the parent has no Logical Transform, a confirmation "Attach up to the root?" may appear. The rule is that Logical Transforms are added from the parent downward.

![The Inspector right after adding Logical Transform. The Transform at the top is read-only and says it is managed by LogicalTransform. The Logical Transform below has Position, Rotation and Scale fields.](../../Shared/Images/place-inspector-added.png)

When you add it from code, use `Omni.Logical.Transform.AddTo(gameObject)`. If no ancestor has a Logical Transform, it adds them in order from the root, without showing a confirmation window. If you call `AddComponent` directly, a confirmation window appears and automatic processing may stop.

```csharp
using UnityEngine;
using L = Omni.Logical;

L.Transform logical = L.Transform.AddTo(gameObject);
```

### Edit position, rotation and scale

Edit them in the "Logical Transform" in the Inspector.

1. Enter numbers in X, Y and Z of "Position" and press Enter.
2. "Rotation" is a field in angles (degrees), the same as in standard Unity.
3. For "Scale", enter numbers in X, Y and Z. When you press the lock button on the left, changing one axis applies the same ratio to the other axes.

- Dragging with the left button over the letters X, Y and Z moves the value (the same operation as the standard Unity Transform).
- When you select several objects, you can edit them together in the same fields. A value you type is written as the same value to all the objects. A drag adds the difference measured from the first object to all of them.
- Edits can be undone.

### Rules for entering numbers

| Field | Input accepted |
| --- | --- |
| Position, Scale | Decimal numbers and scientific notation (for example `149597870700`, `1.496e11`). Expressions are not accepted |
| Near and Far of RadialCamera | Numbers, and also expressions. `+ - * / ^`, parentheses, constants (`pi`, `tau`, `e`, `phi`, `sqrt2`), functions (`abs`, `sqrt`, `floor`, `ceil`, `round`, `min`, `max`, `clamp`, `lerp`) |

- Input that cannot be parsed is ignored, and the value in the field does not change.
- You cannot enter symbols for units of length (such as km or light year). Enter in m.
- Only the numerical result of an expression is saved. The expression itself is not saved.

### The Unity Transform section

On an object with a Logical Transform, the Inspector of the Unity Transform is read-only. "This Transform is managed by LogicalTransform." appears. Edit position, rotation and scale in the Logical Transform fields.

![The Inspector after entering 1 light year in Position Z and 1892146094516160 in Scale. The Logical Transform fields hold the values, and a note says the Transform holds a reduced-precision value because it is outside the safe range.](../../Shared/Images/logical-transform-inspector.png)

## Settings

These are the items that appear in the Inspector.

| Setting | Meaning | Default | Range |
| --- | --- | --- | --- |
| Position | Position relative to the parent. X, Y, Z | When added with Add Component, takes in the position of the Unity Transform | The range of ±3.96×10²⁸ m |
| Rotation | Rotation relative to the parent. Shown in angles (degrees) | When added with Add Component, takes in the rotation of the Unity Transform | Saved as a Quaternion |
| Scale | The signed XYZ Scale | When added with Add Component, takes in the Scale of the Unity Transform | The range of ±3.96×10²⁸ |
| Near cut-out (cut out long triangles near the camera on the CPU) | Appears only on objects that have a MeshFilter. The CPU cuts out the part near the camera of a triangle longer than 100 km, so that it does not disappear | Off. When you change the Scale and the object comes to have a triangle longer than 100 km, it is turned on automatically | On, off |

The data that is saved is the raw fixed-point data (64 bit × 3 for position, four sets of 64 bit × 2 for rotation, and 64 bit × 3 for Scale). The Inspector edits through the fields above, not through that raw data.

## What happens when you change a setting

- When you change the position, Omni keeps the Unity Transform in step (`SyncUnityTransform`). The same holds for editing in the Inspector, Undo, and enabling.
- When you turn on near cut-out, `OmniNearPatch` is added.
- When you move the parent Logical Transform, the position of the child is decided by composing it with the parent.

### Rules for parent and child

When a Logical Transform has another Logical Transform among its ancestors, that one must be its direct parent.

| Hierarchy | Handling |
| --- | --- |
| Logical Transform → ordinary Transform → ordinary Transform | Allowed |
| Logical Transform → Logical Transform (direct parent and child) | Allowed |
| Logical Transform → ordinary Transform → Logical Transform | Forbidden |

In a forbidden hierarchy, the transform of the ordinary Transform in between drops out of the Logical composition. The Unity hierarchy applies it, though, so the Logical value and the drawn position diverge. The Inspector shows "Invalid hierarchy (LogicalTransform → ordinary Transform → LogicalTransform resumes)", and an error appears in the Console. A Logical Transform in a forbidden hierarchy stops composing with its parent and decides its position from its own value alone.

### The Unity Transform is a copy (proxy)

The value that goes into the Unity Transform changes with the size of the Logical value.

| Logical value | Value placed in the Unity Transform |
| --- | --- |
| Inside the safe range (10,000 m by default) | The Logical value as a `float` |
| Outside the safe range, but representable as a `float` | A reduced-precision value. It is not treated as the source of truth |
| The world position exceeds 10¹⁸ m, or cannot be represented as a `float` | A placeholder with position 0 and Scale 1 |

The safe range is fixed, and there is no setting for users to change it. Outside the safe range, the Inspector shows one of the following.

- "Transform: outside the real-space extent (object), so this holds a reduced-precision real value."
- "Transform: outside the real-space extent (object) and unrepresentable, so this is a placeholder (position 0, scale 1)."

When a Camera with a RadialCamera is outside the safe range, the position of the Unity Camera is put at the origin and only the rotation is matched. Drawing is built camera-relative from the Logical position.

In Edit Mode, inside the safe range, Omni imports each position and scale axis that changed since it last wrote the Unity Transform, at `float` precision. It treats rotation as a single quaternion. Changing only the rotation preserves the full logical position. Outside the safe range, Omni writes the logical pose back and logs a warning.

This automatic import is disabled in Play Mode. Use `LocalPosition` or `TranslateWorld` for high-precision movement at runtime. Calling `CaptureFromTransform` explicitly imports the entire local position, rotation and scale from Unity.

### How positions are computed for objects without a Logical Transform

An object without a Logical Transform is still drawn logarithmically if it uses a logarithmic Material. Only the way its position is found differs. In both cases the last step makes "the difference from the eye to the object" and applies the logarithmic mapping to it. What differs is the input used to make that difference.

| Object | Position input | Where the difference is made |
| --- | --- | --- |
| Object with a Logical Transform | The Logical position (192 bit) | The CPU sends the difference between the object's center and the eye, split into a `float` mantissa and exponent. The GPU only adds the vertex offset |
| Object without a Logical Transform | The Unity Transform (`float`) | The GPU places the Unity coordinates back into Logical space, then takes the difference from the eye |

For an object without a Logical Transform, the GPU computes, in order:

1. The vertex position becomes a Unity world position with the Unity Transform matrix. This is the same `float` computation as standard Unity.
2. It receives, per camera, "where the Unity origin is in Logical space". This value is split into a mantissa and exponent.
3. It adds 1 and 2 with their exponents aligned. The object's position is now a position in Logical space.
4. It subtracts the eye position, also with exponents aligned. This is "the difference from the eye to the object".
5. It applies the logarithmic mapping to the difference.

$$
\boldsymbol{d} = (\boldsymbol{O} + M_{\text{Unity}}\,\boldsymbol{p}_{\text{object}}) - \boldsymbol{E}
$$

$\boldsymbol{O}$ is the Logical position of the Unity origin, $M_{\text{Unity}}$ is the Unity Transform matrix, and $\boldsymbol{E}$ is the Logical position of the eye. $\boldsymbol{O}$ and $\boldsymbol{E}$ are held as mantissa and exponent, so huge values are never subtracted in `float`.

So even without a Logical Transform, and however far away the camera is, the object is drawn in the correct direction and at the correct distance. On the other hand, step 1 is `float`, so the precision of the object's position is the same as Unity's. The farther an object is from the Unity origin, the coarser its position. This is not a problem for objects inside the safe range (10,000 m). Add a Logical Transform to objects placed farther than that.

In the next diagram, move the distance from the origin and the object size to see how the coarseness of `float` positions shows up in the shape.

<iframe class="omni-interactive" src="../../Shared/Interactive/far-small-object/index.html" title="How does a small object far away look?" loading="lazy" height="820"></iframe>

If the diagram does not appear, [open the interactive diagram on its own](../../Shared/Interactive/far-small-object/index.html).

World-space Line Renderers, Trail Renderers and Particle Systems do not use this computation. In the implementation, they are drawn at their Unity `float` positions without the mapping. How they look has not been checked (unverified; [Particles](particles.md)).

## Relationship to other features

- Drawing finds the difference from the camera with the Logical value as it is, and then converts it to a finite value. It does not first drop a huge absolute coordinate to `float`.
- RadialCamera applies the logarithmic mapping to the drawing of objects that have a Logical Transform ([Managing cameras](camera.md)).
- The coordinate fields of the Scene View show the Logical position and angles ([Working in the Scene View](scene-view.md)).
- The mechanism is described in [Logical numbers and precision](../05_TechnicalReference/logical-numbers.md) and [Coordinate spaces](../05_TechnicalReference/coordinate-spaces.md).

## Notes

- Outside the safe range, do not judge the position from the value of the Unity Transform. The placeholder is at position 0, so from the value alone it looks as if it were inside the safe range. You can check the state with `IsPoseNeutralizedForFiniteProxy` and `IsUnityTransformPlaceholder`.
- The `Transform` of Logical Transform has the same name as Unity's `Transform`. Giving it an alias, as in `using L = Omni.Logical;`, lets you tell them apart.
- An object with a Standard Material placed under a Logical Transform is not shown on the screen of a Camera whose RadialCamera is enabled.
- Operations that may overflow in the calculation are APIs that start with `Try`, and return `false` when the range is exceeded. They do not wrap around silently or round to the upper limit.

## Related

- [Logical Transform API](../APIReference/CSharp/Runtime/components/logical-transform.md)
- [TransformHierarchy](../APIReference/CSharp/Runtime/components/transform-hierarchy.md)
- [Managing cameras](camera.md)
- [Working in the Scene View](scene-view.md)
- [Working with logical and render coordinates](../04_DeveloperGuide/logical-and-render-coordinates.md)
