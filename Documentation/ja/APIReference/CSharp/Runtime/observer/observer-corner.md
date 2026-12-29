---
id: "api.type.Omni.Observer.ObserverCorner"
generated: true
description: "観察の枠を寄せる画面の隅です。"
---
# ObserverCorner

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Observer.ObserverCorner.md に書く。 -->

| | |
| --- | --- |
| 種類 | 列挙型 |
| 名前空間 | `Omni.Observer` |
| アセンブリ | `Omni.RadialObserver` |
| ソース | `Assets/Omni/Core/Runtime/Observer/RadialObserverLayout.cs` |

```csharp
public enum ObserverCorner
```

観察の枠を寄せる画面の隅です。[RadialObserverRig](./radial-observer-rig.md) の `Corner` で選びます。どのレイアウト（[ObserverLayoutPreset](./observer-layout-preset.md)）でも、枠のまとまりをこの隅に接して置きます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=observer&amp;type=observer-corner" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=observer&type=observer-corner)

## 値

| 名前 | 値 | 説明 |
| --- | --- | --- |
| `BottomRight` | `0` | 右下に置きます。 |
| `BottomLeft` | `1` | 左下に置きます。 |
| `TopRight` | `2` | 右上に置きます。 |
| `TopLeft` | `3` | 左上に置きます。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
