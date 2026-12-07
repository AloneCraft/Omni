---
id: guide.celestial-catalog
status: draft
description: "天体の物理定数(直径・質量・自転軸の傾き・軌道)を 1 か所に保つ CelestialCatalogAsset の作り方、項目、検証の結果の読み方、実行時の読み込み。"
---
# 天体カタログ

天体カタログ(`CelestialCatalogAsset`)は、天体の物理定数を保つ、唯一の資産です。半径・質量・軌道などを、Prefab や Scene や描画用のデータへ複製せず、この資産だけに置きます。

## 直径を変更して実行側に反映する

Inspectorで直径を編集すると、資産の入力欄にはすぐ反映されます。実行中のコードがこの資産の検証済みデータをすでに取得している場合は、内容を変えたことを示す **Revision（改訂番号）** も増やして保存します。次にコードがカタログを取得すると、新しい直径を読み込みます。

<iframe class="omni-interactive" src="../../Shared/Interactive/authoring-examples/index.html?case=catalog" title="直径を変更して実行側に反映する" loading="lazy" height="570"></iframe>

## 目的

天体の大きさや軌道を、1 つの資産に集めて、描画や演出が同じ値を読むようにすることです。値は 10 進の文字列で保ち、Logical の `Scalar` と質量の型へ、検証つきで変換します。Inspector の表示の精度や、OS の数字の書き方の違いで、定数を失わないためです。

## 使う場面

- 惑星や衛星を、実寸・実際の軌道で置きたいとき。
- 描画と演出で、同じ天体の値を共有したいとき。

天体を「検索して選び、そこへ移動する」操作(SolarSystem のデモの天体カタログの画面)は、実験的機能の Exploration の機能で、この資産とは別です([実験的機能](experimental-features.md))。

## 操作

### 作る

1. Project ウィンドウで右クリックし、**Create > Omni > Celestial > Catalog** を選びます。`CelestialCatalog` という名前の資産ができます。
2. 資産を選び、Inspector で天体のレコードを足します。1 つの天体が 1 つのレコードです。
3. 内容を変えたら、**Revision** を増やします。

Player で自動で読ませるときは、資産を `Resources/Omni/CelestialCatalog`(`Resources` フォルダの下の `Omni/CelestialCatalog`)に置きます。

### 検証する

資産の内容は、読み込むときに検証されます。コードから確かめるには、次のようにします。

```csharp
using UnityEngine;
using Omni.Celestial;

public static class CatalogCheck
{
    public static void Check(CelestialCatalogAsset asset)
    {
        if (CelestialCatalogRuntime.TryGetSnapshot(asset, out CelestialCatalogSnapshot snapshot, out string error))
        {
            Debug.Log("天体の数: " + snapshot.Count);
        }
        else
        {
            Debug.LogError(error); // 失敗した項目と理由が入る
        }
    }
}
```

`CelestialCatalogRuntime.TryGetSnapshot` は、同じ資産・同じ Revision なら、前回の結果を使い回します。**資産の内容を変えたのに Revision を増やさないと、実行中は古い結果が使われます。**

## 設定項目

資産には **Revision** と、天体のレコードの一覧があります。レコードの値は、すべて 10 進の文字列で書きます。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Revision | 内容を更新したときに増やす改訂番号 | 1 | 1 以上 |
| Key | カタログの中で一意な天体の名前(大文字と小文字を区別する) | 空 | 空でなく、前後と中に空白が無い |
| Display Name | 画面やクレジットで使う表示名 | 空 | 空でなく、前後に空白が無い |
| Diameter(m) | 赤道の直径(メートル) | 空 | 正の数 |
| Mass(kg) | 質量(キログラム) | 空 | 正の数 |
| Axial Tilt(度) | 自転軸の傾き | 0 | 数値 |
| Has Orbit Record | 軌道のレコードを持つか | 無効 | 有効 / 無効 |
| Orbit Center Key | 軌道の中心になる天体の Key | 空 | カタログの中の別の天体の Key(自分自身は不可) |
| Semi Major Axis(m) | 軌道の長半径(メートル) | 空 | 正の数 |
| Orbital Period(秒) | 軌道の周期 | 空 | 正の数 |
| Eccentricity | 軌道の離心率 | 0 | 0 以上、1 未満 |
| Orbital Inclination(度) | 軌道の傾き | 0 | 数値 |

軌道の項目は、Has Orbit Record を有効にしたときに検証されます。

Inspector での項目の表示名は、Unity の標準の表示です。上の表の名前は、意味を示すための名前で、画面の表記とは少し違うことがあります。

## 検証の結果の読み方

検証は、すべての誤りをまとめて返します。各誤りは、天体の番号と Key と理由を持ちます。番号が -1 の誤りは、カタログ全体の誤りです。

| 理由(`CelestialCatalogValidationCode`) | 意味 | 直し方 |
| --- | --- | --- |
| `InvalidRevision` | Revision が 1 未満 | 1 以上にする |
| `EmptyCatalog` | 天体のレコードが無い | 1 件以上足す |
| `NullBody` | レコードが空 | レコードを消すか入れ直す |
| `InvalidKey` | Key が空、または前後や中に空白がある | 空白の無い名前にする |
| `DuplicateKey` | Key が重なっている | 一意にする |
| `InvalidDisplayName` | 表示名が空、または前後に空白がある | 直す |
| `InvalidDiameter`、`InvalidMass`、`InvalidAxialTilt` | 数値として読めない | 10 進の数字で書く |
| `NonPositiveDiameter`、`NonPositiveMass` | 0 以下 | 正の数にする |
| `InvalidOrbitCenter` | 軌道の中心の Key が空、または空白がある | 直す |
| `UnknownOrbitCenter` | 軌道の中心がカタログに無い | その天体を足す |
| `SelfOrbitCenter` | 自分自身を軌道の中心にしている | 別の天体にする |
| `InvalidSemiMajorAxis`、`InvalidOrbitalPeriod`、`InvalidEccentricity`、`InvalidOrbitalInclination` | 数値として読めない | 10 進の数字で書く |
| `NonPositiveSemiMajorAxis`、`NonPositiveOrbitalPeriod` | 0 以下 | 正の数にする |
| `EccentricityOutOfRange` | 離心率が 0 以上 1 未満でない | 範囲に直す |

## 設定を変えたときの結果

- 検証に通らない資産は、使われません。失敗の理由が、読み込んだ側のエラーとして出ます。
- Key を変えると、その天体を軌道の中心にしている天体は、`UnknownOrbitCenter` になります。あわせて直します。
- 同じ内容でも Revision を増やすと、実行時の結果が作り直されます。

## ほかの機能との関係

- 値は Logical の `Scalar` と質量の型へ変換されます([Logical Transform](logical-transform.md)の Logical 座標と同じ型の仲間です)。
- 天体の検索と移動は[実験的機能](experimental-features.md)の Exploration です。

## 注意

- 資産を編集する専用の画面は、ありません。Inspector で配列の要素を編集します。
- 天体の値は実際の観測値で決めるものです。Omni は、値の正しさを確かめません(形式と範囲だけを検証します)。
- 実行時に使う資産は、`Resources/Omni/CelestialCatalog` に置く 1 つです。複数のカタログを切り替える仕組みは、このページでは扱いません。

## 関連

- [`CelestialCatalogAsset`(API)](../APIReference/CSharp/Runtime/celestial/celestial-catalog-asset.md)
- [`CelestialCatalogRuntime`(API)](../APIReference/CSharp/Runtime/celestial/celestial-catalog-runtime.md)
- [実験的機能](experimental-features.md)
- [Logical Transform](logical-transform.md)
