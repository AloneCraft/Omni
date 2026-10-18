# Virtual Geometry（Experimental）

実行時に cluster を生成して GPU で cull・描画する経路（Virtualized Geometry、VG）と、惑星の Cell（cube-sphere の四分木）の選択・Logical 精度の配置です。
配布予定の Experimental で、API と動作環境は保証しません（`Docs/Architecture.md`）。元のリポジトリ（`G:\Unity\6.6\VirtualGeometry`）から必要な部分を移植しています。

## 構成

- `Runtime/`（`Omni.Experimental.VirtualGeometry.Runtime`）
  - `Rendering/`: 描画 Feature（`VirtualGeometryRenderFeature`）、cluster の供給元の基底（`VirtualGeometryClusterSource`）、材質の判定
  - `World/`: Cell の選択（`PlanetCellSelector`）、Cell の中心の Logical 精度の値（`PlanetCellFrame`）、Layer の基底（`PlanetLayerSource`）、平面の地形（`PlanarTerrainSource`）
  - `Omni/`: Omni の Logical 座標への配置と Radial の cull（`OmniPlanetPlacement`、`OmniRadialCull`）
  - `Resources/`: compute と HLSL（`Resources.Load` で読む）
- `Runtime/VirtualObject/`（`Omni.VirtualObject`）: Virtual Object。画面上の大きさ（画素）で表現の段を選ぶ選択器（`VirtualObjectSelector`、ヒステリシスと準備待ち）と、段の切替役（`VirtualObjectController`、新しい表現を先に出して古い表現を後で外す・失敗は Fail Closed）。表現は `IVirtualRepresentation` で、汎用のものを持つ: `GameObjectRepresentation`（Prefab を非同期に生成して SetActive）、`VfxRepresentation`（VisualEffect の再生・停止）、`ProceduralMeshRepresentation`（関数が少しずつ作るメッシュ。1 回の三角形の予算と全体の上限つき）、`ScriptRepresentation`（Behaviour の有効化）、`VgCellRepresentation`（VG の地形 R1 を `IPlanetCellResidency` で包む。`IsReady` = 必要な Cell が常駐、描くのは VG 自身）。Scene で組むには `VirtualObjectBehaviour`（段のリスト・Logical の距離から求めた画素・毎フレームの Tick）。Asteria のデモ（`Docs/Plans/AsteriaVirtualObject.md`）で作り、2026-10-15 に VG へ移した。VG の `PlanetCellSelector` との統合（同じ画面誤差の式）は未。 検証 Scene は `Development/VirtualGeometry/Demo/VirtualObjectLadder.unity`（`Docs/Plans/AsteriaVirtualObject.md` の「VirtualObjectLadder」）。
- `Shaders/`: VG の pass の頂点入力（`VirtualGeometryVertexInput.hlsl`）、間接描画と cull の共通部
- `Editor/`（`Omni.Experimental.VirtualGeometry.Editor`）: `.vgshader`（元の shader に VG の pass を足した shader）の変換、Renderer への Feature の追加

デモ（`ScaleComparison`、`MoonContactPrecision`、`PlanePrecision`）、その Editor の確認、テストは `Assets/Omni/Development/VirtualGeometry/` にあります。VFX の表現のため、Runtime は `Unity.VisualEffectGraph.Runtime` を参照します。

## 動作の条件（現在）

- 描画は Windows の DX12 と WebGPU。WebGPU は pool と描画 slot を storage buffer の binding の上限 128 MiB に収め（pool は約 900 slot まで）、cull compute が束ねる buffer 9 本に足りない環境では理由を出して描かない。EarthToMoon の月（Mobile High、Chrome/WebGPU、2026-10-15）で、地表のショット S8 が合格（L22・371 Cell・コンソールのエラー 0 件）。
- URP の Forward / Forward+、Depth Priming 無効、MSAA なし、互換を示していない Renderer Feature なし。満たさないときは描かずに止まり、理由は `VirtualGeometryClusterSource.UnsupportedReason` に入る（Console には出ない）。

## 既知の限界

- 配布の書き出し（`OmniDistributionPackageBuilder`）は、まだ Experimental の VG を収録しない。VG を参照するデモの書き出しは、収録の規則を足すまで失敗する。
- `.vgshader` の VG の頂点入力の include は、`VirtualGeometryVertexInput.hlsl` の GUID から求める（置き場所が変わっても取り込み直せば直る）。compute と HLSL の include は `Assets/Omni/Experimental/VirtualGeometry/...` の決め打ち。
- namespace は移植元のまま（`VirtualizedGeometry`、`VirtualGeometry.World`、`VirtualGeometry.Omni`）。
