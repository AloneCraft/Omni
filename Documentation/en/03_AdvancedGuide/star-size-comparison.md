---
id: advanced.star-size-comparison
status: draft
description: Using the CosmicScale demo as teaching material, this page explains a layout in which real-size stars are lined up sideways from smallest to largest while the camera backs away almost straight behind and shows them one by one, while building a small version with the core package only.
translationOf: 7e89002f45b01ca5
---
# Compare the sizes of stars

What is feasible: **Demo as teaching material (demo)**. This page explains how the CosmicScale demo is built and recreates its central ideas (line things up at real size, move along the logarithm of the distance, match the logical near to the distance) on a small scale with the core package only. The demo's parts (`CosmicCatalog`, `CosmicLayout`, `CosmicShot` and others) are specific to the demo and are not public API. Read them as "this is what the demo does".

## What you will build

The Sun, Pollux, Aldebaran, Deneb, Betelgeuse and Stephenson 2-18 stand in a row sideways, in their real size ratios. The camera starts where one star fills the screen, backs away almost straight behind, and moves on to the next larger star. The difference in size between the stars (about 2,000 times in radius from the Sun to Stephenson 2-18) is visible as it is.

Start with the Sun and Pollux, then choose Betelgeuse on the right. The ratios use the radii adopted by the demo. When the left disc shrinks, the common display scale has changed.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=stars" title="Compare two stars at one scale" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=stars)

## What the demo does

The CosmicScale demo (`Assets/Samples/Omni/<version>/Demos/CosmicScale/CosmicScale.unity`) lines up objects from the proton to the observable universe in order of apparent diameter, smallest first, while the camera keeps backing away. The stellar part is as follows.

| Item | How the demo builds it |
| --- | --- |
| World | Every celestial body and `Main Camera` are placed under `LogicalWorld` (a Logical Transform) whose origin is the center of the Milky Way galaxy. A body's appearance is a unit-diameter sphere and a shader per kind |
| Size | Held as a decimal string and a unit (meters, solar radii and so on), and read into Logical with `Scalar.TryParse` without going through floating point |
| Order of stars | The Sun, Pollux (8.8 solar radii), Aldebaran (44.13), Deneb (203), Betelgeuse (764), Stephenson 2-18 (2,150). For stars whose size estimate has a range, the screen says so |
| Position | Centers are aligned on a horizontal line (Y = 0), placed from the left (-X) in order of size. The spacing between centers is "the sum of the apparent radii + the smaller apparent radius × 0.3" |
| Camera distance | The distance at which the framing radius of one star is 90% of half the height of the main screen. The distance takes the maximum so far and always moves back |
| Motion between steps | The logarithm of the distance is interpolated (so the speed of apparent shrinking is constant). The look-at point moves to the next star in proportion to how much the distance has grown |
| Field of view | Vertical field of view 50 degrees, pitch 7 degrees, yaw 7 degrees |
| Time | 7 seconds per step. It pauses for 3 seconds at the start and 10 seconds at the end, then returns to the start |

The source of each size is recorded with each star (the 2008 paper by Schiller and Przybilla for Deneb, the 2020 paper by Joyce and others for Betelgeuse, and so on).

## Prerequisites

- The Omni core is installed.
- For an existing project, follow [the demo installation steps](../01_QuickStart/install.md) and import `Omni-Demos-<version>.unitypackage`. To open the complete project instead, use `Omni.Demo-<version>.zip`. Open the Scene and [switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md).
- The steps on this page use only spheres and core features. They do not include the demo's stellar shaders (limb glow, convection, flares).

## Steps

### 1. Line up the stars at real size

1. Add the following script to an empty GameObject. It creates a sphere for each star, and puts the diameter (m) in the Scale of the Logical Transform and the center position in Position.
2. Give the spheres a URP Lit Material. Switch to Logarithmic Rendering in the Omni Manager.

```csharp
using Omni.Logical;
using UnityEngine;

public sealed class StarLineup : MonoBehaviour
{
    const double SolarRadius = 695700000.0; // Radius of the Sun (m). The IAU 2015 nominal value

    // Name, and radius in units of solar radii.
    static readonly (string name, double radii)[] Stars =
    {
        ("太陽", 1.0), ("ポルックス", 8.8), ("アルデバラン", 44.13),
        ("デネブ", 203.0), ("ベテルギウス", 764.0), ("Stephenson 2-18", 2150.0),
    };

    public static double[] CenterX;  // X of the center of each star (m)
    public static double[] Radius;   // Radius of each star (m)

    void Start()
    {
        int n = Stars.Length;
        CenterX = new double[n];
        Radius = new double[n];

        double x = 0;
        for (int i = 0; i < n; i++)
        {
            Radius[i] = Stars[i].radii * SolarRadius;
            if (i > 0)
            {
                // Spacing to the neighbor: sum of radii + smaller radius × 0.3
                x += Radius[i - 1] + Radius[i] + 0.3 * System.Math.Min(Radius[i - 1], Radius[i]);
            }
            CenterX[i] = x;

            var star = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            star.name = Stars[i].name;
            star.transform.SetParent(transform, false);
            Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(star);

            Scalar.TryFromDouble(CenterX[i], out Scalar px);
            Scalar.TryFromDouble(Radius[i] * 2.0, out Scalar diameter);
            logical.LocalPosition = new Omni.Logical.Vector3(px, Scalar.Zero, Scalar.Zero);
            logical.LocalScale = new Omni.Logical.Vector3(diameter, diameter, diameter);
            logical.SyncUnityTransform();
        }
    }
}
```

