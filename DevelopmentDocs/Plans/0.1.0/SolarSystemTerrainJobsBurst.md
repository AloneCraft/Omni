# SolarSystem 地形生成の Unity Job System＋Burst 実装計画・現状

## 方針と不変条件

利用者の実装指示により、P0の計測から段階的に実装している。単一の地形pool、最大LOD、TargetPixels、格子数N、skirt、色解像度、Logical座標の精度、描画・接地の安全判定を維持する。Transfer=4 / Descend=7 / Observe=1 / Depart=3秒、8惑星117秒は基準尺であり、生成待ちを含む実時間の保証ではない。

利用者は生成アルゴリズム変更、再利用、各処理のプロファイリング、可視範囲への生成限定も指示した。改善が不足する場合は粗い描画可能な地形で移動し、到着後に細分化することを認めている。この進行規則の緩和は数値カーネルの高速化と分けて評価する。未知の高さをReadyにすること、現在描画の消失、pool二重化は認めない。

関連する正本は [SolarSystemTourPacing](SolarSystemTourPacing.md)、[SolarSurfacePredictiveStreaming](SolarSurfacePredictiveStreaming.md)、[SolarSystemSelectionPrewarm](SolarSystemSelectionPrewarm.md)、[SolarSystemVisibleHeightBounds](SolarSystemVisibleHeightBounds.md)、[OmniUniversalInvariants](../../OmniUniversalInvariants.md)。

## P0の観測と適用範囲

Unity 6000.6.6f1、Burst 2.0.0、Collections 6.6.0、Mathematics 1.4.0を使用する。packageの更新は行っていない。Runtime asmdefに解決済みのUnity.Burst / Unity.Collections参照を追加した。ECS移行は行わない。

**Fact**: P0水星診断（Run ID `021a57b0f01f4f0fa225b19f28d611c0`、約109.8秒、完走ではない）では、workerの高さサンプル実行累計29.6秒、格子・組立1.71秒、worker投入待ち0.16秒だった。並列CPU時間をwall停止時間へ足さない。頂点組立だけを速くしても、高さ準備とメインスレッドの選択・資源待ちは残る。

**Decision**: Readyの高さ配列からの生成を先にJob化し、その後、既知の増幅noise数値計算を追加した。取得・検証・デコード、Host操作、pin、基底標高の補間、CPUでのbounds確定、cluster boundsとGPU転送はJob外に残す。選択直後のHost先行準備Taskは継続する。

| 現行経路 | 実装した境界 | 残る処理 |
| --- | --- | --- |
| PlanetHeightTerrainSourceのReady ring | mainでringを所有するNative入力へコピーし、融合Jobへ投入 | 入力の取得・ring取り出し・コピー・公開 |
| pack細部 / Earth / Venusの既知の増幅層 | managed workerで基底標高を配列化し、不変のnoise帯域係数とともにNativeへ渡す | 基底補間、worker投入待ち、main回収待ち |
| PlanetMeshGeometrySource.ReadAsync | Task公開契約を維持し、同じNative leaseへ接続 | 非対応providerとWebGL等は既存fallback |
| 接地triangle soup / SurfaceSampler | 既存式を正本として維持し、描画とのbit一致を試験 | 初期版ではJobへ一括移植しない |

汎用地形sourceのbackend既定はLegacy。SolarSystemのWindows EditorではBurstが有効な場合にJobsを選び、Burst無効時はLegacyへ戻す。Windows Playerは明示指定だけとし、Playerは別途受入が必要。HTTP / WebGPUの取得経路、非thread-safe provider、既存GPU生成の選択を同時に変更しない。近接改善と最終比較の状態は`SolarSystemBurstCloseRangeFrames.md`を参照する。

## 数値カーネルとNative入出力

`PlanetCellBuildFrame`にLogicalのframeから有限なdoubleのtangent・方向・basis等をsnapshotする。絶対座標を早期にfloatへ落とさず、元の安定差分式を使い、Cell相対頂点だけ既存のfloat32へ変換する。

`PlanetCellNativeBuild`がPersistent NativeArrayとJobHandleを単独所有する。managed配列、delegate、interface、Unity object、StreamingHostはJobへ渡さない。

