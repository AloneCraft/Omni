---
id: advanced.planet-scale-terrain
status: draft
description: "実験的機能の VirtualGeometry で、半径が数百万 m の惑星の地形を作る手順。高さを返す部品、地形の置き方、設定項目、容量の限界、描けないときの調べ方。"
---
# 惑星規模の地形を作る

実現できる範囲: **実験的機能が要る(experimental)**。**実験的機能は正式にはサポートしません。** 型の名前、名前空間、置き場所、挙動は変わることがあります。不具合の修正や、版をまたいだ互換は約束しません。このページは、自分のプロジェクトで試す手がかりです。

VirtualGeometry(VG)は、三角形の小さな塊(クラスタ)ごとに、画面に必要な細かさを GPU で選んで描く仕組みです。対数レンダリングと組み合わせると、月や惑星の大きさの地形を、宇宙から見た全体の形から足元の起伏まで、画面の誤差の範囲で描けます。座標の正本は Logical 座標なので、とても広い面でも精度が落ちません。

## 完成イメージ

半径 1,737,400 m の球が、起伏を持つ地形として表示されます。カメラが近づくと、見えている所だけが細かくなります。

Moon デモの地面の実例です。遠くの地平線と足元の凹凸は同じ細かさではありません。次の手順では、球面のどの方向の高さか、どの間隔のサンプルが必要かを分けて指定します。

![月面近くから見た地形の起伏と地平線](../../Shared/Images/moon-ground.webp)

## 前提

- Omni 本体と、実験的機能のパッケージ `com.alonecraft.omni.experimental`(表示名 Omni Experimental)が入っています。入れ方は[実験的機能](../02_UserGuide/experimental-features.md)を見ます。VG の部品は、入れた時点でコンパイルされます。
- 描画は Windows の Direct3D 12、または Web の WebGPU です。URP は Forward か Forward+ で、MSAA、XR、Camera Stack の Base 以外のカメラ、Game View と Scene View 以外のカメラは対象外です。
- 自動試験で地形の見え方を確かめるときは、Unity の起動引数から `-nographics` を外します。Windows では `-force-d3d12` を指定し、起動ログで描画に使ったデバイスを確認してください。
- VG が使う Burst、Collections、VFX Graph が入っています。
- 使う側のスクリプトの asmdef には、実験的機能のアセンブリを `Assembly Definition References` へ足します。実験的機能のアセンブリは、自動では参照されません(`autoReferenced: false`)。
- 対数レンダリングへ切り替えられます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。

## 手順

### 1. Renderer に VG を足す

1. 使っている URP の Renderer を選びます。
2. `Add Renderer Feature` から `Virtual Geometry` を足します。
3. Depth Copy の Shader に `Hidden/Universal Render Pipeline/CopyDepth` を入れます。

互換を確かめていない Renderer Feature が 1 つでもあると、VG は描きません。一緒に使えるのは、SSAO、Decal、Render Objects、Full Screen Pass、OmniMotionBlur、OmniVirtualShadows です。

### 2. 地形の Material を作る

1. 地形に使う Shader を選びます。
2. メニュー `Assets/Virtual Geometry Shaderを作成` を選びます。`.vgshader` ができます。元の Pass に、VG 用の Pass を足した Shader です。URP の Lit、Simple Lit、Complex Lit、Unlit の変換済みは同梱されています。
3. `.vgshader` から Material を作ります。

### 3. 高さを返す部品を書く

高さは `IPlanetHeightProvider` から受け取ります。返す値は、半径 R の球面からの高さ(m)です。入力は、惑星のローカル座標の単位ベクトルです。`spacingMeters` はメッシュの間隔で、この間隔では表せない短い波長を落とすための帯域制限に使えます(0 は全帯域)。

```csharp
using VirtualGeometry.World;

// 起伏を持つ惑星の高さ。同じ引数には、常に同じ値を返す。
public sealed class WavyHeights : IThreadSafePlanetHeightProvider
{
    // 高さの絶対値の上界(m)。区画の選択の範囲に入れる。
    public double MaximumAbsoluteHeightMeters => 8000.0;

    public double SampleHeightMeters(double unitX, double unitY, double unitZ, double spacingMeters)
    {
        double wave = System.Math.Sin(unitX * 40.0)
                    * System.Math.Sin(unitY * 40.0)
                    * System.Math.Sin(unitZ * 40.0);
        return wave * MaximumAbsoluteHeightMeters;
    }
}
```

- 同じ引数に常に同じ値を返します。区画を作り直しても、形が変わらないための条件です。
- 状態を変えない部品は、`IThreadSafePlanetHeightProvider` を実装すると、区画を作る処理をワーカーに回せます。実装しない部品は、main thread から呼ばれます。

### 4. 地形を置く

