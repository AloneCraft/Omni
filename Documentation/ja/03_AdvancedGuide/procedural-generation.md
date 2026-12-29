---
id: advanced.procedural-generation
status: draft
description: "実験的機能の PcgWfc と VoidMegastructure デモを教材に、版と種から、何度でも同じ結果になる配置を作る流れを説明する。1 フレームの時間の予算で少しずつ進める使い方と、区画ごとに VirtualObject で見せる構成を含む。"
---
# 手続き生成と連携する

実現できる範囲: **実験的機能が要る(experimental)**。**実験的機能は正式にはサポートしません。** 型の名前、名前空間、置き場所、挙動は変わることがあります。不具合の修正や、版をまたいだ互換は約束しません。このページは、デモの中で何が起きているかを知り、自分のプロジェクトで試す手がかりです。保証する仕様ではありません。

PcgWfc は、規則から物を置く手続き生成の基盤です。今あるのは、場所を決めて物を置く仕組み(PCG)です。隣どうしの規則で升目を埋める仕組み(WFC)は、まだありません。

## 完成イメージ

虚空に、入れ子になった巨大な箱の構造物が浮かびます。遠くから見ると 10 km の大きな塊で、近づくと細かい形に分かれ、さらに近づくと 0.5 m の欠けまで見えます。同じ版と種なら、何度来ても、同じ構造物が現れます。

Void Megastructure の撮影です。遠方の薄い塊に近づくと、箱の側面と隙間を区別できます。版と種を固定して同じ場所へ戻るとき、照合するのはこの配置です。

![10 km から見た構造物のまとまり](../../Shared/Images/procedural-far.webp)

![50 m から見た構造物の側面と隙間](../../Shared/Images/procedural-near.webp)

## 前提

- Omni 本体と、実験的機能のパッケージ `com.alonecraft.omni.experimental`(表示名 Omni Experimental)が入っています。入れ方は[実験的機能](../02_UserGuide/experimental-features.md)を見ます。
- PcgWfc を使うには、Burst と Collections が要ります。
- 使う側のスクリプトの asmdef には、実験的機能のアセンブリを `Assembly Definition References` へ足します。実験的機能のアセンブリは、自動では参照されません(`autoReferenced: false`)。
- VoidMegastructure デモは、Package Manager で `Omni Experimental` を選び、`Samples` タブの `Void Megastructure and Debris` から取り込みます。取り込み先は `Assets/Samples/Omni Experimental/<版>/` です。

## PcgWfc の考え方

| 考え方 | 内容 |
| --- | --- |
| 同じ鍵なら同じ結果 | 版(version)と種(seed)が同じなら、作る順番やスレッドの数によらず、同じ結果になる |
| 少しずつ進められる | 1 フレームの時間の予算の中で進めるので、スレッドを使えない Web でも動く |
| Omni に依存しない | 基盤(`PcgWfc.Core`、`PcgWfc.Pcg`)は、Omni、Entities、描画を参照しない |
| 形を持たない | 置いた記録は、原型の番号と姿勢だけを持つ。形にするのは使う側 |

何度来ても同じ世界が現れることは、対数レンダリングで、果てしない世界を見せるときの土台です。

## 手順

### 1. 規則を作って試す

最も短い使い方です。点をまき、大きさと向きを揺らし、置く物を選びます。

```csharp
using PcgWfc.Pcg;
using Unity.Mathematics;
using UnityEngine;

public sealed class PcgTry : MonoBehaviour
{
    void Start()
    {
        var graph = new PcgGraph(
            new ScatterNode(id: 1, spacing: 2, minDistance: 3),
            new RandomizeNode(id: 2, minScale: 0.8f, maxScale: 1.2f),
            new SpawnNode(id: 3, prototypes: new[] { 0, 1 }));

        PcgInstance[] items = PcgSimple.Generate(graph, new double3(0, 0, 0), new double3(100, 0, 100), seed: 1234);
        Debug.Log("置いた数: " + items.Length);
        if (items.Length > 0)
        {
            Debug.Log("最初の 1 つ: 原型 " + items[0].Prototype + "、ID " + items[0].StableId);
        }
    }
}
```

- 部品の番号(`id`)は、結果の鍵になります。変えません。
- 同じ版と種で、もう一度実行すると、同じ数、同じ ID になります。種を変えると、変わります。

### 2. 少しずつ進める

1 フレームの時間の予算の中で進めるときは、`PcgGenerator` を使います。

