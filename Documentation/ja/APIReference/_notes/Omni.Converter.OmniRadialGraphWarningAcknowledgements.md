---
description: "視線の警告が出る Shader Graph を、あなたが確かめて「確認済み」にした記録を持つ表(Asset)です。"
---
`OmniRadialGraphWarningAcknowledgements` は、Radial へ変換するときに視線の警告(変換器が直せない View Direction などの使い方)が出る Shader Graph のうち、あなたが手で直した、または問題ないと確かめたものを、「確認済み」として記録する表です。ScriptableObject の Asset で、Git で共有できます。

- Project ウィンドウの **Create > Omni > Radial Graph Warning Acknowledgements** で作れます。表が 1 つも無いときに確認済みにすると、`Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset` に自動で作ります。
- 項目は、元の Graph と、記録したときの Graph の内容の指紋です。Graph を変えると指紋が合わなくなり、警告が戻ります。
- 確認済みにする、解除するは、Omni Manager の Shaders タブ(1 件、またはすべて)から行います。このアセットの Inspector でも、すべての解除と項目の削除ができます。
- Editor 専用で、Editor のメインスレッドで呼びます。Shader Graph の変換は [Shader Graph](doc:guide.shader-graph) を見てください。

```csharp
using Omni.Converter;
using UnityEditor;
using UnityEngine;

string path = AssetDatabase.GetAssetPath(graph);
string text = System.IO.File.ReadAllText(path);
OmniRadialGraphWarningAcknowledgements.Acknowledge(graph, text);
```

<!-- members -->

### DefaultAssetPath

表が 1 つも無いときに、「確認済みにする」が表を作る場所です。`Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset` です。

### entries

確認済みの Graph と、記録したときの内容の指紋の一覧です。Inspector で編集できます。

### Changed

どれかの表の中身が変わったときに呼ばれるイベントです(確認済みにする、解除、Inspector での編集、Undo と Redo)。Omni Manager の Shaders タブは、どの経路で変えても、これで警告の件数と詳細を表に合わせます。

### ComputeContentHash

Graph の内容の指紋(SHA-256 を小文字の 16 進で表した文字列)を返します。Git の改行の変換で、同じ Graph の指紋が変わらないように、改行を LF にそろえてから求めます。`null` は空の文字列として扱います。

### GetState

プロジェクトの全ての表から、Graph の確認済みの状態を求めます。`None`(記録なし)、`Acknowledged`(記録があり、今の内容と指紋が合う。警告を止めます)、`Changed`(記録の後に Graph が変わった。警告が戻ります)のどれかを返します。`graph` が `null` なら `None` です。`graphText` は Graph の今の内容です。

### Acknowledge

Graph を、今の内容で確認済みにします。既に記録があれば指紋を書き換え、無ければ最初の表に足します。表が無ければ [DefaultAssetPath](api:Omni.Converter.OmniRadialGraphWarningAcknowledgements.DefaultAssetPath) に作ります。Undo できます。書き込んだ表を返します。`graph` が `null` のときは例外を投げます。

### Unacknowledge

Graph の確認済みを、全ての表から外します(警告が戻ります)。Undo できます。外した件数を返します。

### UnacknowledgeAll

全ての表の確認済みを外します(全ての警告が戻ります)。Undo できます。外した件数を返します。

### Clear

この表の確認済みを全て外します。Undo できます。外した件数を返します。

### CountAll

プロジェクトの全ての表にある、確認済みの記録の数の合計です。
