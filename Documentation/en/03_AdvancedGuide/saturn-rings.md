---
id: advanced.saturn-rings
status: draft
description: Using Saturn in the SolarSystem demo as teaching material, this page explains the four-stage representation, a single ring from far away that turns into grains of ice as you approach, and the idea behind switching between the stages. It also shows how to build the distant ring with the core package only.
translationOf: 6173098b1235f58d
---
# Fly through Saturn's rings

What is feasible: **Demo as teaching material (demo)**. This page explains how Saturn's rings in the SolarSystem demo switch their representation according to distance. The demo's parts (`SaturnRingParticleField`, `SolarSaturnRingRenderer` and others) are specific to the demo and are not public API. Read them as "this is what the demo does".

The demo's near view of the rings is ice rocks drawn with the experimental VirtualGeometry. **Experimental features are not officially supported.** The steps on this page do not build the near-view rocks. What the core package alone can do is the distant "single ring" (step 2 below).

## What you will build

Seen from far away, Saturn's rings are one thin ring. As you approach, the ring turns into a crowd of grains, and right next to the ring plane, ice rocks pass by one after another. No seam is visible where the representation switches.

This is an orbital capture. Use the projected size of one particle in the table below to decide what to look for as you approach. A continuous-looking ring needs individual particle shapes up close.

![Saturn in the SolarSystem demo](../../Shared/Images/saturn-orbit.webp)

## What the demo does

The rings are built from a single "fixed grain field" whose grain positions and sizes are determined independently of the camera. Even at different distances you are looking at the same grains, so position and brightness stay continuous when the representation switches.

| Stage | How it is drawn | Rough distance used |
| --- | --- | --- |
| Far view | A single ring (a translucent sheet). The projected cross-section and the scattering of the grains are averaged and stored in a texture | Grains smaller than 0.3 pixels |
| Middle distance | 2D grains made by the GPU | The apparent diameter of a grain is from 0.3 to 1.5 pixels up to 24 to 40 pixels |
| Nearby | 2D grains made by the CPU (with sphere normals) | A nearby range based on about 512 m |
| Near view | 3D ice rocks (VirtualGeometry, 8 shapes) | The apparent diameter of a grain is larger than 24 to 40 pixels |

Switching is done with continuous weights computed from the on-screen size of the grain (in pixels). The four weights always add up to 1.

- While the apparent diameter is between 0.3 and 1.5 pixels, the weight moves smoothly from the far view to the 2D grains.
- Between 24 and 40 pixels, the weight moves smoothly from the 2D grains to the 3D rocks.
- The 3D rocks are drawn for at most 2,048 grains per camera. The remainder keeps being drawn as 2D grains with the same surface and lighting.

Grain radii are 0.35 to 3 m, with 2 grains per 16 m by 16 m cell. The rings span the A ring to the C ring (radius 74,658 km to 136,780 km), with a grain density for each band. Each grain has its own fixed orientation and spin (1 to 6 degrees per second). The rotation is computed from a reference time, so the CPU and the GPU agree.

## Prerequisites

- The Omni core is installed.
- For an existing project, follow [the demo installation steps](../01_QuickStart/install.md) and import `Omni-Demos-<version>.unitypackage`. To open the complete project instead, use `Omni.Demo-<version>.zip`. Open the Scene and [switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md).
- Drawing the near view of the rings needs the experimental VirtualGeometry. The demo includes it.

## Steps

### 1. See the switching in the demo

1. Open `Assets/Samples/Omni/<version>/Demos/SolarSystem/SolarSystem.unity`.
2. Switch to Logarithmic Rendering in the Omni Manager and press Play.
3. Select Saturn and approach the rings. The controls are explained at the bottom of the screen.
4. Press **F4**. You can see by color which representation is actually contributing (the normal display is the default). The launch argument `-saturn-debug=1` does the same.
   - Red-orange: 3D rocks (VG)
   - Yellow: CPU nearby 2D grains
   - Light blue: GPU middle-distance 2D grains
   - Blue-violet: the far-view ring

