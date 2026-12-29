---
id: "api.type.Omni.Celestial.CelestialBodyAuthoring"
generated: true
description: "CelestialCatalogAsset に保存する、天体 1 つ分の元の値です。数値は 10 進の文字列で持ちます。"
---
# CelestialBodyAuthoring

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Celestial.CelestialBodyAuthoring.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Celestial` |
| アセンブリ | `Omni.Celestial.Core` |
| ソース | `Assets/Omni/Core/Runtime/Celestial/Runtime/CelestialBodyAuthoring.cs` |
| 属性 | `[Serializable]` |

```csharp
public sealed class CelestialBodyAuthoring
```

[CelestialCatalogAsset](./celestial-catalog-asset.md) に保存する、天体 1 つ分の元の値です。数値は `float` ではなく 10 進の文字列で持ちます。Inspector の表示の精度やカルチャの違いで、物理定数の桁を失わないためです。

文字列は、[CelestialCatalogSnapshot](./celestial-catalog-snapshot.md) を作るときに検証して変換します。長さ、角度、時間、離心率は [Scalar](../logical/scalar.md)、質量は [Mass](../units/mass.md) になります。数値はカルチャに依存しない表記で書きます。小数点は `.` で、`5.6834e26` のような指数の表記も使えます。

| 項目 | 検証の規則 |
| --- | --- |
| キー | 空でなく、空白を含まない。カタログの中で一意（大文字小文字を区別） |
| 表示名 | 空白だけでなく、前後に空白を持たない |
| 直径 | 正 |
| 質量 | 正（負の値は解析の失敗として扱う） |
| 自転軸の傾き | 解析できればよい（符号の制限なし） |
| 軌道（`HasOrbitRecord` がオンのとき） | 中心のキーはキーと同じ規則で、カタログにあり、自分自身ではない。軌道長半径と周期は正。離心率は 0 以上 1 未満。軌道傾斜角は解析できればよい |

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=celestial&amp;type=celestial-body-authoring" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=celestial&type=celestial-body-authoring)

## Inspector の項目

- **Key** (`m_Key`、`string`、既定値 `string.Empty`)  
  カタログの中で一意な天体のキーです。大文字小文字を区別します。
- **Display Name** (`m_DisplayName`、`string`、既定値 `string.Empty`)  
  UI やクレジットで使う表示名です。
- **Diameter Meters** (`m_DiameterMeters`、`string`、既定値 `string.Empty`)  
  赤道の直径（m）の 10 進の表記です。
- **Mass Kilograms** (`m_MassKilograms`、`string`、既定値 `string.Empty`)  
  質量（kg）の 10 進の表記です。
- **Axial Tilt Degrees** (`m_AxialTiltDegrees`、`string`、既定値 `"0"`)  
  自転軸の傾き（度）の 10 進の表記です。
- **Has Orbit Record** (`m_HasOrbitRecord`、`bool`)  
  オンにすると、軌道要素（中心の天体、軌道長半径、周期、離心率、軌道傾斜角）を使います。オフなら軌道の項目は検証もせず、使いません。
- **Orbit Center Key** (`m_OrbitCenterKey`、`string`、既定値 `string.Empty`)  
  軌道の中心の天体のキーです。
- **Semi Major Axis Meters** (`m_SemiMajorAxisMeters`、`string`、既定値 `string.Empty`)  
  軌道長半径（m）の 10 進の表記です。
- **Orbital Period Seconds** (`m_OrbitalPeriodSeconds`、`string`、既定値 `string.Empty`)  
  公転の周期（秒）の 10 進の表記です。
- **Eccentricity** (`m_Eccentricity`、`string`、既定値 `"0"`)  
  軌道の離心率の 10 進の表記です。
- **Orbital Inclination Degrees** (`m_OrbitalInclinationDegrees`、`string`、既定値 `"0"`)  
  軌道傾斜角（度）の 10 進の表記です。

## コンストラクター

### CelestialBodyAuthoring

```csharp
public CelestialBodyAuthoring()
```

Unity のシリアライズの復元のための、空のコンストラクターです。

```csharp
public CelestialBodyAuthoring(string key, string displayName, string diameterMeters, string massKilograms, string axialTiltDegrees, bool hasOrbitRecord = false, string orbitCenterKey = "", string semiMajorAxisMeters = "", string orbitalPeriodSeconds = "", string eccentricity = "0", string orbitalInclinationDegrees = "0")
```

すべての値を指定して作ります。値の検証は、Snapshot を作るときに行います。`null` の文字列は空の文字列にします。

## プロパティ

### Key

```csharp
public string Key { get; }
```

天体のキーを返します。

### DisplayName

```csharp
public string DisplayName { get; }
```

表示名を返します。

### DiameterMetersText

```csharp
public string DiameterMetersText { get; }
```

赤道の直径（m）の文字列を返します。

### MassKilogramsText

```csharp
public string MassKilogramsText { get; }
```

質量（kg）の文字列を返します。

### AxialTiltDegreesText

```csharp
public string AxialTiltDegreesText { get; }
```

自転軸の傾き（度）の文字列を返します。

### HasOrbitRecord

```csharp
public bool HasOrbitRecord { get; }
```

軌道要素を使うかを返します。

### OrbitCenterKey

```csharp
public string OrbitCenterKey { get; }
```

軌道の中心の天体のキーを返します。

### SemiMajorAxisMetersText

```csharp
public string SemiMajorAxisMetersText { get; }
```

軌道長半径（m）の文字列を返します。

### OrbitalPeriodSecondsText

```csharp
public string OrbitalPeriodSecondsText { get; }
```

公転の周期（秒）の文字列を返します。

### EccentricityText

```csharp
public string EccentricityText { get; }
```

離心率の文字列を返します。

### OrbitalInclinationDegreesText

```csharp
public string OrbitalInclinationDegreesText { get; }
```

軌道傾斜角（度）の文字列を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
