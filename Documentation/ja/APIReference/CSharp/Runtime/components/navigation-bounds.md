---
id: "api.type.Omni.Logical.NavigationBounds"
generated: true
---
# NavigationBounds

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.NavigationBounds.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/NavigationBounds.cs` |
| 継承・実装 | `MonoBehaviour, INavigationBoundsSource` |
| Add Component | `Omni/Navigation Bounds` |
| 属性 | `[DisallowMultipleComponent]` |

```csharp
public sealed class NavigationBounds : MonoBehaviour, INavigationBoundsSource
```

## Inspector の項目

- **Center** (`m_Center`、`UnityEngine.Vector3`、既定値 `UnityEngine.Vector3.zero`)  
  (説明はまだありません)
- **Size** (`m_Size`、`UnityEngine.Vector3`、既定値 `UnityEngine.Vector3.one`)  
  (説明はまだありません)

## プロパティ

### Center

```csharp
public UnityEngine.Vector3 Center { get; set; }
```

(説明はまだありません)

### Size

```csharp
public UnityEngine.Vector3 Size { get; set; }
```

(説明はまだありません)

## メソッド

### TryGetNavigationLocalBounds

```csharp
public bool TryGetNavigationLocalBounds(out Bounds localBounds)
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
