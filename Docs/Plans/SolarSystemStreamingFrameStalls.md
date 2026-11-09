# SolarSystem：近接frame悪化の解消と既定経路の最終判定

## 合意した目的と不変条件

2026-11-01、利用者が実装を指示した計画。Job＋BurstのCPU削減を維持し、水星・火星の近接frameと全8惑星の実時間を改善する。単一pool、Logical精度、生成値、N・最大LOD・画質・安全判定・117秒基準尺を維持する。メッシュ共有・別生成方式への置換は含めない。

全8のCPUをLegacy比30%以上削減し、惑星別の移動中Descend・Observeの中央値/p95と全8実時間をLegacy比105%以内とする。数値・描画・接地・取消・解放に回帰がないことを必須とする。未達または有効な比較が未完了ならWindows Editorの既定はLegacyへ戻し、Jobsの明示指定を残す。Burst無効・非対応経路はLegacyを維持する。

## P0：計測だけを追加

取得数・予算・スケジューリングを変えず、Host.Tickをcatalog、関心合成/通知、要求評価、取得計画/開始、完了回収、整合検証、store読書き、decode、evict、pruneへ分ける。ローカル読込、cache読書き、hashを区別する。Stopwatchの共通時刻にHost ID・世代・天体・キー/Content ID・bytes・thread・先行準備/通常の区分を対応づける。

StreamingHostConfigに任意の診断先を追加し、CoreのUnity非依存を維持する。Unity側でProfiler markerへ接続する。固定容量bufferで詳細を保持し、処理中に文字列整形・ログ・CSV出力をしない。欠落を明記する。待ちと実行、親子区間は重複加算しない。既存の入力/キュー/回収/GPU/移動許可待ちと対応づける。

水星・火星を順序違いで測り、要求数・bytes・cache階層・decode・生成・描画・退避・GCを長いframeに対応づける。短いCPU Profiler runは性能比較から分離する。主時間を処理と要求へ帰属し、疑似取得元・固定payload・同じ要求列で候補を区別できるまで原因修正へ進まない。

## P1：確認できた原因を順番に修正

- ローカル取得/cacheが支配するなら、その処理を有界workerへ移しmainは開始/回収を行う。
- hash/CPU decodeが支配するならUnity非依存codecだけを有界workerへ移し、Host所有threadで採用する。
- 関心・候補・sort・evictが支配するなら順序/優先度/保護を保ち重複走査・一時確保を減らす。
- 同一Hostの重複pumpなら有効な処理機会と公開順を保って重複を統合する。
- 他区間なら観測された生成/回収/描画だけを切り分けて変更する。

workerは最大1本から開始する。Host/record/lease/pool/GPUは従来の所有threadで扱い、Host全体を並列操作しない。ファイルは既存IByteRequest、cache/decodeは必要な任意非同期契約だけを追加しPendingをmiss/失敗にしない。投入前に入力/出力を予算へ予約し、先行準備/通常の上限を維持する。世代更新で古い結果を公開せず一度だけ解放する。mainで未完了Taskを待たない。整合検証/不正報告、同期・HTTP・WebGPU・非対応decoderを維持する。予算縮小、要求減、安全緩和、待ち増だけでは修正としない。

## P2：回帰と比較

地形145件を基準にStreaming/先行準備Gateを実行し、追加テストの明示filterとXML実行名を確認する。遅延、cache hit/miss、破損、失敗、重複、予算、A→B→C、再選択、取消直後完了、Play終了/Domain Reload、数値/bounds/接地、二重処理/解放/残留を検査する。

固定した同一sourceでLegacy→JobsとJobs→Legacyを各3対、計6対。水星・火星の合格後に全8へ進む。対の比率について全6対と順序別3対それぞれの中央値で判定する。1920×1080、117秒、同じ出発/設定、画像なし自然dt、Profilerなし。caseごとの新しい検証cacheを使い、利用者/OS cacheは削除しない。停止中/移動中、進行bin、最大frame、200/500/1000ms超を保存し、再現する長frameを平均で隠さない。

