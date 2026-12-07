# VG 地形の共有インデックス描画（段階3の実装設計）

## 背景

上位設計は [VirtualGeometryNaniteMigration.md](VirtualGeometryNaniteMigration.md) §3.5、§6。承認済みの共有インデックス＋クラスタインスタンス描画を具体化する。共有index・N=8/16/64対応の57ファイルをユーザーの許可後にAssetsへ適用し、既存Editorでコンパイル・importが完了した。共有indexは既定OFF、格子は既定64。混合圧縮poolとGPU record描画の通常Feature接続も適用したが、全階層のGPU選択は未接続。GPU生成は明示指定の経路として通常のHeightTerrainSourceとストリーミングへ接続済みで、詳細は `VirtualGeometryGpuHeightGeneration.md`。

## 現状の観察

- **Fact（コード）**: `PlanarGridPage.Create` は Cell 内の格子クラスタを行優先、その後に辺0〜3のスカートを置く。N=64、クラスタ8 quadでは格子64、スカート32。格子384 index、スカート96 index。スカートは両面。
- **Fact（コード）**: `VirtualGeometryGridLayout` の頂点は格子 `(N+1)²`、その後に4辺それぞれ `N+1` 頂点。このクラスのクラスタ構成はスカートを格子へ含めるため、`PlanarGridPage` のクラスタ番号と混同しない。
- **Fact（検証状態）**: CosmicScale の画素サイズに応じたノイズ法線と geomorph は先行実装。共有インデックス経路の画像・性能の証拠にはならない。

## 過去設計から引き継ぐ仕様

- instance は可視クラスタ。可視一覧は頂点番号列でなくクラスタ識別子の列とする。
- 選択と描画の容量を連動させ、生成待ちでは準備済みの親を維持する。
- Logical 座標で差を求めてから有限値へ変換する。Radial の位置・深度・法線の契約を保つ。
- 旧経路は段階5の完了まで Layer 単位で保持。Moon は担当との調整まで新経路を無効にする。

## 目的

Cell ごとの描画命令とプロパティ設定、可視 index のコピー、三角形ごとの重複した頂点読みを減らす。将来の8×8クラスタ単位の選択・常駐へ同じトポロジーを使用する。

## 非目的

この描画変更だけで CPU 選択、CPU 高さ生成、64×64 Cell の頂点 pool がクラスタ単位になったとは扱わない。スカートの撤去は段階4で検証する。

## 提案設計

### 固定トポロジー

- 格子用の16 bit indexは384個、局所頂点は9×9の81個。
- スカート用の16 bit indexは96個、局所頂点は上辺9個＋下辺9個の18個。
- 格子とスカートの2種類の間接 indexed drawを使用する。1クラスタの識別子から resident slot と Cell 内クラスタ番号を復号し、局所頂点を既存 pool の頂点へ写す。
- クラスタ番号は `PlanarGridPage` と一致させる。N=8/16/64を同じ規則で扱う。局所 index はすべて16 bit内、slot内番号は32 bit。
- 共有トポロジーの CPU 参照を作り、既存 page の全 index と順序まで比較する。格子の巻き順、辺の向き、スカート両面を維持する。

### 視点・材質のレコード

- Camera ごとにアンカー、可視一覧、間接引数、Cell レコードを分離する。同一フレームの主視点と俯瞰で書き潰さない。先行深度passとForward passの書き込みbufferも分ける。同一Graphの別Recordで同じbufferを別名importし、依存を失わないようにする。
- CPU は Logical 空間で Cell 原点とアンカーの差を求める。GPU は Cell 局所頂点に相対原点を足す。法線・接線・morph は加算前の局所空間で求める。
- ステージ版は、選択済みCellのうちカメラに近いCellをアンカーに選び、そのCellに既存placementを1回適用する。新しい座標変換の別実装を作らず、既存のRadialパラメータを維持する。巨大な絶対座標の float 化は行わない。
- 最初の接続先は CosmicScale。対応する shader が明示する能力と Layer の切替で使用を決める。材質名・デモ名による特別扱いはしない。
- `IPlanetAnchorPropertySource` を追加する。アンカー相対の全頂点に同じ値を使えることを明示する契約で、Cellごとのタイル番号等を使う供給元には付けない。CosmicScaleのノイズ供給元はこの契約を実装し、アンカーの格子を共有するステージ版を用意した。既存Cellごとの格子との法線一致はGPUで要確認。Moonの色タイル等は別の材質アダプターが必要。

