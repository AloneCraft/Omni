---
id: guide.post-processing
status: draft
description: How Motion Vectors (objects and camera), the depth-reading Motion Blur (OmniMotionBlur) and SSAO work with logarithmic rendering. What is installed automatically by the switch, what you set by hand, and the range that has not been checked.
translationOf: c54750d3556b4c28
---
# Post-processing and motion vectors

Post-processing is the effects applied to the drawn screen afterwards. Among them, the effects that read **depth** (the distance to a pixel) and **Motion Vectors** (how far a pixel moved on the screen in one frame) are replaced by Omni under logarithmic rendering (Radial), so that they read the same values as standard URP. This page explains what is installed automatically, what you set yourself, and what has not been checked.

## Inspect the depth input to a fullscreen effect

An effect driven by distance needs physical depth at the sampled pixel. Compare that requirement with an effect that only reads and writes colour.

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen" title="Inspect the depth input to a fullscreen effect" loading="lazy" height="1100"></iframe>

[Open the interactive example on its own](../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen)

## Purpose

- To make the effects that read depth or Motion Vectors work correctly with logarithmic rendering too.
- To prevent wrong results that would come from reading the mapped (render-space) depth as it is.

## When to use

- When you use Motion Blur or SSAO (ambient occlusion).
- When you make your own effect that reads Motion Vectors.

## State by effect

| Effect | How it is handled with logarithmic rendering | State |
| --- | --- | --- |
| Motion Vectors (objects) | The MotionVectors Pass of a converted shader (handwritten, or a Lit or Unlit Shader Graph) builds them from the mapped positions in the current and previous frames. When there is no history of the previous frame, it does not make a false velocity | Confirmed in the implementation. For the combination with Scene BRG objects, read the notes below |
| Motion Vectors (camera) | Replaces URP's camera Motion Vectors shader with the Omni version. It converts the depth back to a physical relative position with the inverse mapping and then reprojects it to the previous frame. On the first frame or when there is no history, it sets the velocity to 0 and stops (Fail Closed) | Installed automatically by the switch to logarithmic rendering. Confirmed in the implementation |
| OmniMotionBlur (Motion Blur that looks at depth) | A Renderer Feature reads the Volume settings and draws a Fullscreen Shader Graph in one full-screen pass | Confirmed in the implementation. Read the section below |
| SSAO (ambient occlusion) | Omni replaces URP's SSAO shader with a version it generated for logarithmic rendering | Installed automatically by the switch to logarithmic rendering. Confirmed in the implementation |
| Screen Space Shadows (Renderer Feature) | Likewise replaced with the logarithmic version | Installed automatically by the switch |
| Effects that read only color (Bloom, Tonemapping, Color Adjustments and so on) | They do not read depth, so they are built not to be affected by the mapping | No individual on-screen check was done (unverified) |
| URP Motion Blur | Omni converts the depth that the effect reads back to standard depth before passing it on | Confirmed in a Unity 6000.7.1f1 Player: the image is almost the same as the standard result |
| Depth of Field (Gaussian and Bokeh) | Likewise given standard depth | Confirmed in the same Player |
| Lens Flare (SRP) occlusion | Likewise given standard depth | Confirmed in the same Player |
| Screen Space Reflection (Renderer Feature), with Mode in the Volume set to Opaques Only | Likewise given standard depth. After Opaque on the Renderer Feature can be on or off | Confirmed in the same Player |
| Screen Space Reflection, with Mode in the Volume set to also reflect transparent objects | Reads the mapped depth as if it were standard depth. **Reflections are far from the standard result** | Mismatch confirmed in the same Player. Use Opaques Only with logarithmic rendering |
| Other standard effects that read depth | No dedicated Omni support can be confirmed | Unverified |

### Where the standard effects are not supported

URP Motion Blur, Depth of Field, Lens Flare and Screen Space Reflection are not supported in the cases below. There they read the mapped depth as it is, so the image is wrong.

- Drawing in the Scene View.
- Stacked cameras that share depth, that is, an Overlay camera that does not clear depth. Overlay cameras that clear depth are supported.

In your own unconverted shaders that run after post-processing, `_CameraDepthTexture` holds the mapped depth. Do not use it with the formulas for standard depth.

## Steps

### Motion Vectors and SSAO

