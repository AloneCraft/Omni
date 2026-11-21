# R4: 地形（球・平面）を VG のメッシュ経路へ移植する設計（2026-10-20。S1 平面・S2 球は実装済み、下の「S1 の実施結果」「S2 の実施結果」）

## 目的と範囲

- 目的: 実行時に Cell を作って描く旧経路（`VirtualGeometryClusterSource` 系）を、ビルド済みメッシュの経路（`VirtualGeometryRenderer` 系。DAG の選択、バッチ、2 パス遮蔽、影、頂点圧縮）へ寄せ、**描画の経路を 1 つにする**。旧経路と、それに乗る旧コンポーネントを廃止する。
- 廃止の対象: `PlanarTerrainSource`、`PlanetHeightTerrainSource`、`PlanetLayerSource`、`VirtualGeometryClusterSource`（`Runtime/Rendering/VirtualGeometryClusterSource.cs`、`ClusterTypes.cs`、`ClusterShaders.cs`）、`OmniPlanetPlacement`（と `IPlanetPlacement`）、`VirtualGeometryClusterCull.compute`。(結果: 地形のコンポーネントは provider として残し、旧経路の描画と `VirtualGeometryClusterCull.compute` だけを削除した。`VirtualGeometryClusterSource` は頂点 pool と生成の基底として残る。)
- 今回の範囲: **設計と、平面だけの移植（S1）**。球、高さのある地形、GPU 側の Cell の選択（案 3）は後続。共有 page pool は別件（R2 の残り）。
- 守るもの（不変条件）:
  1. Logical（Q95.96）が座標の正本。Cell の原点は Logical で求め、頂点は Cell の原点からの相対位置（float）。巨大な絶対座標を早く float にしない。
  2. 平面の精度の受入（`precision-check:plane`、Windows / WebGPU の Player の `-precision-acceptance plane`）の値が、移植の前後で変わらない（境界の mm 値と、面の描画）。
  3. Radial の有無、Scene View、Player、影、遮蔽で、同じ空間契約を満たす。
  4. 描けないときは Fail Closed（理由を残す）。

## 現状（事実。コードで確認済み）

| 項目 | 旧経路（地形） | 新経路（ビルド済みメッシュ） |
|---|---|---|
| 単位 | Cell（cube-sphere / 平面の四分木の葉）。1 slot = 65×65 の格子 + skirt（4,485 頂点）、cluster は 8×8 quad | 1 asset = 1 page 群（DAG）。1 instance = 1 `VirtualGeometryRenderer`（MonoBehaviour） |
| 頂点 | CPU が作り、pool の slot へ `SetData`（球・平面とも CPU 生成）。32 B の頂点 | 変換時に確定。page として常駐（20 B に圧縮） |
| LOD の選択 | **CPU の四分木**（`PlanetCellSelector`。Logical の画面誤差、2:1 の均し、pool の予算）で Cell を選ぶ。Cell 内は固定 | **GPU**（`VirtualGeometrySelect.compute`、独立判定 + ヒステリシス）で DAG の cut を選ぶ |
| cull | GPU（`VirtualGeometryClusterCull.compute` の `CullClusters`）。HZB は描く前の深度 | GPU（Select の cluster 判定）。2 パス遮蔽 |
| 描画 | Cell ごとに 1 draw（`DrawProceduralIndirect`、Cell ごとの `MaterialPropertyBlock`） | page × camera の batch（同じ page の instance をまとめて 1 回の選択）。material ごとに間接描画 |
| 配置 | `IPlanetPlacement`（`OmniPlanetPlacement`）。Cell の Logical 原点から、Cell ごとの `ObjectToWorld`、`ObjectToCull`（eye が原点）、Radial の描画値 | `IVirtualGeometryInstancePlacement`（renderer ごと）。**Omni の実装はまだ無い**（インターフェースだけ） |
| 影 | なし（旧経路の地形は影を落とさない） | 主光源の影を VG 自身の cluster で（cascade ごとの選択） |
| 材質 | `.vgshader`（`RadialMoonGrid` など）。Cell ごとの値は `_PlanetCellUp`、`_PlanetCellQuad`、`_PlanetCellRef` と、配置が書く Radial の値 | URP の Lit 系は自動。`.vgshader` も可。値は renderer ごとの `MaterialPropertyBlock` |
| 常駐 | Cell = slot。生成済みの slot だけ描く。pool が足りなければ葉から退避 | page = group。streaming（IO）。`ready` を CPU が常駐から求める |
| 規模の実測 | 平面 1000 km: 常駐 765〜1,825 slot、描画 77〜134 slot、頂点生成は CPU（1 slot 約数十 µs） | 1,024 instance で RenderGraph の記録 8.3 ms（1 個 0.25〜0.3 ms） |