| 入出力 | 所有・形式 |
| --- | --- |
| 基底の高さ / 陰影 | 各(N+3)² double。Schedule前にコピーし、Jobが独占する |
| tangent行列・方向・相対点等scratch | 14組相当のdouble配列と行・列offset。Cellごとの領域 |
| noise層 / octave | blittableな半径・範囲・陰影flag・逆波長・振幅・seed。128層 / 256 octave以下 |
| 頂点 | 既存32BのPosition / Normal / UV、(N+1)²+4(N+1)個 |
| 結果 | Ok、Burst実行識別、height min/max、bounds |

実装はCell間を並列化した融合 `IJob`。`FloatMode.Strict / FloatPrecision.High`を使い、ring → noise加算 → 頂点・中心差分法線 → skirtの順に処理する。陰影分離、noiseの内側から外側への加算順、UVのfloat規約を維持する。Cell内parallel化や3段Job分割は未採用で、追加Schedule費用を測ってから判断する。

Burst内のVector3.magnitude由来のboundsにbit差が出たため、頂点生成後の非Burst依存Jobで既存CPU式のboundsを確定する。最終handleの完了確認後にmainへ回収し、許容差を広げて合格にはしない。数値入力のNaN / Infinityや不正metadataをReadyへ公開しない。

## 分割・依存関係と非同期回収

```mermaid
flowchart LR
    A[取得・decode・pin] --> B[managed基底標高の準備]
    B --> C[mainのNative snapshot]
    C --> D[Cell融合Job: ring / noise / assemble]
    D --> E[完了済みだけ回収・世代照合]
    E --> F[CPU bounds・既存単一poolへ転送]
    F --> G[既存の描画・移動安全判定]
```

Cell同士に不要な依存を付けず、完成したCellを個別に回収する。通常frameはIsCompletedを確認したhandleだけCompleteする。未完了TaskのWait / Resultや未完了Jobの同期Completeを通常の移動判定から呼ばない。Task adapterは完了済み準備TaskだけGetAwaiter().GetResultで回収し、継続はRunContinuationsAsynchronouslyとする。

状態は Requested → WaitingInput → Preparing → NativeAdmission → Running → Completed → Accepted / Discarded → Released。取消後の実行中JobはRetiringへ移す。配列を強制解放せず、有限の計算終了後に破棄する。

採用時はsource世代、slot version、key、pool実体を確認する。body / provider / N / backend / pool変更、OnDisable、取消後に遅れて返った結果は新世代へ渡さない。接地cacheに保持される頂点bufferを再利用bufferへ返さず、別Cellの回収コピーで接地形状を上書きしない。

## 予算・生成範囲・資源解放

- Native leaseは最大24件、要素payload合計16MiB以下。取消・retire待ちも同じ台帳へ含める。N=64の実測ピーク例は15,541,632B。allocator metadata、managed snapshot、接地cache、Editor全体の増分とは区別する。
- managed入力の消費workerは最大6。可視優先経路のCPU queue / 実行 / 未回収は32セルの有界admissionを使う。Unity全体のJob worker数は変更しない。
- 現在の全Viewが必要とする親子、root、接地を優先し、必須予約は最初の未生成の祖先と4兄弟から段階的に生成する。予約容量・完成判定は必要closure全体を維持する。
- 視界から外れ、他のView・接地・必須予約にも不要になったCPU要求は協調取消する。実行中Jobは終了後破棄する。新しいセルはworkerが1つ完了するごとにqueueから進める。
- 自動探索の停止中は同じ予約世代をpollし、完成後に最新の経路全点を再選択してから移動する。手動操作は毎回Viewを評価する。任意の遠方先読みは必須の生成待ち中に休止する。
- 現在cut・祖先・接地の保護集合は同期した割当batch内で共有する。GPU退役待ちで要求を捨てず、同じ空き不足の全pool走査を後続セルで繰り返さない。
- Play終了 / Domain Reload / Editor終了では所有handleを集約して完了・解放する。PlayerLoopとEditor更新の共通pumpは二重登録しない。通常のOnDisableは完了待ちleaseをretirementへ渡す。

