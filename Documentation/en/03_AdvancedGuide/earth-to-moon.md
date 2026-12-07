---
id: advanced.earth-to-moon
status: draft
description: Using the EarthToMoon demo as teaching material, this page explains how to connect the roughly 380,000 km from the Earth to the Moon in one Scene (the Logical Transform hierarchy, the camera's near and far, choosing the speed, and Timeline), while building a small version with the core package only.
translationOf: d4bab741a3e23c8e
---
# Travel from the Earth to the Moon

What is feasible: **Demo as teaching material (demo)**. This page explains how the EarthToMoon demo is built and recreates the idea on a small scale with the Omni core package only. The demo's parts (types named `EarthToMoon`, the atmosphere and clouds, the island terrain, and so on) are specific to the demo and are not public API. Read them as "this is what the demo does".

For the ground of the Earth and the Moon, the demo uses VirtualGeometry and Streaming from the [experimental features](../02_UserGuide/experimental-features.md). Experimental features are not officially supported. The steps on this page use only spheres and draw no ground, so you can try them with the core package only. For how to draw the ground as well, see [Descend continuously from orbit to the surface](orbit-to-surface.md).

## What you will build

You take off from the surface of the Earth, the Earth shrinks as you gain height, and you approach the Moon until it fills the sky. The distance is about 384 million m (384,000 km), and it stays unbroken in one Scene with one camera.

In the captured demo the station wall and the receding Earth share the frame. The walkthrough below isolates the flight using spheres and a camera.

![Earth during the climb to orbit](../../Shared/Images/demo-earth-to-moon.png)

## What the demo does

The demo's Scene (`Assets/Samples/Omni/<version>/Demos/EarthToMoon/EarthToMoon.unity`) is put together as follows.

| Part | How the demo builds it |
| --- | --- |
| Root of the world | A GameObject named `LogicalWorld` has a Logical Transform, and every celestial body and vehicle is its child |
| Celestial bodies | `EarthRoot`, `MoonRoot` and others are children of a Logical Transform, with positions placed in Logical coordinates. The Moon is at the orbit's semi-major axis (about 384 million m) from the center of the Earth |
| Camera | `Main Camera` is also a child of a Logical Transform. The logical near of `RadialCamera` is 0.03 m and the logical far is 1 billion m. The Unity Camera's near is 0.3, so the View Scale is 10 |
| Speed | During the climb, the camera moves smoothly along the logarithm of the altitude (log(altitude + 10)). This keeps the time for the altitude to grow by one order of magnitude roughly the same |
| Script | Played with Timeline. The camera pose reads data baked at 120 Hz (PoseBake) |
| Sun | On the island it is at an elevation of 35 degrees in the morning, and on the lunar surface at 12 degrees. It is a direction chosen for the picture, not taken from an ephemeris |

The main sequence is 360 seconds long and is divided into 11 chapters.

## Prerequisites

- Omni core is installed ([Install](../01_QuickStart/install.md)).
- You can switch the rendering mode to Logarithmic Rendering ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)).
- For an existing project, follow [the demo installation steps](../01_QuickStart/install.md) and import `Omni-Demos-<version>.unitypackage`. To open the complete project instead, use `Omni.Demo-<version>.zip`. Open the Scene and [switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md).

## Steps

From here on, you build the same idea as the demo with two spheres. The numbers are examples.

### 1. Create the Scene and the celestial bodies

1. Create a new Scene and set it up to use URP.
2. Create an empty GameObject and name it `LogicalWorld`. In Add Component, add `Omni/Logical Transform`.
3. Create two Spheres (3D Object) as children of `LogicalWorld`. Name them `Earth` and `Moon`. Add a Logical Transform to the Spheres too. For how to add it, see [Logical Transform](../02_UserGuide/logical-transform.md).
4. Set the Logical Transform of `Earth` and `Moon` to the values below. A Unity Sphere has a diameter of 1, so enter the diameter (m) directly in Scale.

   | Item | Earth | Moon |
   | --- | --- | --- |
   | Position | (0, 0, 0) | (0, 0, 384400000) |
   | Scale | (12742000, 12742000, 12742000) | (3474800, 3474800, 3474800) |

5. Give the two Spheres URP Lit Materials of different colors.

### 2. Place the camera

1. Create an empty GameObject as a child of `LogicalWorld` and name it `Flight Camera`. Add a Camera and `Omni/Logical Transform`, and set the Tag to `MainCamera`.
2. Set the position to (0, 0, 6371100). This is 100 m above the surface of the Earth.
3. Set the Camera's Near to 0.3.
4. Add `RadialCamera` (the Omni Manager adds it), and set Near Clip to 0.03 and Far Clip to 1e9. The Inspector fields accept expressions.
5. Switch to Logarithmic Rendering in the Omni Manager.

