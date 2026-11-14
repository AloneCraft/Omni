# Virtual Geometry

GPU で cull・描画する Virtualized Geometry（VG）です。入口は 2 つあります。
- **ビルド済みメッシュ**（`Runtime/Mesh/`、`Editor/Mesh/`）: 高ポリゴンのモデルを Model Importer の「Virtual Geometry」で cluster の DAG へ変換し（`.vgpage`）、`VirtualGeometryRenderer` が GPU で LOD を選んで描く。
- **実行時に生成する cluster**（`Runtime/Rendering/`、`Runtime/World/`）: 惑星の Cell（cube-sphere の四分木）や平面の地形を、実行時に cluster にして描く。Logical 精度の配置。
Omni 0.1 の正式機能として本体（`com.omni.rendering`）に入っています（2026-11-14 に `Assets/Omni/Experimental` から移した）。**API は今後の名前の整理で変わることがあります**（名前空間・型名。計画は `Docs/Plans/VirtualGeometryArchitecture.md`）。もとは別のリポジトリの VirtualGeometry から必要な部分を移植したものです。ストリーミングの部品（`Omni.Streaming.*`）は本体の `Streaming/` にあります。

## 構成

地形のGPU生成と、slotの書込み所有権・非同期完了管理を生成入口へ接続しています。`PlanetHeightTerrainSource.GpuGenerationShader` の明示指定で、対応したN=8/16の入力をGPUで生成します。GPU書込み中のslotを再利用せず、pool/slot世代・要求番号・status・boundsが一致してからreadyを公開します。接地にはCPU生成を維持し、接地移動後の描画頂点とのbit一致も確認しました。零高さ・増幅層・画素陰影の分離は共通Runtimeで扱い、他の高さは `IPlanetGpuHeightInputSource` の係数契約で接続します。Streamingの可変格子haloと双三次補間のGPU係数も接続済みで、cube面を跨ぐ細かいCellはCPU生成を使います。既存EditorのD3D12でストリーミング試験は249成功、地形側World試験は561成功・失敗0・計測用1件スキップ。直近の全VG回帰は760成功・失敗0・計測用1件スキップで、追跡したソース/DLLの指紋は実行前後で同一でした。通常描画のGPU record/countと資源保持は明示指定で接続済みです。GPU全階層選択と、実デモの画像・性能・WebGPUの最終受入は未完了です。shader未指定とN=64はCPU生成で、デモの既定もCPUを維持します。材質変位・色tile・映像・性能・WebGPUの受入は残ります。詳細は `Docs/Plans/VirtualGeometryGpuHeightGeneration.md` を参照してください。

N=8/16の共有indexでは `PackedTerrain`（既定false）の混合poolも接続済みです。非接地12 Bと接地/CPUアンカー32 Bを同じword bufferに保存し、親morphも同じloaderで読みます。`ExactTerrainSlots` はroot6個を含む別枠で、保護から外れたslotを圧縮して再利用します。Nativeの追加15件が成功しました。GPU生成もbatch分の一時buffer→Pack→混合poolへ接続し、slot/世代/要求番号/metadataの確認後に公開します。圧縮GPU出力の追加10件（noise、streaming、接地bit一致、Rebuild、不正入力を含む）がNativeで成功しました。N8実シーンのCPU生成は観測枠で収束せず、実画質・動画・性能・WebGPUは未受入です。`Docs/Plans/VirtualGeometryPackedTerrain.md` を参照してください。

GPU選択用のresident/ready表は実Layerのslotへ差分接続しました。consumerごとのsnapshotを保持し、読取り中の退避を保護し、容量待ちの要求を残します。接地登録・CPU/GPU生成・再利用・Rebuild・callbackの寿命のNative8件が成功しました。`TryProbeGpuResidency` は照合入口です。`TryRefineGpuSelection` は実snapshotの誤差/視錐台/地平線判定・予算内の分割1回と実Layerへの子の要求まで接続し、Native11件を確認しました。自動描画cutの選択はまだCPUです。全階層の制御・優先度整列とRenderGraph統合は続きます（`Docs/Plans/VirtualGeometryGpuSelection.md`）。

