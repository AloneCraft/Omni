---
id: advanced.astronomical-distances
status: draft
description: "光年や天文単位の距離を、Inspector とコードで正確に扱う方法。Logical Transform の欄に入れられる数値の形、式を受け付ける欄、Scalar の作り方と計算、float に落とさない注意を、Quick Start の Scene を広げながら説明する。"
---
# 天文学的な距離を扱う

実現できる範囲: **本体だけでできる(core)**。Omni 本体の機能だけで、このページの手順を試せます。

Omni は、位置と大きさを、192 bit の固定小数点(Logical 座標)で持ちます。1 光年(約 9.46×10¹⁵ m)や、観測可能な宇宙の大きさ(約 10²⁷ m)も、精度を落とさずに置けます。このページは、そうした距離を Inspector とコードで入れる方法を説明します。

## 完成イメージ

Quick Start の Scene で、1 光年先の星の位置を、自分で決めた距離に置き換えます。位置を変えても、近くの 10 m の球は、これまでどおりの形で見えます。

目盛りをたどり、まず近くの球、次に星の距離を見つけます。Scene の位置欄に入力するのは縮んだ表示距離ではなく、元の物理距離です。

<iframe class="omni-interactive" src="../../Shared/Interactive/radial-ruler/index.html" title="10 m と1光年を同じ物差しで探す" loading="lazy" height="820"></iframe>

[図を別のタブで開く](../../Shared/Interactive/radial-ruler/index.html)

## 前提

