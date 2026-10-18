# Virtual Geometry のデモと確認（開発用）

VG 本体（cluster の生成・cull・描画、Cell の選択、Omni への配置）は `Assets/Omni/Experimental/VirtualGeometry/`（配布予定の Experimental。README あり）にあります。
ここには、VG の面と「拡大しただけの面」を比べるデモ（`Demo/ScaleComparison.unity`）と、その Editor の確認、VG のテストを置いています（配布しない）。

## 何をするデモか

4 枚の平面が、角を原点で接して y=0 に並びます。すべて 1 枚の面の高さを 1 mm 単位で動かせ、半径 0.11 m のサッカーボールが面に半分埋まった様子で、面の高さの精度を見比べます。

| 面 | 作り方 | 一辺 |
|---|---|---|
| VG の面 | `PlanarTerrainSource`(Cell の四分木。カメラの近くだけ細かい頂点を GPU で生成して描く) | 1000 km |
| Standard10Km | 10 m の Plane を 10^3 倍に拡大した 1 枚(分割しない) | 10 km |
| Standard100Km | 同 10^4 倍 | 100 km |
| Standard1000Km | 同 10^5 倍 | 1000 km |

## 開き方

1. `Window/Omni Development/Virtual Geometry/Build Scale Comparison Scene` で、シーンと材質と URP 資産を作ります(作ってあるものは作り直しません)。
2. `Demo/ScaleComparison.unity` を開いて Play します(操作はパネルの「キー」タブ)。

**DX12 だけ**で動きます(`VirtualGeometryRenderFeature` が DX12 以外では描きません)。

## URP の資産(Omni の既定の Renderer では動かない)

VG の描画は、Forward / Forward+、Depth Priming 無効、MSAA なし、他の Renderer Feature なし、の Renderer でだけ動きます。Omni の既定の Renderer(PC High など)は
Depth Priming が Forced で、Decal や SSAO の Feature があるので、VG は描かずに止まります(Console には出ません。`VirtualGeometryClusterSource.UnsupportedReason` に理由が入ります)。

`Demo/Rendering/` に専用の URP 資産を作り、Omni の `OmniScenePipelineRequirements.asset`(Scene を開いている間だけ品質レベルの URP 資産を差し替える登録表)に、
`Demo/` フォルダーを登録しています。`QualitySettings` と `GraphicsSettings` は書き換えません。

## 構成

- `Demo/`（`Omni.Development.VirtualGeometry.Demo`）: デモの component、入力、ドリブル、ボールのシェーダー、URP の資産
- `Shaders/`: `RadialMoonGrid.vgshader`（VG の面）、`RadialScaledPlane.shader`（拡大しただけの面）
- `Editor/`（`Omni.Development.VirtualGeometry.Editor`）: URP 資産とシーンの生成、batchmode の確認
- `Tests/`（`Omni.Development.VirtualGeometry.Tests`）: EditMode テスト（配置、ドリブルの物理、Cell の選択・座標）

## 精度の確認シーン（月の接触・平面）

どちらも `Demo/` に生成し（URP 資産は ScaleComparison と共通）、対数（Radial）で描きます。HUD は UI Toolkit（`PrecisionHud`）。DX12 だけで動きます。