局所的な標高上下界から可視候補を絞る実装は比較switchを設け、共通Runtimeでは既定off。Windows EditorのSolarSystemでは段階的進行とともに有効にする。未知・面境界では全球boundsへ戻す。実頂点を含む保守的範囲を使い、LOD品質を下げない。詳細は局所bounds計画を参照。

## 各処理の計測

要求世代とbackendを付け、入力の準備待ちと実計算を分ける。ProfilerMarkerの入れ子と並列threadの累計を合計してwall時間と呼ばない。

| 区間 | 記録 | Job化の直接対象 |
| --- | --- | --- |
| 要求 → データReady | Host取得・decode、cellDataWait | 対象外 |
| 照会予算 / worker投入待ち | cellBudgetWait / AdmissionWait、workerQueueMs | scheduler側の間接効果 |
| 入力準備の実計算 | Basis / ShadingBasis / PrepareBands、workerSampleMs | 基底補間はmanagedに残る |
| Native投入 | InputCopySchedule、admission数、payload台帳 | コピー・割当はJob外 |
| Jobの実計算 | Ring / HeightDetail / Assembleのnsと呼出数 | 直接対象 |
| 回収・公開 | Recover / Worker.Collect / Gpu.StoreSlot / Dispatch | boundsは非Burst依存Job、転送はmain thread |
| 要求評価 | Selection.Required / RequiredPoll / Optional / Visible / Flush、Allocation.Required / Protection | 生成範囲・重複削減として別評価 |
| 移動可否 | Motion.View / Sample / DataStatus / Color / Advance、Ground、Director各区間 | 安全規則を維持して費用を測る |

`generation-timing.csv`はinstanceの累計。`generation-job-markers.json`と`generation-process-markers.json`はProfilerRecorderの実行区間。`generation-frame-timing.csv`はCPU / GPU frameとプロセスメモリ。GPU timingが未取得なら未取得と明記する。process private / working setはpsapiで取得し、取得可否も保存する。Editor全体の値をこの変更だけの追加メモリとみなさない。

詳細なCPU Profiler captureは所有中のSolarLive要求IDを照合する固定IPCコマンドで別runに保存する。動的スクリプトコンパイルや画面取得を性能比較runへ混ぜない。

## 検証結果と現状

証跡は `TestResults/SolarSystem/jobs-burst-implementation/`。有限診断のexitCode=4は完走ではない。

| 観測 | 結果と限界 |
| --- | --- |
| P0水星 | 高さ準備29.6秒 / 格子・組立1.71秒。worker累計 |
| Ready配列のみJobs、初期90秒比較 | 進行2.315 / Legacy2.318秒。全体改善を確認できず、既定Legacyを維持 |
| prepared CPU sampling | 同じ32セルで基底・noiseの重複を減らし、最終頂点の同等性を確認。全ツアーの比率ではない |
| P4 provider + Native noise、水星120秒 | 進行2.732秒、停止106.2秒、frame中央値278.0ms。完走未達 |
| 任意先読みの優先順位変更、水星120秒 | frame中央値167.7ms / p95 371.9ms、Motion.Advance累計37.6秒 |
| 停止中予約poll、水星120秒 | frame中央値78.2ms / p95 210.1ms、Motion.Advance累計19.2秒、停止92.3秒。開始warmup差もあり、進行は比較1組で改善率を確定しない |
| 最新の完了済み短いGate | 135 / 135成功。`final-terrain-gate-no-mcp/results.xml`。新Job、既存組立・接地・GPU、予約、色、局所bounds、drawable cut、接地closureを含む |
| 段階的進行・最初の全8惑星 | `progressive-all-jobs`で245.371秒、停止4.999秒、visited=8。旧50ms進行上限を含む版。Jobsの優位性を証明する対照実験ではない |
| 最新Editorコードのオフラインコンパイル | `offline-final-capture`。Unity同梱Roslyn、SolarSystem.Editorの46 source、323参照、error=0。加えて最新のUnity Tundra成功と実行を確認 |
| 採否の3経路比較 | `adoption-matrix-no-mcp`でLegacy / jobs-managed / jobsがすべて全8惑星完走。詳細は採否結果を参照 |
| 途中中断の扱い | `adoption-matrix-prepared-batch`、`adoption-matrix-resumed`、`adoption-matrix-forced-gc`、`final-owned-terrain-gate`はUnavailable。取消・0 frame・XML未生成を合格や性能値に使わない |

