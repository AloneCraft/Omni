---
description: "Radial の描画に必要な値を、物体ごとの MaterialPropertyBlock へ書く公開の入口です。"
---
`RadialGlobalRenderSystem` は Omni の Radial 描画の中心となる静的クラスで、大半は内部のためのものです。公開しているのは、外部の描画経路が、描画のたびに物体ごとの値を書くための 2 つのメソッドだけです。

物体ごとの変換は [DrawTransform](api:Omni.Rendering.Radial.DrawTransform)、カメラの値は [ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot) の `GpuFrame` から取り、書いた `MaterialPropertyBlock` を描画に付けます。全体の手順は [独自の GPU 描画とつなぐ](doc:developer.external-draw-paths) を見てください。

<!-- members -->

### WriteRadialTransformParameters

物体ごとの変換(`DrawTransform`)を、`MaterialPropertyBlock` へ書きます。写像前の相対位置と基底の仮数・指数、法線の基底、1 フレーム前の値の欄を書きます。

`block` が `null` なら何もしません。1 フレーム前の欄には現在の値を書き、「前のフレームがある」という印は付けません。剛体アンカーは無効、ラベルは表示に書き直します。毎回 `block.Clear()` してから書くと、前の描画の値が残りません。

### WriteGpuFrameParameters

カメラの GPU 用の値(`GpuFrame`)を、`MaterialPropertyBlock` へ書きます。描画と同じ、写像の中心からの相対の値です。`block` が `null` なら何もしません。

もとは、Editor の自己中心の Radial の GPU Picking と、検証の撮影のために公開されました。`frame` には、直近の描画で確定した有限の値(`ViewSnapshot.GpuFrame`)を渡します。
