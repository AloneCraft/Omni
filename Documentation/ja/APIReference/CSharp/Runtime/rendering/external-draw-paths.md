---
id: "api.type.Omni.ExternalDrawPaths"
generated: true
---
# ExternalDrawPaths

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.ExternalDrawPaths.md に書く。 -->

> この型は一部のメンバーだけが正式な公開 API です。ここに無い public なメンバーは内部用で、予告なく変わります。

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.Managed.cs`、`Assets/Omni/Core/Runtime/Render/ExternalDrawPaths.cs` |

```csharp
public static class ExternalDrawPaths
```

## 静的メソッド

### Register

```csharp
public static ExternalDrawRegistration Register(in ExternalDrawSettings settings, Action<ExternalDrawContext> draw)
```

(説明はまだありません)

```csharp
public static IDisposable Register(Func<ExternalDrawRequirements> provider)
```

(説明はまだありません)

### SuppressesComparisonTargets

```csharp
public static bool SuppressesComparisonTargets(UnityEngine.Camera camera)
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
