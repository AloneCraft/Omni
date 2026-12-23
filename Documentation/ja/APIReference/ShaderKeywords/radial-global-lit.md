---
id: "api.page.ShaderKeywords.radial-global-lit"
generated: true
description: "`Omni/RadialGlobalLit` が宣言しているキーワードの一覧です。"
---
# Omni/RadialGlobalLit のキーワード

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/page.ShaderKeywords.radial-global-lit.md に書く。 -->

通常、`shader_feature_local` ではMaterialが使用する組み合わせが選ばれます。`multi_compile` は宣言した組み合わせを候補にします。最終的にPlayerへ残るものは、ビルド対象やURPの設定、ビルド時の[バリアントの削除](https://docs.unity3d.com/6000.0/Documentation/Manual/shader-variant-stripping.html)で変わります。`_` は「どのキーワードも有効にしない」選択肢です。Material のキーワードは、Inspector の操作で Unity が切り替えるので、手で書き換えないでください。

Shader のファイル: `Assets/Omni/Core/Runtime/Sharders/RadialGlobalLit.shader`

Pass(LightMode): `UniversalForwardOnly`、`ShadowCaster`、`DepthOnly`、`DepthNormalsOnly`、`MotionVectors`、`Picking`、`SceneSelectionPass`

| 宣言 | キーワード |
| --- | --- |
| `#pragma shader_feature_local` | `_NORMALMAP` |
| `#pragma shader_feature_local` | `_PLANET_ALBEDO_ARRAY` |
| `#pragma shader_feature_local` | `_ALPHATEST_ON` |
| `#pragma shader_feature_local` | `_ALPHAPREMULTIPLY_ON` |
| `#pragma shader_feature_local` | `_EMISSION` |
| `#pragma shader_feature_local` | `_METALLICSPECGLOSSMAP` |
| `#pragma shader_feature_local` | `_OCCLUSIONMAP` |
| `#pragma shader_feature_local` | `_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A` |
| `#pragma multi_compile` | `_` `_MAIN_LIGHT_SHADOWS` `_MAIN_LIGHT_SHADOWS_CASCADE` `_MAIN_LIGHT_SHADOWS_SCREEN` |
| `#pragma multi_compile` | `_` `_ADDITIONAL_LIGHTS_VERTEX` `_ADDITIONAL_LIGHTS` |
| `#pragma multi_compile_fragment` | `_` `_ADDITIONAL_LIGHT_SHADOWS` |
| `#pragma multi_compile_fragment` | `_` `_SHADOWS_SOFT` |
| `#pragma multi_compile_fragment` | `_` `_LIGHT_COOKIES` |
| `#pragma multi_compile` | `_` `LIGHTMAP_ON` |
| `#pragma multi_compile` | `_` `DIRLIGHTMAP_COMBINED` |
| `#pragma multi_compile` | `_` `DYNAMICLIGHTMAP_ON` |
| `#pragma multi_compile` | `_` `SHADOWS_SHADOWMASK` |
| `#pragma multi_compile_fragment` | `_` `_REFLECTION_PROBE_BLENDING` |
| `#pragma multi_compile_fragment` | `_` `_REFLECTION_PROBE_BOX_PROJECTION` |
| `#pragma multi_compile_fragment` | `_` `REFLECTION_PROBE_ROTATION` |
| `#pragma multi_compile_fragment` | `_` `_DBUFFER_MRT1` `_DBUFFER_MRT2` `_DBUFFER_MRT3` |
| `#pragma multi_compile_fragment` | `_` `_WRITE_RENDERING_LAYERS` |
| `#pragma multi_compile` | `_` `_CLUSTER_LIGHT_LOOP` |
| `#pragma multi_compile_fragment` | `_` `_GBUFFER_NORMALS_OCT` |
| `#pragma multi_compile` | `_` `LOD_FADE_CROSSFADE` |
| `#pragma shader_feature_local_vertex` | `_ADD_PRECOMPUTED_VELOCITY` |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
