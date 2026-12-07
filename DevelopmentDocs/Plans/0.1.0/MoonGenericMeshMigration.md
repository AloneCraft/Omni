# Moon2 の汎用メッシュ VG 化と視点の揺れ修正

> 2026-11-15 に Scene の名前を入れ替えた: この文書の Moon2(汎用版)は今の `Moon.unity`、Moon(Surface 版)は今の `OldMoon.unity`。作るツールは `MoonGenericSceneBuilder`(OldMoon → Moon)と `MoonSceneBuilder`(OldMoon を作り直す)。以下の記録は当時の名前のまま。

## 背景

2026-10-27、ユーザーが本計画の実装を承認した。対象は `G:/Unity/6.6/Omni`。
Moon は Surface 版の比較対象として維持し、同じフォルダへ Moon2 を追加する。
最初の受入環境は Editor の Game View。Moon / Moon2 の画像と動画をユーザーが確認した後にだけ横展開する。

## 変更前に確認した挙動

- `PlanetHeightTerrainSource` は `PlanetCellSelector` で選び、共有格子 page の instance を描く。
- `IVirtualGeometryDrawable` は描画の共通入口だが、選択・生成・常駐の全面統合は未実装。
- Moon の周回は `TrySampleHeight(..., spacing=0)` の全帯域高さを追従する。描画は帯域制限と三角形補間を使う。
- 変更前の周回は現在時刻の高さを確認してから時刻を進め、Apply は移動先の取得に失敗すると以前の高さを使っていた。
- これらはコード上の事実であり、今回の視点の揺れとの因果関係は再現・計測が必要。
- connected archive の GPU ロードは未受入のため拒否される。この拒否だけを解除して使用しない。

## 過去設計から引き継ぐ仕様

`VirtualGeometryCommonClusterContract.md` の可変数 group、準備後の原子的置換、粗い被覆の維持、世代と描画完了を使う寿命管理を引き継ぐ。
`VirtualGeometryArchiveConnections.md` の境界 identity と canonical 座標を引き継ぐ。既存の共通 float frame の CPU 受入を、異なる局所原点や GPU の受入へ一般化しない。

## 目的

- 全球から地表 1 cm まで、現在の月の形状・質感・照明・HUD・経路を維持する。
- Moon2 は通常モデルと共通の cluster 階層・LOD・page 常駐・資源寿命を使う。
- 地表付近の揺れを再現し、カメラ・地形・frame 間隔を区別して原因を修正する。

## 非目的

最初の節目では SolarSystem、EarthToMoon、CosmicScale の資産や既定経路を変更しない。
地球の新しい地形表現、全惑星の最細部の事前生成、予算の自動拡大は行わない。

## 提案設計

惑星は標高・ノイズ・変位を評価する geometry producer とする。局所 mesh、安定した ID/世代、bounds/error、置換 group と page の準備状態を共通 VG へ渡す。共通選択器は cube 面や XY を持たない。
静的資産と実行時生成の双方が、同じ group の選択・常駐・描画寿命管理を使う。実行時の生成は Editor の native meshoptimizer を要求しない。
Logical 原点と canonical 境界を保持し、局所化は Logical 差分後に行う。隣接 group の準備完了前は被覆を交換せず、描画完了前に slot を再利用しない。
接地用には描画に対応する局所三角形と準備状態・世代を問い合わせる。静的 mesh の Import 設定と既存資産形式を維持する。

Moon2 は Moon とカメラ・経路・HUD を共用する。データと材質設定の正本を共有し、実行時資源の所有を分離する。Forward / Depth / DepthNormals、Radial、色 tile、変位・POM の契約を揃える。

変更前後の提示は A（変更前Moon）、B（視点修正後Surface版Moon）、C（汎用版Moon2）の3構成とする。同じ姿勢・解像度・照明の画像、差分、同一区間の動画と視点/地面/LOD/frame時間を対応付ける。画像保存による計測負荷は画像なしの対照実行と区別する。

視点の修正は再現結果に基づく。候補姿勢と高さの準備を先に確認し、準備済みの組だけを反映する。描画との高さ不整合が原因なら、保護された接地 mesh に対応する高さを使う。位置の平滑化だけで隠さない。

## 影響範囲

共通 VG の生成・選択・常駐 adapter、惑星 producer、Moon の周回・streaming・scene builder・受入ツール、対応テスト。既存変更は作業前 snapshot で区別する。

