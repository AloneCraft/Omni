# Virtual Geometry（Experimental）

GPU で cull・描画する Virtualized Geometry（VG）です。入口は 2 つあります。
- **ビルド済みメッシュ**（`Runtime/Mesh/`、`Editor/Mesh/`）: 高ポリゴンのモデルを Model Importer の「Virtual Geometry」で cluster の DAG へ変換し（`.vgpage`）、`VirtualGeometryRenderer` が GPU で LOD を選んで描く。
- **実行時に生成する cluster**（`Runtime/Rendering/`、`Runtime/World/`）: 惑星の Cell（cube-sphere の四分木）や平面の地形を、実行時に cluster にして描く。Logical 精度の配置。
配布予定の Experimental で、API と動作環境は保証しません（`Docs/Architecture.md`）。元のリポジトリ（`G:\Unity\6.6\VirtualGeometry`）から必要な部分を移植しています。

## 構成

- `Runtime/`（`Omni.Experimental.VirtualGeometry.Runtime`）
  - `Rendering/`: 描画 Feature（`VirtualGeometryRenderFeature`）、Cell ごとに頂点を持つ地形の pool と生成の基底（`VirtualGeometryClusterSource`。描画はしない）、材質の判定
  - `World/`: Cell の選択（`PlanetCellSelector`）、Cell の中心の Logical 精度の値（`PlanetCellFrame`）、Layer の基底（`PlanetLayerSource`）、平面の地形（`PlanarTerrainSource`。選んだ Cell を共有の単位格子 `PlanarGridPage` の instance としてメッシュ経路で描く。高さは持たない。高さのある平面は未実装）。球・高さのある地形（`PlanetHeightTerrainSource`、基底 `PlanetLayerSource`）は、CPU 生成の頂点と cluster の bounds を Layer の pool へ書き、選んだ Cell を同じ単位格子の page の instance（頂点は pool の `VertexBase` から、bounds は Cell ごとの表）としてメッシュ経路で描く（`PlanetCellDrawSet`）。旧経路（`VirtualGeometryClusterCull.compute`、cluster pool）は無い
  - `Omni/`: Omni の Logical 座標への配置と Radial の cull（`OmniPlanetPlacement`、`OmniRadialCull`）
  - `Resources/`: compute と HLSL（`Resources.Load` で読む）
- `Runtime/VirtualObject/`（`Omni.VirtualObject`）: Virtual Object。画面上の大きさ（画素）で表現の段を選ぶ選択器（`VirtualObjectSelector`、ヒステリシスと準備待ち）と、段の切替役（`VirtualObjectController`、新しい表現を先に出して古い表現を後で外す・失敗は Fail Closed）。表現は `IVirtualRepresentation` で、汎用のものを持つ: `GameObjectRepresentation`（Prefab を非同期に生成して SetActive）、`VfxRepresentation`（VisualEffect の再生・停止）、`ProceduralMeshRepresentation`（関数が少しずつ作るメッシュ。1 回の三角形の予算と全体の上限つき）、`ScriptRepresentation`（Behaviour の有効化）、`VgCellRepresentation`（VG の地形 R1 を `IPlanetCellResidency` で包む。`IsReady` = 必要な Cell が常駐、描くのは VG 自身）。Scene で組むには `VirtualObjectBehaviour`（段のリスト・Logical の距離から求めた画素・毎フレームの Tick）。Asteria のデモ（`Docs/Plans/AsteriaVirtualObject.md`）で作り、2026-10-15 に VG へ移した。VG の `PlanetCellSelector` との統合（同じ画面誤差の式）は未。 検証 Scene は `Development/VirtualGeometry/Demo/VirtualObjectLadder.unity`（`Docs/Plans/AsteriaVirtualObject.md` の「VirtualObjectLadder」）。
- `Streaming/`（`Omni.Experimental.VirtualGeometry.Streaming`）: ストリーミング（`Omni.Streaming`、`Docs/Plans/StreamingRuntime.md`）との接続。Cell の格子の高さの形式（`CellHeightGrid`、`CellHeightGridCodec`）、届いた高さを VG へ渡す供給元（`StreamedCellHeightSource`、`StreamedPlanetHeightProvider`、`StreamedTerrainConnector`）、高さを pack へ焼く処理（`CellHeightPackBaker`）。VG の中核（Runtime）は `Omni.Streaming` に依存しない
- `Shaders/`: VG の pass の頂点入力（`VirtualGeometryVertexInput.hlsl`）、間接描画と cull の共通部
- `Editor/`（`Omni.Experimental.VirtualGeometry.Editor`）: `.vgshader`（元の shader に VG の pass を足した shader）の変換、Renderer への Feature の追加