画像は別runで両経路各8枚。対象描画と状態を撮影frameで確認し、背景一致を合格にしない。開始メモリ80%未満、80%以上で所有GCと影響を記録、85%以上で所有要求だけを正規取消する。欠落/取消/source変化は成功としない。既存Editorは止めない。

## P3：判定と成果物

必須条件を満たす場合だけJobs既定を確定する。未達/未検証ならLegacy既定へ戻す。原因・修正・比較値・画像・解放・採用判定を同じRun IDへ対応づけ、近接改善計画/最終検証を整合させる。コードやテストだけの成功を性能合格と扱わない。

## 現在の状態

P0の主要I/O停止を確認し、P1のローカル取得/cache非同期化と機能回帰を完了した。現状の証拠に基づく採用判断は確定済み（下記P3）。証跡は`TestResults/SolarSystem/streaming-stalls/`。前回の採用判定はSolarSystemJobsBurstFinalVerification.mdを参照し、今回の修正結果と混同しない。

### P0で確認した事実

| 診断run | active cache書込の最大ms / 累計ms | active pack読込の最大ms / 累計ms | CPU decode最大ms |
| --- | ---: | ---: | ---: |
| Mercury Legacy | 1776 / 3355 | 111 / 3847 | 6.7 |
| Mercury Jobs | 2088 / 2746 | 949 / 4276 | 8.5 |
| Mars Jobs | 684 / 2434 | 417 / 2676 | 0.5 |
| Mars Legacy | 3496 / 6745 | 97 / 647 | 6.1 |

全4runは共通source、trace欠落0、正常完了・資源残留0。水星Legacyの2243ms frameではStorePut/CacheWriteが1776ms、GC増分0。火星Legacyの3829ms frameではCacheWriteが3496msだった。期間は包含時間であり親子を加算しない。Traceとframeは共通Stopwatch ticksで対応づける。Tick外の長いframeもあり、I/Oだけですべて説明できたとは扱わない。診断runの数値を採用比較へ使わない。

固定payloadと閉じたgateで、同期cache書込だけがHostを停止し、非同期版はgateが閉じていてもHostを返すことをCPU試験で確認した。cacheのPending、Invalidate、破損再取得、取消・解放も確認した。初回の実Unity Streaming Gateは診断3caseを含む115/115成功。その後のI/O修正は別Gateで判定する。

### P1の所有権と範囲

追加するI/O dispatcherはSolarローカルHost間で共通の最大1本。FileByteSourceの同期処理とdisk storeだけを呼び、Host/record/decoder/lease/地形pool/GPUは元の所有threadを維持する。MemoryStoreはHost所有thread、disk索引はI/O workerだけが操作し、存在情報は安全に公開する。cache読込は任意のIAsyncContentStore、pack取得は既存IByteRequest。Pendingをmissへ変換せず、取得失敗や破損は従来経路で処理する。

queueは最大64件、sessionの要求metadataは最大128件。入力/出力の予約を取れない読込はworker queue投入前のPendingに保つ。要求bytesが上限を超える場合は明示失敗とする。writeは既存bufferをRetainし、予約はsession上限の半分以内、読込を優先する。任意cache書込を予約できない件数はSkippedCacheWritesとして記録する。decoded/encoded/in-flightの既存上限を増やさない。先行準備から通常への引継ぎでI/O予算も復帰する。

取消は未開始の実I/Oを開始せず、開始済みI/Oは終了後に結果を捨てる。予約は実I/O終了まで解放しない。終了receiptはI/O worker/予約bytesの0も待つ。HTTP/WebGPU/content manifest経路は変更せず、sync/workerの診断切替を用意する。CPU decodeはP0で主因でなかったため非同期契約を追加しない。

### P1の回帰状況

