---
id: developer.procedural-terrain
status: draft
description: "実験的機能の VirtualGeometry へ、自分の高さの関数を渡す入口(IPlanetHeightProvider)の使い方。実験的 API で、正式にはサポートせず、変わることがある。"
---
# 手続きの地形生成とつなぐ

> **実験的な API です。正式にはサポートしません。** 型名、名前空間、置き場所、挙動は、予告なく変わることがあります。不具合の修正や、版をまたいだ互換も約束しません。このページは、実験的機能のデモで何が起きているかを理解し、自分のプロジェクトで試すための手がかりです。保証する仕様ではありません。実験的機能の位置づけは[実験的機能](../02_UserGuide/experimental-features.md)を見てください。

実験的機能の VirtualGeometry(VG)は、惑星の地表を、画面に必要な細かさだけ描きます。地表の**高さ**は、利用者が渡す関数 `IPlanetHeightProvider` が返します。自分の手続き生成(ノイズ、実測データ、規則)を、この入口で VG の地形へつなげます。

## どの地形を作り直しても高さがつながる理由

月面の地平線を横切る二つの Cell を想像してください。共有する境界で同じ座標を問い合わせたら、高さの関数は同じ値を返す必要があります。カメラが戻って片側だけを作り直す場合も同じです。

![月面近くから見た地形の起伏と地平線](../../Shared/Images/moon-ground.webp)

## 前提

- 実験的機能は、Omni 本体とは別のパッケージ `com.alonecraft.omni.experimental` で配られます。先に Omni 本体を入れ、同じ版の `Omni.Experimental-<版>.tgz` を Package Manager の「Add package from tarball」から入れます。
- 実験的機能のアセンブリは、**自動では参照されません**(`autoReferenced: false`)。自分のスクリプトから使うときは、使う側の asmdef の `Assembly Definition References` に、次のアセンブリを足します。

  ```text
  Omni.VirtualGeometry.Runtime
  ```
- URP の Renderer に、Renderer Feature の `Virtual Geometry` を足し、Depth Copy のシェーダーに `Hidden/Universal Render Pipeline/CopyDepth` を入れます。
- 地形の Material は、`.vgshader`(元のシェーダーに VG 用の Pass を足したシェーダー)から作ります。`Assets/Virtual Geometry Shaderを作成` のメニューで作れます。
- 描画は Windows(Direct3D 12)と Web(WebGPU)、URP の Forward と Forward+ が対象です。MSAA、XR、Deferred は対象外です。
- Unity を `-batchmode -nographics` で起動し、ログに `Renderer: Null Device` と出る場合、VG は GPU 用の描画パスを作りません。高さの関数を CPU 上で試すことはできます。地形の表示や深度を確認するときは `-nographics` を外してください。

## 高さを返す約束

```csharp
public interface IPlanetHeightProvider
{
    double MaximumAbsoluteHeightMeters { get; }
    double SampleHeightMeters(double unitX, double unitY, double unitZ, double spacingMeters);
}
```

| メンバー | 意味 |
| --- | --- |
| `MaximumAbsoluteHeightMeters` | 高さの絶対値の上界(m)。地形の区画(Cell)の選択の範囲に含めます |
| `SampleHeightMeters` | 半径 R の球面からの高さ(m)を返す。方向は、惑星のローカル座標の**単位ベクトル** `(unitX, unitY, unitZ)`。`spacingMeters` はメッシュの間隔で、この間隔で表せない短い波長を落とす帯域制限に使う(0 は全帯域) |

守る約束:

- **同じ引数には、常に同じ値を返す。** Cell を作り直しても形が変わらない前提です。
- 呼び出しは main thread からです。複数のスレッドから同時に呼べる(呼び出しが状態を変えない)なら、`IThreadSafePlanetHeightProvider` も実装します。VG は、その供給元の Cell をワーカースレッドで作ります。WebGL などスレッドを使えない環境では、main thread で、フレームの予算内に作ります。
- 法線に、形とは別の高さを使いたいときは、`IPlanetShadingHeightProvider` を実装します。実装しなければ、法線も形と同じ高さから求めます。
- 値を返せない Cell は作られず、親の Cell が描かれ続けます。もっともらしい偽の高さで埋めることはしません。

