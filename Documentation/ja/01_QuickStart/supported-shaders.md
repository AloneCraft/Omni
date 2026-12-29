---
id: quickstart.supported-shaders
status: draft
description: "切り替えの後、マテリアルのタブで各 Material の状態を見る。変換できない Material が斜線の診断表示になることと、その見分け方。"
---
# 対応シェーダーを確かめる

対数レンダリングへ切り替えた後に、すべての Material が対数版になったかを確かめます。変換できなかった Material は、似た Shader へ推測で置き換えられません。代わりに、黄色と黒の斜線に赤い X の診断表示になります。

## Material ごとに変換結果を確かめる場所

Material を一つ選び、元の Shader 名と現在の状態を読みます。行が「変換エラー」のときは、件数だけで判断せずその行の詳細を開いてください。

![Material ごとに変換結果を確かめる場所](../../Shared/Images/materials-tab.png)

この画像は、以前の版の画面です。今の版では、列の数と配置が違います。

## 手順

1. Omni Manager の `マテリアル` タブを開きます。
2. 一覧の `問題` の見出しを押して並べ替えると、注意が要る行がまとまります。右上の検索欄で絞り込めます。
3. 一覧の `現在のShader状態` の列を見ます。
4. `使用中のShader`、`対数版の準備状態`、`問題` の欄にマウスを合わせると、詳しい内容と理由が出ます。

`マテリアル一覧` の列は、`Material`、`使用中のShader`、`現在のShader状態`、`対数版の準備状態`、`使用数`、`問題` です。

## 状態の読み方

| `現在のShader状態` | 意味 | することは |
| --- | --- | --- |
| 標準 | まだ標準の Shader | 切り替え後なら、`問題` の欄で理由を見る |
| 対数 | 対数版の Shader を使っている | なし |
| 変換エラー・診断表示中 | 変換できず、診断用の Material に置き換わっている | 下の「診断表示になったとき」 |
| 変換不要・対象外 | 変換が要らないと確かめられた(Fullscreen や Skybox など) | なし |

- 変換できない Material が残っていても、切り替えは完了します(変換できない Decal があるときだけは、何も変えずに止まります)。このとき上部の `切り替え先` の欄は `対数(警告 N件)` になります。
- 警告の欄には、`変換エラー・診断表示中: 変換できない Material N 件(使っている Renderer のスロット M か所)` と出ます。この欄は、Omni Manager を開き直すと消えます。

## 診断表示になったとき

画面では、黄色と黒の斜線に赤い X の面として描かれます。マゼンタ(ピンク)ではありません。マゼンタは、Unity が Shader を見つけられないときの表示で、別のものです。

1. `マテリアル` タブの一覧で、`変換エラー・診断表示中` の行を選びます。
2. `詳細` の `アセットパス`、`元シェーダー` を読みます。
3. Console で、`[OmniShaderGen]` を探し、変換が外れた箇所を読みます。
4. 原因ごとに、次のように対処します。

| 原因の例 | 対処 |
| --- | --- |
| 自作の Shader | `シェーダー` タブで状態を確かめ、[独自のシェーダーを対応させる](../04_DeveloperGuide/custom-shaders.md)を読む |
| TextMesh Pro の特別な Shader(Overlay、Bitmap、Surface、Sprite) | TMP の Shader Graph(`TMP_SDF-URP Lit`、`TMP_SDF-URP Unlit`)を使うか、代わりの Shader を登録する |
| 固定機能の Shader(`SetTexture` などで色を作る) | 同じ描画状態を持つ URP の Shader を作り、代わりとして登録する |
| URP や Unity の版が、Omni の対応範囲より新しい | 版を、[動作環境を確かめる](check-environment.md)の範囲へそろえる |

標準へ戻したいときは、[対数レンダリングへ切り替える](switch-to-radial.md#標準へ戻す)の手順で、`標準レンダリング` を適用します。

## Quick Start の Material

Quick Start の 4 つの球は、URP の標準の Shader を使っています。このため、通常はすべて `対数` になります。診断表示が出たときは、上の手順で原因を確かめます。

## うまくいかないとき

- Material の値を書き換えたのに、見た目が変わらないときは、[トラブルシューティング](../Support/Troubleshooting/index.md)を見ます。
- 2D(Sprite など)の Material は、変換せず標準のまま残ります。一覧では `変換不要・対象外` になります。2D の Renderer は、`Omni.Logical.Transform` の下にあると、`RadialCamera` が有効な間は表示されません。

## 関連

- [マテリアルの管理](../02_UserGuide/materials.md)
- [シェーダーの変換](../02_UserGuide/shader-conversion.md)
- [Materials タブ](../02_UserGuide/omni-manager-materials.md)
- [独自のシェーダーを対応させる](../04_DeveloperGuide/custom-shaders.md)
- [できないこと](../00_Overview/limitations.md)
