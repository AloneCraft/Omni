---
id: developer.physics
status: draft
description: What is known from the implementation about using Unity physics (PhysX) together with Logical coordinates (the conflict between a Logical Transform and a Rigidbody, how Colliders are handled inside and outside the safe range), kept separate from what has not been confirmed yet.
translationOf: 4859cca49c3ed3e2
---
# Working with physics

:::caution[Under verification]
This page describes **only what was learned from reading the implementation**. The actual behavior of physics combined with Logical coordinates has not been confirmed in the Editor or in a Player. Items that have not been confirmed are marked "not verified".
:::

Unity physics (PhysX) works with `float` coordinates. Omni keeps the source of truth for position in Logical coordinates. This page shows what is known and what is not known when you use the two together.

## From logical position to the display Transform

The collider reads the Unity Transform. Seeing geometry at a large logical position does not establish equally precise collisions there. Check the safe-region boundary below.

![From logical position to the display Transform](../../Shared/Diagrams/logical-and-proxy.svg)

## Key points

- **Do not put a Logical Transform and a non-kinematic `Rigidbody` on the same GameObject.** Both would write the Transform, and they conflict. Omni shows an error.
- **You also cannot put a `CharacterController` on the same GameObject as a Logical Transform.**
- An object whose position is inside the **safe range** (by default, ±10,000 m on each axis, centered on the origin) uses Unity's standard Transform and Collider. For an object outside the safe range, Omni replaces it with a display proxy and **disables that object's Collider**.
- Omni does not rewrite physics settings or a `Rigidbody` (confirmed by searching the source).
- There is no official API for "working with physics".

## Prerequisites

- Unity's `Transform` is a **display copy (proxy)** made from the Logical Transform. It has `float` precision. Physics reads and writes this copy.
- The source of truth for position is the Logical Transform's value. A `float` physics engine cannot handle huge Logical positions exactly ([Working with logical and render coordinates](logical-and-render-coordinates.md#do-not-convert-to-float-early)).

## What is known

### A Logical Transform and a Rigidbody cannot be on the same GameObject

When you add or enable a Logical Transform, if any of the following is on the same GameObject, Omni shows an error in the Console.

| What is on the same GameObject | How Omni treats it |
| --- | --- |
| A non-kinematic `Rigidbody` | Error. Make the `Rigidbody` kinematic, or remove the Logical Transform |
| `CharacterController` | Error. Remove the Logical Transform, or move the `CharacterController` to a different GameObject |
| Cinemachine's `CinemachineBrain` and virtual cameras | Error. Do not put a Logical Transform on a camera that Cinemachine moves |

The reason is that one Transform has two writers. Both the physics engine and the Logical Transform try to write the Transform's values.

The Omni Manager's check (Validator) also reports the same combinations as Critical. There is no automatic fix.

A kinematic `Rigidbody` is not covered by this error. However, whether a kinematic `Rigidbody` and a Logical Transform placed on the same GameObject work as expected (who writes the Transform, and how they are synchronized) has not been confirmed (not verified).

### Inside and outside the safe range

Omni checks whether an object's logical bounds (AABB) fit inside the safe range (by default ±10,000 m on each axis, centered on the origin).

| | Inside the safe range | Outside the safe range |
| --- | --- | --- |
| Drawing | The original Renderer is used | Replaced with a finite drawing proxy |
| `Transform` | Can be represented by the standard Transform (`float`) | Values that are not the source of truth (reduced-precision values, placeholders) are put in |
| Collider | Can be used through Unity's standard path | Omni **disables it** (while the proxy is active. When the object returns, it is put back to its original state) |

- The default value of the safe range is set as the upper limit within which one `float` step keeps 1 mm on the standard drawing path (`PhysicalSafety.DefaultLimit` = 10,000 m). There is no setting field that users can change.
- Omni sets the Collider of an object outside the safe range to `enabled = false`. `Physics.Raycast` and similar calls against that object do not hit.
- The Colliders that are disabled are all the Colliders under the Logical owner (`Omni.Logical.Transform`) that the Renderer Omni replaced with a proxy belongs to.

### Collision detection is not used for Omni's selection

