---
id: "api.type.Omni.Logical.PoseBakeChannelKind"
generated: true
description: "1 本のベイクのチャンネルが何を動かすかを表します。"
---
# PoseBakeChannelKind

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.PoseBakeChannelKind.md に書く。 -->

| | |
| --- | --- |
| 種類 | 列挙型 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeChannel.cs` |

```csharp
public enum PoseBakeChannelKind
```

1 本のベイクのチャンネル（[PoseBakeChannel](./pose-bake-channel.md)）が何を動かすかを表します。種類によって、`PoseBakeChannel.CreateForBake` が確保する値が変わります。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=pose-bake-channel-kind" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=pose-bake-channel-kind)

## 値

| 名前 | 値 | 説明 |
| --- | --- | --- |
| `CameraPose` | `0` | カメラの姿勢です。位置、回転、カメラの距離、注視点のオフセット、注視対象の索引、画角、クリップの範囲を持ちます。[PoseBakeTrack](./pose-bake-track.md) で再生します。 |
| `LightRotation` | `1` | 主光源の姿勢です。回転、光の強さ、色を持ち、位置は持ちません（Directional Light の陰影は向きだけで決まるため）。[LightBakeTrack](./light-bake-track.md) で再生します。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
