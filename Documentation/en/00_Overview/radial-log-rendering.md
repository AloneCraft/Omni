---
id: overview.radial-log-rendering
status: draft
description: This page explains the idea behind logarithmic rendering (Radial) without equations. The direction from your eye is kept, and only the distance is compressed when drawing. You can check this with a ruler diagram and a 3D diagram.
translationOf: a67e971f23bd3cc2
---
# Radial logarithmic rendering, intuitively

Logarithmic rendering (called Radial in the code) is a method that **keeps the direction from your eye and compresses only the distance when drawing**. Near objects keep their shape, and farther objects are compressed more strongly. Because the direction stays the same, the position on screen does not change.

## The idea

If you try to draw a distant object at its real distance, you run into trouble. The distance to the Moon is more than 200 million times your height. If you line them up on the same ruler, a nearby object sits right at the 0 mark on the ruler.

So Omni **squeezes the ruler's marks closer together the farther away they are**.

1. Draw a straight line (a line of sight) from your eye to each point of the object.
2. Along that line, move the object closer to your eye. Move it more the farther away it is.
3. Do not change the direction of the line.

![Dots placed along four straight lines that radiate from the eye position. Filled dots show the true positions, and open dots show the positions after compression. Both sit on the same line. The compressed dots cluster near the eye. The scale is for explanation only.](../../Shared/Diagrams/direction-preserved.svg)

*Filled dots show the true positions, and open dots show the positions after compression. The scale is for explanation only.*

Because the direction stays the same, these things are kept:

- The outline of an object and its position on screen.
- The front-to-back overlap of objects.
- The size of an object as it appears on screen.

Each point moves along the ray from the eye to that point. Even a point at the right edge moves diagonally toward the eye.

## Comparing with a ruler

Place a person's height and the edge of the observable universe on two rulers. The orange ruler is an ordinary ruler where distance is proportional. The blue ruler is Omni's ruler.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-ruler/index.html" title="Lining up everyday objects and the universe on a ruler" loading="lazy" height="620"></iframe>

If the diagram does not appear, [open the ruler diagram on its own](../../Shared/Interactive/radial-ruler/index.html).

On an ordinary ruler, everything except the farthest object sits almost at the 0% position. On Omni's ruler, every object is spaced so that you can tell them apart. Click or drag a ruler to compare where the same distance falls on both. Use "Right end of the ruler" to switch the right end between Mt. Fuji, the Moon, the Sun and the universe.

## Checking in 3D

On the left is the view from your eye, and on the right is the same world seen from outside. Switching the compression on and off does not change the left picture. Only the shape of the world on the right changes.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="Same from the eye, compressed when seen from outside" loading="lazy" height="820"></iframe>

If the diagram does not appear, [open the 3D diagram on its own](../../Shared/Interactive/radial-world-explorer/index.html).

Things you can try in the 3D diagram:

- Drag the picture on the left to look around.
- Drag the picture on the right to change where you look at the compressed world from.
- Choose "Unmapped (standard)" to compare it with standard rendering.
- Compare the true distance with the drawn distance in the table below the pictures.

## Things to note

- **Shapes compress differently along different directions.** Large distant objects become thin in the depth direction, but not flat: a giant sphere becomes a dish whose hollow side faces the eye. When you get close to a very large sphere, such as one the size of Jupiter or Saturn, it can look angular. This is a known limit of Omni ([see the symptoms for rendering and lighting](../Support/Troubleshooting/rendering-and-lighting.md)).
- **The compressed world looks correct only from the position of the eye.** Using an observer camera (Radial Observer Rig), you can view the compressed world from another place.
- **Position calculations are not compressed.** Positions are held in Logical coordinates, and only the drawing step compresses them. Position and size values never become compressed values.

## If you want to know more

The compression formula, the meaning of View Scale, and the inverse calculation are in [Technical reference: definition of the radial mapping](../05_TechnicalReference/radial-mapping.md). That page contains equations.

## Related

- [The problems Omni solves](problems.md)
- [Huge and tiny scales in one scene](scale-coexistence.md)
- [Technical reference: View Scale and Near and Far](../05_TechnicalReference/view-scale-and-clipping.md)
- [Support: Known issues](../Support/KnownIssues/index.md)
