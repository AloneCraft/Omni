---
id: "api.type.Omni.RadialSwitchExcludedCamera"
generated: true
description: "対数への切り替えの対象から、Camera を外す目印の Component です。"
---
# RadialSwitchExcludedCamera

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.RadialSwitchExcludedCamera.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/RadialSwitchExcludedCamera.cs` |
| 継承・実装 | `MonoBehaviour` |
| Add Component | `Omni/Radial Switch Excluded Camera` |
| 属性 | `[DisallowMultipleComponent]` |

```csharp
public sealed class RadialSwitchExcludedCamera : MonoBehaviour
```

`RadialSwitchExcludedCamera` は、Camera(と子の Camera)を、対数描画への切り替えの対象から外す目印です。付けた Camera には [RadialCamera](./radial-camera.md) が付かず、標準の Unity のまま描きます。

- Inspector の **Add Component** で、**Omni > Radial Switch Excluded Camera** から足します。1 つの GameObject に 1 つだけ付けられます。
- 標準の Unity と Omni を同じ Scene で並べて比べる検証 Scene などで使います。切り替えの流れは [標準描画と対数描画を切り替える](../../../../01_QuickStart/switch-to-radial.md) を見てください。
- 設定する項目はありません。付いているかどうかだけが意味を持ちます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=radial-switch-excluded-camera" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=radial-switch-excluded-camera)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