| シーン | 内容 | 生成 | 操作 |
|---|---|---|---|
| `MoonContactPrecision.unity` | 普通月（`CosmicSphere` の単一メッシュ球、半径 1737.4 km）・VG 月 A・VG 月 B（`PlanetHeightTerrainSource`、高さ一定の球）を世界の Y 軸に積み、中心間 2R（倍精度）で 1 点ずつ接する。普通月は極の頂点を接触軸（−Y）へ向け、メッシュの三角形が A に埋まるなら埋まりを解いて軸に沿って離し、その距離を HUD に出す（実測: CosmicSphere の極の頂点が接していて、離す距離は 0、メッシュの最小の隙間も 0）。サッカーボールは視点の前（`ViewpointBall`）に置く | `Window/Omni Development/Virtual Geometry/Build Moon Contact Precision Scene` | W S A D Q E で飛ぶ、右ドラッグで向き、PageUp/PageDown でボールまでの距離、1・2 または HUD のボタンで接触点へテレポート、7・8 で論理 near |
| `PlanePrecision.unity` | 左 = 単純拡大の面（10 m の Plane を 10^5 倍 = 1000 km、`RadialScaledPlane.shader`）、右 = VG の面（`PlanarTerrainSource`、1000 km）を、内側の辺を 1 m あけて並べる。三人称のサッカーボールが常に画面の中央。0.1 mm 刻みで面へ食い込ませ、HUD に指示した食い込みと、画像から測った食い込み（`PlanePixelMeter`）を並べる | `Window/Omni Development/Virtual Geometry/Build Plane Precision Scene` | W S A D で球、↑ ↓ で食い込み（0.1 mm、Shift 1 mm、Ctrl 10 mm）、右ドラッグで向き、Home/End とホイールで距離、1・2 で左・右の面、4 または HUD で測定 |

画像から測る食い込みは、ボールと面の交線（水平な円）の高さです。見下ろす角が大きいと交線がボールの裏側に隠れるので、測る瞬間だけ camera を近づけて低く構え（`PlaneMeasurementPose`）、描かれたボールのメッシュの三角形と視線の交点から高さを求めます。**食い込み 1 mm 未満は、交線の円が数画素になり測れません**（HUD に理由が出ます）。

Play の確認は開発用コマンド `precision-check:moon` / `precision-check:plane`（`Tools/Invoke-OmniOpenEditorCommand.ps1`）で行い、結果と画像を `TestResults/VirtualGeometry/PrecisionScenes/<名前>/` に残します。`precision-check:moon-play` / `plane-play` は Play のままにし、`precision-check:state` が HUD の本文・ボタンの画面位置・視点を返します（OS 実入力の確認用）。EditMode テストは `run-virtual-object-tests`（VO 層）と `run-virtual-geometry-tests`（VG のテスト全体）。

### 確認の結果（2026-10-18、Windows D3D12 の Editor、RTX 4060 Ti）

- EditMode: `run-virtual-object-tests` 41/41、`run-virtual-geometry-tests` 115/115（結果 XML の完全修飾名で、`RepresentationContractTests` 19、`MoonContactLayoutTests` 12、`PlanePrecisionTests` 19 の実行を確認）。
- 月（`precision-check:moon`、合格）: 接触点へ視点を置いた 6 枚（2 組 × 0.5 / 20 / 300 m）は、HUD の隙間が 0.000000 mm、ボールが接触点（0.5 m 先）に写る。水平に見ると上の月の面が光と反対を向いて暗い（面は天井）ので、3 つの月が描かれていることは全景（`Overview.png`。普通月・VG 月 A・VG 月 B が灰・緑・青で接する）で確認した。
- 平面（`precision-check:plane`）: 指示した食い込み 1〜60 mm で、画像から測った面の高さは 左 −0.0〜+0.12 mm、右 −0.016〜−0.032 mm（測定の誤差は 1 画素 0.19 mm、列ごとのばらつき 0.1〜0.15 mm）。**縦の食い込みは左右とも指示どおりで、左の単純拡大の面に高さのずれは見えなかった。** 球を内側の辺から離すと差が出る: 球が辺から 1〜3 m の間は左右とも描かれる（面の色の画素 約 65〜69 %）が、左は 10 m で面の一部が欠け（背景 46 %）、30 m で欠けが増え（背景 75 %）、100 m〜30 km と 499 km（外辺の 1 km 手前）では面がほぼ描かれない（面の色の画素 0 %）。100 km・300 km では描かれる。右の VG の面は 1 m〜499 km のすべてで描かれ、高さの誤差は −0.015 mm のまま（外辺に近づくと面の画素が減るのは面の端のため）。原因は未調査（仮説: 巨大な 2 三角形の頂点の歪み・クリップ）。画像は `Left_far*_view.png`、`Right_far*_view.png`。
- テレポート UI（OS 実入力。`Tools/Invoke-OmniUserQaInput.ps1` の SendInput、Game View の HUD）: 「VG月A↔VG月B」「全景」「普通月↔VG月A」「20 m」「VG月A↔VG月B」を順に押し、`precision-check:state` で視点が接触点（y = ±1737400）、全景（光の方向へ 1.4e7 m）、20 m へ動いたことを確認した。Play 直後の最初のクリックは Game View の焦点取りだけになる回があった。入力点は Overlay に覆われていないことを撮影で確認した（`TestResults/VirtualGeometry/PrecisionScenes/osinput/`）。
- 未確認: 平面シーンの HUD ボタンの OS 実入力、キーボード（↑↓ の 0.1 mm 刻み）の OS 実入力、Player ビルド、WebGPU。

