---
id: advanced.solar-eclipse
status: draft
description: Using the SolarSystem demo as teaching material, this page explains the conditions under which the shadow of a solar eclipse falls with the Sun, the Moon and the Earth at real size and real distance, and how to set the date and time. It also shows how the shadow is computed (the overlap area of the Sun's disk).
translationOf: 013003520a8a8a9b
---
# Recreate a solar eclipse

What is feasible: **Demo as teaching material (demo)**. This page explains how the SolarSystem demo produces the shadow of a solar eclipse, and shows the steps for setting the demo to the date and time of an eclipse. The demo's parts (`SolarSystemShading`, `SolarShadingModel`, `SolarBodyLit` and others) are specific to the demo and are not public API. Read them as "this is what the demo does".

## What you will build

When you set the time to a day when the Sun is hidden by the Moon, the Moon's shadow falls on the disk of the Earth. The center of the shadow is dark (the umbra), with a wide dim area around it (the penumbra).

Align the centres, then change only the Moon’s apparent radius. Total and annular coverage let different amounts of light reach the surface.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=eclipse" title="Move the lunar disc to compare full and partial shadow" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=eclipse)

## What the demo does

The SolarSystem demo (`Assets/Samples/Omni/<version>/Demos/SolarSystem/SolarSystem.unity`) places the Sun, the 8 planets, the Moon and 19 satellites, and 3 dwarf planets (32 bodies in total), plus Saturn's rings, at real size (both distances and radii are measured values), and runs them from the arrangement at an actual date and time.

| Item | How the demo builds it |
| --- | --- |
| World | The 32 bodies and `Main Camera` are placed under `LogicalWorld` (a Logical Transform) whose origin is the center of the Sun |
| Position | Planets are computed from the date and time with JPL's approximate ephemeris (Standish), and the Moon with a trigonometric series. The valid range is the years 1900 to 2050 |
| Clock | The source of truth for the clock is the elapsed time since J2000.0 TT, held as `Omni.Units.Duration`. The conversion from UTC to TT uses a table of leap seconds |
| Light | URP's Directional Light is not used. Every frame, for each receiving body, it computes "the direction of the Sun, the irradiance, the angular radius of the Sun, and the occluding bodies (up to 4)" and passes them to the shader |
| How the shadow is computed | For each pixel, it computes the fraction of the Sun's disk not hidden by the occluding body's disk (the visible fraction) and multiplies it into the diffuse light. The shadows of several occluding bodies are combined by multiplication |
| Brightness | A compressed inverse-square formula (a stylization). At Neptune it is about 0.18 times that at the Earth |

A visible fraction of 1 means everything is visible. 0 means total (everything is hidden). If the occluding body is smaller, it is annular, and partway through the overlap it is the penumbra.

## Prerequisites

- The Omni core is installed.
- For an existing project, follow [the demo installation steps](../01_QuickStart/install.md) and import `Omni-Demos-<version>.unitypackage`. To open the complete project instead, use `Omni.Demo-<version>.zip`. Open the Scene and [switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md).
- It uses experimental features (VirtualGeometry and others) for the ground display and similar things. **Experimental features are not officially supported.** The eclipse shadow calculation itself is done by a demo-specific shader.

## Steps

### 1. Decide the time of an eclipse

The demo's acceptance tests use the following times. They are the times of maximum eclipse, computed from an ephemeris.

| Phenomenon | Time (UTC) | What to look at |
| --- | --- | --- |
| Total solar eclipse | 2027-08-02 10:07 | The Moon's shadow on the Earth |
| Total lunar eclipse | 2028-12-31 16:52 | The Moon inside the Earth's shadow (copper-red) |

### 2. Set the demo's date and time

The demo's HUD has controls to slow down, speed up, stop, reverse and return to the present. There is no field for entering a date and time directly. You decide the starting date and time in one of the following ways.

- Editor: In the Scene's `SolarSystem Director`, enter an ISO 8601 date and time (for example `2027-08-02T09:00:00Z`) in `Epoch Override Utc`.
- Player: Add `solar-epoch=2027-08-02T09:00:00Z` to the launch arguments or to the URL query. The time scale is `solar-timescale=<factor>` (the acceptance tests fix it at 0).

If you do not specify one, the start time is the current UTC. If you set it outside the range (1900 to 2050), it stops at the edge and a warning appears on the HUD.

### 3. Look at it

1. Press Play and select the Earth from the catalog.
2. Pull back until you can see the Earth. The controls are explained at the bottom of the screen.
3. Advance time so that it approaches the time of maximum eclipse (if you lower the time speed, it advances slowly).
4. You can see the shadow on the disk of the Earth. The Moon is also on the same screen.

The demo has no "highlights" button that jumps to a date, time and viewpoint.

## How the shadow is computed

Take the fraction of the Sun's disk (apparent angular radius $r_1$) that is not hidden by the occluding body's disk (angular radius $r_2$) as the visible fraction. Let $\delta$ be the angular distance between the centers of the two disks.

- When $\delta \ge r_1 + r_2$, the visible fraction is 1 (no overlap).
- When $\delta \le r_2 - r_1$, the visible fraction is 0 (total).
- When $\delta \le r_1 - r_2$, the visible fraction is $1 - r_2^2 / r_1^2$ (annular).
- In between, using the overlap area $A$ of the two circles, the visible fraction is $1 - A / (\pi r_1^2)$.

$$
A = r_1^2 \arccos\frac{\delta^2 + r_1^2 - r_2^2}{2\,\delta\,r_1} + r_2^2 \arccos\frac{\delta^2 + r_2^2 - r_1^2}{2\,\delta\,r_2} - \tfrac12\sqrt{(-\delta + r_1 + r_2)(\delta + r_1 - r_2)(\delta - r_1 + r_2)(\delta + r_1 + r_2)}
$$

This is the general formula for the overlap area of two circles. The demo's implementation (`SolarDiscVisibleFraction`) also uses the overlap area of the disks. This page has not confirmed whether the form of the formula is the same as in the demo's implementation.

At real size, the Sun and the Moon both have an apparent radius of about 0.26 degrees and are almost equal (a calculation at the mean distance: the Sun 695,700 km ÷ about 149.6 million km ≈ 0.00465 rad, the Moon 1,737.4 km ÷ 384,400 km ≈ 0.00452 rad). If the Moon is a little closer, the eclipse is total, and if it is a little farther, it is annular. For this reason, unless distances and radii are measured values, the difference between total and annular cannot be reproduced.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Use measured distances and radii | The Sun, the Earth and the Moon | The thickness of the shadow, and whether it is total or annular, are decided by the ratio of apparent sizes |
| Do not leave the light to the URP Light | A demo-specific calculation | In logarithmic rendering, the drawn position (mapped) and the physical position (unmapped) differ. The demo computes the light in coordinates fixed to the body, and does not mix values at the drawn position with physical lighting |
| Compute the shadow per pixel | The visible fraction of the Sun's disk | To draw the change in the density of the penumbra as it is |
| Set the ephemeris range to the years 1900 to 2050 | Stop at the edge | The range in which the accuracy of the planet and satellite ephemerides is guaranteed. Outside the range, no plausible value is made up |

## Results

- At 2027-08-02 10:07 UTC, you see the Moon's shadow (umbra and penumbra) on the Earth. The demo's test checks that at this time there is a point on the Earth where the Sun's visible fraction is below 2%, and that there is no shadow 3 hours earlier.
- At 2028-12-31 16:52 UTC, the Moon enters the Earth's shadow and takes on a reddish tint.

## Notes

- The eclipse shadow is computed by a demo-specific shader (`SolarBodyLit` and others). To take it to your own Scene, you need to build the shader and the component that passes the light information.
- Shadows go as far as solar eclipses, lunar eclipses, satellite shadows (with penumbra), and the shadows of Saturn's rings and body. The thickness of the rings, the blurring of the shadow edge by a planet's atmosphere, and multiple reflections are not drawn.
- The copper-red color of a lunar eclipse is an approximation that expresses, with weights, the light passing through the atmosphere at the edge of the Earth.
- The light intensity is a compressed inverse-square stylization. It is not the actual brightness ratio.
- The time of totality and the position of the shadow are decided by the accuracy of the ephemeris. In the demo's design record, the Moon's position differs from NASA's ephemeris (Horizons) by about 24 km (monthly, 2016 to 2026, measured on 2026-09-26). It has not been confirmed for matching the position of the eclipse path on the ground to observations, so do not use it for that.
- When the time scale is 0, time does not advance.

## Related

- [Tutorials and what is feasible today](index.md)
- [Fly through Saturn's rings](saturn-rings.md)
- [Lighting](../02_UserGuide/lighting.md)
- [The space lighting is evaluated in](../05_TechnicalReference/lighting-space.md)
- [Celestial catalog](../02_UserGuide/celestial-catalog.md)
