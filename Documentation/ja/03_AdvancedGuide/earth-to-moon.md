---
id: advanced.earth-to-moon
status: draft
description: "EarthToMoon デモを教材に、地球から月までの約 38 万 km を 1 つの Scene でつなぐ構成(Logical Transform の階層、カメラの Near と Far、速さの決め方、Timeline)を、本体だけで小さく作りながら説明する。"
---
# 地球から月まで移動する

実現できる範囲: **デモを教材にする(demo)**。このページは、EarthToMoon デモの作りを説明し、その考え方を Omni 本体だけで小さく作ります。デモの部品(`EarthToMoon` の名前を持つ型、大気や雲、島の地形など)はデモ専用で、公開 API ではありません。「デモではこうしている」と読んでください。

デモは、地球と月の地面の表示に、[実験的機能](../02_UserGuide/experimental-features.md)の VirtualGeometry と Streaming を使っています。実験的機能は正式にはサポートしません。このページの手順は、地面を描かない球だけで組むので、本体だけで試せます。地面まで描く方法は[軌道から地表まで連続して降りる](orbit-to-surface.md)に書きました。

## 完成イメージ

地球の表面から飛び立ち、高さを増しながら地球が小さくなり、月へ近づいて、月が空いっぱいに広がります。距離は約 3.8 億 m(38 万 km)で、1 つの Scene、1 台のカメラで途切れません。

地球から月へ進むデモの撮影です。手前の施設の壁と、既に小さく見える地球を同じ画面で確認できます。次の手順で再現するのは、この移動を球とカメラだけに絞った例です。

![軌道へ上る途中の地球](../../Shared/Images/demo-earth-to-moon.png)

## デモは何をしているか

デモの Scene(`Assets/Samples/Omni/<version>/Demos/EarthToMoon/EarthToMoon.unity`)は、次の組み方です。

| 部分 | デモの組み方 |
| --- | --- |
| 世界の根 | `LogicalWorld` という GameObject に Logical Transform を付け、天体や乗り物をすべてその子にする |
| 天体 | `EarthRoot`、`MoonRoot` などを Logical Transform の子にし、位置を Logical 座標で置く。月は地球の中心から軌道の半長軸(約 3.8 億 m)の位置にある |
| カメラ | `Main Camera` も Logical Transform の子。`RadialCamera` の論理 Near は 0.03 m、論理 Far は 10 億 m。Unity の Camera の Near は 0.3 なので、View Scale は 10 |
| 速さ | 上昇の区間は、高さの対数(log(高さ + 10))の上を滑らかに進む。高さが 1 桁増えるのにかける時間を、ほぼそろえるためです |
| 台本 | Timeline で再生する。カメラの姿勢は 120 Hz で焼き込んだデータ(PoseBake)を読む |
| 太陽 | 島では朝の高度 35 度、月面では高度 12 度。天文暦ではなく、見せたい絵のための向き |

本編は 360 秒で、11 章に分かれています。

## 前提

- Omni 本体が入っています([インストール](../01_QuickStart/install.md))。
- 描画方式を対数レンダリングへ切り替えられます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。
- 既存のプロジェクトには [大型デモの導入手順](../01_QuickStart/install.md)に従って `Omni-Demos-<version>.unitypackage` を取り込みます。プロジェクト一式を開く場合は `Omni.Demo-<version>.zip` を使えます。Scene を開き、[対数レンダリングへ切り替えます](../01_QuickStart/switch-to-radial.md)。

## 手順

ここから先は、デモと同じ考え方を、球 2 つで作ります。数値は例です。

### 1. Scene と天体を作る

1. 新しい Scene を作り、URP を使うようにします。
2. 空の GameObject を作り、名前を `LogicalWorld` にします。Add Component で `Omni/Logical Transform` を付けます。
3. `LogicalWorld` の子に、3D Object の Sphere を 2 つ作ります。名前を `Earth` と `Moon` にします。Sphere にも Logical Transform を付けます。付け方は[Logical Transform](../02_UserGuide/logical-transform.md)を見ます。
4. `Earth` の Logical Transform を、次の値にします。Unity の Sphere は直径 1 なので、Scale にそのまま直径(m)を入れます。

   | 項目 | Earth | Moon |
   | --- | --- | --- |
   | Position | (0, 0, 0) | (0, 0, 384400000) |
   | Scale | (12742000, 12742000, 12742000) | (3474800, 3474800, 3474800) |

5. 2 つの Sphere に、色の違う URP の Lit の Material を付けます。

### 2. カメラを置く

1. 空の GameObject を `LogicalWorld` の子に作り、名前を `Flight Camera` にします。Camera と `Omni/Logical Transform` を付け、Tag を `MainCamera` にします。
2. 位置を (0, 0, 6371100) にします。地球の表面から 100 m 上です。
3. Camera の Near を 0.3 にします。
4. `RadialCamera` を付け(Omni Manager が付けます)、Near Clip を 0.03、Far Clip を 1e9 にします。Inspector の欄は式を受け付けます。
5. Omni Manager で対数レンダリングへ切り替えます。

