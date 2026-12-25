---
id: guide.materials
status: draft
description: "標準と対数を切り替えたとき、Material に何が起きるか。元へ戻すための記録(Assets/Radial/Mappings)、生成物の置き場、バージョン管理に入れるファイル。"
---
# マテリアルの管理

対数レンダリングへ切り替えると、Omni は、Material の Shader を、対数版へ入れ替えます。このページは、そのとき Material に何が起き、どうすれば元へ戻せるかを説明します。

URP Water System 3.0.0 の水面は、実行時に Material を作ります。水面を含むシーンを開いて対数へ切り替えると、Omni は水面用 Shader を生成し、Play と Player でその Shader を使います。標準に戻すと、水面は元の Shader で描かれます。

## 元の材質と現在の Shader の対応

一覧から一つの Material を選び、その行の状態と詳細の元シェーダーを対応させます。標準に戻ったか調べるときも同じ行を見ます。

![元の材質と現在の Shader の対応](../../Shared/Images/materials-tab.png)

## 目的

自分の Material を壊さずに、標準と対数を行き来できるようにします。何が保たれ、何が変わり、どこに記録が残るかを、先に知っておくための説明です。

## 使う場面

- 切り替える前に、Material がどうなるかを知りたいとき。
- 切り替えた後で、Material を編集したいとき。
- チームで、どのファイルをバージョン管理へ入れるかを決めるとき。
- 生成物のフォルダを、消してしまったとき。

## 操作

操作は、Omni Manager の上部の切り替えだけです([Omni Manager の全体](omni-manager.md))。

1. 「対象」を選び、「対数レンダリングへ切り替える」(戻すときは「標準レンダリングへ戻す」)を押します。
2. 確認の画面で、対象の Material の数と、共有の Material への影響を確かめます。
3. 「対数レンダリングを適用」か「標準レンダリングを適用」を押します。

状態の確認は、[Materials タブ](omni-manager-materials.md)で行います。

## 設定項目

Material には、切り替えのための設定の項目はありません。保存される記録と、置き場は次のとおりです。

| もの | 場所 | 中身 | バージョン管理 |
| --- | --- | --- | --- |
| 復元の記録(台帳) | `Assets/Radial/Mappings/MaterialShaderMappings.asset` | どの Material を、どの Shader から、どの対数 Shader へ替えたか | 標準へ戻すために要ります。`Assets/Radial` ごと、バージョン管理かバックアップへ入れます |
| 生成物の GUID の記録 | `ProjectSettings/Omni/Generated.manifest.json` | 生成した Material とベイクの記録の GUID と、元の Asset の対応(Shader と HLSL の GUID は、元の Asset の GUID から計算するので、記録しません) | Scene が生成した Material などを参照しているプロジェクトでは、必ず入れます |
| 描画方式の記録 | `ProjectSettings/Omni/RenderingMode.json` | 選んだ描画方式(`Logarithmic` か `Standard`) | 記録のみ |
| 自作 Shader の対数版 | `Assets/Radial/User` | 自作の Shader と Shader Graph の対数版 | 切り替えで再生成できます。`Assets/Radial` ごと入れておくと安全です |
| 変換した独自の HLSL | `Assets/Radial/Hlsl` | 元の論理パスを保った HLSL の写し | 同上 |
| BRG 用の Material | `Assets/Radial/BRG` | Scene BRG が使う Material | 同上 |
| ベイクの結果 | `Assets/Radial/Bake` | [事前計算(ベイク)のタブ](omni-manager-bake.md)の結果 | 同上 |

標準の URP の Shader の対数版は、Omni は同梱しません。切り替えのときと、対数を使うビルドの前に、お使いのプロジェクトの URP の Shader から、`Assets/Radial` へ作ります。

## 設定を変えたときの結果

### 切り替えで Material に起きること

書き換えられる普通の Material では、同じ `.mat` ファイルと Renderer のスロットの参照を保ったまま、Shader を切り替えます。

Surface が固定の Shader Graph で、Render Queue が自動でも Material に数値が保存されている場合、対数への切り替え中はその値を手動設定として保持します。再取り込みやビルドで URP が描画順を計算し直すのを防ぐためです。描画順を編集せずに標準へ戻すと、自動設定に戻ります。

保たれるもの: Shader、テクスチャと Scale・Offset、色、数値、Surface、Alpha Clip、Blend、Cull、ZWrite、Local Keyword、Pass、Instancing、GI、既定または明示した Render Queue。

