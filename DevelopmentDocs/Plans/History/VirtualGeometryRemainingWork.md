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
| plan A の残り | cluster・group を重心の二分割で作る(外周と描く三角形が約半分) | `LEVEL_STAT`、EditMode、Windows・WebGPU の Player(plane・moon・mesh) |
| R2 の残り | pool を全体の上限の中で融通する(増やす・返す) | `VirtualGeometryPagePoolTests`、`-pool4` 計測台 |

## 実装していない項目と判断

### R6 visibility buffer / R7 ソフトウェアラスタ: 採用しない(どちらも試作を計測し、ハードウェア描画より遅いか、効果が見合わなかった)

- 条件(計画): 計測で、ラスタ(三角形が画素と同じ大きさ)・PS の呼び出しが支配的と分かった場合だけ。
- 計測(2026-10-21、cluster の二分割の後、ノイズのある 300 万三角形 `mesh-bench-3m`、Game View): GPU の frame 全体が far **1.0 ms**、mid 0.85 ms、near 0.87 ms(選択 0.65 / 0.50 / 0.40、描画 0.40 / 0.55 / 0.30、2 パス目の HZB 0.39 / 0.90 / 0.93)。描かれる三角形は far 17.5 万、mid 11.9 万、near 1.5 万(二分割の前は 59 万、20 万、14 万で、frame は 1.95 / 1.21 / 2.09 ms)。**描画は frame の 3 割〜6 割で、絶対値も 0.3〜0.55 ms**。ラスタが画素大の三角形で支配されている最悪の far でも、ソフトウェアラスタで描画が半分になったとして、節約は 0.2 ms(frame の 2 割)。
- 構造上の制約: visibility buffer とソフトウェアラスタは、material の評価を画面側で行う(頂点の変換と補間を resolve で再現する)ことになり、Radial の対数写像では画面上の重心座標が物理空間の補間と一致しない(画素ごとに物理空間の光線との交差を解く必要がある)。ソフトウェアラスタの 64 bit atomic は DX12 のみで、WebGPU には無い。
- **R7 の試作と計測(2026-10-21)**: 製品の描画には使わない計測専用の pass を作った(`VirtualGeometrySoftwareRaster.compute`、`VirtualGeometryRenderFeature.SoftwareRaster.cs`、`mesh-bench-<…>-swraster`)。階層選択が詰めた可視 index の三角形のうち、bbox が 16 画素四方以内のものを、1 三角形 1 thread で深度(32 bit `InterlockedMax`)→ 三角形番号の 2 pass でラスタし、64 bit atomic は使わない(WebGPU にも置ける形)。material は評価しない。画面の大きさの深度・番号 buffer の消去を含めて測った。
  - 妥当性: 三角形番号を画素にした画像(`TestResults/VirtualGeometry/MeshBench/mesh-bench-3m-swraster/*_swraster.png`)が、ハードウェアの描画と同じ位置・大きさの球になり、far で覆った画素 47 万、取りこぼしは大きすぎて飛ばした三角形による数か所だけ。
  - 結果(300 万三角形、RTX 4060 Ti、DX12、Editor の Game View、中央値): **far はソフトウェアラスタ 0.46 ms に対しハードウェア描画 0.22 ms、mid は 0.77 ms に対し 0.30 ms、near は 0.46 ms に対し 0.46 ms**。描く三角形が約 2.7 画素と小さい far でも、この素朴な実装(tile への分けなし、1 thread 1 三角形、2 pass)はハードウェアより遅い。
