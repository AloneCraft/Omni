---
id: "api.type.Omni.OmniVirtualShadowsSceneSwitch"
generated: true
description: "この Scene では、既定が無効でも Virtual Shadows を使う、という目印の Component です。"
---
# OmniVirtualShadowsSceneSwitch

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.OmniVirtualShadowsSceneSwitch.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowsSceneSwitch.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Rendering/Virtual Shadows Scene Switch` |
| 属性 | `[DisallowMultipleComponent]` |

```csharp
public sealed class OmniVirtualShadowsSceneSwitch : MonoBehaviour
```

`OmniVirtualShadowsSceneSwitch` は、この Component がある Scene で、Renderer の Virtual Shadows(仮想シャドウマップ)を使うための目印です。OmniVirtualShadowsFeature の既定が無効でも、有効な Component が 1 つでもあれば使われます。

- Inspector の **Add Component** で、**Omni > Rendering > Virtual Shadows Scene Switch** から足します。1 つの GameObject に 1 つだけ付けられます。
- すべての Scene で使うときは、Component ではなく、Feature の「全ての Scene で使う」をオンにします。
- 設定する項目はありません。有効な Component の数だけを、Feature が見ます。使い方の全体は [影](../../../../02_UserGuide/shadows.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=lighting&amp;type=omni-virtual-shadows-scene-switch" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=lighting&type=omni-virtual-shadows-scene-switch)

## 静的プロパティ

### ActiveCount

```csharp
public static int ActiveCount { get; private set; }
```

今有効な Component の数です。Feature は 1 以上かどうかを見ます。Component が有効になると 1 増え、無効になると 1 減ります(0 より小さくはなりません)。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
