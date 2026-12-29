---
id: "api.type.Omni.Converter.OmniCustomShaderConversionConfirmations"
generated: true
description: "自作 Shader の AI 変換の結果を「確認済み」にした記録と、機械判定の検出を「誤り」と承認した記録を持つ表(Asset)です。"
---
# OmniCustomShaderConversionConfirmations

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Converter.OmniCustomShaderConversionConfirmations.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Converter` |
| アセンブリ | `Omni.Converter` |
| ソース | `Assets/Omni/Core/Converter/OmniCustomShaderConversionConfirmations.cs` |
| 継承・実装 | `ScriptableObject` |
| Create メニュー | `Assets/Create/Omni/Custom Shader Conversion Confirmations` |

```csharp
public sealed class OmniCustomShaderConversionConfirmations : ScriptableObject
```

`OmniCustomShaderConversionConfirmations` は、自作 Shader(あなたが編集できる .shader と .shadergraph)の AI 変換で、機械判定に合格した結果を「確認済み」にした記録と、機械判定の検出を「この検出は誤り」と承認した記録を持つ表です。ScriptableObject の Asset で、Git で共有できます。[OmniRadialGraphWarningAcknowledgements](./omni-radial-graph-warning-acknowledgements.md) と同じ作りです。

- Project ウィンドウの **Create > Omni > Custom Shader Conversion Confirmations** で作れます。表が 1 つも無いときに確認や承認をすると、`Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset` に自動で作ります。
- 項目は、元の Shader と、確認したときの元の指紋と出力の指紋です。元か出力が変わると指紋が合わなくなり、「確認済み」から「変換済み・未確認」に戻ります。
- 承認した検出は、検出箇所の指紋の一覧として、元の Shader ごとに持ちます。確認済みにする前にも承認できます。
- 操作は Omni Manager の Shaders タブからもできます。Undo できる操作は、その場でファイルに保存します。Editor 専用で、Editor のメインスレッドで呼びます。流れは [AI で Shader を変換する](../../../../04_DeveloperGuide/ai-shader-conversion.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=editor&amp;type=omni-custom-shader-conversion-confirmations" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=editor&type=omni-custom-shader-conversion-confirmations)

## Inspector の項目

- **Entries** (`entries`、`List<Entry>`、既定値 `new List<Entry>()`)  
  確認済みの記録と承認した検出の一覧です。Inspector で編集できます。

## 定数

### DefaultAssetPath

```csharp
public const string DefaultAssetPath = "Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset"
```

表が 1 つも無いときに、確認や承認が表を作る場所です。`Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset` です。

### CurrentJudgeSchema

```csharp
public const int CurrentJudgeSchema = 1
```

機械判定の仕様の版です。判定の規則(J1〜J6、G1〜G5)を変えて、過去の合格を信用できなくなったときに上げます。記録の版と違う項目は、状態が `Changed` になり、確かめ直しが要ります。

### KindShaderLab

```csharp
public const string KindShaderLab = "shaderlab"
```

`kind` に渡す値で、ShaderLab で書かれた Shader(.shader)を表します。値は `shaderlab` です。

### KindGraph

```csharp
public const string KindGraph = "graph"
```

`kind` に渡す値で、Shader Graph を表します。値は `graph` です。

## イベント

### Changed

```csharp
public static event Action Changed
```

どれかの表の中身が変わったときに呼ばれるイベントです(確認、解除、承認、Inspector での編集、Undo と Redo)。Omni Manager の Shaders タブは、どの経路で変えても、これで状態の表示を表に合わせます。

## 静的メソッド

### Evaluate

```csharp
public static State Evaluate(Shader source, string currentSourceFingerprint, string currentOutputFingerprint)
```

元の Shader の確認済みの状態を、プロジェクトの全ての表から求めて、`None`(記録なし)、`Confirmed`(記録があり指紋が合う)、`Changed`(記録の後に元・出力・判定の版が変わった)のどれかを返します。`currentOutputFingerprint` が空のとき(生成物が無い、clone の直後など)は、元の指紋と判定の版だけで比べます。`source` が `null` なら `None` です。

```csharp
public static State Evaluate(string sourcePath, string currentSourceFingerprint, string currentOutputFingerprint)
```

`Evaluate(Shader, string, string)` の、元の Shader を Asset のパスで指定する版です。パスから Shader を読めなければ `None` です。

### Confirm

```csharp
public static OmniCustomShaderConversionConfirmations Confirm(Shader source, string kind, string sourceFingerprint, string outputFingerprint)
```

元の Shader を、今の指紋で確認済みにします。既に項目があれば書き換え(承認した検出は残します)、無ければ最初の表に足します。表が無ければ [DefaultAssetPath](./omni-custom-shader-conversion-confirmations.md#defaultassetpath) に作ります。Undo できます。書き込んだ表を返します。`source` が `null` のとき、または `sourceFingerprint` が空のときは、例外を投げます。

### Unconfirm

```csharp
public static int Unconfirm(Shader source)
```

元の Shader の確認済みを、全ての表から外します(状態は「記録なし」に戻ります)。承認した検出は残します。Undo できます。外した件数を返します。

### UnconfirmAll

```csharp
public static int UnconfirmAll()
```

全ての表の確認済みを外します。承認した検出は残します。Undo できます。外した件数を返します。

### ApproveSilentHit

```csharp
public static bool ApproveSilentHit(Shader source, string kind, string hitFingerprint)
```

機械判定の検出(OmniJudgeSilentHit の指紋 `hitFingerprint`)を「誤り」と承認します。確認済みでなくても記録できます。承認を新しく記録できたら `true` です。既に承認済みのとき、指紋が空のときは、何もせず `false` を返します。Undo できます。`source` が `null` のときは例外を投げます。

### RevokeSilentHit

```csharp
public static bool RevokeSilentHit(Shader source, string hitFingerprint)
```

承認した検出を取り消します(検出が戻ります)。取り消せたら `true`、該当が無ければ `false` です。Undo できます。

### TryGetApprovedFingerprints

```csharp
public static bool TryGetApprovedFingerprints(string sourcePath, out HashSet<string> fingerprints)
```

元の Shader(Asset のパス)で承認済みの検出の指紋を集めて、機械判定の `JudgeOptions.approvedSilentHits` に渡せる集合として `fingerprints` に入れます。承認が 1 件も無いとき、または Shader を読めないときは `false` で、`fingerprints` は空の集合です。

### CountAll

```csharp
public static int CountAll()
```

プロジェクトの全ての表にある、項目(確認と承認)の数の合計です。

## メソッド

### ClearConfirmations

```csharp
public int ClearConfirmations()
```

この表の確認済みを全て外します(承認した検出は残します)。Undo できます。外した件数を返します。

### Clear

```csharp
public int Clear()
```

この表の全ての項目(確認と承認)を消します。Undo できます。消した項目の数を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