- **R6 の試作と計測(2026-10-21)**: 上の R7 の三角形番号 buffer を visibility buffer として使い、resolve の kernel(`Resolve`。画素ごとに三角形番号から 3 頂点を読み、同次座標の逆行列で透視補正した重心座標を求め、八面体法線を補間して Lambert の陰影を付ける。material・texture・光源は評価しない下限)を足した(bench の `-swresolve`、`SoftwareRasterResolve`)。1 項目・1 instance・標準の(Radial でない)camera だけ。出力の画像(`*_swresolve.png`)は、ラスタした小さい三角形が法線で陰影され、大きすぎて飛ばした三角形の所が黒く抜ける形になった(resolve は動いている)。
  - 計測(同じ 300 万三角形、交互に 2 回、GPU の動作周波数の状態が揃う組で比べる): ラスタだけ far 1.00 ms(ハードウェア描画 0.36 ms)、ラスタ + resolve 1.14 ms。mid はラスタだけ 0.83 ms、+ resolve 1.10 ms(ハードウェア描画 0.36〜0.38 ms)。**resolve は 1920x1080 で +0.15〜0.3 ms**。ラスタ + resolve(material なし)の合計はハードウェア描画の約 3 倍で、material を評価するとさらに増える。overdraw で PS が支配的になる利点は、この bench の不透明な球(overdraw がほぼ 1)では測れない。
  - 判断: **R6 も採用しない**。resolve を足しても、overdraw が 1 に近い構成ではハードウェア描画に勝てない。Radial では画面上の重心座標が物理空間の補間と一致しないため(画素ごとに物理空間の光線との交差を解く必要がある)、この試作は標準 camera だけで、Radial の描画には使えない。overdraw が大きく PS が重い構成が実際に出たときに、この kernel を出発点にして測り直す。
  - 判断: **試作は採用しない**。ハードウェアに勝つには、三角形を画面の tile へ分けて 1 tile を 1 group が処理し、深度と番号を 1 つの 64 bit atomic にまとめる(DX12 のみ)といった作り込みが要り、得られる節約は far で最大でも描画の 0.2 ms(上の見積もり)。この規模では割に合わない。試作は計測の再現のために残す(scripting define `OMNI_VG_PROTOTYPES` があるときだけ組み込まれ、そのうえで計測の切替 `VirtualGeometryMeasurement.SoftwareRasterEnabled` が true のときだけ pass が出る)。
- 判断: **実装しない**。再開の条件は、(a) 描画が frame の過半かつ 1 ms を超える構成が実際に出る、または (b) material の PS が重く、overdraw が支配的になる(計測)。

### S3 四分木の選択を GPU にする: 試作で測り、採用しない(得は小さく、CPU が選んだ結果を必要とする)

- **試作(2026-10-21)**: `Assets/Developer/Prototypes/VirtualGeometry/Tests/World/QuadtreeSelectPrototype.compute` と `QuadtreeSelectPrototypeTests.cs`。平面の四分木の選択の中核(5 面の視錐台の外・画面上の大きさ)を、階層ごとの indirect dispatch(frontier を階層ごとの領域に積む。階層ごとに Prepare と Expand の 2 dispatch、21 階層で 42 回)で GPU に行わせ、倍精度の CPU 参照と選んだ Cell の集合を比べた(`run-virtual-geometry-tests` に含まれる)。階層の均し(Balance)・常駐・ヒステリシス・予算・球・接地の領域は含まない。
- **精度**: Cell の相対位置を、カメラの Cell 座標を階層ごとの整数と端数(CPU が倍精度または Logical から作る表)で受け取り、`(x − 整数 + 0.5 − 端数) × 大きさ` で求める方式は、一辺 2^25 m の平面で、カメラが原点付近・500 万 m・1200 万 m(float の ulp が 1 m の位置、端数 0.12345 m など)のどの場合も、**倍精度の参照と選んだ Cell が完全に一致**した(参照 2,059〜2,289 Cell)。絶対位置を float で求めてからカメラを引く方式も、Cell の位置が 2 の冪の倍数で float で正確なため、ほぼ一致した(カメラが地面から 0.5 m の場合だけ 1 Cell の違い)。**以前の記述「GPU では Cell の相対位置の精度を保てない」は、平面については誤りだった**(整数と端数の表を渡せば足りる)。球の Cell(立方体の面への写像と、持ち上げた原点)での精度は、この試作では確かめていない。
- **時間**: 実行して結果を待つまでの往復で 0.2〜1.0 ms(基準の消去と読み戻しだけが 0.14〜0.23 ms。Editor で、回ごとに GPU の状態が違う)。CPU の `PlanetCellSelector`(最悪の構成 244 Cell で選択 1.8〜2.2 ms)より短い見込みだが、比べたのは中核の判定だけで、Balance・常駐・予算を含む本体ではない。
- **採用しない理由**: (1) CPU は選んだ Cell の一覧を、常駐の要求・Cell の生成・配置(`PlanetCellDrawSet`)に必要とする。GPU の結果を CPU へ戻すと同期か 1 frame の遅れが入り、Cell が揃っていない frame の扱い(親を描いて子を要求する)も CPU 側に残る。(2) Balance(隣との階層差)・常駐の確認・接地の領域・予算を GPU へ移すには、隣接と常駐表の GPU 版が要り、得られるのは CPU の 1〜2 ms(Editor の Mono。IL2CPP の Player ではこれより小さい)。(3) 球は面の写像と持ち上げた原点があり、精度の確認が別に要る。
- 再開の条件: CPU の選択が Player で 1 ms を超える構成が出る、または Cell の数が桁違いに増える。そのとき、この試作の整数と端数の表の方式を出発点にする。