地形の Cell は、DAG の言葉で言えば、**四分木 = 木（DAG の特別な場合）**。Cell（group）の出力が自分の cluster、入力が 4 つの子 Cell の出力。誤差は子より親が大きい（単調）。新経路の独立判定（`wants(g) ∧ ready(g)`）は、動的な node でも成り立つ。

## 新経路に無いもの（移植で足すもの）

1. **instance が軽量でない**。1 instance = 1 MonoBehaviour。平面で常駐する Cell は 1,000〜2,000、描く Cell は 100 前後。Cell ごとに GameObject を作るのは重い。→ **軽量な instance の供給元**（MonoBehaviour でない instance の一覧を、camera ごとに差し込む）が要る。
2. **Cell ごとの頂点**（高さのある地形・球）。新経路の page は変換時に確定した静的な頂点。→ **動的 page**（pool の slot に、CPU が作った頂点を書く）が要る（S2 以降。平面は不要、下記）。
3. **Cell ごとの draw 値**（`_PlanetCellUp` など）と、配置（Omni の Logical から Cell ごとの姿勢）。→ 供給元が書く。
4. **有限の段（level）の前提**。新経路は最も細かい段 0、根 = 最粗。四分木の深さは設定（最大 20 前後）で有限だが、node が動的に増減する。→ S3（GPU の選択）で扱う。
5. skirt（Cell 境界の隙間を隠す壁）と、2:1 の均しは、旧経路の Cell の設計の一部（新経路のメッシュには無い）。

## 案（段階的に進める）

- **案 1（S1、平面）**: 平面は高さ 0 なので、どの Cell も頂点の形が同じで、階層ごとに**拡大率（1 quad の長さ）と原点だけ違う**。→ 共有の「格子の asset」（65×65 + skirt、cluster 8×8 quad）を 1 つ、Editor で変換して作り、各 Cell を、その asset の **instance**（拡大率つき）として描く。**LOD の選択（どの Cell を描くか）は CPU の四分木のまま**。描画・cull・影・遮蔽は新経路に移る。
- **案 2（S2、高さのある平面・球）**: Cell ごとに頂点が違う。→ 動的 page（pool の slot）。頂点の生成は CPU のまま（`PlanetCellMeshBuilder`）。選択はまだ CPU の四分木。
- **案 3（S3、最終形）**: 四分木の選択も GPU（独立判定 + ヒステリシス）へ。CPU は「どの Cell を生成するか」（要求）だけ持つ。Cell の `ready` は、既に新経路にある常駐の仕組みで求まる。

推奨: **案 1 → 案 2 → 案 3 の順**。各段で、精度の受入と性能（旧経路との比較）を取り、旧経路を残したまま切替え（`-useLegacyTerrain` 相当の切替）で比べる。

## S1（平面）の仕様

### 構成

