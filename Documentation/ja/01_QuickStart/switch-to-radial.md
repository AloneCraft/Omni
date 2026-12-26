---
id: quickstart.switch-to-radial
status: draft
description: "Omni Manager で対数レンダリングを選び、変更内容を確認して適用する手順。何が作られるかと、標準へ戻す方法。"
---
# 対数レンダリングへ切り替える(マテリアルの変換)

Omni Manager で描画方式を選び、変更内容を確認して適用します。Omni は、Scene の Material を対数版のシェーダーへ切り替え、Camera に `RadialCamera` を付けて有効にします。

## 描画方式を選ぶ前の Omni Manager

上部で描画方式を選び、適用後は下の Materials の行を見ます。方式を選ぶ操作と、Material が切り替わった結果を読む操作はこの二か所です。

![描画方式を選ぶ前の Omni Manager](../../Shared/Images/omni-manager-first-open.png)

## 前提

- [Omni Manager を開く](omni-manager.md)で、Omni Manager が開いています。
- `QuickStart.unity` が開いています。
- Play していません。

## 手順

### 1. 切り替え先を選ぶ

Omni Manager の上部の `今できること` に、このプロジェクトで対数レンダリングへ切り替えられるかが出ます。Omni の変換器を一つに決められないときは、対数を選んだときの `適用` が無効になり、原因が下に出ます。`理由と対処` を押すと、通知の欄で詳細を確認できます。

1. Omni Manager の `対象` を `開いているシーン` にします。
2. `切り替え先` で `対数レンダリング` を選び、`適用` を押します。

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

1. 変更内容を確認して `対数レンダリングを適用` を押します。選んだ対象に変換が必要な Shader があり、この環境の変換器をまだ使える状態にしていない場合は、`変換器を適用して切り替え` が表示されます。
2. 処理が終わるまで待ちます。処理の間、Omni Manager には `処理中…` と出ます。
3. 完了すると、`開いているシーン` の行が `対数` になります。変換できない Material があるときは `対数(警告 N件)` になります。

Omni は Unity と、プロジェクトが実際に使う URP と関連パッケージを確認します。選んだ対象を同梱 Shader で切り替えられる場合、変換器を準備するための C# コンパイルはありません。変換器と Grass の両方を準備する場合は、Unity がまとめてコンパイルし、再読み込み後に自動で切り替えます。対象範囲、シーン、変換器が変わったときは、更新された内容を確認してください。

### 4. Console を確かめる

適用の後に、Console にエラーや警告が出ていないかを確かめます。`[Omni]` で始まる警告があれば、読みます。

## 何が作られるか

適用では、次の処理が一続きで行われます。

1. Camera、Renderer、Terrain、Decal、VFX、Material を解析する。
2. 環境に合う同梱 Shader を展開し、追加で変換が必要な Shader を生成する。
3. Shader の読み込みと対数描画に必要な条件を確かめる。
4. 準備がすべて整ってから、`RadialCamera` を追加して有効にし、Material に対数の Shader を適用する。
5. Camera、Material、VFX を確かめ、完了の状態を更新する。

| 場所 | 中身 |
| --- | --- |
| `Assets/Radial` | この環境用に展開または生成した対数 Shader と関連ファイル |
| `Assets/Radial/ManagedBuiltInMaterials`、`Assets/Radial/DiagnosticMaterials` | 直接書き換えられない Material の代わりに参照させる、Omni の複製 |
| `ProjectSettings/Omni/RenderingMode.json` | 選んだ描画方式(`Logarithmic` か `Standard`)の記録 |
| `ProjectSettings/Omni/Generated.manifest.json` | 生成物の GUID と、元の Asset の対応 |

- Omni は対応環境用の標準 URP の対数 Shader を同梱しています。独自 Shader など同梱品でカバーできないものは、プロジェクトの URP に合わせて変換します。
- `Assets/Radial` の中は、購入したパッケージとは別の場所です。パッケージを更新しても、上書きされません。
- ベイクの記録を使うプロジェクトでは、`ProjectSettings/Omni/Generated.manifest.json` を、バージョン管理とバックアップに含めます。

## 標準へ戻す

1. Omni Manager の `切り替え先` で `標準レンダリング` を選び、`適用` を押します。
2. 確認の画面で `標準レンダリングを適用` を押します。

Material の元の Shader へ戻し、`RadialCamera` を無効にします。手で付けた `RadialCamera` は削除しません。

## 結果

- `開いているシーンのカメラ` の行が `対数レンダリング` です。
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