### 共有 page pool(R2 の残り): 実装済み(全体の上限を asset 間で融通する形)

- 形: asset ごとの pool(頂点・index の buffer)は、**全 asset の GPU 上限(`VirtualGeometryGpuBudget`)の中で大きさを融通する**。物理的に 1 つの buffer を全 asset で分ける形にはしていない(slot の大きさが asset ごとに違い、pageが連続した slot を使うため、1 つの buffer にすると変換器の変更が要る)。
  - 増やす: GPU が数える品質未達が続き、読み込み済みの page が置く slot を得られず待っている状態が 3 回の見直し(30 frame 間隔)続くと、全体の上限の残りから、いまの slot 数の 25% を増やす(buffer を作り直し、常駐 page の内容を compute で写す。`VirtualGeometryPagePool`、`VirtualGeometryGpuPage.Pool.cs`)。asset の全 page を置ける数が上限。
  - 返す: 600 frame 描かれなかった asset は、増やした分を、固定 page より後ろの slot の page を退避してから、初めの大きさまで縮める(予算を返す)。
- 検証: EditMode の `VirtualGeometryPagePoolTests`(増やしても常駐 page の内容が保たれる、描かれなくなると初めの大きさへ縮んで予算が元に戻る、全体の上限を超えて増えない)。計測台 `mesh-bench-1m-smooth-pool4`(asset の予算を 4 MB に絞る): pool が 4 → 23 MB へ 8 回増え、品質未達は 112 → 3、常駐 page は 902 と、予算を絞らない場合の 905 とほぼ同じ(絞らない場合の pool は 90 MB 確保。需要に合わせて増やす方が小さい)。

### group の分け方の品質: 改善済み(重心の再帰二分割、BuilderVersion 13)

- 内容と数値は `Assets/Developer/Prototypes/VirtualGeometry/README.md`。leaf の cluster と、簡略化した出力の cluster を、三角形の重心の再帰二分割で作るようにした。固定した頂点(group の外周)の割合が 1 段目で 35% → 26%、4 段目で 58% → 31% になり、同じ画面誤差の閾値で描く三角形が約半分、常駐 page の GPU 量が約 55% 減った。meshoptimizer の空間 cluster 化と同等のものを C# で作ったので、ネイティブ DLL の更新は要らなかった。

### ready の再計算の費用

- `RefreshGroupReady` は、node 数 N と link 数 L に対して O(N+L)、常駐が変わった frame にだけ走る(`VG.Streaming.GroupReady` の ProfilerMarker)。100 万三角形で node は約 3,000、定常の `VG.Streaming.Tick` は 0.004 ms。1 億三角形(node 約 30 万)でも数 ms の見積もり(**推定。大きな asset での計測は未実施**)。増分更新は、この marker が 1 ms を超えたときに行う。
