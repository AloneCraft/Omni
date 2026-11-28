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
| <a id="batched-rendering"></a>**batched rendering** | 一括描画 | Drawing many renderers together. In Omni this is done by Scene BRG. |
| <a id="center-under-clip"></a>**Center Under-clip** | 中心の under-clip | How far the clip position at the screen center moves in front of the logical near. It arises because the hardware near plane is placed on the safe side so that the corners are not over-clipped. |
| <a id="conversion-guarantee"></a>**conversion guarantee** | 変換の保証 | The level showing how far Omni has verified the logarithmic conversion and rendering of each shader (guaranteed, validated only, unconvertible). The records are in the guarantee table. |
| <a id="diagnostic-display"></a>**diagnostic display** | 診断表示 | The yellow-and-black stripes with a red X drawn for materials that cannot be converted. It shows where such materials are used. |
| <a id="fail-closed"></a>**fail closed** | Fail Closed | The policy of stopping, rather than producing a plausible-looking image, on any path that cannot be confirmed to render correctly. |
| <a id="guaranteed"></a>**guaranteed** | 保証済み | One of the conversion guarantee levels. The guarantee table has a record of rendering verified with these exact inputs. |
| <a id="ledger"></a>**ledger** | 台帳 | The record of each material's shader before switching, used to return materials to the standard shaders (Assets/Radial/Mappings). |
| <a id="logarithmic-rendering"></a>**Logarithmic Rendering** | 対数レンダリング | One of the rendering modes chosen in the Omni Manager. Materials are switched to the logarithmic shader variants and drawn with the Radial mapping. |
| <a id="logical-coordinates"></a>**Logical coordinates** | Logical 座標 | The high-precision coordinates Omni keeps as the source of truth for position, rotation and scale. Positions are 192-bit fixed-point numbers (Q95.96). |
| <a id="logical-far"></a>**logical far** | 論理 Far | The logical-space distance beyond which objects are not drawn (farClip on RadialCamera). |
| <a id="logical-near"></a>**logical near** | 論理 Near | How many metres in logical space the Camera's near plane stands for (nearClip on RadialCamera). |
| <a id="unmapped-space"></a>**logical space (unmapped)** | 論理空間(写像前) | The space before the mapping is applied. It holds the true positions and sizes of objects, in metres. |
| <a id="logical-transform"></a>**Logical Transform** | Logical Transform | The component that holds Logical coordinates (Omni.Logical.Transform). In Add Component it is Omni/Logical Transform. |
| <a id="mapping"></a>**mapping** | 写像 | The function that maps a logical distance to a render distance. Omni has exactly one mapping: F(d) = log2(1 + d·M). |
| <a id="observer-camera"></a>**observer camera** | 観察カメラ | A camera that looks at the mapped world from outside (RadialObserverRig). Place it with Place Observer Camera in the Omni Manager. |
| <a id="omni-manager"></a>**Omni Manager** | Omni Manager | The editor window for switching the rendering mode and for managing materials, shaders, Scene BRG and baking. |
| <a id="proxy"></a>**proxy** | Proxy(表示用の写し) | The finite-precision values stored in the Unity Transform. They are a display copy derived from Logical coordinates, not the source of truth. |
| <a id="radial"></a>**Radial** | Radial | The name Omni's code uses for its logarithmic rendering method. It keeps the direction from the eye and maps only the distance logarithmically. The UI calls it Logarithmic Rendering. |
| <a id="mapped-space"></a>**render space (mapped)** | 描画空間(写像後) | The space after the mapping is applied. The GPU rasterizes in this space; distant things are compressed. Units are Unity distance units. |
| <a id="scene-brg"></a>**Scene BRG** | Scene BRG | Omni's path that draws the renderers of a scene in batches through Unity's BatchRendererGroup. |
| <a id="standard-rendering"></a>**Standard Rendering** | 標準レンダリング | One of the rendering modes chosen in the Omni Manager. Materials keep the standard Unity (URP) shaders. |
| <a id="unconvertible"></a>**unconvertible** | 変換不能 | One of the conversion guarantee levels. No logarithmic variant can be generated; the material is drawn with the diagnostic display. |
| <a id="validated-only"></a>**validated only** | 検査のみ合格 | One of the conversion guarantee levels. Conversion and checks passed, but there is no record of rendering verified with these inputs. Rendering is available. |
| <a id="view-scale"></a>**View Scale (M)** | View Scale (M) | The factor applied to a distance before the mapping. M = the Camera's near ÷ the logical near. The curve starts to bend at a logical distance of about 1/M. |

### Rendering terms

| Term | Japanese | Meaning |
| --- | --- | --- |
| <a id="face-plane-method"></a>**face-plane method** | 交点方式 | A method that computes depth per pixel from the intersection of the view ray and the face plane. Depth stays correct even for very long triangles. |
| <a id="linear-depth-interpolation"></a>**linear depth interpolation** | 奥行き線形補間 | A method that linearly interpolates the depth mapped at the vertices across the triangle. |
| <a id="log-depth-interpolation"></a>**logarithmic depth interpolation** | 奥行き対数補間 | A method that interpolates the position computed at the vertices across the triangle and applies the mapping per pixel to produce depth. |
| <a id="near-patch-extraction"></a>**near-patch extraction** | 近傍切り出し | A method that cuts out only the part of a long triangle near the camera and draws it finely (Omni Near Patch). |
<!-- END GENERATED:glossary-terms -->
