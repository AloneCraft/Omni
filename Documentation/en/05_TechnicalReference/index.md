---
id: technical.index
status: draft
description: The conventions of the Technical Reference (symbols, kinds of formulas, how sources are cited) and the list of pages.
translationOf: f48e5563015f8ed5
---
# How to read the technical reference

This chapter describes how Omni works precisely, with formulas and diagrams. It covers the specifications users need; it does not publish every internal implementation detail.

## Conventions

### Symbols

| Symbol | Meaning |
| --- | --- |
| $d$ | Distance from the center of the mapping, in logical space (m) |
| $M$ | View Scale ($\text{Camera near} \div \text{logical near}$) |
| $F(d)$ | Mapped distance (render space, Unity distance units) |
| Unmapped, logical space | The space before the mapping is applied: the true positions and sizes of objects |
| Mapped, render space | The space after the mapping is applied: what the GPU rasterizes |

Unmapped and mapped quantities are always distinguished. A quantity is not written unless the text makes clear which space it belongs to.

### Kinds of formulas

There are two kinds of formulas, distinguished by headings or the surrounding text.

- **Definition formulas**: the mathematical definition, written for readability.
- **Implementation formulas**: the form the implementation actually evaluates. It is the same function as the definition, rearranged so that values neither overflow nor lose digits.

Where a formula is simplified for explanation, it is labelled as such on the spot.

### Sources

Each page ends with a Sources table that names the file and the functions or constants behind each statement. When a page's status is "verified", the commit and method of the check are recorded in the page's source file.

### Numbers

Performance and precision figures are either measured or computed from a formula. Computed values say so, together with their conditions.

## Pages

| Page | Content |
| --- | --- |
| [The radial logarithmic mapping](radial-mapping.md) | The mapping, its inverse, direction preservation, local scale factors |
| [View Scale, near and far](view-scale-and-clipping.md) | How $M$ is determined and how the clip surfaces are handled |
| [Coordinate spaces](coordinate-spaces.md) | Logical space and render space, camera-relative values, mantissa and exponent |
| [Logical numbers and precision](logical-numbers.md) | The fixed-point layout, range and resolution |
| [The rendering pipeline](rendering-pipeline.md) | From per-camera preparation to submission to the GPU |
| [Vertex transform and large triangles](vertex-transform.md) | Properties and limits of mapping at the vertices |
| [Depth buffer and depth precision](depth.md) | Per-pixel depth and depth precision |
| [The space lighting is evaluated in](lighting-space.md) | Which space lighting is computed in |
| [How shadows are handled](shadows.md) | The spaces of shadow casters and receivers |
| [Shader analysis, conversion and injection](shader-conversion.md) | The conversion flow and its guarantees |
| [Picking and selection](picking.md) | How click selection works |
| [The fail-closed policy](fail-closed.md) | The conditions under which Omni stops |
| [Numerical and geometric limits](limits.md) | Supported ranges and limits |
| [Performance characteristics and benchmarks](performance.md) | Added work and measured values |
| [Technical differences from standard Unity rendering](differences-from-urp.md) | The list of differences from the standard |