### 3. 高さに比例した速さで飛ばす

`Flight Camera` に、次のスクリプトを付けます。1 秒ごとに高さを 30% ずつ増やすので、高さが 100 m から約 3.8 億 m になるまで、約 50 秒です。

```csharp
using Omni.Logical;
using UnityEngine;

public sealed class MoonFlight : MonoBehaviour
{
    const double EarthRadius = 6371000.0;    // 地球の半径(m、例)
    const double MoonCenterZ = 384400000.0;  // 月の中心の位置(m、およその値)
    const double MoonRadius = 1737400.0;     // 月の半径(m)

    [SerializeField] double riseRate = 0.3;  // 1 秒あたりの、高さの増え方(割合)

    Omni.Logical.Transform pose;
    double altitude = 100.0;                 // 地表からの高さ(m)

    void Start()
    {
        pose = Omni.Logical.Transform.AddTo(gameObject);
    }

    void Update()
    {
        // 月の面の 1 km 手前で止める。
        double limit = MoonCenterZ - MoonRadius - EarthRadius - 1000.0;
        altitude = System.Math.Min(limit, altitude * (1.0 + riseRate * Time.deltaTime));

        if (!Scalar.TryFromDouble(EarthRadius + altitude, out Scalar z)) return;
        pose.LocalPosition = new Omni.Logical.Vector3(Scalar.Zero, Scalar.Zero, z);
        pose.SyncUnityTransform();
    }
}
```

カメラは +Z の向き(月の方)を見て進みます。後ろの地球を見るには、`Flight Camera` の Rotation の Y を 180 にします。

### 4. 台本にしたいとき

デモは、動きをスクリプトではなく Timeline で再生しています。カメラの姿勢を焼き込んで Timeline のトラックで読むと、再生位置を動かしても、同じ時刻で同じ姿勢になります。作り方は[シーケンサー](../02_UserGuide/sequencer.md)と[Sequencer をコードから使う](../04_DeveloperGuide/sequencer-api.md)を見ます。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| すべての天体と乗り物を Logical Transform の子にする | `LogicalWorld` の下 | 位置の正本が Logical 座標なので、3.8 億 m でも float の刻みに丸められない。Unity の Transform の値は、表示用の写し(Proxy)にすぎない |
| 親子は、Logical Transform どうしを直接つなぐ | 間に普通の Transform を挟まない | 挟むと、その Transform の位置が論理の合成から抜け、描画の位置とずれる([大規模なワールドを作る](large-world.md)) |
| 論理 Near | 0.03 m(デモ) | Camera の Near ÷ 論理 Near が View Scale。0.03 m より近い物は、ほぼ一様な拡大で描かれ、遠くは対数で縮む([写像の定義](../05_TechnicalReference/radial-mapping.md)) |
| 論理 Far | 10 億 m(デモ) | 月までの距離(約 3.8 億 m)より遠くまで描く。Far より遠い物は描かれない |
| 高さに比例する速さ | 1 秒に 30% | 高さの対数で進むと、地球が小さくなる速さが一定に見える。一定の速さ(m/秒)では、地上付近が一瞬で、月の近くが退屈になる |
| カメラの位置の書き込み | `LocalPosition` を書いてから `SyncUnityTransform` を呼ぶ | デモも同じ順で書く。Proxy を更新して描画へ反映するため |

## 結果

- 飛び立つとき、地球の Sphere が画面の下を埋めます(Rotation の Y を 180 にしたときの見え方です。月の向きのままでは、地球は背中側です)。
- 上昇するにつれ、地球の丸みが見え、やがて全体が見えます。
- 月が小さな円から、近づくにつれて画面を埋めます。途中で表示が欠けたり、揺れたりしません。

## 注意

- このページの手順は、球で作った地球と月です。デモの海・雲・大気・島・月面の地形は含みません。これらはデモ専用の部品で、地面の表示は実験的機能です。
- 値は例です。デモは、地球と月の半径・距離を天体カタログから読みます。
- 太陽の光は付けていません。球が暗いときは、Directional Light を足します。対数レンダリングでの光の扱いは[照明](../02_UserGuide/lighting.md)を見ます。
- 月へ近づいたときに、地面の細かさを足すには、[軌道から地表まで連続して降りる](orbit-to-surface.md)の方法が要ります。
- デモの Scene は、Editor で Play すると始まりの島から再生します。Editor が背面にあると、動きが止まります。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [軌道から地表まで連続して降りる](orbit-to-surface.md)
- [大規模なワールドを作る](large-world.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [カメラ](../02_UserGuide/camera.md)
- [デモの紹介](../00_Overview/demos.md)
