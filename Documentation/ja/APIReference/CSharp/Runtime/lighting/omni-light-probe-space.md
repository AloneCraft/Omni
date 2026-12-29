---
id: "api.type.Omni.Lighting.OmniLightProbeSpace"
generated: true
description: "表示のために動かした Root と、原点の近くで焼いた Light Probe の空間を対応付ける Component です。"
---
# OmniLightProbeSpace

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Lighting.OmniLightProbeSpace.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Lighting` |
| アセンブリ | `Radial.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Lighting/OmniLightProbeSpace.cs` |
| 継承・実装 | `MonoBehaviour` |
| 属性 | `[ExecuteAlways]` `[DisallowMultipleComponent]` |

```csharp
public sealed class OmniLightProbeSpace : MonoBehaviour
```

`OmniLightProbeSpace` は、焼いた後に表示のために動かす Root に付けます。Scene BRG が描く Renderer は、Light Probe の補間に、表示の位置ではなく焼いた空間の位置を使います。その位置は、Renderer の親にある `OmniLightProbeSpace` で変換します。

- 表示 Root のローカル座標を、Baked Space Root の座標として読み替えます。移動・回転・Scale を対応付けられます。
- 補間の位置には Renderer の原点を使います。Renderer に `probeAnchor` を設定している場合は、その位置を変換せずに使います。
- Legacy の経路（Scene BRG を使わない描画）は、この変換を行いません。
- Inspector の Validate で、Scene の補間の位置が焼いた Probe の範囲に入っているかを診断できます。Validate は Scene を変えません。

構成の手順、自動の診断、ビルドの検査は [照明の空間](../../../../02_UserGuide/light-probes.md) を見てください。対応が必要なことを Scene に保存するには [OmniLightProbeSpaceRequirement](./omni-light-probe-space-requirement.md) を併せて付けます。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=lighting&amp;type=omni-light-probe-space" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=lighting&type=omni-light-probe-space)

## Inspector の項目

- **Baked Space Root** (`bakedSpaceRoot`、`Transform`)  
  Light Probe を焼いたときの Root です。Unity のワールド原点で焼いた場合は空にします。

## プロパティ

### BakedSpaceRoot

```csharp
public Transform BakedSpaceRoot { get; }
```

焼いた空間の Root です。`null` は Unity のワールド原点を表します。

## イベント

### LightProbeSpaceChanged

```csharp
public static event Action LightProbeSpaceChanged
```

いずれかの `OmniLightProbeSpace` が有効・無効になったとき、Inspector で値が変わったとき、`Configure` で Root が変わったときに呼ばれる静的なイベントです。Scene BRG は、これを受けて Light Probe の位置を計算し直します。

## メソッド

### Configure

```csharp
public void Configure(Transform finiteBakedSpaceRoot)
```

焼いた空間の Root を設定します。`null` は Unity のワールド原点を表します。値が変わったときだけ `LightProbeSpaceChanged` を呼びます。Undo には記録しません。

### TryToBakedPosition

```csharp
public bool TryToBakedPosition(Vector3 displayWorldPosition, out Vector3 bakedWorldPosition)
```

表示空間の world の位置を、Light Probe を焼いた空間の位置へ変換します。この GameObject のローカル座標にしてから、`BakedSpaceRoot` の座標として world へ戻します。入力または結果が有限でないときは `false` を返します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
