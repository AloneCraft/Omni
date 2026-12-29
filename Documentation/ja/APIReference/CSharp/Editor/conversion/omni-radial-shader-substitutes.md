---
id: "api.type.Omni.Converter.OmniRadialShaderSubstitutes"
generated: true
description: "Omni が変換できない Shader の代わりに使う、URP の Shader を登録する表(Asset)です。"
---
# OmniRadialShaderSubstitutes

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Converter.OmniRadialShaderSubstitutes.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Converter` |
| アセンブリ | `Omni.Converter` |
| ソース | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` |
| 継承・実装 | `ScriptableObject` |
| Create メニュー | `Assets/Create/Omni/Radial Shader Substitutes` |

```csharp
public sealed class OmniRadialShaderSubstitutes : ScriptableObject
```

`OmniRadialShaderSubstitutes` は、Omni が変換できない Shader(固定機能や Built-in 専用のものなど)の代わりに、あなたが用意した URP の Shader を、変換元として登録する表です。ScriptableObject の Asset です。

- Project ウィンドウの **Create > Omni > Radial Shader Substitutes** で作ります。1 つの項目は、元の Shader(source)と代わりの Shader(substitute)の組です。プロジェクトに複数の表があっても構いません。
- 元の Shader とそのファイルは変えません。元の Shader を使う Material を対数へ切り替えるときだけ、代わりの Shader から作った対数版を使います。標準へ戻すと、元の Shader に戻ります。
- 代わりの Shader は、元の Shader の全ての Property を、同じ名前・同じ型で宣言する必要があります(Float と Range は同じ型として扱います)。また、URP の Shader として通常の検査(OmniShaderPipelineValidator)を通る必要があります。どちらかを満たさないと、変換しません。名前が `Hidden/` で始まる Shader は、代わりには使えません。
- Editor 専用です。変換の全体は [Shader の変換](../../../../02_UserGuide/shader-conversion.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=editor&amp;type=omni-radial-shader-substitutes" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=editor&type=omni-radial-shader-substitutes)

## Inspector の項目

- **Entries** (`entries`、`List<Entry>`、既定値 `new List<Entry>()`)  
  登録する、元の Shader と代わりの Shader の組の一覧です。Inspector で編集します。

## 静的メソッド

### TryGetSubstitute

```csharp
public static bool TryGetSubstitute(Shader source, out Shader substitute, out string reason)
```

プロジェクトの全ての表から、`source` の代わりの Shader を探し、見つかって使えれば `substitute` に入れて `true` を返します。登録が無いときは `false` で、`reason` は空です。登録があっても使えないときも `false` で、`reason` に理由を入れます。使えないのは、表どうしで代わりが食い違うとき、代わりが空・元と同じ・`Hidden/` のとき、元の Property を同じ型で宣言していないときです。`source` が `null` のときは `false` で、`reason` は空です。Editor 専用です。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
