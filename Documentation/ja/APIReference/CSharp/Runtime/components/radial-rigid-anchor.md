---
id: "api.type.Omni.Logical.RadialRigidAnchor"
generated: true
description: "同じ GameObject の Renderer を、中心の 1 点だけ写像し、形を保ったまま描く Component です。"
---
# RadialRigidAnchor

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.RadialRigidAnchor.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/Logical/RadialRigidAnchor.cs` |
| 継承・実装 | `MonoBehaviour, IRadialRigidAnchorProvider` |
| 属性 | `[ExecuteAlways]` `[DisallowMultipleComponent]` `[RequireComponent(typeof(Renderer))]` |

```csharp
public sealed class RadialRigidAnchor : MonoBehaviour, IRadialRigidAnchorProvider
```

`RadialRigidAnchor` は、同じ GameObject の Renderer を Radial の剛体として描きます。Renderer が必要です（`RequireComponent`）。設定の項目と公開のメンバーはありません。

Radial の写像は非線形です。頂点ごとに写すと、頂点ごとに圧縮の率が変わり、形が変わります。球のような実体ではそれが正しい絵ですが、文字やラベルは読めなくなります。`RadialRigidAnchor` を付けると、GPU でオブジェクトの原点だけを写像し、局所の形にはその点での倍率（描画距離 ÷ 論理距離）を等方にかけます。頂点を足したり、Transform を動かしたりはしません。

- 建物、機械、UI のラベルなど、1 点を基準に形を保つ対象に使います。
- 有効と無効を切り替えると、描画の対象を次の更新で選び直します。

:::caution[近似です]
中心の 1 点の写像を、形全体へ当てはめる近似です。中心から見て、対象が狭い距離の比と立体角に収まっているときだけ妥当です。惑星の地形のように、面の中でも写像を連続して評価すべき対象には使いません。
:::

写像を変える部品の全体は [Radial の写像と View Scale](../../../../05_TechnicalReference/radial-mapping.md) を見てください。

![同じ正方格子を横から比較。頂点ごとの写像では目から遠ざかる方向に細くなり、中心一点で写すと正方形を保つ。](../../../../../Shared/Diagrams/rigid-anchor-grid.svg)

矢印は目から遠ざかる向き、点は物体の原点です。左の格子の中心を距離8に置きました。中央は各頂点の距離で写像し、右は原点で決めた倍率を全頂点に掛けています。写像後の2図は同じ縮尺で、中心を揃えて拡大しています。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=radial-rigid-anchor" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=radial-rigid-anchor)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
