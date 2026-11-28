---
id: "api.type.Omni.OmniNearPatch"
generated: true
---
# OmniNearPatch

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.OmniNearPatch.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/OmniNearPatch.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Near Patch (Long Triangles)` |
| 属性 | `[DisallowMultipleComponent]` `[ExecuteAlways]` |

```csharp
public sealed class OmniNearPatch : MonoBehaviour
```

## Inspector の項目

- **Reach** (`m_Reach`、`float`、既定値 `100000f`)  
  (説明はまだありません)
- **Long Edge** (`m_LongEdge`、`float`、既定値 `1.0e5f`)  
  (説明はまだありません)

## 定数

### MaxTriangles

```csharp
public const int MaxTriangles = 65536
```

(説明はまだありません)

## 静的プロパティ

### PatchRenderers

```csharp
public static System.Collections.Generic.IReadOnlyList<Renderer> PatchRenderers { get; }
```

(説明はまだありません)

## プロパティ

### Reach

```csharp
public float Reach { get; set; }
```

(説明はまだありません)

### LongEdge

```csharp
public float LongEdge { get; set; }
```

(説明はまだありません)

### IsBaked

```csharp
public bool IsBaked { get; }
```

(説明はまだありません)

## 静的メソッド

### IsPatchRenderer

```csharp
public static bool IsPatchRenderer(Renderer renderer)
```

(説明はまだありません)

### TryGetPatchOwner

```csharp
public static bool TryGetPatchOwner(Renderer renderer, out GameObject owner)
```

(説明はまだありません)

## メソッド

### Bake

```csharp
public bool Bake()
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