GPU描画用の寿命管理は別段階として接続中です。共通のslot/世代/epoch表へ複数viewの使用frameを記録し、退避予約でreadyを0にします。同じ世代のgeometry差分でreadyを復活させず、旧世代・旧予約の取消を拒否するGPU試験を確認しました。pool再構築時の旧bufferも、生成と読取りの両方が完了するまで保持する契約を追加し、圧縮/従来poolで確認しました。実Layerの候補作成と、GPU承認後のCPU再検査・解放・取消も接続しました。使用/接地/親子関係が変われば解放せず、pool世代と予約番号の古い返答を拒否します。永続表の所有者と全camera後のdispatcherも実装し、実SRPのcamera終了後の提出、最後のworkまでの保持、終了時drainを対象試験で確認しました。通常RenderFeatureからこの所有者を使う配線と、view専用の描画資源の保持は未了です（`Docs/Plans/VirtualGeometryGpuSlotLifetime.md`）。

地形の geomorph は検証中です。`PlanetLayerSource.Geomorph` は既定 false で、親の常駐頂点へ位置と法線を連続的に寄せます。追加の GPU 頂点 buffer は使いません。接地 Cell は描画と接地の一致を保つため変形しません。Moon は残差の法線補償との調整が済むまで無効です。写真・動画による効果、変形後のカリング範囲、水密性、性能の受入は未完了なので、skirt は残しています。

増幅層の陰影には `PlanetNoiseShadingSource` と `Shaders/PlanetNoiseShading.hlsl` を追加しました。元の高さ・接地は保持し、細かな凹凸の法線を画素の地表上の大きさで評価します。Cell の階層を陰影の重みへ使わないことで、細部の切り替え線を減らします。対応する材質との組で使い、Forward / DepthNormals の両方を揃えます。最初の接続先は CosmicScale（デモ側では geomorph と画素の陰影を有効）。VG の他の Layer の既定や Moon デモは変更していません。CPU の高さ同一性と、Cell・面・親階層間の GPU 一致はテスト済みで、性能・画像・動画は引き続き検証中です。

- `Runtime/`（`Omni.VirtualGeometry.Runtime`）
  - `Rendering/`: 描画 Feature（`VirtualGeometryRenderFeature`）、Cell ごとに頂点を持つ地形の pool と生成の基底（`VirtualGeometryClusterSource`。描画はしない）、材質の判定
  - `World/`: Cell の選択（`PlanetCellSelector`）、選択の上限と描画の容量の対応（`PlanetCellDrawBudget`）、Cell の中心の Logical 精度の値（`PlanetCellFrame`）、Layer の基底（`PlanetLayerSource`）、平面の地形（`PlanarTerrainSource`。選んだ Cell を共有の単位格子 `PlanarGridPage` の instance としてメッシュ経路で描く。高さは持たない。高さのある平面は未実装）。球・高さのある地形（`PlanetHeightTerrainSource`、基底 `PlanetLayerSource`）は、CPU 生成の頂点と cluster の bounds を Layer の pool へ書き、選んだ Cell を同じ単位格子の page の instance（頂点は pool の `VertexBase` から、bounds は Cell ごとの表）としてメッシュ経路で描く（`PlanetCellDrawSet`）。旧経路（`VirtualGeometryClusterCull.compute`、cluster pool）は無い
  - `Omni/`: Omni の Logical 座標への配置と Radial の cull（`OmniPlanetPlacement`、`OmniRadialCull`）
  - `Resources/`: compute と HLSL（`Resources.Load` で読む）
