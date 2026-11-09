# Nanite の技法と VG の対応(2026-10-21)

UE 5.8 の Nanite のシェーダー(`Engine\Shaders\Private\Nanite\` と `Shaders\Private\HZB.usf`。読み取りのみ。コードは写さず、技法だけを参考にした)を読み、VG にある技法・取り入れた技法・試して採用しなかった技法を、計測つきで並べる。計測は特記なき限り、RTX 4060 Ti、DX12、Editor の Game View(1920×1080 との記載だが元 Unity 計測ログ未確認)、`-burn`(GPU の動作周波数の維持を試みた。`Assets/Omni/Development/VirtualGeometry/README.md`)、中央値。

## 1. 取り入れた技法(計測で効果を確認し、既定で有効)

| Nanite の技法 | VG での実装 | 効果 |
|---|---|---|
| HZB の構築を複数段まとめにする(`HZB.usf`: 1 group が 16x16 を受け持ち、groupshared で 3〜4 段を 1 dispatch で作る) | `VirtualGeometryHzb.compute` の `BuildMips`(storage texture は 4 つまで。WebGPU の上限) | 2 パス目の HZB 構築 far 0.072 → 0.042 ms(dispatch 11 回 → 4 回)。遮蔽の統計は従来方式(`-hzblegacy`)と完全に一致 |
| HZB の mip 0 を画面の半分の解像度にする | `Occluded()` と HZB 構築。1 texel = 深度 2x2 の最遠 | 2048² → 1024²。構築 0.042 → 0.039〜0.046 ms(1m-smooth)。遮蔽の統計は同じ |
| 可視 cluster の一覧に atomic の連番で積み、後段を indirect dispatch(`EmitVisibleCluster`、`CalculateSafeRasterizerArgs`) | `AssignOutputs` が一覧へ積み、`FinalizeRows` が引数を書き、`CopyIndicesList` が件数だけ起動 | 300 万三角形: 選択(1 パス目)0.097 → 0.062、(2 パス目)0.056 → 0.013 ms(far)。全 cluster ぶんの group の起動をやめたため。統計は従来方式(`-copyall`)と完全に一致 |

Player の確認(2026-10-21、隔離クローンでビルド): Windows D3D12 は plane・moon・mesh とも PASSED で、数値は従来と同じ(Left_embed10 0.002545 mm など)。WebGPU(Chrome 系の built-in ブラウザ、RTX 4060 Ti)は plane・moon・mesh とも PASSED。**落とし穴**: HZB の複数段構築で、mip の数が足りず書かない出力スロットを同じ mip に重ねて結ぶと、WebGPU は "Writable storage texture binding aliasing" で dispatch を含む command buffer ごと無効にし、遮蔽を使う mesh が何も描かれなくなった(DX12 では起きない)。書かないスロットにも、互いに別の mip を結ぶ。

## 2. 既に同じ技法を使っていたもの

| Nanite の技法 | VG |
|---|---|
| cluster の DAG と、group ごとの誤差の単調性、「親は粗すぎ、自分は十分細かい」で作る 1 本の cut(`SmallEnoughToDraw`) | 同じ。`VirtualGeometryBuilder`、`VirtualGeometrySelect.compute`(独立判定 B+H) |
| 2 パスの遮蔽(前フレームに見えた物を描く → 今フレームの HZB で残りを判定) | 同じ。`SelectClusters` / `SelectDeferred` |
| cluster ごとの独立した LOD 判定 | 同じ(独立判定。ヒステリシスつき) |
| 頂点の量子化(位置は asset 共通の 21 bit 格子、法線は八面体)と cluster ごとの可変幅 | 同じ。archive(版 6)も GPU の pool も、cluster ごとに位置・UV の範囲に合わせた幅で持つ。頂点の shader が bit 列から直接読む(§2.1) |
| streaming の要求(page と優先度の float の bit 列。整数のまま並べ替え) | 同じ。1 件 8 B(§2.1) |
| 三角形 index を cluster 内の小さい番号で持つ | 同じ。cluster 内の番号を、その cluster の頂点数に必要な bit 数(平均 6 bit)か、5 bit の差分で詰める。GPU の compute が bit 列から読む(§2.1) |
| GPU feedback による page streaming、未読込の子は親を描く | 同じ(`VirtualGeometryStreamingController`) |
| 画素中心を覆わない rect を棄却 | 未実施(下の「未着手」) |

### 2.1 容量の形式(2026-10-21 に実装)

Nanite と同じく、頂点を **cluster ごとの可変幅**で持ち、**GPU の pool にも符号化したまま置く**(`VirtualGeometryPayloadCoder`、`VirtualGeometryPackedDecode.hlsl`)。archive(版 6)の page は、GPU がそのまま 1 語(32 bit)ずつ読める並びで、file の page をそのまま pool の slot へ置く。

形式(page 1 つ): cluster の数・flags、cluster ごとの record(8 語: 頂点数・index 数、データの開始位置、位置と UV の幅の bit 数、index の形、位置の最小、UV の最小、1 頂点の bit 数)、cluster ごとのデータ(それぞれ語の境目から)。
- **位置**: asset 共通の 21 bit 格子の整数(archive の bounds)。cluster の最小値からの差を、その cluster の範囲に必要な bit 数だけ詰める(平均 50 bit)。格子が共通なので、同じ頂点は cluster・page に依らず同じ整数になり、段の境目で割れない。
- **法線**: 八面体 2×10 bit。**UV**: asset の UV の範囲が幅 2 以下なら 16 bit の格子の整数を cluster の範囲の幅で詰める(平均 23 bit)。広いか範囲が無ければ float のまま。
- **index**: cluster 内の番号を `ceil(log2(頂点数))` bit(平均 6 bit)。**5 bit 差分**の形は、頂点が最初に使われた順なので「これまでの最大 + 1(N)」からの差を 5 bit で持つ(新しい頂点は 0)。全 index の差が 32 未満に収まり、checkpoint(32 個ごとの N、9 bit。GPU が block の先頭から並列に読む)を含めても小さい cluster だけがこの形になる(見積りでは cluster の 80%、index の bit の 12% 減)。「基準 + 5 bit 差分 ×2」(三角形ごとの基準)は、頂点順を変えなければ収まる cluster が 26% で、index の bit の減り方は 5% だったので採用しなかった。
- **頂点の shader**: visible index は `(cluster の番号 << 9) | cluster 内の頂点番号`。cluster の表(page の番号と page 内の cluster の番号)→ page table(page の先頭の語)→ record → 頂点の bit 列、の順に引いて復号する。index を作る `CopyIndices` は、record から bit 幅を読んで index を書く。
- **streaming 要求**: 1 件 8 B(page と priority の float の bit 列。正の float は整数のまま並べ替えられる)。

固定幅の pool(頂点 16 B または 20 B、index 16 bit ×2 を別々の buffer に置く。archive の page を CPU で復号して上げる)も残してある。版 4 の archive は固定幅の pool だけ。`VirtualGeometryDiagnostics.PackedGpuPool`(bench の `-fixedpool`)で切り替えて比べられる。

| 項目 | 以前(版 4。固定幅) | 今(版 6) |
|---|---|---|
| archive の page(300 万三角形) | 207.7 MB | **64.6 MB(約 69% 減)** |
| GPU の pool(300 万三角形、常駐 page 数は同じ) | 240 MB | **76 MB(約 68% 減)**。100 万三角形で 78 → 25 MB |
| streaming の要求 | 1 件 16 B | 1 件 8 B |

確認:
- 選択の統計: 100 万・300 万三角形の `-burn -unlit` で、far / mid / near の `CULL stats` と描画三角形数が、固定幅の pool と**完全に一致**(300 万: `1765,0,331,1434` / `3121,1132,1032,957` / `3559,2337,1100,122`)。
- 画像: 市松の texture を貼った `mesh-bench-1m-smooth-unlit-uvcheck` の far / mid / near が、固定幅の pool の画像と**1 画素も違わない**(差が 40 を超える画素 0)。UV を詰めた形と float の形の画像の差も縁だけ(30〜127 画素)。Lit の近景に、法線の量子化による縞は見えない。
- 時間(300 万、`-burn -unlit`、交互に 2 回): draw は packed 0.072 / 0.108 / 0.062 ms、固定幅 0.070 / 0.109 / 0.063 ms で**同じ**(頂点の復号は cluster の record が cache に載るので増えない)。select(`CopyIndices` を含む)は far 0.097〜0.101 対 0.087〜0.090 ms、mid 0.111 対 0.100〜0.104 ms で、+0.01 ms 程度。差分の復号を 1 thread にした最初の版は +0.03〜0.085 ms だったので、checkpoint を足して三角形ごとに並列にした。
- 試験: `run-virtual-geometry-tests` 227 件(pool の試験は packed と固定幅の両方)、`run-streaming-tests` 187 件。復号の精度(位置は格子の刻み、UV は 16 bit 格子の刻み、法線は 0.5° 未満)、同じ頂点がどの page でも同じ値になること、壊れた header・checkpoint の拒否、版 4 の読み込みを含む。
- Player(packed): Windows D3D12 と WebGPU の mesh / plane / moon の受入が PASSED(mesh の画素数は固定幅のときと同じ)。

### 2.2 階層の枝刈り(chunk の BVH。2026-10-21 に実装)

Nanite の階層(BVH)は、node の LOD の範囲と境界から、見る必要が無い部分木を飛ばす。VG の独立な判定は group ごとに 1 回の dispatch(`RefineGroups`)で全 group を判定するので、同じ目的の 2 段の階層を、**dispatch を増やさずに**足した。
- 段 1 以上の group を、段の中で Morton 順(中心の空間の並び)に並べ替え、64 個ずつの chunk にする(`VirtualGeometryHierarchy.BuildGroupChunks`)。chunk ごとに、members の境界を含む球と誤差の最大(root を含む chunk は最大値にして必ず判定させる)を持つ。
- `RefineGroups` は 1 thread group が 1 chunk を受け持つ。chunk の誤差の最大 ÷ chunk の球の手前の端までの距離(= members の画面上の誤差の上限。members の球は chunk の球の中なので、距離は下限、誤差は上限になり、上限は必ず members の `ScreenError` 以上)が閾値(ヒステリシスの下側)以下なら、どの group も細分化を望まないので、1 つずつ判定せずに戻る。望まない group は何も書かない(refine の印は 0 のまま)ので、結果は変わらない。
- 確認: 試験で、ランダムな camera・拡大について、chunk の上限が members のどの `ScreenError` も下回らないこと、並べ替えが段ごとの置換であること、root の chunk が必ず判定されること。bench で、300 万・1000 万三角形の far / mid / near の `CULL stats` と描画三角形数が、枝刈りの有無で**完全に一致**。
- 時間(`-burn -unlit`): 300 万三角形は差が無い(select far 0.100 / 0.109 ms 対 0.101 / 0.105 ms。`RefineGroups` を 10 回続ける計測でも 1 回 0.026 ms で同じ。この時間は dispatch の起動と同期の下限で、判定の中身ではない)。1000 万三角形は select が far 0.134 対 0.155、mid 0.141 対 0.178、near 0.154 対 0.172 ms(枝刈りありが 0.02〜0.04 ms 速い)。ただし `RefineGroups` を 10 回続ける計測では差が見えず(0.61〜0.84 対 0.63〜0.70 ms)、測定のぶれ(±0.03 ms)と同じ大きさ。
- 判断: 結果が厳密に同じで害が無いので、既定で有効(`VirtualGeometryDiagnostics.GroupChunkPrune`、bench の `-noprune` で無効)。効果は 1000 万三角形で select の 1 割強。それ以上は、dispatch の起動と同期の下限(約 7 回 × 3〜5 µs)が支配するので、段を増やしても、この下限は減らない(増えると見込まれる)。Nanite の persistent thread による 1 回の走査は、WebGPU で前進が保証されないので使えない。

## 3. 試して採用しなかった技法

| Nanite の技法 | 試作 | 結果 | 判断 |
|---|---|---|---|
| ソフトウェアラスタ: cluster 単位の group、64 bit atomic max(深度 32 bit + 三角形番号 32 bit)、bbox の edge function | `VirtualGeometrySoftwareRaster64.compute`(`-swcluster`、`-swbox<N>`、`-px<N>`)。3 頂点を三角形ごとに変換(cluster 内の頂点の共有は未実施) | 300 万三角形、far、Unlit、消去を除く。LOD 誤差 2 px(17.5 万三角形): SW 0.071 / HW 0.062 ms。1 px(25.8 万): 0.071 / 0.080。**0.5 px(38.5 万): 0.082 / 0.098**。SW の時間はほぼ一定で、HW は三角形数に比例して増える(Nanite と同じ性質)。mid・near は大きい三角形(bbox 8〜32 px)を 1 thread が走査するので SW が 2〜4 倍遅い。受け持ちを 4 px 以下に絞ると SW は far で 14 万三角形を 0.042 ms | **採用しない**。損益の分かれ目は LOD 誤差 1 px 前後で、それより粗い Omni の既定(2 px)では HW が速い。さらに visibility buffer の resolve(材質の評価。下)が要り、forward のままでは使えない |
| visibility buffer + 材質ごとの resolve(`NaniteShadeBinning.usf`) | 標準 camera・1 instance の `Resolve` kernel(`-swresolve`。材質なし) | resolve だけで +0.15〜0.3 ms。ラスタ + resolve はハードウェア描画の約 3 倍 | **採用しない**。overdraw がほぼ 1 の構成では勝てない。Radial の warp では重心座標が合わない |
| 64 bit atomic | Unity の DXC で `#pragma require int64bufferatomics` と `RWStructuredBuffer<uint64_t>` + `InterlockedMax` が動くことを確認 | DX12 で動作(WebGPU は 64 bit atomic が無いので 32 bit の 2 pass が必要) | SW ラスタを採用しないので、使わない |

| 階層の枝刈り(見える分だけを処理する選択。Nanite の BVH の走査と同じ目的) | 細分化した group の一覧(RefineGroups が atomic で積む)→ 各 group の入力 cluster(CSR の表)だけを判定 → 選択した cluster の一覧だけを割り当て・2 パス目の判定へ。全 cluster を走査せず、見えていた印は frame ごとに増える値(stamp)で表した。HLSL と C# で実装し、**遮蔽の統計と描いた三角形が従来方式と完全に一致**することを確認した | 300 万三角形(4.8 万 cluster)の選択(1 パス目): 従来 0.048 / 0.066 / 0.057 ms に対し 0.053 / 0.073 / 0.067 ms で**遅い**(dispatch が 2 回増えるため)。1000 万三角形(16 万 cluster): 従来 0.112 / 0.123 / 0.113 に対し 0.100 / 0.117 / 0.110 ms(約 3〜10% 減)。2 パス目は 0.017〜0.022 → 0.015〜0.018 ms | **採用しない**(コードは戻した)。選択の時間の支配項は cluster の走査ではなく、dispatch の数(約 7 回、1 回 3〜5 µs)と、全 group を判定する RefineGroups(1000 万三角形で約 0.035 ms)だった。先の「dispatch を 1/8 にすると 0.062 → 0.030 ms」は、何も選ばれなくなって後段が空になった分も含む過大な見積もりだった |
| group の chunk 棄却(RefineGroups の前に、段ごとに Morton 順の 64 個ずつの chunk を境界の球と最大誤差で棄却し、残りだけを判定する。Nanite の階層の枝刈りと同じ目的) | `CullChunks`(chunk × instance)→ `RefineChunks`(残った chunk を indirect dispatch)。chunk の表は page の作成時に CPU で作り、LevelNodes の中を Morton 順に並べ直す(各 group の判定は独立なので結果は変わらない)。cluster が 10 万以上の page だけ | 1000 万三角形(16 万 cluster): **遮蔽の統計は従来と完全に一致**。選択(1 パス目)は chunk あり far 0.181 / mid 0.158 / near 0.147 ms、なし far 0.178・0.189 / mid 0.197・0.163 / near 0.183・0.169 ms。mid・near で 0.02〜0.03 ms 減って見えるが、同じコードの HZB(2 パス目)が 0.048〜0.068 ms とぶれる(他セッションが GPU を使っていた)ので、**ノイズの範囲** | **この版(CullChunks と RefineChunks の 2 回の dispatch)は採用しない**(コードは戻した)。dispatch を増やさず 1 回の `RefineGroups` の中で chunk を判定する版は §2.2 で採用。再計測は、GPU を専有でき、動作周波数を固定できる環境(管理者権限の `nvidia-smi -lgc`)で行う |
| 画素中心を覆わない rect の cluster を棄却する(Nanite の `GetScreenRect`、約 5% の cluster を減らすとある) | `Occluded()` に判定を足した | 100 万・300 万三角形とも、遮蔽の統計が従来と**完全に同じ**(LOD 誤差 2 px では、cluster は画素より十分に大きく、該当する cluster が無い) | **採用しない**(効果が無いので戻した) |

## 4. 実施しないと決めたもの(測定の結果)

- **`GatherLODRed` による 4x4 の深度の読み**: UE の `GatherLODRed` は、HZB の指定した mip を 1 回の gather で読む。HLSL(DX12 の SM 5.0〜6.x)にも WGSL の `textureGather` にも、mip を指定する gather は無く、gather は mip 0 だけを読む。今の読みは 2x2 の `Load` 4 回で、読む量は同じ。時間の余地も無い: 遮蔽の 2 パス目の判定(`SelectDeferred`、HZB の読みを含む)は 0.026 ms で、`RefineGroups` の 1 回(判定がほとんど無い場合を含めて 0.026 ms)と同じ。これは dispatch の起動と同期の下限で、読みの数では変わらない(300 万三角形、`-burn -unlit`、遮蔽ありの select 2 パス目 0.025〜0.027 ms)。
- **材質ごとの cluster 内の範囲**(1 つの cluster に複数の材質の三角形を入れる): cluster を材質ごとの三角形の集合から作る今の形で、材質の境目が cluster を空にする量を測った。球を 1 / 4 / 8 / 16 / 32 の材質に分けて(1 つの材質の領域を 40 / 12 / 6 / 3 quad 四方まで細かくして)、段 0 の cluster の数は理想(三角形数 ÷ 64)の 1.000 / 1.003 / 1.003 / 1.003 / 1.016 倍、32 三角形以下の cluster は全体の 0.1〜1.4%。cluster は材質の三角形全体を Morton 順に 64 個ずつ切るので、空きは材質ごとに高々 1 つで、領域の細かさには依らない。範囲を持たせて減らせるのは、材質が cluster の数に比べて多い(1 つの材質が 64 三角形未満になる)mesh だけで、その代わり record・index の数え方・引数の行(材質ごと)が全部変わる。得られる量が最大でも 1〜2% なので、実施しない。
- **ソフトウェアラスタ(§3)**: 試作は固定幅の pool の頂点を読む。符号化したまま置く pool では対象外(`-fixedpool` で計測する)。採用しない判断(§3)は変わらない。

## 5. UE との同条件の比較(2026-10-21 に取れた)

UE 5.8(`G:\UE\NaniteBench`)の再計測は、3 回目で、GPU の動作周波数を保つ負荷をかけて取れた。1・2 回目は、UE が他セッションの UE と競合して起動途中で止まった、GPU の動作周波数の中央値が 210 MHz で `Nanite::DrawGeometry` が 1.0〜7.3 ms と膨らんだ、で使えなかった。

方法: 別の負荷として、WebGPU の compute を Worker から流し続けるページ(`G:\UE\NaniteBench\Scripts\gpu_burn.html`。使用率を約 4 割にする)をブラウザで動かしたまま、UE を単独で起動して `profile_maps.py`(PIE で 75 秒落ち着かせてから `ProfileGPU` を各マップ 5 回)を流した。計測中の GPU の動作周波数は中央値 **1785 MHz**(p10 1050 MHz、最大 2535 MHz 超)、使用率の中央値 38%。この負荷は UE の pass と時間を分け合うので、UE の値は「各マップ 5 回の最小・中央値」で見る(負荷の影響を受ける可能性があり、最小値が真値に近いかは未確認)。

UE 5.8 の Nanite(100 万三角形の滑らかな球、内部解像度 914×459、`ProfileGPU`、ms):

| | far | mid | near |
|---|---|---|---|
| `Nanite::DrawGeometry`(最小 / 中央値) | 0.257 / 0.282 | 0.339 / 0.354 | 0.346 / 0.359 |
| うち `NodeAndClusterCull`(中央値) | 0.069 | 0.087 | 0.096 |
| うち `Nanite::Streaming`(中央値) | 0.081 | 0.084 | 0.084 |

2026-10-20 の値(`DrawGeometry` 0.33 ms、`NodeAndClusterCull` 0.043 ms/パス)と同じ範囲で、当時の値が高い動作周波数で得られたかは、当時の周波数記録がないため確定できない。

VG(同じメッシュ、1920×1080 と記録、元 Unity 計測ログ未確認、`-burn -unlit`、選択 + 描画 + HZB + 2 パス目の選択の合計): far 約 0.11 / mid 約 0.17 / near 約 0.14 ms。Nanite の `DrawGeometry`(0.26〜0.36 ms)との単純比では約 2 倍の差だが、同条件比較ではない。ただし、(a) VG は Unlit(材質の画素 shader を除く)、Nanite の `DrawGeometry` も材質を評価しない(VisBuffer まで)ので対応する、(b) Nanite は 914×459、VG は 1920×1080 との記載があるが元 Unity 計測ログ未確認（1920×1080 なら画素数は約 5 倍）、(c) Nanite は `Nanite::Streaming`(約 0.08 ms)を含み、VG の合計は streaming の確認(feedback の読み戻し)を含まない(VG に有利)。streaming を単純に引いた参考値は 0.18〜0.28 ms だが、同一条件の速度差は確定できない。UE 側は外部負荷との競合が値に影響した可能性があり、最小値も競合のない値とは確認できない。旧「4〜5 倍遅い」は現行の優劣として採用しない。

補足: 同じ日に、別のセッションが ffmpeg の OpenCL(使用率 98%)を負荷にして UE を計測し、`Nanite::DrawGeometry` が 0.82〜0.86 ms になった(Unity の開発用 README に記録)。負荷が GPU をほぼ埋める条件では、UE の pass が負荷と時間を分け合い上振れした可能性がある。この回の負荷は使用率 38% で、値は 2026-10-20 の 0.33 ms と一致した。負荷を軽くするほど値が下がる向きは同じなので、最小値(0.26〜0.35 ms)も競合なしの真値と断定できない。VG 側の競合有無は原ログとの対応を含め未確認であり、UE に不利な比較(UE の方が遅く見える側)に偏っているかは、UE 内で毎フレームの負荷を足す(同じ pass の中で周波数を保つ)方法で確かめるのが確実。

ローカルの `TestResults/VirtualGeometry/MeshBench/mesh-bench-1m-smooth-burn-unlit/result.json` は 2026-10-21 00:20 UTC の実行が FAILED で、全視点の描画数が 0。この実行から上記の比較値は検証できない。別条件の成功結果とは区別する。

## 6. 現在の位置(Nanite との比較)

100 万三角形の滑らかな球、1920×1080 と記録（元 Unity 計測ログ未確認）、`-burn -unlit`: 選択 + 描画 + HZB(2 パス目)+ 選択(2 パス目)は far 約 0.11、mid 約 0.17、near 約 0.14 ms(300 万三角形のノイズ球は far 約 0.18、10M は約 0.23)。Nanite の `DrawGeometry` は 0.33 ms(2026-10-20、UE 5.8、内部解像度 914×459、streaming 約 0.085 ms を含む。動作周波数の条件は不明)。上の第 5 節のとおり、UE を周波数を保った条件で取り直した結果、**単純比較値**は VG 0.11〜0.17 ms、Nanite の `DrawGeometry` 0.26〜0.36 ms だが、条件差があり優劣は未確定。
