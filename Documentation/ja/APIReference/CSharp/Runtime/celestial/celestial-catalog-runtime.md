---
id: "api.type.Omni.Celestial.CelestialCatalogRuntime"
generated: true
description: "Resources に置いた共有の CelestialCatalogAsset を、検証済みの Snapshot として渡します。"
---
# CelestialCatalogRuntime

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Celestial.CelestialCatalogRuntime.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Celestial` |
| アセンブリ | `Omni.Celestial.Core` |
| ソース | `Assets/Omni/Core/Runtime/Celestial/Runtime/CelestialCatalogRuntime.cs` |

```csharp
public static class CelestialCatalogRuntime
```

`Resources` に置いた共有の [CelestialCatalogAsset](./celestial-catalog-asset.md) を読み、検証済みで変わらない [CelestialCatalogSnapshot](./celestial-catalog-snapshot.md) として渡す静的なクラスです。同梱のデモ（EarthToMoon、SolarSystem）は、天体の値をここから読みます。

```csharp
using Omni.Celestial;

if (CelestialCatalogRuntime.TryGetSnapshot(out CelestialCatalogSnapshot catalog, out string error) &&
    catalog.TryGet("Moon", out CelestialBodySnapshot moon))
{
    // moon.Physical.DiameterMeters などを使う
}
else
{
    Debug.LogError(error);
}
```

:::caution[結果の再利用]
同じアセットで `Revision` が同じ間は、前回の結果（成功の Snapshot、または失敗のエラー）をそのまま返します。Editor でアセットの値を変えたときは、`Revision` を増やすか、`InvalidateCacheForEditor` を呼んでください。
:::

[直径とRevisionを変えて読む](../../../../02_UserGuide/celestial-catalog.md)例で、成功結果の再利用と、失敗も同じRevisionでは再利用されることを確かめられます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=celestial&amp;type=celestial-catalog-runtime" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=celestial&type=celestial-catalog-runtime)

## 定数

### ResourcePath

```csharp
public const string ResourcePath ="Omni/CelestialCatalog"
```

Player で読む `Resources` からの相対パス（`"Omni/CelestialCatalog"`）です。

## 静的プロパティ

### AssetPath

```csharp
public static string AssetPath { get; }
```

共有のカタログのアセットのパス（`"Assets/Omni/Resources/Omni/CelestialCatalog.asset"`）です。

## 静的メソッド

### TryGetSnapshot

```csharp
public static bool TryGetSnapshot(out CelestialCatalogSnapshot snapshot, out string error)
```

`Resources.Load` で共有のカタログを読み、検証済みの Snapshot を返します。アセットが無いとき、または内容が不正なときは `false` を返し、`snapshot` は `null`、`error` に理由が入ります。成功したときの `error` は空の文字列です。`error` の前置きの文は日本語の固定の文です。同じアセットで改訂番号が同じなら、前回の結果を返します。

```csharp
public static bool TryGetSnapshot(CelestialCatalogAsset asset, out CelestialCatalogSnapshot snapshot, out string error)
```

指定した `asset` を検証して、Snapshot を返します。`asset` が `null`、または内容が不正なときは `false` を返し、`snapshot` は `null`、`error` に理由が入ります。同じ `asset` で `Revision` が同じ間は、前回の結果を返します。

### GetSnapshotOrThrow

```csharp
public static CelestialCatalogSnapshot GetSnapshotOrThrow()
```

`TryGetSnapshot` と同じ方法で Snapshot を返します。失敗したときは、理由を含む `InvalidOperationException` を投げます。

```csharp
public static CelestialCatalogSnapshot GetSnapshotOrThrow(CelestialCatalogAsset asset)
```

指定した `asset` から検証済みの Snapshot を返します。失敗したときは、理由を含む `InvalidOperationException` を投げます。

### InvalidateCacheForEditor

```csharp
public static void InvalidateCacheForEditor()
```

覚えている結果を捨て、次の `TryGetSnapshot` でアセットを読み直させます。Editor でだけ使えます（`UNITY_EDITOR`）。改訂番号を変えずにアセットを更新した直後に呼びます。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
