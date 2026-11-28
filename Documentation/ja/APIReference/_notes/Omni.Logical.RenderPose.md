---
description: "Logical 座標で持つ、物体の描画用のワールド姿勢(位置と基底)です。"
---
`RenderPose` は、物体の Logical ワールド位置(`Position`)と、回転・非一様な拡大・せん断を含む基底(`Basis`、object から logical へ)を持つ値です。位置と基底だけが正本で、浮動小数の残差は持ちません。`PrecisionGuaranteed` は、`LogicalTransform` を起点に解決できたかどうかを表します。

Logical の値から作るときは `TryCreate` を使います。外部の描画経路では、できた姿勢を [DrawTransform](api:Omni.Rendering.Radial.DrawTransform) へ渡します。

<!-- members -->

### TryCreate

Logical の位置と基底から、`RenderPose` を作ります。基底の 9 つの成分がすべて 0 のとき(退化)は `false` を返し、`pose` は `default` です。それ以外は成功し、位置の範囲は検査しません。

`precisionGuaranteed` は結果の `PrecisionGuaranteed` にそのまま入ります。位置と基底を Logical の値として自分で管理しているなら `true` を渡します。
