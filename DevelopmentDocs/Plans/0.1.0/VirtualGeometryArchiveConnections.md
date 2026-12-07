# 独立メッシュarchiveの接続契約

## 背景・現状の観察（Fact）

2026-10-26、G:/Unity/6.6/Omni、branch 0.1.0、開始HEAD 27ce45848d14d47ed933a43ff6a1b878f8263a09。
当時のソースを隔離再ビルドした既存診断は112 passed / 0 failed。[CPU契約の報告と結果](../../VerificationArtifacts/VirtualGeometry/20261026-connected-archives/README.md)を参照する。
builderはmesh boundsの16bit格子、v6 codecはarchive boundsを拡張した21bit格子を使う。同一入力境界でも独立格子から異なる位置になる。
LODは残存座標を動かさないが、onlyGroupで外周lockが解除される。これは通常meshの削減意図と整合し、独立archive接続の入力契約が欠けている。

## 過去設計から引き継ぐ仕様

`VirtualGeometryCommonClusterContract.md` の原子的な置換、未準備時の粗い被覆維持、geometryとmetadataの分離を維持する。
地形gridの規則は汎用meshへ流用しない。DirectStorageとI/O backendは変更しない。

## 目的・非目的

独立build・保存・要求pageのみの読込で、宣言した接続鎖の座標と辺列を維持する。Logicalの巨大原点をfloatに変換しない。
GPU実行、Editor操作、既存資産の再生成、skirt、out-of-core builder、独立archive間の異なる局所frame変換は今回の対象外。

## 提案設計（Decision）

1. 任意の汎用meshに任意指定のconnectionを追加する。frame IDはLogical raw原点・基底・単位・revisionを同定する呼出し側の不透明ID。共通frameで計算済みの有限local floatだけを受ける。IDだけでLogical配置の一致を証明するものではない。
2. connectionは形状boundsとは独立したminimum/extent、builder bits、許容格子step、root三角形予算と、境界ID・source頂点列・canonical local座標列を持つ。境界は開いた単純鎖。同じ境界IDの相手は逆順を許し、canonical列とframe/格子/bitsが厳密一致する必要がある。角は複数鎖で同じ座標を使う。
3. builderは接続meshの全頂点を明示格子で量子化する。codecも同じminimum/extentを使う。格子をboundsへ偽装しない。領域外・精度step超過・退化した接続辺・非外周辺・canonical入力不一致を拒否する。
4. 宣言した境界だけを全group/LODでlockする。簡略化の前後で宣言辺の有向多重集合が維持されることを検査し、破壊した生成は拒否する。root予算超過も拒否する。通常meshの既定は変えない。
5. **サポートLOD**: 宣言鎖が全LODで同じ辺列なので、両archiveそれぞれの完全なleaf表現/root表現、および既存DAG規約を満たす完全cut同士は同LOD/異LODを許す。任意に抜き出したnode集合・不正cutは対象外。内部DAGのあらゆるcutの水密性を新たに証明するものではない。
6. v7はv6のpayload ABIを保ち、metadata末尾に長さ付きconnection blockを追加。CRC対象に格子とmanifestを含める。接続指定なしはv6を書き続け、v4/v6を従来どおり読む。旧readerはv7を拒否する。単一page codecへの接続契約の欠落保存も拒否する。
7. CPU publication gateは構成時に接続集合全体のmetadataを検査する。各辺はちょうど2 archiveが逆向きに所有する。全参加者のrootが準備できるまでは集合全体を公開しない。詳細pageが欠ければそのarchive全体をrootへ戻す。root退避/相手除去時は集合全体を非公開にする。公開snapshotの利用中は呼出し側がpage寿命を保持する。renderer統合まではv7のGPUロードをfail closedにする。

## 実装済みのCPU入口と利用契約

