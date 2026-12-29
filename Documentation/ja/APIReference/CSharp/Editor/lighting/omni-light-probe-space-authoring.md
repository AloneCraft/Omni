---
id: "api.type.Omni.Editor.BatchRendering.OmniLightProbeSpaceAuthoring"
generated: true
description: "表示 Root に、Light Probe 空間の設定を一度に構成する Editor 用の静的クラスです。"
---
# OmniLightProbeSpaceAuthoring

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Editor.BatchRendering.OmniLightProbeSpaceAuthoring.md に書く。 -->

> この型は一部のメンバーだけが正式な公開 API です。ここに無い public なメンバーは内部用で、予告なく変わります。

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Editor.BatchRendering` |
| アセンブリ | `Omni.Editor` |
| ソース | `Assets/Omni/Core/Editor/BatchRendering/OmniLightProbeSpaceAuthoring.cs` |

```csharp
public static class OmniLightProbeSpaceAuthoring
```

`OmniLightProbeSpaceAuthoring` は、表示 Root(物理のベイク空間と表示空間を対応付ける GameObject)に、Light Probe 空間の設定を構成する、Editor 専用の静的クラスです。`OmniLightProbeSpaceRequirement` と `OmniLightProbeSpace` を同じ GameObject に足して設定をそろえます。

- Scene の保存や BRG の作り直しの要求は行いません。変更は Space 自身の変更通知に任せます。
- Editor のメインスレッドで呼びます。Light Probe の使い方は [Light Probe](../../../../02_UserGuide/light-probes.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=editor&amp;type=omni-light-probe-space-authoring" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=editor&type=omni-light-probe-space-authoring)

## 静的メソッド

### TryEnsureContract

```csharp
public static bool TryEnsureContract(GameObject displayRoot, Transform expectedBakedSpaceRoot, bool recordUndo, out bool changed, out string reason)
```

`displayRoot` に `OmniLightProbeSpaceRequirement` と `OmniLightProbeSpace` を足し、ベイクした空間の Root(`expectedBakedSpaceRoot`)をそろえます。`expectedBakedSpaceRoot` は、Unity のワールド原点で焼いたときは `null` にします。`recordUndo` は、確認付きの Editor 操作では `true`、生成器では `false` にします。構成できたら `true` です。Scene に保存すべき変更をしたときは `changed` が `true` になり、Scene が変更ありの状態になります(保存はしません)。構成できないときは `false` を返し、`reason` に理由を入れます。表示 Root が `null`、アセットや読み込み前の Scene、プレビュー Scene、ベイク Root が別の Scene、有限の空間へ変換できない場合などです。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
