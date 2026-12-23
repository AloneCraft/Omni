---
id: advanced.large-world
status: draft
description: "原点から遠い場所でも、物の形と位置の精度が落ちない大規模なワールドを組む方法。Logical Transform の階層の組み方、位置の書き方、ベイクの場所、避ける組み方を、検証用の Scene の値を使って説明する。"
---
# 大規模なワールドを作る

実現できる範囲: **本体だけでできる(core)**。Omni 本体の機能だけで、このページの手順を試せます。

Unity の標準の Transform は、位置を float で持つので、原点から遠くなるほど、位置の刻みが粗くなります。Omni は、位置の正本を Logical 座標(192 bit の固定小数点)で持ち、Unity の Transform の値は、表示のための写し(Proxy)にします。このページは、原点から遠い場所に、精度を保ったまま、ワールドを組む方法を説明します。

## 完成イメージ

原点から 1,000 万 m(1 万 km)離れた場所に、机、コップ、本のある部屋があります。コップや本の輪郭が、原点の近くに置いたときと同じ形で見えます。

物体の大きさを固定して配置だけを遠くします。標準側で輪郭が崩れ始めたら、座標を単精度に丸めた間隔と物体の幅を比べてください。

<iframe class="omni-interactive" src="../../Shared/Interactive/far-small-object/index.html" title="大きさを保ったまま原点から遠ざける" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/far-small-object/index.html)

この例は、Omni の検証用の Scene `Precision_FarFromOrigin`(開発プロジェクトの `Assets/Developer/Verification/Core/Examples`)と同じ構成です。標準の Unity では、原点から 1,000 万 m の位置は、float の刻みが約 1 m なので、机・コップ・本の頂点が 1 m 刻みに丸まります。Omni は、同じ部屋を、Logical の位置で描きます。

### 原点からの距離とカメラからの距離

原点から 1 万 km 離れた部屋でも、机を 1 m 先から見ると、机までの奥行きは約 1 m です。原点からの距離は Unity の座標をどれだけ細かく表せるかに影響します。カメラからの奥行きは、深度バッファで重なった面を見分けられるかに影響します。

輪郭は保たれているのに重なる面がちらつくときは、[二枚板の誤表示率を試す](../../Shared/Interactive/largeworld-plate-gap/index.html)で、手前の面までの距離と面のすき間を入力し、H2 D16・D24・D32 を比べてください。実測グラフの下で Renderer または BRG の左右のボタンを押すと、両描画順の平均誤表示率が 25% を超えた点と 25% 以下になった点を確認できます。この 2 点の間が E25 の探索区間です。実際のシーンでも、カメラを動かしながら両方の順で確かめてください。[深度バッファと深度の精度](../05_TechnicalReference/depth.md)で、固定位置と 128 地点の平均の違いを説明しています。

## 前提

- Omni 本体が入っています([インストール](../01_QuickStart/install.md))。
- 対数レンダリングへ切り替えられます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。
- URP の Rendering Path は、Forward+ にします(下の「注意」)。

## 手順

### 1. 世界の根を作る

1. 空の GameObject を作り、名前を `LogicalWorld` にします。`Omni/Logical Transform` を付けます。
2. 世界のすべての物を、この GameObject の子(または子孫)にします。

### 2. 遠い場所の枠を作る

1. `LogicalWorld` の子に、空の GameObject `Room Frame` を作ります。`Omni/Logical Transform` を付けます。
2. Position を (10000000, 0, 0) にします(原点から 1,000 万 m)。
3. 部屋の物は、この枠の子にして、枠からの近い距離で置きます。机、コップ、本の位置は、数 m の値です。

遠い位置は、枠 1 か所にだけ書きます。中の物の位置は、枠からの差なので、小さい値です。

### 3. 物を置く

1. 枠の下に、床、机、コップなどを、Logical Transform を付けて置きます。
2. 各物の Position と Scale は、Inspector で、10 進の数か、科学表記で入れます。検証用の Scene では、コップは枠から (-0.3, 0.83, 1.9)、本は (0.25, 0.79, 2.05) の位置です。このように、小さい値のままで構いません。
3. カメラを、枠の下に置くか、同じ世界の中に置きます。カメラにも Logical Transform を付けます。

カメラの Near と Far は、部屋の大きさに合わせます。検証用の Scene は、論理 Near が 0.03 m、論理 Far が 1,000 m です。

### 4. 階層の規則を確かめる

Logical Transform の階層には、1 つ規則があります。**Logical Transform の祖先に Logical Transform があるなら、それは直接の親でなければなりません。**

```
Logical Transform                                      ○
Logical Transform → Transform                          ○
Logical Transform → Transform → Transform              ○
Logical Transform → Logical Transform                  ○(直接の親子)
Logical Transform → Transform → Logical Transform      ×(間に普通の Transform)
```