### 可視一覧と描画

- CPU が選択した slot と既存 cluster bounds を compute に渡す。格子・スカート別の可視クラスタ一覧へ32 bit atomicで追加する。
- 一覧容量は候補数以上を確保する。容量不足を黙って捨てる経路は作らない。機器上限で足りなければ選択段階で親へ戻す。
- Unity の indexed indirect API に合わせ、`SV_InstanceID` と startInstance の扱いを確認する。先行 depth/normals と forward が同じ一覧・頂点写像を使う。
- 接線を三角形ごとの追加読みから格子の方向へ変える場合、法線マップを持つ消費者の一致を別途検証する。CosmicScale の成功だけで全材質対応としない。

## 影響範囲

VG の新規トポロジー参照、buffer所有、選択compute、頂点入力、RenderGraph描画。既存ファイルへの接続は必要な箇所に限定する。生成 shader は生成器経由で更新する。他セッション所有の Moon/SolarSystem ファイルをこの作業で変更しない。

## 移行手順

1. Editor外のステージ領域でトポロジー参照と既存pageとの一致テストを実装する。
2. Camera別レコードとCPU選択slotのアップロード、indexed頂点取得を追加する。
3. 既存RenderGraphへ可視一覧・間接drawを接続し、検証用Layer切替で有効にする。
4. CosmicScaleの同一視点で写真・連続動画・CPU/GPU時間・メモリを比較する。
5. 他の材質と配置経路を検証して対応範囲を広げる。未検証の経路は既存描画を維持する。

## テスト計画

- N=8/16/64、全格子・全辺で旧pageのindex列との一致。全頂点がslot範囲内、全局所indexが16 bit範囲内、例外的入力を拒否すること。
- GPU側の頂点写像とCPU参照の一致。格子・スカート、全辺、複数slotを含む。
- 同じ選択集合で新旧経路の位置・深度・法線を比較。geomorph有無、主視点・俯瞰、Radial・Standardを分ける。
- 可視一覧の最大件数、未生成の子、pool圧迫、Camera切替で被覆を保つ。
- 4/2/1 pxの写真と動画、描画数、生成待ち、CPU準備/GPU時間、常駐buffer容量。Editor結果とWebGPU実機結果を区別する。

## リスクと対策

- 単一アンカーから遠いCellのfloat精度: 差分の誤差を検査し、必要なら上位設計どおりアンカーを複数に分ける。遠方での精度を推測だけで合格にしない。
- buffer binding上限: 既存pool、レコード、可視一覧、材質ノイズを含めて数える。WebGPU用の圧縮は後段のpool設計と整合させる。
- 機能が存在するだけで高速化としない。全画素の追加ノイズ処理を含めた実測で判断する。

## 未決事項

アンカーの分割条件、材質レコードの最終stride、Unity間接描画の具体的接続位置は実装・検証で確定する。上位設計の選択単位・段階・受入条件は変更しない。

## 既存Editorでの初回結果（D3D12）

結果の正本は `TestResults/Geomorph/20261025-135846/indexed-native-evidence.json`。初回の全VG実行は473件中467成功・5失敗・1スキップだった。失敗は追加した試験の前提で、接地APIの外側1周を無視した三角形数と、Untitled Sceneがある状態でのAdditive Scene作成だった。接地を全対象CellのGPU poolとのbit比較にし、cache試験を所有する非表示Cameraだけに変えた後、追加ネイティブ28件はすべて成功。全473件の再実行はまだ行っていない。

N=64・4 px・u=7.55の同一姿勢では主視点の選択が両経路224 Cell、pending=0。1920×1080の主視点画像（下半分はCamera viewport外）で変化した画素は1,829/2,073,600（0.088204%）、平均絶対差は8 bit値で約0.00038。これは一姿勢の比較で、継ぎ目全体やWebGPUの受入ではない。

