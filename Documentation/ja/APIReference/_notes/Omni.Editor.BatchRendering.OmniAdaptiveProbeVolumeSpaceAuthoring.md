---
description: "表示 Root に、URP の APV(Adaptive Probe Volume)の worldOffset と Light Probe 空間の設定を一度に構成する Editor 用の静的クラスです。"
---
`OmniAdaptiveProbeVolumeSpaceAuthoring` は、URP の APV(Adaptive Probe Volume)の worldOffset と、同じ表示 Root の Light Probe 空間の設定を、まとめて構成する Editor 専用の静的クラスです。URP の APV の offset で表せる、有限の平行移動だけを受け付けます。

- Scene の保存は行いません。Editor のメインスレッドで呼びます。
- Light Probe の設定は [OmniLightProbeSpaceAuthoring](api:Omni.Editor.BatchRendering.OmniLightProbeSpaceAuthoring) に任せます。使い方は [Light Probe](doc:guide.light-probes) を見てください。

<!-- members -->

### TryEnsureContract

旧来の Light Probe と APV が共有する表示 Root に、設定を構成します。専用の Volume を全体(global)・重み 1・ブレンド距離 0・専用の priority(ほかの Volume の override より後に適用される値) にそろえ、Light Probe 空間も一緒に構成します。構成できたら `true` です。Scene は変更ありの状態になりますが、保存はしません。`recordUndo` が `true` なら、全体を 1 回の Undo にまとめます。次のときは `false` を返し、`reason` に理由を入れます。表示 Root が `null`、アセットか読み込み前の Scene かプレビュー Scene、表示 Root が無効、ベイク Root が別の Scene、表示 Root とベイク Root の回転・scale が合わない、ロード済みの Scene に別の有効な APV 空間がある(APV の worldOffset は Camera ごとに 1 つ)、表示 Root に既存の Volume がある、などです。
