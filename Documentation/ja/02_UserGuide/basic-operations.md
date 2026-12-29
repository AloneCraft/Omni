---
id: guide.basic-operations
status: draft
description: "Omni の日常の流れ(Scene を作る、対数レンダリングへ切り替える、物を置く、確かめる、ビルドする)と、標準と対数を行き来するときに保たれるもの。"
---
# 基本操作

Omni の日常の作業は、5 つの手順の繰り返しです。このページは、その流れと、標準レンダリングと対数レンダリングを行き来するときに何が保たれるかを説明します。

![日常の流れ。1 Scene を作る、2 描画方式を切り替える、3 物を置く、4 確かめる、5 ビルドする。4 から 3 へ戻る点線は、確かめながら置き直すことを表す。](../../Shared/Diagrams/workflow-overview.svg)

## 目的

Omni を使う作業を、順番に迷わず進められるようにします。細かい設定は、各手順からリンクするページにあります。

## 使う場面

- 初めて Omni の Scene を作るとき。
- 作った Scene を、標準レンダリングと対数レンダリングで見比べるとき。
- 対数レンダリングの Scene をビルドするとき。

## 操作

1. **Scene を作る。** 通常の URP の Scene を作ります。物を置く親には、Logical Transform を付けます([Logical Transform](logical-transform.md))。カメラは通常の Unity の Camera のままです。
2. **対数レンダリングへ切り替える。** Scene View の Omni Overlay から Omni Manager を開きます。「対象」を選び、「切り替え先」で「対数レンダリング」を選んで「適用」を押します。確認の画面で内容を見て、「対数レンダリングを適用」を押します([Omni Manager の全体](omni-manager.md))。
3. **物を置く。** Logical Transform の「位置」へ、置きたい場所を入力します。遠い場所へ置くときも、Unity の Transform は Omni が合わせます。
4. **確かめる。** Scene View では、Overlay で標準と対数の見え方を比べます([Scene View の操作](scene-view.md))。Play 中は `RadialCameraToggle` で、同じ視点のまま標準と対数を切り替えられます([カメラの管理](camera.md))。導入先の環境で描画が合っているかは、[Quick Start の Scene](../01_QuickStart/sample-scene.md)で確かめます。
5. **ビルドする。** Build Settings からビルドします。対数が要るビルドでは、Omni がビルドの前に対数版の Shader を作り直します。ビルドの対象は [対応環境](platforms.md) を見てください。

標準レンダリングへ戻すときは、手順 2 で「標準レンダリング」を選び、「標準レンダリングを適用」を押します。

## 設定項目

この手順で選ぶのは、Omni Manager の次の 3 つです。意味と範囲は [Omni Manager の全体](omni-manager.md) にあります。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| 対象 | 切り替える範囲 | 開いているシーン | 開いているシーン、プロジェクト全体(書換可能な Assets) |
| 切り替え先 | 描画方式を選び、「適用」で確認の画面を開く。適用できない理由は下の行に出る | 選択するまでは現在の状態を表示 | 標準レンダリング、対数レンダリング |
| RadialCameraを自動で付ける(開いたScene・Play・Build) | 対数レンダリングの間、Camera へ RadialCamera を自動で付けるか | 切り替えが完了すると自動でオン | オン、オフ |

途中まで切り替わっているときは「混在」と表示されます。標準へ戻す場合は「標準レンダリング」、対数への切り替えを続ける場合は「対数レンダリング」を選び、「適用」で変更内容を確認します。

## 設定を変えたときの結果

標準と対数を行き来するとき、Omni は次のとおりに扱います。

| 対象 | 保たれるもの |
| --- | --- |
| Material のファイル | `Assets/` の普通の Material は複製しません。同じ `.mat` と、Renderer が持つ参照のまま、Shader だけを切り替えます。Package、組み込み、FBX の中などの Material は、複製を作って参照を替えます([マテリアルの管理](materials.md)) |
| Material の値 | テクスチャと Scale・Offset、色、数値、Surface、Alpha Clip、Blend、Cull、ZWrite、Local Keyword、Pass、Instancing、GI、既定または明示した Render Queue |
| 標準へ戻すとき | Material の Shader の欄だけを、元の Shader へ戻します。対数の間に自分で変えた値は残ります |
| Camera | 対数にすると RadialCamera を足して有効にします。標準へ戻すと無効にします。自分で付けた RadialCamera は、削除しません |

詳しくは [マテリアルの管理](materials.md) を見てください。

切り替えは、完了したと表示されるまでは成功と見なされません。処理の後で、Omni Manager が Camera と Material を調べ直し、「標準」「対数」「混在」のどれかを表示します。

## ほかの機能との関係

- 切り替えで作る Shader は、[シェーダーの変換](shader-conversion.md) が作ります。
- 切り替えた Material の状態は、[Materials タブ](omni-manager-materials.md) で見られます。
- 対数レンダリングの中身は、[放射対数写像の定義](../05_TechnicalReference/radial-mapping.md) にあります。

## 注意

- Play 中は、描画方式を切り替えられません。Edit Mode で切り替えます。
- Camera に付いた RadialCamera は、Scene の変更です。ただし、対数レンダリングが記録されている間は、Scene を開くとき、Play を始めるとき、ビルドのときに、Omni が自動で付け直します。Scene が標準の Material のままなら、自動では付けません。
- 標準の Material のまま Logical Transform の下に置いた物は、RadialCamera が有効な Camera の画面には表示されません。先に対数へ切り替えてください。
- `BuildPipeline.BuildPlayer` を自分のスクリプトから呼ぶときは、その前に `Omni.Editor.Build.OmniRadialBuildPreparation.Prepare` を呼びます。呼ばないと、対数版が揃わずビルドが止まることがあります。
- DOTS と Entities Graphics の描画は、Omni 0.1 では対数レンダリングの対象外です。ロード済みの Scene に SubScene があると、切り替えは理由を示して止まります。

## 関連

- [クイックスタート](../01_QuickStart/index.md)
- [Omni Manager の全体](omni-manager.md)
- [マテリアルの管理](materials.md)
- [カメラの管理](camera.md)
- [Verification Hub で描画を確かめる](verification-hub.md)
- [ユーザーガイドの使い方](index.md)
