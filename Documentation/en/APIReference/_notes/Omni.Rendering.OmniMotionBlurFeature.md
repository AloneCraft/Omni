---
description: "A Renderer Feature that draws depth-aware motion blur (OmniMotionBlur) in one fullscreen pass before post-processing."
---
`OmniMotionBlurFeature` is a Renderer Feature you add to a URP Renderer. Only for Game cameras where an [OmniMotionBlur](api:Omni.Rendering.OmniMotionBlur) Volume is active, it draws the assigned material in a single fullscreen pass before post-processing.

- The material is a Fullscreen Shader Graph (written the URP standard way for depth), and it needs a `DrawProcedural` pass. If there is no material, or the pass is not found, nothing happens.
- The shader receives the source color as `_BlitTexture`, motion as `_MotionVectorTexture`, depth as `_CameraDepthTexture`, and intensity, clamp and sample count as `_BlurSettings` (x is intensity, y is clamp, z is the sample count).
- When drawing with Radial, Omni's switching (which also covers materials held by Renderer Features) swaps in the converted Graph.
- Like URP's Motion Blur, it works only for Game cameras that have Post Processing enabled, not for the Scene View and the like.

<!-- members -->

### DebugExaggerate

An exaggeration for checking, toggled from an Editor menu. While it is `true`, intensity 1, a clamp of 5% of the screen and 16 samples are used instead of the Volume values. Do not use it for the product's appearance.

### DebugIntensity

The intensity constant used when `DebugExaggerate` is `true`. It is 1 (the full length of one frame of motion).

### DebugClamp

The clamp constant used when `DebugExaggerate` is `true`. It is 0.05 (5% of the screen).

### DebugSamples

The sample count constant used when `DebugExaggerate` is `true`. It is 16.

### DebugReplacementShader

A replacement for checking, set from Editor automation. If it is not `null`, this Fullscreen Shader Graph is used to draw instead of the assigned material (for example, to compare a Graph before and after conversion). Do not use it for the product's appearance.

### blurMaterial

The material to draw with (a Fullscreen Shader Graph), set in the Inspector. The material's values are not rewritten, and the inputs are passed through a `MaterialPropertyBlock` each time.

### Create

Initializes the Renderer Feature by creating the draw pass. Unity calls it, so you do not need to call it yourself.

### AddRenderPasses

Adds the draw pass to the Renderer for each camera. Unity calls it, so you do not need to call it yourself. It adds the pass only when all of these hold: the camera is a Game camera with Post Processing enabled, `OmniMotionBlur` is active (`intensity` is greater than 0), and the material has a `DrawProcedural` pass. When the pass is recorded, it does nothing if motion vectors or depth are not available (including when the target is the screen itself).
