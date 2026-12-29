---
id: "api.type.Omni.RadialViewRegistry"
generated: true
description: "カメラの描画ごとに作られる Radial のビューの状態(ViewSnapshot)を公開する入口です。"
---
# RadialViewRegistry

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.RadialViewRegistry.md に書く。 -->

> この型は一部のメンバーだけが正式な公開 API です。ここに無い public なメンバーは内部用で、予告なく変わります。

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/RadialViewRegistry.cs` |

```csharp
public static class RadialViewRegistry
```

`RadialViewRegistry` は、Omni が描画の準備のときに公開した `ViewSnapshot` を、ビューの ID から引く静的クラスです。外部の描画経路は、ここから描画中のカメラの写像の中心や GPU 用の値を読みます。使い方は [独自の GPU 描画とつなぐ](../../../../04_DeveloperGuide/external-draw-paths.md) を見てください。公開の API は `TryGetCurrent` だけです。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=radial-view-registry" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=radial-view-registry)

## 静的メソッド

### TryGetCurrent

```csharp
public static bool TryGetCurrent(EntityId viewId, out Omni.Rendering.Radial.ViewSnapshot snapshot)
```

現在の Unity のフレームに公開された、そのビューの [ViewSnapshot](./view-snapshot.md) を取り出します。`true` のときだけ `snapshot` が有効です。

`viewId` が `EntityId.None` のとき、まだ公開されていないとき、前のフレームの古い値しかないときは `false` を返し、`snapshot` は `default` です。`false` のときは、そのフレームは描かずに待ってください(BRG は、全部を表示する側へ倒します)。`viewId` には、Camera の `GetEntityId()` か、BRG のコールバックの `context.viewID.GetEntityId()` を渡します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
