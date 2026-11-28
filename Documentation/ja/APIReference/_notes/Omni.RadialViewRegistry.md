---
description: "カメラの描画ごとに作られる Radial のビューの状態(ViewSnapshot)を公開する入口です。"
---
`RadialViewRegistry` は、Omni が描画の準備のときに公開した `ViewSnapshot` を、ビューの ID から引く静的クラスです。外部の描画経路は、ここから描画中のカメラの写像の中心や GPU 用の値を読みます。使い方は [独自の GPU 描画とつなぐ](doc:developer.external-draw-paths) を見てください。公開の API は `TryGetCurrent` だけです。

<!-- members -->

### TryGetCurrent(EntityId, out Omni.Rendering.Radial.ViewSnapshot)

現在の Unity のフレームに公開された、そのビューの [ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot) を取り出します。`true` のときだけ `snapshot` が有効です。

`viewId` が `EntityId.None` のとき、まだ公開されていないとき、前のフレームの古い値しかないときは `false` を返し、`snapshot` は `default` です。`false` のときは、そのフレームは描かずに待ってください(BRG は、全部を表示する側へ倒します)。`viewId` には、Camera の `GetEntityId()` か、BRG のコールバックの `context.viewID.GetEntityId()` を渡します。
