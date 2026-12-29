---
id: guide.shaders
status: draft
description: "元の Shader と対数版の置き場の対応、対数レンダリングに対応する標準の URP の Shader の一覧(検証用 Scene との対応)、変換の保証の 3 段階(保証済み、検査のみ合格、変換不能)、変換の対象外の Shader。"
---
# シェーダーの管理

対数レンダリングで描くには、Material の Shader が、対数の写像に対応している必要があります。このページは、元の Shader と対数版の対応、標準の URP の Shader のうち Omni が対数版を作る物の一覧、変換の保証の 3 段階を説明します。

## 元の Shader と対数版の対応

Omni は、元の Shader をコピーし、コピーのほうへ対数の処理を足します。元のファイルは変えません。コピーは `Assets/Radial` の下の、元と同じ相対パスに置きます。

| 元の場所 | 対数版の場所 | 例 |
| --- | --- | --- |
| `Assets/` の Shader と Shader Graph | `Assets/Radial/User/` | `Assets/Art/Rock.shader` → `Assets/Radial/User/Art/Rock.shader` |
| `Packages/` の Shader と Shader Graph | `Assets/Radial/Packages/` | `Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader` → `Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader` |
| 書き換えが要る HLSL | `Assets/Radial/Hlsl/` | `Assets/Art/Rock.hlsl` → `Assets/Radial/Hlsl/Assets/Art/Rock.hlsl` |