## 移行手順

1. 現ソースの hash と変更前 snapshot を保存する。
2. 揺れの変更前記録を取得し、独立した原因を切り分ける。
3. 汎用供給契約と非惑星 fixture のテストを追加する。
4. Moon2 の生成・描画・接地を接続し、確認した視点の原因を最小修正する。
5. Editor で matched capture と実周回の動画を提示する。
6. ユーザー確認後、SolarSystem → EarthToMoon の Earth/Moon → CosmicScale の Moon/Earth の順に移行する。
7. Windows、WebGPU は Editor の受入後、それぞれ独立して検証する。

## テスト計画

経由点、30 m 以下の下降、2 m/10 cm/1 cm、水平移動、上昇、loop、pause/restart、取得待ちを調べる。
汎用 mesh は不規則な三角形と可変数 group、未準備、予算不足、取消、退避/再読込、複数 camera、世代更新、描画中の保持を検査する。
境界は同/異 LOD、cube 面、角、巨大原点を、座標・接続構造・GPU 画像に分けて評価する。
Moon と Moon2 の同じ姿勢・解像度・照明で color/depth と実周回を比較する。対象画素の存在を確認する。
Moon/VG/Streaming の対象テストから開始し、共通基盤の変更後に関連全体へ広げる。CPU/GPU 時間、frame ばらつき、常駐量、待ちを比較する。

## リスクと対策

別チャットと同じ checkout/Editor を共有する。未コミット変更を維持し、外部編集 batch と既存 protocol-v2 を使う。Editor の idle 表示だけで排他確保とみなさない。
全帯域高さと描画 mesh の差、候補時刻の取得待ち、LOD、frame 負荷は別の仮説として実験する。
CPU 契約の成功だけで GPU、画像、Player を合格にしない。結果・XML・画像・動画・hash は Run ID で対応付ける。

## 実装状態と受入残件

姿勢と高さの候補をまとめて公開する処理と、固定した接地meshから高さを取得する処理を追加した。接地frameの中心を描画と同じ変位後の原点へ修正し、標高入力の準備前に高さ0のframeを作成しないようにした。入力待ちのまま準備済みとされたframeでは、4,485頂点のfloat位置が2,130種類に潰れる事象を観測した。

修正後の固定姿勢・地表1cm試験では、同じCameraの描画後に記録した準備済み69frameで視点XYZ/地面高さの変動0、足元LOD30、接地高さと描画mesh高さの差0を確認した。通常周回と変更前後の動画も記録したが、PNG保存の負荷と画像なしの計測を区別する。通し周回の完了だけで全区間の揺れ解消や性能向上とは判定しない。最新資料は `TestResults/MoonGenericMesh/B7-fixed-foot-after-render-20261027/` と `Comparison-AB8-20261027/` にある。

汎用供給契約、可変入力のcut、既存page streamingへの接続、Moon用adapterをAssetsへ統合した。通常meshと動的sourceの両方を `VirtualGeometryGroupSelection` へ接続し、通常mesh側の複数consumerを持つDAGと動的source側のlazyな置換graphを同じ選択器で扱う。惑星のquad間隔はサンプリング密度の選択値であり、幾何誤差の保証に読み替えない。

境界の共有頂点と明示indexの基盤は `VirtualGeometrySharedVertexConnections.md` に従う。Moon2では内部頂点の局所float位置と共有境界のLogical正本を分け、境界は同じcanonical GPU slotを参照する。惑星producerは2:1のcutと16種類の辺分割patternを供給し、接続三角形で粗い辺を置き換える。regular部分のroot/leafが同じ三角形を表す場合はindex範囲とplaceholder頂点を共有する。一般の不規則meshへ格子規則を強制しない。

共有位置・材質座標の原点はLogical差分とhi/lowの局所差分で対応させる。公開cutがLODを決め、接地用の三角形は同じCamera・公開世代のGPU位置から返す。接続page内部で別のLODへ切り替える構成は拒否する。sourceのepoch途中変更は既存GPU poolへ流し込まず、新source instanceをConfigureして旧poolのGPU完了後に交換する。in-place hot updateは未実装。

境界入力も含めてmesh pageの準備状態を判定し、初回は準備済みrootの被覆から公開する。公開済みcutと準備中cutを保持し、GPU転送予算を複数frameに分けても同じ準備を作り直さない。新しいcanonical frameを予算内で確保できなければ旧cutを維持する。canonical slotとframeの退役は全Cameraの完了sequenceを待つ。

