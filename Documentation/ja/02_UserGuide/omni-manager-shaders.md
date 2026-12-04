---
id: guide.omni-manager-shaders
status: draft
description: "Omni Manager の「シェーダー」タブ。Shader ごとの対数版の状態、視線の警告と「確認済み」、描画効果(Camera Motion Vectors、SSAO)の導入と復元、パッチの無い VFX、自作 Shader の AI への変換の依頼。"
---
# Shaders タブ

「シェーダー」のタブは、Scene や Assets が使う Shader と、その対数版の状態を確かめるタブです。対数版は、上部の切り替えが作るので、作るためのボタンはありません。

診断情報の下に、検出した Unity とプロジェクトの URP、Omni の対応状況が表示されます。Omni の変換器を手動で選ぶ開発者向けの操作は、「判定の詳細」の中にあります。

## 目的

どの Shader の対数版がそろっていて、どれが足りないか、古いか、変換できないかを一覧で確かめます。あわせて、URP の共有の Shader(Camera Motion Vectors、SSAO)と、VFX の対数版の準備も、ここで扱います。

## 使う場面

- 切り替えの後で、特定の Shader の状態を調べたいとき。
- Shader Graph の視線の警告が出て、内容を確かめたいとき。
- 自作の Shader が変換できなかったとき、AI に直す依頼を出したいとき。
- Camera Motion Vectors や SSAO を、手で導入したり元へ戻したりしたいとき。
- VFX が対数で写らないとき、パッチの無い VFX を探して取り込み直すとき。

## 操作

1. Omni Manager のタブの並びで、「シェーダー」を選びます。
2. 一覧を「シーン使用中」(ロード済みの Scene が使う Shader だけ)か「Assets全体」で選びます。
3. 「表示」で、すべて、準備が必要、問題ありから選んで、絞ります。名前などの文字でも絞れます。
4. 一覧の行を選ぶと、下に詳細が出ます。

「Shader の一覧」の列は、状態、元シェーダー、相対パス、使用数です。元シェーダーの名前の左には、Project ウィンドウと同じアイコンが付きます。Shader Graph と、手書きのシェーダー(`.shader`)で絵が違います。

### 状態

| 状態 | 意味 |
| --- | --- |
| 対数版あり | 対数版のファイルがある。使われているかどうかは、使用数の列で見る |
| 対応済 | Shader 自身が対数の変換を実装していて、作る必要が無い(判定は `_RadialGlobal_UseRadialTransform` を宣言しているかどうか) |
| 未生成 | まだ対数版が無い |
| 要再生成 | 作った物が、今の変換器の出力と食い違っている |
| 不正 | Omni の対数 Shader と同じ名前で、別の GUID の Shader を参照している |
| スキップ | 変換の対象外 |

「生成が必要なものだけ表示」のフィルターは、「未生成」と「要再生成」だけに絞ります。

### 概要(シーン概要)

総数、手書き、ShaderGraph、Generated、未生成、要再生成、不正参照、スキップの数が出ます。「視線の警告」と「確認済み」の数もここに出ます。

### 視線の警告と「確認済み」

Shader Graph は、Omni が視線(View Direction ノードなど)を、変換した写しの中で、物理の視線ではなく論理の視線へ差し替えます。差し替えられない使い方が残ると、警告になります。

1. 一覧で、警告のある Shader Graph の行を選びます。「視線の警告があります。行を選ぶと詳細が出ます。」のしるしが付いています。
2. 詳細で、ラスタの視線のままになる使い方を確かめます。
3. Graph を直したときは、「確認済みにする」を押します。今の内容の Graph について、この警告を止めます。記録はプロジェクトの Asset に保存され、バージョン管理で共有できます。
4. Graph を編集すると、警告が戻ります。「確認済みを解除」で、1 つずつ外せます。「確認済みをすべて解除」で、全部外せます(元に戻せます)。

「確認済みにする」は、あなたの宣言です。Omni が正しさを検証したという意味ではありません。

### 描画効果

URP の共有の Shader が、Omni 版かどうかを示します。Omni 版は、対数の深度を論理の位置へ戻してから計算します。Omni 版でないと、RadialCamera を含む Scene のビルドは止まります。

| 項目 | 意味 |
| --- | --- |
| カメラのモーションベクトル | モーションブラー、TAA、モーションベクトルのデバッグ表示で使われる |
| SSAO(環境遮蔽) | SSAO Renderer Feature を有効にしているときに使われる |

- 対数への切り替えが完了すると、自動でどちらも Omni 版へ接続します。標準へ戻しても外しません(Omni 版は、RadialCamera の無い Camera では標準と同じ計算をするためです)。
- URP 標準以外の値を、他の人が設定している場合は、上書きしません。理由が、Omni Manager 上部の警告に出ます。
- 手で操作するときは、「手動で変更」を開きます。「Omni Shaderを導入」「URP Shaderへ復元」「両方をOmni版にする」のボタンがあります。結果は、タブの中のログに出ます。
- 状態の表示は、「✔ Omni版」か「Omni 版の設定が必要」です。