- Omni 本体と、Quick Start のサンプルが入っています([インストール](../01_QuickStart/install.md))。サンプルは、Package Manager の `In Project > Omni > Samples` から取り込みます。
- Quick Start の Scene(`QuickStart.unity`)を、対数レンダリングへ切り替えています([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。

## 扱える範囲

| 項目 | 値 |
| --- | --- |
| 形式 | 192 bit の固定小数点(整数部 95 bit、小数部 96 bit) |
| 範囲 | ±3.96×10²⁸ m |
| 分解能 | 2⁻⁹⁶ m(約 1.26×10⁻²⁹ m) |
| 設定による変更 | なし |

回転は別の形式(128 bit)です。

## 距離の単位

Omni の長さの単位は m だけです。光年や天文単位などの単位を、欄に書くことはできません。次の値を、m に直して入れます。

| 単位 | m で表した値 |
| --- | ---: |
| 1 天文単位(au) | 149,597,870,700 |
| 1 光年(ly) | 9,460,730,472,580,800 |
| 1 パーセク(pc) | 約 3.0857×10¹⁶ |

1 au と 1 ly は、定義で決まっている値です。

## 手順

### 1. Inspector で距離を入れる

1. Quick Start の Scene で、`Bodies` の下の `Star-sized 1 light year` を選びます。この球は、Position の Z が 9,460,730,472,580,800 m(1 光年)で、Scale がその 0.2 倍です。
2. Inspector の `Logical Transform` で、Position の Z を、`40113497203742592` にします。4.24 光年(約 4.0113×10¹⁶ m)です。
3. 球が、前より遠くなります。

Logical Transform の Position と Scale の欄は、10 進の数か、科学表記(`4.0113497e16`)だけを受け付けます。式(`4.24 * 9460730472580800`)や単位は書けません。解析できない入力は、何も表示せずに無視して、元の値を残します。

### 2. 式を受け付ける欄を使う

`Omni.Logical.ScalarField` の欄は、式を受け付けます。たとえば、カメラの `RadialCamera` の Far Clip です。

1. カメラの `RadialCamera` の Far Clip に、`100 * 9460730472580800` を入れます(100 光年)。
2. 式が正しければ、評価した値が入ります。正しくなければ、欄にエラーが出て、元の値が残ります。

式で使えるものは、次のとおりです。

| 種類 | 書き方 |
| --- | --- |
| 演算 | `+`、`-`、`*`、`/`、`^`(べき乗)、`( )` |
| 定数 | `pi`、`tau`、`e`、`phi`、`sqrt2` |
| 関数 | `abs`、`sqrt`、`floor`、`ceil`(`ceiling`)、`round`、`min`、`max`、`clamp`、`lerp` |

数値は、10 進か科学表記です。単位は書けません。式が長すぎる(4,096 文字まで)、または結果が範囲を超えるときは、値が入りません。

### 3. コードで距離を置く

`Scalar.TryParse` は、10 進の文字列を、浮動小数点を通さずに `Scalar` へ読みます。次の例は、光年の数から `Scalar` を作り、遠い星を置きます。

```csharp
using Omni.Logical;
using UnityEngine;

public sealed class PlaceStar : MonoBehaviour
{
    // 1 光年は、定義で 9,460,730,472,580,800 m ちょうど。
    const string LightYearMeters = "9460730472580800";

    [SerializeField] string years = "4.24"; // 光年

    static bool TryLightYears(string years, out Scalar meters)
    {
        meters = Scalar.Zero;
        return Scalar.TryParse(LightYearMeters, out Scalar ly)
            && Scalar.TryParse(years, out Scalar count)
            && Scalar.TryMultiply(count, ly, out meters);
    }

    void Start()
    {
        if (!TryLightYears(years, out Scalar distance))
        {
            Debug.LogError("距離を作れませんでした: " + years);
            return;
        }

        Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(gameObject);
        logical.LocalPosition = new Omni.Logical.Vector3(Scalar.Zero, Scalar.Zero, distance);
        logical.SyncUnityTransform();
    }
}
```

- `TryParse`、`TryMultiply` など、`Try` で始まる計算は、結果が範囲を超えたときに `false` を返します。上限に張り付かせる(飽和させる)ことはしません。分解能(2⁻⁹⁶ m)より細かい端数だけは、最も近い偶数へ丸めます。
- `TryParse` は、表せない値(範囲外や不正な文字列)で `false` を返します。二進の分解能の中間の値は、最も近い偶数へ丸めます。
- `Scalar` を文字列にすると(`ToString`)、環境の文化に依らない完全な 10 進表記になります。

### 4. 近くの物体が変わらないことを確かめる

1. Play しない状態で、Scene View を見ます。
2. `Sphere 10 m` の形と、`Hill 10 km` の遠景が、位置を変える前と同じように見えます。

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 値を文字列から `Scalar` へ直接読む | `Scalar.TryParse` | `double` を通すと、1 光年の位置で約 2 m の刻みしか持てない。10 進の文字列から読めば、桁が落ちない |
| 計算を `Try…` の形で行う | `TryMultiply` など | 範囲を超えた結果を、黙って上限に張り付かせない |
| Logical Transform の欄が、式を受け付けない | 10 進と科学表記だけ | 位置の正本に、型と精度が確定しない入力を入れないため |
| `ScalarField` の欄が、式を受け付ける | Near Clip、Far Clip など | 距離や大きさを、掛け算で素早く入れるため。失敗したら元の値を残す |
| 単位を書けない | m だけ | 単位の変換を暗黙に補正しない。呼び出し側が明示的に直す |

## 結果

- 1 光年から数光年先の星が、Scene View と Game View に、位置を変えた分だけ違って見えます。
- 近くの 10 m の球は、これまでと同じ形です。
- Far Clip に式を入れたとき、欄に評価した値が入ります。

## 注意

- 巨大な値を `float` へ変えると、桁が落ちます。`Scalar.TryToFloat` や `Vector3.TryToFloat3` は、描画や GPU の境界で、表示のために使います。値の保存や、位置の差の計算に使いません。
- Scene に保存される値は、元の `Scalar` です。Inspector に出た値を、表示用の値から書き戻しません。
- `Omni.Logical.Transform` をコードから足すときは、`AddComponent` を直接呼びません。`Omni.Logical.Transform.AddTo(gameObject)` を使います。親に無いとき、確認の画面を出さずに、ルートから順に付けます。
- 描画の距離の限界と数値の限界は、[数値と幾何の限界](../05_TechnicalReference/limits.md)にあります。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [恒星の大きさを比べる](star-size-comparison.md)
- [大規模なワールドを作る](large-world.md)
- [Logical Transform](../02_UserGuide/logical-transform.md)
- [論理数値の表現と精度](../05_TechnicalReference/logical-numbers.md)