1. Open the Omni Manager, choose "Logarithmic Rendering" and apply it ([Switching to logarithmic rendering](../01_QuickStart/switch-to-radial.md)).
2. Switching to Logarithmic Rendering connects the Omni shaders for camera Motion Vectors and SSAO automatically. Restoring Standard Rendering puts SSAO back to the URP default where Omni connected it and keeps the current camera Motion Vectors connection.
3. If a connection requires attention, check the notifications at the top of Omni Manager. A custom Shader notice can open its settings. If Omni fails to prepare or connect its Shader, use **Report Issue** in the notice to review the diagnostics.
4. If the Omni version of SSAO is not connected in a Renderer that uses SSAO, the Player Build stops. Install it following the guidance in the Console.

### Use OmniMotionBlur (Motion Blur that looks at depth)

URP's standard Motion Blur mixes the near and the far without telling them apart, so a fast-flowing background picks up the color of a nearly still object in front, and haze comes out beyond the edge. OmniMotionBlur is an effect that looks at depth to avoid this.

1. Prepare a Material of a Fullscreen Shader Graph for drawing. The sample is `SolarMotionBlur` of the SolarSystem demo (the demo is distributed separately). The Graph is given the source color (`_BlitTexture`), the motion (`_MotionVectorTexture`), the depth (`_CameraDepthTexture`), and the strength, limit and sample count (`_BlurSettings`).
2. Add `OmniMotionBlurFeature` to the Renderer asset, and assign the Material you prepared to its Blur Material.
3. Add **Omni/Motion Blur (Depth Aware)** to a Volume and make Intensity greater than 0.
4. URP's Motion Blur is not used together with this in the Volume (so that it is not blurred twice).
5. Switch to Logarithmic Rendering. Omni replaces the Graph of the Material (including the one the Renderer Feature holds) with the version converted for logarithmic rendering.

## Settings

These are the Volume settings of OmniMotionBlur. The meanings are the same as URP's Motion Blur.

| Field | Meaning | Default | Range |
| --- | --- | --- | --- |
| Intensity | The blur length (a ratio to the motion between frames; the shutter opening). At 0 it does not work | 0 | 0 to 1 |
| Clamp | The upper limit of the total blur length (a ratio to the screen) | 0.05 | 0 to 0.2 |
| Quality | The number of samples (Low 8, Medium 12, High 16) | Low | Low, Medium, High |

## Result of changing the settings

- **Raising Intensity**: the blur gets longer. At 0, nothing is drawn.
- **Lowering Clamp**: even with fast motion, the blur length is capped at a ratio of the screen.
- **Raising Quality**: the number of samples increases and the result gets smoother, but the load increases (the numbers have not been measured).

## Relation to other features

- **Depth Fade**: the way a full-screen Graph reads Scene Depth is the same ([Depth Fade](depth-fade.md)).
- **Scene BRG**: for the Motion Vectors of objects in batched rendering, read the notes below ([Scene BRG](scene-brg.md)).
- **Fog**: full-screen fog converts Scene Depth back to a physical distance before reading it ([Fog](fog.md)).

## Notes

- **Object Motion Vectors of Scene BRG objects** have been fixed and confirmed with GPU images in standard rendering (RadialCamera disabled), but **are unverified when RadialCamera is enabled**. Check whether the velocity of batched-rendering objects is correct in Motion Blur and similar effects ([Known issues](../Support/KnownIssues/index.md)).
- **Camera Motion Vectors for XR** are not included in the supported range.
- **OmniMotionBlur works only on Game cameras**, and only when the camera's post-processing is enabled. When there is no Material, it does nothing.
- **You prepare the Graph for the OmniMotionBlur Material yourself.** Core contains no Material. The sample demo is distributed separately.
- **An effect that only shows the raw depth value as a color** looks different under logarithmic rendering (it is treated as out of scope).
- The load has not been measured. No numeric guidance is given ([Performance](performance.md)).

## Related

- [Depth Fade (effects that read Scene Depth)](depth-fade.md)
- [Fog](fog.md)
- [Scene BRG](scene-brg.md)
- [Performance](performance.md)
- [OmniMotionBlur](../APIReference/CSharp/Runtime/rendering/omni-motion-blur.md)
- [OmniMotionBlurFeature](../APIReference/CSharp/Runtime/rendering/omni-motion-blur-feature.md)
- [Renderer Features (developer guide)](../04_DeveloperGuide/renderer-features.md)
- [The depth buffer and depth precision](../05_TechnicalReference/depth.md)
