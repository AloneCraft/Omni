# 惑星用格子と汎用archiveの境界接続比較

2026-10-26。G:/Unity/6.6/Omni、branch 0.1.0、HEAD 27ce45848d14d47ed933a43ff6a1b878f8263a09。
ユーザーの追加要求に対する読取調査・隔離CPU検証。惑星製品ソース、shader、既存スカート、Scene/設定は変更していない。Editor/GPU/画像検証は実施していない。

## Fact: 入力と生成経路

`PlanetLayerSource.CellQuads=64`、`ClusterQuads=8`。明示指定でCellのN=8/16も扱う。Cellとclusterの8×8を区別する。

`PlanetCellFrame.TryCreate` はcube面と整数Cell座標からLogical原点と中心正接を作る。`PlanetCellMeshBuilder.ComputeGrid/SpherePoint` は等角格子の差分をdoubleで求め、`IPlanetHeightProvider.SampleHeightMeters(direction, spacing)` の高さを足して、Cell局所float頂点へ変換する。高さ正本は同じ引数の再生成で不変である必要がある。spacingによる帯域制限があるため、異LODの高さが常に同じという契約ではない。

通常経路は `PlanetHeightTerrainSource.BuildCell/GenerateSlots` → `VirtualGeometryClusterSource.StoreSlot` → 32B頂点poolへ直接コピー。共有pageの `PlanarGridPage` は格子/indexを提供し、Cell内の汎用LOD簡略化はしない。動的頂点の通常shader入口は非圧縮頂点とmorphを使う。汎用 `VirtualGeometryBuilder.QuantizePositions` と `VirtualGeometryStreamCodec` の位置量子化を連続して通る構成ではない。

`PlanetHeightTerrainSource.PackedTerrain` は既定falseの別の明示opt-inで、共有indexとN=8/16を必要とする。12B poolの `PlanetPackedTerrainCodec` はslotのminimum/extentを使うunorm16位置で、exact slotは32Bを保持する。`PlanetTerrainVertexPool.TryStore` は全slot頂点（boundsはskirtを含む）から範囲を作る。この圧縮に厳密なarchive間境界規約があるとは扱わない。

## CPU検査の方法

この専用TempでRuntime/Editor/Testsを現ソースから再コンパイルし、.NET 10 x64で実行。入力の同一性にはfloat位置の丸めキーを使わず、cube面の整数座標から求めた共有点IDを使う。Cell原点間の差はLogicalで求めてからdoubleへ変換し、局所float頂点を同じanchorで比較する。巨大な絶対位置のfloat加算は行わない。

skirtDepth=2mの通常の全slot頂点を実際に生成するが、評価する点は常に `index < (N+1)^2` の地表格子。境界辺もその格子から列挙する。親参照も地表格子頂点だけを使う。スカートを生成しない/無効にする変更はしていない。packed codecの範囲だけは実製品と同じくskirtを含めるが、比較位置は地表本体だけである。

## 結果: 同LODの数学的標本と局所float

各面L2の4×4 Cell、6面合計96 Cell、同じ非定数合成高さを使った。全向きの境界を列挙し、各有向辺に逆向きの辺が1本ずつ存在することを確認した。

| N / 半径 | 共有点対 | 球面double差の最大 | 地表local floatを共通anchorへ戻した差の最大 |
|---|---:|---:|---:|
| 8 / 128 m | 1,908 | 4.2633e-14 m | 2.4369e-6 m |
| 64 / 128 m | 12,660 | 4.9228e-14 m | 2.4369e-6 m |
| 8 / 1,737,400 m | 1,908 | 6.5854e-10 m | 0.04397645 m |

N=8は3,072有向辺、N=64は24,576有向辺を検査。98か所の3 Cell以上が集まる点を含む。同LODの標本対応・辺構造の対応は確認できたが、独立の局所float化後までbit一致するという条件は成立しない。月半径L2は非常に広い粗いCellの合成条件であり、現在のMoon実画像の隙間や近地表精度の観測値ではない。

## 結果: geomorphと辺構造

半径128m、N=8、一つの粗いCellの辺と、その横の2つの細かいCellの辺を実際の `PlanetCellMeshBuilder` で生成。`PlanetCellMorph.ParentReference` から親の実三角形上の目標を求め、HLSLと同じfloat演算順でfull morphを評価した。

| 指標 | 結果 |
|---|---:|
| morph前の細点→粗い辺までの最大距離 | 0.0393066922 m |
| full morph後の同距離 | 1.3435e-6 m |
| 粗い側の辺数 | 8 |
| 細かい側2 Cellの辺数 | 16 |

これは単純な整合2:1境界で親面へ近づくことのCPU検証。bit一致や辺のweldは確認しておらず、細点が粗い辺の途中に載るT-junction構造は残る。係数が一致したことと、辺全体・交点の整合は別である。

`PlanetLayerSource.Morph` の現コードは、点自身の球面法線による `PointScreenError`、morph不能Cellの固定集合、`PlanetMorphCoverage.Find` を使用している。親のraw pool頂点を1段だけ読むので、親のmorph済み面を再帰的に読む規則ではない。`PlanetIndexedVertex.hlsl` もmorph後にanchor相対原点を足す。

## 結果: 3階層の角の負例

既存文書の108 Cell cutを現コードで再構成。6面の被覆面積がそれぞれ1、すべての辺のLOD差が1以内であることを確認した。`height=level [m]` の合成高さを用いて実地表格子を作り、現行 `CornerAmounts` と1段親参照を適用した。