Add `Omni/Logical Transform` to the GameObject that has this script (the stars become its children).

### 2. Make the camera back away

Add the following script to the camera (the one that has `Omni/Logical Transform` and `RadialCamera`). It looks at the height of the centers of the stars (Y = 0), from a little way in front (-Z), toward +Z.

```csharp
using Omni;
using Omni.Logical;
using UnityEngine;

public sealed class StarTour : MonoBehaviour
{
    [SerializeField] float secondsPerStar = 7f;

    Omni.Logical.Transform pose;
    RadialCamera radial;
    Camera cam;

    void Start()
    {
        cam = GetComponent<Camera>();
        radial = RadialCamera.GetOrAdd(cam);
        pose = Omni.Logical.Transform.AddTo(gameObject);
    }

    // The distance at which a star of radius r takes up 90% of half the height of the screen.
    double FrameDistance(double r)
    {
        double half = System.Math.Tan(cam.fieldOfView * 0.5 * System.Math.PI / 180.0);
        return r / (0.9 * half);
    }

    void Update()
    {
        if (StarLineup.CenterX == null) return;
        int n = StarLineup.CenterX.Length;

        double u = System.Math.Min(n - 1.0, Time.time / secondsPerStar);
        int i = (int)System.Math.Floor(u);
        int j = System.Math.Min(n - 1, i + 1);
        double f = u - i;
        f = f * f * (3.0 - 2.0 * f);   // Smooth it

        // Interpolate the distance logarithmically (so the speed of apparent shrinking is constant).
        double d0 = FrameDistance(StarLineup.Radius[i]);
        double d1 = FrameDistance(StarLineup.Radius[j]);
        double distance = System.Math.Exp(System.Math.Log(d0) + (System.Math.Log(d1) - System.Math.Log(d0)) * f);
        double x = StarLineup.CenterX[i] + (StarLineup.CenterX[j] - StarLineup.CenterX[i]) * f;

        if (!Scalar.TryFromDouble(x, out Scalar px)) return;
        if (!Scalar.TryFromDouble(-distance, out Scalar pz)) return;
        pose.LocalPosition = new Omni.Logical.Vector3(px, Scalar.Zero, pz);
        pose.SyncUnityTransform();

        // The logical near is 1% of the distance.
        if (Scalar.TryFromDouble(distance * 0.01, out Scalar near)) radial.nearClip = near;
    }
}
```

### 3. Look at it

1. Press Play. The star changes every 7 seconds and the camera backs away.
2. Part of the star behind is visible at the edge of the screen. The demo places objects far enough apart that the object two steps ahead does not enter the screen. The example on this page does not go that far.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Use real sizes | Radius = solar radius × factor | To show the actual ratios without tidying the look. The diameter of Stephenson 2-18 is about 3.0×10¹² m (about 20 au), 2,150 times the Sun |
| Keep positions and sizes in Logical coordinates | `Scalar` | So that the position of a detail a few meters across is kept even at a position of a trillion meters |
| Interpolate the distance logarithmically | `exp(lerp(log d₀, log d₁, f))` | The sizes of the stars differ by a factor of 2,000, so a linear move passes a small star in an instant and shows no motion near a large star |
| Logical near | 1% of the distance | Even when the distance changes by many orders of magnitude from star to star, the closeness relative to the screen stays the same |
| Logical far | Leave it at the default | The default is the upper limit of `Scalar` (about 3.96×10²⁸ m), so no star is cut off by the far |
| Framing distance | radius ÷ (0.9 × tan(field of view ÷ 2)) | The distance at which the star takes up 90% of the height of the screen. The star does not spill out of the screen |

## Results

- The Sun fills the screen, and as the camera backs away, the neighboring Pollux and Aldebaran fill the screen in turn.
- At the Stephenson 2-18 step, the edge of the star spreads across the full height of the screen. The Sun's radius is about 1/2,150 of this star's.

## Notes

- **These are sizes with a range of uncertainty.** The radii of Deneb, Betelgeuse and Stephenson 2-18 have a range of estimates. The demo shows on screen that the estimate has a range. The values on this page are copies of the demo's values and will change with new observations.
- Stars other than the Sun look like plain spheres. The demo draws limb glow, convection and flares with a shader per kind.
- The example that holds numbers as `double` is a simple example whose purpose is comparing star sizes. Alignment that needs Logical precision is computed with `Scalar` as it is.
- The demo also shows the size comparison of the Sun and the planets with the "Size comparison" button of the SolarSystem demo (the Sun and planets, planets and moons, large moons with Mercury and the Earth).

## Related

- [Tutorials and what is feasible today](index.md)
- [Work with astronomical distances](astronomical-distances.md)
- [Mix giant and tiny objects](giant-and-tiny.md)
- [Celestial catalog](../02_UserGuide/celestial-catalog.md)
- [About the demos](../00_Overview/demos.md)
