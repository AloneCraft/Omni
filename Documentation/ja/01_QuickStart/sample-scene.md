---
id: quickstart.sample-scene
status: draft
description: "Quick Start のサンプルを開き、標準の描画の状態で、Scene に何が入っているかを確かめる。"
---
# サンプルの Scene を開く

取り込んだ Quick Start の `QuickStart.unity` を開きます。この Scene は、標準の描画の状態で保存されています。次のページで対数レンダリングへ切り替えるので、先に、切り替える前の画面を見ておきます。

## Hierarchy で探す QuickStart と Bodies

Hierarchy で `Bodies` の左の三角を押すと、サンプルにある4つの球が表示されます。

![開いた直後の QuickStart の Hierarchy。Bodies の下にサンプルの4つの球が並ぶ。](../../Shared/Images/quickstart-hierarchy.png)

## 前提

- [インストール](install.md)で、`Omni` を入れ、`Quick Start` を取り込んでいます。
- プロジェクトは URP を使っています。

## 手順

1. Project ウィンドウで、`Assets/Samples/Omni/<version>/Quick Start` を開きます。
2. `QuickStart.unity` をダブルクリックして開きます。
3. Hierarchy に、`Main Camera`、`Directional Light`、`Bodies` があることを確かめます。
4. `Bodies` を展開し、4 つの球が入っていることを確かめます。
5. Scene View の左下に、Omni の案内の枠が出ることを確かめます。枠には「Omni Overlay の場所を示す」と「閉じる」のボタンがあります。

案内の枠は、次のページの [Omni Manager を開く](omni-manager.md)で使います。

## Scene の中身

`Bodies` の下の球は、すべて同じ向き(Camera の正面、+Z の方向)に並んでいます。Camera は原点にあります。

| オブジェクト | 距離 | 球の直径 |
| --- | ---: | ---: |
| `Sphere 10 m` | 10 m | 2 m |
| `Hill 10 km` | 10 km | 2 km |
| `Moon-sized 1 million km` | 100 万 km | 20 万 km |
| `Star-sized 1 light year` | 1 光年(約 9.46 × 10^15 m) | 約 1.89 × 10^15 m |

4 つの球は、どれも直径が距離の 0.2 倍です。そのため、Camera からは同じ大きさに見えます。名前の「Moon-sized」「Star-sized」は、実際の月や恒星の大きさではありません(月の直径は約 3,474 km)。

- 球の Material は、Quick Start の `Materials` フォルダにあります。
- 球には `Omni/Logical Transform` が付いています。位置と大きさは、固定小数点の値で正確に持っています。Unity の Transform は、表示用の有限な写し(Proxy)です。
- `Main Camera` には `RadialCamera` が付いています。保存された状態では、無効です。

## 標準の描画で見える画面

標準の描画の状態では、遠くの天体は正しく描かれません。位置が、単精度で描く Renderer の持てる範囲を、大きく超えているためです。

この画面が、次のページの切り替えの「前」です。切り替えの後と見比べると、Omni が何をするかが分かります。

## うまくいかないとき

- 案内の枠が出ないときは、`QuickStart.unity` を、取り込んだフォルダから開いているかを確かめます。コピーした Scene では、案内は出ません。
- 何も映らないときは、[トラブルシューティング](../Support/Troubleshooting/index.md)を見ます。デモや Quick Start は標準の描画の状態で配られていて、対数レンダリングへの切り替えが要ることがあります。

## 関連

- [Omni Manager を開く](omni-manager.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Unity 標準の描画との違い](../00_Overview/standard-vs-omni.md)