N=8は最大LOD29・接地LOD27・pool16,384で試した。主視点と俯瞰、接地4,580 Cellを合わせるとpoolが満杯になり、動画後もpending5,568、受付失敗の累計502,822回が残った（重複する試行を含み、失敗したCellの種類数ではない）。CPU選択も4 msを超えており、この構成は性能・容量の受入に不合格。親の維持を含む約9.97秒の診断動画を `NativeIndexed/indexed8-pressure-motion.mp4` に残した。30 fpsの録画設定は実行fpsを意味しない。

共有index中の既存 `demandIndices`、`visibleIndexCapacity`、`droppedClusters` は従来描画の古い値であり、新経路の実描画数には使わない。共有index用のindirect引数・容量の診断を接続してから三角形数を評価する。検証後はPlayを停止し、Scene未変更、N=64・共有index OFF・pool3072、CosmicScaleのImporterもOFFへ戻した。

### 共有indexの描画数診断

**Decision**: Forwardのdraw後に、同じRenderGraphのcommand streamから40 Bのindirect引数を非同期に読む。Camera別のbatchに、対象frame・選択数・格子/スカートのinstance数・提出三角形数を保存する。先行深度passは別資源のままとし、Forwardの数へ足さない。三角形数はdrawへ提出した数で、背面除去・画素被覆・実行fpsを意味しない。

読み戻しは診断有効時のみ、batchごとに120 frame以上の間隔・同時1件とする。結果は固定index数・開始位置・instance数上限を検査し、不正/失敗を有効な0として表示しない。古いsampleはframe付きで返し、最新の選択数と混同しない。読取り中にbatchを破棄した場合は、その引数bufferだけを完了まで保持し、結果は公開しない。通常frameで同期waitを入れない。

CPUではN=8/16/64、全可視・部分可視・0件、引数破損と容量境界を独立な算術で検査する。ネイティブでは実GPUのcull→draw引数readback、破棄後の遅い完了を確認する。Layerの診断は新経路を明示し、従来の可視index値を新経路の結果として表示しない。

**Fact（既存Editor/D3D12）**: 診断を適用し、CPU15件・実GPU4件が成功。全VGも651成功・失敗0・計測用1件スキップ、ストリーミング247全成功。CosmicScale・u=7.55・E2/4 px・N=64・geomorph有効の実RenderGraphでも、主cameraは格子13,579 instance＋skirt6,707 instance、提出1,952,736三角形だった。同じ選択224 Cellの従来経路のindex要求5,858,208を3で割った値と一致した。俯瞰は別sampleとして保持する。

新旧の主camera画像は1920×1080で撮影し、実viewportである上半分1920×540を比較した。変化1,829画素（0.176408%）、平均絶対差は8 bit値で0.0007584、最大9。下半分は撮影APIのviewport外のclearであり、穴に数えない。一姿勢の計測接続・互換性の証拠で、クラスタ選択による三角形削減、動画、穴率、fps、WebGPUの受入は未了。

正本は `indexed-diagnostics-native-evidence.json`、画像と数値は `indexed-diagnostics-image-and-counters.json`、`indexed-diagnostics-4px.png` と `legacy-diagnostics-4px.png`。撮影の一時shaderは既存の生成器を通し、材質をメモリ内だけで複製した。検証後に元の材質・共有index OFFへ戻し、Playを停止した。デモのshader asset/metaは変更していない。

## 合意状態

上位設計の共有index＋instance方式と段階的移行はユーザー承認済み。この文書はその実装詳細。単一アンカー等の未検証案を確定済み仕様とは扱わない。2026-10-25 20:29 JSTに一旦停止し、その後ユーザーの指示で再開した。ユーザーは続いて、既存Editorを再起動せずに共有index・N=8対応を適用・importし、実描画とテストを検証することを許可した。共有Editorで進行中のSolarSystem本番撮影へ割り込まず、撮影後の引き渡しを調整する。GPU選択・圧縮・GPU生成のステージは、この最初の適用に含めない。

## 既存Editorでの適用と受入

