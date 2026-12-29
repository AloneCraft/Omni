---
id: "api.type.Omni.Celestial.CelestialCatalogAsset"
generated: true
description: "天体の物理定数（直径、質量、自転軸の傾き、軌道要素）を持つ、唯一の元データのアセットです。"
---
# CelestialCatalogAsset

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Celestial.CelestialCatalogAsset.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Celestial` |
| アセンブリ | `Omni.Celestial.Core` |
| ソース | `Assets/Omni/Core/Runtime/Celestial/Runtime/CelestialCatalogAsset.cs` |
| 継承・実装 | `ScriptableObject` |
| Create メニュー | `Assets/Create/Omni/Celestial/Catalog` |

```csharp
public sealed class CelestialCatalogAsset : ScriptableObject
```

天体の物理定数（直径、質量、自転軸の傾き、軌道要素）を持つ ScriptableObject です。天体の値の唯一の元データで、Prefab、Scene、描画のデータに半径、質量、軌道を複製しないための入れ物です。

- Assets > Create > Omni > Celestial > Catalog で作れます。
- 同梱のデモ（EarthToMoon、SolarSystem）は、`Assets/Omni/Resources/Omni/CelestialCatalog.asset` に置いた共有のカタログを、[CelestialCatalogRuntime](./celestial-catalog-runtime.md) から読みます。
- 天体ごとの値は [CelestialBodyAuthoring](./celestial-body-authoring.md) に、10 進の文字列で書きます。使うときは、必ず `TryCreateSnapshot` などで検証した [CelestialCatalogSnapshot](./celestial-catalog-snapshot.md) にしてから読みます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=celestial&amp;type=celestial-catalog-asset" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=celestial&type=celestial-catalog-asset)

## Inspector の項目

- **Revision** (`m_Revision`、`int`、既定値 `1`)  
  内容を意図して変えたときに増やす改訂番号です。1 以上にします。[CelestialCatalogRuntime](./celestial-catalog-runtime.md) は、同じアセットで改訂番号が変わらない間、前回の結果を使い続けます。
- **Bodies** (`m_Bodies`、`CelestialBodyAuthoring[]`、既定値 `new CelestialBodyAuthoring[0]`)  
  天体のレコード（[CelestialBodyAuthoring](./celestial-body-authoring.md)）の配列です。1 件以上必要です。

## プロパティ

### Revision

```csharp
public int Revision { get; }
```

改訂番号を返します。

## メソッド

### TryCreateSnapshot

```csharp
public bool TryCreateSnapshot(out CelestialCatalogSnapshot snapshot, out CelestialCatalogValidationResult validation)
```

今の内容を検証し、すべて有効なときだけ、変わらない [CelestialCatalogSnapshot](./celestial-catalog-snapshot.md) を作ります。失敗したときは `false` を返し、`snapshot` は `null` です。`validation` には、見つけたすべてのエラーが入ります。呼ぶたびに新しく検証して作ります。

### Validate

```csharp
public CelestialCatalogValidationResult Validate()
```

今の内容の検証だけを行い、結果（`CelestialCatalogValidationResult`）を返します。`IsValid` でエラーが無いかを、`Issues` でエラーの一覧を、`ToDisplayString()` で表示用の文字列を得られます。

### CreateSnapshotOrThrow

```csharp
public CelestialCatalogSnapshot CreateSnapshotOrThrow()
```

今の内容から [CelestialCatalogSnapshot](./celestial-catalog-snapshot.md) を作ります。内容が不正なときは、すべてのエラーを含む `InvalidOperationException` を投げます。

### ConfigureForEditor

```csharp
public void ConfigureForEditor(int revision, CelestialBodyAuthoring[] bodies)
```

改訂番号と天体のレコードを、まとめて差し替えます。Editor でだけ使えます（`UNITY_EDITOR`）。渡した配列と各レコードは複製するので、呼んだ後に元の配列を変えてもアセットには影響しません。`bodies` が `null` なら空にします。アセットとして保存する処理（`EditorUtility.SetDirty` など）はしません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
