---
id: "api.type.Omni.Logical.PoseBakeTrack"
generated: true
description: "焼いた Logical の姿勢で Omni.Logical.Transform を動かす Timeline の Track です。"
---
# PoseBakeTrack

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.PoseBakeTrack.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Timeline/Logical/PoseBakeTrack.cs` |
| 継承・実装 | `TrackAsset` |
| 属性 | `[TrackClipType(typeof(Omni.Logical.PoseBakeClip))]` `[TrackBindingType(typeof(Omni.Logical.Transform))]` `[TrackColor(0.32f, 0.62f, 0.86f)]` |

```csharp
public class PoseBakeTrack : TrackAsset
```

焼いた Logical の姿勢で [Omni.Logical.Transform](../components/logical-transform.md) を動かす Timeline の Track です。bind する型は `Omni.Logical.Transform`、置ける Clip は [PoseBakeClip](./pose-bake-clip.md) です。

毎フレーム、重みが一番大きい Clip の [PoseBake](./pose-bake.md) を確かめ、シーケンスの時刻で位置と回転を補間して、`LocalPosition` と `LocalRotation` に書き、Unity の Transform へ同期します。使えないときは何も書かず、理由を [BakePlaybackController](./bake-playback-controller.md) に報告します。

- Unity の Transform を直接書く Timeline の Animation Track は使えません。Logical Transform が Transform の唯一の書き手であるという約束を壊し、大きな座標では姿勢が `float` に丸められて Logical の値と食い違うためです。
- 標準の `PoseBakeTrack` は、ミキサー（`PoseBakeMixerBehaviour`）の `Camera` を設定しません。そのため、焼いた画角とクリップの範囲はカメラに書かず、姿勢だけを書きます。
- ミキサーを作る `CreateMixerPlayable` は protected の virtual です。Profiler のマーカーを足すなど、派生のミキサーを使うときに override します。

再生の規則は [Sequencer と Pose Bake](../../../../02_UserGuide/sequencer.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=pose-bake-track" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=pose-bake-track)

## Inspector の項目

- **Channel Target Path** (`m_ChannelTargetPath`、`string`、既定値 `""`)  
  この Track が動かすチャンネルの識別子です。Clip の Channel Target Path が空のときに使います。Clip にも Track にも識別子が無いと、空の識別子のチャンネルを探します。

## プロパティ

### ChannelTargetPath

```csharp
public string ChannelTargetPath { get; set; }
```

この Track が動かすチャンネルの識別子を取得・設定します。設定した値は、次にミキサーを作ったときから使います。

## 静的メソッド

### TrySamplePose

```csharp
public static bool TrySamplePose(TimelineAsset timeline, string channelPath, double seconds, string expectedSceneGuid, string expectedSourceGuid, string expectedContentHash, out Omni.Logical.Position3 position, out Omni.Logical.Quaternion rotation, out Omni.Logical.PoseBakeRejection rejection)
```

Timeline の時刻 `seconds` に、チャンネル `channelPath` が持つ姿勢を、焼いたデータから読みます。再生と同じ時刻の対応で読みます。その時刻に有効な焼いた Clip がない、焼いたデータの検証に失敗した、チャンネルがない、補間できない、のいずれかのときは `false` を返し、理由を `rejection` に入れます。成功したときは `position` と `rotation` に Logical の値を入れます。Play の外からも使えます。

## メソッド

### GatherProperties

```csharp
public override void GatherProperties(PlayableDirector director, IPropertyCollector driver)
```

Timeline のプレビュー(スクラブ)で書き換える Logical Transform と、それが書く Unity の Transform を登録します。プレビューを終えると元の値に戻り、Scene も「変更あり」になりません。Timeline が呼ぶので、直接呼ぶ必要はありません。

### CreateTrackMixer

```csharp
public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
```

Timeline がグラフを作るときに呼びます。各 Clip に、シーケンスの上の開始の時刻（`PoseBakeClip.ClipStart`）を書いてから、ミキサーを作ります。ミキサーには Track の識別子と、Director の GameObject の `BakePlaybackController`（あれば）を渡します。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