デモ（`ScaleComparison`、`MoonContactPrecision`、`PlanePrecision`）、その Editor の確認、テストは `Assets/Omni/Development/VirtualGeometry/` にあります。VFX の表現のため、Runtime は `Unity.VisualEffectGraph.Runtime` を参照します。

## ビルド済みメッシュの経路

- **変換**（`VirtualGeometryBuilder`）: 三角形の重心を再帰的に二分割して 128 個ずつの cluster にし(BuilderVersion 13)、隣り合う cluster（頂点を共有する数が多い順に 8 個まで）を group にして、group の外周を固定して簡略化する（meshoptimizer の `simplifyWithAttributes`）。出力を新しい cluster に切り、次の段では束ね直す。前の段の外周は次の段で group の内側になるので、粗い段でも三角形が減る（300 万三角形で 23 段）。group の出力 cluster は次の段の別々の group へ入る DAG。`VirtualGeometryHierarchyNode` が group、`VirtualGeometryCluster.Parent` が消費者の group、`ChildStart` が生産者の group。誤差と球は、入力の group より単調に大きく、入力の球を含む（読み込み時に検証）。
- **形式**: 単一 page は v3、streaming は v4（group の入力 link を含む）。page は group 1 つで、最粗の group（root）は pinned の page 0。
- **選択**（`VirtualGeometrySelect.compute`）: `RefineGroups`（細分化の決め方は `VirtualGeometryRenderFeature.RefineMode`。既定の `IndependentWithHysteresis` は group ごとに独立に `refine = 画面誤差が閾値超 ∧ ready`、ready = 入力の page がすべて常駐 ∧ 消費者がすべて ready（CPU が常駐から求める）で、全 group を 1 回の dispatch で決める。`Chained` は最粗の段から 1 段ずつ `refine = 到達 ∧ 画面誤差が閾値超 ∧ 入力の page がすべて常駐`、到達 = 出力の消費者がすべて refine 済み。変換器が親の誤差を子の 1.25 倍以上にした asset では両者は同じ cut になり、古い asset は常に `Chained`。ヒステリシスは前フレームの状態の 2 bit）、`SelectClusters`（消費者が refine ∧ 生産者が refine でない cluster を cull して数える）、`ScanRows`・`AssignOutputs`・`FinalizeRows`（material と instance ごとの index の数から、共有の可視 index buffer へ領域を詰めて割り当てる。容量を超えた cluster は描かず数える）、`CopyIndices`（cluster ごとに可視 index をコピー）。CPU 参照 `VirtualGeometryCpuReferenceSelector` が 3 つの決め方とも同じ規則を持ち、閉包・重なりなし・穴なし、既定の決め方と `Chained` が同じ cut になることを試験される。
- **instance のまとめ**（`VirtualGeometrySelectionBatch`）: 同じ page を同じ camera から描く instance は 1 つの batch を共有し、階層選択は全 instance を 1 回の dispatch（y または z が slot）で処理する。instance ごとの視点の値（行列・視錐台・誤差の閾値・遮蔽の可否・debug 表示）は 272 byte の表（`VirtualGeometryInstanceData`）で渡す。状態（細分化・見え方・出力位置・統計・引数の行）は slot ごとに並ぶ。streaming の要求と touch は page で共有する（最大を取る）。可視 index は instance ごとに全体の容量を持たず、共有の 1 buffer（上限 16M index、1 instance なら全 index）に詰める。以前は instance ごとの記録が約 85 µs で、64 instance で RenderGraph の記録が 5.5 ms、可視 index が instance ごとに全 leaf 分（100 万三角形で 12 MB）あった。
- **描画**: `VirtualGeometryRenderFeature` の forward の段だけ（material ごとの `DrawProceduralIndirect`）。Depth Priming と ForcePrepass のときは Proxy へ戻す。**遮蔽は 2 パス**: 直前の描画で見えていた cluster は、遮蔽判定なしで 1 パス目に描く。それ以外の見える候補は 2 パス目へ回し、1 パス目の描画を含む今フレームの深度から作った HZB で判定して、見えるものだけを描く（`BeginDeferred`、`SelectDeferred`、material ごとの引数 2 行）。2 パス目に、1 パス目の cluster の「見えているか」も更新する（次のフレームの入力）。このため非 VG の遮蔽物だけでなく、VG 同士・自己遮蔽（球の裏側など）も効く。Radial など配置の差し込み口が遮蔽を許さない instance は 1 パスだけ。HZB は 2 の冪へ切り上げて作るので、画面外の余白は「最も手前」にする（最遠にすると、画面の端の cluster が遮蔽されない）。
- **streaming**（`VirtualGeometryStreamingController`）: GPU feedback で page を要求し、pool に載せる。状態ごとの件数と作業のある page の集合を保つので、毎フレームの費用は page の数に比例しない。
- **計測**: `Assets/Omni/Development/VirtualGeometry/README.md` の「メッシュ計測台」。

