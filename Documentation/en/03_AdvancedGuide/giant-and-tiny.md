---
id: advanced.giant-and-tiny
status: draft
description: Steps for showing a 30 nm object and a 1 m object on the same screen. It explains, with the mapping formula and the values of a verification Scene, why you make the logical near small and raise the View Scale.
translationOf: 4426482dcd81e1c6
---
# Mix giant and tiny objects

What is feasible: **Core only (core)**. You can try the steps on this page with only the features of the Omni core package.

You show a 1 m sphere nearby and, above it, a 30 nm shape (one 30,000th of 1 mm) on the same screen. By making the logical near small and raising the View Scale, Omni draws objects this different in size with one camera.

## What you will build

A very small sphere is visible near the top of the screen and a 1 m sphere near the bottom. You can see the shapes of both.

The two discs have different camera distances, so their apparent sizes alone do not give their physical size ratio. Locate both before comparing render modes.

![The two spheres in the verification capture](../../Shared/Images/nanometres-metres.webp)

The values on this page are taken from Omni's verification Scenes `Scale_NanometresAndMetres` and `Scale_MillimetresAndMetres` (under `Assets/Developer/Verification/Core/Examples` in the development project). These Scenes are for verification, to compare standard rendering and logarithmic rendering side by side.

## Prerequisites

- The Omni core is installed ([Install](../01_QuickStart/install.md)).
- You can switch to Logarithmic Rendering ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)).

## Steps

### 1. Place two spheres

1. Create a new Scene.
2. Create two Spheres (3D Object). Add `Omni/Logical Transform` to each.
3. Set the first one (named `Tiny`) and the second to the values below. The Scale of `2.98023223876953125e-8` is 2⁻²⁵ m (about 30 nm).

   | Item | Tiny | Big |
   | --- | --- | --- |
   | Position | (0, 2.9640569e-8, 4.2331123e-8) | (0, -1.9788384, 2.8260744) |
   | Scale | (2.98023223876953125e-8, 2.98023223876953125e-8, 2.98023223876953125e-8) | (1, 1, 1) |

4. Give the two Spheres URP Lit Materials of different colors.

The Logical Transform fields accept numbers in scientific notation (`2.98e-8`). They do not accept expressions.

### 2. Place the camera

1. Create a Camera and add `Omni/Logical Transform`. Set the position to (0, 0, 0), the rotation to none, and the Field of View to 120.
2. Leave the Camera's Near at 0.3.
3. Switch to Logarithmic Rendering ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)). `RadialCamera` is added to the Camera.
4. Set the Near Clip of `RadialCamera` to `1e-9` (1 nm) and the Far Clip to `50`.

When you set it in code, you can also decide the View Scale directly.

```csharp
using Omni;
using UnityEngine;

Camera camera = Camera.main;
RadialCamera radial = RadialCamera.GetOrAdd(camera);
radial.nearClip = Omni.Logical.ScalarField.FromString("1e-9");
radial.farClip = Omni.Logical.ScalarField.FromString("50");
float log2M = radial.EffectiveLog2ViewScale; // log2(0.3 ÷ 1e-9) ≈ 28.2
```

### 3. Look at it

1. Look at the Scene View and the Game View.
2. You see `Tiny` above and `Big` below.

To try a more familiar pair of sizes (about 1 mm and 1 m), use the values of the verification Scene `Scale_MillimetresAndMetres`. The small sphere has a diameter of 2⁻¹⁰ m (about 0.98 mm) and its center is about 1.7 mm away. The logical near is 0.1 mm (`1e-4`) and the logical far is 12 m.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Logical near | 1 nm (`1e-9`) | The logical near decides how many meters in logical space the Camera's near plane stands for. Make it smaller than the closest distance of what you want to see (about 52 nm) |
| View Scale M | Camera near ÷ logical near (0.3 ÷ 10⁻⁹ = 3×10⁸) | Raising M brings the distance at which the logarithmic bend starts closer, to about 1/M (about 3.3 nm) in logical terms |
| Logical far | 50 m | Draws beyond the 1 m object. Things beyond the far are not drawn |
| Field of View | 120 degrees | Two objects far apart, one above and one below, fit on the same screen |
| Camera near | 0.3 | Left at the default. M is decided by the ratio of this near to the logical near |

### Check with the mapping formula

An object at distance $d$ (logical, m) is drawn at the render-space distance $F(d) = \log_2(1 + d\,M)$ ([Definition of the mapping](../05_TechnicalReference/radial-mapping.md)). With $M = 3 \times 10^8$, the centers of the two spheres map to the following.

| Object | Logical distance $d$ | $d\,M$ | Render distance $F(d)$ |
| --- | ---: | ---: | ---: |
| Tiny | about 5.2×10⁻⁸ m | about 15.5 | about 4.0 |
| Big | about 3.45 m | about 1.03×10⁹ | about 29.9 |

The logical distances differ by about 67 million times, but the render distances fit within a difference of about 7 times. This is why both objects fall within the draw range of one camera.

If M stays small, the bend distance $1/M$ becomes larger than the distance to Tiny (about 5×10⁻⁸ m), and Tiny falls in the nearby range of uniform magnification. Objects closer than the logical near are cut at the near plane.

## Results

- The two spheres are visible on the same screen. The description in the verification Scene also states that both the upper and lower ones are visible.

## Notes

- To make giant and tiny objects coexist, have the Logical Transform hold position and scale in Logical coordinates. Values put into the Unity Transform are floats, so a size of 30 nm cannot be represented.
- An object made a child of a standard Transform does not have the precision described here. For how to build the hierarchy, see [Build a large world](large-world.md).
- Making the logical near small changes the draw range of nearby objects. Objects closer than the logical near may remain, near the center of the screen, in front of the near plane (the center under-clip). Converted URP Lit and similar shaders clip at the logical near per pixel, so nothing remains with them. Details are in [View Scale, near and far](../05_TechnicalReference/view-scale-and-clipping.md).
- Support for lighting such as shadows, reflections and Light Probes differs by Scene. See [Lighting](../02_UserGuide/lighting.md).
- The values are examples taken from the verification Scene. Measured performance and rendering quality figures are not listed.

## Related

- [Tutorials and what is feasible today](index.md)
- [Compare the sizes of stars](star-size-comparison.md)
- [Build a large world](large-world.md)
- [The Radial mapping and View Scale](../05_TechnicalReference/radial-mapping.md)
- [Camera](../02_UserGuide/camera.md)
- [Coexistence of huge and tiny spaces (product overview)](../00_Overview/scale-coexistence.md)
