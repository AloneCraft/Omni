---
description: "URP の Lit と同じ意味のプロパティと、Omni が内部で設定する `_RadialGlobal_*` の一覧です。"
---
`_RadialGlobal_*` は Omni が描画のたびに設定する内部の値で、Inspector には出ません。Material から手で変えないでください。

<!-- members -->

### _BaseMap

ベースカラーのテクスチャ(Inspector では Albedo)です。URP の Lit の Base Map と同じ意味です。

### _PlanetAlbedoTiles

惑星の地表用に、分けた色のテクスチャを 2DArray でまとめたものです。Omni の地表の生成が設定します。通常の Material では空のままにします。

### _PlanetTileLayout

`_PlanetAlbedoTiles` の分け方です。x と y が横と縦の枚数、z と w がタイルの縁のにじみを避けるための余白と縮小率です。Omni が設定するので触らないでください。

### _BaseColor

ベースカラー(Inspector では Color)です。URP の Lit の Base Map の色と同じ意味です。

### _Cutoff

アルファクリップのしきい値です。URP の Lit の Alpha Clipping の Threshold と同じ意味です。

### _Metallic

金属度です。URP の Lit の Metallic と同じ意味です。

### _Smoothness

滑らかさです。URP の Lit の Smoothness と同じ意味です。

### _MetallicGlossMap

金属度と滑らかさのテクスチャです。URP の Lit の Metallic Map と同じ意味です。

### _SpecColor

スペキュラの色です。URP の Lit の Specular Color と同じ意味です。シェーダーを切り替えても値を失わないために持っています。

### _SpecGlossMap

スペキュラのテクスチャです。URP の Lit の Specular Map と同じ意味です。シェーダーを切り替えても値を失わないために持っています。

### _SpecularHighlights

スペキュラのハイライトの切り替えです。URP の Lit の Specular Highlights と同じ意味です。Inspector には出ません。

### _EnvironmentReflections

環境の反射の切り替えです。URP の Lit の Environment Reflections と同じ意味です。Inspector には出ません。

### _BumpMap

法線マップです。URP の Lit の Normal Map と同じ意味です。

### _BumpScale

法線マップの強さです。URP の Lit の Normal Map の強さと同じ意味です。

### _OcclusionMap

オクルージョンのテクスチャです。URP の Lit の Occlusion Map と同じ意味です。

### _OcclusionStrength

オクルージョンの強さです。URP の Lit の Occlusion Map の強さと同じ意味です。

### _EmissionMap

発光のテクスチャです。URP の Lit の Emission Map と同じ意味です。

### _EmissionColor

発光の色です(HDR)。URP の Lit の Emission Color と同じ意味です。黒のときは発光しません。

### _WorkflowMode

金属とスペキュラのどちらの流儀で使うかを表す値です。URP の Lit の Workflow Mode と同じ意味です。Inspector には出ません。

### _Surface

不透明か透明かを表す値です。URP の Lit の Surface Type と同じ意味です。Inspector には出ません。

### _Blend

透明のときの合成の種類です。URP の Lit の Blending Mode と同じ意味です。Inspector には出ません。

### _AlphaClip

アルファクリップの切り替えです。URP の Lit の Alpha Clipping と同じ意味です。Inspector には出ません。

### _SrcBlend

合成の元の係数です。URP の Lit と同じ意味で、Surface と Blend から決まります。Inspector には出ません。

### _DstBlend

合成の先の係数です。URP の Lit と同じ意味で、Surface と Blend から決まります。Inspector には出ません。

### _Cull

どの面を描かないかの値です。URP の Lit の Render Face と同じ意味です。既定は 2(裏面を描かない)です。Inspector には出ません。

### _ZWrite

深度を書くかの切り替えです。URP の Lit の Z Write と同じ意味です。Inspector には出ません。

### _AlphaToMask

Alpha to Coverage の切り替えです。URP の Lit と同じ意味です。Inspector には出ません。

### _AddPrecomputedVelocity

事前に計算した速度を加えるかの切り替えです。URP の Lit と同じ意味で、モーションベクターの描画に使います。Inspector には出ません。

### _ReceiveShadows

影を受けるかの切り替えです。URP の Lit の Receive Shadows と同じ意味です。Inspector には出ません。

### _QueueOffset

描画の順番(Render Queue)をずらす量です。URP の Lit の Priority と同じ意味です。Inspector には出ません。

### _QueueControl

Render Queue を Material 側の値で決めるかの切り替えです。URP の Lit と同じ意味です。Inspector には出ません。

### _RadialGlobal_RadialScale

Radial の写像の全体の倍率です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_Mode

Radial の写像の種類を表す値です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_LinearRadius

カメラの近くで、線形のまま描く範囲の半径(論理 m)です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_Log2ViewScale

画角の倍率 *M* の log2 です(`EffectiveLog2ViewScale` と同じ値)。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_EyeRelative

写像の中心から見た、目の位置の仮数です(xyz)。w は有効かどうかを表します。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_EyeRelativeExponent

`_RadialGlobal_EyeRelative` の指数です。巨大な座標を `float` に丸めずに渡すために、仮数と指数に分けています。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_ViewRow0

World からカメラへの回転の 1 行目です(移動は含まず、Unity の Z 反転を含みます)。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_ViewRow1

World からカメラへの回転の 2 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_ViewRow2

World からカメラへの回転の 3 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_UseRadialTransform

この描画に Radial の写像を使うかを表す値です。0 は使わない、-1 は VFX 用でカメラごとの共有の値を読みます。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。変換した Shader がこの名前を宣言していることが、Omni が Radial に対応した Shader と見なす条件です。

### _RadialGlobal_RadialTransformRelative

オブジェクトの位置の、写像の中心から見た仮数です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_RadialTransformExponents

オブジェクトの位置などの指数です。`_RadialGlobal_RadialTransformRelative` と組で使います。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_RadialTransformBasisRow0

オブジェクトの回転と拡大の行列の 1 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_RadialTransformBasisRow1

オブジェクトの回転と拡大の行列の 2 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_RadialTransformBasisRow2

オブジェクトの回転と拡大の行列の 3 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_RadialTransformNormalRow0

法線を変換する行列の 1 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_RadialTransformNormalRow1

法線を変換する行列の 2 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_RadialTransformNormalRow2

法線を変換する行列の 3 行目です。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。

### _RadialGlobal_UseRigidAnchor

剛体の基準点を使うかの切り替えです。0 は使いません。Omni が描画のたびに設定する内部の値です。利用者は触らないでください。細かい挙動は未確認です。
