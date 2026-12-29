---
description: ""
---

<!-- members -->

### OMNI_RADIAL_MODE_SMOOTHLOG

The mode value for mapped rendering (0.0). Defined in `RadialWarp.hlsl`, and matches the value in C# `RadialGlobalRenderSystem`.

### OMNI_RADIAL_MODE_IDENTITY

The mode value for unmapped rendering (−1.0). Omni sends it when the warp is disabled, when there is no `RadialCamera`, and for orthographic projection. Defined in `RadialWarp.hlsl`.

### OMNI_RADIAL_EXPECT_ACTIVE

When defined before `RadialVertexInject.hlsl`, including it before URP's `Core.hlsl` is a compile error. Without `Core.hlsl` the vertex hooks are silently disabled, so define it to catch include-order mistakes. The bundled Radial shaders (for example `Lit.shader`) define it as `1` right before `RadialVertexInject.hlsl`.
