---
id: advanced.lod
status: draft
description: Explains, to the extent learned by reading the implementation, at what distance Unity's LODGroup switches in logarithmic rendering. Anything not confirmed on a real device is marked unverified. The experimental VirtualObject is introduced separately.
translationOf: 298439b0792afee0
---
# Work with LOD

What is feasible: **Under verification (verify)**. This page contains only what was learned by reading the implementation. Anything not confirmed on a real device is marked "unverified" and is not claimed to be correct.

There is one thing we want to know. **In logarithmic rendering, at what distance does Unity's LODGroup switch?** Is it the physical distance (unmapped) or the mapped distance?

The conclusion first.

| Item | Status |
| --- | --- |
| LODGroup switching uses the unmapped distance (the logical distance) | **Reading the implementation suggests so. Unverified on a real device** |
| A LODGroup at huge coordinates (outside the safe zone) is given the correct relative distance and size | The implementation exists and there is a unit test. The test was not run in writing this page |
| LODGroup when Scene BRG is active | A Mesh Renderer listed in a `LODGroup` on the same GameObject or one of its ancestors is excluded from automatic Scene BRG registration. Unity's LOD selection and CrossFade work through the regular rendering path. |
| A real-device measurement of the distance at which it switches | **Unverified** (not measured) |

## Distinguish two distances before measuring a transition

Locate one object in both views. The diagram explains the two distances. Measure the actual LODGroup transition with the colour-coded procedure below.

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-world-explorer/index.html" title="Distinguish two distances before measuring a transition" loading="lazy" height="820"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/radial-world-explorer/index.html)

## What the implementation shows

### 1. Omni gives the LODGroup the logical distance and size

For each camera drawn with logarithmic rendering, Omni rewrites the following two values of a LODGroup under a Logical Transform only during drawing. After drawing, it restores the original values.

- Reference point (`localReferencePoint`): to a point that represents the logical relative position as seen from the camera.
- Size (`size`): to the diameter multiplied by the Logical scale (Scale).

Unity does the choosing of the LOD and the smooth transition between LODs (cross fade). Omni does not change the LOD index or the creator's settings.

The value it passes is the relative position from the camera in logical space (unmapped). It is not the mapped position. However, when the distance exceeds 65,536 m, it shrinks the distance and the size by the same ratio so that the square of a float does not overflow. Under perspective projection, shrinking the distance and the size by the same ratio does not change the ratio of the on-screen size, so Unity's LOD thresholds do not change.

### 2. Conditions under which this processing works

It works only for a LODGroup that satisfies all of the following.

- The LODGroup's parent has a Logical Transform.
- That Logical Transform's Unity Transform has been replaced with a display copy. That is, its position is beyond the safe zone (by default 10,000 m from the origin).
- The LODGroup is enabled and the GameObject is active.
- The camera is drawn with logarithmic rendering (RadialCamera is enabled).

### 3. Cases in which it does not work

- **A LODGroup that is not under a Logical Transform.** Omni does nothing. Unity chooses with the values of the Unity Transform.
- **A LODGroup inside the safe zone.** The value of the Unity Transform represents the correct position, so Omni does not rewrite it. Unity chooses with the values of the Unity Transform.

In both cases, the value of the Unity Transform is the unmapped physical position. The mapping is done by the shader when it draws the vertices.

### 4. Trees on Terrain

For Terrain trees (those with a LODGroup), the LODGroup that Omni creates when preparing to draw is subject to the same processing.

### 5. Unit tests

`RadialLodGroupPresentationTests` is written to check the following (not run in writing this page).

- Even at a place 10²¹ m away, the reference point and the size become relative values.
- A size that includes a non-uniform Logical Scale (2, 3 and 4 times) is multiplied by the largest factor (20 becomes 80).
- After drawing, the original reference point, size and cross fade settings are restored.
- The raw values of the Logical position and Scale do not change.

## The switching distance as read from the implementation (hypothesis)

From the implementation above, we set the following as hypotheses. **They have not been confirmed on a real device.**

- LOD switching is decided by the apparent size in unmapped terms. Unity's LOD chooses with the value of the LODGroup's size divided by the distance from the camera and the field of view (the relative height on the screen).
  $$ h \approx \frac{\text{size}}{2\,d\,\tan(\text{fov}/2)} $$
  $d$ is the logical distance, and size is the diameter multiplied by the Logical Scale. When $h$ falls below the LOD threshold (`screenRelativeTransitionHeight`), it moves to the next LOD. When `QualitySettings.lodBias` is set, the distance apparently changes by that amount.
