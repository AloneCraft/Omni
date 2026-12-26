---
id: api.configuration-project-files
status: draft
description: "Omni が利用者のプロジェクトに作るファイルの一覧です。Assets/Radial と ProjectSettings/Omni の各ファイルの役割、バージョン管理に入れるかどうか、消したときにどうなるかを説明します。"
---
# プロジェクトに作られるファイル

Omni の本体は、パッケージ(`Packages/com.alonecraft.omni`)の中にあります。このページは、Omni が**パッケージの外**、つまり利用者のプロジェクトに作るファイルと、書き換えるファイルの一覧です。

## 一覧

| 場所 | 内容 | バージョン管理 |
| --- | --- | --- |
| `Assets/Radial/` | 変換した Shader、管理 Material、ベイク、Scene BRG の sidecar などの生成物 | 入れる |
| `ProjectSettings/Omni/Generated.manifest.json` | 生成物の GUID と、元の Asset との対応 | 入れる |
| `ProjectSettings/Omni/RenderingMode.json` | 選んだ描画方式(標準か対数か) | 入れる |
| `ProjectSettings/OmniEditorSettings.asset` | Omni の Editor の設定(表示言語、Scene View の既定値など) | 共有するなら入れる |
| `Assets/Settings/Omni/*.asset` | 自作 Shader と Shader Graph の「確認済み」の記録 | 入れる |
| `UserSettings/Omni/AiConversion/` | AI へのシェーダー変換依頼の作業記録 | 入れない(個人の記録) |
| `Logs/Omni…` | 検証 Scene の結果と、撮影した画像 | 入れない |
| `Library/OmniVfxCopyVerified.txt` | 検査に通った VFX の写しの記録 | 入れない |

`Assets/Radial` と `ProjectSettings/Omni` は、Omni 本体とは別の場所です。Omni を更新しても、上書きされません。**Omni を更新する前に、この 2 つをバージョン管理かバックアップに入れてください。**

## Assets/Radial

Omni が生成物を置くルートです。`Assets/Radial` の下の Material は、標準と対数の切り替えの対象にも、Omni Manager の件数にも入りません。

| フォルダーとファイル | 作る場面 | 内容 |
| --- | --- | --- |
| `User/` | 対数への切り替え(Shader の生成) | 変換した、自作の Shader と Shader Graph。元の `Assets/` か `Packages/` の下のパスを保つ |
| `Hlsl/` | 対数への切り替え | 変換が必要だった、自作の include(HLSL) |
| `Project/`、`Packages/` | Scene BRG の準備、対数への切り替えなど | 元の Material から作った対数版の Material と、元の VFX から作った対数用の写し(`.vfx`)。元が `Assets/` なら `Project/` に、`Packages/` なら `Packages/` の下に、元のパスを保って置く。VFX の写しだけは、パスの中の `Resources` を `Resources_Omni` に変える(Unity の Resources として扱われないようにするため) |
| `VfxGraphs/` | 対数への切り替え | VFX の写しが使う Shader Graph の写し。画面の奥行きを読むものだけ作る |
| `ManagedBuiltInMaterials/` | 切り替え(適用) | 管理 Material。書き換えられない Material(Unity 組み込み、パッケージの中、モデルや Shader Graph の中、3D の文字、Material Variant)の写し。名前は `<元の GUID>_<元のファイルの中の番号>.mat` |
| `DiagnosticMaterials/` | 切り替え(適用) | 変換できない Material の代わりに使う診断用の Material。名前の付け方は、管理 Material と同じ |
| `Bake/<Scene 名>.RadialBake.asset` | ベイク | Scene ごとのベイクのデータ |
| `Resources/RadialBakeRegistry.asset` | ベイク | Scene とベイクのデータの対応。実行時に `Resources` から読む |
| `BRG/Materials/`、`BRG/Shaders/` | Scene BRG の準備 | 元の Material ごとの sidecar(Material と Shader)。名前は `<GUID>_BRG.mat`、`<GUID>_BRG.shader` |
| `BRG/Hlsl/` | Scene BRG の準備 | Terrain 系の Shader の入力を、BRG 用に変換した HLSL |
| `BRG/Editor/RadialBrgMaterialManifest.asset` | Scene BRG の準備 | 元の Material と sidecar の対応 |
| `Diagnostics/` | 「Omni Shader Diagnostic」の「Export Report」 | Shader の診断結果(`<Shader 名>.omni-shader-diagnostic.json`)。必要なときだけ作る |