## 高さのストリーミング（Cell の高さを外から受け取る）

- `PlanetHeightTerrainSource.CellHeights`（`IPlanetCellHeightSource`）を設定すると、Cell の格子の高さ（外周 1 周を含む 67×67、`PlanetCellMeshBuilder.RingSide`²）を、高さの供給元（`IPlanetHeightProvider`）を各点でサンプルする代わりに、外から受け取って頂点を作る（`PlanetCellMeshBuilder.BuildFromHeights`）。同じ高さを渡せば `Build` と bit 単位で一致する（`PlanetCellMeshBuilderHeightsTests`）。
- 供給元は Cell ごとに `Ready`（高さを書いた）/ `Pending`（まだ届かない。選択は親の Cell を描き続ける）/ `Unavailable`（届かない。偽の高さで埋めず作らない）/ `NotProvided`（持たない。従来どおり `Heights` から作る）を返す。接地（`TryBuildContactTerrain`）も同じ高さを使う。
- 焼いた階層より深い Cell は、`StreamedCellHeightSource` が祖先の格子を確保（pin）して `NotProvided` を返し、`StreamedPlanetHeightProvider`（確保した格子の双一次補間）を基にした増幅（`PlanetAmplifiedHeightProvider`）が作る。
- 高さを焼く側は `PlanetCellMeshBuilder.GridDirections` で、実行時と同じ格子点の方向を得る。
- 供給元の組み立て（どこから取るか）は利用者（デモのプロファイル）の責務。例: `Assets/Omni/Demos/Moon`（`Docs/Plans/MoonDesign.md`）。

## 動作の条件（現在）

- 描画は Windows の DX12 と WebGPU。WebGPU は pool と描画 slot を storage buffer の binding の上限 128 MiB に収め（pool は約 900 slot まで）、階層選択の compute が 1 kernel で束ねる buffer 12 本に足りない環境では理由を出して描かない。EarthToMoon の月（Mobile High、Chrome/WebGPU、2026-10-15）で、地表のショット S8 が合格（L22・371 Cell・コンソールのエラー 0 件）。
- URP の Forward / Forward+、MSAA なし、互換を示していない Renderer Feature なし。ビルド済み mesh は Depth Priming 無効(prepass を使う構成では Proxy へ戻す)。地形(平面・球)は先行 depth・normals の段でも VG の深度の pass で描くので、Depth Priming でも描ける。満たさないときは描かずに止まり、理由は `VirtualGeometryClusterSource.UnsupportedReason` に入る（Console には出ない）。

## 既知の限界

- ビルド済みメッシュの経路: 半透明・SkinnedMesh・MSAA・XR・Deferred は非対応。主光源（Directional）の影は VG 自身の cluster で落とす（`VirtualGeometryRenderer.UseVirtualShadows`。cascade ごとに光の視錐台で階層を選び、VG の ShadowCaster pass を影の texture へ描く。LOD は主画面と同じ camera 基準）。追加光源（Spot、Point）の影は Proxy（最粗の group の出力）で落とすので粗い。影の選択は常駐 page だけで cut を決め、要求は出さない（ただし page table の offset は要るので Streaming は有効のまま、要求の枠だけ 0）。Radial（対数描画）では HZB による遮蔽を使わない。頂点は GPU へ上げるときに 32B から 20B へ圧縮する（位置は asset 全体の境界の中で 21bit ずつ、法線は八面体 16bit ずつ、UV は float。ディスクの形式は 32B のまま）。簡略化は元の頂点を選ぶだけなので、頂点を 1 回量子化すれば段の境目で割れない。streaming の pool は asset ごと（共通 pool ではないが、全 asset を合わせた GPU geometry の上限 `VirtualGeometryGpuBudget`（既定: Windows 1 GiB、WebGL 256 MiB）の残りで pool の大きさを抑え、root の page にも足りなければ作らず Proxy へ退避する）。page の読み込みは、Windows では `File`、Web では HTTP の Range 要求（`VirtualGeometryWebPageStore`）。

- 配布の書き出し（`OmniDistributionPackageBuilder`）は、まだ Experimental の VG を収録しない。VG を参照するデモの書き出しは、収録の規則を足すまで失敗する。
- `.vgshader` の VG の頂点入力の include は、`VirtualGeometryVertexInput.hlsl` の GUID から求める（置き場所が変わっても取り込み直せば直る）。compute と HLSL の include は `Assets/Omni/Experimental/VirtualGeometry/...` の決め打ち。
- namespace は移植元のまま（`VirtualizedGeometry`、`VirtualGeometry.World`、`VirtualGeometry.Omni`）。