The colors are applied to the contribution to the surface that was actually drawn, so the placement and the switching conditions do not change.

### 2. Build the far-view ring with the core package only

The single ring seen from away from Saturn can be made with a thin annulus mesh. The following script creates the ring plane.

```csharp
using UnityEngine;

public static class RingMesh
{
    // An annulus with outer radius 0.5 (diameter 1) and inner radius innerRatio × 0.5. Use it by entering the diameter (m) in the Scale of the Logical Transform.
    public static Mesh Create(float innerRatio, int segments, int rings)
    {
        var vertices = new Vector3[(segments + 1) * (rings + 1)];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[segments * rings * 6];

        for (int r = 0; r <= rings; r++)
        {
            float t = (float)r / rings;
            float radius = Mathf.Lerp(innerRatio, 1f, t) * 0.5f;
            for (int s = 0; s <= segments; s++)
            {
                float angle = 2f * Mathf.PI * s / segments;
                int i = r * (segments + 1) + s;
                vertices[i] = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                uv[i] = new Vector2(t, (float)s / segments);
            }
        }

        int k = 0;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s;
                int b = a + segments + 1;
                triangles[k++] = a; triangles[k++] = b; triangles[k++] = a + 1;
                triangles[k++] = a + 1; triangles[k++] = b; triangles[k++] = b + 1;
            }
        }

        var mesh = new Mesh { name = "Ring" };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
```

1. Create the mesh above with an inner radius ratio of 0.5458 (74,658 km ÷ 136,780 km) and 192 × 48 subdivisions. The CosmicScale demo's far-view ring is also made with 192 subdivisions × 48 in the radial direction.
2. As a child of Saturn's sphere, create a GameObject with a MeshFilter, a MeshRenderer and `Omni/Logical Transform`.
3. Set the Scale of the Logical Transform to the outer diameter of the rings (2 × 136,780,000 = 273,560,000 m).
4. Make the ring's Material from a URP Shader that can be converted to the logarithmic version. How to check is in [Check supported shaders](../01_QuickStart/supported-shaders.md).

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Decide grain positions independently of the camera | A fixed grain field | You see the same grains whether you approach or move away, so positions do not jump when the representation switches |
| Decide switching by size in pixels | 0.3 to 1.5 pixels, 24 to 40 pixels | Deciding by apparent size rather than distance gives the same look in logarithmic and in standard rendering |
| Make the weights add up to 1 | Across the four representations | Brightness and density do not rise or fall in the middle of a switch |
| Subdivide the far-view ring finely | 192 × 48 (the CosmicScale far-view ring) | A single large surface with few triangles breaks coverage and depth under the mapping ([Troubleshooting (rendering and lighting)](../Support/Troubleshooting/rendering-and-lighting.md)) |
| Limit the number of 3D rocks | 2,048 grains per camera | The remainder keeps being drawn as 2D grains with the same surface and lighting, so the draw capacity is not exceeded |

## Results

- From far away, you see a single ring.
- As you approach the rings, grains appear, and closer still you see the shapes of rocks. Brightness does not change suddenly in the middle of a switch.
- When you press F4, the colors change with distance in the order blue-violet, light blue, yellow and red-orange.

## Notes

- The far-view ring you build yourself stays a single ring even when you approach. The parts that switch to grains and rocks are demo-specific and are not included in the steps on this page.
- When you approach the ring plane at a shallow angle, the triangles of the fixed annulus may have no vertex near an observer inside the rings. The demo handles this by moving the same grid, in the nearby range, into a placement of logarithmic radii centered on the observer. When you build your own, add more vertices near the observer.
- Ring shadows and multiple scattering between grains are not fully reproduced. The far view is an approximation that integrates the projected disk at 32 points.
- This page does not list real-time fps figures, because the measurement conditions change with the environment.

## Related

- [Tutorials and what is feasible today](index.md)
- [Compare the sizes of stars](star-size-comparison.md)
- [Recreate a solar eclipse](solar-eclipse.md)
- [Celestial catalog](../02_UserGuide/celestial-catalog.md)
- [Experimental features](../02_UserGuide/experimental-features.md)