数値試験は6面、N=8/16/64、LOD0/12/26、正負・零・不正高さ、skirt、陰影分離、noise多層を含み、位置・法線・UV・bounds・min/maxをbit比較する。Nativeの24件 / 16MiB、旧世代、取消、Play再入、GPU readback、接地buffer不変、view変更時の旧worker取消、32セルの継続実行を確認する。局所boundsは密なサンプルと最終メッシュ全頂点を包含し、取得・decodeの副作用がないことを確認する。

全8惑星は単独runとツアーを区別する。旧50ms進行上限を除いた最新実装でも、3経路すべてが完走した。固体4惑星のresidentメッシュからの観測時高さは約2.002〜2.0065m、終了後Native所有数・payload・worker要求は0、sceneRestored=true。水星の品質画像は別runで確認済み。Windows Player / WebGPU受入は別途必要。途中でDomain Reloadが入ったrunは無効として扱う。

前回のSolar全体の別回帰は245成功 / 1失敗で、`SaturnSceneViewCandidateTests.SceneFrameDrivesIndependentRingPathAt24Meters`が独立したring Scene用Gateでも失敗した。Surfaceを作らないCameraのScene frame経路であり、この地形変更の合格や失敗へ合算しない。関連XMLは`solar-regression-245-pass-1-failed.xml`と`saturn-scene-isolated-failed.xml`。その後の別作業によるsource変更もあるため、現在の広いSolar全体の結果は今回の135件Gateから推定せず未再検証とする。

## 残る手順と完了条件

P4の入力投入でNative要求数をmanaged worker上限6から差し引き、未回収Nativeが6件あるだけでCPU入力workerが0になる問題を修正した。CPU worker6件とNative24件 / 16MiBは独立した上限とし、全体の有界admissionと世代管理を維持する。CPU queueの継続はfixtureと短いGateで確認済み。

1. 短い回帰を維持し、割当・CPU入力・Native投入のボトルネックを処理別計測から分離する。
2. 水星を同じ117秒設定、実解像度1920×1080、出発位置、prewarm、app cache条件で比較する。run固有の検証cacheを使い、利用者cache / OS cacheは削除しない。順序とwarmup差を記録する。
3. Earth / Venus / Marsとガス4惑星を単独確認し、全8惑星ツアーを最新コードで比較する。画像なし自然dtの性能runと品質画像runを分ける。
4. 全工程で優位かつ安全・メモリの回帰がない対象だけ既定切替を判断する。未確認のplatformへ自動適用しない。
5. 実装済みの粗いresident cutでの移動と到着後の細分化を、同じbackend条件で評価する。現在の粗い三角形と接地高さの差を無視しない。詳細は[段階的探索](SolarSystemProgressiveExploration.md)を参照する。

機能合格は、同等な生成値、単一pool、取消・世代・Nativeゼロ残留、通常frameで未完了Jobの同期待ちなし、描画・接地の回帰なし。性能合格はkernelと全工程を分けて示し、停止時間・p95・追加メモリを悪化させない根拠を残すこと。約2分達成は先に保証せず、全8惑星の実測で判定する。

計測開始時の全体メモリは80%未満。現在の共有規約に合わせ85%以上で所有する計測要求を正規経路で取消し、所有するworker / Job / Nativeだけを回収する。80%以上では所有測定中のUnity managed GCを記録する。既存Editor自体は停止・再起動しない。

## 採否の追加評価

利用者の追加指示に従い、Legacy / jobs-managed / jobsを同じ進行規則で比較する。jobs-managedとjobsは同じNative入出力でBurstだけを切り替え、Legacyとの差にはコピー・投入・回収を含める。ツアー完了・停止・frame p95、Warm範囲に入ってから初回の必須地形と色が準備され移動可能になるまでの時間、EditorプロセスのGetProcessTimesによる総CPU時間・実効使用コア数、Native payloadと実メモリを記録する。全体Job worker設定は変えない。粗いcutで進む規則変更と、backendの効果は混ぜない。効果がない、または速度を改善せずCPU資源消費だけ増える経路は既定採用しない。

