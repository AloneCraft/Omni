---
id: "api.type.Omni.Lighting.OmniLightingSpace"
generated: true
description: "巨大な Logical の位置と、焼いた照明のデータが使う有限な空間の位置を、スクリプトから変換する Component です。"
---
# OmniLightingSpace

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Lighting.OmniLightingSpace.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Lighting` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Lighting/OmniLightingSpace.cs` |
| 継承・実装 | `MonoBehaviour` |
| 属性 | `[DisallowMultipleComponent]` |

```csharp
public sealed class OmniLightingSpace : MonoBehaviour
```

`OmniLightingSpace` は、Logical の原点として使う [Logical Transform](../components/logical-transform.md)（Logical Origin）と、有限な焼いた空間の原点（Lighting Space Root）を対応付けます。Reflection Probe、APV、Lightmap などの焼いたデータは Unity の有限な座標で作るので、巨大な Logical の位置をそのまま `float` にできません。この Component は、Logical の原点との差を固定小数点のまま求めてから、有限な位置へ変換します。

- 変換はスクリプトから呼びます。Omni の描画は、この Component を自動では使いません。
- Logical Origin は world の位置だけを使います。回転と Scale は使いません。
- Lighting Space Root の回転と Scale は変換にかかります。

詳しくは [照明の空間](../../../../02_UserGuide/light-probes.md) を見てください。

```csharp
using Omni.Lighting;
using UnityEngine;
using L = Omni.Logical;

var space = GetComponent<OmniLightingSpace>();
if (space.TryToLightingPosition(logicalPosition, out Vector3 finite))
{
    // finite は焼いた空間の有限な位置
}
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=lighting&amp;type=omni-lighting-space" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=lighting&type=omni-lighting-space)

## Inspector の項目

- **Logical Origin** (`logicalOrigin`、`Omni.Logical.Transform`)  
  Logical の原点として使う `Omni.Logical.Transform` です。空のときは変換できません。
- **Lighting Space Root** (`lightingSpaceRoot`、`global::UnityEngine.Transform`)  
  焼いた空間の原点の Transform です。空のときは、この GameObject の Transform を使います。

## プロパティ

### LogicalOrigin

```csharp
public Omni.Logical.Transform LogicalOrigin { get; }
```

Logical の原点として使う `Omni.Logical.Transform` です。

### LightingSpaceRoot

```csharp
public global::UnityEngine.Transform LightingSpaceRoot { get; }
```

焼いた空間の原点です。`lightingSpaceRoot` が空なら、この GameObject の Transform を返します。

## メソッド

### Configure

```csharp
public void Configure(Omni.Logical.Transform logicalOriginTransform, global::UnityEngine.Transform finiteLightingRoot)
```

Logical Origin と Lighting Space Root を設定します。Undo には記録しません。

### TryToLightingPosition

```csharp
public bool TryToLightingPosition(in Omni.Logical.Position3 logicalPosition, out Vector3 lightingPosition)
```

Logical の位置を、焼いた空間の有限な world の位置へ変換します。Logical Origin との差を `float` にし、Lighting Space Root の座標として world へ戻します。Logical Origin が空、world の位置を求められない、差が `float` で表せない、または結果が有限でないときは `false` を返します。

### TryToLogicalPosition

```csharp
public bool TryToLogicalPosition(Vector3 lightingPosition, out Omni.Logical.Position3 logicalPosition)
```

焼いた空間の world の位置を、Logical の位置へ戻します。`TryToLightingPosition` の逆です。入力が有限でない、Logical Origin が空、または結果が範囲を超えるときは `false` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
