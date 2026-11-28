---
id: support.glossary
status: draft
description: Definitions of Omni, Unity and rendering terms, with their Japanese and English equivalents.
translationOf: 019444cf852bba8c
---
# Glossary

These are the definitions of the terms used in this documentation. The Japanese and English equivalents also follow this table.

Terms that appear in the editor UI are written exactly as the UI shows them.

<!-- BEGIN GENERATED:glossary-terms (generated; do not edit) -->
### Omni terms

| Term | Japanese | Meaning |
| --- | --- | --- |
| <a id="center-under-clip"></a>**Center Under-clip** | 中心の under-clip | How far the clip position at the screen center moves in front of the logical near. It arises because the hardware near plane is placed on the safe side so that the corners are not over-clipped. |
| <a id="diagnostic-display"></a>**diagnostic display** | 診断表示 | The yellow-and-black stripes with a red X drawn for materials that cannot be converted. It shows where such materials are used. |
| <a id="fail-closed"></a>**fail closed** | Fail Closed | The policy of stopping, rather than producing a plausible-looking image, on any path that cannot be confirmed to render correctly. |
| <a id="logarithmic-rendering"></a>**Logarithmic Rendering** | 対数レンダリング | One of the rendering modes chosen in the Omni Manager. Materials are switched to the logarithmic shader variants and drawn with the Radial mapping. |
| <a id="logical-coordinates"></a>**Logical coordinates** | Logical 座標 | The high-precision coordinates Omni keeps as the source of truth for position, rotation and scale. Positions are 192-bit fixed-point numbers (Q95.96). |
| <a id="logical-far"></a>**logical far** | 論理 Far | The logical-space distance beyond which objects are not drawn (farClip on RadialCamera). |
| <a id="logical-near"></a>**logical near** | 論理 Near | How many metres in logical space the Camera's near plane stands for (nearClip on RadialCamera). |
| <a id="unmapped-space"></a>**logical space (unmapped)** | 論理空間(写像前) | The space before the mapping is applied. It holds the true positions and sizes of objects, in metres. |
| <a id="logical-transform"></a>**Logical Transform** | Logical Transform | The component that holds Logical coordinates (Omni.Logical.Transform). In Add Component it is Omni/Logical Transform. |
| <a id="mapping"></a>**mapping** | 写像 | The function that maps a logical distance to a render distance. Omni has exactly one mapping: F(d) = log2(1 + d·M). |
| <a id="omni-manager"></a>**Omni Manager** | Omni Manager | The editor window for switching the rendering mode and for managing materials, shaders, Scene BRG and baking. |
| <a id="proxy"></a>**proxy** | Proxy(表示用の写し) | The finite-precision values stored in the Unity Transform. They are a display copy derived from Logical coordinates, not the source of truth. |
| <a id="radial"></a>**Radial** | Radial | The name Omni's code uses for its logarithmic rendering method. It keeps the direction from the eye and maps only the distance logarithmically. The UI calls it Logarithmic Rendering. |
| <a id="mapped-space"></a>**render space (mapped)** | 描画空間(写像後) | The space after the mapping is applied. The GPU rasterizes in this space; distant things are compressed. Units are Unity distance units. |
| <a id="scene-brg"></a>**Scene BRG** | Scene BRG | Omni's path that draws the renderers of a scene in batches through Unity's BatchRendererGroup. |
| <a id="standard-rendering"></a>**Standard Rendering** | 標準レンダリング | One of the rendering modes chosen in the Omni Manager. Materials keep the standard Unity (URP) shaders. |
| <a id="view-scale"></a>**View Scale (M)** | View Scale (M) | The factor applied to a distance before the mapping. M = the Camera's near ÷ the logical near. The curve starts to bend at a logical distance of about 1/M. |
<!-- END GENERATED:glossary-terms -->
