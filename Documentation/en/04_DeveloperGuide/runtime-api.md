---
id: developer.runtime-api
status: draft
description: How to add a Logical Transform from code (Transform.AddTo), read and write positions, compute with Scalar, and use the APIs whose names start with Try, shown with public-API code examples.
translationOf: d06316998bcd9df7
---
# Using the runtime API

The public APIs for Logical coordinates are in the `Omni.Logical` namespace. This page shows three tasks with code examples: adding a Logical Transform, reading and writing positions, and computing with `Scalar`. For the detailed specification of each type, see its API reference page.

## Key points

- To add a Logical Transform from code, use `Omni.Logical.Transform.AddTo(gameObject)`. If you call `AddComponent<Omni.Logical.Transform>()` directly, the Editor can show a confirmation dialog and stop.
- Read and write position, rotation, and scale as `Scalar`, `Position3`, and `Quaternion`. Convert to `float` only where you pass values to drawing or to Unity APIs.
- Every operation that might go out of range is a method whose name starts with `Try`. Receive the result as a `bool` and decide what to do on failure.
- `Omni.Logical.Transform` has the same name as Unity's `Transform`. Give it an alias such as `using L = Omni.Logical;`.

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=runtime" title="Handling positions from code" loading="lazy" height="360"></iframe>

If the figure does not appear, [open the interactive figure on its own](../../Shared/Interactive/api-map/index.html?area=runtime).

## Add a Logical Transform

`Transform.AddTo` adds an `Omni.Logical.Transform` to a GameObject and returns it.

- If one is already there, it returns that one.
- If a parent has no Logical Transform, it adds them in order starting from the root, and then adds one to the target.
- If the target is `null`, it throws `ArgumentNullException`.

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class LogicalSetup
{
    public static L.Transform Attach(GameObject target)
    {
        return L.Transform.AddTo(target);
    }
}
```

:::caution[Do not call AddComponent directly]
If you call `AddComponent<Omni.Logical.Transform>()` directly on a GameObject whose parent has no `Omni.Logical.Transform`, the Editor shows a confirmation dialog that says "The parent object has no LogicalTransform. Attach up to the root?" While this dialog is open, batch runs, tests, and automated operation stop. From code, use `Transform.AddTo`.
:::

For the rules on how to place Logical Transforms (for example, do not nest Logical Transforms and ordinary Transforms alternately), see [Logical Transform](../02_UserGuide/logical-transform.md) and [TransformHierarchy](../APIReference/CSharp/Runtime/components/transform-hierarchy.md).

When `AddTo` creates a component, it initializes the logical pose from the local Unity transform. You can set the logical position or scale on the returned component even if the GameObject is inactive. On activation and subsequent reactivation, the component applies its stored logical pose to Unity.

## Read and write positions

The source of truth for position, rotation, and scale is the Logical Transform's values. Unity's `Transform` is a display copy (proxy) made from them.

| What you want to do | What to use |
| --- | --- |
| Read the world position, rotation, and scale | `Transform.TryGetWorld`, `Transform.TryGetWorldTrs` |
| Set the world position, rotation, and scale | `Transform.SetWorld` |
| Move by a world delta only | `Transform.TranslateWorld` |
| Read and write local values | `Transform.LocalPosition`, `LocalRotation`, `LocalScale` |
| Bring Unity's `Transform` in line | `Transform.SyncUnityTransform()` |

Even if you rewrite values from code, Unity's `Transform` does not change right away. To reflect the change in the appearance and in Unity APIs (physics, reading `transform.position`, and so on), call `SyncUnityTransform()`.

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class PlaceAtOneAstronomicalUnit
{
    public static bool Run(GameObject target)
    {
        L.Transform logical = L.Transform.AddTo(target);

        // 1 astronomical unit (m). Creating it from a string does not go through float
        if (!L.Scalar.TryParse("149597870700", out L.Scalar au))
        {
            return false;
        }

        var position = new L.Position3(new L.Vector3(au, L.Scalar.Zero, L.Scalar.Zero));
        if (!logical.SetWorld(position, L.Quaternion.Identity, L.Vector3.One))
        {
            return false; // Could not make local values, for example because the parent's scale is 0
        }

        logical.SyncUnityTransform(); // Bring Unity's Transform (proxy) in line with the current values
        return true;
    }
}
```

