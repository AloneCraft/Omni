---
description: "表示 Root に、Light Probe 空間の設定を一度に構成する Editor 用の静的クラスです。"
---
`OmniLightProbeSpaceAuthoring` は、表示 Root(物理のベイク空間と表示空間を対応付ける GameObject)に、Light Probe 空間の設定を構成する、Editor 専用の静的クラスです。`OmniLightProbeSpaceRequirement` と `OmniLightProbeSpace` を同じ GameObject に足して設定をそろえます。

- Scene の保存や BRG の作り直しの要求は行いません。変更は Space 自身の変更通知に任せます。
- Editor のメインスレッドで呼びます。Light Probe の使い方は [Light Probe](doc:guide.light-probes) を見てください。

<!-- members -->

### TryEnsureContract

`displayRoot` に `OmniLightProbeSpaceRequirement` と `OmniLightProbeSpace` を足し、ベイクした空間の Root(`expectedBakedSpaceRoot`)をそろえます。`expectedBakedSpaceRoot` は、Unity のワールド原点で焼いたときは `null` にします。`recordUndo` は、確認付きの Editor 操作では `true`、生成器では `false` にします。構成できたら `true` です。Scene に保存すべき変更をしたときは `changed` が `true` になり、Scene が変更ありの状態になります(保存はしません)。構成できないときは `false` を返し、`reason` に理由を入れます。表示 Root が `null`、アセットや読み込み前の Scene、プレビュー Scene、ベイク Root が別の Scene、有限の空間へ変換できない場合などです。
