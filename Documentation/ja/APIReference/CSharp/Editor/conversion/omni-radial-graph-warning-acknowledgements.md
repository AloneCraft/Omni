---
id: "api.type.Omni.Converter.OmniRadialGraphWarningAcknowledgements"
generated: true
---
# OmniRadialGraphWarningAcknowledgements

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Converter.OmniRadialGraphWarningAcknowledgements.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Converter` |
| アセンブリ | `Omni.Converter` |
| ソース | `Assets/Omni/Core/Converter/OmniRadialGraphWarningAcknowledgements.cs` |
| 継承・実装 | `ScriptableObject` |
| Create メニュー | `Assets/Create/Omni/Radial Graph Warning Acknowledgements` |

```csharp
public sealed class OmniRadialGraphWarningAcknowledgements : ScriptableObject
```

## Inspector の項目

- **Entries** (`entries`、`List<Entry>`、既定値 `new List<Entry>()`)  
  (説明はまだありません)

## 定数

### DefaultAssetPath

```csharp
public const string DefaultAssetPath = "Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset"
```

(説明はまだありません)

## イベント

### Changed

```csharp
public static event Action Changed
```

(説明はまだありません)

## 静的メソッド

### ComputeContentHash

```csharp
public static string ComputeContentHash(string graphText)
```

(説明はまだありません)

### GetState

```csharp
public static State GetState(Shader graph, string graphText)
```

(説明はまだありません)

### Acknowledge

```csharp
public static OmniRadialGraphWarningAcknowledgements Acknowledge(Shader graph, string graphText)
```

(説明はまだありません)

### Unacknowledge

```csharp
public static int Unacknowledge(Shader graph)
```

(説明はまだありません)

### UnacknowledgeAll

```csharp
public static int UnacknowledgeAll()
```

(説明はまだありません)

### CountAll

```csharp
public static int CountAll()
```

(説明はまだありません)

## メソッド

### Clear

```csharp
public int Clear()
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
