---
spec_id: OMNI-SEP-613
parent_id: OMNI-SEP-61
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# VG の標準配置と精密セルの境界

[Omni 分離案](../../README.md)　／　上位　[G と空間階層 S の切り分け](概要.md)

## どこまでを標準で動かすか

通常の Unity Mesh の取り込み、局所頂点、平面・球面の地形、クラスタ選択、セルの分割、共有辺、接地照会、カリングと URP 描画までを N なしで成立させる。GPU 用バッファ、Jobs の引数、インポート後のアセットにも固定小数点の型を残さない。整数の識別子は座標値と分けて使う。

| 変更の起点 | G が所有するもの | NG が引き受けるもの |
|---|---|---|
| [PlanetPlacementFrame](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetPlacement.cs) と標準配置 | Unity 行列から得る局所 Camera、基底、カリング範囲と世代 | 精密な Camera とアンカーの差から同じ配置を作る |
| [PlanetCellFrame](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetCellFrame.cs)、[CellLocator](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetCellLocator.cs) | 整数のセルキー、面、階層、局所原点、float の接線と辺 | 巨大な半径、深い階層で必要な接線、中心、差分計算 |
| [共有頂点](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Mesh/Data/VirtualGeometrySharedVertices.cs)、[接続メッシュ](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Mesh/Rendering/VirtualGeometryConnectedMesh.cs) | 同じ辺を識別するキー、同じ出典から得た局所頂点、接続情報 | 精密位置から共有基準への変換。セルごとに独立に丸めない |
| [GPU アンカー](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuAnchor.cs)、[地表照会](../../../../Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/PlanetHeightTerrainSource.SurfaceQuery.cs) | 有限な形状入力、GPU 世代、表示と照会で共有する形状版 | 必要な原点と精密差分を確定し、同じ世代へ発行 |

## 分割限界の決め方

1. 現行の `PlanetCellFrame.MaximumLevel` は `LogicalScalar.FractionalBits - 2` を使う。G の上限をこの定数に依存させず、キーの表現範囲、局所座標での分解能、頂点間隔、誤差予算の全てで細分化の可否を決める。
2. 標準経路では隣接する別の格子点が同じ float 位置になる、面積が失われる、範囲が非有限になる場合を検出する。分割を見送り、表示・接地に使える親面を維持して対象キーと理由を診断する。初期面も生成不能なら入力を拒否する。
3. NG では精密な中心からの局所差を計算後に変換する。共有辺の端点と補間の規則を同じにし、欠損を片側の細分化で隠さない。NG でも局所化できない場合は同じ保留規則を使う。
4. [四分木とメッシュを同じ要求形式で扱う](01_空間階層と選択.md) の要求と GPU 寿命を共通化し、供給元変更時にキャッシュと準備完了を無効化する。描画と接地を同じ確定点で切り替える。

## 受入

- [ ] G 単独の利用者プロジェクトで平面、球面の親子セル、通常メッシュを表示し、同じ面の接地を照合。隣接 LOD、予算不足、分割限界で穴がない。
- [ ] 標準経路と NG で表現可能な同一入力を使い、境界位置、形状、選択、接地を [短い回帰から実機までの順番](../../08_テスト/02_段階別の検証.md) の基準で比較する。巨大位置は NG の精密基準と照合する。
- [ ] `PlanePrecisionTests`、`SharedVertexViewPrecisionTests`、`PlanetCellFrameTests`、`PlanetBoundaryVerticesTests` を標準、NG、旧データ移行に分類する。標準側が期待値の生成に N を読み込まない。
