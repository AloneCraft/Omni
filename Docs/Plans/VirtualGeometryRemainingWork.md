# VG(Nanite 相当のメッシュ cluster)の進行と、実装していない項目の判断(2026-10-20)

計画(R-1〜R7)のうち、実装したものと、**計測の結果、いまは実装しない**と判断したもの(と、再開する条件)を分けて書く。数値は `mesh-bench-1m-smooth`(RTX 4060 Ti、100 万三角形の滑らかな球)と、EditMode の計測による。

## 実装済み

| 段 | 内容 | 検証 |
|---|---|---|
| R-1〜R3 | メッシュ版の取り込み、計測台、選択の並列化(node ごと)、2 パスの遮蔽 | `run-virtual-geometry-tests` 198 件 |
| R2 | cluster DAG の変換(誤差 ×1.25 以上)、頂点の圧縮(20 B)、page の streaming、GPU 上限の予算 | 同上、Windows・WebGPU の Player |
| R3+ | 独立判定(B+H)が既定。`ready` を CPU が常駐から求める | chain と全 1,439 フレームで一致、WebGPU の Player 合格 |
| R4 S1 | 平面を共有の単位格子の instance で描く | plane の精度 5 種、Windows・WebGPU の Player |
| R4 S2 | 球・高さ地形を、Layer の pool の頂点と Cell ごとの cluster bounds で描く。旧 cluster-source の描画経路を削除 | moon・plane・vo、EarthToMoon・Asteria・CosmicScale を Play、Windows・WebGPU の Player |
| R5 | 主光源の影を VG 自身の cluster で落とす | bench の `-shadow` |

## 実装していない項目と判断

### R6 visibility buffer / R7 ソフトウェアラスタ

- 条件(計画): 計測で、ラスタ(三角形が小さいこと)・PS の呼び出しが支配的と分かった場合だけ。
- 計測: 100 万三角形で、VG の GPU 時間は frame 全体で **約 0.47〜0.48 ms**(選択 0.10、描画 0.12〜0.25、2 パス目の HZB 0.12〜0.14)。同じ式のメッシュを UE5.8 の Nanite で測った値(描画 0.33 ms、VisBuffer 0.15〜0.17 ms)と同じ桁。選択される三角形は far 約 6.5 万 / mid 約 5.9 万 / near 約 1.2 万 で、LOD が画素より小さい三角形を選ばない(画面誤差の閾値が 1〜2 px)ため、小さい三角形が支配しない。
- 判断: **見送り**。再開の条件は、(a) 三角形が画素より小さい構成(誤差の閾値を下げる、細かい displacement)で描画が GPU 時間の過半になる、(b) 材質の PS が重く、overdraw が支配的になる、のどちらかが計測で出たとき。

### S3 四分木の選択を GPU にする

- 条件: Cell の選択の CPU 時間が frame の予算を圧迫するとき。
- 計測(`Source_SelectionAndPlacementCpuCostStaysSmallAtTheDeepestLevels`): 一辺 2^25 m の平面を地面すれすれから最大階層(20)まで選んだ最悪の構成(244 Cell、階層 2〜20)で、選択 **2.2 ms**・配置 0.5 ms(Editor の Mono。IL2CPP の Player はこれより速い)。Cell の中心のカメラ相対の計算を double の原点の覚えにして 3.3 ms から 2.2 ms にした。実際のデモ(77〜140 Cell)ではこの半分以下。
- 判断: **見送り**。再開の条件は、Player で選択が 1 ms を超える構成(複数の惑星を同時に細かく選ぶなど)が出たとき。そのときは、まず Cell の key の辞書(階層ごとの配列にする)と HashSet を減らす。

### 共有 page pool(R2 の残り)

- 現状: asset ごとに pool(頂点・index の buffer)を持つが、大きさは「全 page を同時に置ける数」と asset の予算の小さい方で、**全 asset を合わせた GPU 上限**(`VirtualGeometryGpuBudget`、Windows 1 GiB、WebGL 256 MiB)を参照数つきで予約する。asset を使わなくなると(最後の instance が無効になる)pool と予約は解放される。小さな asset は全 page が常駐するので、上限に達するのは大きな asset が多数ある場面だけ。
- 判断: **見送り**。共有 pool には、page の大きさを asset をまたいで揃える変換器の変更と、全 asset を通した退避の方針が要り、上限に達する場面が現状に無い。再開の条件は、複数の大きな asset で GPU 上限に達し、先に作った asset が page を独占して後の asset が root だけになる(`VirtualGeometryStreamingStatistics` の qualityMisses が増え続ける)ことが実際に起きたとき。

### group の分け方の品質

- 計測は `Assets/Omni/Development/VirtualGeometry/README.md`。従来の方式(共有する頂点の多い隣から順に束ねる)が、試した 4 方式(空間の二分割、入れ替えによる境の改善、Hilbert 順、隣接の幅優先で作る leaf cluster)の中で、cluster の数と固定する頂点の割合の両方で総合的に最良。**変更しない**。外周を実際に減らす本筋は、leaf の cluster を ~128 三角形で満たしたまま compact にする変換(meshoptimizer の空間 cluster 化と同等)で、これはネイティブ DLL(ソースはこの repo に無い)の更新が要る。

### ready の再計算の費用

- `RefreshGroupReady` は、node 数 N と link 数 L に対して O(N+L)、常駐が変わった frame にだけ走る(`VG.Streaming.GroupReady` の ProfilerMarker)。100 万三角形で node は約 3,000、定常の `VG.Streaming.Tick` は 0.004 ms。1 億三角形(node 約 30 万)でも数 ms の見積もり(**推定。大きな asset での計測は未実施**)。増分更新は、この marker が 1 ms を超えたときに行う。