- 適用入口は `Tools/Invoke-VgIndexedApply.ps1`。外部編集バッチの前と中で対象57ファイルの基準ハッシュと配布bytesを照合する。SolarLiveの要求・実行中、Play遷移中、メモリ88%以上なら開始しない。Editorの起動・終了、Scene保存・破棄は行わない。
- 元のbytesは対象ファイルだけをRun別に保存し、`indexed-native-application.json` に変更前後のSHA256、patchのSHA256、Editor PID、適用時刻を記録する。既存の未コミット差分を基準に含める。基準が変わった場合は適用を止めて差分を確認する。
- 適用後に最新のコンパイル成功と新規エラーを確認し、VGのEditModeスイートを既存Editorで実行する。オフラインのコンパイル件数やCPU試験をネイティブの実行結果へ読み替えない。
- まず既定のN=64・従来描画を確認し、次に同じ選択条件で共有indexを有効にする。N=8/16では最大LODと接地LODを同じ頂点間隔へ合わせる。4/2/1 pxの主視点・俯瞰、写真・連続動画、被覆・描画・容量・生成待ち・時間を同じRunへ残す。Moonの材質・Sceneは調整まで切り替えない。

## 実装・検証の現在位置（2026-10-25）

段階3を `Temp/GeomorphVerification/Indexed/` に準備し、その後ユーザーの既存Editorでの適用・検証許可に従ってLayer/RenderFeature/Importerを含め57ファイルを適用した。`TestResults/Geomorph/20261025-135846/indexed-native-application.json` に対象・元bytesの保存場所・ハッシュ・コンパイル結果を記録する。以下の実装の存在と、実描画の受入成功は区別する。

- `PlanetClusterTopology` / HLSL参照: 格子81頂点、skirt18頂点の写像。N=64は旧pageの全indexと順序まで一致。N=8/16/64は既存の別の格子構成とも全三角形の向きと重複数が一致。
- `PlanetClusterRecord`: 64 byte、4つのfloat4。Cameraごとの原点差、morph、親参照、face。最終の材質拡張用recordとは区別する。
- `PlanetIndexedBatch`: Camera別buffer所有・解放、候補全数の容量、初回の間接引数を0 instanceで初期化。基本的な実GPUの確保・読取り・解放を試験した。全Camera/passの寿命の受入は別途行う。
- `VirtualGeometryTerrainCull.compute`: 32 bit atomicで格子とskirtの可視一覧へ追加。現段階は視錐台のみ。HZBの接続は未実装。
- `PlanetIndexedVertex`: poolの頂点を共有indexから取得し、既存morphのパラメーター版を適用した後にアンカー相対原点を加算。
- `PlanetIndexedGraph`: compute書込み→raster読取りをGraphの同一buffer handleで結ぶ。共有indexによる2 draw。ステージのRenderFeature/Layerから接続し、アンカーの配置と材質の値は1回、各Cellの原点差・morphをrecordへ書く。
- shader生成器とImporterのステージ版は明示opt-in時だけ `VirtualGeometry*Terrain` passを追加する。既存VG passを保持し、実行時keywordを増やさない。CosmicScaleの元shaderで、opt-in無効時の変換出力テキストは現行生成器と完全一致した。頂点includeは変わるため、これだけで画像の不変を証明しない。
- **Passed（Editor外）**: CPUトポロジー・容量・ABI・record写像19件、shader生成器3件、既存morph12件、点の法線を用いるE2のmorph4件、固定Cellを隣へ通知する被覆3件、格子粒度10件、既存の可視index予算12件、予算倍率10件、倍率変更時の球全体の被覆12件（計85件）。runtime/editor/testsのC#コンパイル0 errors。DXCのDX12向けcull/reset/頂点/写像参照と頂点入力全体の計7エントリーのコンパイル。頂点入力全体のstorage bufferは4本。
- **Passed（実Editor）**: Unity専用のcache4件、GPU写像6件、GPU可視一覧/転送8件、indexed頂点関数4件、格子pool・接地・変更5件、予算倍率のLayer境界1件（計28件）が成功した。
- **Unavailable**: 使用したWindows SDK付属DXCはSPIR-V生成を含まない。WebGPUのコンパイル・実行の証拠ではない。
- **未受入**: 全条件の性能・メモリ・三角形数、Radial精度、他材質、WebGPU。import、専用GPU写像、N64一姿勢の描画・写真、N8容量圧迫時の動画は上の初回結果を参照する。

