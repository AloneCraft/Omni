---
id: advanced.orbit-to-surface
status: draft
description: "Moon デモを教材に、軌道の高さから地表の砂や岩まで途切れずに近づく構成(地形の細かさの自動選択、高さの取り寄せ、高度に比例した論理 Near、地面を待つ進み方)を説明する。実験的機能の VirtualGeometry が要る。"
---
# 軌道から地表まで連続して降りる

実現できる範囲: **実験的機能が要る(experimental)**。このページの地形は、実験的機能の VirtualGeometry と Streaming で描いています。**実験的機能は正式にはサポートしません。** API と挙動は変わることがあります。ここに書くことは、Moon デモの中で何が起きているかを知り、自分のプロジェクトで試す手がかりにするための説明です。保証する仕様ではありません。

Moon デモ(`Assets/Samples/Omni/<version>/Demos/Moon/Moon.unity`)は、月の全体が見える軌道から、目の高さ 1 cm の砂の地面まで、1 台のカメラで連続して近づきます。地形の組み方、高さの取り寄せ方、カメラの設定を、デモの作りから説明します。デモの中の部品(`Moon` で始まる型)は公開 API ではありません。

## 完成イメージ

月の全体の丸い姿から始まり、高度が下がるにつれて山やクレーターが見え、最後は地面すれすれで砂の凹凸と地平線が見えます。周回は約 3 分で、カメラとの距離は 5,000 km から 1 cm まで変わります。

Moon デモの WebGPU 撮影です。軌道では輪郭で見えていた月が、地表近くでは地平線と細かな起伏に変わります。下の手順では、カメラの高度と地形データの読み込みを別々に追います。

![軌道から見た月の輪郭](../../Shared/Images/moon-orbit.webp)

![月面近くから見た地形の起伏と地平線](../../Shared/Images/moon-ground.webp)

## 前提

