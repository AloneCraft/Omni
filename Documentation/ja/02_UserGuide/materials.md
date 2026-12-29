---
id: guide.materials
status: draft
description: "標準と対数を切り替えたとき、Material の参照がどう替わるか。元との対応の決まり方、フォルダーの構成、管理すること。"
---
# マテリアルの管理

Omni は、元の Shader をコピーして対数版を作り、Material がその対数版を使うように参照を替えます。元の Shader のファイルは変えません。

## しくみ

Material の替え方は 2 つです。書き換えられる Material は、Shader の欄だけを替えます。書き換えられない Material は、複製を作り、Scene や Prefab の参照を複製へ替えます。

図の「標準」と「対数」、Material の種類を切り替えて、太い矢印(今の参照)の行き先を見てください。

<iframe class="omni-interactive" src="../../Shared/Interactive/asset-mapping/index.html" title="Material と Shader の参照の切り替わり" loading="lazy" height="760"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/asset-mapping/index.html)。

| Material の種類 | 替え方 | 変わるファイル |
| --- | --- | --- |
| `Assets/` の普通の Material | 同じ `.mat` のまま、Shader の欄だけを替える | その `.mat` |
| Unity 組み込みと Package の Material、モデル(FBX など)や Shader Graph の中の Material、3D の文字(TextMesh Pro)の Material、Material Variant、代わりの Shader を[登録](shader-conversion.md#設定項目)した Material | `ManagedBuiltInMaterials` に複製を作り、参照を替える | Material を使う Scene や Prefab |
| 対数版を作れない Material | `DiagnosticMaterials` に診断表示(黄色と黒の斜線に赤い X)の複製を作り、参照を替える(Decal は例外で、変換できない物があると切り替え自体が止まる) | Material を使う Scene や Prefab |
| 変換が要らない Material(物の位置に関わらない全画面の Shader、Skybox、URP 標準の 2D の Shader) | 何もしない | なし |
| Scene に埋め込まれた Material(「(Instance)」) | 切り替えが止まる。元の Asset が無いため。Renderer に、`Assets/` の下の Material を割り当てる | なし |

「プロジェクト全体」の範囲で複製を作るのは、`Assets/` の中の Material Variant、3D の文字の Material、Shader Graph の中の Material だけです。モデル、Package、組み込みの Material は、使っている Scene を開き、「開いているシーン」の範囲で切り替えます。

### 元との対応の決まり方

どれをどれに替えたかの一覧は、どこにも保存しません。対応は、元の Asset の GUID から毎回計算します。

| Omni が作る物 | 名前と置き場 | GUID | 元の見つけ方 |
| --- | --- | --- | --- |
| 対数版の Shader | 元と同じ相対パス([シェーダーの管理](shaders.md#元の-shader-と対数版の対応)) | 元の Shader の GUID から計算 | GUID を照合する |
| Material の複製 | `<元の GUID>_<元のファイルの中の番号>.mat` | 元の Material の GUID と番号から計算 | ファイル名を読む |

このため、次のことが成り立ちます。

- 元のファイルを移動しても、名前を変えても、対応は切れません。`.meta` も一緒に動かしてください。
- `Assets/Radial` を消しても、次の切り替えで同じ GUID の物ができ、参照が戻ります。
- 元の `.meta` を消して GUID が変わると、別の Asset として扱われ、対応が切れます。

## 管理すること

| 場面 | すること | しないこと |
| --- | --- | --- |
| 色やテクスチャを変える | 元の Material を編集する。`Assets/` の普通の Material は、対数のままでも編集できる | `Assets/` に元がある複製を編集する(次の切り替えで元の値に戻る) |
| Shader を直す | 元の Shader を編集し、[Shaders タブ](omni-manager-shaders.md)の「対数版を更新」を押すか、切り替え直す。Shader Graph は、対数版のファイルを消してから切り替え直す | `Assets/Radial` の Shader を編集する(次の更新で上書きされる) |
| ファイルを移動する、名前を変える | 元のファイルを、Unity の Project ウィンドウで動かす | `Assets/Radial` の中を並べ替える |
| チームで共有する | `Assets/Radial` を `.meta` ごと、`ProjectSettings/Omni/RenderingMode.json` と一緒にバージョン管理へ入れる | 元の `.meta` を入れ忘れる |
| `Assets/Radial` を入れずに受け取った | Omni Manager で一度切り替える。対数版と複製が作り直される | 切れた参照を手で付け直す |

## 元の材質と現在の Shader の対応

一覧から一つの Material を選び、その行の状態と、使用中の Shader を見比べます。標準に戻ったか調べるときも同じ行を見ます。

![元の材質と現在の Shader の対応](../../Shared/Images/materials-tab.png)

この画像は、以前の版の画面です。今の版では、列の数と配置が違います。

## 目的

自分の Material を壊さずに、標準と対数を行き来できるようにします。何が保たれ、何が変わり、どこに何ができるかを、先に知っておくための説明です。

## 使う場面

- 切り替える前に、Material がどうなるかを知りたいとき。
- 切り替えた後で、Material を編集したいとき。
- チームで、どのファイルをバージョン管理へ入れるかを決めるとき。
- 生成物のフォルダを、消してしまったとき。

## 操作

操作は、Omni Manager の上部の切り替えだけです([Omni Manager の全体](omni-manager.md))。

1. 「対象」を選びます。「切り替え先」で「対数レンダリング」(戻すときは「標準レンダリング」)を選び、「適用」を押します。
2. 確認の画面で、対象の Material の数と、共有の Material への影響を確かめます。
3. 「対数レンダリングを適用」か「標準レンダリングを適用」を押します。

状態の確認は、[Materials タブ](omni-manager-materials.md)で行います。

## フォルダーの構成

Material には、切り替えのための設定の項目はありません。Omni が作る物は、`Assets/Radial` にまとまります。Shader と Material に関わる所は次のとおりです。

```text
Assets/Radial/
├─ User/                     自作の Shader の対数版(元が Assets/ の物)
├─ Packages/                 URP など Package の Shader の対数版
├─ Hlsl/                     書き換えた HLSL
├─ ManagedBuiltInMaterials/  書き換えられない Material の複製
├─ DiagnosticMaterials/      変換できない Material の診断表示
├─ VfxGraphs/                VFX の写しが使う Shader Graph
└─ BRG/                      Scene BRG 用の Material と Shader
```

- ほかのフォルダーと、バージョン管理の詳しい理由は、[プロジェクトに作られるファイル](../APIReference/Configuration/project-files.md)にあります。
- 標準の URP の Shader の対数版は、確かめた Unity と URP の組の分を、Omni が同梱しています。切り替えのときに、`Assets/Radial` へ入れます。同梱に無い Shader は、お使いのプロジェクトの Shader から変換します。
- 選んだ描画方式(`Logarithmic` か `Standard`)だけは、`ProjectSettings/Omni/RenderingMode.json` に記録します。

## 設定を変えたときの結果

### 切り替えで保たれる値

Shader の欄のほかには触りません。保たれるもの: テクスチャと Scale・Offset、色、数値、Surface、Alpha Clip、Blend、Cull、ZWrite、Local Keyword、Pass、Instancing、GI、既定または明示した Render Queue。

### 標準へ戻すとき

- Omni は、Material の Shader の欄だけを、元の Shader へ戻します。対数の間にあなたが変えた値は、そのまま残ります。
- 対数の間に編集していない Material は、`.mat` の中身が、切り替える前とまったく同じになります。ただし、前の版の Omni が Material に残した対数用の値は、切り替えのときに消します。
- 対数の間に保存した Material には、対数用の値が残ることがあります。標準へ戻すときに Omni が消し、元の Shader の規則で Pass と Keyword を決め直します。
- 対数の Material は、描画するだけで Unity が「変更あり」にすることがあります。値を編集していなければ、Omni はその Material の保存を止め、`.mat` を書き換えません。
- 対数の Shader が消えていても、戻せます。`Assets/Radial` を消した後や、別の PC で開いたときも同じです。Omni の複製に置き換えた Material も、複製を同じ GUID で作り直してから戻します。
- 切り替えが途中で止まったときは、もう一度押します。残りの Material から続きます。
- 元の Shader がプロジェクトから消えているときは、Material の名前を示して、変更の前に止まります。その Material に Shader を割り当ててから、もう一度切り替えます。
- 対数に対応していても、標準の Shader への対応を確定できない自作の Shader は、「対数版の準備状態」の欄にマウスを合わせると、理由が出ます。

### Omni の複製の作り直しと片づけ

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

- Omni を更新する前に、`Assets/Radial` を、バージョン管理かバックアップへ入れてください。
- `Assets/Radial` を削除する前は、Omni Manager で標準レンダリングへ戻し、対象の Material が標準の Shader へ戻ったことを確かめます。
- `Assets/Radial` は、購入したパッケージ本体とは別の場所です。パッケージを更新しても、あなたの生成物は上書きされません。
- Play 中の切り替えが元で食い違った Material は、自動の切り替えの範囲外です。`Assets/Radial` の Shader への手編集は残りません。自作の Shader の対数版は、次の更新で上書きされます。
- 切り替えの失敗と、診断表示になった Material は、元の Material の参照が残るので、「標準レンダリング」で戻せます。
- URP Water System 3.0.0 の水面は、実行時に Material を作ります。水面を含むシーンを開いて対数へ切り替えると、Omni は水面用 Shader を生成し、Play と Player でその Shader を使います。標準に戻すと、水面は元の Shader で描かれます。
- ビルドする Scene に、診断表示の Material が残っていると、対数のビルドは止まります。

## 関連

- [Materials タブ](omni-manager-materials.md)
- [シェーダーの管理](shaders.md)
- [シェーダーの変換](shader-conversion.md)
- [Omni Manager の全体](omni-manager.md)
- [基本操作](basic-operations.md)
