---
id: guide.particles
status: draft
description: Support status for drawing the URP shaders used by Particle System (Particles Lit, Simple Lit, Unlit) with Logarithmic Rendering, the verification Scenes (Shader_07 to 09), and how Simulation Space is handled.
translationOf: b406a25bf8f78c76
---
# Particles

This page explains how to draw Unity's Particle System (`ParticleSystem`) with Logarithmic Rendering. VFX Graph has its own page ([VFX Graph](vfx-graph.md)).

## Inspect a Particle System pass

Start with Particles/Unlit. Move the vertex beyond the far plane, then open the pass excerpt to inspect the particle-specific include.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=ParticlesUnlit" title="Inspect a Particle System pass" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=ParticlesUnlit)

## Purpose

When you switch the Materials of URP's Particle shaders to Logarithmic Rendering, the particles should keep the same shape and shading as standard.

## When to use

- When you place smoke, sparks, debris and the like from a Particle System in a Logarithmic Rendering Scene.
- When a Particle System is not drawn with Logarithmic Rendering, or its position is shifted.

## Steps

1. Assign a URP Particle Material to the Renderer of the Particle System (Particles/Lit, Particles/Simple Lit, Particles/Unlit).
2. In "Switch to" of the Omni Manager, choose "Logarithmic Rendering" and press "Apply". Then apply it from the confirmation window. The Materials switch to the logarithmic shader variants ([Materials in the Omni Manager](omni-manager-materials.md)).
3. Enter Play mode with a camera that has `RadialCamera` and check.

## Support status

Of the 17 hand-written URP shaders for which Omni makes logarithmic variants, these 3 are for particles.

The `Verification/Examples` scenes listed here belong to the development project. For a scene you can open in the distributed package, use the [Quick Start sample](../01_QuickStart/sample-scene.md).

| Shader | Verification Scene (`Assets/Developer/Verification/Core/Examples/`) | State |
| --- | --- | --- |
| Particles Lit | `Shader_07_ParticlesLit` | A conversion target. Has a verification Scene. No result numbers recorded |
| Particles Simple Lit | `Shader_08_ParticlesSimpleLit` | A conversion target. Has a verification Scene. No result numbers recorded |
| Particles Unlit | `Shader_09_ParticlesUnlit` | A conversion target. Has a verification Scene. No result numbers recorded |

Each Scene places a Particle System above a sphere and lines up the standard, logarithmic and CPU reference. For Particles Lit and Simple Lit, compare the particle shape and shading; for Unlit, compare the shape and color.

- For a comparison Scene that uses a Particle System, also check the movement of the Particle System in Play Mode.
- The surest way to check is to open the verification Scene and compare standard with logarithmic ([Verification Hub](verification-hub.md)).

## Simulation Space

Omni handles Particle System differently by Simulation Space.

| Simulation Space | Handling |
| --- | --- |
| Local | Drawn through the shared path, the same as a normal Mesh Renderer. In the Billboard render mode, it is drawn with an orientation that matches the vertex assembly so that the particle position is not added twice |
| Other than Local (World and so on) | It uses world-space coordinates, so it is handled through a dedicated path. It is not a verification target, so this page treats it as **unverified** |

## Settings

A Particle System has no Omni-specific settings. The related fields are as follows.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Material of the Renderer | Decides how the particles look | The project's setting | URP Particles/Lit, Simple Lit, Unlit (switched to the logarithmic variants) |
| Simulation Space | The coordinate system of the particles | Local | Local, World, Custom (anything other than Local is unverified) |

## Result of changing the settings

- When you switch a Material to the logarithmic variant, the particles are drawn with the logarithmic mapping. When you return it to standard, the original shader comes back.
- A Particle shader that cannot be converted (your own, for example) is drawn with yellow-and-black stripes (the diagnostic display). For how to make one compatible, see [Making your own shaders work with logarithmic rendering](../04_DeveloperGuide/custom-shaders.md).

## Relation to other features

- A Particle System is not a Mesh Renderer, so it does not go into batched rendering (Scene BRG). It is drawn with normal rendering ([Scene BRG](scene-brg.md)).
- For Soft Particles, which soften the intersection with the ground and similar surfaces, see [Soft particles](soft-particles.md).
- Motion Vectors: the standard Particle shaders of URP 17.7 have no MotionVectors Pass, so the converter does not add one either.

## Notes

- It is not a target of batched rendering, so check the load separately when the number of particles is very large. This page gives no performance numbers.
- Support for each detailed render mode, such as the Mesh render mode and Stretched Billboard of a Particle System, has not been checked (unverified).
- Particles of DOTS / Entities Graphics are out of scope ([Limitations](limitations.md)).

## Related

- [VFX Graph](vfx-graph.md)
- [Soft particles](soft-particles.md)
- [Managing shaders](shaders.md)
- [Limitations](limitations.md)