- `VirtualGeometryBuildSettings.Connection` に `VirtualGeometryConnection` を指定する。`PositionQuantizationBits` は宣言した `BuilderBits` と一致させる。入力鎖は三角形の外周と同じ向きに列挙する。相手archiveでは逆向きになる。
- 保存は `VirtualGeometryStreamCodec.Write(output.Page)`。接続情報を失う単一pageの `PageBytes` / `ContentHash` 保存経路は拒否する。v7のmetadataだけを先読みし、payloadは既存 `VirtualGeometryFilePageStore` とcontrollerで要求pageごとに読む。
- `VirtualGeometryConnectedPublication.TryPublish` は各archiveの完全なleaf/root表現を選ぶ簡易入口。`TrySelect` は既存CPU `VirtualGeometryCpuReferenceSelector` の中間LOD・常駐フォールバックを使う入口。DAGではgroupの出力の一部だけが採用される場合があるため、**`SelectedClusters` を描画・幾何検査の正本とし、SelectedNodesからgroup全体を展開してはいけない**。
- `TrySelect` は同じ局所配置行列を要求する。隣同士のLOD差を1に制限する必要はない。すべての生成groupが指定辺列を保持するため、各archive内の正しい完全cutの組合せを許す。これを独立した任意node集合の許可と読み替えない。
- metadataと接続manifestは公開hostの生存中に変更しない。pageReadyは同じ公開時点の状態を返し、公開snapshotを消費するまで対象pageの寿命を保持する。CPU gateはGPU fence/leaseを所有する仕組みではない。差分更新は新metadataとpage世代を準備してから、新しいgateで接続集合を交換する。
- v7の個別GPUロードと接続PageのGPU直接ロードは、資源確保前に `NotSupportedException` を返す。既存rendererの個別公開で接続契約を迂回しない。GPU対応済みとは呼ばない。
- 固定幅頂点のCPU `DecodePosition` は可変幅payloadと同じ `DequantizePosition` を使う。別々のuint/ulong浮動小数式によるMonoの中間精度差を避ける。HLSLは同じ21bitパラメーター規約だが、実GPUのbit一致・FMA・公開/退役は未受入。

## 影響範囲・代償

指定鎖の標本数に比例して最粗三角形、root page、最低常駐量が増える。全外周の暗黙永久固定は採用しないが、指定鎖には永久固定を明示的に採用する。root予算と実測値で受け入れを判断する。
有限領域を共有するため範囲拡大で精度は低下する。許容stepで拒否し、全惑星固定格子を既定にしない。
共通frame/格子を持つ有限な接続集合が今回の対応範囲であり、異なる局所原点・格子の集合を跨ぐ接続は未対応。32patch球面fixtureに1つの格子を明示指定したCPU試験では、境界差0でも元入力からの最大境界変位は地球半径換算約170.15mだった。この設定を精密な惑星地表の既定として使わない。より狭い領域・許容stepを選ぶ必要があり、精密な複数領域を跨ぐには別の境界表現/接続方式が必要になる。
境界/格子revisionを変更する更新は隣接集合の同時切替が必要。内部だけの差分更新・独立生成は維持する。metadataは全参加者分必要で、payload全体をRAMへ載せる必要はない。集合全体の非公開は部分的な穴を防ぐが、可用性を下げる。
CPU復号とGPUへ渡すrangeを共通化する。HLSLの21bit復元式は同じだがFMA/丸め、実配置、GPU公開/退役は実GPU未検証。

## 移行手順・テスト計画

段階1: 新Tempで旧症状、hash、現ソースビルドを再確認。
段階2: connection入力、lock、v7 metadata/CPU decode、既存データ互換を実装。
段階3: 独立保存→別process再読込、逆向き辺・角・多archive頂点、leaf/root/異LODの有向辺比較、未読込/退避/再読込、更新不整合の拒否を検査。
段階4: 通常mesh削減回帰、archive/metadata/root頂点・三角形/page/常駐bytesを比較。巨大原点はLogical raw差分からlocalへの限定試験とし、GPU受入へ一般化しない。

## リスクと対策・未決事項

全LOD固定が用途に対し高すぎる場合は、将来の境界LOD ladderと隣接選択制約/transition topologyへ移行する。今回の形式でその方式を実装済みとは呼ばない。
GPUへの本統合、非共通frameを跨ぐ接続、透過/法線の連続性、変形meshは未受入。

## 合意状態

ユーザーの「段階0を文書とチャットで示した後、実装・CPU検証まで進める」という明示指示の範囲で実施。追加承認や既存Editorの許可は流用しない。

## 惑星格子経路との比較とスカートの扱い

2026-10-26の追加調査。対象は当時の `PlanetCellMeshBuilder` / `PlanetCellFrame` / `PlanetCellMorph`、CPU選択、通常/共有indexの頂点供給と明示opt-inのpacked地形。惑星製品コード、スカート、選択設定は変更しない。詳細なCPU条件と数値は[惑星格子との比較](../../VerificationArtifacts/VirtualGeometry/20261026-archive-grid-comparison/README.md)を参照する。

### Fact: 8×8、共通座標、保存経路

