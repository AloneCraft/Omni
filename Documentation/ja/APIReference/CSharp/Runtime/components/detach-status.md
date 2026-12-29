---
id: "api.type.Omni.Logical.DetachStatus"
generated: true
description: "Logical Transform の Detach と Bake の結果の分類です。"
---
# DetachStatus

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.DetachStatus.md に書く。 -->

| | |
| --- | --- |
| 種類 | 列挙型 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/DetachResult.cs` |

```csharp
public enum DetachStatus
```

`DetachStatus` は、[DetachResult](./detach-result.md) の `Status` の値です。[Logical Transform](./logical-transform.md) の `TryDetach` と `TryBakeToUnityTransformLossy` が返します。

失敗の値のとき、`TryDetach` は Scene を元のままにします。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=detach-status" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=detach-status)

## 値

| 名前 | 値 | 説明 |
| --- | --- | --- |
| `Success` |  | 成功しました。`TryDetach` では、Unity の Transform への Bake と、Logical Transform の削除が終わっています。 |
| `AlreadyDetached` |  | 対象はすでに削除されています。 |
| `FloatRangeExceeded` |  | 位置または Scale が `float` で表せません。 |
| `InvalidHierarchy` |  | 禁止の配置（Logical Transform → 通常の Transform → Logical Transform）にあります。 |
| `SingularParent` |  | 直接の子の Logical Transform を 1 段上へ移すときに、その world の姿勢を保てませんでした（親の Scale が 0 などで、逆変換できない）。 |
| `ConversionFailed` |  | 直接の子の Logical Transform の world の姿勢を求められませんでした。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
