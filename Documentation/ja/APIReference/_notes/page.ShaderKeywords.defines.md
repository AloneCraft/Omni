---
description: ""
---

<!-- members -->

### OMNI_RADIAL_MODE_SMOOTHLOG

写像する描画のモードの値（0.0）です。`RadialWarp.hlsl` で定義します。C# の `RadialGlobalRenderSystem` の値と一致します。

### OMNI_RADIAL_MODE_IDENTITY

写像しない描画のモードの値（−1.0）です。ワープが無効なとき、`RadialCamera` が無いとき、平行投影のときに Omni が配ります。`RadialWarp.hlsl` で定義します。

### OMNI_RADIAL_EXPECT_ACTIVE

`RadialVertexInject.hlsl` の前に定義すると、URP の `Core.hlsl` より前に include したときにコンパイルエラーにします。`Core.hlsl` が無いと頂点のフックは黙って無効になるので、include の順の誤りを見つけるために定義します。同梱の Radial 版の Shader（例: `Lit.shader`）は、`RadialVertexInject.hlsl` の直前で `1` を定義しています。