1. **格子の asset**（`PlanarCellGrid`）: 65×65 の格子 + 4 辺の skirt を、Editor のコードで `VirtualGeometryBuilder` に通して `.vgmesh` として作る（Editor の資産。Runtime/Resources に置く）。cluster は 8×8 quad = 128 三角形（既定）。skirt の深さは、頂点を asset の局所で持たず、**instance の拡大率に比例**させる必要がある（旧経路は `skirtQuads × quad 長`）→ skirt の頂点は y=−1（局所）に置き、y 方向の拡大率 = `skirtQuads × q` とする（x、z の拡大率は q。**非一様な拡大率を許す**ことが前提）。
2. **instance の供給元**（`VirtualGeometryInstanceProvider`、新規。MonoBehaviour でない instance を、camera ごとに差し込む）: `CollectRenderers` の入力に、`VirtualGeometryRenderRegistry.Renderers`（MonoBehaviour）に加えて、provider が出す `VirtualGeometryInstance`（page、姿勢、material、`MaterialPropertyBlock`、遮蔽の可否、debug）を足す。既存の `VirtualGeometryRenderer` は、その 1 つの provider として扱う（内部の整理）。
3. **平面の provider**（`PlanarTerrainProvider`、`PlanarTerrainSource` の後継）: 選択（`PlanetCellSelector.CreatePlane`）と Cell の枠（`PlanetCellFrame.TryCreatePlane`）は、そのまま使う。選ばれた Cell ごとに instance を出す。姿勢: `ObjectToWorld`、`ObjectToCull`（eye が原点）、Radial の描画値は、`OmniPlanetPlacement.Describe` と同じ式を、新経路の配置の差し込み口（`IVirtualGeometryInstancePlacement` の Omni 実装、`OmniVirtualGeometryPlacement`）へ移す。
4. **draw の値**: `_PlanetCellUp`（平面は (0,1,0,0)）、`_PlanetCellQuad`、`_PlanetCellRef` は、instance の `MaterialPropertyBlock` に書く（現行どおり）。
5. **廃止**（S1 の最後）: `PlanarTerrainSource` を、provider への薄い互換の入口にするか、デモを provider へ差し替えて削除する。旧経路のうち球が使う部分（`PlanetHeightTerrainSource`、`PlanetLayerSource`、`VirtualGeometryClusterSource`、`OmniPlanetPlacement`）は、S2 まで残す。

### 判断が要る点（S1 の着手前に決める。いずれも既定の案つき）

| 項目 | 既定の案 | 理由 |
|---|---|---|
| 非一様な拡大率 | 許す（x、z = q、y = skirt の深さ） | skirt を 1 つの asset で共有するため。法線は +Y のままで、拡大率の影響を受けない（法線行列は x、z の拡大率が等しいとき一様と同じ） |
| 描画の単位 | Cell ごとの instance（draw 値が違うので 1 draw ずつ） | 旧経路と同じ。draw 値を instance の表に載せるのは S3 |
| instance の数 | 描画 100〜134（実測）。選択の候補は 1,000〜2,000 まで許す | 1,024 instance で記録 8.3 ms の実測内 |
| 影 | S1 では出さない（旧経路と同じ）。後で有効にできる | 精度の受入を変えないため |
| 旧経路との切替 | 一時的に、provider と旧経路を同じ Scene で切り替えられる（比較のため） | 前後の受入を同じ条件で測る |

### 受入（S1）

1. `precision-check:plane` が PASSED。境界の mm 値（Left/Right の `boundary_mm`、`spread_mm`）が、旧経路の値と同等（旧経路の既知の値: Right 側 boundary 約 −0.015〜−0.02 mm）。
2. Windows D3D12 の Player の `-precision-acceptance plane` が PASSED（25 項目）。
3. EditMode: 新規 — 供給元が出す instance の姿勢が、旧経路の `Describe` と一致する（同じ Cell で、`ObjectToCull` と `ObjectToWorld`、draw 値が bit 単位で一致）。
4. 性能: 平面の GPU 時間と CPU 時間（`VG.*` の marker）が、旧経路の 1.5 倍以内。
5. WebGPU の Player（Chrome）で、平面の受入が通る（storage buffer の本数の制約を守る: 1 stage 8 本以下、Select kernel は 11 本で Proxy へ退避する現行の扱いを確認）。

## S1 の実施結果（2026-10-20）

**平面（`PlanarTerrainSource`）は、メッシュ経路で描くようになった**（コンポーネント名と serialize の項目は同じなので、既存の Scene は変更なしで動く）。設計からの変更点:

