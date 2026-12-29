---
id: advanced.astronomical-distances
status: draft
description: How to handle distances in light years and astronomical units accurately in the Inspector and in code. Using the Quick Start Scene as a base, it explains the number forms that the Logical Transform fields accept, the fields that accept expressions, how to build and compute with Scalar, and what to watch out for so that nothing is reduced to float.
translationOf: c896050aa17ab267
---
# Work with astronomical distances

What is feasible: **Core only (core)**. You can try the steps on this page with only the features of the Omni core package.

Omni keeps positions and sizes as 192-bit fixed-point numbers (Logical coordinates). It can place 1 light year (about 9.46×10¹⁵ m) and the size of the observable universe (about 10²⁷ m) without losing precision. This page explains how to enter such distances in the Inspector and in code.

## What you will build

In the Quick Start Scene, you replace the position of the star 1 light year away with a distance you choose. Even when you change the position, the nearby 10 m sphere looks the same as before.

Follow the scale from the nearby sphere to the star. Enter the physical distance in the Scene, even though the rendered distance is compressed.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-ruler/index.html" title="Find 10 metres and one light-year on the same ruler" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/radial-ruler/index.html)

## Prerequisites

- The Omni core and the Quick Start sample are installed ([Install](../01_QuickStart/install.md)). Import the sample from `In Project > Omni > Samples` in the Package Manager.
- The Quick Start Scene (`QuickStart.unity`) has been switched to Logarithmic Rendering ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)).

## Range that can be handled

| Item | Value |
| --- | --- |
| Format | 192-bit fixed point (95 bits for the integer part, 96 bits for the fractional part) |
| Range | ±3.96×10²⁸ m |
| Resolution | 2⁻⁹⁶ m (about 1.26×10⁻²⁹ m) |
| Change by settings | None |

Rotation uses a different format (128 bits).

## Units of distance

The only unit of length in Omni is the meter. You cannot write units such as light years or astronomical units in a field. Convert the following values to meters and enter them.

| Unit | Value in meters |
| --- | ---: |
| 1 astronomical unit (au) | 149,597,870,700 |
| 1 light year (ly) | 9,460,730,472,580,800 |
| 1 parsec (pc) | about 3.0857×10¹⁶ |

1 au and 1 ly are values fixed by definition.

## Steps

### 1. Enter a distance in the Inspector

1. In the Quick Start Scene, select `Star-sized 1 light year` under `Bodies`. This sphere has a Position Z of 9,460,730,472,580,800 m (1 light year) and a Scale 0.2 times that.
2. In the `Logical Transform` in the Inspector, set the Z of Position to `40113497203742592`. That is 4.24 light years (about 4.0113×10¹⁶ m).
3. The sphere is now farther away than before.

The Position and Scale fields of the Logical Transform accept only decimal numbers or scientific notation (`4.0113497e16`). You cannot write expressions (`4.24 * 9460730472580800`) or units. Input that cannot be parsed is ignored without any message, and the original value stays.

### 2. Use a field that accepts expressions

The fields of `Omni.Logical.ScalarField` accept expressions. One example is the Far Clip of the camera's `RadialCamera`.

1. Enter `100 * 9460730472580800` in the Far Clip of the camera's `RadialCamera` (100 light years).
2. If the expression is correct, the evaluated value goes in. If it is not, an error appears on the field and the original value stays.

What you can use in an expression is as follows.

| Kind | How to write it |
| --- | --- |
| Operators | `+`, `-`, `*`, `/`, `^` (power), `( )` |
| Constants | `pi`, `tau`, `e`, `phi`, `sqrt2` |
| Functions | `abs`, `sqrt`, `floor`, `ceil` (`ceiling`), `round`, `min`, `max`, `clamp`, `lerp` |

Numbers are decimal or scientific notation. You cannot write units. If the expression is too long (up to 4,096 characters) or the result is out of range, no value is entered.

### 3. Place a distance in code

`Scalar.TryParse` reads a decimal string into a `Scalar` without going through floating point. The following example builds a `Scalar` from a number of light years and places a distant star.

```csharp
using Omni.Logical;
using UnityEngine;

public sealed class PlaceStar : MonoBehaviour
{
    // By definition, 1 light year is exactly 9,460,730,472,580,800 m.
    const string LightYearMeters = "9460730472580800";

    [SerializeField] string years = "4.24"; // Light years

    static bool TryLightYears(string years, out Scalar meters)
    {
        meters = Scalar.Zero;
        return Scalar.TryParse(LightYearMeters, out Scalar ly)
            && Scalar.TryParse(years, out Scalar count)
            && Scalar.TryMultiply(count, ly, out meters);
    }

    void Start()
    {
        if (!TryLightYears(years, out Scalar distance))
        {
            Debug.LogError("距離を作れませんでした: " + years);
            return;
        }

        Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(gameObject);
        logical.LocalPosition = new Omni.Logical.Vector3(Scalar.Zero, Scalar.Zero, distance);
        logical.SyncUnityTransform();
    }
}
```

- Calculations that start with `Try`, such as `TryParse` and `TryMultiply`, return `false` when the result is out of range. They do not clamp to the upper limit (saturate). Only fractions finer than the resolution (2⁻⁹⁶ m) are rounded to the nearest even value.
- `TryParse` returns `false` for values that cannot be represented (out of range or an invalid string). A value exactly halfway between binary resolution steps is rounded to the nearest even value.
- Converting a `Scalar` to a string (`ToString`) gives the exact decimal notation, independent of the environment's culture.

### 4. Check that nearby objects do not change

1. Without pressing Play, look at the Scene View.
2. The shape of `Sphere 10 m` and the distant view of `Hill 10 km` look the same as before you changed the position.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Read values directly from a string into `Scalar` | `Scalar.TryParse` | Going through `double` leaves only about 2 m steps at a position of 1 light year. Reading from a decimal string loses no digits |
| Do calculations in the `Try…` form | `TryMultiply` and others | So that an out-of-range result is not silently clamped to the upper limit |
| The Logical Transform fields do not accept expressions | Only decimal and scientific notation | So that input whose type and precision are not fixed does not enter the source of truth for position |
| The `ScalarField` fields accept expressions | Near Clip, Far Clip and others | To enter distances and sizes quickly with multiplication. If it fails, the original value stays |
| Units cannot be written | Meters only | Unit conversion is not corrected implicitly. The caller converts explicitly |

## Results

- A star from 1 light year to a few light years away appears differently in the Scene View and the Game View, by the amount you changed the position.
- The nearby 10 m sphere has the same shape as before.
- When you enter an expression in the Far Clip, the evaluated value goes into the field.

## Notes

- Converting a huge value to `float` loses digits. `Scalar.TryToFloat` and `Vector3.TryToFloat3` are used at the boundary of rendering or the GPU, for display. Do not use them for storing values or for computing position differences.
- The value saved in the Scene is the original `Scalar`. The value shown in the Inspector is not written back from the display value.
- When you add `Omni.Logical.Transform` from code, do not call `AddComponent` directly. Use `Omni.Logical.Transform.AddTo(gameObject)`. If a parent does not have one, it adds them from the root downward without showing a confirmation dialog.
- The limits of rendering distance and numeric limits are in [Numeric and geometric limits](../05_TechnicalReference/limits.md).

## Related

- [Tutorials and what is feasible today](index.md)
- [Compare the sizes of stars](star-size-comparison.md)
- [Build a large world](large-world.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Representation and precision of logical numbers](../05_TechnicalReference/logical-numbers.md)
