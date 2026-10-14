# Virtual Geometry(開発用の移植)

Virtualized Geometry(VG)の「実行時に cluster を生成して GPU で cull・描画する経路」を、Omni の Logical 座標と Radial 対数描画で動かすための開発用コードと、
VG の面と「拡大しただけの面」を比べるデモ(`Demo/ScaleComparison.unity`)です。製品の `Core/` へは移していません(後で移す)。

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

- `Runtime/`(`Omni.Development.VirtualGeometry.Runtime`): `Rendering/`(描画 Feature、cluster の供給元の基底、材質の判定)、`World/`(平面の Cell の選択と生成)、
  `Omni/`(Omni の Logical 座標への配置と cull)、`Resources/`(compute と HLSL。`Resources.Load` で読む)
- `Shaders/`: VG の pass の頂点入力、`RadialMoonGrid.vgshader`(VG の面)、`RadialScaledPlane.shader`(拡大しただけの面)
- `Editor/`: `.vgshader` の変換、Renderer への Feature 追加、URP 資産とシーンの生成
- `Demo/`: デモの component、入力、ドリブル、ボールのシェーダー
- `Tests/`: EditMode テスト(配置、ドリブルの物理、Cell の選択・座標)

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

球の Cell(cube-sphere)の選択は `World/` に残しています(`PlanetCellSelector`)。使うのは平面だけです。

## 既知の限界

- Omni の URP 資産の差し替えは Scene を開いたときに働く。Play 中に別の Scene を開く場合は未確認。
- VG は Unity 6000.6.0f1 で検証したコードで、Omni は 6000.6.4f1。差は Play で確認する。
