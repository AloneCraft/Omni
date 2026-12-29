---
id: "api.type.Omni.Rendering.Radial.DrawTransform"
generated: true
description: "1 台の Radial カメラから見た、1 つの物体の一時的な表示の変換です。"
---
# DrawTransform

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Rendering.Radial.DrawTransform.md に書く。 -->

> この型は一部のメンバーだけが正式な公開 API です。ここに無い public なメンバーは内部用で、予告なく変わります。

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Rendering.Radial` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Rendering/Radial/DrawTransform.cs` |

```csharp
public readonly struct DrawTransform
```

`DrawTransform` は、写像の中心から見た物体の相対位置と、物体の基底(回転・拡大・せん断)を、**仮数と 2 の指数** に分けて持つ値です。位置も基底も Logical 空間(写像前)の値で、巨大な絶対座標の `float` は作りません。

Component ではなく、Scene や Prefab には保存されません。作ったら [RadialGlobalRenderSystem.WriteRadialTransformParameters](./radial-global-render-system.md) で `MaterialPropertyBlock` へ書き、シェーダーへ渡します。外部の描画経路での使い方は [独自の GPU 描画とつなぐ](../../../../04_DeveloperGuide/external-draw-paths.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=rendering&amp;type=draw-transform" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=rendering&type=draw-transform)

## 静的メソッド

### TryCreate

```csharp
public static bool TryCreate(global::UnityEngine.Transform radialCenter, global::UnityEngine.Transform target, out Omni.Rendering.Radial.DrawTransform result)
```

写像の中心の Transform と、対象の Transform から、`DrawTransform` を作ります。どちらの Transform も Logical 空間の姿勢([RenderPose](./render-pose.md))として解決し、位置の差を取ってから、仮数と指数へ分けます。

どちらかが `null` のとき、姿勢を解決できないとき、値を有限の `float` へ収められないときは `false` を返し、`result` は `default` です。

```csharp
public static bool TryCreate(in Omni.Logical.Position3 logicalCenter, in Omni.Logical.RenderPose pose, out Omni.Rendering.Radial.DrawTransform result)
```

写像の中心(Logical 位置)と、解決済みの物体の姿勢から、`DrawTransform` を作ります。中心には [ViewSnapshot](./view-snapshot.md) の `WarpCenter` を渡します。GPU 本体の描画、有限の描画用の写し、独自の選択の輪郭が、同じ姿勢を使い回すための入口です。

位置の差や基底を有限の `float` へ収められないときは `false` を返し、`result` は `default` です。`pose.PrecisionGuaranteed` の値は、結果へそのまま引き継がれます。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