- 元のファイルがなくなったと確かめられ、どこからも参照されていない生成物は、Editor が落ち着いたときに、OS のごみ箱へ移します。バージョン管理では、削除として見えます。消すのは、変換した Shader、sidecar、管理 Material、診断用の Material に限ります。ベイクの記録は消しません。
- 「標準レンダリング」へ戻すと、参照を元の Material へ戻します。診断用の Material は消します。管理 Material は、「プロジェクト全体」の範囲では、その範囲の対象になる Material の複製だけを消します。「ロード済み Scene」の範囲では、ほかの Scene が参照しているかもしれないので、残します。
- モデル(FBX など)、Package、組み込みの Material の複製は、「プロジェクト全体」の範囲の対象ではありません。それを使う Scene を開き、「ロード済み Scene」の範囲で戻します。
- 古い版が使った `Assets/Radial/Generated.manifest.json` は、初めての移行のときだけ読みます。Omni は、このファイルを書き換えも消しもしません。

### バージョン管理

`Assets/Radial` は、`.meta` を含めて、丸ごとバージョン管理に入れてください。

- Scene や Prefab は、管理 Material と診断用の Material を、GUID で参照します。Scene は、ベイクのデータも GUID で参照します。これらが無いと、参照が切れます。
- 管理 Material と診断用の Material の GUID は、元の Material の GUID から計算します。ファイルが無いときは、切り替えと、対数を使うビルドの前に、同じ GUID で作り直すので、参照は戻ります。ただし、組み込みやパッケージの Material の写しに自分で加えた編集は、ファイルが無いと失われます。
- 変換した Shader と sidecar は、作り直せます。GUID は元の Asset の GUID から計算するので、作り直しても同じです。ベイクの記録の GUID は、`Generated.manifest.json` に頼ります。Scene と同じ時点の生成物を、そろえて持つほうが安全です。
- `Diagnostics/` の診断結果は、入れなくてもかまいません。

### 消したとき

`Assets/Radial` を消すと、生成物を参照していた Material、Scene、Prefab の参照が切れます。変換した Shader は、対数への切り替えで、同じ GUID のまま作り直します。管理 Material と診断用の Material は、Scene や Prefab に残った参照から元の Material を見つけ、切り替えのときと、対数を使うビルドの前に、同じ GUID で作り直します。`Assets/Radial` を消した後でも、「標準レンダリング」で、Shader も参照も元へ戻せます。ベイクの記録は、`ProjectSettings/Omni/Generated.manifest.json` が残っていれば、作り直したときに、同じ GUID を復元します。

## ProjectSettings/Omni/Generated.manifest.json

`Assets/Radial` の Material とベイクの記録のパスと GUID、元の Asset との対応を記録するファイルです。変換した Shader と HLSL の GUID は、元の Asset の GUID から計算するので、ここには記録しません。Unity の Asset ではないので、Unity の取り込みの対象になりません。

| 項目 | 内容 |
| --- | --- |
| 書くもの | 生成物を作る処理(Material の生成、ベイク、Scene BRG の準備など) |
| 中身 | JSON。`version` と、生成物ごとの `path`、`guid`、元の Asset の `sourceGuid`、`sourceLocalId`、`sourceName` |
| 使い方 | 生成物を作り直すとき、記録した GUID を使い、同じ GUID で作り直す |
| バージョン管理 | 入れる |

保存に失敗すると、Omni Manager の上部に、保存を保留している旨と、やり直しのボタン(「manifest保存を再試行」)が出ます。新しい生成物の記録を保存できないときは、その変換は成功になりません。

## ProjectSettings/Omni/RenderingMode.json

