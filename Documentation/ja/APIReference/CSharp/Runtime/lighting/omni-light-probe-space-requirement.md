---
id: "api.type.Omni.Lighting.OmniLightProbeSpaceRequirement"
generated: true
description: "表示 Root に Light Probe の焼いた空間との明示的な対応が必要なことを、Scene に保存する印の Component です。"
---
# OmniLightProbeSpaceRequirement

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Lighting.OmniLightProbeSpaceRequirement.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Lighting` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Lighting/OmniLightProbeSpaceRequirement.cs` |
| 継承・実装 | `MonoBehaviour` |
| 属性 | `[DisallowMultipleComponent]` `[RequireComponent(typeof(OmniLightProbeSpace))]` |

```csharp
public sealed class OmniLightProbeSpaceRequirement : MonoBehaviour
```

`OmniLightProbeSpaceRequirement` は、「この Root には焼いた空間との明示的な対応が必要」という印です。[OmniLightProbeSpace](./omni-light-probe-space.md) と同じ GameObject に付けます（`RequireComponent`）。

- 期待する Baked Space Root を保存します。この値は Inspector には出ません。Editor の自動の修復（「確認してLight Probe空間を追加…」）か、Editor の API `Omni.Editor.BatchRendering.OmniLightProbeSpaceAuthoring.TryEnsureContract` が設定します。
- Player のビルドでは、この印と `OmniLightProbeSpace` の Baked Space Root が一致するかを確かめます。一致しないなど明示契約に違反すると、ビルドを止めます。

詳しくは [照明の空間](../../../../02_UserGuide/light-probes.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=lighting&amp;type=omni-light-probe-space-requirement" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=lighting&type=omni-light-probe-space-requirement)

## プロパティ

### ExpectedBakedSpaceRoot

```csharp
public Transform ExpectedBakedSpaceRoot { get; }
```

期待する、焼いた空間の Root です。`null` は Unity のワールド原点を表します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