結果は `TestResults/Geomorph/20261025-135846/indexed-*-cpu-tests.txt`。次の実行ではステージのbase hashと現行ファイルを照合してから接続し、他セッションの変更をコピーで上書きしない。

比較用パッチ: `TestResults/Geomorph/20261025-135846/indexed-terrain-staged.patch`（57ファイル）は適用済みで、現在のAssetsへ再適用しない。適用前のbytesと適用後のhashはapplication記録を参照する。morphの点の法線と3階層の交点の課題は [VirtualGeometryGeomorphContinuity.md](VirtualGeometryGeomorphContinuity.md) を参照する。
## クラスタ粒度への接続（ステージ作業の追加）

共有インデックス描画だけでは、poolと選択がN=64のままで粒度の利益は出ない。承認済みの段階1/3に従い、CPU生成の `PlanetHeightTerrainSource` でN=8/16/64を明示的に選べる接続を、Editor外で用意する。既定と他の派生Layer・平面はN=64を維持する。

- `PlanarGridPage` のpage・cluster bounds、pool、可視index予算を同じlayoutから求める。既存の引数なしAPIとN=64の結果は維持し、vg-subpixelの「最大選択数以下をすべて描ける」関係を崩さない。
- CPUのメッシュ生成、workerのthread-local builder、接地の三角形、morphの親格子と共有indexのNをそろえる。workerへは開始時のNを渡し、別のサイズのLayerとbuilderを誤共有しない。
- `GridQuads` の変更はpoolを作り直し、接地cacheを破棄する。格子の高さを配列で渡す供給元はNの契約をまだ持たないため、非nullの `CellHeights` とN≠64の組み合わせは明示的に拒否する。Moonはこの段階では切り替えない。
- keyのlevelはcube面の四分木の深さであり、API側で書き換えない。同じ頂点間隔には、N=64のLに対してN=8のL+3（N=16はL+2）が必要。最大LOD・接地のlevelも利用側が明示する。
- N=8でもスカートを残す。1 slotは117頂点、5つの描画cluster（地表1＋4辺）、768 indexである。可視indexを使う従来描画へのフォールバックも同じlayoutを使う。
- CPUでpageのindex範囲と幾何、boundsの包含、予算、N=64との互換を確認し、Unityでpool/接地/workerを確認するテストを用意する。Unityの実行・描画・WebGPUはオフライン作業の成功数へ含めない。

## 選択したrecordだけの転送

ステージの初版は、Cameraごとの64 B recordをpool全slot分毎frame転送していた。選択済みslotの順にrecordを詰め、count×64 Bだけを転送する。選択slot表は既にcullで使っているものを頂点入力でも読み、可視一覧は「pool slot番号」ではなく「選択表の行番号＋cluster番号」を持つ。実際の頂点・boundsはその行のslotを使う。親morphのslotは引き続き実poolのslot番号である。

この変更で頂点入力のstorage bufferは3→4本になる。既存の64 B record ABIを維持し、floatの未使用成分へslotのbit列を埋めない。WebGPUを含む最終passのbindingと追加lookupの実時間は未測定。選択表・record・可視一覧は同じCamera snapshotを使い、prepassとforwardの書込みbufferの分離を維持する。

容量は可視一覧だけでなく、選択recordのbindingも上限へ含める。count=0では古いrecordを消去せず、drawを0にする。範囲外・重複slotは転送前に拒否する。CPUのgather結果、疎なslotのpool頂点への写像、GPU cullの出力とcanaryのテストを対応させる。

前段で確定したCPU入力を `UploadFrom` でprepassの独立bufferへコピーし、重複検査とgatherを二度行わない。cullの候補数が1軸65535 groupを超える場合は2次元dispatchで走査する。Shaderの行幅も同じ値を使い、容量があるのにdispatch上限で候補を落とさない。

pool69,300、選択2,746/9,048/40,768のCPU測定では、gather中央値は約0.063/0.218/1.015 ms。1 batchの転送量の計算は、従来4,446,184/4,471,392/4,598,272 Bから、186,728/615,264/2,772,224 Bになる。実GPU転送の時間ではなく、追加の頂点slot lookup、全Camera/pass、frame全体の改善は未測定。`indexed-record-gather-benchmark.txt` を参照する。