標準と対数の切り替えで選んだ描画方式を記録するファイルです。

| 項目 | 内容 |
| --- | --- |
| 書くもの | 切り替えの完了 |
| 中身 | JSON。`{ "mode": "Logarithmic" }` か `{ "mode": "Standard" }` |
| 使い方 | `Logarithmic` の間、Scene を開いたとき、Play を始めたとき、Player をビルドするときに、対象の Camera へ RadialCamera を自動で付ける |
| ファイルが無いとき | 何も記録されていない状態(未設定)として扱う |
| バージョン管理 | 入れる。無いと、ほかの環境では RadialCamera が自動で付かない |

自動で付けた RadialCamera は、Scene を保存しても、Scene のファイルには書き出しません。

## ProjectSettings/OmniEditorSettings.asset

プロジェクト共通の、Omni の Editor の設定です。設定を変えたときに、Omni が保存します。

| 項目 | 内容 |
| --- | --- |
| 中身 | 表示言語、Scene View の既定値(Near と Far、グリッド、飛行の速度、近づく操作、右ボタンの見回しの基準など) |
| バージョン管理 | チームで同じ設定を使うなら入れる。移動の速さなど、個人の好みの値も入る |

設定の画面は [メニューとショートカット](editor-menus-and-shortcuts.md) の Overlay の節を見てください。

## Assets/Settings/Omni

自作 Shader と Shader Graph の変換で、人が確かめた結果を記録する Asset です。Omni が、必要になったときに作ります。

| ファイル | 内容 |
| --- | --- |
| `OmniCustomShaderConversionConfirmations.asset` | 自作 Shader の「確認済み」と、機械判定の検出を「誤検出として承認」した記録 |
| `OmniRadialGraphWarningAcknowledgements.asset` | 変換のときに視線の警告が出る Shader Graph を、人が確かめて「確認済み」にした記録 |

どちらも、バージョン管理で共有されます。入れてください。入れないと、同じ確認を、ほかの人がやり直すことになります。

## UserSettings/Omni/AiConversion

Omni Manager から、AI にシェーダーの変換を依頼したときの、作業記録です。`UserSettings` は個人の設定の置き場なので、バージョン管理には入れません。

| 場所 | 内容 |
| --- | --- |
| `<元の Shader の GUID>/request.json` | 依頼の記録 |
| `<元の Shader の GUID>/judge.json` | 機械判定の結果 |
| `<元の Shader の GUID>/result.json` | AI が書いた結果 |
| `<元の Shader の GUID>/snapshots/<回数>/` | 依頼したときの、ファイルの退避 |

「退避から戻す」は、この退避を使います([AI にシェーダーの変換を依頼する](../../04_DeveloperGuide/ai-shader-conversion.md))。

## Logs

検証 Scene の結果は、プロジェクトの `Logs` の下に保存します。`Logs` は Unity のログのフォルダーなので、バージョン管理には入れません。

| フォルダー | 作るもの |
| --- | --- |
| `Logs/OmniRenderingRegression/<Run ID>/` | Verification Hub の「Capture」。結果の JSON、JUnit 互換の XML、画像 |
| `Logs/OmniVfxModules/<Run ID>/` | VFX の検証 Scene の撮影と採点 |
| `Logs/OmniShaderGraphModules/<Run ID>/`、`Logs/OmniShaderGraphSamples/<Run ID>/` | Shader Graph の検証 Scene の撮影と採点 |

Player で Verification Hub を動かしたときは、`Application.persistentDataPath` の `OmniRenderingRegression` に保存します。

## Library

`Library/OmniVfxCopyVerified.txt` は、対数用の VFX の写しのうち、検査に通ったものの記録です。消しても、次に必要になったときに検査し直します。`Library` は Unity のキャッシュなので、バージョン管理には入れません。

## Omni が書き換えるプロジェクトのファイル

生成物のほかに、Omni は次のプロジェクトのファイルを書き換えます。どれも、通常どおりバージョン管理に入れます。