座標の空間: 入力の方向は惑星のローカル座標の単位ベクトル(論理空間の向きで、写像の対象ではありません)、出力は m の高さです。地形の Cell の原点は Logical 座標で正確に求められ、頂点は Cell の原点からの相対位置なので、巨大な地形でも精度が保たれます。

## 自分の高さを渡す

```csharp
using VirtualGeometry.World;

// 向きだけで決まる簡単な高さ。値は説明用です。
public sealed class MyHeights : IThreadSafePlanetHeightProvider
{
    public double MaximumAbsoluteHeightMeters => 1000.0;

    public double SampleHeightMeters(double unitX, double unitY, double unitZ, double spacingMeters)
    {
        return 1000.0 * System.Math.Sin(unitX * 40.0) * System.Math.Cos(unitY * 40.0);
    }
}
```

地形を作る GameObject に、次の 3 つを付けます。

1. Logical Transform(位置の正本は Logical です)
2. `PlanetHeightTerrainSource`(球の地形)
3. `OmniPlanetPlacement`(Omni の Logical 座標と Radial の描画に乗せる)

```csharp
var planet = new GameObject("VG の惑星");
planet.SetActive(false);
Omni.Logical.Transform.AddTo(planet);
var source = planet.AddComponent<VirtualGeometry.World.PlanetHeightTerrainSource>();
planet.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
source.Material = vgMaterial; // .vgshader から作った Material
source.Configure(new MyHeights(), radius: 1737400f, maximumLevel: 16, targetPixels: 2f);
planet.SetActive(true);
```

`Configure` の引数:

| 引数 | 意味 |
| --- | --- |
| `heights` | 高さの供給元。`null` なら高さ 0 の球 |
| `radius` | 半径(m)。例は月の半径です |
| `maximumLevel` | 割る回数の上限 |
| `targetPixels` | 許す画面の誤差(画素)。大きくすると粗く、軽くなります |

`VirtualGeometry.Omni` という名前空間があるので、Omni の型は `global::Omni` から書きます。

## 部品を組み合わせる

高さを組み立てる部品が、`VirtualGeometry.World` に用意されています。

| 部品 | 役目 |
| --- | --- |
| `PlanetZeroHeightProvider` | どこも高さ 0 の球 |
| `PlanetAmplifiedHeightProvider` | 基の高さ(実データなど)に、その帯域より短い波長の細部を足す。3 次元の gradient noise の octave の和で、Hurst 指数で粗さを決める |
| `PlanetLayeredHeightProvider` | 一部だけ高さを書き換える層(局所の実測、地ならし、島) |
| `PlanetAxisMappedHeightProvider` | 天体のローカル座標の向きが、供給元と違うときに、方向を回してから聞く |

## うまく描かれないとき

理由は Console には出ません。自分で読みます。

- 地形: `UnsupportedReason(camera)`、`OmniPlanetPlacement.LastFailure`
- 描画の容量: 1 フレームに描ける量(既定 16 Mi index)を超えた分は、**黙って捨てられ**、黒い穴が開きます。地形は選ぶ量を自動で下げて防ぎますが、Player では溢れの診断が動きません。
- 区画が足りないと、細かい Cell が作られず、粗いまま残ります(`StarvedRequests` が増える)。

## 限界

- 地形の高さは CPU の double で返す関数です。GPU に別の式を持たない設計です。
- 複数の地表、複数のカメラがあるときは、区画の数と GPU の予算を見直してください。
- ここで使った型は、API リファレンスの正式な公開 API には載っていません。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 高さの約束 | `Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetHeightProvider.cs` | `IPlanetHeightProvider`、`IThreadSafePlanetHeightProvider`、`IPlanetShadingHeightProvider`、`PlanetAmplifiedHeightProvider` |
| 球の地形 | `Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetHeightTerrainSource.cs` | `Configure` |
| 配置 | `Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Omni/OmniPlanetPlacement.cs` | `OmniPlanetPlacement` |
| 使い方と制限 | `DevelopmentDocs/VirtualGeometryUsage.md` | 「実行時に作る地形」 |
| 実験的機能の位置づけ | `Assets/Omni/Core/Documentation/ExperimentalFeatures.md` | 「VirtualGeometry」 |

## 関連

- [実験的機能](../02_UserGuide/experimental-features.md)
- [惑星規模の地形](../03_AdvancedGuide/planet-scale-terrain.md)
- [手続き生成](../03_AdvancedGuide/procedural-generation.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