- The mapping does not change the direction from the eye and maps only the distance logarithmically. So the apparent angular size of an object is almost preserved. Choosing the LOD by the unmapped size gives a criterion close to the size on the screen. This point has also not been confirmed on a real device.

## Steps to check (results not obtained)

If you want to check in your own environment, use the following steps. The results of these steps are not listed on this page.

1. Create a GameObject that has a LODGroup. Assign Meshes of different colors (for example red, green and blue spheres) to LOD 0, 1 and 2.
2. Add `Omni/Logical Transform` to the GameObject.
3. Place the first one near the origin (inside the safe zone) and the second 100,000 m or more from the origin (outside the safe zone).
4. Switch to logarithmic rendering ([Switch to logarithmic rendering](../01_QuickStart/switch-to-radial.md)), move the camera closer, and record the distance at which the color changes.
5. Compare with the distance computed with the formula above. If both places switch at the same distance, it agrees with the hypothesis.
6. Check that you get the same result in a Scene that uses Scene BRG (Forward+). Renderers in a `LODGroup` are excluded from Scene BRG, so normal rendering is used in both cases.

## Separately: the experimental VirtualObject

**Experimental features are not officially supported.** The API and behavior can change.

VirtualObject (VO) is an experimental feature that switches the way something is drawn, level by level, according to how many pixels the object occupies on the screen. It is a different mechanism from LODGroup.

- For each level, you decide the pixel size at which it goes up (`enterPixels`). The switching is like a point from far away, the ground as you approach, and rocks as you descend.
- It is decided by pixels, not by distance. The position's source of truth is the Logical coordinates, and the difference from the camera is subtracted in fixed point before converting to double. The mapping does not change the direction, so the order of levels is the same in standard and logarithmic rendering.
- The previous level keeps being drawn until the next level is ready, so nothing disappears at the moment of switching.
- The default for the level's anti-flicker margin (`hysteresis`) is 1.25.
- The entry points of VirtualObject are `VirtualObjectBehaviour`, which builds the list of levels in the Inspector, and `VirtualObjectSelector`, used from code.

How to install and use it is in the VirtualObject section of [Experimental features](../02_UserGuide/experimental-features.md). The VoidMegastructure demo (`Assets/Samples/Omni Experimental/<version>/Void Megastructure and Debris/VoidMegastructure/VoidMegastructure.unity`) uses one VO per cell.

## Why the settings are what they are

| Setting | Value | Why |
| --- | --- | --- |
| Make the LOD input unmapped | Logical relative position and size | Unity's LOD uses the Unity Transform. The Unity Transform loses precision at huge coordinates, so Omni passes relative values |
| Shrink distance and size by the same ratio | When it exceeds 65,536 m | To avoid overflow of the square of a float. The ratio of sizes does not change |
| Do not change LOD indexes or settings | Rewrite only during drawing and restore afterwards | Not to break the creator's LOD settings |

## Results

- This page goes only as far as having **read from the implementation** that LOD switching is done with the unmapped distance.
- There is no measurement on a real device yet. When it is measured, we will update the "unverified" items on this page.

## Notes

- If you do not put the LODGroup under a Logical Transform, Omni does not pass relative values even at huge coordinates. In a large world, put it under a Logical Transform ([Build a large world](large-world.md)).
- 2D (Sprite and so on) is outside the scope of logarithmic rendering.
- DOTS / Entities Graphics objects are outside the scope of Omni 0.1's logarithmic rendering.
- When a Mesh Renderer appears in a `LODGroup` on the same GameObject or one of its ancestors, Scene BRG skips automatic registration. Unity's LOD selection and CrossFade work through the regular rendering path. [Scene BRG (batched drawing)](../02_UserGuide/scene-brg.md)

## Related

- [Tutorials and what is feasible today](index.md)
- [Build a large world](large-world.md)
- [Experimental features](../02_UserGuide/experimental-features.md)
- [Scene BRG (batched drawing)](../02_UserGuide/scene-brg.md)
- [The Radial mapping and View Scale](../05_TechnicalReference/radial-mapping.md)
