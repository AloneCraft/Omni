---
description: "シェーダーが写像と目の位置を解くための、カメラ相対の GPU 用の値です。"
---
`GpuFrame` は、1 台のカメラの写像の設定と、目の位置、向きをまとめた値です。すべて有限な `float` です。[ViewSnapshot](api:Omni.Rendering.Radial.ViewSnapshot) の `GpuFrame` から読み、[RadialGlobalRenderSystem.WriteGpuFrameParameters](api:Omni.RadialGlobalRenderSystem) で `MaterialPropertyBlock` へ書きます。

目の位置は、巨大な絶対座標ではなく、写像の中心からの相対位置を **仮数と 2 の指数** に分けた形で持ちます(`EyeRelative` と `EyeRelativeExponent`)。写像の式は [Radial の写像](doc:technical.radial-mapping) を見てください。

<!-- members -->

### RadialScale

放射スケール *S* です。写像は 1 種類だけで、常に 1 です。

### Mode

写像をするかどうかです。`0` は写像する(Smooth Log)、`−1` は写像しません。

### LinearRadius

予約の値です。常に 0 で、写像にも判定にも使いません。

### Log2ViewScale

View Scale *M* の 2 を底とする対数(log₂ *M*)です。*M* そのものは巨大になり得るので、対数のまま渡します。

### EyeRelative

写像の中心から見た、目の相対位置の仮数です。実際の位置は `EyeRelative.xyz × 2^EyeRelativeExponent` です(写像前の Logical 空間)。`w` が 1 のときは自己中心の Orbit の写像前の表示の残りを表し、0 のときは通常の観察カメラの目を表します。

### EyeRelativeExponent

`EyeRelative` に掛ける 2 の指数です。

### ViewRow0

位置を含まない view 行列(回転だけ)の第 0 行です。

### ViewRow1

位置を含まない view 行列(回転だけ)の第 1 行です。

### ViewRow2

位置を含まない view 行列(回転だけ)の第 2 行です。

### IsFinite

すべての値が有限なら `true` です。`false` のとき、BRG は全部を表示する側へ倒します。

### IsUsable

シェルの判定に使えるなら `true` です。`IsFinite` が `true` で、`RadialScale` が 0 より大きいときです。0 以下の尺度は退化した値として、全部を表示する側へ倒します。

### GpuFrame

9 つの値から `GpuFrame` を作ります。通常は Omni が作った値を使うので、自分で作る必要はほとんどありません。非有限の値を渡しても作れますが、`IsFinite` が `false` になり、BRG は全部を表示する側へ倒します。
