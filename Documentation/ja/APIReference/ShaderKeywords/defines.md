---
id: "api.page.ShaderKeywords.defines"
generated: true
---
# 公開の define

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/page.ShaderKeywords.defines.md に書く。 -->

## しくみ

<iframe class="omni-interactive" src="../../../Shared/Interactive/api-map/index.html?area=shader&amp;type=defines" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../Shared/Interactive/api-map/index.html?area=shader&type=defines)

| 名前 | ソース | 説明 |
| --- | --- | --- |
| `OMNI_RADIAL_MODE_SMOOTHLOG` | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | 写像する描画のモードの値（0.0）です。`RadialWarp.hlsl` で定義します。C# の `RadialGlobalRenderSystem` の値と一致します。 |
| `OMNI_RADIAL_MODE_IDENTITY` | `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` | 写像しない描画のモードの値（−1.0）です。ワープが無効なとき、`RadialCamera` が無いとき、平行投影のときに Omni が配ります。`RadialWarp.hlsl` で定義します。 |
| `OMNI_RADIAL_HOOKS_DISABLED` | `Assets/Omni/Core/Runtime/Sharders/RadialVertexInject.hlsl` | 定義すると、`RadialVertexHooks.hlsl` が URP の頂点の関数を置き換えず、その Pass は標準の URP の頂点の変換で描きます。`RadialVertexInject.hlsl` は ShadowCaster と Meta の Pass で、`RadialWarpNode.hlsl` は ShadowCaster、Meta、Decal Projector の Pass と Fullscreen の Graph で、自動で定義します。独自の Pass を物理の空間のまま描くときは、include の前に定義します。 |
| `OMNI_RADIAL_EXPECT_ACTIVE` | `Assets/Omni/Core/RadialDiagnostics/UnsupportedConversion.shader` | `RadialVertexInject.hlsl` の前に定義すると、URP の `Core.hlsl` より前に include したときにコンパイルエラーにします。`Core.hlsl` が無いと頂点のフックは黙って無効になるので、include の順の誤りを見つけるために定義します。同梱の Radial 版の Shader（例: `Lit.shader`）は、`RadialVertexInject.hlsl` の直前で `1` を定義しています。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