- `PlanetLayerSource` の既定Cellは64×64 quad、clusterは8×8 quad。Cellを8/16 quadへ変更する別の入口もある。8×8という数値は接続保証ではない。
- `PlanetCellFrame` はcube面と整数Cell番号からLogicalの原点/中心正接を作る。`PlanetCellMeshBuilder` はその局所frameで球面差分をdoubleで求め、高さを足してfloatへ変換する。同じcube格子点・同じ高さ引数は同じ数学的標本を指す。同LODなら辺の標本列も共有する。
- 通常の非packed経路は `VirtualGeometryClusterSource.StoreSlot` で32B頂点をpoolへ直接コピーする。`PlanarGridPage` は共有する格子/indexで、Cell内LOD簡略化を行わない。この経路は汎用builderの16bitとarchiveの21bitによる2段量子化を通らない。
- 一方、異なるCell原点から独立にfloat化した局所頂点を共通frameへ戻した結果は、厳密bit一致ではない。全6面・L2・非定数合成高さ・N=8のCPU比較で、R=128mでは最大約2.44μm、R=1,737,400mでは最大約0.04398mだった。現在の実描画でこの幅の隙間を観測した結果ではない。
- 明示opt-inの12B地形poolは別件である。`PlanetPackedTerrainCodec` はslot別boundsでunorm16位置を持ち、exact slotは32Bを保つ。これは汎用archiveの2段量子化とは異なるが、非exact slot間の厳密な共有境界復元を自動保証しない。通常経路や、現在の全描画がこの形式を使うという意味ではない。

### Fact: geomorph、選択、スカートの保証境界

| 仕組み | 成立する条件・役割 | それだけでは保証しないこと |
|---|---|---|
| 共通cube/Cell/格子/高さ | 数学的な標本identity、同LODの標本対応。全6面のCPU検査で有向辺の相手を確認 | 異LODの高さ帯域一致、独立local float/slot量子化後の厳密位置一致 |
| geomorph | 1段親の実三角形を参照し、4隅の係数から補間する。整合した単純2:1境界では細かい点を粗い辺上へ近づける | 全交点の整合、再帰的にmorph済みの祖先参照、粗細の同一辺構造。2:1の例でも細16辺/粗8辺は残る |
| 点で求めるmorph誤差・固定通知 | 同じ点のE2を親Cell中心の法線に依存させない。morph不能な同LOD隣へ固定を伝える | L4/L3/L2の角の競合全体の解消 |
| LOD選択・ready検査 | 子4つが準備できるまで親を維持する。辺の差が大きい所を予算内で均す | 常に厳密な2:1になる保証。4回の均し、子未準備、予算、接地保護の制約がある。辺2:1が成立しても角の3階層競合は残る |
| スカート | 格子の外周から下へ伸ばした補助面で、地表の下が見える状況を抑える。morph時は真上の格子点と同じ変位を与える | 地表本体の座標一致、辺のweld/T-junction解消、全カメラでの隙間非表示、厳密水密性 |

地表本体だけを用いたCPU反例として、球全体を覆い辺のLOD差が1以内の108 Cellでも、L4/L3/L3/L2が集まる角に、合成高さ `height=level [m]` で約1mの不一致が残った。共通座標や辺2:1だけから全条件の水密性を宣言しない。文書にあるcut修復の参照案は、現行製品選択へ統合済みとは扱わない。

### Decision: 汎用化できる原理と今回の解決範囲

汎用archiveへ移せるのは、境界identityとcanonical座標を明示すること、形状boundsと復元frameを分離すること、LOD間の境界表現/遷移規則を契約に含めること、準備済みの完全被覆だけを公開すること。cube面の隣接・向き、等角球面写像、規則格子の偶奇による親参照、球面点のE2は惑星/規則格子固有であり、任意meshへそのまま流用しない。

| 問題 | 今回の汎用archive v7 | 惑星側の今回の扱い |
|---|---|---|
| archiveごとの位置格子で共有点がずれる | 共通local frame/格子の契約内で解決。CPU実測の境界差0 | 通常経路はこの2段量子化を通らない。局所floatとopt-in slot圧縮は別評価 |
| 独立LODで接続辺を削除する | 宣言辺列を全生成LODで保持。既存CPU selectorの正しいcut間で検証 | morphと角の整合は別課題。今回修正しない |
| 見た目の隙間 | GPU画像未検証。スカートや重なりを合格根拠にしていない | 既存スカートを維持。CPU反例を現在の全描画の隙間観測に読み替えない |

惑星Cellの頂点はそれぞれ異なるlocal原点を持つため、そのままv7の共通frame入力とみなせない。保存へ変換する場合はLogicalで差分を取り、合意した共通局所frameへ正規化してcanonical境界を検査する必要がある。N=8の一般格子でも接続指定なしで独立保存すると、元共有位置差0からbuilder16bit+v6復号で約3.57e-6局所単位、builder OFF+v6で約2.05e-7局所単位の境界差を再現した。

### 別作業へ分ける惑星固有の課題

今回の汎用archive修正へ不可欠な惑星コードの共通修正は見つかっていない。3階層角のcut整合、固定/未準備/予算制約を含むmorph、local float/アンカーの精度、opt-in packed地形の境界契約、GPUでの最終連続性は、惑星側の別作業とする。未解決の間はスカートを維持する。将来撤去する受入でも、補助面を除く地表本体の座標と辺/三角形への接続を評価し、一姿勢の画像や「背景が見えなかった」だけで合格にしない。