- 格子の asset は **Editor で変換せず、実行時にメモリ上で組む**（`World/PlanarGridPage.cs`）。簡略化しない形（leaf の group ×96 + それを束ねる最粗の group ×1、誤差 0。Radial で曲がる面は粗い三角形に置き換えられないので、細かさは Cell の四分木が決める）なので、変換器も `.vgpage` も Library も要らない（Player・WebGPU でそのまま動く）。`VirtualGeometryGpuPage.Load(VirtualGeometryPage)` を足し、共有の GPU 資源は参照数で持つ。
- 軽量な instance の入口は、設計の `VirtualGeometryInstanceProvider` ではなく `IVirtualGeometryDrawable` / `IVirtualGeometryDrawableProvider`（383330e4。renderer も同じ入口を使う）。
- Omni の配置は、新しい実装を作らず、**既存の `IPlanetPlacement`（`OmniPlanetPlacement` と標準）をそのまま使う**。Cell ごとの `Describe` の結果を instance の配置にする。
- 非一様な拡大率は `VirtualGeometryDrawPlacement.VertexScale`（復号した頂点の最小値と範囲に掛ける）。cull の行列（`ObjectToCull`）には同じ倍率を含め、描画の行列は回転と平行移動のまま。頂点は 21 bit の圧縮を通るので、Cell の頂点は従来の float の値と最大 Cell の一辺 × 2.4e-7 だけ違いうる（精度の受入の値は同じ）。
- 単位格子の uv は Cell ごとに [0,1]（従来は面全体の uv）。`RadialMoonGrid` は頂点の uv を使わない。uv を使う材質を平面で使うときは、面の uv を作る別の仕組みが要る（未対応）。
- 選ぶ Cell の上限は従来どおり `poolCapacity × 0.2`。pool は無くなったので、slot の退避と生成待ちは無い（`PendingGeneration` は常に 0）。
- 旧経路との切替（`-useLegacyTerrain`）は作らなかった。旧経路の値は、移植前の同じ受入の結果（同じ Scene）と比べた。

検証: EditMode 195/195（新規 8: 単位格子の構造、旧 `VirtualGeometryGridLayout` と同じ三角形、cluster の球、どの距離でも全三角形を 1 回ずつ描く、共有 page、Cell の instance の倍率・重ならない・使い回し）。Editor の `precision-check:plane` は PASSED で、`boundary_mm` が旧経路と**小数 6 桁まで同じ**（Right_embed10 −0.015336、30 −0.031618、100 −0.015160、300 −0.021135、600 −0.024403）。plane-scale、plane-far、plane-center、vo も PASSED。

Player（2026-10-20）: Windows D3D12 の `-precision-acceptance plane` は PASSED で、Left_embed10 の境目 0.002545 mm・Right_embed10 −0.015336 mm など旧経路と同値。WebGPU（Chrome）の `?precision-acceptance=plane` も PASSED（Right_1 82%、30 88%、1000 88%、100000 85%。Windows・Editor と画素数が一致、旧経路の修正後と同じ範囲）。性能は、旧 Player と新 Player に同じ受入を流し、同じ時間に進んだ frame 数で比べた概算で、新経路が約 5〜10% 少ない（1.5 倍の基準内。厳密な GPU・CPU の時間の比較ではない）。

`PlanarCellMeshBuilder` と `IPlanarHeightField`(高さのある平面の頂点生成)は、ランタイムで使われないため 2026-10-21 に削除した(高さのある平面は未実装。必要になれば作り直す)。未了: 性能の厳密な比較（VG の marker）。

## S2 の実施結果（2026-10-20。球と、頂点が Cell ごとに違う地形）

**球・高さのある地形（`PlanetLayerSource` の派生。Moon、EarthToMoon、Asteria、CosmicScale が使う）も、メッシュ経路で描くようになり、旧経路を削除した**（29722802）。設計の「動的 page（pool の slot）」は次の形になった:

- 階層と index は S1 と同じ共有の単位格子の page。頂点だけ違うので、Layer ごとに GPU page を 1 つ作り（`PlanarGridPage.CreateDynamic`）、頂点 buffer を **Layer の pool の頂点 buffer（32 B のまま）** に差し替える（`VirtualGeometryGpuPage.LoadDynamic`。pool は page が解放しない）。
- Cell の頂点は pool の slot（`slot × 1 slot の頂点数` から並ぶ）。選択の `CopyIndices` kernel が可視 index に instance の `VertexBase` を足すので、shader も draw ごとの値も変えない（instance の表は 256→272 B）。
- cluster の cull の bounds は、Cell ごとの表（slot ごとに 96 個の球。頂点を書くときに CPU で求める。`PlanarGridPage.ComputeClusterBounds`）から読む（`_VGDynamicBounds`、cluster の番号 % 96 で引くので、最粗の group の出力（leaf の写し）も同じ表を使う）。旧経路の cull と同じ精度で、Cell を粗い球で包むことはしない。
- 選択の kernel が束ねる buffer は 11→12 本（`_VGDynamicBounds`）。WebGPU は Unity が adapter の上限（16）を要求するので動く。
- 先行 depth・normals の段（Depth Priming など）も、供給元の instance だけは VG の深度の pass（`FindDepthPass`）で描く（遮蔽の判定と 2 パス目はなし）。ビルド済み mesh は従来どおり、先行 depth の構成では Proxy へ戻す。同じ frame・同じ視点の 2 段目の呼び出しは、Cell の選択をやり直さず前回の結果を使う（`PlanetCellDrawSet.TryReuse`）。
- 平面・球が共通の `PlanetCellDrawSet`（camera ごとの履歴と、使い回す Cell の instance）を使う。`VirtualGeometryClusterSource` は pool と生成の予約だけを持つ基底になった（描画しない）。
- 削除: `VirtualGeometryClusterCull.compute`、cluster pool・camera 状態・draws の型、`RecordClusterSources` など旧経路の描画の記録、旧 pool の GPU による bounds の読み戻し。

