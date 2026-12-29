---
id: quickstart.camera
status: draft
description: Check the RadialCamera Inspector on a Camera, and learn that you only need to set the logical near and logical far values.
translationOf: f87750c323dbb5b0
---
# Set up the camera

A Camera that draws with logarithmic rendering has a `RadialCamera`. You only set two values: logical near and logical far. The Quick Start works with the default values.

## See where the Near you set clips

Before editing the Quick Start scene, move Near in the diagram. The blue line is the Near you set; the dashed line is where clipping actually happens. At the screen centre, drawing starts slightly closer than the value you set. Converted URP Lit and similar shaders clip at the logical near per pixel, so nothing remains with them.

<iframe class="omni-interactive" src="../../Shared/Interactive/view-scale-explorer/index.html" title="See where the Near you set clips" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/view-scale-explorer/index.html)

## What you set

| Item | Meaning | Default |
| --- | --- | --- |
| Near (logical near) | The distance in logical space that the Camera's near clip plane represents, in m. The smaller it is, the more the near area is magnified | The Near of the Camera it is added to (`0.3` by Unity's default) |
| Far (logical far) | The upper limit of the logical distance to draw. Objects farther than this are not drawn | The largest representable value (about 3.96 × 10^28 m), which is effectively unlimited. When Omni Manager adds the component automatically, it is the Far of the original Camera |

- Both values are distances in logical space, before the mapping. The Camera's `Clipping Planes` in Unity are distances in render space, after the mapping, so they are different values.
- The magnification M (View Scale) is decided automatically by `Camera Near Clip Plane ÷ logical near`. There is no field to enter it.
- There is only one mapping formula. There is no setting to choose a curve. The formula is in [Definition of the radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md).

## Steps

### 1. Find the RadialCamera

1. Select `Main Camera` in the Hierarchy.
2. In the Inspector, find the `RadialCamera` component. If the checkbox on the left of the component is on, it is enabled.

[Switching to logarithmic rendering](switch-to-radial.md) adds `RadialCamera` and enables it. To add it by hand, search for `RadialCamera` with `Add Component`. From code, you can use `RadialCamera.GetOrAdd`.

### 2. Read the Inspector

The `RadialCamera` Inspector shows the following from top to bottom.

1. The explanation of the mapping formula (`d' = S × log2(1 + d × M / S)`, `S = 1`).
2. An explanation of how M is decided.
3. `Near` and `Far` under `Clipping Planes`.
4. `Diagnostics` (read-only).

### 3. Set Near and Far

1. In `Clipping Planes`, enter in `Near` the closest distance you want to see in logical space, in m.
2. Enter in `Far` the farthest distance you want to draw, in m.
3. Press Enter to confirm.

You can enter an expression as well as a number in these fields (for example `1e-3`, `10^15` or `2 * pi`). The expression is evaluated, and only the result is saved. If the evaluation fails, an error appears below the field and the original value stays. Units such as `km` cannot be used in these fields. Enter the value in m.

| Example input | Meaning |
| --- | ---: |
| `0.3` | 0.3 m |
| `1e-9` | 1 nm |
| `10^3` | 1 km |
| `9460730472580800` | 1 light year |

In the Quick Start, use the defaults without changing them.

### 4. Check the values in Diagnostics

`Diagnostics` shows `View Scale (M)`, `Camera Near Clip`, `Logical Near Clip`, `Logical Distance Where Compression Starts (S / M)`, and so on.

For example, when the Camera's near clip plane is `0.1` and the logical near is `0.3`, M is about `0.33`. Compression starts at a logical distance of about `S / M = 3 m`.

## If something goes wrong

- If you see `Far must be larger than Near.`, make `Far` larger than `Near`. The range to draw is empty.
- A warning also appears if `Near` or `Far` is 0 or less. Use positive values.
- If objects seem to be clipped closer than the distance you set, check `Camera Near Clip` and `Logical Near Clip` in `Diagnostics`. With perspective projection, the logical near plane cannot be represented by one hardware plane, so a small part of an object nearer than the near value can remain at the center of the screen (`Center Under-clip`). Converted URP Lit and similar shaders clip at the logical near per pixel, so nothing remains with them. The amount is shown in `Diagnostics`.

## Related

- [Place objects](place-objects.md)
- [Camera management](../02_UserGuide/camera.md)
- [View Scale and near and far](../05_TechnicalReference/view-scale-and-clipping.md)
- [RadialCamera (API)](../APIReference/CSharp/Runtime/components/radial-camera.md)