`Tools/RunSolarTerrainBackendMatrix.py`は新しいapp cacheを各経路へ割り当て、source SHA256・package・Unity版を保存する。画像なし自然dtで逐次実行し、source変更・未完走・CPU計測不能を検出したら比較を止める。共有Editorが閉じている場合だけ`--owned-batch`で既存StartBatchProfile導線を使う。起動初期化に達しない実行はUnavailableであり、不採用を判断する性能値に数えない。

所有batchにはGame Viewの自動描画がないことを確認したため、計測前の初回Play準備と、URP StandardRequestによる1920×1080・各実frame1回の描画hostを追加した。readback・画像保存・固定dtは使わない。共有Editorの描画先は維持する。3経路の全8惑星で実描画・完走を確認した。backend既定の判断は次の採否結果に従う。

`*-controller-memory.csv`と`*-controller-status.json`に所有PID、時刻、全体物理メモリ、所有UnityのPrivate Bytes / Working Set、取消理由を保存する。直近の所有batchではWorking Setが約30GBに達した。Native payloadの16MiBとEditor全体の常駐量を混同しない。88%取消後は共有AIルールに従い、再開指示なしで重い処理を繰り返さない。

利用者の追加指示により、所有batchは80%超でmanaged GCを強制実行する。これは通常backendの高速化とは別の検証用メモリ対策で、1秒監視・同一Domainで最短30秒間隔とする。GC前後のmanaged・Private Bytes・Working Set・全体物理メモリと停止時間・collection countを保存し、GCを含む総時間・p95を報告する。Native配列やGPUは従来の所有規則で解放し、88%取消は維持する。GCによる差をJob / Burstの効果へ混ぜない。

**Fact**: `adoption-matrix-forced-gc/legacy-unity-gc.csv`では83%時に49.3553msのGCを実行し、collection countは476→477。managedは20,004,818,944→20,003,557,376Bで約1.20MiBの減少、Private Bytesは不変、物理使用率も83%のままだった。その後88%で所有batchを取消し、実Camera frame前なので性能比較はUnavailable。同runでは`SolarGasGiantAuthoring.cs`の変更も検出したため、安定したsourceの比較としても採用しない。GCが動作した事実と、圧迫を解消できなかった事実を区別する。

## 採否結果

2026-10-31、所有batchのMCP自動接続を無効にし、同一source hash・117秒基準尺・1920×1080・画像なし自然dt・prewarm on・prepared / visible / local / progressive・経路別の新規app cacheで逐次比較した。OS cacheとshader cacheは維持する。実行順はLegacy→jobs-managed→jobs。途中のsource変更なし、全経路visited=8、強制GC=0、Native / worker残留0、シーン復元成功。

| 経路 | 完走秒 | 停止秒 | frame中央値ms | p95 ms | 総CPU秒 | 平均使用コア相当 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Legacy | 126.407 | 6.428 | 24.676 | 97.639 | 243.344 | 1.925 |
| Job＋Native、Burstなし | 127.168 | 7.035 | 25.034 | 105.059 | 290.000 | 2.281 |
| Job＋Burst | 124.139 | 4.236 | 24.755 | 97.590 | 147.141 | 1.185 |

全体Job worker設定は27で変更していない。Job＋BurstはLegacyに比べ総CPUが39.5%、停止が34.1%減り、完走時間は1.8%短くなった。native kernelのみの速さを全体改善率には使わない。全体p95には高速なガス惑星のframeも入るため、固体惑星の近接frameを別に見る。

| Warm到達から初回の必須地形・色が揃うまで | Legacy秒 | Job、Burstなし秒 | Job＋Burst秒 |
| --- | ---: | ---: | ---: |
| Mercury | 1.511 | 1.600 | 1.397 |
| Venus | 0.880 | 0.944 | 0.487 |
| Earth | 0.312 | 0.273 | 0.277 |
| Mars | 3.763 | 4.302 | 2.143 |

