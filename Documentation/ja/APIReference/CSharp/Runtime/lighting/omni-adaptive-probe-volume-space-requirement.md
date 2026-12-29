---
id: "api.type.Omni.Lighting.OmniAdaptiveProbeVolumeSpaceRequirement"
generated: true
description: "表示 Root に APV の焼いた空間との明示的な対応が必要なことを、Scene に保存する印の Component です。"
---
# OmniAdaptiveProbeVolumeSpaceRequirement

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Lighting.OmniAdaptiveProbeVolumeSpaceRequirement.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Lighting` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Lighting/OmniAdaptiveProbeVolumeSpaceRequirement.cs` |
| 継承・実装 | `MonoBehaviour` |
| 属性 | `[DisallowMultipleComponent]` `[RequireComponent(typeof(OmniAdaptiveProbeVolumeSpace))]` `[RequireComponent(typeof(OmniLightProbeSpaceRequirement))]` |

```csharp
public sealed class OmniAdaptiveProbeVolumeSpaceRequirement : MonoBehaviour
```

`OmniAdaptiveProbeVolumeSpaceRequirement` は、「この Root には APV の焼いた空間との明示的な対応が必要」という印です。同じ GameObject に [OmniAdaptiveProbeVolumeSpace](./omni-adaptive-probe-volume-space.md) と [OmniLightProbeSpaceRequirement](./omni-light-probe-space-requirement.md) が必要です（`RequireComponent`）。

- 期待する焼いた空間の Root を保存します。この値は Inspector には出ず、Editor の構成の API が設定します。
- この印がある Scene では、Player のビルドで、`OmniAdaptiveProbeVolumeSpace` の条件と Component の組み合わせを確かめます。満たさない場合はビルドを止めます。

詳しくは [照明の空間](../../../../02_UserGuide/light-probes.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=lighting&amp;type=omni-adaptive-probe-volume-space-requirement" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=lighting&type=omni-adaptive-probe-volume-space-requirement)

## プロパティ

### ExpectedBakedSpaceRoot

```csharp
public Transform ExpectedBakedSpaceRoot { get; }
```

期待する、焼いた空間の Root です。`null` は Unity のワールド原点を表します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