- Omni 本体と、実験的機能のパッケージ `com.alonecraft.omni.experimental` が入っています。入れ方は[実験的機能](../02_UserGuide/experimental-features.md)を見ます。
- 描画は Windows の Direct3D 12、または Web の WebGPU です。そのほかの描画 API は対象外です。URP の Rendering Path は Forward か Forward+ で、MSAA は使いません。
- URP の Renderer に、`Virtual Geometry` の Renderer Feature を足します(Add Renderer Feature)。Depth Copy の Shader には `Hidden/Universal Render Pipeline/CopyDepth` を入れます。
- Moon の Scene は、大型デモを取り込んだ `Demos/Moon` の下にあります。[導入手順](../01_QuickStart/install.md)を確認してください。
- 配布するデモの Scene は、標準レンダリングの状態です。Scene を開いて何も映らないときは、Omni Manager で対数レンダリングへ切り替えます([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。

## デモは何をしているか

| 部分 | デモの組み方 |
| --- | --- |
| 地形 | 月の GameObject に、Logical Transform、球の地形(`PlanetHeightTerrainSource`)、Logical 座標への配置(`OmniPlanetPlacement`)を付ける。球のメッシュは持たない |
| 細かさの選び方 | 地形を区画(Cell)の四分木に分け、画面での誤差が目標(`targetPixels`、デモは 4 画素)より大きい区画から細かくする。割る回数の上限は 30 で、目の高さ 1 cm の足元でも 1 画素が約 0.0145 mm なので、この深さが要る |
| 高さのデータ | NASA の LRO の LOLA(約 1.9 km/画素)を、Cell の単位に焼いたファイル(pack)にして、必要な分だけ取り寄せる。Windows はファイル、Web は HTTP の範囲指定で読む |
| 実データより細かい所 | pack の最も細かい階層(階層 4、1 quad が約 2.7 km)より深い Cell は、階層 4 の高さを補間し、細部(波長 5 km 付近)と砂(波長 1 m 以下)の凹凸を手続きで足す |
| 色 | Cell ごとの画像タイル(LROC)を、同じ仕組みで取り寄せる。届くまでは近い祖先のタイル、無ければ灰色。偽の画像で埋めない |
| カメラ | 台本(`MoonOrbitTour`)が、距離と俯角を変えながら周回する |
| 論理 Near | 高度の 1%。下限は 0.1 mm。毎フレーム `RadialCamera` の Near Clip へ書く |
| 地面が追いつかないとき | 高度 30 m より低い区間は、細かい Cell が届くまで周回を遅くする。高さが届いていない所に、偽の地面は作らない |

## 手順

自分の Scene で試す大きな流れです。デモの部品を使わずに、実験的機能の部品だけで組みます。

### 1. VirtualGeometry を使える状態にする

1. URP の Renderer に `Virtual Geometry` の Renderer Feature を足します。
2. 互換を確かめていない Renderer Feature があると、VG は描きません。一緒に使えるのは SSAO、Decal、Render Objects、Full Screen Pass、OmniMotionBlur、OmniVirtualShadows です。

### 2. 球の地形を置く

1. 空の GameObject を作り、非アクティブにします。
2. `Omni.Logical.Transform`、`PlanetHeightTerrainSource`、`OmniPlanetPlacement` を付けます。
3. `Configure(heights, radius, maximumLevel, targetPixels)` を呼びます。半径は月なら 1737400 m です。`heights` に、高さを返す部品(`IPlanetHeightProvider`)を渡します。`null` なら高さ 0 の球です。
4. 地形の Material に、`.vgshader` を元にした Material を割り当てます。
5. GameObject をアクティブにします。

高さを返す部品は、同じ引数に常に同じ値を返します。作り方は[惑星規模の地形を作る](planet-scale-terrain.md)に書きました。

### 3. 高度に比例して論理 Near を変える

高い所と地面すれすれで、同じ近さに見えるように、論理 Near を高度に合わせます。デモは次の式です。

$$\text{論理 Near} = \max(10^{-4}\,\text{m},\ 0.01 \times \text{高度})$$

スクリプトからは、`RadialCamera` の `nearClip` へ `Scalar` を書きます。

```csharp
using Omni;
using Omni.Logical;
using UnityEngine;

public static class NearByAltitude
{
    // 高度(m)に合わせて、論理 Near を変える。デモと同じ「高度の 1%、下限 0.1 mm」。
    public static void Apply(RadialCamera radial, double altitudeMeters)
    {
        double near = System.Math.Max(1e-4, altitudeMeters * 0.01);
        if (Scalar.TryFromDouble(near, out Scalar value))
        {
            radial.nearClip = value;
        }
    }
}
```

### 4. 近づく速さを、地面に合わせる

1. 高度が低いとき、細かい Cell が届くまで進みを遅くします。
2. 地形が使えない理由は、Console には出ません。描けないときは、`UnsupportedReason(camera)` と、`OmniPlanetPlacement.LastFailure` を読みます。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 地形の位置を Logical 座標で持つ | `OmniPlanetPlacement` | 月の半径(約 170 万 m)の球の上で、足元の数 mm の位置を精度よく置くため。区画の原点は Logical で求め、頂点は区画の原点からの相対位置で持つ |
| `targetPixels` | 4(デモ)。実験的機能の既定は 2 | 大きくすると粗く軽くなる。細かさは、画面の誤差の大きい区画から決まる |
| 論理 Near を高度に比例させる | 高度の 1%、下限 0.1 mm | 高度が桁で変わっても、画面に対する近さが同じになる。対数の写像なので、Near を小さくしても深度は詰まらない |
| 地面が届くまで待つ | 高度 30 m より下 | 届いていない所を、もっともらしい偽の高さで埋めない |
| 論理 Near の下限 | 0.1 mm | 目の高さ 1 cm で足元(画面の下端の約 4 割)が切れないため。以前の下限 0.05 m では切れた |

## 結果

- 軌道から地面まで、地形に穴や、急な切り替わりが出ません。細かい Cell の準備が間に合わない所は、親の粗い Cell を描き続けます。
- 地面すれすれで、砂の凹凸と地平線が見えます。

## 注意

- **容量を超えると、何も言わずに穴が開きます。** 1 フレームに描ける量(既定 16 Mi index)を超えた分は捨てられ、黒い穴が開きます。地形は選ぶ量を自動で下げて防ぎます。
- **区画が足りないと、粗いまま残ります。** カメラや地表が複数あるときは、区画の数(`poolCapacity`)と GPU の予算を見直します。
- Web(WebGPU)では、区画と描画の枠を 128 MiB に収める必要があります(区画はおよそ 900 まで)。
- デモの高さのファイル(`StreamingAssets/MoonPacks`)は、Editor で作る生成物で、リポジトリには入りません。自分のプロジェクトで試すときは、取り寄せる元と中身を自分で用意します。
- 実測の数値(通信量や fps)は、このページに載せません。条件の違う環境で同じ値になるとは限りません。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [惑星規模の地形を作る](planet-scale-terrain.md)
- [地球から月まで移動する](earth-to-moon.md)
- [実験的機能](../02_UserGuide/experimental-features.md)
- [カメラ](../02_UserGuide/camera.md)
- [View Scale と Near・Far](../05_TechnicalReference/view-scale-and-clipping.md)
