# 移民船ハルカ（出所）

- 元: `G:/Blender/AI/Claude/相対論的移民船Blenderモデリング`（ユーザーのモデル。生成スクリプトから作った。外部の素材を含まない）。
- 取り込んだもの: `game_export/RelativisticColonyShip.fbx`（SHA-256 `16b7911c6e0cbe98b4cb67744c878d81d2a08482530edd56fe52503e8001c76c`）と、PBR テクスチャ（BaseColor・Normal・ORM の 4 材質、パレットの BaseColor・ORM・Emission）。
- 置き場所: `Assets/Omni/Development/Asteria/Ship/`。`export_report.json` と `README_GameEngine.md` はこのフォルダへ写した（三角形数・材質・クリップの記録）。
- 使い方: `Tools/Asteria/Bake Colony Ship`（または `-executeMethod Omni.Asteria.Editor.AsteriaShipBaker.Bake`）で、減速の姿勢に固定した LOD2・LOD1 を焼く。
