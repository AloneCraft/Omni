---
id: technical.shadows
status: draft
description: "影を落とす側(ShadowCaster)と受ける側が同じ物理の位置で計算されること、Screen Space Shadows の差し替え、影の Culling、Virtual Shadow Maps の範囲と状態。"
---
# シャドウの処理

Omni の対数描画では、影は写像前の物理の位置で作り、物理の位置で引きます。このページは、影を落とす側と受ける側の空間、Screen Space Shadows の扱い、影の Culling、Virtual Shadow Maps(仮想シャドウマップ)の範囲を定義します。

## 描画カメラと ShadowCaster の空間を切り替える

ライトと遮蔽物を固定し、カメラだけを動かします。物理位置から作った影の床上の座標を、表示位置を混ぜた場合と比べてください。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit&amp;topic=shadow" title="描画カメラと ShadowCaster の空間を切り替える" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=Lit&topic=shadow)

## 要点

- 影を落とす側(ShadowCaster の Pass)は写像をかけず、物理の位置でシャドウマップを描きます。受ける側も、画素ごとに戻した物理の位置で影の座標を作ります。両者は同じ関数 `OmniRadialShadowPhysicalPosition` を使います。
- URP の Screen Space Shadows は、深度バッファから位置を戻してシャドウマップを引くので、写像後の深度のままでは影が消えます。Omni は、生成した Radial 対応のシェーダーへ差し替えます。差し替えられない場合は Player のビルドを止めます。
- Virtual Shadow Maps は、主光源(Directional)の影を広い距離で細かく描く Omni の Renderer Feature です。既定では無効で、Scene ごとに有効にします。

## 記号

| 記号 | 意味 | 空間 |
| --- | --- | --- |
| $\mathbf{p}_{\text{phys}}$ | $(\mathbf{P} - \mathbf{E}) + \mathbf{c}_{\text{unity}}$。影の計算に使う位置 | 物理の位置 |
| $\mathbf{c}_{\text{unity}}$ | Unity の Camera の位置(`_WorldSpaceCameraPos`) | Unity のワールド座標 |
| $S$ | URP の影の行列(ワールド座標から影の座標へ) | |
| $\mathbf{p}'$ | 写像後の位置(ラスタの位置) | 描画空間 |

## 定義

### 影を落とす側

$$
\mathbf{x}_{\text{shadow}} = \operatorname{Clamp}\!\left(P_{\text{light}}\,\operatorname{Bias}\!\left(\mathbf{p}_{\text{phys}},\, \mathbf{n},\, \mathbf{l}\right)\right)
$$

- 位置は $\mathbf{p}_{\text{phys}}$ です。写像はかけません。
- 法線 $\mathbf{n}$ は写像前の法線、光の向き $\mathbf{l}$ は Directional では光の向き、点光源・スポットライトでは $\operatorname{normalize}(\mathbf{L} - \mathbf{p}_{\text{phys}})$ です。
- $\operatorname{Bias}$ と $\operatorname{Clamp}$ は URP の `ApplyShadowBias` と `ApplyShadowClamping` です。

変換したシェーダーの ShadowCaster の Pass は、URP 標準の `ShadowCasterPass.hlsl` を Omni の置き換え(`RadialShadowCasterPass.hlsl`)へ差し替えます。独自のシェーダーの ShadowCaster の Pass では、`TransformObjectToWorld` と `GetVertexPositionInputs` を物理の位置を返すよう差し替えます。Shader Graph の ShadowCaster も同じ位置へそろえます。

### 影を受ける側

$$
\mathbf{s} = S\,\mathbf{p}_{\text{phys}}
$$

