---
id: "api.page.ShaderProperties.radial-global-lit"
generated: true
---
# Omni/RadialGlobalLit のプロパティ

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/page.ShaderProperties.radial-global-lit.md に書く。 -->

Shader のファイル: `Assets/Omni/Core/Runtime/Sharders/RadialGlobalLit.shader`

| プロパティ | 表示名 | 型 | 既定値 | 属性 | 説明 |
| --- | --- | --- | --- | --- | --- |
| `_BaseMap` | Albedo | `2D` | `"white" {}` | `[MainTexture]` | (説明はまだありません) |
| `_PlanetAlbedoTiles` | Planet Albedo Tiles | `2DArray` | `"" {}` | `[NoScaleOffset]` | (説明はまだありません) |
| `_PlanetTileLayout` | Planet Tile Layout | `Vector` | `(16, 8, 0.001953125, 0.99609375)` | `[HideInInspector]` | (説明はまだありません) |
| `_BaseColor` | Color | `Color` | `(1,1,1,1)` | `[MainColor]` | (説明はまだありません) |
| `_Cutoff` | Alpha Cutoff | `Range(0.0,1.0)` | `0.5` |  | (説明はまだありません) |
| `_Metallic` | Metallic | `Range(0.0,1.0)` | `0` |  | (説明はまだありません) |
| `_Smoothness` | Smoothness | `Range(0.0,1.0)` | `0.5` |  | (説明はまだありません) |
| `_MetallicGlossMap` | Metallic Gloss Map | `2D` | `"white" {}` |  | (説明はまだありません) |
| `_SpecColor` | Specular Color | `Color` | `(0.5, 0.5, 0.5, 1)` |  | (説明はまだありません) |
| `_SpecGlossMap` | Specular Gloss Map | `2D` | `"white" {}` | `[HideInInspector]` | (説明はまだありません) |
| `_SpecularHighlights` | Specular Highlights | `Float` | `1.0` | `[HideInInspector]` | (説明はまだありません) |
| `_EnvironmentReflections` | Environment Reflections | `Float` | `1.0` | `[HideInInspector]` | (説明はまだありません) |
| `_BumpMap` | Normal Map | `2D` | `"bump" {}` |  | (説明はまだありません) |
| `_BumpScale` | Normal Scale | `Range(-2,2)` | `1` |  | (説明はまだありません) |
| `_OcclusionMap` | Occlusion Map | `2D` | `"white" {}` |  | (説明はまだありません) |
| `_OcclusionStrength` | Occlusion Strength | `Range(0.0,1.0)` | `1` |  | (説明はまだありません) |
| `_EmissionMap` | Emission Map | `2D` | `"white" {}` |  | (説明はまだありません) |
| `_EmissionColor` | Emission Color | `Color` | `(0,0,0,1)` | `[HDR]` | (説明はまだありません) |
| `_WorkflowMode` | WorkflowMode | `Float` | `1.0` | `[HideInInspector]` | (説明はまだありません) |
| `_Surface` | __surface | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_Blend` | __blend | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_AlphaClip` | __clip | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_SrcBlend` | __src | `Float` | `1.0` | `[HideInInspector]` | (説明はまだありません) |
| `_DstBlend` | __dst | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_Cull` | __cull | `Float` | `2.0` | `[HideInInspector]` | (説明はまだありません) |
| `_ZWrite` | __zw | `Float` | `1.0` | `[HideInInspector]` | (説明はまだありません) |
| `_AlphaToMask` | __alphaToMask | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_AddPrecomputedVelocity` | _AddPrecomputedVelocity | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_ReceiveShadows` | Receive Shadows | `Float` | `1.0` | `[HideInInspector]` | (説明はまだありません) |
| `_QueueOffset` | Queue Offset | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_QueueControl` | Queue Control | `Float` | `0.0` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialScale` | _RadialGlobal_RadialScale | `Float` | `1` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_Mode` | _RadialGlobal_Mode | `Float` | `2` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_LinearRadius` | _RadialGlobal_LinearRadius | `Float` | `10` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_Log2ViewScale` | _RadialGlobal_Log2ViewScale | `Float` | `0` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_EyeRelative` | _RadialGlobal_EyeRelative | `Vector` | `(0, 0, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_EyeRelativeExponent` | _RadialGlobal_EyeRelativeExponent | `Float` | `0` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_ViewRow0` | _RadialGlobal_ViewRow0 | `Vector` | `(1, 0, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_ViewRow1` | _RadialGlobal_ViewRow1 | `Vector` | `(0, 1, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_ViewRow2` | _RadialGlobal_ViewRow2 | `Vector` | `(0, 0, -1, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_UseRadialTransform` | _RadialGlobal_UseRadialTransform | `Float` | `0` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformRelative` | _RadialGlobal_RadialTransformRelative | `Vector` | `(0, 0, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformExponents` | _RadialGlobal_RadialTransformExponents | `Vector` | `(0, 0, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformBasisRow0` | _RadialGlobal_RadialTransformBasisRow0 | `Vector` | `(1, 0, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformBasisRow1` | _RadialGlobal_RadialTransformBasisRow1 | `Vector` | `(0, 1, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformBasisRow2` | _RadialGlobal_RadialTransformBasisRow2 | `Vector` | `(0, 0, 1, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformNormalRow0` | _RadialGlobal_RadialTransformNormalRow0 | `Vector` | `(1, 0, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformNormalRow1` | _RadialGlobal_RadialTransformNormalRow1 | `Vector` | `(0, 1, 0, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_RadialTransformNormalRow2` | _RadialGlobal_RadialTransformNormalRow2 | `Vector` | `(0, 0, 1, 0)` | `[HideInInspector]` | (説明はまだありません) |
| `_RadialGlobal_UseRigidAnchor` | _RadialGlobal_UseRigidAnchor | `Float` | `0` | `[HideInInspector]` | (説明はまだありません) |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