- `Runtime/VirtualObject/`（`Omni.VirtualObject`）: Virtual Object。画面上の大きさ（画素）で表現の段を選ぶ選択器（`VirtualObjectSelector`、ヒステリシスと準備待ち）と、段の切替役（`VirtualObjectController`、新しい表現を先に出して古い表現を後で外す・失敗は Fail Closed）。表現は `IVirtualRepresentation` で、汎用のものを持つ: `GameObjectRepresentation`（Prefab を非同期に生成して SetActive）、`VfxRepresentation`（VisualEffect の再生・停止）、`ProceduralMeshRepresentation`（関数が少しずつ作るメッシュ。1 回の三角形の予算と全体の上限つき）、`ScriptRepresentation`（Behaviour の有効化）、`VgCellRepresentation`（VG の地形 R1 を `IPlanetCellResidency` で包む。`IsReady` = 必要な Cell が常駐、描くのは VG 自身）。Scene で組むには `VirtualObjectBehaviour`（段のリスト・Logical の距離から求めた画素・毎フレームの Tick）。Asteria のデモ（`Docs/Plans/AsteriaVirtualObject.md`）で作り、2026-10-15 に VG へ移した。VG の `PlanetCellSelector` との統合（同じ画面誤差の式）は未。 検証 Scene は `Development/VirtualGeometry/Demo/VirtualObjectLadder.unity`（`Docs/Plans/AsteriaVirtualObject.md` の「VirtualObjectLadder」）。
  - 誤差の定義: `PlanetLayerSource.ErrorMetric`(既定 `ProjectedArea` = E2。視線と地面の角を見込み、斜めに見る地面を粗くする。`QuadSize` = 従来)。設計と測定は `Docs/Plans/VirtualGeometryNaniteMigration.md`(Nanite 方式への移行の設計、段階 0〜1b 済み)。
- `Streaming/`（`Omni.VirtualGeometry.Streaming`）: ストリーミング（`Omni.Streaming`、`Docs/Plans/StreamingRuntime.md`）との接続。Cell の格子の高さの形式（`CellHeightGrid`、`CellHeightGridCodec`）、届いた高さを VG へ渡す供給元（`StreamedCellHeightSource`、`StreamedPlanetHeightProvider`、`StreamedTerrainConnector`）、高さを pack へ焼く処理（`CellHeightPackBaker`）。VG の中核（Runtime）は `Omni.Streaming` に依存しない
- `Shaders/`: VG の pass の頂点入力（`VirtualGeometryVertexInput.hlsl`）、間接描画と cull の共通部
- `Editor/`（`Omni.VirtualGeometry.Editor`）: `.vgshader`（元の shader に VG の pass を足した shader）の変換、Renderer への Feature の追加

デモ（`ScaleComparison`、`MoonContactPrecision`、`PlanePrecision`）、その Editor の確認、テストは `Assets/Omni/Development/VirtualGeometry/` にあります。VFX の表現のため、Runtime は `Unity.VisualEffectGraph.Runtime` を参照します。

## ビルド済みメッシュの経路