- 受ける側の画素の位置は写像後です。写像は Camera からの距離で縮める割合が変わるので、写像後の位置で影の座標を作ると、Camera が動くたびに影が地面の上を滑ります。そのため、影の座標は物理の位置から作ります。
- $\mathbf{p}_{\text{phys}}$ は**画素ごと**に戻した値を使います([ライティングを評価する空間](lighting-space.md#位置))。頂点で作った影の座標を補間すると、大きな三角形では元の面上の別の点を指すためです。
- Screen Space Shadows を使う場合(`_MAIN_LIGHT_SHADOWS_SCREEN`)は、画面の影の画像を画素の位置で引きます。この画像はラスタの画素(写像後)と同じ画面の座標なので、物理の位置へは直しません。

影を落とす側と受ける側が同じ式を使うので、安全域の外で Unity の `Transform` が写しになっていても、両者と URP の影の行列は同じ空間にそろいます。

### Screen Space Shadows

URP の Screen Space Shadows(Renderer Feature)は、深度バッファから `unity_MatrixInvVP` でワールドの位置を戻し、その位置でシャドウマップを引きます。深度バッファには写像後の深度が入っているので、このままでは影が引けず消えます。

Omni は、Feature が持つシェーダーの参照を、生成した Radial 対応のシェーダー(`Hidden/Omni/Radial Screen Space Shadows`)へ差し替えます。このシェーダーは位置を次のように戻します。

1. 逆投影と Camera の回転だけで、写像後の Camera からの差を戻す
2. 逆写像で論理空間の差にする(仮数と指数のまま)
3. 指数をそろえて「中心 − ワールドの原点」を足し、ワールドの位置にする

絶対のワールド座標を途中で作りません。小さな写像後の距離を大きな絶対の位置へ足してから引くと、失われた仮数の桁を逆写像が増幅するためです。対数描画を使わない Camera では、URP の元の計算をそのまま使います。

- 差し替えていない有効な Screen Space Shadows の Feature がある場合、`RadialCamera` を含む Player のビルドを止めます(Fail Closed)。
- URP 側の形(置き換えの目印、Feature の型と項目)が想定と違う場合は、何も書かずに止めます。ほかの所有者のシェーダーは上書きしません。

### 影の Culling

URP は、影を落とす物を光の錐台と境界の重なりで選びます。写像後の境界(Camera の近く)だけを渡すと、物理の位置にある物が選ばれず影が欠けます。

- 影のある Directional Light があるとき、Unity の標準のカリングへ渡す境界に、写像前(物理)の範囲も含めます。
- 影のある点光源・スポットライトがあるとき、URP は Unity の `Transform` の位置で錐台を判定します。その間だけ、安全域の外の MeshRenderer と光源の `Transform` を、描画する Camera ごとに「Unity の Camera の位置 + 論理空間の差」へ置きます(表示のための写し。Logical の正本は変えません)。
- Scene BRG は、Camera 以外の view(影など)では、写像後の位置を平面で判定できないので、すべての常駐の物を出します。

## Virtual Shadow Maps

Virtual Shadow Maps(`OmniVirtualShadowsFeature`)は、主光源の影の縁が、近くでも遠くでも画素の大きさ程度の細かさになるよう、ページ式の仮想シャドウマップで描く Renderer Feature です。結果は URP の画面の影(`_ScreenSpaceShadowmapTexture`、`_MAIN_LIGHT_SHADOWS_SCREEN`)へ書くので、URP Lit、Omni の生成したシェーダー、画面の影を受け取る独自のシェーダーは、変えずに受け取れます。

### 範囲

| 項目 | 値 |
| --- | --- |
| 対象の光源 | 主光源(Directional)だけ |
| 対象の Camera | Game の主カメラ(`Camera.main`)。Scene View やほかの Camera は URP のカスケード影のまま |
| 段の数 | 16。段 0 の半幅 4 m から、1 段ごとに 2 倍(段 15 の半幅は約 131 km) |
| 1 段の仮想の大きさ | 128 × 128 ページ、1 ページ 128 × 128 テクセル(16 384² テクセル) |
| 物理ページの置き場 | 既定 64 × 64 ページ(8192² の深度。32 bit で 256 MB) |
| 1 フレームに描くページ | 既定 64(要求されたページの半分以上が無いときは上限を外す) |
| 1 画素あたりのテクセル | 既定 1.33 |

### 座標

- ページの格子は、光の向きの座標で、Camera の Logical の位置に固定します。Unity の座標に固定すると、世界の側を動かす Scene で Camera が動くたびに物と格子がずれるためです。
- 位置を $2^{16}$ m の区画の番号と区画の中の位置に分け、区画の中の位置を倍精度で使います。原点から $2^{40}$ m を超える位置は倍精度で格子を表せないので、使わずに警告します(URP のカスケード影のまま)。
- 影を落とす物は、URP の ShadowCaster と同じく物理の位置で描きます。受ける側は、深度から物理の位置を戻して引きます(上の Screen Space Shadows と同じ戻し方)。

### 有効にする

- 既定は無効です。`OmniVirtualShadowsSceneSwitch` がある Scene だけで働きます。Feature の「全ての Scene で使う」を有効にすると、すべての Scene で働きます。
- 使えないとき(ランダム書き込みが無い、WebGPU、主光源が無い、影が無い)は何もせず、URP のカスケード影のままにして、理由を 1 回だけ警告します。もっともらしい影は作りません。
- 動く物・形が変わる物には `OmniVirtualShadowDynamicCaster` を付けます。範囲が 1 mm 以上動くと、重なるページを描き直します。

### 状態

Virtual Shadow Maps は、開発の Editor の検証の Scene とデモで確かめた段階です。次は確かめていない、または分かっている制限です(2026-11-12 の記録)。

- Windows の Player での受入は済んでいません。
- 負荷(ページを描く時間、置き場のメモリ)は測っていません。
- 影の縁のぼかし(柔らかい影)はありません。
- Virtual Geometry の地形・Mesh は、ページへ影を落としません。
- Scene BRG の物が欠けなくページへ描かれているかは、細かく確かめていません。

## 実装の式

- 物理の位置: 論理空間の差の仮数に $2^{\operatorname{clamp}(e, -80, 80)}$ を掛けて `float` に戻し、`_WorldSpaceCameraPos` を足します。影の錐台の外の遠い物で、無限大を ShadowCaster へ渡さないための制限です。
- 受ける側の影の座標は、画素で戻した物理の位置から `TransformWorldToShadowCoord` で作ります(`OmniGetFragmentShadowCoordTrue`)。頂点で作る場合は、頂点シェーダーが保存した物理の位置を使います(`OmniGetShadowCoordTrue`)。

## 限界

- 影の比較の画像が一致しても、影が正しい証拠にはなりません。Omni の検証は、巨大な移動の前後で影の画素の数が一致することを、影のありとなしの対照で確かめます。
- 点光源・スポットライトの影の Culling のための写しは、影のある追加ライトがある間だけ置きます。
- Virtual Shadow Maps の範囲と状態は、上の「状態」のとおりです。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 受ける側の影の座標 | `Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl` | 冒頭の注記、`OmniGetShadowCoordTrue`、`OmniGetFragmentShadowCoordTrue` |
| 影を落とす側の Pass | `Assets/Omni/Core/Runtime/Sharders/RadialShadowCasterPass.hlsl` | `GetShadowPositionHClip` |
| 独自のシェーダーの ShadowCaster の差し替え | `Assets/Omni/Core/Runtime/Sharders/RadialShadowCasterHooks.hlsl` | `OmniRadialShadowCasterVertexPositionInputs` |
| 物理の位置 | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | `OmniRadialShadowPhysicalPosition`、`OmniRadialObjectToLogicalCameraRelative` |
| Screen Space Shadows の位置の戻し方 | `Assets/Omni/Core/Runtime/Sharders/RadialScreenSpaceShadows.hlsl` | `OmniRadialScreenShadowsWorldPosition`、`OmniRadialScreenShadowsReconstructWorldPosition` |
| Shader Graph の ShadowCaster | `Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl` | `OmniRadialShadowVertexPositionInputs` |
| 影の Culling、Screen Space Shadows の Fail Closed | `DevelopmentDocs/OmniUniversalInvariants.md` | 「座標と有限値への変換」「描画と照明」 |
| Culling の境界に物理の範囲を含める | `Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs` | `ResolveIncludeUnwarpedCullingVolume`、`EncapsulateShadowedAdditionalLights` |
| Virtual Shadow Maps の設定と範囲 | `Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowsFeature.cs`、`OmniVirtualShadowClipmap.cs`、`OmniVirtualShadowsSceneSwitch.cs` | `Settings`、`OmniVirtualShadowSettings.Default`、`m_EnabledByDefault`、`TrySplitLattice` |
| Virtual Shadow Maps の設計と状態 | `DevelopmentDocs/Plans/0.1.0/VirtualShadowMaps.md` | 「座標」「組み込みの状態」「分かっている異常・まだ確かめていないこと」 |

## 関連

- [ライティングを評価する空間](lighting-space.md): 物理の位置と法線
- [深度バッファと深度の精度](depth.md): 深度から位置を戻す方法
- [影](../02_UserGuide/shadows.md): 利用者向けの説明
- [OmniVirtualShadowsSceneSwitch](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadows-scene-switch.md)、[OmniVirtualShadowDynamicCaster](../APIReference/CSharp/Runtime/lighting/omni-virtual-shadow-dynamic-caster.md): Virtual Shadow Maps の部品
- [Renderer Feature](../04_DeveloperGuide/renderer-features.md): Renderer Feature の組み込み