| LOD | 共有角のmorph後の合成高さ |
|---|---:|
| L4 | 3 m |
| L3 | 2 m |
| L3 | 2 m |
| L2 | 2 m |

共通anchorでの実格子頂点の最大不一致は **1.0000002094561413 m**。反例再現の成功として記録しており、接続の合格ではない。スカートの頂点・補助面は評価していない。実画像でこの隙間を観測した結果ではない。

## 選択・準備状態・スカートの役割

- `PlanetCellSelector.TryRefine` は子4つのreadyを要求し、未準備なら親を選択し続ける。これは被覆の置換規則で、境界形状の一致とは別。
- `Balance` は辺の隣接を調べる4反復の均し。子未準備、予算、接地Cellの保護では細分化できず、2:1を無条件に保証しない。仮に辺2:1が成立しても上記3階層角の反例が成立する。
- `PlanetCellMorph.CornerAmounts` は粗い隣がある隅を1、細かい隣/同LOD固定通知がある隅を0にする。粗い参照先の端点を変えないための規則だが、同じ交点で「粗い隣へ寄せる」「細かい隣の参照を固定する」が競合する場合がある。
- `PlanetCellMeshBuilder.Assemble` は4辺の外周から方向に沿って下へskirtを作る。`PlanarGridPage` と共有indexはその両面を描く。`PlanetMorph.hlsl` は真上の地表点と同じ変位をskirtにも加える。地表の隙間の奥が見える状況を抑える補助であり、地表の座標・辺・水密性を修復しない。
- 追加のGPU選択roundは子readyと世代を検査する入口を持つ。CPUの辺均しや3階層角修復がGPU経路でも受入済みとは扱わない。今回GPU選択は実行していない。

## 別評価: 明示opt-inのslot圧縮

同じsurface点を、現行 `PlanetPackedTerrainCodec` と製品同様のslot bounds生成規則でpack/unpackした純CPU対照。両側が非exact slotであるという仮定であり、現在のSceneの実slot形式は調べていない。

N=8 / R=128mで共有地表点の最大差は約0.000861435m、N=8 / R=1,737,400mでは約11.1553mだった。後者も非常に粗いL2の合成条件。GPU/表示の測定ではない。通常の32B経路へこの結果を一般化しない。N=64についてログにある約0.00101762mはcodec単体の対照で、12B poolはN=64未対応である。

この結果は「通常の惑星経路もarchiveの2段量子化を使う」という主張を支持しない。別のslot固有量子化が導入された場合も共有境界契約を別途要する、という原理を示す。

## 8×8を汎用archiveへ保存した対照

共通境界を元入力でbit一致させた一般曲面の8×8 quad meshを、接続指定なしで別々にbuild/save/decodeした。2つのmesh・2つの設定の計4 archiveはこの専用Tempだけへ保存した。

| builder設定 | 元共有差 | v6復号後の共有差の最大（局所単位） |
|---|---:|---:|
| 16bit | 0 | 3.5733049789739793e-6 |
| OFF | 0 | 2.0516171772799438e-7 |

分割数8ではasset別格子の問題を解決しない。これは一般格子の対照であり、実惑星の距離や見える隙間の測定値ではない。

## Fact / Hypothesis / Decision

**Fact**: 共通cube規則による標本/辺identityは確認。local floatの厳密一致、任意LODの辺構造一致、3階層角の一致は保証できず、上記のCPU不一致も観測した。通常地形に今回のarchive2段量子化はない。スカートは実装上維持されている。

**棄却したHypothesis**: 初回実験に置いた `R*2e-8` という局所float差の仮の許容値は、月半径L2で不成立だった（initial-result.log / initial-results.xml）。製品の仕様/受入閾値ではないため採用しない。最終検査では数値を測定し、bit不一致の負の対照として扱う。実装を変更したり値を隠したりしていない。

**Decision**: 今回のv7は、共通局所格子での座標一致と、宣言した境界辺列を保持するLOD契約を解決対象にする。見た目の隙間はGPU未検証。惑星固有のcut/morph/float/opt-in圧縮へは自動適用せず、スカートを維持する。

共通化できる原理はcanonical境界identity、座標frameとboundsの分離、LODの境界/transition契約、未準備集合の公開抑止。球面写像、cube隣接/向き、格子偶奇の親参照、球面E2は固有処理。惑星Cellをv7へ保存する際は、異なるCell原点をLogical差分で共通local frameへ正規化してから入力する必要がある。

3階層角のcut修復、保護領域/予算/未準備を含む制約、local floatとanchor、非exact packed slotの境界、GPU最終連続性は別作業。今回の汎用archive修正に不可欠な追加の惑星共通コード修正は見つかっていない。

## 検証集計と保護

49診断assert成功 / 0失敗。内訳は現行の高さbuilder・morph・点E2・固定通知・格子粒度の既存CPU回帰33ケースと、追加診断16項目。負例の検出も診断の成功に含むため、49件を「水密性49件合格」と呼ばない。

planet-hashes-before.json / shader-hashes-before.jsonに記録したWorld/shaderファイルは終了時も全hash不変。既存実験・dataset・traceは変更していない。通常生成したスカートを計測から除外しただけで、既存スカートの削除・無効化はない。

```powershell
& Temp/PlanetArchiveComparison-20261026/Build.ps1 bin
& Temp/PlanetArchiveComparison-20261026/Run.ps1
```

結果はresult.log、results.xml。初回の仮の許容値が失敗したログ/XMLも保持した。既存のUnity/Player/GPU画像・他タスクの許可は今回の受入へ流用していない。
