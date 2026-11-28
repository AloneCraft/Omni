---
id: "api.type.Omni.Converter.OmniCustomShaderConversionConfirmations"
generated: true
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

## Inspector の項目

- **Entries** (`entries`、`List<Entry>`、既定値 `new List<Entry>()`)  
  (説明はまだありません)

## 定数

### DefaultAssetPath

```csharp
public const string DefaultAssetPath = "Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset"
```

(説明はまだありません)

### CurrentJudgeSchema

```csharp
public const int CurrentJudgeSchema = 1
```

(説明はまだありません)

### KindShaderLab

```csharp
public const string KindShaderLab = "shaderlab"
```

(説明はまだありません)

### KindGraph

```csharp
public const string KindGraph = "graph"
```

(説明はまだありません)

## イベント

### Changed

```csharp
public static event Action Changed
```

(説明はまだありません)

## 静的メソッド

### Evaluate

```csharp
public static State Evaluate(Shader source, string currentSourceFingerprint, string currentOutputFingerprint)
```

(説明はまだありません)

```csharp
public static State Evaluate(string sourcePath, string currentSourceFingerprint, string currentOutputFingerprint)
```

(説明はまだありません)

### Confirm

```csharp
public static OmniCustomShaderConversionConfirmations Confirm(Shader source, string kind, string sourceFingerprint, string outputFingerprint)
```

(説明はまだありません)

### Unconfirm

```csharp
public static int Unconfirm(Shader source)
```

(説明はまだありません)

### UnconfirmAll

```csharp
public static int UnconfirmAll()
```

(説明はまだありません)

### ApproveSilentHit

```csharp
public static bool ApproveSilentHit(Shader source, string kind, string hitFingerprint)
```

(説明はまだありません)

### RevokeSilentHit

```csharp
public static bool RevokeSilentHit(Shader source, string hitFingerprint)
```

(説明はまだありません)

### TryGetApprovedFingerprints

```csharp
public static bool TryGetApprovedFingerprints(string sourcePath, out HashSet<string> fingerprints)
```

(説明はまだありません)

### CountAll

```csharp
public static int CountAll()
```

(説明はまだありません)

## メソッド

### ClearConfirmations

```csharp
public int ClearConfirmations()
```

(説明はまだありません)

### Clear

```csharp
public int Clear()
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
