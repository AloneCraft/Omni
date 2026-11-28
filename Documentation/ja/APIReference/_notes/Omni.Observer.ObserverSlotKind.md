---
description: "観察の枠が、周回する枠か、角度を固定した枠かを表します。"
---
観察の枠（[RadialObserverSlot](api:Omni.Observer.RadialObserverSlot)）が、周回する枠か、角度を固定した枠かを表します。

<!-- members -->

### Orbit

周回の枠です。自動で周回し、枠の内側の右ドラッグで回し、ホイールで拡大・縮小します。操作をやめて一定の時間がたつと周回に戻ります（[RadialObserverOrbit](api:Omni.Observer.RadialObserverOrbit)）。

### Fixed

固定の枠です。枠の `Yaw` と `Pitch` の角度から見ます。
