---
description: "焼いた Logical の姿勢で Omni.Logical.Transform を動かす Timeline の Track です。"
---
焼いた Logical の姿勢で [Omni.Logical.Transform](api:Omni.Logical.Transform) を動かす Timeline の Track です。bind する型は `Omni.Logical.Transform`、置ける Clip は [PoseBakeClip](api:Omni.Logical.PoseBakeClip) です。

毎フレーム、重みが一番大きい Clip の [PoseBake](api:Omni.Logical.PoseBake) を確かめ、シーケンスの時刻で位置と回転を補間して、`LocalPosition` と `LocalRotation` に書き、Unity の Transform へ同期します。使えないときは何も書かず、理由を [BakePlaybackController](api:Omni.Logical.BakePlaybackController) に報告します。

- Unity の Transform を直接書く Timeline の Animation Track は使えません。Logical Transform が Transform の唯一の書き手であるという約束を壊し、大きな座標では姿勢が `float` に丸められて Logical の値と食い違うためです。
- 標準の `PoseBakeTrack` は、ミキサー（`PoseBakeMixerBehaviour`）の `Camera` を設定しません。そのため、焼いた画角とクリップの範囲はカメラに書かず、姿勢だけを書きます。
- ミキサーを作る `CreateMixerPlayable` は protected の virtual です。Profiler のマーカーを足すなど、派生のミキサーを使うときに override します。

再生の規則は [Sequencer と Pose Bake](doc:guide.sequencer) を見てください。

<!-- members -->

### m_ChannelTargetPath

この Track が動かすチャンネルの識別子です。Clip の Channel Target Path が空のときに使います。Clip にも Track にも識別子が無いと、空の識別子のチャンネルを探します。

### ChannelTargetPath

この Track が動かすチャンネルの識別子を取得・設定します。設定した値は、次にミキサーを作ったときから使います。

### CreateTrackMixer

Timeline がグラフを作るときに呼びます。各 Clip に、シーケンスの上の開始の時刻（`PoseBakeClip.ClipStart`）を書いてから、ミキサーを作ります。ミキサーには Track の識別子と、Director の GameObject の `BakePlaybackController`（あれば）を渡します。

### GatherProperties

Timeline のプレビュー(スクラブ)で書き換える Logical Transform と、それが書く Unity の Transform を登録します。プレビューを終えると元の値に戻り、Scene も「変更あり」になりません。Timeline が呼ぶので、直接呼ぶ必要はありません。

### TrySamplePose

Timeline の時刻 `seconds` に、チャンネル `channelPath` が持つ姿勢を、焼いたデータから読みます。再生と同じ時刻の対応で読みます。その時刻に有効な焼いた Clip がない、焼いたデータの検証に失敗した、チャンネルがない、補間できない、のいずれかのときは `false` を返し、理由を `rejection` に入れます。成功したときは `position` と `rotation` に Logical の値を入れます。Play の外からも使えます。
