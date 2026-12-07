# 生成・チャンク・動くブロックを、将来 DOTS で使える作りにする

## 背景
- 利用者の依頼(2026-11-22): 「将来 dots に対応できるように作りを変えて」。対象は「全部」(チャンクと静的な塊、生成の仕組み、動くブロックの描画)。
- 今は、動くブロックだけが DOTS(Entities)で、チャンクの置き場(`VoxelArena`)は MonoBehaviour、生成(`SubdivideNode`)の Job は非公開、動くブロックの System は管理されたクラス(`SystemBase`)で、描画も 1 つの実装に固定されている。

## 現状の観察
- 製品 `PcgWfc.Core`/`PcgWfc.Pcg` は、Entities に依存せず、`NativeArray`/`NativeList` と Burst の Job だけでできている。データの向きは、すでに DOTS 向き。
- ただし、DOTS の World・System から使うには、次の点が妨げになる。
  1. `SubdivideNode` の Job(`SubdivideJob`)が、private の入れ子。外から Job を組めない。`PcgGenerator` は管理されたクラスで、JobHandle を外へ出さない。
  2. チャンクのビット列が、チャンクごとの管理されたオブジェクト(`VoxelArena.Chunk`、`GameObject`・`Mesh` と同居)の中にある。Job と System から、直接読み書きできない。編集 API(`SetBlock`、`RemoveSphere`)が MonoBehaviour の中。
  3. `DebrisMoveSystem` が、管理された `SystemBase` で、状態(時刻・重力・配列)を、管理されたフィールドに持つ。Burst の `ISystem` にならず、別の World へそのまま置けない。
  4. 描画(`DebrisRenderer`)が、`RenderMeshIndirect` 1 つに固定。Omni 0.1 は Entities Graphics を Guard で止めるため、今は切り替えないが、差し替えの境界が無い。

## 過去設計から引き継ぐ仕様
- `20261122-1736-pcgwfc-voxel-chunks-dots-debris.md`: 軌道の保証、静的な塊の当たり判定、書き戻し、描画の制約(Depth Priming が強制のため、透明のキュー)。
- 製品は Omni と Entities に依存しない(`PcgIndependenceTests`)。DOTS の部分は橋に置く。
- 同じ鍵なら同じ結果(順番・区画の分け方によらない)。

## 目的
1. 管理されたクラスを通さず、データ(Native コンテナと unmanaged の struct)と Job だけで、生成・編集・動かすことができる。
2. 動くブロックの System を、Burst の `ISystem` にし、別の World に置くだけで動くようにする。
3. 描画を差し替えられる境界(`IDebrisRenderer`)を作る。
4. 見た目・結果は、今と同じ(試験 66 件が通る)。

## 非目的
- Entities Graphics での描画(Guard が止める。差し替えの境界だけ作る)。
- チャンクを Entity 1 つずつで持つこと(数が多く、Job からの読み書きは、1 つの配列の方が速い。Entity にする場合は、この配列を指す singleton 部品で持つ)。
- 見た目と軌道の変更。

## 提案設計
### 製品(`PcgWfc.Pcg`、Entities に依存しない)
- **公開の Job**: `SubdivideJob` を、公開の `SubdivideRegionJob` にする(中身は同じ)。DOTS の System が、鍵・区画・規則の表から、自分で JobHandle を組める。`SubdivideNode` と `PcgGenerator` は、これを使う。
- **`VoxelWorld`**(unmanaged の struct、`IDisposable`): チャンクの立方体のデータだけを持つ。
  - 全チャンクのビット列を 1 つの `NativeArray<ulong>`、チャンクごとのブロック数、変更の印(メッシュが古い)、総数・変更の数。
  - Burst から呼べる関数: 位置の変換、`Get`・`Set`(境目なら隣の印も立てる)、チャンクのビット列(隣つき)を、メッシュの入力へそろえる。
  - Job: 区画から塗る(`VoxelFillJob` を、`VoxelWorld` のチャンクの部分に向ける)、球の中を消す(`VoxelRemoveSphereJob`)。
- `VoxelChunk` に、持ち主にならない「部分の見方」(`NativeArray` の一部を包む)を足す。

