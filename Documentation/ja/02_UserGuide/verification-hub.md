---
id: guide.verification-hub
status: draft
description: "Verification Hub(Hub.unity)で、導入した環境の描画を確かめる手順。Case・Preset・Execution Path の切り替え、A/B の比較、Capture の保存先、機能別 Scene の見方。"
---
# Verification Hub で描画を確かめる

本体を導入した環境では、[Quick Start](../01_QuickStart/sample-scene.md) を使って表示を確認します。以下の Hub と機能別シーンは Omni 開発プロジェクトの検証資産です。

## 目的

導入した環境(Unity、URP、Graphics API)で、Omni の描画が合っているかを、実際の画像と数値で確かめます。結果は画像と JSON で保存されるので、不具合を報告するときの証拠にもなります。

## 使う場面

- Omni を入れた後で、遠くの物が正しく描かれるかを確かめたいとき。
- Unity や URP の版を変えた後で、描画が変わっていないかを確かめたいとき。
- 期待した表示にならず、原因を絞りたいとき。

## 操作

1. プロジェクトの Render Pipeline Asset を URP にします。
2. `Assets/Developer/Verification/Core/Hub.unity` を開きます。
3. Play Mode へ入ります。
4. 画面左上のパネルで、ケース(Case)、プリセット(Preset)、実行経路(Execution Path)、レンダラー(Renderer)を選びます。
5. A と B で、必要な機能をすべて有効にした絵と、選んだ診断の機能だけを無効にした絵を、同じ時刻で比べます。
6. 「撮影」(Capture)で、今の画像と結果の JSON を保存します。

結果の保存先は次のとおりです。

| 実行の場所 | 保存先 |
| --- | --- |
| Editor | プロジェクトの `Logs/OmniRenderingRegression` |
| Player | `Application.persistentDataPath/OmniRenderingRegression` |

画像だけで判断せず、結果の `status`、`reason`、要求した Renderer、実際に選ばれた Renderer、描いた物の数も確かめてください。

## 設定項目

画面の言葉は、Editor の言語に合わせて日本語か英語で出ます。パネルの題は「Omni 描画回帰テスト」(英語は Omni Rendering Regression)です。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| ケース(Case) | 確かめる項目。名前の先頭の英字は分野で、DEP は深度、SHD は影、VFX はパーティクルです。ほかに BUF、MOT、ALP、LIT、SCL、DEC、ECS、CAM、ED の系列があります | 画面で確かめてください | 系列ごとのケース |
| プリセット(Preset) | Camera の尺度と、近距離・遠距離の範囲。P-STD は標準の人間の大きさです | 画面で確かめてください | ケースごとのプリセット |
| 実行経路(Execution Path) | 物の作り方と描き方。GameObject、ECS/Omni BRG、VFX、ECS/VFX hybrid、Entities Graphics | 画面で確かめてください | 環境で使える経路 |
| レンダラー(Renderer) | 確かめる URP の Renderer。Forward と Forward+ を比べて合否を決めます | 画面で確かめてください | Forward、Forward+ |
| 診断マスク(Diagnostic Mask) | 有効にする描画機能を絞ります。差の原因を探すときに使います | 画面で確かめてください | 描画機能の組み合わせ |
| A(基準)、B(候補) | A は必要な機能をすべて有効にします。B は選んだ診断の機能だけを無効にします | 画面で確かめてください | A、B |
| 再生、一時停止、巻き戻し、コマ送り | 決定的な時計を操作します。巻き戻しは最初へ戻し、コマ送りは固定の 1 コマだけ進めます | 画面で確かめてください | 4 つの操作 |
| 撮影(Capture) | 画面、深度、Forward と Forward+ の差の画像を保存し、合否を採点します | なし | なし |

パネルの項目の既定値は、画面で確かめていません。実際の画面を見て、このページを直してください。

画面の状態表示には、要求した Renderer と、実際に選ばれた Renderer が別々に出ます。

## 設定を変えたときの結果

- Smoke、Regression、Stress、Performance は、Scene の複製ではなく、Case、Preset、Renderer、Execution Path、インスタンス数の組み合わせです。同じ Scene と同じ判定の基準を使います。
- 判定は 3 つです。`Passed` は、その Case で決めた測定が許容の範囲に入っていることです。`Unsupported` は、選んだ Renderer や Execution Path を、今の環境で確かめられないことです。`Failed` は、Scene、描いた物、Renderer の選択、測定値のどれかが条件を満たさないことです。
- 背景だけが一致した画像は、合格の根拠にしません。`renderedSampleCount` と、対象の物が実際に描かれていることを、先に確かめてください。

## ほかの機能との関係