- **変換**（`VirtualGeometryBuilder`）: 三角形の重心を再帰的に二分割して 128 個ずつの cluster にし(BuilderVersion 13)、隣り合う cluster（頂点を共有する数が多い順に 8 個まで）を group にして、group の外周を固定して簡略化する（meshoptimizer の `simplifyWithAttributes`）。出力を新しい cluster に切り、次の段では束ね直す。前の段の外周は次の段で group の内側になるので、粗い段でも三角形が減る（300 万三角形で 23 段）。group の出力 cluster は次の段の別々の group へ入る DAG。`VirtualGeometryHierarchyNode` が group、`VirtualGeometryCluster.Parent` が消費者の group、`ChildStart` が生産者の group。誤差と球は、入力の group より単調に大きく、入力の球を含む（読み込み時に検証）。
- **形式**: 単一 page は v3、streaming は v6（group の入力 link を含む。page は cluster ごとの可変幅で、GPU の pool にも符号化したまま置く。v4 も読める）。page は group 1 つで、最粗の group（root）は pinned の page 0。
- **選択**（`VirtualGeometrySelect.compute`）: `RefineGroups`（細分化の決め方は `VirtualGeometryRenderFeature.RefineMode`。既定の `IndependentWithHysteresis` は group ごとに独立に `refine = 画面誤差が閾値超 ∧ ready`、ready = 入力の page がすべて常駐 ∧ 消費者がすべて ready（CPU が常駐から求める）で、全 group を 1 回の dispatch で決める。`Chained` は最粗の段から 1 段ずつ `refine = 到達 ∧ 画面誤差が閾値超 ∧ 入力の page がすべて常駐`、到達 = 出力の消費者がすべて refine 済み。変換器が親の誤差を子の 1.25 倍以上にした asset では両者は同じ cut になり、古い asset は常に `Chained`。ヒステリシスは前フレームの状態の 2 bit）、`SelectClusters`（消費者が refine ∧ 生産者が refine でない cluster を cull して数える）、`ScanRows`・`AssignOutputs`・`FinalizeRows`（material と instance ごとの index の数から、共有の可視 index buffer へ領域を詰めて割り当てる。容量を超えた cluster は描かず数える）、`CopyIndices`（cluster ごとに可視 index をコピー）。CPU 参照 `VirtualGeometryCpuReferenceSelector` が 3 つの決め方とも同じ規則を持ち、閉包・重なりなし・穴なし、既定の決め方と `Chained` が同じ cut になることを試験される。
- **instance のまとめ**（`VirtualGeometrySelectionBatch`）: 同じ page を同じ camera から描く instance は 1 つの batch を共有し、階層選択は全 instance を 1 回の dispatch（y または z が slot）で処理する。instance ごとの視点の値（行列・視錐台・誤差の閾値・遮蔽の可否・debug 表示）は 272 byte の表（`VirtualGeometryInstanceData`）で渡す。状態（細分化・見え方・出力位置・統計・引数の行）は slot ごとに並ぶ。streaming の要求と touch は page で共有する（最大を取る）。可視 index は instance ごとに全体の容量を持たず、共有の 1 buffer（既定 16M index、1 instance なら全 index。`VirtualGeometryGpuPage.VisibleIndexBudget` で page ごとに広げられる）に詰める。**容量を超えた cluster は黙って捨てられ、画面に穴が開く**（`AssignOutputs`、`_VGTotals[1]`）。惑星・平面の Cell は 1 Cell が 27,648 index なので、描く Cell の数の上限は容量と一緒に決める（`PlanetCellDrawBudget`、`Docs/VirtualGeometryUsage.md`）。以前は instance ごとの記録が約 85 µs で、64 instance で RenderGraph の記録が 5.5 ms、可視 index が instance ごとに全 leaf 分（100 万三角形で 12 MB）あった。
- **描画**: `VirtualGeometryRenderFeature` の forward の段だけ（material ごとの `DrawProceduralIndirect`）。Depth Priming と ForcePrepass のときは Proxy へ戻す。**遮蔽は 2 パス**: 直前の描画で見えていた cluster は、遮蔽判定なしで 1 パス目に描く。それ以外の見える候補は 2 パス目へ回し、1 パス目の描画を含む今フレームの深度から作った HZB で判定して、見えるものだけを描く（`BeginDeferred`、`SelectDeferred`、material ごとの引数 2 行）。2 パス目に、1 パス目の cluster の「見えているか」も更新する（次のフレームの入力）。このため非 VG の遮蔽物だけでなく、VG 同士・自己遮蔽（球の裏側など）も効く。Radial など配置の差し込み口が遮蔽を許さない instance は 1 パスだけ。HZB は 2 の冪へ切り上げて作るので、画面外の余白は「最も手前」にする（最遠にすると、画面の端の cluster が遮蔽されない）。
- **streaming**（`VirtualGeometryStreamingController`）: GPU feedback で page を要求し、pool に載せる。状態ごとの件数と作業のある page の集合を保つので、毎フレームの費用は page の数に比例しない。
- **計測**: `Assets/Omni/Development/VirtualGeometry/README.md` の「メッシュ計測台」。

