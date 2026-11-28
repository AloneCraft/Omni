---
id: "api.page.ShaderProperties.radial-global-lit"
generated: true
description: "URP の Lit と同じ意味のプロパティと、Omni が内部で設定する `_RadialGlobal_*` の一覧です。"
---
# Omni/RadialGlobalLit のプロパティ

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/page.ShaderProperties.radial-global-lit.md に書く。 -->

`_RadialGlobal_*` は Omni が描画のたびに設定する内部の値で、Inspector には出ません。Material から手で変えないでください。

Shader のファイル: `Assets/Omni/Core/Runtime/Sharders/RadialGlobalLit.shader`

| プロパティ | 表示名 | 型 | 既定値 | 属性 | 説明 |
| --- | --- | --- | --- | --- | --- |
| `_BaseMap` | Albedo | `2D` | `"white" {}` | `[MainTexture]` | ベースカラーのテクスチャ(Inspector では Albedo)です。URP の Lit の Base Map と同じ意味です。 |
| `_PlanetAlbedoTiles` | Planet Albedo Tiles | `2DArray` | `"" {}` | `[NoScaleOffset]` | 惑星の地表用に、分けた色のテクスチャを 2DArray でまとめたものです。Omni の地表の生成が設定します。通常の Material では空のままにします。 |
| `_PlanetTileLayout` | Planet Tile Layout | `Vector` | `(16, 8, 0.001953125, 0.99609375)` | `[HideInInspector]` | `_PlanetAlbedoTiles` の分け方です。x と y が横と縦の枚数、z と w がタイルの縁のにじみを避けるための余白と縮小率です。Omni が設定するので触らないでください。 |
| `_BaseColor` | Color | `Color` | `(1,1,1,1)` | `[MainColor]` | ベースカラー(Inspector では Color)です。URP の Lit の Base Map の色と同じ意味です。 |
| `_Cutoff` | Alpha Cutoff | `Range(0.0,1.0)` | `0.5` |  | アルファクリップのしきい値です。URP の Lit の Alpha Clipping の Threshold と同じ意味です。 |
| `_Metallic` | Metallic | `Range(0.0,1.0)` | `0` |  | 金属度です。URP の Lit の Metallic と同じ意味です。 |
| `_Smoothness` | Smoothness | `Range(0.0,1.0)` | `0.5` |  | 滑らかさです。URP の Lit の Smoothness と同じ意味です。 |
| `_MetallicGlossMap` | Metallic Gloss Map | `2D` | `"white" {}` |  | 金属度と滑らかさのテクスチャです。URP の Lit の Metallic Map と同じ意味です。 |
| `_SpecColor` | Specular Color | `Color` | `(0.5, 0.5, 0.5, 1)` |  | スペキュラの色です。URP の Lit の Specular Color と同じ意味です。シェーダーを切り替えても値を失わないために持っています。 |
| `_SpecGlossMap` | Specular Gloss Map | `2D` | `"white" {}` | `[HideInInspector]` | スペキュラのテクスチャです。URP の Lit の Specular Map と同じ意味です。シェーダーを切り替えても値を失わないために持っています。 |
| `_SpecularHighlights` | Specular Highlights | `Float` | `1.0` | `[HideInInspector]` | スペキュラのハイライトの切り替えです。URP の Lit の Specular Highlights と同じ意味です。Inspector には出ません。 |
| `_EnvironmentReflections` | Environment Reflections | `Float` | `1.0` | `[HideInInspector]` | 環境の反射の切り替えです。URP の Lit の Environment Reflections と同じ意味です。Inspector には出ません。 |
| `_BumpMap` | Normal Map | `2D` | `"bump" {}` |  | 法線マップです。URP の Lit の Normal Map と同じ意味です。 |
| `_BumpScale` | Normal Scale | `Range(-2,2)` | `1` |  | 法線マップの強さです。URP の Lit の Normal Map の強さと同じ意味です。 |
| `_OcclusionMap` | Occlusion Map | `2D` | `"white" {}` |  | オクルージョンのテクスチャです。URP の Lit の Occlusion Map と同じ意味です。 |
| `_OcclusionStrength` | Occlusion Strength | `Range(0.0,1.0)` | `1` |  | オクルージョンの強さです。URP の Lit の Occlusion Map の強さと同じ意味です。 |
| `_EmissionMap` | Emission Map | `2D` | `"white" {}` |  | 発光のテクスチャです。URP の Lit の Emission Map と同じ意味です。 |
| `_EmissionColor` | Emission Color | `Color` | `(0,0,0,1)` | `[HDR]` | 発光の色です(HDR)。URP の Lit の Emission Color と同じ意味です。黒のときは発光しません。 |
| `_WorkflowMode` | WorkflowMode | `Float` | `1.0` | `[HideInInspector]` | 金属とスペキュラのどちらの流儀で使うかを表す値です。URP の Lit の Workflow Mode と同じ意味です。Inspector には出ません。 |
| `_Surface` | __surface | `Float` | `0.0` | `[HideInInspector]` | 不透明か透明かを表す値です。URP の Lit の Surface Type と同じ意味です。Inspector には出ません。 |
| `_Blend` | __blend | `Float` | `0.0` | `[HideInInspector]` | 透明のときの合成の種類です。URP の Lit の Blending Mode と同じ意味です。Inspector には出ません。 |
| `_AlphaClip` | __clip | `Float` | `0.0` | `[HideInInspector]` | アルファクリップの切り替えです。URP の Lit の Alpha Clipping と同じ意味です。Inspector には出ません。 |
| `_SrcBlend` | __src | `Float` | `1.0` | `[HideInInspector]` | 合成の元の係数です。URP の Lit と同じ意味で、Surface と Blend から決まります。Inspector には出ません。 |
| `_DstBlend` | __dst | `Float` | `0.0` | `[HideInInspector]` | 合成の先の係数です。URP の Lit と同じ意味で、Surface と Blend から決まります。Inspector には出ません。 |
| `_Cull` | __cull | `Float` | `2.0` | `[HideInInspector]` | どの面を描かないかの値です。URP の Lit の Render Face と同じ意味です。既定は 2(裏面を描かない)です。Inspector には出ません。 |
| `_ZWrite` | __zw | `Float` | `1.0` | `[HideInInspector]` | 深度を書くかの切り替えです。URP の Lit の Z Write と同じ意味です。Inspector には出ません。 |
| `_AlphaToMask` | __alphaToMask | `Float` | `0.0` | `[HideInInspector]` | Alpha to Coverage の切り替えです。URP の Lit と同じ意味です。Inspector には出ません。 |
| `_AddPrecomputedVelocity` | _AddPrecomputedVelocity | `Float` | `0.0` | `[HideInInspector]` | 事前に計算した速度を加えるかの切り替えです。URP の Lit と同じ意味で、モーションベクターの描画に使います。Inspector には出ません。 |
| `_ReceiveShadows` | Receive Shadows | `Float` | `1.0` | `[HideInInspector]` | 影を受けるかの切り替えです。URP の Lit の Receive Shadows と同じ意味です。Inspector には出ません。 |
| `_QueueOffset` | Queue Offset | `Float` | `0.0` | `[HideInInspector]` | 描画の順番(Render Queue)をずらす量です。URP の Lit の Priority と同じ意味です。Inspector には出ません。 |
| `_QueueControl` | Queue Control | `Float` | `0.0` | `[HideInInspector]` | Render Queue を Material 側の値で決めるかの切り替えです。URP の Lit と同じ意味です。Inspector には出ません。 |
| `_RadialGlobal_RadialScale` | _RadialGlobal_RadialScale | `Float` | `1` | `[HideInInspector]` | Radial の写像の全体の倍率です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_Mode` | _RadialGlobal_Mode | `Float` | `2` | `[HideInInspector]` | Radial の写像の種類を表す値です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_LinearRadius` | _RadialGlobal_LinearRadius | `Float` | `10` | `[HideInInspector]` | カメラの近くで、線形のまま描く範囲の半径(論理 m)です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_Log2ViewScale` | _RadialGlobal_Log2ViewScale | `Float` | `0` | `[HideInInspector]` | 画角の倍率 *M* の log2 です(`EffectiveLog2ViewScale` と同じ値)。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_EyeRelative` | _RadialGlobal_EyeRelative | `Vector` | `(0, 0, 0, 0)` | `[HideInInspector]` | 写像の中心から見た、目の位置の仮数です(xyz)。w は有効かどうかを表します。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_EyeRelativeExponent` | _RadialGlobal_EyeRelativeExponent | `Float` | `0` | `[HideInInspector]` | `_RadialGlobal_EyeRelative` の指数です。巨大な座標を `float` に丸めずに渡すために、仮数と指数に分けています。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_ViewRow0` | _RadialGlobal_ViewRow0 | `Vector` | `(1, 0, 0, 0)` | `[HideInInspector]` | World からカメラへの回転の 1 行目です(移動は含まず、Unity の Z 反転を含みます)。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_ViewRow1` | _RadialGlobal_ViewRow1 | `Vector` | `(0, 1, 0, 0)` | `[HideInInspector]` | World からカメラへの回転の 2 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_ViewRow2` | _RadialGlobal_ViewRow2 | `Vector` | `(0, 0, -1, 0)` | `[HideInInspector]` | World からカメラへの回転の 3 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_UseRadialTransform` | _RadialGlobal_UseRadialTransform | `Float` | `0` | `[HideInInspector]` | この描画に Radial の写像を使うかを表す値です。0 は使わない、-1 は VFX 用でカメラごとの共有の値を読みます。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。変換した Shader がこの名前を宣言していることが、Omni が Radial に対応した Shader と見なす条件です。 |
| `_RadialGlobal_RadialTransformRelative` | _RadialGlobal_RadialTransformRelative | `Vector` | `(0, 0, 0, 0)` | `[HideInInspector]` | オブジェクトの位置の、写像の中心から見た仮数です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_RadialTransformExponents` | _RadialGlobal_RadialTransformExponents | `Vector` | `(0, 0, 0, 0)` | `[HideInInspector]` | オブジェクトの位置などの指数です。`_RadialGlobal_RadialTransformRelative` と組で使います。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_RadialTransformBasisRow0` | _RadialGlobal_RadialTransformBasisRow0 | `Vector` | `(1, 0, 0, 0)` | `[HideInInspector]` | オブジェクトの回転と拡大の行列の 1 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_RadialTransformBasisRow1` | _RadialGlobal_RadialTransformBasisRow1 | `Vector` | `(0, 1, 0, 0)` | `[HideInInspector]` | オブジェクトの回転と拡大の行列の 2 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_RadialTransformBasisRow2` | _RadialGlobal_RadialTransformBasisRow2 | `Vector` | `(0, 0, 1, 0)` | `[HideInInspector]` | オブジェクトの回転と拡大の行列の 3 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_RadialTransformNormalRow0` | _RadialGlobal_RadialTransformNormalRow0 | `Vector` | `(1, 0, 0, 0)` | `[HideInInspector]` | 法線を変換する行列の 1 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_RadialTransformNormalRow1` | _RadialGlobal_RadialTransformNormalRow1 | `Vector` | `(0, 1, 0, 0)` | `[HideInInspector]` | 法線を変換する行列の 2 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_RadialTransformNormalRow2` | _RadialGlobal_RadialTransformNormalRow2 | `Vector` | `(0, 0, 1, 0)` | `[HideInInspector]` | 法線を変換する行列の 3 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。 |
| `_RadialGlobal_UseRigidAnchor` | _RadialGlobal_UseRigidAnchor | `Float` | `0` | `[HideInInspector]` | 剛体の基準点を使うかの切り替えです。0 は使いません。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。細かい挙動は未確認です。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
