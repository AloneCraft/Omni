---
description: "対数への切り替えの対象から、Camera を外す目印の Component です。"
---
`RadialSwitchExcludedCamera` は、Camera(と子の Camera)を、対数描画への切り替えの対象から外す目印です。付けた Camera には [RadialCamera](api:Omni.RadialCamera) が付かず、標準の Unity のまま描きます。

- Inspector の **Add Component** で、**Omni > Radial Switch Excluded Camera** から足します。1 つの GameObject に 1 つだけ付けられます。
- 標準の Unity と Omni を同じ Scene で並べて比べる検証 Scene などで使います。切り替えの流れは [標準描画と対数描画を切り替える](doc:quickstart.switch-to-radial) を見てください。
- 設定する項目はありません。付いているかどうかだけが意味を持ちます。

<!-- members -->
