---
id: overview.problems
status: draft
description: "This page explains, without equations, the two problems that happen in standard Unity: positions get coarse far from the origin, and near and far objects cannot be drawn together. It also explains how Omni solves each one."
translationOf: 359ff1b706651c68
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
| --- | --- |
| About 6.4 million m (about the radius of the Earth) | 0.5 m |
| About 150 million km (from the Earth to the Sun) | About 16 km |

Movements smaller than the gap are not reflected in the position. As a result, the following can happen.

- An object that should stand still shakes.
- Shadows slowly shift.
- Two surfaces flicker alternately.

## Problem 2: Near and far objects cannot be drawn together

The GPU writes the distance of each point on the screen from the camera into a record called the **depth buffer**. The precision of this record is limited.

A camera has a near edge (Near) and a far edge (Far) of the range it draws. When Far divided by Near is large, the GPU cannot tell apart distant objects that are in front of one another. When you want to draw a small object close by and a large object far away at the same time, this ratio becomes very large.

![A schematic of the Near and Far of a standard camera. On the left, Far divided by Near is about 10 to the power of 3, and the depth scale covers the whole range. On the right, it is 10 to the power of 9, and the scale is crowded toward the far edge, so the near part is coarse. Schematic only.](../../Shared/Diagrams/near-far-ratio.svg)

*This is a schematic. It shows where the depth record's scale is dense in the range. The actual distribution changes with the settings.*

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
