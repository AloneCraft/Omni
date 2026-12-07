# 地形とビルド済みメッシュの共通クラスタ契約

## 状態

既存メッシュ経路の調査に基づく共通化契約。Moon2では通常meshのDAGと動的sourceを共通group選択へ接続し、既存page streaming controllerと描画完了sequenceを再利用する実装を追加した。惑星固有の格子と2:1接続はproducerへ残す。実Moon/Moon2の見た目・実周回・関連回帰の受入は継続中であり、既存の全GPU地形経路が全面移行済みとは扱わない。具体的な移行範囲と受入条件は `MoonGenericMeshMigration.md` と `VirtualGeometrySharedVertexConnections.md` に従う。

## 確認した既存実装

`Runtime/Mesh/Rendering/VirtualGeometryDrawable.cs` の `IVirtualGeometryDrawable` と `IVirtualGeometryDrawableProvider` は、ビルド済みメッシュと実行時の地形を描く共通入口である。配置、カリング空間、材質、境界の余裕量は既にここを通る。

`Runtime/Mesh/Data/VirtualGeometryData.cs` の階層は、四分木ではなくgroupのDAGである。groupは可変数の入力と出力clusterを持ち、誤差とboundsを保持する。地形の「親1つと子4つ」は、この共通契約の特殊な場合として扱う。

`Runtime/Mesh/Streaming/VirtualGeometryStreamingController.cs` には、要求、読み込み、転送、常駐、退避の状態と、GPU/CPUメモリ、転送量、同時IOの予算がある。slot世代とsubmission完了を使う再利用保護もある。地形の生成要求と別の汎用ストリーミング機構を新設する前に、既存の状態遷移と寿命契約を再利用できるか検査する。

現在の `PlanetGpuKey`、GPU選択、grid poolは惑星の面・階層・XYと子4つを前提にする。これらの名前を変更するだけでは一般化にならない。

## 共通化する境界

| 境界 | 共通契約 | 供給元に残すもの |
|---|---|---|
| 識別 | source、instance、cluster、replacement group、世代 | 面・XY、メッシュ資産内番号、生成seed |
| 選択 | bounds、投影誤差、ヒステリシス、優先度、可視性 | 地形E2の角度補正、メッシュの幾何誤差の求め方 |
| 置換 | group全体の準備後に交換、未準備なら準備済みの粗い集合を維持 | 四分木、DAG、辺・角の制約 |
| 供給 | request、ready、失敗、取消、epoch、生成・読込予算 | CPU/GPU生成、ファイル/Web読み込み |
| 寿命 | 公開と退避の世代照合、最後の描画完了後のslot再利用 | source固有のcacheと圧縮形式 |
| 描画 | 可視出力、geometry address、format、material、配置 | 地形grid、UV/tangent/color、将来の変形データ |

12 Bの地形頂点形式を、すべてのメッシュの必須形式にはしない。接地と衝突はsourceの任意機能とする。clusterごとにC# objectを増やす設計は採用しない。

## 段階と不変条件

まず静的メッシュと地形を対象にする。スキニングと変形後boundsの更新は、別に負荷・精度を測る段階とする。

1. 現行の地形GPU部品とメッシュgroup/streamingを対応付ける。既存ABIを変えずadapterの境界を決める。
2. 可変数groupの準備完了・フォールバックと、要求・退避の寿命を共通テストで検査する。
3. 同じcameraとメモリ予算で静的メッシュと地形を同時に動かし、要求の飢餓、未準備集合の公開、描画中slot再利用を検査する。
4. matched captureとCPU/GPU時間・常駐量を比較してから、既存RenderFeatureの分岐の統合範囲を決める。

置換の一部だけを公開しない。GPUの読取り完了と描画完了は別に扱う。メモリ不足でも準備済みの被覆を失わない。E2は地形のquad投影の選択指標であり、任意メッシュの幾何誤差の保証として流用しない。

本設計の実装完了は、地形のGPU単体照合だけでは判断しない。既存メッシュのDAGとpage境界を含む回帰、実描画、実行中の退避と再利用の証拠が必要である。
