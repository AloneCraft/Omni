---
id: "api.type.Omni.Celestial.CelestialCatalogSnapshot"
generated: true
description: "CelestialCatalogAsset から作る、検証済みで読み取り専用の天体のカタログです。"
---
# CelestialCatalogSnapshot

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Celestial.CelestialCatalogSnapshot.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Celestial` |
| アセンブリ | `Omni.Celestial.Core` |
| ソース | `Assets/Omni/Core/Runtime/Celestial/Runtime/CelestialCatalogSnapshot.cs` |

```csharp
public sealed class CelestialCatalogSnapshot
```

[CelestialCatalogAsset](./celestial-catalog-asset.md) から作る、検証済みで読み取り専用の天体のカタログです。作った後は変わりません。Unity の Object を含みません。天体は、キーの順（序数の比較の昇順）に並べ直して持ちます。

同じ元の内容からは、必ず同じ `Fingerprint` を作ります。ほかのデータが、どのカタログの内容から作られたかを確かめるのに使えます。通常は [CelestialCatalogRuntime](./celestial-catalog-runtime.md) か `CelestialCatalogAsset.TryCreateSnapshot` で得ます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=celestial&amp;type=celestial-catalog-snapshot" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=celestial&type=celestial-catalog-snapshot)

## 定数

### FingerprintSchemaVersion

```csharp
public const int FingerprintSchemaVersion =2
```

`Fingerprint` を求めるときの、内容の並べ方の版です（現在 2）。版が変わると、同じ内容でも `Fingerprint` が変わります。

## プロパティ

### Revision

```csharp
public int Revision { get; }
```

元のアセットの改訂番号です。

### Fingerprint

```csharp
public string Fingerprint { get; }
```

カタログの内容を表す SHA-256 の 16 進の文字列（小文字の 64 文字）です。並べ方の版、改訂番号、各天体のすべての値から求めます。

### Count

```csharp
public int Count { get; }
```

天体の数を返します。

### Bodies

```csharp
public ReadOnlyCollection<CelestialBodySnapshot> Bodies { get; }
```

天体（[CelestialBodySnapshot](./celestial-body-snapshot.md)）の読み取り専用の一覧を返します。キーの昇順です。

## 静的メソッド

### TryCreate

```csharp
public static bool TryCreate(int revision, IReadOnlyList<CelestialBodyAuthoring> bodyAuthoring, out CelestialCatalogSnapshot snapshot, out CelestialCatalogValidationResult validation)
```

改訂番号と天体のレコードを検証し、すべて有効なときだけ Snapshot を作ります。改訂番号は 1 以上、レコードは 1 件以上必要です。失敗したときは `false` を返し、`snapshot` は `null` です。`validation` には、見つけたすべてのエラーが入ります。検証の規則は [CelestialBodyAuthoring](./celestial-body-authoring.md) を見てください。

## メソッド

### GetAt

```csharp
public CelestialBodySnapshot GetAt(int index)
```

キーの昇順の添字で天体を返します。添字が範囲の外なら `ArgumentOutOfRangeException` を投げます。

### TryGet

```csharp
public bool TryGet(string key, out CelestialBodySnapshot body)
```

キーで天体を探します。比較は大文字小文字を区別します。見つからないとき、またはキーが `null` か空のときは `false` を返し、`body` は既定値です。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
