# Nanite の技法と VG の対応(2026-10-21)

UE 5.8 の Nanite のシェーダー(`Engine\Shaders\Private\Nanite\` と `Shaders\Private\HZB.usf`。読み取りのみ。コードは写さず、技法だけを参考にした)を読み、VG にある技法・取り入れた技法・試して採用しなかった技法を、計測つきで並べる。計測は特記なき限り、RTX 4060 Ti、DX12、Editor の Game View(1920×1080)、`-burn`(GPU の動作周波数を固定。`Assets/Omni/Development/VirtualGeometry/README.md`)、中央値。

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
| 頂点の量子化(位置は asset 共通の 21 bit 格子、法線は八面体)と cluster ごとの可変幅 | 同じ。archive(版 5)は cluster ごとに位置・UV の範囲に合わせた幅で持つ。GPU の pool は固定幅(頂点 16 B または 20 B。§2.1) |
| streaming の要求(page と優先度の float の bit 列。整数のまま並べ替え) | 同じ。1 件 8 B(§2.1) |
| 三角形 index を cluster 内の小さい番号で持つ | 同じ。cluster 内の番号を、その cluster の頂点数に必要な bit 数(平均 6 bit)で詰める。GPU の pool は page 内の頂点番号の 16 bit ×2(§2.1) |
| GPU feedback による page streaming、未読込の子は親を描く | 同じ(`VirtualGeometryStreamingController`) |
| 画素中心を覆わない rect を棄却 | 未実施(下の「未着手」) |

### 2.1 容量の形式(2026-10-21 に実装)

Nanite の可変幅の形式を、Omni の条件(位置の量子化が asset 共通でなければ段の境目で割れる、page を単位に GPU の slot へ並べる)に合う形で取り入れた。**archive(disk・ネットワーク)** と **GPU の pool** で別の形を持つ。

**archive(版 5。`VirtualGeometryPayloadCoder`)**: 頂点を cluster ごとに持ち(page の中の重複は、復号が整数で取り除く)、cluster ごとに header(26 byte)を置く。位置は asset 共通の 21 bit 格子の整数で、cluster の最小値からの差を、その cluster の範囲に必要な bit 数だけ詰める(平均 50 bit。格子が共通なので、同じ頂点は cluster・page に依らず同じ整数になり割れない)。法線は八面体 2×10 bit。UV は asset の UV の範囲が幅 2 以下なら 16 bit の格子の整数を cluster の範囲の幅で詰め(平均 23 bit)、広ければ float のまま。index は cluster 内の番号を `ceil(log2(頂点数))` bit(平均 6 bit)で詰め、差が小さい cluster は 5 bit の差分にする。版 4 の archive も読める。

| 項目 | 以前 | 今 |
|---|---|---|
| archive の page | 頂点 32 B(float)+ index 4 B | cluster ごとの可変幅。**300 万三角形で 207.7 MB → 63.9 MB(約 69% 減)**。見積り(50 万三角形): 頂点 + index の平均 12.4 B/三角形(以前 39 B/三角形) |
| 三角形 index の 5 bit 差分 | — | **cluster ごとに選ぶ**。頂点が最初に使われた順なので、これまでの最大 + 1(N)から各 index への差を 5 bit で持つ(新しい頂点は 0)。全 index の差が 32 未満に収まる cluster(見積りで 80%、三角形では 98%)だけが差分の形になり、そうでなければ番号を必要な bit 数(平均 6 bit)で詰める。index の bit 数は 18 → 15 bit/三角形に(全体で index の bit の 13.7% 減)。300 万三角形の archive は 66.4 MB → 63.9 MB |
| GPU の頂点 | 20 B(位置 63 bit、法線 32 bit、UV float ×2) | **16 B**(UV を asset の UV の範囲の 16 bit ×2)。範囲の幅が 2 を超える・範囲が無いときは 20 B。刻みは幅 / 65535(幅 1 で 8192 の texture でも 0.13 texel) |
| GPU の index | 32 bit | page 内の頂点番号を **16 bit ×2 で 1 word**(page の頂点数が 65536 以下。slot の index 数は偶数) |
| streaming の要求 | 1 件 16 B | 1 件 **8 B**(page、priority の float の bit 列。正の float は bit 列のまま整数として並べ替えられる) |

GPU の pool を固定幅にしたのは、頂点を引く shader が cluster の header を引かずに済み、描画・選択の時間を変えないため(復号は page を CPU で読んだ後に 1 回)。GPU の頂点 buffer は 1 word ずつの配列(1 頂点が 4 または 5 word)で、shader は `_VGUvRange.w` で形を分ける(`VirtualGeometryVertexInput.hlsl`、SW ラスタの compute も同じ)。archive header の予約 12 byte に UV の範囲(最小 x・y と幅)を持つ。

確認:
- 選択の統計: 100 万・300 万三角形の `-burn -unlit` で、far / mid / near の `CULL stats` と描画三角形数が、**形式の変更の前後で完全に一致**(300 万: `1765,0,331,1434` / `3121,1132,1032,957` / `3559,2337,1100,122`)。選択・描画の時間も同じ(300 万 far: draw 0.069 ms、select 0.072 ms)。
- 復号の精度(試験): 全 cluster の三角形の頂点が、位置は格子の刻みの範囲、UV は 16 bit 格子の刻みの範囲、法線は 0.5° 未満で元へ戻る。同じ頂点はどの page でも同じ値になる(割れない)。幅の広い UV は float のまま完全に一致。壊れた header(CRC は正しい)・切れた入力は `InvalidDataException`。
- UV の画像: 市松の texture を貼った `mesh-bench-1m-smooth-unlit-uvcheck`(詰めた UV)と `…-uvcheck-uvfloat`(float に固定)の画像で、差が 40 を超える画素は 640×360 のうち 30〜127(縁だけ)。archive の形式を変える前後の同じ bench の画像は、差が 40 を超える画素が 0。Lit の近景に、法線の量子化による縞は見えない。
- 試験: `run-virtual-geometry-tests` 220 件、`run-streaming-tests` 187 件が通過。Windows D3D12 と WebGPU の Player の mesh / plane / moon の受入も PASSED(Windows の mesh の画素数は形式の変更の前後で同じ、WebGPU も同様)。


## 3. 試して採用しなかった技法

| Nanite の技法 | 試作 | 結果 | 判断 |
|---|---|---|---|
| ソフトウェアラスタ: cluster 単位の group、64 bit atomic max(深度 32 bit + 三角形番号 32 bit)、bbox の edge function | `VirtualGeometrySoftwareRaster64.compute`(`-swcluster`、`-swbox<N>`、`-px<N>`)。3 頂点を三角形ごとに変換(cluster 内の頂点の共有は未実施) | 300 万三角形、far、Unlit、消去を除く。LOD 誤差 2 px(17.5 万三角形): SW 0.071 / HW 0.062 ms。1 px(25.8 万): 0.071 / 0.080。**0.5 px(38.5 万): 0.082 / 0.098**。SW の時間はほぼ一定で、HW は三角形数に比例して増える(Nanite と同じ性質)。mid・near は大きい三角形(bbox 8〜32 px)を 1 thread が走査するので SW が 2〜4 倍遅い。受け持ちを 4 px 以下に絞ると SW は far で 14 万三角形を 0.042 ms | **採用しない**。損益の分かれ目は LOD 誤差 1 px 前後で、それより粗い Omni の既定(2 px)では HW が速い。さらに visibility buffer の resolve(材質の評価。下)が要り、forward のままでは使えない |
| visibility buffer + 材質ごとの resolve(`NaniteShadeBinning.usf`) | 標準 camera・1 instance の `Resolve` kernel(`-swresolve`。材質なし) | resolve だけで +0.15〜0.3 ms。ラスタ + resolve はハードウェア描画の約 3 倍 | **採用しない**。overdraw がほぼ 1 の構成では勝てない。Radial の warp では重心座標が合わない |
| 64 bit atomic | Unity の DXC で `#pragma require int64bufferatomics` と `RWStructuredBuffer<uint64_t>` + `InterlockedMax` が動くことを確認 | DX12 で動作(WebGPU は 64 bit atomic が無いので 32 bit の 2 pass が必要) | SW ラスタを採用しないので、使わない |

| 階層の枝刈り(見える分だけを処理する選択。Nanite の BVH の走査と同じ目的) | 細分化した group の一覧(RefineGroups が atomic で積む)→ 各 group の入力 cluster(CSR の表)だけを判定 → 選択した cluster の一覧だけを割り当て・2 パス目の判定へ。全 cluster を走査せず、見えていた印は frame ごとに増える値(stamp)で表した。HLSL と C# で実装し、**遮蔽の統計と描いた三角形が従来方式と完全に一致**することを確認した | 300 万三角形(4.8 万 cluster)の選択(1 パス目): 従来 0.048 / 0.066 / 0.057 ms に対し 0.053 / 0.073 / 0.067 ms で**遅い**(dispatch が 2 回増えるため)。1000 万三角形(16 万 cluster): 従来 0.112 / 0.123 / 0.113 に対し 0.100 / 0.117 / 0.110 ms(約 3〜10% 減)。2 パス目は 0.017〜0.022 → 0.015〜0.018 ms | **採用しない**(コードは戻した)。選択の時間の支配項は cluster の走査ではなく、dispatch の数(約 7 回、1 回 3〜5 µs)と、全 group を判定する RefineGroups(1000 万三角形で約 0.035 ms)だった。先の「dispatch を 1/8 にすると 0.062 → 0.030 ms」は、何も選ばれなくなって後段が空になった分も含む過大な見積もりだった |
| group の chunk 棄却(RefineGroups の前に、段ごとに Morton 順の 64 個ずつの chunk を境界の球と最大誤差で棄却し、残りだけを判定する。Nanite の階層の枝刈りと同じ目的) | `CullChunks`(chunk × instance)→ `RefineChunks`(残った chunk を indirect dispatch)。chunk の表は page の作成時に CPU で作り、LevelNodes の中を Morton 順に並べ直す(各 group の判定は独立なので結果は変わらない)。cluster が 10 万以上の page だけ | 1000 万三角形(16 万 cluster): **遮蔽の統計は従来と完全に一致**。選択(1 パス目)は chunk あり far 0.181 / mid 0.158 / near 0.147 ms、なし far 0.178・0.189 / mid 0.197・0.163 / near 0.183・0.169 ms。mid・near で 0.02〜0.03 ms 減って見えるが、同じコードの HZB(2 パス目)が 0.048〜0.068 ms とぶれる(他セッションが GPU を使っていた)ので、**ノイズの範囲** | **採用しない**(コードは戻した)。再計測は、GPU を専有でき、動作周波数を固定できる環境(管理者権限の `nvidia-smi -lgc`)で行う |
| 画素中心を覆わない rect の cluster を棄却する(Nanite の `GetScreenRect`、約 5% の cluster を減らすとある) | `Occluded()` に判定を足した | 100 万・300 万三角形とも、遮蔽の統計が従来と**完全に同じ**(LOD 誤差 2 px では、cluster は画素より十分に大きく、該当する cluster が無い) | **採用しない**(効果が無いので戻した) |

## 4. 未着手

- **BVH(4 分岐のノード、子ごとに LOD の最大・最小誤差と境界)で group の判定そのものを枝刈りする**(`NaniteHierarchyTraversal.usf`)。作らない。理由は上限が計測で決まっているため: 枝刈りで減らせるのは全 group を判定する RefineGroups だけで、その時間は 300 万三角形で約 0.014 ms、1000 万で約 0.035 ms(`-rep1` の差分)。1000 万の選択は frame(約 0.23 ms)の 5 割弱で、残りは約 7 回の dispatch の起動・同期(1 回 3〜5 µs)が下限。BVH の段ごとの dispatch はこの下限を増やす。段が 2 つの BVH にあたる chunk 棄却(§3)は、統計が一致し、時間の差は計測のノイズの範囲だった。persistent thread で 1 回にまとめる Nanite の形は、WebGPU で前進が保証されないので使えない。
- `GatherLODRed` による 4x4 の深度の読み(今の読みは 2x2 の `Load` 4 回で、同等)。
- 材質ごとの cluster 内の範囲。

## 5. UE との同条件の比較(2026-10-21 に取れた)

UE 5.8(`G:\UE\NaniteBench`)の再計測は、3 回目で、GPU の動作周波数を保つ負荷をかけて取れた。1・2 回目は、UE が他セッションの UE と競合して起動途中で止まった、GPU の動作周波数の中央値が 210 MHz で `Nanite::DrawGeometry` が 1.0〜7.3 ms と膨らんだ、で使えなかった。

方法: 別の負荷として、WebGPU の compute を Worker から流し続けるページ(`G:\UE\NaniteBench\Scripts\gpu_burn.html`。使用率を約 4 割にする)をブラウザで動かしたまま、UE を単独で起動して `profile_maps.py`(PIE で 75 秒落ち着かせてから `ProfileGPU` を各マップ 5 回)を流した。計測中の GPU の動作周波数は中央値 **1785 MHz**(p10 1050 MHz、最大 2535 MHz 超)、使用率の中央値 38%。この負荷は UE の pass と時間を分け合うので、UE の値は「各マップ 5 回の最小・中央値」で見る(負荷が重なると増えるだけなので、最小が真値に近い)。

UE 5.8 の Nanite(100 万三角形の滑らかな球、内部解像度 914×459、`ProfileGPU`、ms):

| | far | mid | near |
|---|---|---|---|
| `Nanite::DrawGeometry`(最小 / 中央値) | 0.257 / 0.282 | 0.339 / 0.354 | 0.346 / 0.359 |
| うち `NodeAndClusterCull`(中央値) | 0.069 | 0.087 | 0.096 |
| うち `Nanite::Streaming`(中央値) | 0.081 | 0.084 | 0.084 |

2026-10-20 の値(`DrawGeometry` 0.33 ms、`NodeAndClusterCull` 0.043 ms/パス)と同じ範囲で、**当時の値は、動作周波数が高い状態で取れていた**と確認できた。

VG(同じメッシュ、1920×1080、`-burn -unlit`、選択 + 描画 + HZB + 2 パス目の選択の合計): far 約 0.11 / mid 約 0.17 / near 約 0.14 ms。Nanite の `DrawGeometry`(0.26〜0.36 ms)と並べると、**VG は約 2 倍速い**。ただし、(a) VG は Unlit(材質の画素 shader を除く)、Nanite の `DrawGeometry` も材質を評価しない(VisBuffer まで)ので対応する、(b) 内部解像度は VG が 1920×1080 で Nanite の 914×459 より画素が約 5 倍多い(VG に不利)、(c) Nanite は `Nanite::Streaming`(約 0.08 ms)を含み、VG の合計は streaming の確認(feedback の読み戻し)を含まない(VG に有利)。streaming を除いても Nanite は 0.18〜0.28 ms で、VG が速い。UE 側は、他の負荷と時間を分け合っているので、実際はもう少し小さい可能性がある(最小値を使って緩和した)。「4〜5 倍遅い」は、この比較で完全に否定された。

補足: 同じ日に、別のセッションが ffmpeg の OpenCL(使用率 98%)を負荷にして UE を計測し、`Nanite::DrawGeometry` が 0.82〜0.86 ms になった(Unity の開発用 README に記録)。負荷が GPU をほぼ埋めると、UE の pass が負荷と時間を分け合って上振れする。この回の負荷は使用率 38% で、値は 2026-10-20 の 0.33 ms と一致した。負荷を軽くするほど値が下がる向きは同じなので、真の値は最小値(0.26〜0.35 ms)かそれ以下と読む。VG は競合の無い状態で測っているので、UE に不利な比較(UE の方が遅く見える側)に偏っているかは、UE 内で毎フレームの負荷を足す(同じ pass の中で周波数を保つ)方法で確かめるのが確実。

## 6. 現在の位置(Nanite との比較)

100 万三角形の滑らかな球、1920×1080、`-burn -unlit`: 選択 + 描画 + HZB(2 パス目)+ 選択(2 パス目)は far 約 0.11、mid 約 0.17、near 約 0.14 ms(300 万三角形のノイズ球は far 約 0.18、10M は約 0.23)。Nanite の `DrawGeometry` は 0.33 ms(2026-10-20、UE 5.8、内部解像度 914×459、streaming 約 0.085 ms を含む。動作周波数の条件は不明)。上の第 5 節のとおり、UE を周波数を保った条件で取り直した結果、**VG は約 2 倍速い**(VG 0.11〜0.17 ms、Nanite の `DrawGeometry` 0.26〜0.36 ms)。