## 高さのストリーミング（Cell の高さを外から受け取る）

クラスタ移行中のCPU生成経路は `PlanetHeightTerrainSource.GridQuads` で8/16/64を選べる（既定64）。64→8で同じ頂点間隔にするには最大LOD・接地LODを3段深くする。`PlanetLayerSource.IndexedTerrain` と `.vgshader` Importerの `IndexedTerrain` は共有index描画への明示的な切替で、どちらも既定OFF。材質プロパティをアンカー共通にできる `IPlanetAnchorPropertySource` の契約を満たす場合だけ接続する。Moonの材質・Sceneは調整まで従来経路を使う。既存Editorで追加ネイティブ28件が成功し、N=64の新旧画像を比較した段階であり、N=8の性能・容量、WebGPU、GPU選択・生成を受入済みとは扱わない。詳細は `Docs/Plans/VirtualGeometryIndexedTerrain.md`。

- `PlanetHeightTerrainSource.CellHeights`（`IPlanetCellHeightSource`）を設定すると、Cell の格子の高さ（外周 1 周を含む 67×67、`PlanetCellMeshBuilder.RingSide`²）を、高さの供給元（`IPlanetHeightProvider`）を各点でサンプルする代わりに、外から受け取って頂点を作る（`PlanetCellMeshBuilder.BuildFromHeights`）。同じ高さを渡せば `Build` と bit 単位で一致する（`PlanetCellMeshBuilderHeightsTests`）。
- 供給元は Cell ごとに `Ready`（高さを書いた）/ `Pending`（まだ届かない。選択は親の Cell を描き続ける）/ `Unavailable`（届かない。偽の高さで埋めず作らない）/ `NotProvided`（持たない。従来どおり `Heights` から作る）を返す。接地（`TryBuildContactTerrain`）も同じ高さを使う。
- 焼いた階層より深い Cell は、`StreamedCellHeightSource` が祖先の格子を確保（pin）して `NotProvided` を返し、`StreamedPlanetHeightProvider`（確保した格子の双一次補間）を基にした増幅（`PlanetAmplifiedHeightProvider`）が作る。
- 高さを焼く側は `PlanetCellMeshBuilder.GridDirections` で、実行時と同じ格子点の方向を得る。
- 供給元の組み立て（どこから取るか）は利用者（デモのプロファイル）の責務。例: `Assets/Omni/Demos/Moon`（`Docs/Plans/MoonDesign.md`）。

## 動作の条件（現在）

- 描画は Windows の DX12 と WebGPU。WebGPU は pool と描画 slot を storage buffer の binding の上限 128 MiB に収め（pool は約 900 slot まで）、階層選択の compute が 1 kernel で束ねる buffer 12 本に足りない環境では理由を出して描かない。EarthToMoon の月（Mobile High、Chrome/WebGPU、2026-10-15）で、地表のショット S8 が合格（L22・371 Cell・コンソールのエラー 0 件）。
- URP の Forward / Forward+、MSAA なし、互換を示していない Renderer Feature なし。ビルド済み mesh は Depth Priming 無効(prepass を使う構成では Proxy へ戻す)。地形(平面・球)は先行 depth・normals の段でも VG の深度の pass で描くので、Depth Priming でも描ける。満たさないときは描かずに止まり、理由は `VirtualGeometryClusterSource.UnsupportedReason` に入る（Console には出ない）。

## 既知の限界

