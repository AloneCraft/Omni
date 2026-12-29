---
id: "api.type.Omni.Logical.DetachResult"
generated: true
description: "Logical Transform の Detach と Bake の結果を返す、変更できない値です。"
---
# DetachResult

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.DetachResult.md に書く。 -->

| | |
| --- | --- |
| 種類 | 構造体 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Logical/DetachResult.cs` |

```csharp
public readonly struct DetachResult
```

`DetachResult` は、[Logical Transform](./logical-transform.md) の `TryDetach` と `TryBakeToUnityTransformLossy` が `out` で返す結果です。成否の分類は `Status`（[DetachStatus](./detach-status.md)）で判定します。

```csharp
using UnityEngine;
using L = Omni.Logical;

if (!logical.TryDetach(out L.DetachResult result))
{
    Debug.LogWarning($"Detach failed: {result.Status}");
}
```

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=components&amp;type=detach-result" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=components&type=detach-result)

## フィールド

### Status

```csharp
public readonly Omni.Logical.DetachStatus Status
```

結果の分類です。成功なら `DetachStatus.Success` です。

### Message

```csharp
public readonly string Message
```

補足のメッセージです。今の Omni は常に空の文字列を返します。判定には `Status` を使ってください。

## コンストラクター

### DetachResult

```csharp
public DetachResult(Omni.Logical.DetachStatus status, string message)
```

分類とメッセージを指定して作ります。`message` が `null` なら空の文字列にします。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
