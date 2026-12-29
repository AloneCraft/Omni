---
id: "api.type.Omni.Logical.LightBakeTrack"
generated: true
description: "焼いた回転、光の強さ、色で Light を動かす Timeline の Track です。"
---
# LightBakeTrack

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.LightBakeTrack.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Timeline/Logical/LightBakeTrack.cs` |
| 継承・実装 | `TrackAsset` |
| 属性 | `[TrackClipType(typeof(Omni.Logical.PoseBakeClip))]` `[TrackBindingType(typeof(Light))]` `[TrackColor(0.94f, 0.82f, 0.36f)]` |

```csharp
public class LightBakeTrack : TrackAsset
```

焼いた回転、光の強さ、色で `Light` を動かす Timeline の Track です。bind する型は `Light`、置ける Clip は [PoseBakeClip](./pose-bake-clip.md) です。チャンネルは `LightRotation` の種類（[PoseBakeChannelKind](./pose-bake-channel-kind.md)）を使います。

毎フレーム、重みが一番大きい Clip の [PoseBake](./pose-bake.md) を確かめ、シーケンスの時刻で値を補間して、次を書きます。

- `Light` の Transform の回転（world の回転）。Logical の回転は、ここで初めて Unity の回転にします。
- 光の強さ。補間した値が 0 より大きいときだけ書きます。
- 色。

位置は書きません。Directional Light の陰影は向きだけで決まるためです。使えないときは何も書かず、理由を [BakePlaybackController](./bake-playback-controller.md) に報告します。ミキサーを作る `CreateMixerPlayable` は protected の virtual で、派生のミキサーを使うときに override します。

再生の規則は [Sequencer と Pose Bake](../../../../02_UserGuide/sequencer.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=light-bake-track" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=light-bake-track)

## Inspector の項目

- **Channel Target Path** (`m_ChannelTargetPath`、`string`、既定値 `""`)  
  この Track が動かすチャンネルの識別子です（`"KeyLight"` など）。Clip の Channel Target Path が空のときに使います。

## プロパティ

### ChannelTargetPath

```csharp
public string ChannelTargetPath { get; set; }
```

この Track が動かすチャンネルの識別子を取得・設定します。設定した値は、次にミキサーを作ったときから使います。

## メソッド

### CreateTrackMixer

```csharp
public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
```

Timeline がグラフを作るときに呼びます。各 Clip に、シーケンスの上の開始の時刻（`PoseBakeClip.ClipStart`）を書いてから、ミキサーを作ります。ミキサーには Track の識別子と、Director の GameObject の `BakePlaybackController`（あれば）を渡します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
