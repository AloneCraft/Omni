---
id: "api.type.Omni.Logical.RenderPose"
generated: true
description: "Logical 座標で持つ、物体の描画用のワールド姿勢(位置と基底)です。"
---
# RenderPose

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.RenderPose.md に書く。 -->

> この型は一部のメンバーだけが正式な公開 API です。ここに無い public なメンバーは内部用で、予告なく変わります。

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Render/Logical/RenderPose.cs` |

```csharp
public readonly struct RenderPose
```

`RenderPose` は、物体の Logical ワールド位置(`Position`)と、回転・非一様な拡大・せん断を含む基底(`Basis`、object から logical へ)を持つ値です。位置と基底だけが正本で、浮動小数の残差は持ちません。`PrecisionGuaranteed` は、`LogicalTransform` を起点に解決できたかどうかを表します。

Logical の値から作るときは `TryCreate` を使います。外部の描画経路では、できた姿勢を [DrawTransform](./draw-transform.md) へ渡します。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=render-pose" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=render-pose)

## 静的メソッド

### TryCreate

```csharp
public static bool TryCreate(in Omni.Logical.Position3 position, in Omni.Logical.Matrix3x3 basis, bool precisionGuaranteed, out Omni.Logical.RenderPose pose)
```

Logical の位置と基底から、`RenderPose` を作ります。基底の 9 つの成分がすべて 0 のとき(退化)は `false` を返し、`pose` は `default` です。それ以外は成功し、位置の範囲は検査しません。

`precisionGuaranteed` は結果の `PrecisionGuaranteed` にそのまま入ります。位置と基底を Logical の値として自分で管理しているなら `true` を渡します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