### 3. Fly at a speed proportional to the altitude

Add the following script to `Flight Camera`. The altitude grows by 30% every second, so it takes about 50 seconds to go from 100 m to about 384 million m.

```csharp
using Omni.Logical;
using UnityEngine;

public sealed class MoonFlight : MonoBehaviour
{
    const double EarthRadius = 6371000.0;    // Radius of the Earth (m, example)
    const double MoonCenterZ = 384400000.0;  // Position of the center of the Moon (m, approximate)
    const double MoonRadius = 1737400.0;     // Radius of the Moon (m)

    [SerializeField] double riseRate = 0.3;  // How much the altitude grows per second (fraction)

    Omni.Logical.Transform pose;
    double altitude = 100.0;                 // Altitude above the surface (m)

    void Start()
    {
        pose = Omni.Logical.Transform.AddTo(gameObject);
    }

    void Update()
    {
        // Stop 1 km short of the lunar surface.
        double limit = MoonCenterZ - MoonRadius - EarthRadius - 1000.0;
        altitude = System.Math.Min(limit, altitude * (1.0 + riseRate * Time.deltaTime));

        if (!Scalar.TryFromDouble(EarthRadius + altitude, out Scalar z)) return;
        pose.LocalPosition = new Omni.Logical.Vector3(Scalar.Zero, Scalar.Zero, z);
        pose.SyncUnityTransform();
    }
}
```

The camera moves while looking toward +Z (toward the Moon). To look back at the Earth, set the Y of Rotation on `Flight Camera` to 180.

### 4. If you want a script

The demo plays its motion with Timeline, not with a script. If you bake the camera pose and read it on a Timeline track, the same time always gives the same pose, even when you move the playback position. For how to build it, see [Sequencer](../02_UserGuide/sequencer.md) and [Use the Sequencer from code](../04_DeveloperGuide/sequencer-api.md).

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Make every celestial body and vehicle a child of a Logical Transform | Under `LogicalWorld` | The source of truth for position is the Logical coordinates, so even 384 million m is not rounded to a float step. The values of the Unity Transform are only a display copy (proxy) |
| Connect parents and children directly between Logical Transforms | Do not put a plain Transform between them | If you do, that Transform's position drops out of the logical composition and no longer matches the drawn position ([Build a large world](large-world.md)) |
| Logical near | 0.03 m (demo) | Camera near ÷ logical near is the View Scale. Things closer than 0.03 m are drawn at an almost uniform magnification, and far things shrink logarithmically ([Definition of the mapping](../05_TechnicalReference/radial-mapping.md)) |
| Logical far | 1 billion m (demo) | Draws farther than the distance to the Moon (about 384 million m). Things beyond the far are not drawn |
| Speed proportional to altitude | 30% per second | Moving along the logarithm of the altitude makes the Earth appear to shrink at a constant rate. At a constant speed (m/s), the ground level passes in an instant and the approach to the Moon is boring |
| Writing the camera position | Write `LocalPosition`, then call `SyncUnityTransform` | The demo writes in the same order. It updates the proxy so the change reaches rendering |

## Results

- At takeoff, the Earth's Sphere fills the bottom of the screen (this is how it looks when the Y of Rotation is 180. With the camera facing the Moon, the Earth is behind you).
- As you rise, the curvature of the Earth becomes visible, and soon you see all of it.
- The Moon grows from a small circle and fills the screen as you approach. Nothing drops out of the display or shakes on the way.

## Notes

- The steps on this page use a sphere Earth and Moon. They do not include the demo's ocean, clouds, atmosphere, island or lunar surface terrain. These are demo-specific parts, and the ground display is an experimental feature.
- The values are examples. The demo reads the radii and distances of the Earth and the Moon from the celestial catalog.
- Sunlight is not added. If the spheres are dark, add a Directional Light. For how light is handled in Logarithmic Rendering, see [Lighting](../02_UserGuide/lighting.md).
- To add fine ground detail when you approach the Moon, you need the method in [Descend continuously from orbit to the surface](orbit-to-surface.md).
- When you press Play in the Editor, the demo's Scene starts from the starting island. If the Editor is in the background, the motion stops.

## Related

- [Tutorials and what is feasible today](index.md)
- [Descend continuously from orbit to the surface](orbit-to-surface.md)
- [Build a large world](large-world.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Camera](../02_UserGuide/camera.md)
- [About the demos](../00_Overview/demos.md)
