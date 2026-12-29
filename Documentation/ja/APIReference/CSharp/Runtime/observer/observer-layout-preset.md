---
id: "api.type.Omni.Observer.ObserverLayoutPreset"
generated: true
description: "観察の枠の並べ方です。"
---
# ObserverLayoutPreset

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Observer.ObserverLayoutPreset.md に書く。 -->

| | |
| --- | --- |
| 種類 | 列挙型 |
| 名前空間 | `Omni.Observer` |
| アセンブリ | `Omni.RadialObserver` |
| ソース | `Assets/Omni/Core/Runtime/Observer/RadialObserverLayout.cs` |

```csharp
public enum ObserverLayoutPreset
```

観察の枠の並べ方です。[RadialObserverRig](./radial-observer-rig.md) の `Layout` で選びます。枠は画面の中に収まり、互いに重なりません。表示しない枠の Camera は無効になります。

たとえばCombinedで100%を指定すると、周回枠は80%、固定列は20%になります。

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/authoring-examples/index.html?case=observer" title="画面内で観察枠を配置する" loading="lazy" height="570"></iframe>

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=observer&amp;type=observer-layout-preset" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=observer&type=observer-layout-preset)

## 値

| 名前 | 値 | 説明 |
| --- | --- | --- |
| `OrbitWipe` | `0` | 周回の枠（枠 0）1 つを、`Corner` の隅に小さく置きます。一辺は `OrbitWipeArea` です。時間で変わる異常を探す用途です。 |
| `FixedGrid` | `1` | 固定の 4 枠（枠 1〜4: Front、Right、Top、Iso）を、`Corner` の隅に 2×2 で置きます。全体の一辺は `GridArea` です。角度ごとの静止した確認と、画像の比較の用途です。 |
| `Combined` | `2` | 周回の枠を一辺 `GridArea` で置き、固定の 4 枠を一辺 `GridArea` の 1/4 で、その横（画面の内側）に縦に並べます。`GridArea` は 0.8 までに丸めます。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
