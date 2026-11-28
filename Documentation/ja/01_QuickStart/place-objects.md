---
id: quickstart.place-objects
status: draft
description: "球に Logical Transform を付け、1 光年先へ置く。位置を入力できる書き方と、式や単位を使える場所を示す。"
---
# 物体を置く

自分で球を作り、`Logical Transform` を付けて、1 光年先へ置きます。位置と大きさは、Inspector の `Logical Transform` に数値で入力します。

## 前提

- [対数レンダリングへ切り替える](switch-to-radial.md)を適用してあります。
- `QuickStart.unity` が開いていて、`Main Camera` の `RadialCamera` が有効です。

## Logical Transform とは

Omni は、位置と大きさを、`Logical Transform` が持つ固定小数点の値で正確に保ちます。これが正本です。Unity の Transform は、表示用の有限な写し(Proxy)で、正本ではありません。1 光年先のような巨大な距離は、位置を Unity の Transform に入れても正確に持てないので、`Logical Transform` に入力します。

## 手順

### 1. 球を作る

1. Hierarchy の何もない所を右クリックします。
2. `3D Object > Sphere` を選びます。
3. 名前を `My Star` にします。

`Bodies` の子にはしません。ルートに作ります。

![Hierarchy。QuickStart の下に Directional Light、Main Camera、Bodies(4 つの球)があり、ルートに新しく作った My Star が選ばれている。](../../Shared/Images/place-hierarchy-my-star.png)

### 2. Logical Transform を付ける

1. `My Star` を選びます。
2. Inspector の `Add Component` を押します。
3. `Logical Transform` を検索し、`Omni/Logical Transform` を選びます。

ルートの物体なので、確認の画面は出ません。

![Logical Transform を付けた直後の Inspector。上の Transform は読み取り専用で「この Transform は LogicalTransform によって管理されています」と出る。下の Logical Transform に、位置、Rotation、Scale の欄がある。](../../Shared/Images/place-inspector-added.png)

### 3. 位置を入力する

Inspector の `Logical Transform` の `位置` の欄に、次を入力します。入力は、欄ごとに Enter で確定します。

| 欄 | 入力 |
| --- | --- |
| X | `0` |
| Y | `0` |
| Z | `9460730472580800` |

Z の値は、1 光年(9.4607304725808 × 10^15 m)です。次の書き方でも同じです。

- `9.4607304725808e15`(科学表記)

### 4. 大きさを入力する

`Scale` の X、Y、Z のそれぞれに、`1892146094516160` を入力します。距離の 5 分の 1 の直径で、Quick Start の `Star-sized 1 light year` と同じ大きさです。

`Scale` の左の鍵のボタンを入れると、1 つの軸を変えたときに、ほかの軸にも同じ倍率が掛かります。

![位置の Z に 1 光年、Scale に 1892146094516160 を入れた後の Inspector。Logical Transform の欄に値が入り、安全域の外なので精度を落とした値が Transform に入っている旨の表示が出る。](../../Shared/Images/logical-transform-inspector.png)

### 5. Material を付ける

新しい球の Material は、標準の URP の Lit です。標準の Material のままだと、`RadialCamera` が有効な間、`Logical Transform` の下の物体は安全のために表示されません。対数版の Material を付けます。

1. Project ウィンドウで、`Assets/Samples/Omni Samples/<version>/Quick Start/Materials` を開きます。
2. `Star_sized_1_light_year` を、Hierarchy の `My Star` へドラッグします。

標準の Material のまま使うときは、[対数レンダリングへ切り替える](switch-to-radial.md)をもう一度適用します。新しい Material が、対数版へ切り替わります。

## 入力の書き方

数値を入力する欄によって、使える書き方が違います。

| 場所 | 数値 | 式 | 単位 |
| --- | --- | --- | --- |
| `Logical Transform` の `位置`、`Scale` | 使える(10 進、`e` を使う科学表記) | 使えない | 使えない。m で入れる |
| `RadialCamera` の `Near`、`Far` | 使える | 使える(`+ - * / ^`、`pi`、`sqrt`、`min`、`max` など) | 使えない。m で入れる |
| Scene View の Omni の Overlay の座標欄(Scene View の目の位置) | 使える | 使えない | 使える(`nm`、`μm`、`mm`、`cm`、`m`、`km`、`au`、`ly`、`pc`、SI 接頭辞) |

- `Logical Transform` の欄に、解析できない文字列を入れると、何も表示されずに無視されます。元の値が残ります。
- `Rotation` は、Unity 標準の `float` の欄です。
- Scene View の座標欄では、`1 m`(空白あり)は 1 メートルで、`1m`(空白なし)は 1 ミリメートルです。注意してください。

## 結果

- `My Star` の `Logical Transform` の `位置` の Z が、`9460730472580800` です。
- Camera の正面の 1 光年先に、`Star-sized 1 light year` と同じ大きさの球が置かれています。画面での見え方は、次の [結果を確かめる](check-result.md)で確かめます。

Unity の Transform は、表示用の写し(Proxy)です。位置、回転、大きさは、`Logical Transform` で編集します。

## うまくいかないとき

- 球が映らないときは、`My Star` の Material が対数版か、`マテリアル` のタブで確かめます([対応シェーダーを確かめる](supported-shaders.md))。
- `Bodies` など、`Logical Transform` を持たない親の下の物体に、`Logical Transform` を付けると、「親オブジェクトにLogicalTransformがありません。ルートまでLogicalTransformをアタッチしますか？」の確認が出ます。`OK(追加する)` を押すと、親にも付きます。`キャンセル` を押すと、付けたコンポーネントは取り消されます。
- コードから足すときは、`AddComponent` を直接呼ばず、`Omni.Logical.Transform.AddTo` を使います。親に付いていなければ、ルートから順に付けます。確認の画面は出ません。

```csharp
using UnityEngine;

public static class AddLogicalTransformExample
{
    public static void Run(GameObject target)
    {
        Omni.Logical.Transform.AddTo(target);
    }
}
```

## 関連

- [結果を確かめる](check-result.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [論理数値の表現と精度](../05_TechnicalReference/logical-numbers.md)
- [Logical Transform(API)](../APIReference/CSharp/Runtime/components/logical-transform.md)
