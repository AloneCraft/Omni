# 移民船ハルカ（出所）

- 元: `G:/Blender/AI/Claude/相対論的移民船Blenderモデリング`（ユーザーのモデル。生成スクリプトから作った。外部の素材を含まない）。
- 取り込んだもの: `game_export/RelativisticColonyShip.fbx`（SHA-256 `16b7911c6e0cbe98b4cb67744c878d81d2a08482530edd56fe52503e8001c76c`）と、PBR テクスチャ（BaseColor・Normal・ORM の 4 材質、パレットの BaseColor・ORM・Emission）。
- 置き場所: `Assets/Developer/Prototypes/Asteria/Ship/`。`export_report.json` と `README_GameEngine.md` はこのフォルダへ写した（三角形数・材質・クリップの記録）。
- 使い方: `Tools/Asteria/Bake Colony Ship`（または `-executeMethod Omni.Asteria.Editor.AsteriaShipBaker.Bake`）で、減速の姿勢に固定した LOD2・LOD1 を焼く。
- テクスチャの作り込み（2026-10-22）: `export_game_assets.py` の `panel_set`・`ice_set`（numpy で描く高さから法線・AO を作る）を改良した。面取りした厚みの違う板（4〜12 mm）、ボルト付きの奥まった点検口、機器の箱、微小隕石の凹み、縁の擦れ（曲率）・凹みの汚れ・船体に沿う筋、氷の割れの V 字と脇の盛り上がり。形（FBX）は変えていないので、Unity へは 4 材質のタイルの BaseColor・Normal・ORM（12 枚）だけを写した（FBX は上の SHA-256 のまま。パレットと噴射炎のグラデーションはバイト一致で変化なし）。作業前のスクリプト・`.blend`・`game_export` は `G:/Blender/AI/Claude/相対論的移民船Blenderモデリング_backup_20261022` にある。
- 材質の更新だけなら `Tools/Asteria/Update Colony Ship Materials`（メッシュを焼き直さず、開いている Scene に触れない）。タイルの 4 材質は `_ShipNormalMap` に法線マップを持つ（`AsteriaStructure` が接空間の法線として読む）。
