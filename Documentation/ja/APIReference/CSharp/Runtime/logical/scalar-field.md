---
id: "api.type.Omni.Logical.ScalarField"
generated: true
description: "Scalar を Unity のシリアライズで保存するためのラッパーです。"
---
# ScalarField

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.ScalarField.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/ScalarField.cs` |
| 継承・実装 | `ISerializationCallbackReceiver` |
| 属性 | `[Serializable]` |

```csharp
public struct ScalarField : ISerializationCallbackReceiver
```

[Scalar](./scalar.md) を Unity のシリアライズで保存するためのラッパーです。`Scalar` は書き込めるフィールドを持たないので、Unity はそのままでは保存できません。`ScalarField` は値を 64 bit × 3 の配列にして保存し、読み込むときに `Scalar` へ戻します。`Scalar` とは暗黙に変換できるので、通常の `Scalar` と同じように読み書きできます。

[RadialCamera](../components/radial-camera.md) の `nearClip` と `farClip` もこの型です。

```csharp
using UnityEngine;
using L = Omni.Logical;

public sealed class OrbitRadius : MonoBehaviour
{
    [SerializeField]
    private L.ScalarField m_Radius = L.ScalarField.FromString("149597870700");

    public L.Scalar Radius => m_Radius; // Scalar へ暗黙に変換する
}
```

Inspector の欄は 10 進の全桁で表示します。数値のほかに式（`+`、`*`、`pi`、`sqrt` など）も受け付けます。保存するのは評価した値だけです。式を使えるのは Editor の Inspector だけで、スクリプトの `FromString` と `Scalar.TryParse` は数値だけを受け付けます。使える式は [Logical 座標と Proxy](../../../../02_UserGuide/logical-transform.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=logical&amp;type=scalar-field" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=logical&type=scalar-field)

## Inspector の項目

- **Limbs** (`m_Limbs`、`ulong[]`)  
  保存される配列です。値の生の 192 bit を、下位から 64 bit ずつ 3 つに分けて持ちます。直接は編集しません。

## 静的メソッド

### FromString

```csharp
public static Omni.Logical.ScalarField FromString(string text)
```

10 進の文字列（指数の表記も可）から作ります。変換は `Scalar.TryParse` と同じです。変換できない文字列では 0 を返します。失敗を区別したいときは `Scalar.TryParse` を使います。

## メソッド

### OnBeforeSerialize

```csharp
public void OnBeforeSerialize()
```

Unity が保存する前に呼びます。今の値を 64 bit × 3 の配列へ書きます。

### OnAfterDeserialize

```csharp
public void OnAfterDeserialize()
```

Unity が読み込んだ後に呼びます。64 bit × 3 の配列は今の形式として読みます。64 bit × 2 の配列は以前の形式（Q95.32）として、同じ数値に読み替えます。配列が無い、またはそれ以外の長さのときは 0 になります。`ScalarField` 自身は警告を出しません。

## 変換

### implicit operator Omni.Logical.Scalar

```csharp
public static implicit operator Omni.Logical.Scalar(Omni.Logical.ScalarField field)
```

`ScalarField` を `Scalar` へ変換します。

### implicit operator Omni.Logical.ScalarField

```csharp
public static implicit operator Omni.Logical.ScalarField(Omni.Logical.Scalar value)
```

`Scalar` を `ScalarField` へ変換します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
