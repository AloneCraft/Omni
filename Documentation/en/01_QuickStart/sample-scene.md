---
id: quickstart.sample-scene
status: draft
description: Open the Quick Start sample and check what is in the Scene, in the standard rendering state.
translationOf: 726e31311500431f
---
# Open the sample scene

Open `QuickStart.unity`, the Quick Start Scene that you imported. This Scene is saved in the standard rendering state. You will switch it to logarithmic rendering on the next page, so first look at the screen before the switch.

## Locate QuickStart and Bodies in the Hierarchy

In the Hierarchy, click the arrow next to `Bodies` to reveal the four sample spheres.

![The initial QuickStart Hierarchy with the four sample spheres listed under Bodies.](../../Shared/Images/quickstart-hierarchy.png)

## Prerequisites

- In [Install](install.md), you installed `Omni`, and imported `Quick Start`.
- The project uses URP.

## Steps

1. In the Project window, open `Assets/Samples/Omni/<version>/Quick Start`.
2. Double-click `QuickStart.unity` to open it.
3. Check that the Hierarchy has `Main Camera`, `Directional Light` and `Bodies`.
4. Expand `Bodies`, and check that it contains four spheres.
5. Check that a guide box from Omni appears at the lower left of the Scene View. The box has the buttons "Show me the Omni overlay" and "Dismiss".

You will use the guide box on the next page, [Open the Omni Manager](omni-manager.md).

## What is in the Scene

The spheres under `Bodies` are all placed in the same direction, in front of the Camera (the +Z direction). The Camera is at the origin.

| Object | Distance | Sphere diameter |
| --- | ---: | ---: |
| `Sphere 10 m` | 10 m | 2 m |
| `Hill 10 km` | 10 km | 2 km |
| `Moon-sized 1 million km` | 1 million km | 200,000 km |
| `Star-sized 1 light year` | 1 light year (about 9.46 × 10^15 m) | About 1.89 × 10^15 m |

Every sphere has a diameter of 0.2 times its distance, so all four look the same size from the Camera. The names "Moon-sized" and "Star-sized" do not mean the real size of the Moon or a star (the Moon is about 3,474 km across).

- The sphere Materials are in the `Materials` folder of the Quick Start.
- The spheres have `Omni/Logical Transform`. Their positions and sizes are stored exactly as fixed-point values. The Unity Transform is a finite display copy (proxy).
- `Main Camera` has a `RadialCamera`. In the saved state, it is disabled.

## Standard rendering view

In the standard rendering state, distant bodies are not drawn correctly. This is because their positions are far beyond the range that a Renderer drawing in single precision can hold.

This screen is the "before" state of the switch on the next page. Comparing it with the screen after the switch shows what Omni does.

## If something goes wrong

- If the guide box does not appear, check that you opened `QuickStart.unity` from the folder you imported. The guide does not appear in a copied Scene.
- If nothing appears on screen, see [Troubleshooting](../Support/Troubleshooting/index.md). The demos and the Quick Start are distributed in the standard rendering state, so you may need to switch to logarithmic rendering.

## Related

- [Open the Omni Manager](omni-manager.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [How Omni differs from standard Unity rendering](../00_Overview/standard-vs-omni.md)