pageの準備に必要な共有境界の高さ入力は、そのpageの要求優先度を引き継ぐ。入力だけを固定の低優先度へ落とさず、低い要求を接地用の最優先へ昇格させない。準備済みの境界正本は再利用し、独立したregion組立で必要な追加取得は既定の低優先度を使う。

Moon2 sceneは生成済み。固定2mで公開が9領域/LOD1に留まる問題は、mesh要求の優先度が共有境界の高さ入力へ伝播しないことを再現して修正した。同じ姿勢の修正後は747領域/LOD21へ進み、準備待ちが解消した。低優先度要求の強制昇格やqueue予算の拡大は行っていない。

修正後の通し周回T4は全14段階を完走し、2,634 frameと1,188枚の画像を記録した。準備済みのtargetLevelとmeshLevelが30で一致する44 frame、そのうち高度1cmの20 frameでは接地高さと描画mesh高さの差が0だった。準備待ち779 frameと、異なるLODの高さ差を合格sampleへ数えない。Surface・旧Generic・修正後Genericの3面動画は共通の記録区間route 2.4〜209.3秒で対応付けており、実時間の性能比較ではない。

固定2mの色比較はLogical位置・姿勢・解像度が同一で、対象地形を描画している。別途、同じCameraのVG描画後に色と深度を同一frameで取得し、両方式のview/projection行列が一致することを確認した。共通地形1,385,031画素のrender-eye深度相対差は中央値2.16e-7、99百分位0.000724だが、1%を超える133画素を含み、最大差0.4783を保持する。Radial有効時の値を物理的なメートルと読み替えず、画素完全一致や全視点の同等性を合格としない。

安定した作業ソースでVG 835件成功・1件明示除外、Moon 87件成功、Streaming 260件成功を確認した。基盤コミット候補単独のC#隔離コンパイルは別に確認し、候補単独のGPU/Shader受入とは区別する。実シーンの性能受入とユーザーによる見た目の確認は残っている。結果・XML・source hashは `TestResults/MoonGenericMesh/ConnectedIntegration-20261028/balance-stall-20261028/`、3面動画は同階層の `T2-T3-T4-comparison-20261028/route-aligned-tour.mp4` に対応付ける。

3072slot・4485頂点/slotの同条件で、接続poolの内部位置12B/属性16Bと共有境界表を測定する。canonicalのCPU slot表と変換scratchは使用数に応じて確保し、固定GPU容量を増やさない。小さいfixtureでは参照表の固定費が勝って容量が増える場合があり、cold作成、準備済み公開の再利用、描画CPU/GPU、実シーンの標高生成を別の計時範囲として報告する。数値は `ConnectedIntegration-20261028` の測定条件と結果に属し、他の惑星の合格基準へ流用しない。

## 合意状態

2026-10-27の継続指定により、共有化の容量と資源作成時間の改善をMoon2組込みと同時に進める。位置のLogical正本・描画位置・GPU完了前の保持を維持し、公開位置だけのGPU表、既存VGと同じ八面体法線、領域ごとのUV範囲での適応圧縮を使う。UV範囲を共有できない属性や定数/広範囲UVはfloatを維持する。領域ごとの独立した位置量子化は導入しない。位置の局所化に重複していたLogical差分を除き、同一の準備済み世代/原点の資源再利用を検討する。cold作成と再利用の時間は分けて測定する。

ユーザーは計画全文の実装を明示承認済み。2026-10-29の比較動画レビューでは、Surfaceが最もリアル、旧Genericは凹凸が弱い、修正後Genericは色が乏しいと指摘され、見た目の受入は未達。横展開の開始条件は未充足。

動画route27.5秒付近の旧Genericは最深LOD0、Surfaceと修正後GenericはLOD4だった。修正後Genericの元画像には色タイルGPU0枚・upload0・exact/ancestor/none=0/0/33624を記録しており、色画像未到着時の灰色fallbackである。旧Genericには同時点で色タイル10枚が到着していた。旧版は修正前の比較資料であり、採用候補ではない。

別の固定route27.5秒で60秒静止する比較では、両方式のLogical位置・姿勢・高度が一致し、45秒以降の画像でGeneric128枚、Surface94枚の色タイル到着を確認した。地形画素unionの平均RGB絶対差は0.379/255だった。ただし、移動中の色配信の追従は未解決であり、静止して到着を待った結果をその受入へ流用しない。高さ要求と色要求の優先度差は原因候補で、runtimeの要求状態を区別するまでは確定原因としない。記録は `UserVisualReview-20261029` に保全する。