URP の Screen Space Shadows の Renderer Feature を使う Renderer は、対数への切り替えで、その Feature の Shader を Omni 版(`Hidden/Omni/Radial Screen Space Shadows`)へ自動で差し替えます。標準へ戻すと元へ戻ります。他の人が別の Shader を設定している場合は上書きせず、理由を警告に出します。

### パッチの無い VFX

「パッチの無い VFX: N 件(全 M 件)」の欄は、プロジェクトのすべての VFX(Packages を含む)のうち、表示用の Shader に対数のパッチが無い物の数と、そのパスを示します。

- Omni が自動で取り込み直すのは、ロード済みの Scene と、Build Settings の対数の Scene が使う VFX だけです。
- Resources、Addressables、コードからだけ読み込む VFX を RadialCamera で使うときは、「パッチの無い VFX を全部取り込み直す…」を押します。確認の後、まとめて 1 回で取り込み直します。取り込み直した結果は、タブの中のログに出ます。
- 取り込み直した後も、パッチの無い VFX が残ることがあります。Omni の対応しない出力か、パッチの失敗です。Console の `[Omni VFX]` を見てください。

### 自作 Shader の AI への変換の依頼

自作の Shader(`Assets/` の下と、埋め込みまたはローカルの Package の `.shader`、`.shadergraph`)の行には、状態の文字とは別に、AI への依頼の状態を示すアイコンが出ます。

| アイコン | 意味 |
| --- | --- |
| 赤 | 変換不能 |
| 黄 | AI に依頼中 |
| 灰 | AI の判定は「対応不可」 |
| 赤と数字 | AI が直した後も変換不能(n 回目) |
| 青 | 変換済み、確認はまだ |
| 緑 | 確認済み |

機械の判定(生成とコンパイルまで)に合格した物だけが青になります。「対数版あり」でも、機械の判定に合格していなければ赤です。

行を選ぶと、一覧の下に「AI 変換依頼」の欄が出ます。最初の失敗、判定の詳細、チャット用とエージェント用のプロンプトのコピー、AI の返事の取り込み、再判定、確認済みにする、誤検出の承認、退避から戻す、がそろっています。手順と書き方の規則は、[AI でシェーダーを変換する](../04_DeveloperGuide/ai-shader-conversion.md)と、[自作シェーダーを対数に対応させる](../04_DeveloperGuide/custom-shaders.md)を読んでください。

依頼中と未確認が 1 件でもあると、Omni Manager 上部の通知に、「AI依頼中 N件 / 変換済み・未確認 N件」が出ます。

## 設定項目

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| 一覧の範囲 | 調べる Shader の範囲 | シーン使用中 | シーン使用中、Assets全体 |
| 表示 | 行の絞り込み | すべて | すべて、準備が必要、問題あり |
| 検索の欄 | 元の Shader のパスなどで絞る | 空 | 任意の文字 |
| 手動で変更(描画効果) | Camera Motion Vectors と SSAO の導入と復元 | 閉じている | 開く、閉じる |

## 設定を変えたときの結果

- 「Assets全体」にすると、Scene が使っていない Shader も一覧に入ります。調べる時間が増えます。
- 「確認済みにする」を押すと、その Graph の視線の警告が止まります。Graph の内容が変わると、警告は戻ります。
- Camera Motion Vectors と SSAO を「URP Shaderへ復元」にすると、RadialCamera を含む Scene のビルドは、Omni 版に接続し直すまで止まります。

## ほかの機能との関係

- 一覧に出る Shader は、[Materials タブ](omni-manager-materials.md)の Material が使っています。
- 変換の仕組みは [シェーダーの変換](shader-conversion.md)、標準の URP の Shader の対応は [シェーダーの管理](shaders.md) にあります。
- 変換保証の表示(保証済み、検査のみ合格、変換不能)は、上部の通知と Console の `[OmniConversion]` に出ます。

## 注意

- 一覧を作るのも、判定も、画面の描画の外で行います。一覧の位置は、下の欄の内容で動きません。
- TextMesh Pro の ShaderLab の Shader(`TMP_SDF` など)は変換できません。TMP_SDF-URP の Lit か Unlit の Shader Graph を使うか、`OmniRadialShaderSubstitutes` に代わりの Shader を登録してください。
- 変換器が 1 つの Pass にも対数の変換を足せなかった Shader(例: Scene の深度を読む水の Shader)は、切り替えが完了しても、対数にならないまま描かれます。このため、診断表示になります。この欄の AI 変換依頼の判定と合わせて確かめてください。
- Play 中とコンパイル中は、VFX の取り込み直しなどの操作はできません。

## 関連

![シェーダーのタブ。URP プロファイル、描画効果、シーン概要の数、シェーダー一覧(状態、元シェーダー、相対パス、使用数)がある。](../../Shared/Images/shaders-tab.png)

- [Omni Manager の全体](omni-manager.md)
- [Materials タブ](omni-manager-materials.md)
- [シェーダーの管理](shaders.md)
- [シェーダーの変換](shader-conversion.md)
- [Shader Graph](shader-graph.md)
- [VFX Graph](vfx-graph.md)
