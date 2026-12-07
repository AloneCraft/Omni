---
id: guide.soft-particles
status: draft
description: The conditions and limits under which Soft Particles (fading a particle's edge at the line where it meets the surface behind it) work with physical distances under logarithmic rendering. It separates the range checked with VFX Graph from the unverified range.
translationOf: 8661dda06d05f3ef
---
# Soft particles

A Soft Particle fades the edge of a particle where it meets the surface behind it. It keeps smoke and fog from making a hard line where they meet a floor or a wall. With logarithmic rendering (Radial), this effect converts the depth it reads back to a **physical (unmapped) distance** before using it.

## Test whether only the smoke–floor gap controls the fade

Leave the gap at 0.30 m and pull the camera back. With the fixture’s 0.50 m fade width, opacity calculated in metres stays at 60%.

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=fade" title="Test whether only the smoke–floor gap controls the fade" loading="lazy" height="585"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/rendering-examples/index.html?case=fade)

## Purpose

- To fade the line where a particle meets the surface behind it over the same "fade distance (in metres)" as standard URP.

## When to use

- When smoke, flame or fog particles made with VFX Graph meet a floor or a wall.

## How it works

Standard Soft Particles divide the **difference** between the depth of the surface behind and the depth of the particle itself by the "fade distance (in metres)" to decide how visible the particle is (clamped to 0 to 1; 0 is invisible and 1 is fully visible).

With logarithmic rendering, the value in the depth buffer is the mapped (render-space) depth. A mapped difference shrinks the farther away it is, so using it as it is would make the fade distance look longer than in standard. So Omni does the following.

1. For the same pixel, it finds the distances along the line of sight to the surface behind and to the particle. The mapping does not change the direction of the line of sight, so both are on the same line of sight.
2. It converts the two distances back to physical distances with the inverse mapping.
3. It adds the difference of the converted distances to the particle's depth, and passes that value to the standard formula as the "depth of the surface behind".

As a result, the fade distance acts in the same physical metres as standard. The implementation is `OmniVfxSampleDepthForSoftParticle` in `RadialVfxInject.hlsl`.

## Steps

1. In the Output Particle of VFX Graph, enable Soft Particle and set the fade distance. The name of the setting can differ by Output type (check the name of the Soft Particle field in Unity's VFX Graph window).
2. Because it reads depth, turn on the Depth Texture of the Camera you use (you may also enable it for all cameras in the URP settings).
3. Switch to Logarithmic Rendering ([Switching to logarithmic rendering](../01_QuickStart/switch-to-radial.md)). Omni rebuilds the VFX shaders for logarithmic rendering.
4. In the Shaders tab of the Omni Manager, check the count of "VFX without a patch". A VFX without a patch is drawn without logarithmic support.

In the verification Scene `Vfx_10_SoftParticle`, you can view standard and logarithmic side by side. In this Scene the fade distance is 0.5 m, and the surface behind is 0.3 m behind the particle.

## Settings

The Soft Particle settings are the standard VFX Graph settings. Omni adds none.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Soft Particle (Output of VFX Graph) | Whether the edge of the particle is faded | As set in VFX Graph | On or off |
| Fade distance (Output of VFX Graph) | The particle becomes fully visible where the distance to the surface behind reaches this value (m, physical) | As set in VFX Graph | As set in VFX Graph |
| Depth Texture of the Camera | Needed to read depth | As set in the Camera | On or off |

## Result of changing the settings

- **Making the fade distance longer**: the fade around the intersection line gets wider. The distance acts in physical metres.
- **Turning off the Depth Texture of the Camera**: depth cannot be read, and Soft Particles do not work (the same as in standard URP).

## Relation to other features

- **Depth Fade**: to do the same with the Scene Depth node of Shader Graph, read [Depth Fade](depth-fade.md).
- **Decal (VFX)**: a VFX Decal also builds the position of the receiving surface from the Scene depth. It converts back to the physical position with the same idea ([Decals](decals.md)).
- **Particles**: Particle System is outside what this page confirms (see "Notes" below).

## Notes

- **The range that was checked**: with a VFX Graph Output (`VFXPlanarPrimitiveOutput`), standard and logarithmic images were compared. This check passes if the color error (95th percentile) is within 0.10 (within 0.05 for other Outputs). The criterion is wider because only the particle's vertices are mapped; the depth inside the quad does not follow the mapped curved surface exactly, so the color shifts slightly at the edge of the intersection line.
- **Soft Particles of Particle System are unverified.** The URP Particles Lit, Simple Lit and Unlit shaders have Soft Particles. No dedicated processing that corrects Soft Particles to physical distances was found in the conversion rules. It has not been confirmed whether this was checked with Soft Particles enabled in the verification Scenes (`Shader_07` to `Shader_09`). When you use it with Particle System, compare how it looks in standard and in logarithmic.
- In a **rendering where the eye is not at the center of the mapping** (the observer camera, the comparison eye, the comparison display in the Scene View), Soft Particles are computed with the original value (the mapped depth). It looks different from standard.
- For **Shader Graph VFX output**, Scene Depth (Eye) converts the scene depth back to physical metres. You can use it in an output that computes transparency with a Graph expression.
- **VFXBasicCubeOutput** (the cube output) could not be confirmed to draw in Unity 6.6 in the Module Scene for verification (the cause is undetermined). In another verification Scene (`Vfx_05_UnlitCube`), drawing was confirmed in both standard and logarithmic ([Known issues](../Support/KnownIssues/index.md)).

## Related

- [Depth Fade (effects that read Scene Depth)](depth-fade.md)
- [Fog](fog.md)
- [Particles](particles.md)
- [VFX Graph](vfx-graph.md)
- [Decals](decals.md)
- [The depth buffer and depth precision](../05_TechnicalReference/depth.md)
- [Definition of the radial logarithmic mapping](../05_TechnicalReference/radial-mapping.md) (the inverse mapping)