`p1-owned-tests/results.xml`はStreaming/VG接続/先行準備205/205成功（新I/O8caseを含む）。`p1-terrain-gate/results.xml`は145/145成功。共有Editorで開始したGateはPIDが消失し、XMLなしのためUnavailableとした（終了原因は未確定、既存Editorの終了操作はしていない）。CPU側の固定payload検証は診断3caseとI/O8caseの11case成功。これらの回帰を性能目標の達成へ読み替えない。採用はI/O改善を採用、Jobs既定化を見送りとして確定した。

## 確定した採用判定（P3）

利用者の「採用判断して」の指示に基づき、現状の証拠で次を確定する。この採用判断のための追加計測は行わない。

| 対象 | 採用判断 |
| --- | --- |
| ローカルpackの有界I/O | 採用。Windows Editorの対応経路で既定有効 |
| 通常の地形生成backend | Legacyを既定として採用 |
| Job＋Burst | 明示選択の経路として保持。既定化は見送る |
| 単一pool・画質・LOD・安全判定・117秒基準尺 | 維持 |

同期I/Oの停止は処理別計測と固定payloadで再現し、修正後にmain thread上のI/Oが0件、機能211件・地形145件成功、復元/解放成功を確認したためI/O改善を採用する。JobのCPU削減の既存実測は保持するが、近接frameの問題が解消したとは確認できず、現行の通常経路にはLegacyを採用する。これは判定待ちの暫定設定ではなく、現在の採用決定である。

Windows Editorのbackend既定をLegacyへ戻した。Jobsは明示指定で使用でき、Job/Burstの数値計算・非同期Logical準備・bounds依存Jobは保持する。ローカルpackの有界I/Oは両backendに適用する。`final-default-mercury`のsummaryで実backend Legacy、完走、I/O/Native/worker残留0、Scene復元を確認した。

最終sourceの`final-functional-gate/results.xml`は211/211成功（I/O8case、診断3caseを含む）。地形は`p1-terrain-gate/results.xml`の145/145成功。新しいI/O予約/投入/回収待ちは実I/Oと別のイベントとして記録し、実行時間や並列処理へ加算しない。`FrameBudget`の文書もデコード開始判断の目安へ訂正した。

`p1-mercury-jobs-diagnostic`ではmain threadのLocalRead/CacheRead/CacheWriteは0件、通常Host.Tick最大17.7643ms。I/O完了914件、失敗0、書込省略0、予約peak727428bytes。終了receiptのI/O/Native/worker残留0。約571.7msのframeはGC回数が1増加し、Host.Tickは約1.4ms。別の236.3ms frameは地形Prepareが87.3msだった。I/O停止を除いた後の残りをJobの数値計算へ帰属させない。

`p1-cpu-near-start`は17frameの別CPU capture。runtime CPU中央値33.80ms・最大81.33ms、描画内部markerの最大62.1ms、GPU timingは未取得。並列markerをwallへ足さず、この短い診断を性能採用へ使わない。`final-default-mercury`でもmain I/O 0、I/O失敗/書込省略0、予約peak727428bytes、完走/復元/解放を確認した。

最終の順序交替比較は`final-near-exclusive-2/acceptance.json`がUnavailable。別Unityが継続しているため第1対の開始前に抑止され、成功対は0。先行の`final-near`もsource snapshot中の生成asset削除で未開始だった。同じRun IDを再実行して成功へ上書きしていない。したがって全8の採用比較と、修正後sourceの品質画像は未実施。CPU30%削減・近接105%以内・全8実時間105%以内を今回満たしたとは主張しない。

実装・機能回帰・Legacy既定での採用判断は確定済み。未実施の順序交替/全8比較と修正後の品質画像は未検証のまま記録し、成功へ変更しない。これらは今回の採用判断を閉じる条件にはしない。将来Jobsの再既定化を提案するときに、排他とsource安定を確認した新Run IDでnearの各6対、合格後のallと別runの品質画像を実行する。自動では再開しない。実装証跡は`TestResults/SolarSystem/streaming-stalls/implementation-verification.json`、採用決定は同directoryの`adoption-decision.json`。
