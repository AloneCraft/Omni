---
id: guide.materials
status: draft
description: "標準と対数を切り替えたとき、Material に何が起きるか。元へ戻る仕組み、生成物の置き場、バージョン管理に入れるファイル。"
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
| Omni の複製 | `Assets/Radial/ManagedBuiltInMaterials`、`Assets/Radial/DiagnosticMaterials` | 直接書き換えられない Material と、診断表示にした Material の代わりに、Scene や Prefab が参照する Material | 消えても、切り替えと、対数を使うビルドの前に、同じ GUID で作り直します。複製を自分で編集したときは、`Assets/Radial` ごと入れます |
| 生成物の GUID の記録 | `ProjectSettings/Omni/Generated.manifest.json` | 生成した Material とベイクの記録の GUID と、元の Asset の対応(Shader と HLSL の GUID は、元の Asset の GUID から計算するので、記録しません) | Scene が生成した Material などを参照しているプロジェクトでは、必ず入れます |
| 描画方式の記録 | `ProjectSettings/Omni/RenderingMode.json` | 選んだ描画方式(`Logarithmic` か `Standard`) | 記録のみ |
| 自作 Shader の対数版 | `Assets/Radial/User` | 自作の Shader と Shader Graph の対数版 | 切り替えで再生成できます。`Assets/Radial` ごと入れておくと安全です |
| 変換した独自の HLSL | `Assets/Radial/Hlsl` | 元の論理パスを保った HLSL の写し | 同上 |
| BRG 用の Material | `Assets/Radial/BRG` | Scene BRG が使う Material | 同上 |
| ベイクの結果 | `Assets/Radial/Bake` | [事前計算(ベイク)のタブ](omni-manager-bake.md)の結果 | 同上 |

どの Material をどの Shader や複製へ替えたかは、記録しません。標準へ戻すときは、対数の Shader の GUID から元の Shader を、複製のファイル名から元の Material を見つけます。

標準の URP の Shader の対数版は、確かめた Unity と URP の組の分を、Omni が同梱しています。切り替えのときに、`Assets/Radial` へ入れます。同梱に無い Shader は、お使いのプロジェクトの Shader から変換します。

## 設定を変えたときの結果

### 切り替えで Material に起きること

書き換えられる普通の Material では、Material の Shader の欄だけを替えます。同じ `.mat` ファイルと、Renderer のスロットの参照は、そのままです。ほかの値には触りません。

保たれるもの: テクスチャと Scale・Offset、色、数値、Surface、Alpha Clip、Blend、Cull、ZWrite、Local Keyword、Pass、Instancing、GI、既定または明示した Render Queue。

| Material の種類 | 切り替えのときの扱い |
| --- | --- |
| 書き換えられる Material(`Assets/`) | 同じ Material のまま Shader を替える |
| 読み取り専用の Material、Package や組み込みの Material、モデル(FBX など)や Shader Graph の中の Material、3D の文字(TextMesh Pro)の Material、Material Variant | 元は変えずに、`Assets/Radial/ManagedBuiltInMaterials` に複製を作り、参照を差し替える。対数版が無ければ、診断表示にする。「プロジェクト全体」の範囲では、`Assets/` の中の Material Variant、3D の文字の Material、Shader Graph の中の Material だけが対象 |
| 変換できない Material | 診断表示(黄色と黒の斜線に赤い X)に替える。元の Material は保たれる |
| 変換が要らない Material | そのまま(物の位置に関わらない全画面の Shader、Skybox、URP 標準の 2D の Shader) |
| Scene に埋め込まれた Material(「(Instance)」) | 切り替えは止まる。元の Asset が無いため。Renderer に、`Assets/` の下の Material を割り当てる |

### 標準へ戻すとき

- Omni は、Material の Shader の欄だけを、元の Shader へ戻します。対数の間にあなたが変えた値は、そのまま残ります。
- 対数の間に編集していない Material は、`.mat` の中身が、切り替える前とまったく同じになります。ただし、前の版の Omni が Material に残した対数用の値は、切り替えのときに消します。
- 対数の間に保存した Material には、対数用の値が残ることがあります。標準へ戻すときに Omni が消し、元の Shader の規則で Pass と Keyword を決め直します。
- 対数の Material は、描画するだけで Unity が「変更あり」にすることがあります。値を編集していなければ、Omni はその Material の保存を止め、`.mat` を書き換えません。
- 対数の Shader が消えていても、戻せます。`Assets/Radial` を消した後や、別の PC で開いたときも同じです。Omni の複製に置き換えた Material も、複製を同じ GUID で作り直してから戻します。
- 切り替えが途中で止まったときは、もう一度押します。残りの Material から続きます。
- 元の Shader がプロジェクトから消えているときは、Material の名前を示して、変更の前に止まります。その Material に Shader を割り当ててから、もう一度切り替えます。
- 対数に対応していても、標準の Shader への対応を確定できない自作の Shader は、詳細に「標準へ復元不可」と理由が出ます。

### Omni の複製の作り直しと片づけ

複製のファイル名と GUID は、元の Material の GUID だけで決まります。元のファイルを移動しても、名前を変えても、複製は変わりません。

`Assets/Radial` を消した後や、`Assets/Radial` を入れずに別の PC で開いたときは、複製が無いので、Scene や Prefab の Material の欄が切れて見えます。次に切り替えるとき(標準へ戻すときも同じ)と、対数を使うビルドの前に、Omni が同じ GUID で作り直し、参照が戻ります。その後で標準へ戻せます。

- 元が `Assets/` の中にある Material の複製は、対数へ切り替えるたびに、元から作り直します。値を変えるときは、元の Material を編集します。
- 組み込みの Material や Package の Material の複製は、元を編集できないので、複製への編集を残します。`Assets/Radial` を消すと、この編集は失われます。
- 変換できるようになった Material の診断表示や、使えなくなった複製は、切り替えの前に片づけます。参照は元の Material へ戻します。件数は Omni Manager の上部に、内容は Console に出ます。
- 元の Material がプロジェクトから消えているときは、複製の名前を示して、変更の前に止まります。その複製を使っている物に、別の Material を割り当ててから、もう一度切り替えます。

### 生成物の更新と削除

元の Shader や Material を、削除・移動したとき、Editor が何もしていない間に、`Assets/Radial` の関連する生成物を調べます。元が消え、参照もないと確かめた生成物は、OS のごみ箱へ移します。元の有無を確かめられない物と、参照が残る物は、残します。件数と理由が、Console と Omni Manager の上部に出ます。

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