非アクティブの GameObject に部品を付け、設定してからアクティブにします。

```csharp
using UnityEngine;
using VirtualGeometry.World;

public sealed class PlanetBuilder : MonoBehaviour
{
    [SerializeField] Material terrainMaterial; // .vgshader から作った Material

    void Start()
    {
        var planet = new GameObject("惑星");
        planet.SetActive(false);

        // 位置の正本は Logical 座標。コードから足すときは AddTo を使う。
        global::Omni.Logical.Transform.AddTo(planet);

        var source = planet.AddComponent<PlanetHeightTerrainSource>();
        planet.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();

        // 高さを返す部品、半径(m)、割る回数の上限、許す画面の誤差(画素)。
        source.Configure(new WavyHeights(), 1737400f, 20, 4f);
        source.Material = terrainMaterial;

        planet.SetActive(true);
    }
}
```

`VirtualGeometry.Omni` という名前空間があるので、Omni の型は `global::Omni` から書きます。

### 5. カメラを合わせる

1. カメラに `RadialCamera` が付いていることを確かめます([カメラ](../02_UserGuide/camera.md))。
2. 高度に応じて論理 Near を変えます。方法は[軌道から地表まで連続して降りる](orbit-to-surface.md)にあります。

## 設定項目

球の地形(`PlanetHeightTerrainSource`)の主な項目です。

| 項目 | 既定 | 意味 |
| --- | --- | --- |
| `targetPixels` | 2 | 許す画面の誤差(画素)。大きくすると粗く、軽くなる |
| `maximumLevel` | 16 | 割る回数の上限 |
| `poolCapacity` | 1024 | 作っておける地形の区画(Cell)の数 |
| `horizonCulling` | true | 地平線の向こうを描かない |
| `radius` | 1737400 | 半径(m)。既定は月 |
| `gridQuads` | 64 | 1 Cell の格子の細かさ(8、16、64) |
| `buildMillisecondsPerFrame` | 4 | 1 フレームに頂点を作る時間の上限(ms) |

平らな広い床は、`PlanarTerrainSource`(平面)で作れます。平面は高さ 0 だけで、高さのある地形は球で作ります。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| `Omni.Logical.Transform` を付ける | `AddTo` | 位置の正本を Logical 座標にするため。`AddComponent` を直接呼ぶと、親に無いときに確認の画面が出て止まる |
| `OmniPlanetPlacement` を付ける | 必須 | 地形を Logical 座標に置き、Radial の写像で描くため。対数レンダリングでは深度が対数の写像になるので、隠れた物の除外(HZB)は使わず、視野の外だけを除く |
| 高さを `IPlanetHeightProvider` で返す | 同じ引数に同じ値 | 描く頂点と、足元の接地の問い合わせが、同じ値を使うため |
| 値を返せない区画は作らない | 親の区画を描き続ける | もっともらしい偽の高さで、地面を埋めないため |

## 結果

- 球の全体から、近づいた所の起伏まで、1 つの GameObject で描かれます。
- 見えない側や、地平線の向こうは描かれません。

## 注意

- **容量を超えると、何も言わずに穴が開きます。** 1 フレームに描ける量(既定 16 Mi index)を超えた分は捨てられ、黒い穴が開きます。地形は選ぶ量を自動で下げて防ぎます。溢れを数える診断は Editor だけで動き、Player では動きません。
- **区画が足りないと、粗いまま残ります。** `poolCapacity` が足りないと、細かい区画が作られません(`StarvedRequests` が増えます)。カメラや地表が複数あるときは、区画の数と GPU の予算を見直します。
- 描けない理由は、Console には出ません。地形は `UnsupportedReason(camera)` と `OmniPlanetPlacement.LastFailure` を読みます。
- WebGPU では、区画と描画の枠を 128 MiB に収める必要があります(区画はおよそ 900 まで)。GPU の資源の上限が足りない環境では、描かずに理由を残します。
- 実測の標高を使うときは、高さを必要な分だけ取り寄せる Streaming の部品があります。実験的機能で、使い方は[実験的機能](../02_UserGuide/experimental-features.md)の Streaming の節にあります。
- compute shader と HLSL の include は、パッケージの中の場所(`Packages/com.alonecraft.omni.experimental/VirtualGeometry/`)に決め打ちです。パッケージの中身を `Assets` などへ移しません。
- 天体の高さを重ねる部品(局所の上書き、細部の増幅など)は、VG の組の `Runtime/World` にあります。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [軌道から地表まで連続して降りる](orbit-to-surface.md)
- [実験的機能](../02_UserGuide/experimental-features.md)
- [手続きの地形生成とつなぐ](../04_DeveloperGuide/procedural-terrain.md)
- [Terrain と草木](../02_UserGuide/terrain.md)