`SetWorld` converts the values into local values that take the parent into account, and sets them. When it fails (the rotation cannot be normalized, the inverse cannot be computed because the parent's scale is 0, or the result is out of range), it changes nothing and returns `false`.

### Move a huge position without converting to float

`TranslateWorld` adds a world delta. You can move without reducing the absolute position to a `float`.

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class MoveByLogicalDelta
{
    public static bool Step(L.Transform logical)
    {
        // 1 mm forward
        if (!L.Scalar.TryParse("0.001", out L.Scalar mm))
        {
            return false;
        }

        var delta = new L.Vector3(L.Scalar.Zero, L.Scalar.Zero, mm);
        if (!logical.TranslateWorld(delta))
        {
            return false;
        }

        logical.SyncUnityTransform();
        return true;
    }
}
```

### Find the difference between two positions

Find the difference between two positions in Logical form with `Position3.TryDifference(left, right, out Vector3)`. It computes `left − right`. If the result is small, converting it to `float` with `Vector3.TryToFloat3` keeps enough precision.

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class DistanceExample
{
    public static bool TryGetDistance(L.Transform a, L.Transform b, out L.Scalar distance)
    {
        distance = L.Scalar.Zero;
        if (!a.TryGetWorld(out L.Position3 pa, out _, out _) ||
            !b.TryGetWorld(out L.Position3 pb, out _, out _))
        {
            return false;
        }

        return L.Position3.TryDifference(pa, pb, out L.Vector3 difference) &&
               L.Vector3.TryLength(difference, out distance);
    }
}
```

## Compute with Scalar

`Scalar` is a Q95.96 fixed-point number (192 bits). Its range is about ±3.96×10²⁸ m and its resolution is $2^{-96}$ m.

- **The only operators are comparisons (`==`, `<`, and so on).** Do arithmetic with static methods such as `Scalar.TryAdd`, `TrySubtract`, `TryMultiply`, and `TryDivide`.
- **A method whose name starts with `Try` returns `false` when the result is out of range, and sets the `out` value to `Zero`.** It does not wrap around or clamp to the limit.
- **Addition and subtraction are exact, with no rounding.** Multiplication, division, square root, and conversions from strings, `float`, and `double` round to the resolution, to the nearest even value.
- Absolute value, `Min`, `Max`, `Clamp`, rounding, and similar functions are in `Omni.Logical.Math`.

```csharp
using UnityEngine;
using L = Omni.Logical;

public static class ScalarExample
{
    public static void Run()
    {
        if (!L.Scalar.TryParse("149597870700", out L.Scalar au) || // 1 astronomical unit (m)
            !L.Scalar.TryParse("1e-9", out L.Scalar nm))             // 1 nm
        {
            return;
        }

        // Adding 1 nm to 1 astronomical unit does not lose it
        if (L.Scalar.TryAdd(au, nm, out L.Scalar sum) &&
            L.Scalar.TrySubtract(sum, au, out L.Scalar back))
        {
            Debug.Log(back == nm); // True
        }

        // An operation that goes out of range returns false
        Debug.Log(L.Scalar.TryAdd(L.Scalar.MaxValue, L.Scalar.One, out _)); // False

        // You cannot divide by 0
        Debug.Log(L.Scalar.TryDivide(au, L.Scalar.Zero, out _)); // False

        // Math helpers
        if (L.Math.TryAbs(nm, out L.Scalar abs))
        {
            Debug.Log(abs == nm); // True
        }
    }
}
```

### Conversion to and from float and double

| Conversion | Method | When it fails |
| --- | --- | --- |
| `float` → `Scalar` | `Scalar.TryFromFloat` | NaN, infinity, out of range |
| `double` → `Scalar` | `Scalar.TryFromDouble` | NaN, infinity, out of range |
| string → `Scalar` | `Scalar.TryParse` | Wrong format, out of range |
| `Scalar` → `float` | `Scalar.TryToFloat` | (The range fits in a `float`. The significant digits are rounded to 24 binary digits) |
| `Scalar` → `double` | `Scalar.TryToDouble` | (The significant digits are rounded to 53 binary digits) |

Before converting to `float`, think about whether the value is safe to convert. If you turn a huge position into a `float`, small differences disappear. The rule is to find the difference first and convert afterwards ([Working with logical and render coordinates](logical-and-render-coordinates.md#do-not-convert-to-float-early)).

### Show in the Inspector

To keep a `Scalar` in a `MonoBehaviour` field, use `Omni.Logical.ScalarField`. It is a container that supports Unity serialization, and it has implicit conversions to and from `Scalar`.

```csharp
using UnityEngine;
using L = Omni.Logical;

public sealed class OrbitRadius : MonoBehaviour
{
    [SerializeField] private L.ScalarField m_Radius = L.ScalarField.FromString("149597870700");

    public L.Scalar Radius => m_Radius; // Implicit conversion
}
```

## Notes

- **`Scalar` is a struct, and its only operators are comparisons.** You cannot write `a + b`. If the code does not compile, rewrite it with `TryAdd` or similar.
- **Do not ignore failure.** If you use the `out` value without checking the return value of a `Try` method, you will be using `Zero`.
- **After you rewrite values on an `Omni.Logical.Transform`, call `SyncUnityTransform()`.** If you do not, Unity's `Transform` stays out of date.
- **When the world values cannot be represented as a `float`, for example when they exceed $10^{18}$ m, `SyncUnityTransform()` writes values that are not the source of truth (such as placeholders) to Unity's `Transform`.** You can check this state with `IsPoseNeutralizedForFiniteProxy` and `IsUnityTransformPlaceholder`.
- **Do not put it on the same GameObject as a non-kinematic `Rigidbody` or a `CharacterController`.** Both would write the Transform and would conflict ([Working with physics](physics.md)).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The dedicated entry point, and why parents are added first | `Assets/Omni/Core/Runtime/Logical/Transform.cs` | `AddTo`, `AttachTransformToAncestors` |
| Reading and writing positions | `Assets/Omni/Core/Runtime/Logical/Transform.cs` | `TryGetWorld`, `SetWorld`, `TranslateWorld`, `SyncUnityTransform` |
| Positions and differences | `Assets/Omni/Core/Runtime/Logical/Position3.cs` | `TryDifference`, `TryAdd`, `TryToFloat3` |
| `Scalar` operations and conversions | `Assets/Omni/Core/Runtime/Logical/Scalar.cs` | `TryAdd`, `TryMultiply`, `TryDivide`, `TryParse`, `TryFromFloat`, `TryToFloat` |
| `Math` helpers | `Assets/Omni/Core/Runtime/Logical/Math.cs` | `TryAbs`, `Min`, `Max` |
| The rule for adding from code | `AGENTS.md` | "When adding a LogicalTransform from code" |

## Related

- [Logical Transform (API reference)](../APIReference/CSharp/Runtime/components/logical-transform.md)
- [Scalar (API reference)](../APIReference/CSharp/Runtime/logical/scalar.md)
- [Position3](../APIReference/CSharp/Runtime/logical/position3.md), [Vector3](../APIReference/CSharp/Runtime/logical/vector3.md), [Math](../APIReference/CSharp/Runtime/logical/math.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Working with logical and render coordinates](logical-and-render-coordinates.md)
- [Control Omni from C#](csharp-control.md)
