---
id: advanced.giant-and-tiny
status: draft
description: "30 nm の物体と 1 m の物体を、同じ画面に出す手順。論理 Near を小さくして View Scale を上げる理由を、写像の式と検証用の Scene の値で説明する。"
---
# 巨大な物体と微小な物体を共存させる

実現できる範囲: **本体だけでできる(core)**。Omni 本体の機能だけで、このページの手順を試せます。

近くにある 1 m の球と、その上にある 30 nm(1 mm の 3 万分の 1)の形を、同じ画面に出します。Omni は、論理 Near を小さくして View Scale を上げることで、ここまで大きさの違う物を、1 台のカメラで描きます。

## 完成イメージ

画面の上のほうに、とても小さな球が、下のほうに、1 m の球が見えます。両方の形が見えます。

上と下の円の大きさだけから実寸比は読めません。距離も違うからです。標準・対数を比較する前に、両方の球が画面にあることを確かめます。

![検証 Scene の上下に映る二つの球](../../Shared/Images/nanometres-metres.webp)

このページの値は、Omni の検証用の Scene `Scale_NanometresAndMetres` と `Scale_MillimetresAndMetres`(開発プロジェクトの `Assets/Developer/Verification/Core/Examples`)から取りました。この Scene は、標準の描画と対数の描画を、並べて見比べるための検証用です。

## 前提

- Omni 本体が入っています([インストール](../01_QuickStart/install.md))。
- 対数レンダリングへ切り替えられます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。

## 手順

### 1. 球を 2 つ置く

1. 新しい Scene を作ります。
2. 3D Object の Sphere を 2 つ作ります。それぞれに、`Omni/Logical Transform` を付けます。
3. 1 つ目(名前 `Tiny`)を、次の値にします。Scale の `2.98023223876953125e-8` は 2⁻²⁵ m(約 30 nm)です。

   | 項目 | Tiny | Big |
   | --- | --- | --- |
   | Position | (0, 2.9640569e-8, 4.2331123e-8) | (0, -1.9788384, 2.8260744) |
   | Scale | (2.98023223876953125e-8, 2.98023223876953125e-8, 2.98023223876953125e-8) | (1, 1, 1) |

4. 2 つの Sphere に、色の違う URP の Lit の Material を付けます。

Logical Transform の欄には、科学表記の数(`2.98e-8`)が入れられます。式は入れられません。

### 2. カメラを置く

1. Camera を作り、`Omni/Logical Transform` を付けます。位置を (0, 0, 0)、向きを回転なし、Field of View を 120 にします。
2. Camera の Near を 0.3 のままにします。
3. 対数レンダリングへ切り替えます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。Camera に `RadialCamera` が付きます。
4. `RadialCamera` の Near Clip を `1e-9`(1 nm)に、Far Clip を `50` にします。

コードで設定するときは、View Scale を直接決めることもできます。

```csharp
using Omni;
using UnityEngine;

Camera camera = Camera.main;
RadialCamera radial = RadialCamera.GetOrAdd(camera);
radial.nearClip = Omni.Logical.ScalarField.FromString("1e-9");
radial.farClip = Omni.Logical.ScalarField.FromString("50");
float log2M = radial.EffectiveLog2ViewScale; // log2(0.3 ÷ 1e-9) ≈ 28.2
```

### 3. 見る

1. Scene View と Game View を見ます。
2. 上に `Tiny`、下に `Big` が見えます。

もっと身近な大きさの組(約 1 mm と 1 m)で試すときは、検証用の Scene `Scale_MillimetresAndMetres` の値を使います。小さい球の直径は 2⁻¹⁰ m(約 0.98 mm)、中心までの距離は約 1.7 mm で、論理 Near は 0.1 mm(`1e-4`)、論理 Far は 12 m です。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 論理 Near | 1 nm(`1e-9`) | 論理 Near は、Camera の Near の面が、論理空間で何 m を表すかを決める。見たい物のいちばん近い距離(約 52 nm)より、小さくする |
| View Scale M | Camera の Near ÷ 論理 Near(0.3 ÷ 10⁻⁹ = 3×10⁸) | M を上げると、対数の曲がりが始まる距離が、論理で約 1/M(約 3.3 nm)まで近づく |
| 論理 Far | 50 m | 1 m の物体の向こうまで描く。Far より遠い物は描かれない |
| Field of View | 120 度 | 上と下に離れた 2 つの物が、同じ画面に入る |
| Camera の Near | 0.3 | 既定のまま。M は、この Near と論理 Near の比で決まる |

### 写像の式で確かめる

距離 $d$(論理、m)の物は、描画空間の距離 $F(d) = \log_2(1 + d\,M)$ で描かれます([写像の定義](../05_TechnicalReference/radial-mapping.md))。$M = 3 \times 10^8$ のとき、2 つの球の中心は、次のところへ写ります。

| 物 | 論理の距離 $d$ | $d\,M$ | 描画の距離 $F(d)$ |
| --- | ---: | ---: | ---: |
| Tiny | 約 5.2×10⁻⁸ m | 約 15.5 | 約 4.0 |
| Big | 約 3.45 m | 約 1.03×10⁹ | 約 29.9 |

論理の距離は約 6,700 万倍も違いますが、描画の距離は約 7 倍の差におさまります。2 つの物体が、1 台のカメラの描画の範囲に入るのは、このためです。

M が小さいままだと、曲がり始めの距離 $1/M$ が、Tiny の距離(約 5×10⁻⁸ m)より大きくなり、Tiny は近くの一様な拡大の範囲に入ります。論理 Near より近い物は、Near の面で切られます。

## 結果

- 2 つの球が、同じ画面に見えます。検証用の Scene の説明も、上段と下段の両方が見えることを示しています。

## 注意

- 巨大な物と微小な物を共存させるには、Logical Transform で、位置と Scale を Logical 座標で持たせます。Unity の Transform に入れた値は、float なので、30 nm の大きさは表せません。
- 標準の Transform の子にした物は、ここで言う精度を持ちません。階層の組み方は[大規模なワールドを作る](large-world.md)を見ます。
- 論理 Near を小さくすると、近くの物の描画の範囲が変わります。論理 Near より近い物が、画面の中央付近で、Near の面より手前まで残ることがあります(中心の under-clip)。変換した URP の Lit などは、画素ごとに論理 Near で切るので、残りません。詳しくは[View Scale と Near・Far](../05_TechnicalReference/view-scale-and-clipping.md)にあります。
- 影、反射、Light Probe などの照明は、Scene によって対応が違います。[ライティング](../02_UserGuide/lighting.md)を見ます。
- 値は、検証用の Scene から取った例です。実測した性能や、描画の画質の数値は載せていません。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [恒星の大きさを比べる](star-size-comparison.md)
- [大規模なワールドを作る](large-world.md)
- [Radial の写像と View Scale](../05_TechnicalReference/radial-mapping.md)
- [カメラ](../02_UserGuide/camera.md)
- [巨大な空間と微小な空間の共存(製品紹介)](../00_Overview/scale-coexistence.md)
