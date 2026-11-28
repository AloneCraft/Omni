---
id: quickstart.switch-to-radial
status: draft
description: "Omni Manager で対数レンダリングを選び、変更内容を確認して適用する手順。何が作られるかと、標準へ戻す方法。"
---
# 対数レンダリングへ切り替える(マテリアルの変換)

Omni Manager で描画方式を選び、変更内容を確認して適用します。Omni は、Scene の Material を対数版のシェーダーへ切り替え、Camera に `RadialCamera` を付けて有効にします。

## 前提

- [Omni Manager を開く](omni-manager.md)で、Omni Manager が開いています。
- `QuickStart.unity` が開いています。
- Play していません。

## 手順

### 1. 描画方式を選ぶ

1. Omni Manager の `対象` を `開いているシーン` にします。
2. `使いたい描画方式` を `対数レンダリング` にします。
3. `変更内容を確認` を押します。

### 2. 変更内容を確認する

`変更内容の確認` の画面が開きます。次の内容を読みます。

| 表示 | 意味 |
| --- | --- |
| `現在：…　→　適用後：…` | 今の状態と、適用した後の状態 |
| `切替対象` | 対象の Scene の名前と数 |
| `マテリアル N 件を切り替え` | 対数版へ切り替える Material の数 |
| `RadialCamera を N 台に追加、既存の M 台で有効化` | Camera に起きる変更 |
| `プロジェクト共通の描画設定` | URP の資産に入る設定。ほかの Scene にも反映される |
| `内訳`、`詳細診断` | 折りたたまれた詳細 |

共有している Material と、プロジェクト共通の描画設定の変更は、同じものを使う、ほかの Scene にも反映されます。Quick Start だけを試すプロジェクトなら、気にしなくて構いません。

確認の画面を閉じるときは、`戻る` を押します。

### 3. 適用する

1. `対数レンダリングを適用` を押します。
2. 処理が終わるまで待ちます。処理の間、Omni Manager には `処理中…` と出ます。
3. 完了すると、`現在の描画状態` が `対数` になります。変換できない Material があるときは `対数(警告 N件)` になります。

最初の適用では、プロジェクトの URP のシェーダーから対数版を作るので、時間がかかります。Editor を操作せずに待ちます。

### 4. Console を確かめる

適用の後に、Console にエラーや警告が出ていないかを確かめます。`[Omni]` で始まる警告があれば、読みます。

## 何が作られるか

適用では、次の処理が一続きで行われます。

1. Camera、Renderer、Terrain、Decal、VFX、Material を解析する。
2. 必要な Shader だけを生成する。
3. 生成物のコンパイルと、対数描画の契約を確かめ直す。
4. 準備がすべて整ってから、`RadialCamera` を追加して有効にし、Material に対数の Shader を適用する。
5. Camera、Material、VFX、元に戻すための台帳を確かめ、完了の状態を更新する。

| 場所 | 中身 |
| --- | --- |
| `Assets/Radial` | 対数版の Shader など、利用者のプロジェクトの URP から生成した物 |
| `Assets/Radial/Mappings` | Material の Shader を元に戻すための台帳 |
| `ProjectSettings/Omni/RenderingMode.json` | 選んだ描画方式(`Logarithmic` か `Standard`)の記録 |
| `ProjectSettings/Omni/Generated.manifest.json` | 生成物の GUID と、元の Asset の対応 |

- 標準の URP の Shader の対数版は、Omni に同梱していません。利用者の環境で、URP の Shader から作ります。
- `Assets/Radial` の中は、購入したパッケージとは別の場所です。パッケージを更新しても、上書きされません。
- Scene が生成した Material を参照するプロジェクトでは、`ProjectSettings/Omni/Generated.manifest.json` を、バージョン管理とバックアップに含めます。

## 標準へ戻す

1. Omni Manager の `使いたい描画方式` を `標準レンダリング` にします。
2. `変更内容を確認` を押します。
3. `標準レンダリングを適用` を押します。

Material の元の Shader へ戻し、`RadialCamera` を無効にします。手で付けた `RadialCamera` は削除しません。

## 結果

- `現在の描画状態` が `対数` です。
- Scene View と Game View に、近くの球と遠くの天体が映ります。

見え方の確かめは、[結果を確かめる](check-result.md)で行います。変換できなかった Material がないかは、次の [対応シェーダーを確かめる](supported-shaders.md)で確かめます。

## うまくいかないとき

- `RadialCamera` は Scene の変更です。保存しないで Scene を開き直すと、失われます。切り替えが完了すると、Omni は選んだ方式を記録し、Scene を開いたとき、Play を始めたとき、ビルドのときに `RadialCamera` を自動で付けます。自動で付けた分は、Scene を保存しても書き出されません。保存して残すときは、手で付けて保存します。詳しくは [Materials タブ](../02_UserGuide/omni-manager-materials.md) を見ます。
- 切り替えが適用の前に止まったときは、Omni Manager の通知に理由が出ます。
- 変換が終わらないとき、画面に何も映らないときは、[トラブルシューティング](../Support/Troubleshooting/index.md)を見ます。

## 関連

- [対応シェーダーを確かめる](supported-shaders.md)
- [マテリアルの管理](../02_UserGuide/materials.md)
- [シェーダーの変換](../02_UserGuide/shader-conversion.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