Omni's own Scene View selection and hover decisions come from GPU pixel information. They do not use Colliders or `Physics.Raycast`. So the result of a click in the Scene View and the result of `Physics.Raycast` do not always agree.

### RadialRigidAnchor is a different thing from physics

The "Rigid" in `RadialRigidAnchor` means **drawing while keeping the shape**. It has nothing to do with Unity physics' `Rigidbody`. It does not change physics behavior.

## What has not been confirmed (not verified)

The following items cannot be settled from reading the implementation. Until they are confirmed on a real device, we do not state what happens.

| Item | State |
| --- | --- |
| That an ordinary `Rigidbody` and `Collider` inside the safe range work the same as standard, whether or not logarithmic rendering is on | Not verified. Physics is not rewritten by Omni's code, so it should be the same as standard, but this has not been checked |
| In logarithmic rendering, how the position hit by `Physics.Raycast` corresponds to what appears on screen | Not verified. The mapping does not change direction, so a ray through the same position on screen should have the same direction (a guess). However, the distance hit is the unmapped distance, and differs from the drawn depth (mapped) |
| A kinematic `Rigidbody` together with a Logical Transform | Not verified |
| How to use physics for an object outside the safe range | A method has not been confirmed. The Collider becomes disabled |
| A recommended procedure for synchronizing a Logical position to a `Rigidbody` | Not confirmed |
| Multiple scenes, and the order of `Time.fixedDeltaTime` and Logical updates | Not verified |

## Ways to use it that are safe at present

Within what the implementation lets us say, the following ways of using it avoid the conflict.

1. **Do not put a Logical Transform on an object that physics moves.** Use an ordinary `Transform` and `Rigidbody`, inside the safe range.
2. **When you want to move an object that has a Logical Transform with physics, make the `Rigidbody` kinematic and write the position from the Logical Transform.** The behavior of this combination is not verified.
3. **Do collision checks over huge distances with Logical operations, not with `Physics`.** You can find distances with `Position3.TryDifference` and `Vector3.TryLength` ([Using the runtime API](runtime-api.md#find-the-difference-between-two-positions)).

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class LogicalProximity
{
    // Whether two Logical Transforms are within the given distance (without using Physics)
    public static bool IsWithin(L.Transform a, L.Transform b, string meters)
    {
        if (!L.Scalar.TryParse(meters, out L.Scalar limit) ||
            !a.TryGetWorld(out L.Position3 pa, out _, out _) ||
            !b.TryGetWorld(out L.Position3 pb, out _, out _) ||
            !L.Position3.TryDifference(pa, pb, out L.Vector3 difference) ||
            !L.Vector3.TryLength(difference, out L.Scalar distance))
        {
            return false;
        }

        return distance <= limit;
    }
}
```

## Notes

- **Do not put a Logical Transform on a non-kinematic `Rigidbody`.** An error appears in the Console.
- **Omni disables the Collider of an object outside the safe range.** When the object returns, it puts it back to its original state. If your own code switches `enabled` on the same Collider, it may disagree with the value Omni restores (not confirmed).
- **Omni's Scene View selection and the result of `Physics.Raycast` are separate things.**

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The error for conflicting writers | `Assets/Omni/Core/Runtime/Logical/Transform.cs` | `WarnIfConflictingWriterPresent` |
| The Validator's report | `Assets/Omni/Core/Editor/Manager/OmniValidator.cs` | The checks for a non-kinematic `Rigidbody` and `CharacterController` |
| The safe range | `Assets/Omni/Core/Runtime/Render/Logical/PhysicalSafety.cs` | `DefaultLimit`, `Evaluate`, `PhysicalSafetyResult.IsSafe` |
| Disabling Colliders | `Assets/Omni/Core/Runtime/Render/Logical/RenderProxyRegistry.cs` | `FindOwnedColliders`, `AcquireColliders`, `ReleaseColliders` |
| That selection does not use Colliders | `DevelopmentDocs/OmniUniversalInvariants.md` | The item on Scene View hover and selection |

## Related

- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Using the runtime API](runtime-api.md)
- [Working with logical and render coordinates](logical-and-render-coordinates.md)
- [RadialRigidAnchor (API reference)](../APIReference/CSharp/Runtime/components/radial-rigid-anchor.md)
- [Limitations](../02_UserGuide/limitations.md)