検証: Editor の `precision-check:moon`（月の 2 球の隙間 0・描画 Cell 数、全景の画素数 41,455 / 23,680 / 17,730 が旧経路と同じ）、plane、vo が PASSED。EditMode は VG 197/197、streaming(Moon 含む) 187/187、EarthToMoon 59/59、PlanetSurface 42/42。EarthToMoon を Play し、地表（694 Cell）・海・宇宙から見た地球・月面（322 Cell、足跡の細部）が描かれることを画像で確認。Asteria を Play し、惑星が描かれる（54 Cell、`snap` PASS）ことを確認。

Player(2026-10-20): Windows D3D12 の `-precision-acceptance plane`・`moon`、WebGPU(Chrome)の `?precision-acceptance=plane`・`moon` がすべて PASSED(平面の境界値は旧経路と同じ、月の全景の画素数は 837,702 / 23,680 / 17,730 / 41,455 で Editor・旧経路と一致)。CosmicScale は Play で月の地形が描かれる(drawn 216〜645、notReady 0)ことを確認(撮影画像は上半分が黒くなる既存の撮り方の問題で、地形の判定には使えなかった)。

未了: 性能の厳密な比較(旧経路は削除済みなので、旧 Player との同時間の frame 数で見る)、Asteria・CosmicScale の Player の受入。

## 作業の順（S1。実施済みは上の結果）

1. 軽量な instance の供給元（`VirtualGeometryInstanceProvider`）を、`CollectRenderers` に通す。既存の renderer は同じ道を使う（回帰: メッシュの受入、EditMode）。
2. 格子の asset を作る Editor の入口（`PlanarCellGrid` の生成）と、非一様な拡大率の対応（`FillInstance`、頂点の復号、法線）。
3. Omni の配置の差し込み口の実装（`OmniVirtualGeometryPlacement`）。`OmniPlanetPlacement.Describe` と同じ値を、EditMode で突き合わせる。
4. 平面の provider。デモ（`PlanePrecision`、`VirtualObjectLadder`、`ScaleComparison`）を provider へ差し替える。旧経路と並べて受入。
5. 旧経路から平面を外し、削除できるものを削除する（`PlaneTerrainGenerate.compute` は削除済み）。

## リスクと未決

- 軽量な instance の供給元は、`VirtualGeometryRenderRegistry`、`PassesGate`、`FillInstance`、batch の `AssignSlots` が `VirtualGeometryRenderer` を直接受けている箇所の整理を伴う（影響が広い。回帰試験の網を先に確認する）。
- Logical の姿勢を Cell ごとに毎フレーム求める CPU の費用（描く Cell が 134 なら現行と同じ。常駐の全 Cell を毎フレーム求めるのは S3 の課題）。
- 球（S2）は、頂点が Cell ごとに違い、接地（`PlanetTerrainContact`）が CPU の頂点を使う。動的 page でも CPU の頂点の配列は残す。
- 旧 `Demos`（Moon、EarthToMoon、CosmicScale、Asteria）が旧コンポーネントを参照している。他セッションが未コミットの差分を持つので、差し替えは 1 つずつ、パス指定で、競合しない時期に行う。
- 共有 page pool（R2 の残り）とは独立。ただし S2 の動的 page は、固定長 page の形式（pool の slot）と相性が良いので、先に決めると手戻りが減る。
