---
id: overview.demos
status: draft
description: This page introduces the demos included with Omni (EarthToMoon, SolarSystem, CosmicScale, CosmicHierarchy, CosmicEvents) and the experimental demos. It explains what you can see, which package each one is in, and where to start.
translationOf: f550d0beb650c99e
---
# Demo scenes

Omni includes **demos** that you can try before you buy. There are five public demo Scenes. You can see for yourself the range from a proton to the universe, the solar system, and the trip from the Earth to the Moon.

## Installation and first steps

The demos are large, so they are distributed as a separate Unity project, `Omni.Demo-<version>.zip`, not as part of the Omni package.

1. Extract the zip and open it as a project in Unity Hub. The Unity version is the development and test version listed in [Requirements](requirements.md).
2. The Omni package is included in the project. You do not need to install it through the Package Manager.
3. The demo Scenes are in `Assets/Samples/Omni/<version>/Demos`.

The demos are distributed in the **standard rendering state**. This lets you try the steps for switching from standard to logarithmic rendering in the demo. When you open a Scene, guidance appears in the Scene View.

1. Open the Omni Manager from the Omni Overlay in the Scene View.
2. Under "Desired rendering mode" at the top, select "Logarithmic Rendering", and press "Review changes".
3. Check the targets, and press "Apply Logarithmic Rendering".
4. To go back, select "Standard Rendering" and apply it using the same steps.

If you open a Scene before switching, you may see nothing on screen. This is not a bug. While a Material is still standard, Omni hides the object ([Common symptoms](../Support/Troubleshooting/not-visible.md)).

Start Play before you operate the demo. If you do not press Play, keyboard input does not reach the demo.

## Public demos

### EarthToMoon

![A scene on the way to geostationary orbit. The blue Earth is a sphere in black space, with a wall of a facility at the upper right and a thin line running toward the Earth.](../../Shared/Images/demo-earth-to-moon.png)

A demo where you can check a huge coordinate, movement between celestial bodies, and fine detail on the Moon's surface together.

- Location: `Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity` (in the demo project, under the `Demos` folder where it was imported).

### SolarSystem

![The Sun fills the screen. A list of bodies is on the left, time and playback controls are at the bottom, and display and control buttons are at the upper right.](../../Shared/Images/demo-solar-system.png)

You can look around 32 celestial bodies in their real sizes, distances, and times (1900 to 2050): the Sun, 8 planets, the Moon and 19 satellites, Ceres, Pluto, and Charon.

- Click to select a body, drag to orbit, and use the wheel to zoom.
- It includes lighting that shows eclipses of the Sun and the Moon and the shadow of Saturn's rings. It has an information panel that can display in Japanese or English.
- Press "Open Celestial Catalog" from the Scene View guidance to search for Saturn and other bodies and move to them.
- Images such as the Earth are read from `Demos/Shared`, which is common to the demos. When you copy the demo to another project, copy `Shared` too.

### CosmicScale

![A scene viewing an iron atom. A scale from protons to the universe is at the top, and a top-down diagram of the space seen from the camera is at the bottom.](../../Shared/Images/demo-cosmic-scale.png)

A demo in which the camera keeps moving almost straight backward, from a proton to the observable universe, to show the differences in size between celestial bodies. It shows at a glance what Omni makes possible.

- It lines up, at their real sizes, a proton, an atom, a cell, a familiar sphere, a neutron star, the Moon, the Earth, the Sun, a giant star, a black hole, a galaxy, and the observable universe.
- It plays automatically, and returns to the beginning after reaching the end. Press Space to pause, ← and → to move to the previous or next body, and Home to start over.
- Bodies beyond Jupiter are drawn with Shaders, not images.

### CosmicHierarchy

![A scene showing the orbits of the Earth and the Moon. A nested list of levels is on the left, with an explanation and a time scale at the bottom.](../../Shared/Images/demo-cosmic-hierarchy.png)

The second Scene of CosmicScale. The Moon orbits the Earth, the Earth orbits the Sun, the Sun orbits the centre of the galaxy, galaxies belong to groups, and groups belong to superclusters. It shows this nested structure of the universe in a 3D space with actual arrangements. It uses published values for positions and coordinate systems, and fills in unknown parts with estimates that the screen labels.

### CosmicEvents

![A pulsar scene. Purple beams extend to the left and right of a white star, which is surrounded by magnetic field lines.](../../Shared/Images/demo-cosmic-events.png)

The third Scene of CosmicScale. It plays, one after another, sudden events in the universe, from short ones (millisecond pulsars) to long ones (galaxy collisions lasting hundreds of millions of years). The seek bar at the bottom of the screen lets you jump to any part.

## Experimental demos

Experimental demos are examples of mechanisms that show logarithmic rendering effectively. **They are not officially supported.** Their behaviour and structure may change without notice.

| Demo | What you see | Package it is in |
| --- | --- | --- |
| VoidMegastructure | A huge void structure, connected from a 10 km distant view down to a 0.5 m missing piece | Omni Experimental |
| VoidDebris | Cuts out part of the megastructure and throws tens of thousands of blocks in front of you | Omni Experimental |
| DOTS Radial (for research) | Tests the path to draw DOTS objects with logarithmic rendering | Omni Experimental |

The VoidDebris and DOTS demos need Unity packages such as Entities. If they are not installed, this part is not compiled and simply does not run. For how to install, see [Experimental features](../02_UserGuide/experimental-features.md).

## Which package each one is in

| Demo | Package |
| --- | --- |
| EarthToMoon, SolarSystem, CosmicScale, CosmicHierarchy, CosmicEvents | Omni Demo (zip) |
| VoidMegastructure, VoidDebris, DOTS Radial | Omni Experimental (Samples tab in the Package Manager) |
| Quick Start (a small example) | Omni Samples |

The demo project also includes a Moon Scene. It is not counted as one of the public demos.

For the detailed structure of the packages, see [What is in the box](packages.md). The demos are distributed under a non-commercial license. Read the document included with the demo for the full license text.

## Related

- [What is in the box](packages.md)
- [Requirements](requirements.md)
- [Use cases](use-cases.md)
- [Quick Start](../01_QuickStart/index.md)
