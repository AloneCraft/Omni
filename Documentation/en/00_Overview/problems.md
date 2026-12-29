---
id: overview.problems
status: draft
description: "This page explains, without equations, the two problems that happen in standard Unity: positions get coarse far from the origin, and near and far objects cannot be drawn together. It also explains how Omni solves each one."
translationOf: f8a5ce57a6dedf97
---
# The problems Omni solves

When you build a large world with standard Unity, two problems occur. Omni solves each one in a different way.

| Problem | What happens | How Omni solves it |
| --- | --- | --- |
| 1. Position precision | Far from the origin, objects shake and their shapes break up | The source of truth for positions is held in high-digit Logical coordinates |
| 2. Range of distances that can be drawn | When you draw near and far objects together, depth order breaks | The distance from your eye is compressed logarithmically when drawing (Radial) |

## Problem 1: Positions get coarse as you move away

The Unity Transform stores positions as `float`. A `float` is a number with about 7 significant digits.

Think of a calculator that shows only 8 digits. `1.2345678` shows 7 digits after the decimal point. `12345678` cannot show anything after the decimal point. Positions work the same way. The farther you are from the origin, the wider the **gap between positions that can be represented**.

| Distance from the origin | Gap between representable positions (approximate) |
| --- | ---: |
| About 6.4 million m (about the radius of the Earth) | 0.5 m |
| About 150 million km (from the Earth to the Sun) | About 16 km |

Movements smaller than the gap are not reflected in the position. As a result, the following can happen.

- An object that should stand still shakes.
- Shadows slowly shift.
- Two surfaces flicker alternately.

## Problem 2: Near and far objects cannot be drawn together

The GPU writes the distance of each point on the screen from the camera into a record called the **depth buffer**. The precision of this record is limited.

A camera has a near edge (Near) and a far edge (Far) of the range it draws. With perspective projection and D24, moving Near closer to the eye increases the minimum separation resolved at a distance. D32 floating point distributes precision differently when near maps to 1 and far to 0 (reversed Z). When you want to draw a small object close by and a large object far away at the same time, this ratio becomes very large.

![Two distance axes with Far fixed at 10 m and Near set to 1 m or 0.1 m. Equal depth-value intervals span wider distances farther from the eye.](../../Shared/Diagrams/near-far-ratio.svg)

The marks divide the stored depth range into five equal intervals. Compare how many metres each gap covers. [Try D24 and D32](../05_TechnicalReference/depth.md) to compare two surfaces and inspect the recorded GPU results.

Standard Unity can avoid this to some extent by making Near larger or by stacking several cameras. However, stacked cameras can show mismatched shadows or transparency at their seams.

## How Omni solves it

### Positions are held in Logical coordinates

Omni holds the **source of truth** for position, rotation, and size in Logical coordinates (Omni.Logical.Transform). Positions are 192-bit fixed point, so the precision is the same everywhere. The Unity Transform becomes a proxy (a display copy), converted to finite values for display.

The range and precision of positions are described in [Huge and tiny scales in one scene](scale-coexistence.md).

### Distances are compressed logarithmically when drawing

When drawing, Omni compresses each object according to its distance from your eye. Near objects keep their shape almost unchanged, and farther objects are compressed more strongly. The direction is not changed, so positions on screen do not change. This is why one camera can draw everything from a proton to a galaxy while Far divided by Near stays small.

[Radial logarithmic rendering, intuitively](radial-log-rendering.md) explains how it works.

## Problems Omni does not solve

Omni solves these problems through the way it draws and the way it stores positions. Unity's physics engine (PhysX) still works in the `float` world as before. Integration with physics is under verification in 0.1. Other limits are described in [Limitations](limitations.md).

## Related

- [What is Omni](index.md)
- [How Omni differs from standard Unity rendering](standard-vs-omni.md)
- [Radial logarithmic rendering, intuitively](radial-log-rendering.md)
- [Technical reference: how numbers are represented](../05_TechnicalReference/logical-numbers.md)