実行用テスト28件はネイティブで成功した。GPUでの全頂点読取り（疎なslot、親morph、可視一覧の開始offset、skirt）、2次元cull、record転送のcanary、prepassとのbuffer分離を含む。


## 通常RenderFeatureへのGPU record接続

承認済みのGPU駆動描画段階を、CPU選択の準備済みcutを初期被覆として接続する。`GpuTerrainRecords` は移行中の明示指定（既定OFF）とし、全階層のGPU選択を完成したという意味ではない。通常Featureが同一Graphでmetadata差分→record公開→使用mark→GPU count cull→Depth/Forward描画を記録する。

Cameraごとの最大2 entryを使い、各entryはForward/Prepassの独立した可視buffer・引数と、cut/anchor/morph/exact/headerを所有する。GPU完了前には再アップロードしない。両batchの保持tokenをpoolの同一workへ譲渡し、最後のfence後に再利用する。同じGraph/contextとCPU cut revisionではrecordを再生成せず共有する。上限中は現在viewの準備済みCPU indexed描画へ戻し、entryを追加確保しない。

最初にentryへ現在viewのCPU indexed recordをseedし、epoch/view/anchor stampも同時に設定する。GPU record候補が拒否されても、この被覆を残す。別viewの旧recordを流用しない。初期接続では各CPU cut node自身をG2 anchorにし、現在のLogical相対原点を再利用する。後続のGPU階層controllerで粗いanchor共有へ置き換える。recordとseedは同じ原点・材質・配置契約を使う。

Featureの記録例外はpool.AbortRecordingへ通知し、Layer無効化/再構築ではentryをretireする。記録だけで放棄したGraphは明示abort通知と後続fenceで回収する。通常経路へ同期待ちを追加しない。完了の受入には既存Featureから実際に地形を描き、背景以外の被覆とCPU/GPU経路の画像、複数Camera、prepass、切替・再構築を確認する。既定デモ・Moon・他セッションの材質資産は変更しない。

### 通常Feature接続の対象検証

`GpuTerrainRecords` の明示指定で、現在のCPU cutを同一viewのseedとして通常FeatureからGPU record/count描画へ渡す。prepassは汎用メッシュ選択shaderを持たないため、その有無の判定をメッシュ処理へ限定した。地形自身のcull shaderでDepthを描き、Forwardと別の可視一覧/引数を使う。共有indexのOFF、材質/供給元の非対応への変更ではGPU所有者をretireし、最後のfence後に資源を解放する。

Unity D3D12の実Feature試験が成功した。128×128の単色球を使い、最粗層の非圧縮と子階層を含む圧縮の2条件で、背景以外の被覆8028/8056画素、CPU/GPUの差0画素。対象cameraのForwardとDepthのGPU経路、GPU候補の公開、Depthの可視instance、2 cameraの共有pool、最大2 entry、無効化/新epoch再構築、従来経路への切替を検査した。試験専用のNormals入力要求は実行時renderer listへだけ加え、保存されたRenderer資産は変更しない。正本は `TestResults/Geomorph/20261025-135846/gpu-render-connection-unity-evidence.json`。

初期接続はCPUの選択とCell自身のanchorを使うため、CPU選択とCell数に比例するupload負荷は残る。この結果を全階層GPU選択、実デモの画像・動画・fps、WebGPUの成功へ拡張しない。GPU描画診断は後述の64 B非同期sampleへ接続した。Feature記録後に外側がGraph実行を放棄した場合の通知接続は未了。

通常Feature接続後の全VG回帰は760成功・失敗0・計測skip1（237.725秒）、World内は561成功・失敗0・skip1だった。363入力のソース/DLL指紋は実行前後で同一。GPU描画への切替自体は明示指定のままで、実デモ既定とMoonは変更していない。

## G2共有anchorへの置換

各selected Cellの最大10階層上の祖先をanchor keyとし、同じkeyを重複排除する。shaderの既存10階層上限を超えない。anchorのframeは選択器が持つLogical frameを使い、現在の描画原点との差をLogicalで求める。接地/rootのexact原点は引き続きCPUの値を使う。

