---
id: "api.type.Omni.BatchRendering.RadialSceneBatchRendererExclusion"
generated: true
description: "付けた MeshRenderer を Scene BRG の自動の収集から外し、通常の Radial の MeshRenderer の経路で描く印の Component です。"
---
# RadialSceneBatchRendererExclusion

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.BatchRendering.RadialSceneBatchRendererExclusion.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.BatchRendering` |
| アセンブリ | `Omni.BatchRendering.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchRendererExclusion.cs` |
| 継承・実装 | `MonoBehaviour` |
| 属性 | `[ExecuteAlways]` `[DisallowMultipleComponent]` |

```csharp
public sealed class RadialSceneBatchRendererExclusion : MonoBehaviour
```

`RadialSceneBatchRendererExclusion` は、同じ GameObject の MeshRenderer を [Scene BRG](../../../../02_UserGuide/scene-brg.md) に載せず、通常の Radial の MeshRenderer の経路に残す印です。設定の項目はありません。外れるのはその Renderer だけで、Scene 全体の Scene BRG は止まりません。

- Animator が `material.*` を書くなど、Omni 以外が MaterialPropertyBlock を設定する Renderer に付けます。MaterialPropertyBlock は保ちます。
- 印が無くても、Omni 以外の MaterialPropertyBlock を持つ Renderer、永続的な Asset ではない Material を使う Renderer、`RadialIdentityWarp` を付けた Renderer は、自動で外します。
- 外した Renderer は、Console に 1 度だけ `[Omni][Scene BRG]` で始まるメッセージを出します。
- 有効と無効を切り替えると、Scene BRG を作り直します。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=radial-scene-batch-renderer-exclusion" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=radial-scene-batch-renderer-exclusion)

## 静的メソッド

### RegisterUnmappedSceneMaterial

```csharp
public static void RegisterUnmappedSceneMaterial(System.Func<MeshRenderer, int, Material, bool> predicate)
```

永続的な Material へ戻せない Scene の Material を判定する関数を登録します。関数が `true` を返したスロットを持つ MeshRenderer は、Scene BRG から外します。Omni の Editor が起動時に登録します。登録できる関数は 1 つだけで、呼ぶと前の関数を置き換えます。利用者のコードから呼ぶと Omni の判定が無効になるので、通常は呼びません。

### RegisterExternalMaterialOwnership

```csharp
public static void RegisterExternalMaterialOwnership(System.Func<Material, bool> ownership)
```

Scene BRG に載せない Material を判定する関数を登録します。関数が `true` を返す Material を 1 つでも使う MeshRenderer は、Scene BRG から外します。登録できる関数は 1 つだけで、呼ぶと前の関数を置き換えます。`null` を渡すと登録を外します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
