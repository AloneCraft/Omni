---
description: "1 台の Radial カメラから見た、1 つの物体の一時的な表示の変換です。"
---
`DrawTransform` は、写像の中心から見た物体の相対位置と、物体の基底(回転・拡大・せん断)を、**仮数と 2 の指数** に分けて持つ値です。位置も基底も Logical 空間(写像前)の値で、巨大な絶対座標の `float` は作りません。

Component ではなく、Scene や Prefab には保存されません。作ったら [RadialGlobalRenderSystem.WriteRadialTransformParameters](api:Omni.RadialGlobalRenderSystem) で `MaterialPropertyBlock` へ書き、シェーダーへ渡します。外部の描画経路での使い方は [独自の GPU 描画とつなぐ](doc:developer.external-draw-paths) を見てください。

<!-- members -->

### TryCreate(global::UnityEngine.Transform, global::UnityEngine.Transform, out Omni.Rendering.Radial.DrawTransform)

写像の中心の Transform と、対象の Transform から、`DrawTransform` を作ります。どちらの Transform も Logical 空間の姿勢([RenderPose](api:Omni.Logical.RenderPose))として解決し、位置の差を取ってから、仮数と指数へ分けます。

どちらかが `null` のとき、姿勢を解決できないとき、値を有限の `float` へ収められないときは `false` を返し、`result` は `default` です。

### TryCreate(in Omni.Logical.Position3, in Omni.Logical.RenderPose, out Omni.Rendering.Radial.DrawTransform)

写像の中心(Logical 位置)と、解決済みの物体の姿勢から、`DrawTransform` を作ります。中心には [ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot) の `WarpCenter` を渡します。GPU 本体の描画、有限の描画用の写し、独自の選択の輪郭が、同じ姿勢を使い回すための入口です。

位置の差や基底を有限の `float` へ収められないときは `false` を返し、`result` は `default` です。`pose.PrecisionGuaranteed` の値は、結果へそのまま引き継がれます。