Cameraのcut revisionごとにkeyとnode→anchor索引を作り、同じDepth/Forwardでは共有する。リングentryのanchor bufferは実anchor数に合わせた2冪容量で作り、増加時はGPU読者が0のentryだけを交換する。入力を使用中のentryを上書きしない。anchorのuploadは96×anchor数 Bとし、Cell数分は送らない。CPU cut/seed/morph/exactの処理はこの段階では残る。

受入は通常Featureの2条件（最粗層・非圧縮、子階層・圧縮）を再実行し、GPU公開・CPU画像差・接地の契約・複数camera・Depth/Forward・再構築を保つこと。子階層のケースでanchor数がCell数より小さくなることと、実buffer容量/uploadバイトを記録する。性能の効果は同じcutで準備時間とuploadを測り、全GPU選択の4 ms受入と混同しない。

GPU recordのanchorは祖先で共有する方式へ進めた。各nodeから最大10階層以内、誤差比較済みの74階層までで共有し、75以深はセル自身のanchorを維持する。ring entryのanchor bufferは共有数に合わせた2冪容量で、GPU読者が0の場合だけ拡張交換する。単色球の子階層ケースでは24セルを5 anchorへまとめ、anchor uploadは2304→480 B、buffer容量は128→8要素になった。画像差0画素とGPU公開・Depth/Forward・複数camera・切替/再構築の試験を保っている。CPU選択・seed/morph/exactのuploadは残るため、フレーム時間の改善や4 msの受入を示す数値ではない。正本は `gpu-shared-anchors-unity-evidence.json`。


## GPU描画カウンタの接続

GPU cutのForward描画後、同じcommand streamからactive header（24 B）と間接引数（40 B）を非同期に読み、両方が届いてからsampleを公開する。GPUのselected countを使い、epoch/view/anchor revision・公開stamp・capacityとtopology上限を検査する。120 frame間隔・batchにつき1要求以内に制限し、prepassでは収集しない。古い成功sampleはframe付きで保持し、読取失敗は別のerrorとして返す。CameraのCPU fallbackとGPU ringのうち、最後に提出された診断sampleを返す。通常描画には同期待ちを入れない。

実デモ比較では固定E2・geomorph・カメラ経路・解像度でCPU indexedとGPU recordsを比べる。録画は固定30fpsで画質確認に使い、負荷は録画を停止した別区間で測る。Editorの値をNative Player/WebGPUのfpsへ拡張しない。

共有anchor変更後の全体回帰は761成功・失敗0・計測skip1（235.457秒）、streaming249成功（15.826秒）。363入力の追加・削除・変更は0だった。

SceneのPlay検証でcompute shaderフィールドがmanaged参照を持つUnity-nullとなり、`??=`ではResourcesから再取得されないことを観測した。GPU record/usageの取得はUnityのnull判定を通して再取得する。元のResources assetを破棄せず、破棄済みclone参照を使う回帰試験で検査する。

### Editorの補助時間計測

`CosmicScaleAutomation` の `timing:<u>:<frames>` はフレーム間隔とGPU時間を別に記録する。間隔にはEditorの更新待ちを含むためCPU処理時間と読み替えない。GPU時間もEditor全体のフレーム値であり、特定passや純GPU経路の時間ではない。

GPU統計へは非0の `frameStartTimestamp` を持ち、正の有限時間で、まだ集計していないsampleだけを加える。`gpuSamples`、`gpuDuplicates`、`gpuInvalid`、`gpuUnavailable` を返し、取得できない場合は `gpu=unavailable` とする。各CPU interval・受信有無・受信timestamp・GPU時間・採用有無を保持したCSVは、測定区間が終わってから `Logs/CosmicScale/Timing/` の固有名へ保存する。件数だけでなくCSVのtimestamp非重複も確認する。

sourceの `recordViews` は新規GPU記録を作成した回数で、同contextのcached成功は含まない。`fallbacks` はForward/Prepass等の失敗試行ごとに増えるため同じ分母ではなく、両者の比をCPU採用frame割合へ変換しない。生成の `pending` / `failed` とGPU poolの未完了fenceも別の状態として観測する。Editorの参考値をPlayer・独立したGPU負荷・全GPU経路の性能受入へ流用しない。