### 橋(`Omni.PcgWfc.Dots`)
- **`VoxelArena`**: `VoxelWorld` を持つ、薄い殻にする。管理されたもの(`GameObject`・`Mesh`・当たり判定の BlobAsset)だけをここに残す。ビット列・数・印は、`VoxelWorld` の中。公開の API は、今と同じ。
- **`DebrisMoveSystem`**: Burst の `ISystem` にする。時刻・重力・配列・着地の列は、singleton 部品(unmanaged)に持つ。駆動する側(MonoBehaviour でも、別の System でも)が、時刻を書くだけで動く。
- **`IDebrisRenderer`**: 描画の境界(`Upload`・`Submit`・`Dispose`)。今の実装は `IndirectDebrisRenderer`(`RenderMeshIndirect`)。Entities Graphics への切り替えは、将来の実装として、この境界に置ける(今は作らない)。

## 影響範囲
- 製品: `SubdivideNode.cs`(Job を公開)、新しい `VoxelWorld.cs`、`VoxelChunk.cs`(部分の見方)。
- 橋: `VoxelArena.cs`(中身を作り直す)、`DebrisCore.cs`(System)、`DebrisDemo.cs`(System と描画の使い方)、`DebrisRenderer.cs`(インターフェースを実装)。
- 試験: `DebrisTests.cs`(System の使い方が変わる)、`SubdivisionTests.cs`・`VoxelChunkTests.cs`(`VoxelWorld` の試験を足す)。
- 既存の Omni のコードは変えない。

## 移行手順
1. 製品: Job の公開、`VoxelWorld`、試験。(66 件が通ること)
2. 橋: `VoxelArena` を `VoxelWorld` へ載せ替える。(66 件が通ること)
3. 橋: `DebrisMoveSystem` を `ISystem` にし、`IDebrisRenderer` を足す。(66 件が通ること)
4. Play して、撮影と負荷試験を 1 回行い、前と同じ結果(切り出す数・飛び方・書き戻せない割合)になることを確かめる。

## テスト計画
- 既存の 66 件が、すべて通る。
- 新しく足す: `VoxelWorld` の `Set`/`Get`、境目の印、球の消去(今の `VoxelArena` の結果と一致)、公開 Job で生成した箱が、`SubdivideNode` の結果と同じ、`ISystem` の System が、`World` に置くだけで動く(システムグループ以外からも)。
- 撮影・負荷試験は、前後で、同じ位置・同じ数が出ることを確かめる。

## リスクと対策
- **載せ替えで結果が変わる**: ビット列の持ち方が変わるだけで、計算は同じ。試験(特に「区画を分けても同じ」「ブロックの数が箱の体積と一致」)と、撮影で確かめる。
- **`ISystem` の中の確保**: 配列の大きさを、System の中で、Burst のまま作り直す。容量不足は、ブロックの数から、毎回確かめる。
- **Editor の共有**: Earth2 など、ほかのセッションが使う。取り込みと試験の枠を、先に頼む。

## 未決事項
- なし(対象は「全部」と決まった)。

## 合意状態
- [x] 対象: 全部(チャンクと静的な塊・生成の仕組み・動くブロックの描画)(2026-11-22)

## 結果(2026-11-22 実測)

- チャンク側も DOTS にした: 着地の書き戻し(`VoxelLandingSystem`)とメッシュの作り直し(`VoxelMeshSystem`)は Burst の `ISystem`。`VoxelWorld` を `VoxelWorldData`(singleton)として共有する。Mesh と GameObject に触るのは `VoxelArena.ApplyMeshOutput` だけ。
- 試験: `run-pcgwfc-tests` は 80 件すべて合格(`VoxelSystemTests` 5 件、`VoxelWorldTests` を含む)。
- 前後の比較(VoidDebris、切り出し半径 12 m、同じ鍵): 切り出し 24,057 個、書き戻し 24,057 個、落ち 0。
- 負荷(`stress`): 同時の数の限界は、切り出し前の実装と同じ(60 fps 相当 56,457 個、30 fps 相当 76,748 個)。落ちた数も、ほぼ同じ(r=22 で 11,747 と 12,121)。ただし r=12 の落ちは、シナリオでは 0、stress の段階では約 2,000 と、条件で変わる。
- つまずき: 作り直した結果を Mesh へ渡すとき、`UnsafeList` の見方のままの配列では Mesh が例外を出した(毎フレーム、出力が空にならず、メモリも増えた)。作業用の `NativeList` へ写して渡す形にして解消。例外が出ても出力の列は空にする(`finally`)。

## 残る不確実性

- Radial(対数レンダリング)を有効にした描画は、まだ作っていない・確かめていない(VoidDebris は通常の URP)。
- 数値は、この PC の今の値(合格の線ではない)。

