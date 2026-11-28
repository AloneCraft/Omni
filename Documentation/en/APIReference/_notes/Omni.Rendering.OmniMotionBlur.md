---
description: "Volume settings for motion blur that tells foreground from background."
---
`OmniMotionBlur` holds the Volume settings that [OmniMotionBlurFeature](api:Omni.Rendering.OmniMotionBlurFeature) reads. In the Volume menu it is "Omni/Motion Blur (Depth Aware)". URP's Motion Blur mixes foreground and background without telling them apart, so a nearly still foreground object picks up the color of a fast-moving background and haze spreads outside its edges. These settings use depth to avoid that.

Do not use it together with URP's Motion Blur (the image would be blurred twice). The meaning of intensity, clamp and quality is the same as in URP's Motion Blur. This Volume applies only to the URP pipeline (`UniversalRenderPipelineAsset`).

<!-- members -->

### intensity

The blur length, as a fraction of the motion during one frame (the shutter opening). The range is 0 to 1 and the default is 0. While it is 0, this blur does not run.

### clamp

The upper limit of the total blur length, as a fraction of the screen (UV). The range is 0 to 0.2 and the default is 0.05 (5% of the screen).

### quality

The number of samples. Low is 8, Medium is 12 and High is 16. The default is Low. More samples are smoother but cost more.

### IsActive

`true` if `intensity` is greater than 0. When it is `false`, [OmniMotionBlurFeature](api:Omni.Rendering.OmniMotionBlurFeature) draws nothing.