| ファイル | 書き換える処理 | 内容 |
| --- | --- | --- |
| `Assets/` の Material(`.mat`) | 標準と対数の切り替え | Material の Shader を、同じ `.mat` のまま対数版へ、または元へ替える |
| Scene と、Material を参照する Asset(Prefab など) | 標準と対数の切り替え | 書き換えられない Material の参照を管理 Material へ、変換できない Material の参照を診断用の Material へ差し替える。「標準レンダリング」で元に戻す |
| Scene | 標準と対数の切り替え | 対象の Camera へ RadialCamera を追加して有効にする(標準では無効にする)。Undo に記録される |
| Scene | ベイク | RadialBakeBinding を持つ GameObject を作り、ベイクのデータを参照させる |
| URP の Global Settings の Asset | 描画方式の切り替え | Camera MotionVectors と SSAO の共有 resource の Shader の参照 |

## Omni を削除する前に

Omni Manager の上部で「標準レンダリング」へ戻し、対象の Material が標準の Shader へ戻ったことを確かめてください。

## 根拠にしたソース

| 内容 | ファイル | 関数や定数 |
| --- | --- | --- |
| 生成物のパス | `Assets/Omni/Core/Converter/OmniGeneratedAssetPaths.cs` | `UserDataRoot`、`UserShaderRoot`、`PackagesRoot`、`UserHlslRoot`、`GuidManifestPath`、`LegacyGuidManifestPath`、`ManagedBuiltInMaterialRoot`、`ManagedDiagnosticMaterialRoot` |
| GUID の記録 | `Assets/Omni/Core/Converter/OmniGuidManifest.cs` | `ManifestData`、`Entry`(`path`、`guid`、`sourceGuid`、`sourceLocalId`、`sourceName`) |
| 描画方式の記録 | `Assets/Omni/Core/Editor/Manager/OmniRenderingModeSettings.cs` | `DefaultPath`、`SetMode` |
| Editor の設定 | `Assets/Omni/Core/Editor/State/OmniEditorSettings.cs` | `FilePath` 属性 |
| ベイク | `Assets/Omni/Core/Editor/Manager/RadialBaker.cs`、`Assets/Omni/Core/Runtime/Bake/RadialBakeRegistry.cs` | `AssetPath`、`ResourcesPath` |
| BRG の sidecar | `Assets/Omni/Core/Editor/BatchRendering/RadialSceneBrgEditorIntegration.cs` | `GeneratedRoot`、`MaterialsRoot`、`ShadersRoot`、`ManifestPath` |
| 元を失った生成物の掃除 | `Assets/Omni/Core/Editor/Manager/RadialOrphanGeneratedAssetSweeper.cs` | クラスの説明(許可リスト方式) |
| 標準へ戻すときの扱い | `Assets/Omni/Core/Converter/OmniMaterialShaderSwitchService.cs` | `ReferenceScope.ProjectAssets` の分岐 |
| 管理 Material と診断用の Material の名前と GUID | `Assets/Omni/Core/Converter/OmniMaterialCopies.cs` | `ComputeGuid`、`Write`、`FindMissing` |
| 確認の記録 | `Assets/Omni/Core/Converter/OmniCustomShaderConversionConfirmations.cs`、`OmniRadialGraphWarningAcknowledgements.cs` | `DefaultAssetPath` |
| AI 変換依頼の記録 | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionStore.cs` | `RelativeBaseDirectory` |
| VFX の写しの検査の記録 | `Assets/Omni/Core/Converter/OmniVfxCopyInspector.cs` | `VerifiedPath` |
| VFX の写しの置き場所と印 | `Assets/Omni/Core/Converter/OmniVfxCopyLedger.cs` | `GetCopyPath`、`Stamp` |

## 関連

- [メニューとショートカット](editor-menus-and-shortcuts.md)
- [AI にシェーダーの変換を依頼する](../../04_DeveloperGuide/ai-shader-conversion.md)
- [ユーザーガイド: Omni Manager](../../02_UserGuide/omni-manager.md)
- [サポート: 移行](../../Support/Migration/index.md)