- ビルド済みメッシュの経路: 半透明・SkinnedMesh・MSAA・XR・Deferred は非対応。主光源（Directional）の影は VG 自身の cluster で落とす（`VirtualGeometryRenderer.UseVirtualShadows`。cascade ごとに光の視錐台で階層を選び、VG の ShadowCaster pass を影の texture へ描く。LOD は主画面と同じ camera 基準）。追加光源（Spot、Point）の影は Proxy（最粗の group の出力）で落とすので粗い。影の選択は常駐 page だけで cut を決め、要求は出さない（ただし page table の offset は要るので Streaming は有効のまま、要求の枠だけ 0）。Radial（対数描画）では HZB による遮蔽を使わない。頂点は GPU へ上げるときに 32B から 20B へ圧縮する（位置は asset 全体の境界の中で 21bit ずつ、法線は八面体 16bit ずつ、UV は float。ディスクの形式は 32B のまま）。同じ位置格子を使う残存頂点は各段で同じ位置になる。独立archiveの位置一致と境界辺の保持には別の接続契約が要る（[独立archive接続の設計とCPU対応範囲](../../../../Docs/Plans/VirtualGeometryArchiveConnections.md)）。streaming の pool は asset ごと（共通 pool ではないが、全 asset を合わせた GPU geometry の上限 `VirtualGeometryGpuBudget`（既定: Windows 1 GiB、WebGL 256 MiB）の残りで pool の大きさを抑え、root の page にも足りなければ作らず Proxy へ退避する）。page の読み込みは、Windows では `File`、Web では HTTP の Range 要求（`VirtualGeometryWebPageStore`）。

- 配布の書き出し（`OmniDistributionPackageBuilder`）は、まだ Experimental の VG を収録しない。VG を参照するデモの書き出しは、収録の規則を足すまで失敗する。
- `.vgshader` の VG の頂点入力の include は、`VirtualGeometryVertexInput.hlsl` の GUID から求める（置き場所が変わっても取り込み直せば直る）。compute と HLSL の include は `Assets/Omni/Core/VirtualGeometry/...` の決め打ち。
- namespace は移植元のまま（`VirtualizedGeometry`、`VirtualGeometry.World`、`VirtualGeometry.Omni`）。

GPUが公開したactive描画のslotから、primaryとmorph親の世代付き使用参照をGPUで生成するpassも適用しました。実record生成からの接続と、実Layerの共有poolで使用中slotの退避を防ぐ接続を検証済みです。通常RenderFeatureへの配線は `GpuTerrainRecords`（既定OFF）で使用できます。現在のCPU cutを準備済みseedに使い、GPU全階層controllerへの置換は未完了です。正本は `TestResults/Geomorph/20261025-135846/gpu-record-usage-unity-evidence.json`。

通常GPU record経路には、`IndexedTerrain` と対応材質の全Terrain passが必要です。metadata/完了通知/有限entryの予算待ちでは現在viewのCPU indexed描画を維持します。GPU候補拒否時は同じviewのseedを残します。単色球の実Feature試験でDepth/Forward・非圧縮/圧縮・2 camera・再構築・切替が成功しました。実デモの画質やCPU選択4 msを証明する試験ではありません（`gpu-render-connection-unity-evidence.json`）。

GPU recordのanchorは祖先で共有する方式へ進めた。各nodeから最大10階層以内、誤差比較済みの74階層までで共有し、75以深はセル自身のanchorを維持する。ring entryのanchor bufferは共有数に合わせた2冪容量で、GPU読者が0の場合だけ拡張交換する。単色球の子階層ケースでは24セルを5 anchorへまとめ、anchor uploadは2304→480 B、buffer容量は128→8要素になった。画像差0画素とGPU公開・Depth/Forward・複数camera・切替/再構築の試験を保っている。CPU選択・seed/morph/exactのuploadは残るため、フレーム時間の改善や4 msの受入を示す数値ではない。正本は `gpu-shared-anchors-unity-evidence.json`。

GPU record描画でも、`CollectDrawDiagnostics` を明示したForwardに対して選択数と三角形数を非同期取得できる。GPU active header 24 Bと間接引数40 Bを同じcommand streamで読み、view/epoch/anchor stampとtopology上限を検査する。通常フレームでは待たない。`TryGetIndexedDrawDiagnostics` はCamera単位の過去sampleとframeを返す。録画の固定fpsと性能値を混同せず、計測は録画停止中に行う。
