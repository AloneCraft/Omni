---
description: "Omni が変換できない Shader の代わりに使う、URP の Shader を登録する表(Asset)です。"
---
`OmniRadialShaderSubstitutes` は、Omni が変換できない Shader(固定機能や Built-in 専用のものなど)の代わりに、あなたが用意した URP の Shader を、変換元として登録する表です。ScriptableObject の Asset です。

- Project ウィンドウの **Create > Omni > Radial Shader Substitutes** で作ります。1 つの項目は、元の Shader(source)と代わりの Shader(substitute)の組です。プロジェクトに複数の表があっても構いません。
- 元の Shader とそのファイルは変えません。元の Shader を使う Material を対数へ切り替えるときだけ、代わりの Shader から作った対数版を使います。標準へ戻すと、元の Shader に戻ります。
- 代わりの Shader は、元の Shader の全ての Property を、同じ名前・同じ型で宣言する必要があります(Float と Range は同じ型として扱います)。また、URP の Shader として通常の検査(OmniShaderPipelineValidator)を通る必要があります。どちらかを満たさないと、変換しません。名前が `Hidden/` で始まる Shader は、代わりには使えません。
- Editor 専用です。変換の全体は [Shader の変換](doc:guide.shader-conversion) を見てください。

<!-- members -->

### entries

登録する、元の Shader と代わりの Shader の組の一覧です。Inspector で編集します。

### TryGetSubstitute

プロジェクトの全ての表から、`source` の代わりの Shader を探し、見つかって使えれば `substitute` に入れて `true` を返します。登録が無いときは `false` で、`reason` は空です。登録があっても使えないときも `false` で、`reason` に理由を入れます。使えないのは、表どうしで代わりが食い違うとき、代わりが空・元と同じ・`Hidden/` のとき、元の Property を同じ型で宣言していないときです。`source` が `null` のときは `false` で、`reason` は空です。Editor 専用です。
