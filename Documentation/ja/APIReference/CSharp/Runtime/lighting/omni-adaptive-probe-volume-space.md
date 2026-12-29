---
id: "api.type.Omni.Lighting.OmniAdaptiveProbeVolumeSpace"
generated: true
description: "表示 Root の平行移動を、URP の APV の worldOffset に反映する Component です。"
---
# OmniAdaptiveProbeVolumeSpace

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Lighting.OmniAdaptiveProbeVolumeSpace.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Lighting` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Lighting/OmniAdaptiveProbeVolumeSpace.cs` |
| 継承・実装 | `MonoBehaviour` |
| 属性 | `[ExecuteAlways]` `[DisallowMultipleComponent]` `[RequireComponent(typeof(OmniLightProbeSpace))]` `[RequireComponent(typeof(Volume))]` |

```csharp
public sealed class OmniAdaptiveProbeVolumeSpace : MonoBehaviour
```

`OmniAdaptiveProbeVolumeSpace` は、表示 Root と、APV（Adaptive Probe Volumes）を焼いた空間の平行移動を、URP の公式の `ProbeVolumesOptions.worldOffset` で対応付けます。回転と Scale は表せません。

- 同じ GameObject に [OmniLightProbeSpace](./omni-light-probe-space.md) と `Volume` が必要です。Component を付けると自動で追加されます。焼いた空間の Root には、`OmniLightProbeSpace` の Baked Space Root を使います。
- 有効な間、`Update` のたびに worldOffset を評価して `Volume` に書きます。Edit Mode でも働きます。条件を満たさない間は worldOffset の上書きを外します。
- 書き換えるのは `Volume.profile` の実行時の複製だけです。共有の Profile の Asset は変えません。
- Play 中に条件を満たさなくなると、その理由を Console にエラーで出します。同じ理由は続けて出しません。

worldOffset を適用する条件は次のとおりです。

| 条件 | 内容 |
| --- | --- |
| Volume | 有効、Global、Weight 1、Blend Distance 0、Priority が `DedicatedVolumePriority` |
| 変換 | 表示 Root と焼いた Root の回転と Scale が一致する（誤差 10⁻⁵ 以内） |
| 数 | 有効な `OmniAdaptiveProbeVolumeSpace` が 1 つだけ（worldOffset はカメラ全体で 1 つのため） |
| 焼いた Root | 表示 Root と同じ Scene にある |

一度に構成するには、Editor の API `Omni.Editor.BatchRendering.OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract` を使います。詳しくは [照明の空間](../../../../02_UserGuide/light-probes.md) を見てください。

[部屋を動かす例](../../../../02_UserGuide/light-probes.md)で、表示Rootが8 mずれたときのWorld Offsetの符号と、向きが一致しない場合の扱いを試せます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=lighting&amp;type=omni-adaptive-probe-volume-space" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=lighting&type=omni-adaptive-probe-volume-space)

## 定数

### DedicatedVolumePriority

```csharp
public const float DedicatedVolumePriority = float.MaxValue
```

この Component が使う `Volume` に要る Priority で、`float.MaxValue` です。

## プロパティ

### CurrentWorldOffset

```csharp
public Vector3 CurrentWorldOffset { get; }
```

今、`Volume` に書いている worldOffset です。適用していないときはゼロです。

### IsApplied

```csharp
public bool IsApplied { get; }
```

worldOffset を `Volume` に適用していれば `true` です。

## メソッド

### TryEvaluate

```csharp
public bool TryEvaluate(out Vector3 worldOffset, out string reason)
```

今の Scene の構成で適用できる worldOffset を求めます。Scene と `Volume` は変えません。worldOffset は「表示 Root の位置 − 焼いた Root の位置」です。適用できないときは `false` を返し、理由（英語）を `reason` に入れます。`Volume` の条件はここでは確かめません。

### TryRefreshNow

```csharp
public bool TryRefreshNow(out string reason)
```

`Volume` の条件を確かめ、`TryEvaluate` の結果を worldOffset として `Volume` に書きます。成功したら `true` を返します。適用できないときは worldOffset の上書きを外し、`false` と理由（英語）を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
