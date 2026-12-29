---
id: "api.type.Omni.Logical.PoseBakeClip"
generated: true
description: "シーケンスの時刻の 1 区間を、どの PoseBake のどのチャンネルで動かすかを持つ Timeline の Clip です。"
---
# PoseBakeClip

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.PoseBakeClip.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Timeline/Logical/PoseBakeClip.cs` |
| 継承・実装 | `PlayableAsset, ITimelineClipAsset` |
| 属性 | `[Serializable]` |

```csharp
public class PoseBakeClip : PlayableAsset, ITimelineClipAsset
```

シーケンスの時刻の 1 区間を、どの [PoseBake](./pose-bake.md) のどのチャンネルで動かすかを持つ Timeline の Clip です。[PoseBakeTrack](./pose-bake-track.md) と [LightBakeTrack](./light-bake-track.md) に置きます。

- Clip 自体はサンプルを持ちません。シーケンス全体で 1 つの `PoseBake` を指し、焼いたデータはシーケンスの時刻（Clip の開始の時刻 + Clip の中の経過時刻）で引きます。ショットごとにサンプル列を分けると、境目でサンプルが二重に必要になり、Clip を動かすたびに焼き直すことになるためです。
- Clip はブレンドもループもしません（`clipCaps` が `None`）。ショットの境目では切り替わります。

再生の規則は [Sequencer と Pose Bake](../../../../02_UserGuide/sequencer.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=pose-bake-clip" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=pose-bake-clip)

## Inspector の項目

- **Bake** (`m_Bake`、`Omni.Logical.PoseBake`)  
  この Clip が参照する `PoseBake` です。未設定なら、Track は書かずに `MissingAsset` を報告します。代わりの姿勢を決めるのは、演出を動かす利用者の側です。
- **Channel Target Path** (`m_ChannelTargetPath`、`string`、既定値 `""`)  
  動かすチャンネルの識別子です（`"Camera"`、`"KeyLight"` など）。空なら Track の Channel Target Path を使います。

## プロパティ

### Bake

```csharp
public Omni.Logical.PoseBake Bake { get; set; }
```

参照する `PoseBake` を取得・設定します。

### ChannelTargetPath

```csharp
public string ChannelTargetPath { get; set; }
```

動かすチャンネルの識別子を取得・設定します。

### ClipStart

```csharp
public double ClipStart { get; set; }
```

この Clip がシーケンスの上で始まる時刻（秒）です。Track がミキサーを作るたびに書きます。シリアライズしないので、Clip をドラッグしても焼いたデータは無効になりません。

### clipCaps

```csharp
public ClipCaps clipCaps { get; }
```

Clip の機能です。常に `ClipCaps.None` を返し、ブレンドもループも許しません。2 つのショットのカメラの姿勢を混ぜた中間の姿勢には意味が無いためです。

## メソッド

### CreatePlayable

```csharp
public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
```

Timeline が Clip の Playable を作るときに呼びます。`Bake`、`ChannelTargetPath`、`ClipStart` を Playable に渡します。値を書くのは Track のミキサーです。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