- **見分け方**: Material で選べる手書きの Shader の対数版は、Shader の名前が `Omni/Radial/` で始まります。例: `Omni/Radial/Art/Rock`。
- **対応**: 対数版の GUID は、元の Shader の GUID から計算します。対応の一覧は保存しません。元を移動しても、対数版を消して作り直しても、Material の参照は切れません。
- **1 対 1**: 元の Shader 1 つに、対数版は 1 つです。同じ Shader を使う Material は、同じ対数版を使います。
- **直すとき**: 元の Shader を直し、[Shaders タブ](omni-manager-shaders.md)の「対数版を更新」を押すか、切り替え直します。Shader Graph は、対数版のファイルを消してから切り替え直します。対数版は手で編集しません。自作の Shader の対数版への編集は、次の更新で上書きされます。同梱の対数版を編集すると、中身が合わないとして使えなくなります。
- **変換できないとき**: 対数版は使わず、Material は診断表示になります。直すか、[代わりの Shader を登録](shader-conversion.md#設定項目)します。

Material の参照がどう替わるかは、[マテリアルの管理の図](materials.md#しくみ)で確かめられます。

**Litを1つ追ってみる。** [変換前後を操作する](../../Shared/Interactive/shader-conversion/index.html)でLitを選び、ForwardLitとShadowCasterを切り替えます。表を読むときは「画面に描く位置」「照明の入力」「影に描く位置」のどれを扱うPassかを確かめてください。

## 目的

自分の Material の Shader が、対数レンダリングで使えるか、使えないときはどうなるかを、先に知れるようにします。

## 使う場面

- 使っている URP の Shader が、対数に対応しているかを確かめるとき。
- Omni Manager に「検査のみ合格」や「変換不能」と出たとき、意味を知りたいとき。
- 検証用の Scene で、Shader ごとの見え方を見たいとき。

## 操作

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

1. 対応の一覧(下の表)で、使っている Shader を探します。
2. 検証用の Scene は、Omni の開発プロジェクトだけにあります。見たいときは、`Assets/Developer/Verification/Core/Examples` の `Shader_NN_名前.unity` を開きます。各 Scene は、左が元の URP、中央が Radial の恒等、右が Radial の対数の 3 列です([Verification Hub で描画を確かめる](verification-hub.md))。
3. 状態は、Omni Manager の「シェーダー」のタブで確かめます([Shaders タブ](omni-manager-shaders.md))。

## 設定項目

### 標準の URP の Shader

Omni が対数版を用意する、標準の URP の手書きの Shader は 17 本です(TerrainLit の 4 本を含む)。ほかに、URP 同梱の Shader Graph 9 本(Autodesk Interactive、Arnold、3ds Max、SpeedTree の版)と、Decal の Shader Graph があります。

| 検証用 Scene | URP の Shader | 種類 |
| --- | --- | --- |
| `Shader_01_BakedLit` | `BakedLit.shader` | 手書き |
| `Shader_02_ComplexLit` | `ComplexLit.shader` | 手書き |
| `Shader_03_Lit` | `Lit.shader` | 手書き |
| `Shader_04_SpeedTree7` | `Nature/SpeedTree7.shader` | 手書き |
| `Shader_05_SpeedTree7Billboard` | `Nature/SpeedTree7Billboard.shader` | 手書き |
| `Shader_06_SpeedTree8` | `Nature/SpeedTree8.shader` | 手書き |
| `Shader_07_ParticlesLit` | `Particles/ParticlesLit.shader` | 手書き |
| `Shader_08_ParticlesSimpleLit` | `Particles/ParticlesSimpleLit.shader` | 手書き |
| `Shader_09_ParticlesUnlit` | `Particles/ParticlesUnlit.shader` | 手書き |
| `Shader_10_SimpleLit` | `SimpleLit.shader` | 手書き |
| `Shader_11_SpatialMappingOcclusion` | `SpatialMappingOcclusion.shader` | 手書き |
| `Shader_12_SpatialMappingWireframe` | `SpatialMappingWireframe.shader` | 手書き |
| `Shader_13_TerrainLit` | `Terrain/TerrainLit.shader` | 手書き(TerrainLit の 4 本の 1 つ) |
| `Shader_14_TerrainLitAdd` | `Terrain/TerrainLitAdd.shader` | 手書き(同上) |
| `Shader_15_TerrainLitBase` | `Terrain/TerrainLitBase.shader` | 手書き(同上) |
| `Shader_16_TerrainLitBasemapGen` | `Terrain/TerrainLitBasemapGen.shader` | 手書き(同上) |
| `Shader_17_Unlit` | `Unlit.shader` | 手書き |
| `ShaderGraph_AutodeskInteractive` | `AutodeskInteractive.shadergraph` | Shader Graph |
| `ShaderGraph_AutodeskInteractiveMasked` | `AutodeskInteractiveMasked.shadergraph` | Shader Graph |
| `ShaderGraph_AutodeskInteractiveTransparent` | `AutodeskInteractiveTransparent.shadergraph` | Shader Graph |
| `ShaderGraph_SpeedTree8_PBRLit` | `Nature/SpeedTree8_PBRLit.shadergraph` | Shader Graph |
| `ShaderGraph_SpeedTree9_URP` | `Nature/SpeedTree9_URP.shadergraph` | Shader Graph |
| `ShaderGraph_ArnoldStandardSurface` | `Runtime/Materials/ArnoldStandardSurface/ArnoldStandardSurface.shadergraph` | Shader Graph |
| `ShaderGraph_ArnoldStandardSurfaceTransparent` | `Runtime/Materials/ArnoldStandardSurface/ArnoldStandardSurfaceTransparent.shadergraph` | Shader Graph |
| `ShaderGraph_PhysicalMaterial3DsMax` | `Runtime/Materials/PhysicalMaterial3DsMax/PhysicalMaterial3DsMax.shadergraph` | Shader Graph |
| `ShaderGraph_PhysicalMaterial3DsMaxTransparent` | `Runtime/Materials/PhysicalMaterial3DsMax/PhysicalMaterial3DsMaxTransparent.shadergraph` | Shader Graph |
| `Decal_*`(Decal_ProjectedChecker など) | `Decal.shadergraph`(URP 既定の Decal。URP 既定の `Decal.mat` が使う) | Shader Graph(Decal) |

- Decal の Graph から作る対数版の Shader の名前は、`Omni/Radial/com.unity.render-pipelines.universal/Shaders/Decal` です(URP 原本の `Shader Graphs/Decal` とは別の名前です)。
- 名前が似ているだけの Shader は、対応させません。
- 変換の一覧にない標準の URP の Shader は、似た Shader へ置き換えません。使っている Material は、診断表示になります。

### 各 Shader の役目と、対数化の工夫

対数化で難しいのは、**画面の上の位置と、照明に使う位置が別になる**ことです。画面の上の位置は、距離を縮めた後(写像後)の位置です。照明は、縮める前の本当の位置(物理の位置)で計算しないと、光の向きや影が狂います。Omni は、どの Shader でも、この 2 つを分けて持つように書き換えます。

次の図で、照明を物理の位置で計算した場合(Omni と同じ約束)と、写像後の位置で計算した場合を比べられます。形は同じで、明るさだけが変わります。

<iframe class="omni-interactive" src="../../Shared/Interactive/lighting-space/index.html" title="照明を計算する空間" loading="lazy" height="900"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/lighting-space/index.html)。

すべての Shader に共通する工夫は、次の 3 つです。

- **元の文と完全に一致するときだけ書き換えます。** URP の版ごとに、書き換える場所の元の文を決めてあります。一致しなければ、一部だけ書き換えた Shader は作らず、失敗にします。もっともらしいが正しくない Shader を作らないためです。
- **深度を書くすべての Pass が、同じ深度を書きます。** URP は、先に深度だけを描き、色の Pass で「深度が等しい画素だけを塗る」ことがあります(Depth Priming)。Pass ごとに深度が少しでも違うと、色が塗られず物体が消えます。
- **模様(UV)は、本当の面の上の点を指すように補間します。** 縮めた後の位置で補間すると、模様が面の上で滑ります。

系統ごとの役目と工夫は次のとおりです。

| 系統 | Shader | 役目 | 対数化で特に工夫したこと |
| --- | --- | --- | --- |
| 基本 | `Lit` | 物理ベースの標準の質感 | 画面の位置と照明の位置を分ける。長い三角形のために、交点方式の SubShader を先頭に持つ |
| 基本 | `ComplexLit` | Lit に、透明な上塗り(Clear Coat)などを足した質感 | 画面の位置と照明の位置を分ける |
| 基本 | `SimpleLit` | 軽い計算の質感(物理ベースではない) | Lit と同じ。交点方式の SubShader を持つ |
| 基本 | `BakedLit` | 焼いた光(Lightmap・Light Probe)だけで照らす | 画面の位置と照明の位置を分ける。交点方式の SubShader を持つ |
| 基本 | `Unlit` | 照明を使わない | 画面の位置と深度だけを書き換える。交点方式の SubShader を持つ |
| 粒子 | `ParticlesLit`、`ParticlesSimpleLit`、`ParticlesUnlit` | Particle System の粒子 | URP 17.7 の粒子は、頂点の位置を、Omni が差し替える関数より前に作る。そのままでは深度と選択の Pass だけが縮まず、色が塗られず粒子がほとんど消えた。Omni は、差し替えた関数を使うようにそろえる |
| 木 | `SpeedTree7`、`SpeedTree7Billboard`、`SpeedTree8` | SpeedTree の木と、遠くの板の木 | 木専用の受け渡しの値を、画面の位置と照明の位置に分ける。SRP Batcher に対応しないので、Scene BRG には載せない |
| 地形 | `TerrainLit` | Terrain の地表(4 層まで) | 地表を Omni の patch で描く。patch は Terrain の外で描くので、層の模様と配分の値を TerrainData から自分で写す |
| 地形 | `TerrainLitAdd` | 5 層目からの追加の層 | 同じ深度の規則へそろえる。ただし Omni の patch は 4 層までで、5 層以上の Terrain は Unity の Terrain のまま描く |
| 地形 | `TerrainLitBase` | 遠くを 1 枚の模様(basemap)で描く | 同じ深度の規則へそろえる |
| 地形 | `TerrainLitBasemapGen` | basemap を作る | 地形の Shader の組として写しは作るが、対数の処理は入れない(画面に描く Shader ではないため) |
| AR | `SpatialMappingOcclusion` | 現実の物の形で、後ろを隠す(深度だけを書く) | 深度を書く Pass に、画素ごとに求めた深度をつなぐ |
| AR | `SpatialMappingWireframe` | 現実の物の形を、線で見せる | 同上 |

地形の `DepthNormals` の Pass は、色の Pass と同じ深度を書くように、特に直しています。Depth Priming では、この Pass が先に深度を描くので、ずれると地表の色が落ちるためです。

Shader Graph の 9 本と Decal は、Graph から作った Shader に同じ規則をつなぎます([Shader Graph](shader-graph.md)、[デカール](decals.md))。

### 変換の保証の 3 段階

保証は、変換が再現することを表します。変換の入力が、検証した物と同じなら、検証した物と同じ出力になる、という意味です。見た目が正しいことの保証ではありません。

| 段階 | 意味 | 画面での扱い | 描画とビルド |
| --- | --- | --- | --- |
| 保証済み | Omni が検証した、Unity とパッケージの組と、同じ変換 | 何も表示しない | 使える |
| 検査のみ合格 | 変換の検査は、すべて通った。ただし、Unity やパッケージの版、またはファイルの中身が、検証した物と違い、変換の再現を確かめられない(見た目の誤りが見つかったという意味ではない) | Omni Manager 上部の警告、Console の `[OmniConversion]`、ビルドのログに、版と違うファイルが出る | そのまま使える |
| 変換不能 | 対数へ変換できなかった | その Material は診断表示になる。古い対数版は使わない | 対数を使うビルドは止まる |

- 保証の表を作った環境は、Unity 6000.7.1f1 と、組み込みの `com.unity.render-pipelines.universal-config`(Unity 6.7 の URP テンプレートの既定)の組だけです。
- 判定は、Unity の版の文字列ではなく、ファイルの中身で決まります。6000.7.1f1 と中身が同じファイルなら「保証済み」、違うファイルがあれば「検査のみ合格」です。「検査のみ合格」では、描画とビルドは止まりません。ただし、同梱の変換器と一致しない版の Unity や URP では、判定の前に、対数への切り替えとビルドが始まりません([Omni Manager の全体](omni-manager.md))。
- 古いテンプレートの `universal-config` を、プロジェクトに埋め込んでいる場合は、ShaderLab の Shader が「検査のみ合格」になります。
- 保証の表は、上の手書きの 17 本と、URP 同梱の Shader Graph の 9 本と、VFX のテンプレートの 1 項目に、Unity 6000.7.1f1 と URP 17.7.0 の組で、「保証済み」の記録があります。
- Decal と TMP_SDF-URP の Shader Graph、SSAO、画面の影(`ScreenSpaceShadows`)、地形の小物(`TerrainDetailLit`)の Shader は、今の保証の表では、「検査のみ合格」止まりです。
- 「変換保証表を読めません」と出たときは、Omni を入れ直してください。そのあいだは、保証済みの扱いはしません。

保証の表示は、標準の URP の Shader、URP 同梱の Graph、TextMesh Pro の原本の Graph、VFX にだけ付きます。自作の Shader と Shader Graph には、変換の保証の判定はありません。自作の状態は、Shaders タブの状態のアイコンで確かめます。

### 変換の対象外

| 対象 | 扱い |
| --- | --- |
| URP 標準の 2D の Shader(Sprite と Mesh2D の Lit と Unlit、Sprite Mask)、Renderer2D の内部の Light と Shadow の Shader | 変換せず、診断表示にもしない。標準のまま残る。Omni Manager では「変換不要・対象外」 |
| 物の位置に関わらない手書きの全画面(Fullscreen、Blit)の Shader と、Skybox | 変換の対象に入れない |
| TextMesh Pro の Overlay、Bitmap、Surface、Sprite の Shader(既定の文字は[自動で切り替わる](shader-graph.md#textmesh-pro-の文字)) | 変換せず、拒否する。Mobile 版のものは、標準のまま残る。TMP_SDF-URP の Lit か Unlit の Shader Graph を使うか、`OmniRadialShaderSubstitutes` に代わりの Shader を登録する |
| Deferred 専用の Shader、HDRP、Built-in Render Pipeline の Shader | 対象外(例外は、Unity 組み込みの一部の Particle の Material だけ。[既存のプロジェクトを移す](../03_AdvancedGuide/migrate-existing-project.md)) |
| CGPROGRAM だけの Built-in 形式の Shader | 変換を拒否する。Shader Graph へ移すか、代わりの Shader を登録する |

霧のように深度から距離を求める Fullscreen の Shader Graph も変換します。H2 が有効なときは、画面効果用の透視深度を Scene Depth で読み、物理的な奥行きへ戻します。変換を省くと、遠方の霧が薄く見える場合があります。

## 設定を変えたときの結果

- Unity や URP の版を変えると、一致する変換器が無ければ、対数への切り替えと、対数を使うビルドが始まりません。一致する変換器があっても、中身の違う項目は「検査のみ合格」に変わります。その場合、変換と描画はそのまま使えます。
- Unity や URP が、Omni の検証した範囲(URP と Shader Graph と VFX Graph は 17.7.x、Unity は 6000.7 系)より新しくなると、変換が止まることがあります。Omni は、URP の Shader のソースを文字列として書き換えるためです。Unity 7.0 は、未対応です。

## ほかの機能との関係

- 対数版を作る処理は、[シェーダーの変換](shader-conversion.md)です。
- Material をどう替えるかは、[マテリアルの管理](materials.md)です。
- Shader Graph の使い方は、[Shader Graph](shader-graph.md)にあります。
- URP の標準の Shader を使う VFX は、[VFX Graph](vfx-graph.md)にあります。

## 注意

- SpeedTree の Shader(SpeedTree7、SpeedTree7Billboard、SpeedTree8)は、SRP Batcher に対応しません。使う Renderer は、Scene BRG に載せず、通常の Radial の MeshRenderer の経路で描きます。
- 「保証済み」は、描画の見た目が正しい、という意味ではありません。検証用の Scene で、目で確かめてください。
- Omni は、Shader の対応を、Windows の Direct3D 12 の環境で確かめています。ほかの環境は、[対応環境](platforms.md)を見てください。

## 関連

- [シェーダーの変換](shader-conversion.md)
- [Shaders タブ](omni-manager-shaders.md)
- [マテリアルの管理](materials.md)
- [対応環境](platforms.md)
- [Verification Hub で描画を確かめる](verification-hub.md)