```csharp
using PcgWfc;
using PcgWfc.Pcg;
using Unity.Mathematics;
using UnityEngine;

public sealed class PcgBudgeted : MonoBehaviour
{
    PcgGenerator generator;

    void Start()
    {
        var graph = new PcgGraph(
            new ScatterNode(id: 1, spacing: 2, minDistance: 3),
            new SpawnNode(id: 2, prototypes: new[] { 0 }));

        generator = new PcgGenerator(graph, PcgExecutionMode.Inline); // Worker にすると Job で進める
        var region = new RegionId(PcgSimple.SpaceId, PcgContext.AllLevels, 0, 0, 0);
        generator.Begin(new GenerationKey(version: 1, seed: 1234), region,
            new RegionBounds(new double3(0, 0, 0), new double3(100, 0, 100)));
    }

    void Update()
    {
        if (generator == null) return;

        // 1 フレームに 2 ミリ秒まで。
        PcgStatus status = generator.Step(budgetMilliseconds: 2);
        if (status == PcgStatus.Ready)
        {
            Debug.Log("できた: " + generator.Instances.Length);
            generator.Dispose();
            generator = null;
        }
        else if (status == PcgStatus.Failed)
        {
            Debug.LogError("失敗: " + generator.FailureReason);
            generator.Dispose();
            generator = null;
        }
    }
}
```

### 3. 区画と点を Scene で見る

空の GameObject に、`PcgWfc Preview`(`PcgWfcPreview`)を付けます。区画、置いた点、置かない範囲が、Scene に描かれます。値(版、種、区画の辺、間隔、最小の距離など)を変えると、作り直されます。区画ごとに別々に作るので、境目で点が重ならず、抜けないことを目で確かめられます。

### 4. 入れ子の巨大構造物を見る(VoidMegastructure デモ)

1. 取り込んだデモの `VoidMegastructure.unity` を開きます(置き場所は `Assets/Samples/Omni Experimental/<版>/Void Megastructure and Debris/VoidMegastructure/`)。
2. Play します。原点のまわりの区画のうち、箱がある所にだけ、構造物が作られます。
3. 近づくと、近い所だけが細かくなり、次の層の小さな区画に分かれます。

デモの作りは、次のとおりです。

| 部分 | デモの組み方 |
| --- | --- |
| 形 | 一辺 4,096 m の箱を、規則(`SubdivideNode` と `SubdivisionRules`)で入れ子に、最大 13 回割る |
| 区画 | 区画ごとに、VirtualObject(VO)を 1 つ使う。画面の上の大きさ(画素)で、細かさを切り替える |
| 区画の層 | `tiers` で、層ごとの区画の大きさ、細かさ、段を上げる画素の大きさを決める(既定は 2 層) |
| 進め方 | 区画の生成を `PcgGenerator` で少しずつ進める |
| 上限 | 1 区画の箱は 15 万個、三角形は 150 万個まで。超える区画は、理由を警告に出して作らず、ひとつ粗い段のまま表示する。途中で切った形にはしない |
| 影 | 原点の近くの 10 km に収まるので、構造物そのものは Radial の写像を使わない。影は、仮想シャドウマップを使う |

デモの主な設定(`VoidMegastructure`)は、`version`(既定 1)、`seed`(既定 20261122)、`cellSize`(既定 4096)、`maxDivision`(既定 13)、`viewExtent`(既定 4096)、`material`(必須)です。`material` が無いと、作れません。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 鍵を `version` と `seed` にする | 例 1 と 1234 | 同じ鍵なら、順番やスレッドの数によらず同じ結果になるため。作り直しても、世界が変わらない |
| 判断を整数で行う | 場の値を整数に丸めてから比べる | 浮動小数点の誤差で、結果が環境ごとに変わるのを避けるため。場が有限でない値を返したら、`PcgStatus.Failed` になる |
| 時間の予算で進める | `Step(budgetMilliseconds)` | 1 フレームを止めない。スレッドを使えない Web でも動く |
| 部品の番号を固定する | `id` | 部品の番号は、乱数の鍵になる。変えると、他の結果も変わる |
| 区画ごとに VO を 1 つ使う | VoidMegastructure | 区画の画面上の大きさで細かさを切り替えるため。距離ではなく画素で決めるので、見た目の大きさが変わっても同じ段の並びで使える |

## 結果

- 同じ版と種で、同じ数、同じ ID の点が得られます。
- デモで、遠景の塊から、近くの細かい形まで、継ぎ目なく見えます。

## 注意

- **規則を変えて、結果が変わるときは、使う側が版(`version`)を上げます。** 上げないと、同じ鍵で別の結果になります。
- 型引数で場を受け取る部品を Burst で動かすには、`[assembly: RegisterGenericJobType(typeof(FieldFilterNode<自分の場>.FilterJob))]` が要ります。
- WFC(隣どうしの規則で升目を埋める仕組み)は、まだありません。
- VoidDebris デモ(巨大構造物の一部を切り出し、数万個のブロックを飛ばす)は、Entities、Unity Physics、Entities Graphics が要ります。入っていないプロジェクトでは、この部分はコンパイルされません(エラーは出ず、動かないだけです)。
- 手続き生成の物を、対数レンダリングの Scene に置くときは、Logical Transform の下に置きます。大きな座標へ置く場合は、[大規模なワールドを作る](large-world.md)を見ます。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [LOD と連携する](lod.md)
- [実験的機能](../02_UserGuide/experimental-features.md)
- [手続きの地形生成とつなぐ](../04_DeveloperGuide/procedural-terrain.md)
- [惑星規模の地形を作る](planet-scale-terrain.md)