- Hub は専用の URP Asset(`Settings/OmniVerification_URP.asset`)を使います。Play の間だけ、有効な URP Asset をこれへ切り替え、Play が終わると元へ戻します。プロジェクトの Quality と Graphics の設定は書き換えません。
- ECS の経路(`ECS` 系列、ECS/Omni BRG、ECS/VFX hybrid)には `com.unity.entities` が要ります。VFX の経路には `com.unity.visualeffectgraph` が要ります。無い環境では、これらの経路は理由つきの `Unsupported` になります。
- 対数レンダリングの切り替えは [Omni Manager の全体](omni-manager.md) で行います。Player で Hub を確かめるときは、先に対数へ切り替えます。

### Player で確かめるとき

ビルドの前に、次を行います。

1. Omni Manager で対数レンダリングへ切り替えます。
2. Camera MotionVectors と SSAO の Shader が Omni 版へ接続されていることを、Shaders タブの「Camera MotionVectors / SSAO」の欄で確かめます。手順 1 の切り替えが、自動で接続します。他の人が URP 標準以外の値を設定していた場合は、上書きされません。Omni Manager 上部の警告を確かめ、欄の中の「Omni Shaderを導入」を押します。接続していないと、RadialCamera を含む Scene のビルドは、理由を示して止まります。
3. Project Settings の Quality で品質レベルを 1 つ足し、Render Pipeline Asset に `Settings/OmniVerification_URP.asset` を設定します。URP は、ビルドの対象の品質レベルの URP Asset だけを見て、Shader の variant を間引きます。これが無いと、Hub が再生中に切り替える専用 Asset の機能(Decal など)の variant が間引かれ、Player で Decal がマゼンタのエラー表示になります。
4. Build Settings に `Hub.unity` を入れてビルドします。

Player では、画面左上のパネルから操作します。

## 機能別 Scene(Examples)

ここで挙げる `Verification/Examples` は開発プロジェクト内の検証Sceneです。配布版で開ける例は、[Quick Startサンプル](../01_QuickStart/sample-scene.md)にあります。

Hub の結果を小さい構成に切り分けるための Scene が `Assets/Developer/Verification/Core/Examples` にあります。各 Scene は、単独で開いて、Scene View と Play の両方で確かめられます。総合の確認は Hub から始め、原因を絞るときにこれを使います。

名前の前の部分が、確かめる内容です。

| 名前の始まり | 確かめる内容 |
| --- | --- |
| `Precision_` | 原点から遠い場所での形の崩れ |
| `Depth_` | 重なった面の前後 |
| `Distance_` | 近い所から遠い所までの見え方 |
| `Scale_` | mm から惑星の大きさまでの形 |
| `LargeObject_` | 大きな物の近くの輪郭 |
| `Lighting_` | 遠い光源、影、反射 |
| `Decal_` | Decal の投影範囲 |
| `Vfx_` | VFX の出力の種類 |
| `Shader_` | 標準の URP の Shader を 1 つずつ。対応は [シェーダーの管理](shaders.md) |
| `ShaderGraph_` | URP 同梱の Shader Graph を 1 つずつ |
| `GraphEffect_` | Shader Graph で作った効果の見本。[Shader Graph](shader-graph.md) |
| `Coordinates_` | Logical Transform の親子 |
| `Terrain_` | 地形と植生 |
| `Texture_` | 高い View Scale でのテクスチャ |
| `Axes_` | 条件を 1 つずつ変えた比較 |
| `Rendering_` | 近い物の標準との一致 |

最初の比較の Scene は `Distance_FarSurfaceSeparation.unity` です。Project ウィンドウでダブルクリックすると、共通の Scene `3Cameras.unity` も一緒に開きます。Play の前の Game View に、標準の Unity、Omni の対数、CPU の見本を、同じ視点で並べて表示します。上の段は、50 km 先で 472 m 離れた 2 つの面です。青い面の内側に、奥の緑が出るかを見ます。下の段は、12 m 先の近い距離で、比べるための対照です。

3 列の撮影の結果は `image-comparison.txt` に記録されます。輪郭は、背景と前景の境界で、相手側のいちばん近い輪郭までの距離を測ります。色の差は CIEDE2000 で測り、5 以上を診断の目安にします。

## 注意

- Hub は、描画の合否を判定する道具です。見た目を整える設定は、Omni Manager と各 Component で行います。
- 比べる Scene の対数の列は、保存した Material を、Scene を開いている間だけ対数版へ差し替えます。Scene の変更にはなりません。比較の Scene を開いている間は、Omni Manager の「開いているシーン」の対数への切り替えは、理由を示して止まります。比較の Scene を閉じてから切り替えてください。
- Windows と Direct3D 12 以外の環境は、確かめていません。確かめた範囲は [対応環境](platforms.md) を見てください。
- 描画の不具合を報告するときは、Omni Manager の「Report Issue」から、撮影した画像と一緒に提出できます。

## 関連

- [基本操作](basic-operations.md)
- [Omni Manager の全体](omni-manager.md)
- [シェーダーの管理](shaders.md)
- [クイックスタート: 環境を確かめる](../01_QuickStart/check-environment.md)