## 色要求と初期表示の現行処理

表示セルの材質要求には、固定値1ではなく同じViewで計算した画面誤差を渡す。非有限・負値は既存geometry controllerと同じ0へ正規化する。接地の強制優先度や取得予算は変えない。実TryPlaceを通す回帰は修正前20成功/1失敗、修正後21成功で、配置・Logical原点・高さ未準備時の拒否も維持した。

初回は実際の色root6面だけを通常の優先度1で先行要求し、地形公開後まで色要求を待つ依存を除く。描画要求と6面のCPU Residentが揃ったら所有interestを解放し、disable/destroyでも解放する。GPUへの配置と実際の色propertiesは従来の描画経路だけで行い、Exact/Ancestor/MissingやReadyを先行取得から偽装しない。非表示設定initialColorPrefetchは検証時の切替に使い、既定は有効である。

同一コード・ディスクキャッシュなし・順序を入れ替えた各3回のEditor実行では、初期化からの最初のgeometry submission中央値は無効1.222秒/有効1.178秒、色properties観測は無効2.865秒/有効1.324秒。各条件の幅と全6runはStartupBenchmark/summary.jsonに残す。少数のローカル測定であり、プロセス起動全体、HTTP、冷えたOSキャッシュ、Windows/WebGPUの速度へ一般化しない。約2.5秒の保存画像では、無効側は色画像なし、有効側は月面の色画像を表示していた。

周回観測は終点直前0.05秒の描画を必要とせず、成功した自動経路のCompletedLoops増分で終了する。Seekや手動姿勢では増やさず、C7の短い自然周回で自動終了を確認した。1frameで複数周を飛び越すケースの正確な周回数は未検証。観測はInitializeの段階時刻・geometry submission・sourceの色counterを記録し、GPU画素と区別する。

T5は全14段階と1cmの準備済み24frameで接地高さ差0を記録し、最初のloopをCSVで確認した。ただし旧recorderが終点判定を逃し、所有Playを手動停止したためformal recorder結果はUnavailableである。これを自動完走Passedへ書き換えない。見た目の最終受入と横展開条件は引き続き未充足。


## ローカルpackの永続化と初期表示

通常のローカルpackは、そのpack自体を永続的な入力として直接読む。設定useDiskCacheが有効でも、HTTPでも擬似回線でもない場合は追加のFileStoreを作らず、MemoryStoreと元packを使う。HTTP配信と擬似回線では既存のディスクcache設定・内容ID検証・予算を維持する。保存済みcacheの削除や設定assetの自動保存は行わない。

同じコンパイル済みコードでprefetchを有効に保ち、disk on/off/off/on/on/off各3回のEditor比較では、初回geometry submission中央値はcacheあり2.378秒、なし1.132秒、色propertiesは2.420秒/1.253秒だった。StreamingFactoryの中央値は.130秒/.000350秒。StartupBenchmark/disk-summary.jsonに全run・幅を保持する。OS cacheやプロセス起動全体は統制しておらず、HTTP/Windows/WebGPUの速度へ一般化しない。

この条件比較を根拠に、同一ローカル入力の重複したディスク保存を省く。キャッシュ内の個別処理が遅延に占める割合は未計測であり、FileStoreの一般的な性能不良とは断定しない。


修正適用後、設定assetを変更しない通常起動3回では初回geometry中央値1.229秒（1.187–1.982秒）、色properties1.405秒（1.337–2.099秒）だった。全runで実Disk=false、6root Resident後の先読みinterest解放を確認した。通常設定のままroute27.9秒付近でLOD4と色画像195枚を表示しており、以前の色0やT6のLOD2と区別する。LocalPackCacheCandidate/default-summary.jsonとL01-defaultの実PNGが対応する。Moon全90件はRed89/1からGreen90/0へ変わった。

T6はキャッシュありの旧profileで全14段階を832.562秒、3677frame、1951PNGで自然完走し、準備済みLOD30の33frame（1cm16frame）で接地高さ差0を記録した。待機1681frameとメモリpeak72.99%を保持し、性能や見た目の合格とはしない。最終profileの冒頭比較はsurface-vs-generic-default-startup.mp4（共通route1.2–34.5秒）で、T6全行程動画と混同しない。
