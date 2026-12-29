---
id: "api.type.Omni.Editor.BatchRendering.OmniAdaptiveProbeVolumeSpaceAuthoring"
generated: true
description: "表示 Root に、URP の APV(Adaptive Probe Volume)の worldOffset と Light Probe 空間の設定を一度に構成する Editor 用の静的クラスです。"
---
# OmniAdaptiveProbeVolumeSpaceAuthoring

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Editor.BatchRendering.OmniAdaptiveProbeVolumeSpaceAuthoring.md に書く。 -->

> この型は一部のメンバーだけが正式な公開 API です。ここに無い public なメンバーは内部用で、予告なく変わります。

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Editor.BatchRendering` |
| アセンブリ | `Omni.Editor` |
| ソース | `Assets/Omni/Core/Editor/BatchRendering/OmniAdaptiveProbeVolumeSpaceAuthoring.cs` |

```csharp
public static class OmniAdaptiveProbeVolumeSpaceAuthoring
```

`OmniAdaptiveProbeVolumeSpaceAuthoring` は、URP の APV(Adaptive Probe Volume)の worldOffset と、同じ表示 Root の Light Probe 空間の設定を、まとめて構成する Editor 専用の静的クラスです。URP の APV の offset で表せる、有限の平行移動だけを受け付けます。

- Scene の保存は行いません。Editor のメインスレッドで呼びます。
- Light Probe の設定は [OmniLightProbeSpaceAuthoring](./omni-light-probe-space-authoring.md) に任せます。使い方は [Light Probe](../../../../02_UserGuide/light-probes.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=editor&amp;type=omni-adaptive-probe-volume-space-authoring" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=editor&type=omni-adaptive-probe-volume-space-authoring)

## 静的メソッド

### TryEnsureContract

```csharp
public static bool TryEnsureContract(GameObject displayRoot, Transform expectedBakedSpaceRoot, bool recordUndo, out bool changed, out string reason)
```

旧来の Light Probe と APV が共有する表示 Root に、設定を構成します。専用の Volume を全体(global)・重み 1・ブレンド距離 0・専用の priority(ほかの Volume の override より後に適用される値) にそろえ、Light Probe 空間も一緒に構成します。構成できたら `true` です。Scene は変更ありの状態になりますが、保存はしません。`recordUndo` が `true` なら、全体を 1 回の Undo にまとめます。次のときは `false` を返し、`reason` に理由を入れます。表示 Root が `null`、アセットか読み込み前の Scene かプレビュー Scene、表示 Root が無効、ベイク Root が別の Scene、表示 Root とベイク Root の回転・scale が合わない、ロード済みの Scene に別の有効な APV 空間がある(APV の worldOffset は Camera ごとに 1 つ)、表示 Root に既存の Volume がある、などです。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