間に普通の Transform が挟まると、その Transform の位置が、論理の合成から抜け落ちます。Unity の階層は、その位置を実際に適用するので、論理の値と描画の位置がずれます。

階層が規則を満たすかは、コードで確かめられます。

```csharp
using Omni.Logical;
using UnityEngine;

public static class HierarchyCheck
{
    public static void Run()
    {
        foreach (var logical in Object.FindObjectsByType<Omni.Logical.Transform>(FindObjectsSortMode.None))
        {
            if (!TransformHierarchy.IsValid(logical, out Omni.Logical.Transform offending))
            {
                Debug.LogWarning(TransformHierarchy.DescribeViolation(logical, offending), logical);
            }
        }
    }
}
```

### 5. 光を焼くとき(ベイク)

1. Lightmap、Light Probe、Reflection Probe は、原点の近く(安全域の内側。既定は 1 万 m)に置いた配置で焼きます。
2. 焼いた後で、遠い場所へ動かします。表示用の Root で動かすのは問題ありません。

Unity のベイクは、Unity の Transform(float)の位置で計算するので、原点から遠い場所で焼くと、位置が丸まって、光の位置や影がずれます。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 位置の正本 | Logical 座標(Q95.96) | float は、原点から 1,000 万 m で約 1 m の刻み(1 万 m で約 1 mm)。Logical 座標は、約 1.26×10⁻²⁹ m の分解能で、±3.96×10²⁸ m まで持てる |
| 遠い位置を、枠 1 か所に書く | `Room Frame` | 中の物の位置が、小さい値で済む |
| 親子を Logical Transform どうしで直接つなぐ | 間に普通の Transform を挟まない | 論理の合成から位置が抜け落ちるのを防ぐため |
| 実行中の物体を動かす | Logical Transform に書く | Unity の Transform は表示用の写し。安全域の外でも float で表せる値は精度を落として保持する。Play Mode での直接編集は論理座標へ自動で取り込まれない |
| 値をコードから書く | `LocalPosition` を書き、`SyncUnityTransform` を呼ぶ | Logical の値を書き換え、Proxy を更新する。`Scalar` のまま計算する |

## 結果

- 原点から 1,000 万 m の部屋でも、机、コップ、本の輪郭が、原点の近くに置いたときと同じ形で見えます。
- 部屋の中でカメラを動かしても、物が 1 m 刻みに揺れません。

## 注意

- Unity の物理(Rigidbody、Collider)は、float で動きます。原点から遠い場所で物理を使うときは、[物理演算と連携する](../04_DeveloperGuide/physics.md)を見ます。
- **Scene BRG(一括描画)は、Forward+ で使います。** Forward の Renderer のカメラがあるあいだは、Scene BRG を止めて、通常の Renderer で描きます。点光源・スポットライトとその影が、Scene BRG の物体に当たらないためです。詳しくは[Scene BRG](../02_UserGuide/scene-brg.md)にあります。
- Light Probe を使う物体は、Scene BRG で描きます。表示用の Root を動かす Scene では、Player Build の前に、Root と焼成した空間の対応が検査され、合わなければ止まります。
- **とても大きな 1 枚の面は、細かく分割します。** 三角形 1 つが、写像が大きく曲がる範囲(論理の距離で約 1/M より先)にまたがると、被覆と深度が崩れます。ある Scene の床で、200×200 に分けると、標準と同じ絵になりました。
- **とても長い物にも限界があります。** 小さな Mesh を、Logical の倍率で伸ばした柱は、長さ 10²¹ m まで正しく描けます。長さ 10²⁴ m 以上の柱は崩れます。
- **遠い位置を Mesh の頂点へ焼き込みません。** 頂点を Mesh の原点から 10⁸ m 以上ずらした Mesh は、float の刻みで太さが潰れます。遠い位置は、Logical の位置で置きます。
- 長さ 10⁹ m 以上の柱を傾けたものは、近づくと被覆が壊れます。長く傾いた物は、分割します。
- Editor または `UNITY_ENABLE_CHECKS` が有効な環境では、同期時の検査で前回書き込んだローカル姿勢との不一致を検出すると、`HasDetectedConflictingWriter` が true になります。書き換えた後に元の値へ戻した場合など、検査時に差がない変更は分かりません。
- DOTS / Entities Graphics の物体は、Omni 0.1 の対数レンダリングの対象外です。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [Scene BRG(一括描画)](../02_UserGuide/scene-brg.md)
- [事前計算(ベイク)のタブ](../02_UserGuide/omni-manager-bake.md)
- [論理座標と描画座標を扱う](../04_DeveloperGuide/logical-and-render-coordinates.md)
- [数値と幾何の限界](../05_TechnicalReference/limits.md)
- [天文学的な距離を扱う](astronomical-distances.md)