Job＋Burstの観測区間累計はring 0.591秒、noise 22.485秒、assemble 1.032秒。主threadの入力コピー1.215秒、Schedule 0.017秒、出力コピー0.080秒、CPU bounds 1.230秒。Recover 1.322秒は出力コピー・boundsを内包する。並列処理と入れ子scopeなので単純合計をwall時間にしない。基底標高の入力準備と取得待ちはJob外に残る。

Native payloadのピークは約14.83MiBで16MiB以内。Editor Working SetのピークはLegacy 6.764GiB、Jobのみ6.135GiB、Job＋Burst6.229GiB。アプリ全体の常駐量をこの機能だけの追加メモリと呼ばない。GPU timingは0の観測で実時間が取得できていないため、GPU待ちの支配をこの結果だけで断定しない。

水星単独は順序を逆にJob＋Burst→Legacyとして再確認した（`adoption-mercury-reverse`）。Job＋Burstは完了14.438秒・CPU24.844秒、Legacyは15.438秒・CPU51.109秒で、CPU削減と待ち時間短縮は再現した。一方、水星単独全体p95は173.735ms対144.382ms、Descend中央値は120.108ms対91.490msでJob＋Burstが悪い。全8ツアー内の水星Descend中央値も113.374ms対86.741msだった。生成・回収・描画するセル数の違いとframe費用を次の独立した調査対象にし、原因は未確定とする。

**Decision**: BurstなしのJob経路は不採用。汎用sourceはLegacyを維持し、SolarSystemのWindows EditorだけBurst有効時にJobsを選ぶ。上記は2026-10-31の変更前比較であり、近接のLogical座標準備とbounds回収の改善・最終受入は`SolarSystemBurstCloseRangeFrames.md`へ分離する。Windows Player / WebGPUへ自動適用しない。可視優先・局所bounds・段階的進行はJob backendと独立してWindows EditorのSolarSystemで使用する。

正本の証跡は`TestResults/SolarSystem/jobs-burst-implementation/adoption-matrix-no-mcp/{comparison,analysis,source-snapshot}.json`。`Tools/SummarizeSolarTerrainBackends.py`で惑星別停止・CPU・必須準備、入力待ち/入力計算/数値kernel/コピー・回収を再集計する。カウンターはinstance累計の増分、waitは並行セルの累計であり、ツアー停止秒と区別する。

近接改善後の固定地形Gateは145/145成功（`burst-close-frame/resume-20261101-0433/terrain-gate-145.xml`）。上記sourceでの品質撮影はLegacy / Job＋Burstとも終了code0、Native / worker残留0、シーン復元成功。水星の近接PNGと接近JPEGを目視し、対象近接frameのnotReady / droppedClusters / describeFailedが0であることも確認した（`quality-verification.json`）。非同期のrefinement状態が違うので画素一致は要求しない。近接改善後の両経路16枚の画像と最終性能値は`SolarSystemJobsBurstFinalVerification.md`に保存した。CPU削減は確認したが、近接frame悪化なしの性能合格は未達。

所有batch終了時のD3D12 `Unreleased non-evictable resource` 警告は3backendすべて同数29件だった。今回のJobだけの追加増加は観測しなかったが、Unity/GPUの完全な解放証拠として握り潰さない。例外検索（NullReference / IndexOutOfRange / InvalidOperation / error CS）は3性能runで0件。広いSolar回帰とPlayerは別途受入が必要。

## リスク

基底入力待ちやpool churnが残るため、速いkernelだけを解決証拠にしない。Strictでも数値同等性を実測する。取消と解放を混同せず、実行中Nativeを再利用しない。Scene / backend既定切替や粗い進行規則の変更を、数値生成の比較へ無表示で混ぜない。

現在の既定はWindows EditorでもLegacy。Streamingの同期I/O停止は`SolarSystemStreamingFrameStalls.md`で切り分け、有界I/Oを追加した。Jobsの明示指定は保持し、反復性能比較が未完了の状態を採用合格にしない。地形Gateは`streaming-stalls/p1-terrain-gate/results.xml`の145/145成功で再確認した。
