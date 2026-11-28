---
description: "プロジェクトに記録する描画方式(未設定、標準、対数)を表す列挙型です。"
---
`RenderingMode` は、Omni Manager の切り替えで選んだ描画方式を、プロジェクトに記録するときの値です。[OmniRenderingModeSettings](api:Omni.Editor.Manager.OmniRenderingModeSettings) が `ProjectSettings/Omni/RenderingMode.json` に保存します。

対数を記録すると、Scene を開いたとき、Play を始めたとき、Player Build のときに、Camera へ RadialCamera を付け直します。標準は、保存済みの Scene の RadialCamera を自動では外しません。

<!-- members -->

### Unset

描画方式がまだ記録されていない状態です。何も自動では行いません。

### Standard

標準(Unity の描画)を選んだことを記録した状態です。保存済みの Scene を壊さないため、RadialCamera は自動では外しません。

### Logarithmic

対数(Radial)を選んだことを記録した状態です。Scene を開いたとき、Play を始めたとき、Player Build のときに、RadialCamera を自動で付け直します。