## 確認の方法

| 確認 | 実行 | 見るもの |
|---|---|---|
| EditMode テスト | Test Runner の `Omni.Development.VirtualGeometry.Tests`(と `ExternalDrawPathsTests`) | 配置・ドリブルの物理・Cell の選択と座標 |
| Edit Mode の絵 | `-batchmode -force-d3d12 -executeMethod VirtualGeometry.Omni.Editor.ScaleComparisonEditModeCheck.Run` | `TestResults/VirtualGeometry/ScaleComparisonEdit/` |
| Play の操作 | 同 `...ScaleComparisonPlaySmoke.Run` | `TestResults/VirtualGeometry/ScaleComparisonPlay/`(キー、面の高さ、埋める、ニアクリップ、ドリブル、HUD) |
| Scene View の重さ | `-force-d3d12 -executeMethod ...ScaleComparisonSceneViewProbe.Run`(画面付きの Editor。終わると閉じる) | `TestResults/VirtualGeometry/SceneViewProbe/Report.txt` |

batchmode の確認は、Editor が落ち着く(20 秒、コンパイルも import も無い)まで待ってから始めます(`ScaleComparisonBatch`)。
`-executeMethod` は Editor の起動の途中で呼ばれ、そのまま Play を始めると、起動の最後のドメインの再読み込みで Play が壊れて、確認が止まったままになるためです。

## Scene View の重さ(元の問題)

元のデモ(手動分割 10,000 枚あり)は、Play 中に Scene View を回すと 1 フレーム 約 105 ms(止めると約 10〜29 ms)でした。
手動分割をやめた Omni 側では、Scene View 静止 約 23 ms、回転 約 39 ms(Game View も同時に表示、RTX 4060 Ti、DX12、2026-10-14 の 1 回の測定)。
回転で増える約 15 ms は、Omni Core の Scene View の格子(`Omni.SceneView.Grid.Build`)が主で、この移植の範囲の外です。

## 外したもの(VG の元のリポジトリ `VirtualGeometry` にある)

- **1 メッシュの LOD**(ビルド済みの階層・page・streaming・`VirtualGeometryRenderer`・`VirtualGeometryRenderFeature` の選択パス)。
  仮想オブジェクト(`com.virtualgeometry.object`)が核となる概念で、1 メッシュの LOD は最終的にその 1 機能にする方針なので、今回は持ち込まず、後で入れ直す。
- **手動分割**(10 m の Plane を 100×100 枚並べた面)。Renderer が 10,000 個になり、Omni の BRG が camera の位置が変わるたびに全 Renderer の位置を作り直すため、
  Scene View が重かった(動かすと 1 フレーム 約 105 ms → 破棄で 39 ms。残りは Omni の Scene View の格子の作り直し)。
- 惑星(球)の地形・海・実データの月・ボールの積み上げ・M0〜M5 の検証・仮想オブジェクト。

球の Cell(cube-sphere)の選択は VG 本体の `Runtime/World/` にあります(`PlanetCellSelector`)。このデモが使うのは平面だけです。

## 既知の限界

- Omni の URP 資産の差し替えは Scene を開いたときに働く。Play 中に別の Scene を開く場合は未確認。
- VG は Unity 6000.6.0f1 で検証したコードで、Omni は 6000.6.4f1。差は Play で確認する。