| Material の種類 | 切り替えのときの扱い |
| --- | --- |
| 書き換えられる Material(`Assets/`) | 同じ Material のまま Shader を替える |
| 読み取り専用の Material、Package や組み込みの Material | 「開いているシーン」の範囲では、`Assets/Radial/ManagedBuiltInMaterials` の管理用の Material へ、参照を差し替える。対数版が無ければ、診断表示にする。「プロジェクト全体」の範囲では、対象外 |
| 変換できない Material | 診断表示(黄色と黒の斜線に赤い X)に替える。元の Material は保たれる |
| 変換が要らない Material | そのまま(物の位置に関わらない全画面の Shader、Skybox、URP 標準の 2D の Shader) |
| Scene に埋め込まれた Material(「(Instance)」) | 切り替えは止まる。元の Asset が無いため。Renderer に、`Assets/` の下の Material を割り当てる |

### 標準へ戻すとき

- Omni が変えた値は、今の値が、適用した直後と同じ場合だけ、元へ戻します。
- 適用の後に、あなたが変えた共通のプロパティと、元の Shader でも意味が保てる Keyword、Pass、Queue の設定は、残ります。
- Unity が、標準へ戻すときの保存で、`.mat` に Property を既定値で書き足したり、Shader が宣言しない Keyword を外したりすることがあります。見た目は変わりません。Omni は、適用の間に編集していない Material は、適用前の保存内容へ書き戻して、`.mat` を元のとおりにします。適用の間に編集した Material は、編集を残します。このため、古い URP で保存した Material では、Unity が補った既定値の Property が残ることがあります。
- 元の Shader が消えているときと、意味を保てない状態のときは、変更の前に止まります。
- 対数に対応していても、標準の Shader への対応を確定できない自作の Shader は、詳細に「標準へ復元不可」と理由が出ます。

### 台帳の自動の整理

台帳は、Unity の外での変更(フォルダの上書き、git checkout、`Assets/Radial` の削除)を知りません。切り替えの前に、Omni は、台帳と今の Material を突き合わせて、整理します。

| 状況 | 整理 |
| --- | --- |
| Material が、元の Shader に戻っている | 記録を消して、通常どおり変換し直す |
| 対数 Shader が消えた | 元の Shader と状態へ戻し、記録を消して、切り替えで作り直す |
| 別の対数 Shader に替わっている | 元の情報を残して、記録の対数 Shader を付け替える |
| それ以外の Shader に替わっている | あなたの Shader は変えずに記録を消し、今の Shader を新しい元として変換し直す |
| Material が消えている | 記録を消す |
| 管理用の Material が欠けている、食い違う | 参照を元の Material へ戻し、管理用の Material と記録を消す(次の適用で作り直す) |

整理した件数は、Omni Manager の上部に出ます。内容は Console に出ます。

### 生成物の更新と削除

元の Shader や Material を、削除・移動したとき、Editor が何もしていない間に、`Assets/Radial` の関連する生成物を調べます。元が消え、参照もないと確かめた生成物は、OS のごみ箱へ移し、記録を整理します。元の有無を確かめられない物と、参照が残る物は、残します。件数と理由が、Console と Omni Manager の上部に出ます。

## ほかの機能との関係

- Shader を作る処理は、[シェーダーの変換](shader-conversion.md)です。
- どの Shader に対数版があるかは、[シェーダーの管理](shaders.md)にあります。
- Scene BRG は、Material ごとに、BRG 用の Material を作ります([一括描画のタブ](omni-manager-scene-brg.md))。

## 注意

- Omni を更新する前に、`Assets/Radial` と `ProjectSettings/Omni/Generated.manifest.json` を、バージョン管理かバックアップへ入れてください。Scene が生成した Material などを参照しているプロジェクトでは、`Generated.manifest.json` を、必ず入れてください。生成フォルダを消しても、マニフェストが残っていれば、再生成のときに同じ GUID を復元できます。
- `Assets/Radial` を削除する前は、Omni Manager で標準レンダリングへ戻し、対象の Material が標準の Shader へ戻ったことを確かめます。
- 古い `Assets/Radial/Generated.manifest.json` は、移行の確認が済むまで、読み取り専用の互換データとして残してください。Omni は、これを書き換えたり、自動で消したりしません。
- `Assets/Radial` は、購入したパッケージ本体とは別の場所です。パッケージを更新しても、あなたの生成物は上書きされません。
- Play 中の切り替えと、生成物の手編集が元で食い違った Material は、自動の切り替えの範囲外です。手編集した生成物は、出力のハッシュが合わないとして、上書きを止めます。
- 切り替えの失敗と、診断表示になった Material は、元の Material の参照が残るので、「標準レンダリング」で戻せます。
- ビルドする Scene に、診断表示の Material が残っていると、対数のビルドは止まります。

## 関連

- [Materials タブ](omni-manager-materials.md)
- [シェーダーの管理](shaders.md)
- [シェーダーの変換](shader-conversion.md)
- [Omni Manager の全体](omni-manager.md)
- [基本操作](basic-operations.md)
